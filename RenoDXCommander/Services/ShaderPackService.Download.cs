// ShaderPackService.Download.cs — Pack download, extraction, version resolution, and extracted-file tracking
using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading;
using Microsoft.Extensions.DependencyInjection;
using SharpCompress.Archives;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

public partial class ShaderPackService
{
    // Per-pack download lock — prevents the same pack from being downloaded concurrently
    // when EnsureLatestAsync is called from both the cache phase and background scan phase.
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> _packLocks = new(StringComparer.OrdinalIgnoreCase);

    internal static SemaphoreSlim GetPackLock(string packId)
        => _packLocks.GetOrAdd(packId, _ => new SemaphoreSlim(1, 1));

    // Bound parallel pack checks so startup doesn't flood GitHub / disk all at once.
    private const int MaxConcurrentPackChecks = 6;
    private static readonly TimeSpan PersistedPackCooldown = TimeSpan.FromHours(1);
    private readonly object _cooldownLock = new();
    private string? _cooldownLoadedPath;
    private Dictionary<string, DateTime>? _persistedCheckedUtc;
    private bool _persistedDirty;

    private static string PackCooldownPath => Path.Combine(DownloadPaths.Shaders, "pack_check_timestamps.json");

    private void EnsureCooldownLoadedLocked(string path)
    {
        if (_persistedCheckedUtc != null && string.Equals(_cooldownLoadedPath, path, StringComparison.OrdinalIgnoreCase))
            return;
        _cooldownLoadedPath = path;
        _persistedDirty = false;
        try
        {
            if (File.Exists(path))
            {
                var json = File.ReadAllText(path);
                _persistedCheckedUtc = JsonSerializer.Deserialize<Dictionary<string, DateTime>>(json) is { } d
                    ? new Dictionary<string, DateTime>(d, StringComparer.OrdinalIgnoreCase)
                    : new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
                return;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            CrashReporter.Log($"[ShaderPackService] Failed to read pack check timestamps — {ex.Message}");
        }
        _persistedCheckedUtc = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
    }

    private DateTime? GetPersistedCheckedUtc(string packId)
    {
        lock (_cooldownLock)
        {
            EnsureCooldownLoadedLocked(PackCooldownPath);
            return _persistedCheckedUtc!.TryGetValue(packId, out var dt) ? dt : null;
        }
    }

    private void SetPersistedCheckedUtc(string packId, DateTime utcNow)
    {
        lock (_cooldownLock)
        {
            EnsureCooldownLoadedLocked(PackCooldownPath);
            _persistedCheckedUtc![packId] = utcNow;
            _persistedDirty = true;
        }
    }

    private void RemovePersistedCheckedUtc(string packId)
    {
        lock (_cooldownLock)
        {
            EnsureCooldownLoadedLocked(PackCooldownPath);
            if (_persistedCheckedUtc!.Remove(packId))
                _persistedDirty = true;
        }
        FlushPersistedCheckedUtc();
    }

    private void FlushPersistedCheckedUtc()
    {
        string path;
        string json;
        lock (_cooldownLock)
        {
            if (!_persistedDirty || _persistedCheckedUtc == null) return;
            path = PackCooldownPath;
            json = JsonSerializer.Serialize(_persistedCheckedUtc);
            _persistedDirty = false;
        }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            FileHelper.WriteAllTextAtomic(path, json, "ShaderPackService.FlushPersistedCheckedUtc");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[ShaderPackService] Failed to save pack check timestamps — {ex.Message}");
        }
    }

    private async Task RunPackChecksAsync(
        IReadOnlyList<ShaderPack> packs,
        bool allowPersistedCooldown,
        IProgress<string>? progress,
        string caller,
        bool waitIfBusy = false,
        CancellationToken cancellationToken = default)
    {
        if (packs.Count == 0) return;
        using var sem = new SemaphoreSlim(MaxConcurrentPackChecks, MaxConcurrentPackChecks);
        var tasks = packs.Select(pack => Task.Run(async () =>
        {
            await sem.WaitAsync(cancellationToken).ConfigureAwait(false);
            try { await EnsurePackAsync(pack, progress, allowPersistedCooldown, waitIfBusy, cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            { CrashReporter.Log($"[ShaderPackService.{caller}] Unexpected error for '{pack.Id}' — {ex.Message}"); }
            finally { sem.Release(); }
        }, cancellationToken));
        await Task.WhenAll(tasks).ConfigureAwait(false);
        FlushPersistedCheckedUtc();
    }

    // ── Main entry point ──────────────────────────────────────────────────────────

    /// <summary>
    /// Checks every pack. A pack is (re-)downloaded when:
    ///   • its version token has changed (new release / changed ETag), OR
    ///   • its cache zip is missing from the downloads folder, OR
    ///   • it has no extracted files in the staging Shaders/Textures tree.
    /// Failures in one pack are logged and skipped; others continue.
    /// </summary>
    public Task EnsureLatestAsync(
        IProgress<string>? progress = null)
        => RunPackChecksAsync(_packs, allowPersistedCooldown: true, progress, nameof(EnsureLatestAsync));

    /// <summary>
    /// Downloads and extracts only the specified packs and their transitive dependencies (on-demand).
    /// Packs that are already cached are skipped.
    /// </summary>
    public Task EnsurePacksAsync(IEnumerable<string> packIds, IProgress<string>? progress = null)
        => EnsurePacksAsync(packIds, progress, CancellationToken.None);

    internal async Task EnsurePacksAsync(IEnumerable<string> packIds, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Restore any missing root framework header (ReShade.fxh / ReShadeUI.fxh) from an already-staged
        // pack subfolder before deciding whether a network fetch of CrosireMaster is needed.
        EnsureRootFrameworkHeadersFromStaging();

        var expandedIds = new HashSet<string>(ExpandDependencies(packIds), StringComparer.OrdinalIgnoreCase);
        // Every pack's shaders include ReShade.fxh / ReShadeUI.fxh, and the shared copy at the staging root comes
        // from the Crosire pack. Someone who only ever used e.g. LumeniteFX (DLSS5 Feeder) never had it downloaded,
        // so the game got no headers and every shader failed to compile (#183, Black Mesa).
        if (expandedIds.Count > 0 && !expandedIds.Contains(FrameworkHeaderPackId)
            && ReShadeHeaders.Any(h => !File.Exists(Path.Combine(ShadersDir, h))))
        {
            CrashReporter.Log($"[ShaderPackService.EnsurePacksAsync] ReShade.fxh / ReShadeUI.fxh not staged — adding {FrameworkHeaderPackId}");
            expandedIds.Add(FrameworkHeaderPackId);
        }
        var needed = _packs.Where(p => expandedIds.Contains(p.Id)).ToList();
        if (needed.Count > 0)
            await RunPackChecksAsync(needed, allowPersistedCooldown: false, progress, nameof(EnsurePacksAsync), waitIfBusy: true, cancellationToken: cancellationToken).ConfigureAwait(false);

        // If an unrelated header-supplying pack (e.g. CrosireMaster during Refresh) is still mid-download/extract,
        // wait for it to finish so the caller's first SyncGameFolder deploys complete headers immediately.
        if (expandedIds.Count > 0)
        {
            await WaitForBusyHeaderSuppliersAsync(cancellationToken).ConfigureAwait(false);
            EnsureRootFrameworkHeadersFromStaging();
        }
    }

    /// <summary>
    /// With "Download all shaders" off: checks only the packs already downloaded, so a pack
    /// the user fetched once (but no installed game uses right now) still gets updates.
    /// Packs never downloaded stay on demand.
    /// </summary>
    public async Task EnsureDownloadedPacksAsync(IProgress<string>? progress = null)
    {
        var candidates = _packs;
        var states = await ReadCacheStatesAsync(candidates, includeExclusions: false).ConfigureAwait(false);
        var downloaded = candidates.Where(p => states[p.Id].IsCached).ToList();
        CrashReporter.Log($"[ShaderPackService.EnsureDownloadedPacksAsync] Checking {downloaded.Count} downloaded pack(s) for updates");
        await RunPackChecksAsync(downloaded, allowPersistedCooldown: true, progress, nameof(EnsureDownloadedPacksAsync)).ConfigureAwait(false);
    }

    /// <summary>
    /// Checks the packs the manifest added or changed (call after ApplyManifestOverrides).
    /// The startup check runs before the manifest loads, so without this a manifest-only pack
    /// downloaded once never updates. With <paramref name="includeNotDownloaded"/> false
    /// ("Download all shaders" off), only packs already downloaded are checked.
    /// </summary>
    public async Task EnsureManifestPacksAsync(bool includeNotDownloaded, IProgress<string>? progress = null)
    {
        var ids = new HashSet<string>(_manifestPackIds, StringComparer.OrdinalIgnoreCase);
        var candidates = _packs.Where(p => ids.Contains(p.Id)).ToArray();
        if (candidates.Length == 0) return;
        var packs = candidates.ToList();
        if (!includeNotDownloaded)
        {
            var states = await ReadCacheStatesAsync(candidates, includeExclusions: false).ConfigureAwait(false);
            packs.RemoveAll(p => !states[p.Id].IsCached);
        }
        CrashReporter.Log($"[ShaderPackService.EnsureManifestPacksAsync] Checking {packs.Count} manifest pack(s) for updates");
        await RunPackChecksAsync(packs, allowPersistedCooldown: false, progress, nameof(EnsureManifestPacksAsync)).ConfigureAwait(false);
    }

    /// <summary>
    /// Returns true if the given pack's files are already cached locally.
    /// </summary>
    public bool IsPackCached(string packId)
    {
        // Virtual custom files pack — cached when the Custom folder has files
        if (packId.Equals(CustomFilePackId, StringComparison.OrdinalIgnoreCase)
            || packId.StartsWith(CustomFilePackId + "_", StringComparison.OrdinalIgnoreCase))
            return CustomPackHasFiles();

        var pack = _packs.FirstOrDefault(p => p.Id.Equals(packId, StringComparison.OrdinalIgnoreCase));
        if (pack == null) return false;

        // Check if the cache zip exists and files are extracted
        var cacheFiles = Directory.Exists(DownloadPaths.Shaders)
            ? Directory.GetFiles(DownloadPaths.Shaders, $"shaders_{pack.Id}.*")
            : Array.Empty<string>();
        var cachePath = cacheFiles.FirstOrDefault(f => !f.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase));
        if (cachePath == null) return false;

        return PackHasExtractedFilesSync(pack.Id, cachePath);
    }

    /// <summary>
    /// Returns true if the given pack's files are already cached locally (async-safe).
    /// </summary>
    public async Task<bool> IsPackCachedAsync(string packId)
    {
        // Virtual custom files pack — no async needed, just check folder
        if (packId.Equals(CustomFilePackId, StringComparison.OrdinalIgnoreCase)
            || packId.StartsWith(CustomFilePackId + "_", StringComparison.OrdinalIgnoreCase))
            return CustomPackHasFiles();

        var pack = _packs.FirstOrDefault(p => p.Id.Equals(packId, StringComparison.OrdinalIgnoreCase));
        if (pack == null) return false;

        // Check if the cache zip exists and files are extracted
        var cacheFiles = Directory.Exists(DownloadPaths.Shaders)
            ? Directory.GetFiles(DownloadPaths.Shaders, $"shaders_{pack.Id}.*")
            : Array.Empty<string>();
        var cachePath = cacheFiles.FirstOrDefault(f => !f.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase));
        if (cachePath == null) return false;

        return await PackHasExtractedFilesAsync(pack.Id, cachePath).ConfigureAwait(false);
    }

    /// <summary>
    /// Returns cache state and excluded files for every pack in one pass (one directory listing + one settings read)
    /// so opening the shader picker doesn't scan DownloadPaths.Shaders and lock settings ~200 times.
    /// </summary>
    public Task<Dictionary<string, (bool IsCached, HashSet<string> Exclusions)>> GetAllPackCacheStatesAsync() =>
        ReadCacheStatesAsync(_packs, includeExclusions: true);

    private Task<Dictionary<string, (bool IsCached, HashSet<string> Exclusions)>> ReadCacheStatesAsync(
        ShaderPack[] packs, bool includeExclusions) => Task.Run(async () =>
    {
        var result = new Dictionary<string, (bool IsCached, HashSet<string> Exclusions)>(StringComparer.OrdinalIgnoreCase);

        // Single directory listing for all shaders_<id>.* cache archives
        var cacheByPack = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (Directory.Exists(DownloadPaths.Shaders))
        {
            try
            {
                foreach (var f in Directory.EnumerateFiles(DownloadPaths.Shaders, "shaders_*"))
                {
                    if (f.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) continue;
                    // Match shaders_<id>.* just like IsPackCached, including multi-part extensions.
                    var name = Path.GetFileName(f);
                    for (int dot = name.IndexOf('.', "shaders_".Length); dot >= 0; dot = name.IndexOf('.', dot + 1))
                        cacheByPack.TryAdd(name["shaders_".Length..dot], f);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                CrashReporter.Log($"[ShaderPackService.GetAllPackCacheStatesAsync] Dir list failed — {ex.Message}");
            }
        }

        IReadOnlyDictionary<string, string> settings;
        await _settingsLock.WaitAsync().ConfigureAwait(false);
        try { settings = ReadSettings(); }
        finally { _settingsLock.Release(); }

        foreach (var pack in packs)
        {
            bool cached = false;
            if (pack.Id.Equals(CustomFilePackId, StringComparison.OrdinalIgnoreCase)
                || pack.Id.StartsWith(CustomFilePackId + "_", StringComparison.OrdinalIgnoreCase))
                cached = CustomPackHasFiles();
            else if (cacheByPack.TryGetValue(pack.Id, out var cachePath) && File.Exists(cachePath))
            {
                if (settings.TryGetValue(FileListKey(pack.Id), out var filesJson) && !string.IsNullOrEmpty(filesJson))
                {
                    // Always verify every recorded file against RsStagingDir (the root extraction records
                    // paths relative to, e.g. "Shaders\Pack\Effect.fx" or "Textures\Pack\Tex.png") so the
                    // picker and CLI agree and an incomplete extraction or missing later file is never treated as cached.
                    cached = AreAllRecordedFilesPresent(filesJson);
                }
            }

            var excl = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (includeExclusions && cached && settings.TryGetValue(ExcludedFilesKey(pack.Id), out var exclJson) && !string.IsNullOrEmpty(exclJson))
            {
                try
                {
                    var list = JsonSerializer.Deserialize<List<string>>(exclJson);
                    if (list != null)
                        foreach (var item in list) excl.Add(item);
                }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[ShaderPackService.GetAllPackCacheStatesAsync] Parse exclusions failed for '{pack.Id}' — {ex.Message}");
                }
            }

            result[pack.Id] = (cached, excl);
        }

        return result;
    });

    // ── Per-pack download + extract ───────────────────────────────────────────────

    // Short in-memory cooldown so burst DeployShadersForCardAsync calls during startup don't re-query
    // GitHub for the exact same packs seconds after EnsureLatestAsync already verified them.
    private static readonly TimeSpan PackRecheckCooldown = TimeSpan.FromMinutes(2);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTime> _lastVerifiedUtc =
        new(StringComparer.OrdinalIgnoreCase);

    internal static bool ShouldSkipForPersistedCooldown(
        DateTime? lastCheckedUtc,
        DateTime nowUtc,
        bool allowPersistedCooldown,
        bool isPackCached)
        => allowPersistedCooldown
            && isPackCached
            && lastCheckedUtc.HasValue
            && nowUtc - lastCheckedUtc.Value < PersistedPackCooldown;

    private async Task EnsurePackAsync(
        ShaderPack pack,
        IProgress<string>? progress,
        bool allowPersistedCooldown = false,
        bool waitIfBusy = false,
        CancellationToken cancellationToken = default)
    {
        var packLock = GetPackLock(pack.Id);
        if (waitIfBusy)
        {
            await packLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        else if (!await packLock.WaitAsync(0))
        {
            // Another call is already downloading this pack — skip on background sweeps
            CrashReporter.Log($"[ShaderPackService.EnsurePackAsync] [{pack.Id}] Skipped — already being downloaded by another task");
            return;
        }
        try
        {
        if (_lastVerifiedUtc.TryGetValue(pack.Id, out var verifiedAt)
            && DateTime.UtcNow - verifiedAt < PackRecheckCooldown
            && await IsPackCachedAsync(pack.Id).ConfigureAwait(false))
        {
            if (IsHeaderSupplierPack(pack.Id))
                EnsureRootFrameworkHeadersFromStaging(skipBusyCheck: true);
            return;
        }
        // 1-hour persisted cooldown applies ONLY to background startup sweeps (never on-demand/manual EnsurePacksAsync)
        // and ONLY when the pack archive + extracted files are verified present on disk.
        if (allowPersistedCooldown
            && GetPersistedCheckedUtc(pack.Id) is { } persistedAt
            && DateTime.UtcNow - persistedAt < PersistedPackCooldown
            && ShouldSkipForPersistedCooldown(persistedAt, DateTime.UtcNow, allowPersistedCooldown,
                await IsPackCachedAsync(pack.Id).ConfigureAwait(false)))
        {
            if (IsHeaderSupplierPack(pack.Id))
                EnsureRootFrameworkHeadersFromStaging(skipBusyCheck: true);
            return;
        }
        // ── Note: GhRelease packs always call the API to check for newer versions ──
        // The ETag cache ensures this is a cheap 304 Not Modified when nothing has changed.
        // DO NOT add an early-exit here based on stored version — it breaks update detection.

        string? downloadUrl;
        string versionToken;

        if (pack.Kind == SourceKind.GhRelease)
        {
            (downloadUrl, versionToken) = await ResolveGhRelease(pack);
            if (downloadUrl == null) return;
        }
        else
        {
            downloadUrl = pack.Url;
            // Empty URL = pack is seeded by other means (e.g. DLSS5Feeder seeded from addon zip).
            // Nothing to download — skip silently.
            if (string.IsNullOrEmpty(downloadUrl)) return;
            versionToken = await ResolveDirectUrlVersion(pack);
        }

        // Derive the expected cache path so we can check physical existence
        var ext = Path.GetExtension(new Uri(downloadUrl).AbsolutePath);
        if (string.IsNullOrEmpty(ext)) ext = ".zip";
        var cachePath = Path.Combine(DownloadPaths.Shaders, $"shaders_{pack.Id}{ext}");

        var stored = await LoadStoredVersionAsync(pack.Id);
        var versionMatch = stored == versionToken && versionToken != "unknown";
        var cacheExists = File.Exists(cachePath);
        var hasExtracted = await PackHasExtractedFilesAsync(pack.Id, cachePath);

        if (versionMatch && cacheExists && hasExtracted)
        {
            if (IsHeaderSupplierPack(pack.Id))
                EnsureRootFrameworkHeadersFromStaging(skipBusyCheck: true);
            var now = DateTime.UtcNow;
            _lastVerifiedUtc[pack.Id] = now;
            SetPersistedCheckedUtc(pack.Id, now);
            CrashReporter.Log($"[ShaderPackService.EnsurePackAsync] [{pack.Id}] Up to date ({versionToken})");
            return;
        }
        // Staging is incomplete but the matching cached archive is already on disk: repair locally without re-downloading.
        if (versionMatch && cacheExists && !hasExtracted)
        {
            CrashReporter.Log($"[ShaderPackService.EnsurePackAsync] [{pack.Id}] Staging incomplete for current version ({versionToken}) — repairing from cached archive");
            var expectedFiles = ReadExpectedPackFiles(pack.Id);
            bool unverifiedInventory = expectedFiles == null;
            if (TryExtractCacheArchive(pack.Id, cachePath, out var repairedFiles, retireRemovedFiles: false, requiredFiles: expectedFiles))
            {
                await PersistLocalRepairMetadataAsync(pack.Id, repairedFiles, cachePath, versionToken, unverifiedInventory).ConfigureAwait(false);
                var now = DateTime.UtcNow;
                _lastVerifiedUtc[pack.Id] = now;
                SetPersistedCheckedUtc(pack.Id, now);
                ClearIncludeCache();
                CrashReporter.Log($"[ShaderPackService.EnsurePackAsync] [{pack.Id}] Repaired {repairedFiles.Count} staged file(s) from cache (unverifiedInventory={unverifiedInventory})");
                return;
            }
            CrashReporter.Log($"[ShaderPackService.EnsurePackAsync] [{pack.Id}] Local repair from '{cachePath}' failed — falling back to download");
        }
        // The author's latest release is older than the one RHI has (a pulled release): stay until the user picks Roll back
        if (pack.Kind == SourceKind.GhRelease && cacheExists && hasExtracted
            && PulledReleases.Holds(pack.DisplayName, stored, versionToken))
            return;

        CrashReporter.Log($"[ShaderPackService.EnsurePackAsync] [{pack.Id}] Need update — " +
            $"versionMatch={versionMatch} cacheExists={cacheExists} hasExtracted={hasExtracted}");

        // ── Download ──────────────────────────────────────────────────────────────
        progress?.Report(L("Downloading {0}...", pack.DisplayName));
        CrashReporter.Log($"[ShaderPackService.EnsurePackAsync] [{pack.Id}] Downloading from {downloadUrl}");

        Directory.CreateDirectory(DownloadPaths.Shaders);
        var tempPath = cachePath + ".tmp";

        try
        {
            using var dlResp = await _http.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead);
            if (!dlResp.IsSuccessStatusCode)
            {
                CrashReporter.Log($"[ShaderPackService.EnsurePackAsync] [{pack.Id}] Download failed ({dlResp.StatusCode})");
                return;
            }

            var total = dlResp.Content.Headers.ContentLength ?? -1L;
            long received = 0;
            var buf = new byte[1024 * 1024]; // 1 MB

            using (var net = await dlResp.Content.ReadAsStreamAsync())
            using (var file = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 1024 * 1024, useAsync: true))
            {
                int read;
                while ((read = await net.ReadAsync(buf)) > 0)
                {
                    await file.WriteAsync(buf.AsMemory(0, read));
                    received += read;
                    if (total > 0)
                        progress?.Report(L("Downloading {0}... {1} KB / {2} KB", pack.DisplayName, received / 1024, total / 1024));
                }
            }

            if (File.Exists(cachePath)) File.Delete(cachePath);
            File.Move(tempPath, cachePath);
        }
        catch (Exception ex)
        {
            if (File.Exists(tempPath)) try { File.Delete(tempPath); } catch (Exception cleanupEx) { CrashReporter.Log($"[ShaderPackService.EnsurePackAsync] Temp file cleanup failed — {cleanupEx.Message}"); }
            CrashReporter.Log($"[ShaderPackService.EnsurePackAsync] [{pack.Id}] Download exception — {ex.Message}");
            return;
        }

        // ── Extract ───────────────────────────────────────────────────────────────
        progress?.Report(L("Extracting {0}...", pack.DisplayName));
        if (!TryExtractCacheArchive(pack.Id, cachePath, out var extractedRelPaths))
            return;

        // Persist both extracted file list and version token in a single settings.json fsync
        await SaveExtractedFilesAndVersionAsync(pack.Id, extractedRelPaths, versionToken);
        {
            var now = DateTime.UtcNow;
            _lastVerifiedUtc[pack.Id] = now;
            SetPersistedCheckedUtc(pack.Id, now);
        }
        ClearIncludeCache();
        progress?.Report(L("{0} updated.", pack.DisplayName));
        CrashReporter.Log($"[ShaderPackService.EnsurePackAsync] [{pack.Id}] Done. Version = {versionToken}");
        App.Services.GetRequiredService<IUpdateLogService>().Record(new Models.UpdateLogEntry
        {
            Timestamp     = DateTime.UtcNow,
            Category      = "Shader Pack",
            ComponentName = pack.DisplayName,
            OldVersion    = stored,
            NewVersion    = versionToken,
        });
        }
        finally { packLock.Release(); }
    }

    // ── Extracted-file tracking ───────────────────────────────────────────────────

    // Settings key that stores the list of files extracted by a pack.
    // Value is a JSON array of paths relative to RsStagingDir.
    private string FileListKey(string packId) => $"ShaderPack_{packId}_Files";

    // Settings key that stores the cache zip's last-write-time (UTC ticks) for a pack.
    // When the stored timestamp matches the current zip, we skip the expensive per-file
    // existence check in PackHasExtractedFiles.
    private string CacheTimestampKey(string packId) => $"ShaderPack_{packId}_CacheTimestamp";

    /// <summary>Returns true if another task currently holds the download/extract lock for <paramref name="packId"/>.</summary>
    internal bool IsPackBusy(string packId) => GetPackLock(packId).CurrentCount == 0;

    /// <summary>
    /// Returns true if <paramref name="packId"/> is a known or recorded supplier of shared framework
    /// headers (ReShade.fxh / ReShadeUI.fxh). Unrelated packs do not block root header reads.
    /// </summary>
    internal bool IsHeaderSupplierPack(string packId)
    {
        if (packId.Equals("CrosireMaster", StringComparison.OrdinalIgnoreCase)
            || packId.Equals("CrosireLegacy", StringComparison.OrdinalIgnoreCase))
            return true;

        foreach (var header in ReShadeHeaders)
        {
            var packHeader = FileHelper.SafeCombine(ShadersDir, Path.Combine(packId, header));
            if (packHeader != null && File.Exists(packHeader))
                return true;
        }

        try
        {
            var d = ReadSettings();
            if (d.TryGetValue(FileListKey(packId), out var json) && !string.IsNullOrEmpty(json))
            {
                foreach (var header in ReShadeHeaders)
                    if (json.Contains(header, StringComparison.OrdinalIgnoreCase))
                        return true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            CrashReporter.Log($"[ShaderPackService.IsHeaderSupplierPack] Settings read failed for '{packId}' — {ex.Message}");
        }

        return false;
    }

    /// <summary>
    /// Returns the IDs of all packs capable of writing shared framework headers (ReShade.fxh / ReShadeUI.fxh)
    /// that currently hold their download/extract lock.
    /// </summary>
    internal List<string> GetBusyHeaderSuppliers()
    {
        var busy = new List<string>();
        foreach (var kv in _packLocks)
            if (kv.Value.CurrentCount == 0 && IsHeaderSupplierPack(kv.Key))
                busy.Add(kv.Key);
        return busy;
    }

    /// <summary>
    /// Returns true if any pack capable of writing shared framework headers (ReShade.fxh / ReShadeUI.fxh)
    /// currently holds its download/extract lock.
    /// </summary>
    internal bool IsAnyHeaderSupplierBusy() => GetBusyHeaderSuppliers().Count > 0;

    private async Task WaitForBusyHeaderSuppliersAsync(CancellationToken cancellationToken = default)
    {
        var busyIds = GetBusyHeaderSuppliers();
        await WaitForPackLocksAsync(busyIds, cancellationToken).ConfigureAwait(false);
    }

    private static async Task WaitForPackLocksAsync(IEnumerable<string> packIds, CancellationToken cancellationToken)
    {
        foreach (var id in packIds)
        {
            var sem = GetPackLock(id);
            await sem.WaitAsync(cancellationToken).ConfigureAwait(false);
            sem.Release();
        }
    }

    /// <summary>
    /// Restores any missing shared root framework header (<c>Shaders\ReShade.fxh</c> or <c>Shaders\ReShadeUI.fxh</c>)
    /// from an already-staged pack subfolder (checking <c>CrosireMaster</c> first, then <c>CrosireLegacy</c>, then
    /// any pack folder under <see cref="ShadersDir"/>) using an atomic temp-file swap.
    /// </summary>
    internal void EnsureRootFrameworkHeadersFromStaging(bool skipBusyCheck = false)
    {
        if (!skipBusyCheck && IsAnyHeaderSupplierBusy()) return;
        if (!Directory.Exists(ShadersDir)) return;

        foreach (var header in ReShadeHeaders)
        {
            var rootHeader = Path.Combine(ShadersDir, header);
            if (File.Exists(rootHeader)) continue;

            string? source = null;
            foreach (var preferredPack in new[] { FrameworkHeaderPackId, "CrosireLegacy" })
            {
                var candidate = Path.Combine(ShadersDir, preferredPack, header);
                if (File.Exists(candidate)) { source = candidate; break; }
            }

            if (source == null)
            {
                try
                {
                    foreach (var dir in Directory.EnumerateDirectories(ShadersDir))
                    {
                        var candidate = Path.Combine(dir, header);
                        if (File.Exists(candidate)) { source = candidate; break; }
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    CrashReporter.Log($"[ShaderPackService.EnsureRootFrameworkHeaders] Dir scan failed — {ex.Message}");
                }
            }

            if (source == null) continue;
            try
            {
                var tmpHeader = rootHeader + ".tmp." + Environment.CurrentManagedThreadId;
                File.Copy(source, tmpHeader, overwrite: true);
                File.Move(tmpHeader, rootHeader, overwrite: true);
                CrashReporter.Log($"[ShaderPackService.EnsureRootFrameworkHeaders] Restored missing root header '{header}' from '{source}'");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                CrashReporter.Log($"[ShaderPackService.EnsureRootFrameworkHeaders] Failed to restore '{header}' — {ex.Message}");
            }
        }
    }

    private string UnverifiedRepairKey(string packId) => $"ShaderPack_{packId}_UnverifiedRepair";

    private List<string>? ReadExpectedPackFiles(string packId)
    {
        try
        {
            var d = ReadSettings();
            if (!d.TryGetValue(FileListKey(packId), out var json) || string.IsNullOrEmpty(json))
                return null;
            var list = JsonSerializer.Deserialize<List<string>>(json);
            if (list is not { Count: > 0 }) return null;
            return list
                .Where(r => !string.IsNullOrWhiteSpace(r))
                .Select(r => r.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar))
                .ToList();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool TryMapArchiveEntry(string packId, string? entryKey,
        out string subDir, out string destPath, out string relPath)
    {
        subDir = "";
        destPath = "";
        relPath = "";

        var key = entryKey?.Replace('\\', '/') ?? "";
        string? rootDir = null;
        string? relInRoot = null;

        foreach (var (token, dir) in new[]
        {
            ("Shaders/",  ShadersDir),
            ("Textures/", TexturesDir),
        })
        {
            int idx = key.IndexOf("/" + token, StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                rootDir = dir;
                relInRoot = key.Substring(idx + 1 + token.Length);
                break;
            }
            if (key.StartsWith(token, StringComparison.OrdinalIgnoreCase))
            {
                rootDir = dir;
                relInRoot = key.Substring(token.Length);
                break;
            }
        }

        if (rootDir == null || string.IsNullOrEmpty(relInRoot))
        {
            var keyExt = Path.GetExtension(key);
            if (keyExt.Equals(".fx", StringComparison.OrdinalIgnoreCase) || keyExt.Equals(".fxh", StringComparison.OrdinalIgnoreCase))
            {
                rootDir = ShadersDir;
                var slashIdx = key.IndexOf('/');
                relInRoot = slashIdx >= 0 ? key.Substring(slashIdx + 1) : key;
            }
            else
            {
                return false;
            }
        }

        var fileName = Path.GetFileName(relInRoot);
        if (rootDir == ShadersDir && ExcludedShaderFiles.Contains(fileName)) return false;

        var packRoot = FileHelper.SafeCombine(rootDir, packId);
        var mappedDest = packRoot == null ? null : FileHelper.SafeCombine(packRoot, relInRoot);
        if (mappedDest == null)
        {
            CrashReporter.Log($"[ShaderPackService.Download] Skipping archive entry outside the pack folder: '{key}' (pack {packId})");
            return false;
        }

        subDir = rootDir == ShadersDir ? "Shaders" : "Textures";
        destPath = mappedDest;
        relPath = Path.Combine(subDir, packId, relInRoot.Replace('/', Path.DirectorySeparatorChar));
        return true;
    }

    /// <summary>
    /// Extracts a cached shader archive (or direct .fx/.fxh file) into staging and returns the
    /// relative file paths (prefixed with "Shaders\" or "Textures\", relative to <see cref="AuxInstallService.RsStagingDir"/>).
    /// When <paramref name="requiredFiles"/> is supplied (repair path), validates that the archive contains
    /// every expected file before modifying staging or metadata.
    /// </summary>
    private bool TryExtractCacheArchive(string packId, string cachePath, out List<string> extractedRelPaths,
        bool retireRemovedFiles = true, IReadOnlyCollection<string>? requiredFiles = null)
    {
        extractedRelPaths = new List<string>();
        try
        {
            Directory.CreateDirectory(ShadersDir);
            Directory.CreateDirectory(TexturesDir);

            // Direct .fx/.fxh file — not an archive, just copy to Shaders folder
            var cacheExt = Path.GetExtension(cachePath);
            if (cacheExt.Equals(".fx", StringComparison.OrdinalIgnoreCase) || cacheExt.Equals(".fxh", StringComparison.OrdinalIgnoreCase))
            {
                var relPath = Path.Combine("Shaders", packId, Path.GetFileName(cachePath));
                if (requiredFiles is { Count: > 0 }
                    && !requiredFiles.All(req => req.Equals(relPath, StringComparison.OrdinalIgnoreCase)))
                {
                    CrashReporter.Log($"[ShaderPackService.TryExtractCacheArchive] [{packId}] Direct cache '{cachePath}' missing expected file(s) — rejecting repair");
                    return false;
                }
                var destPath = Path.Combine(ShadersDir, packId, Path.GetFileName(cachePath));
                Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
                File.Copy(cachePath, destPath, overwrite: true);
                if (retireRemovedFiles)
                    RemoveFilesNoLongerInPack(packId, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.GetFullPath(destPath) });
                extractedRelPaths.Add(relPath);
                CrashReporter.Log($"[ShaderPackService.TryExtractCacheArchive] [{packId}] Copied direct shader file");
                return true;
            }

            // Validate repair archives against the previously recorded inventory before mutating staging.
            if (requiredFiles is { Count: > 0 })
            {
                var archiveRelPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                using (var previewArchive = ArchiveFactory.Open(cachePath))
                {
                    foreach (var entry in previewArchive.Entries)
                    {
                        if (entry.IsDirectory) continue;
                        if (TryMapArchiveEntry(packId, entry.Key, out _, out _, out var relPath))
                            archiveRelPaths.Add(relPath);
                    }
                }
                foreach (var req in requiredFiles)
                {
                    if (!archiveRelPaths.Contains(req))
                    {
                        CrashReporter.Log($"[ShaderPackService.TryExtractCacheArchive] [{packId}] Repair archive '{cachePath}' is missing expected file '{req}' — rejecting incomplete repair");
                        return false;
                    }
                }
            }

            var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var archive = ArchiveFactory.Open(cachePath))
            foreach (var entry in archive.Entries)
            {
                if (entry.IsDirectory) continue;
                if (!TryMapArchiveEntry(packId, entry.Key, out _, out var destPath, out var relPath))
                    continue;

                Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
                using var entryStream = entry.OpenEntryStream();
                using var fileStream = File.Create(destPath);
                entryStream.CopyTo(fileStream);
                written.Add(Path.GetFullPath(destPath));
                extractedRelPaths.Add(relPath);
            }

            // Only a verified new release download may retire files removed from an older version.
            if (retireRemovedFiles)
                RemoveFilesNoLongerInPack(packId, written);

            // Copy ReShade framework headers to the staging root atomically so concurrent readers never see partial writes
            foreach (var header in ReShadeHeaders)
            {
                var packHeader = Path.Combine(ShadersDir, packId, header);
                var rootHeader = Path.Combine(ShadersDir, header);
                if (File.Exists(packHeader))
                    try
                    {
                        var tmpHeader = rootHeader + ".tmp." + Environment.CurrentManagedThreadId;
                        File.Copy(packHeader, tmpHeader, overwrite: true);
                        File.Move(tmpHeader, rootHeader, overwrite: true);
                    }
                    catch (Exception ex) { CrashReporter.Log($"[ShaderPackService.TryExtractCacheArchive] Failed to copy header '{header}' to root — {ex.Message}"); }
            }

            CrashReporter.Log($"[ShaderPackService.TryExtractCacheArchive] [{packId}] Extracted {extractedRelPaths.Count} file(s) successfully");
            return extractedRelPaths.Count > 0;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[ShaderPackService.TryExtractCacheArchive] [{packId}] Extraction failed — {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Attempts to repair missing staged files or malformed metadata for <paramref name="packId"/>
    /// from its existing cached archive on disk (without hitting the network).
    /// Returns false if the pack is currently locked/busy, has no cached archive, the archive is missing
    /// previously recorded files, or extraction fails.
    /// </summary>
    internal bool TryRepairPackFromCache(string packId)
    {
        var packLock = GetPackLock(packId);
        if (!packLock.Wait(0))
            return false;
        try
        {
            if (!Directory.Exists(DownloadPaths.Shaders)) return false;
            var cachePath = Directory.GetFiles(DownloadPaths.Shaders, $"shaders_{packId}.*")
                .FirstOrDefault(f => !f.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase));
            if (cachePath == null || !File.Exists(cachePath)) return false;

            var expectedFiles = ReadExpectedPackFiles(packId);
            bool unverifiedInventory = expectedFiles == null;
            if (!TryExtractCacheArchive(packId, cachePath, out var extractedRelPaths, retireRemovedFiles: false, requiredFiles: expectedFiles))
                return false;

            PersistLocalRepairMetadataSync(packId, extractedRelPaths, cachePath, versionToken: null, unverifiedInventory);

            ClearIncludeCache();
            CrashReporter.Log($"[ShaderPackService.TryRepairPackFromCache] [{packId}] Repaired {extractedRelPaths.Count} file(s) from '{cachePath}'");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            CrashReporter.Log($"[ShaderPackService.TryRepairPackFromCache] [{packId}] Repair failed — {ex.Message}");
            return false;
        }
        finally { packLock.Release(); }
    }

    /// <summary>
    /// Verifies that <paramref name="filesJson"/> parses to a non-empty list of safe relative paths
    /// and that every single recorded file physically exists under <see cref="AuxInstallService.RsStagingDir"/>.
    /// Shared by the shader picker (<see cref="GetAllPackCacheStatesAsync"/>), CLI (<see cref="IsPackCached"/>),
    /// and staging verification (<see cref="PackHasExtractedFilesAsync"/>).
    /// </summary>
    internal static bool AreAllRecordedFilesPresent(string? filesJson)
    {
        if (string.IsNullOrEmpty(filesJson)) return false;
        try
        {
            var files = JsonSerializer.Deserialize<List<string>>(filesJson);
            if (files is not { Count: > 0 }) return false;
            foreach (var rel in files)
            {
                if (string.IsNullOrWhiteSpace(rel)) return false;
                var full = FileHelper.SafeCombine(AuxInstallService.RsStagingDir, rel);
                if (full == null || !File.Exists(full)) return false;
            }
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// Returns true when every file previously recorded for this pack still exists
    /// on disk AND the cache archive itself exists. Either condition missing → re-extract / repair.
    /// </summary>
    private bool PackHasExtractedFilesSync(string packId, string cachePath)
    {
        if (!File.Exists(cachePath)) return false;
        _settingsLock.Wait();
        try
        {
            var d = ReadSettings();
            if (!d.TryGetValue(FileListKey(packId), out var json) || string.IsNullOrEmpty(json))
                return false;
            return AreAllRecordedFilesPresent(json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            CrashReporter.Log($"[ShaderPackService.PackHasExtractedFilesSync] Failed for '{packId}' — {ex.Message}");
            return false;
        }
        finally { _settingsLock.Release(); }
    }

    private async Task<bool> PackHasExtractedFilesAsync(string packId, string cachePath)
    {
        if (!File.Exists(cachePath)) return false;
        await _settingsLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var d = ReadSettings();
            if (!d.TryGetValue(FileListKey(packId), out var json) || string.IsNullOrEmpty(json))
                return false;

            // Always verify every extracted file exists on disk so a missing staged file
            // (with an intact archive + matching timestamp) is detected and repaired.
            if (!AreAllRecordedFilesPresent(json))
                return false;

            var currentTimestamp = File.GetLastWriteTimeUtc(cachePath).Ticks.ToString();
            if (!d.TryGetValue(CacheTimestampKey(packId), out var storedTimestamp)
                || storedTimestamp != currentTimestamp)
            {
                try { SettingsFile.Update(s => s[CacheTimestampKey(packId)] = currentTimestamp, "ShaderPackService.PackHasExtractedFiles"); }
                catch (Exception ex) { CrashReporter.Log($"[ShaderPackService.PackHasExtractedFiles] Failed to save cache timestamp for '{packId}' — {ex.Message}"); }
            }

            return true;
        }
        catch (Exception ex) { CrashReporter.Log($"[ShaderPackService.PackHasExtractedFiles] Failed to check extracted files for '{packId}' — {ex.Message}"); return false; }
        finally { _settingsLock.Release(); }
    }

    /// <summary>
    /// Shared metadata persistence for both sync (<see cref="TryRepairPackFromCache"/>) and async
    /// (<see cref="EnsurePackAsync"/>) local cache repairs. Sets <see cref="UnverifiedRepairKey"/> when
    /// repairing without a prior valid inventory, and NEVER clears an existing unverified marker
    /// (only a verified new download via <see cref="SaveExtractedFilesAndVersionAsync"/> clears it).
    /// </summary>
    private void PersistLocalRepairMetadataCore(string packId, List<string> extractedFiles, string cachePath,
        string? versionToken, bool unverifiedInventory)
    {
        var serialized = JsonSerializer.Serialize(extractedFiles);
        var ts = File.GetLastWriteTimeUtc(cachePath).Ticks.ToString();
        SettingsFile.Update(d =>
        {
            d[FileListKey(packId)] = serialized;
            d[CacheTimestampKey(packId)] = ts;
            if (!string.IsNullOrEmpty(versionToken))
                d[VersionKey(packId)] = versionToken;
            if (unverifiedInventory)
                d[UnverifiedRepairKey(packId)] = "1";
        }, "ShaderPackService.PersistLocalRepairMetadata");
    }

    private void PersistLocalRepairMetadataSync(string packId, List<string> extractedFiles, string cachePath,
        string? versionToken, bool unverifiedInventory)
    {
        _settingsLock.Wait();
        try { PersistLocalRepairMetadataCore(packId, extractedFiles, cachePath, versionToken, unverifiedInventory); }
        finally { _settingsLock.Release(); }
    }

    private async Task PersistLocalRepairMetadataAsync(string packId, List<string> extractedFiles, string cachePath,
        string? versionToken, bool unverifiedInventory)
    {
        await _settingsLock.WaitAsync().ConfigureAwait(false);
        try { PersistLocalRepairMetadataCore(packId, extractedFiles, cachePath, versionToken, unverifiedInventory); }
        finally { _settingsLock.Release(); }
    }

    /// <summary>
    /// Persists both the extracted relative file list (collected during extraction without re-opening the archive)
    /// and the stored version token in a single settings.json atomic update.
    /// Called only after a confirmed download, so it clears any prior unverified-repair marker.
    /// </summary>
    internal async Task SaveExtractedFilesAndVersionAsync(string packId, List<string> extractedFiles, string versionToken)
    {
        try
        {
            var serialized = JsonSerializer.Serialize(extractedFiles);
            await _settingsLock.WaitAsync().ConfigureAwait(false);
            try
            {
                SettingsFile.Update(d =>
                {
                    d[FileListKey(packId)] = serialized;
                    d[VersionKey(packId)] = versionToken;
                    d.Remove(UnverifiedRepairKey(packId));
                }, "ShaderPackService.SaveExtractedFilesAndVersion");
            }
            finally { _settingsLock.Release(); }
        }
        catch (Exception ex) { CrashReporter.Log($"[ShaderPackService.SaveExtractedFilesAndVersionAsync] Failed for '{packId}' — {ex.Message}"); }
    }

    /// <summary>
    /// Deletes files in the pack's own staging folders (Shaders\{packId}, Textures\{packId})
    /// that the version just extracted didn't write. Call only after a complete extraction.
    /// Games aren't affected directly: SyncGameFolder already deploys only recorded files.
    /// </summary>
    private static void RemoveFilesNoLongerInPack(string packId, HashSet<string> keepFullPaths)
    {
        if (keepFullPaths.Count == 0) return; // nothing extracted: never empty a working pack
        int removed = 0;
        foreach (var root in new[] { FileHelper.SafeCombine(ShadersDir, packId), FileHelper.SafeCombine(TexturesDir, packId) })
        {
            if (root == null || !Directory.Exists(root)) continue;
            try
            {
                foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).ToList())
                {
                    if (keepFullPaths.Contains(Path.GetFullPath(file))) continue;
                    try { File.Delete(file); removed++; CrashReporter.Log($"[ShaderPackService.RemoveFilesNoLongerInPack] [{packId}] Removed '{Path.GetRelativePath(root, file)}' (no longer in the pack)"); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    { CrashReporter.Log($"[ShaderPackService.RemoveFilesNoLongerInPack] [{packId}] Couldn't remove '{file}' — {ex.Message}"); }
                }
                foreach (var dir in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length).ToList())
                {
                    try { if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    { CrashReporter.Log($"[ShaderPackService.RemoveFilesNoLongerInPack] [{packId}] Couldn't remove empty folder '{dir}' — {ex.Message}"); }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { CrashReporter.Log($"[ShaderPackService.RemoveFilesNoLongerInPack] [{packId}] Scan of '{root}' failed — {ex.Message}"); }
        }
        if (removed > 0) CrashReporter.Log($"[ShaderPackService.RemoveFilesNoLongerInPack] [{packId}] {removed} old file(s) removed");
    }

    // ── Source resolution ─────────────────────────────────────────────────────────

    private async Task<(string? url, string version)> ResolveGhRelease(
        ShaderPack pack)
    {
        try
        {
            var release = await _releases.GetReleaseAsync(pack.Url).ConfigureAwait(false);
            if (release == null)
            {
                CrashReporter.Log($"[ShaderPackService.ResolveGhRelease] [{pack.Id}] GitHub API returned error");
                return (null, "");
            }

            // Always use tag_name as the version token — gives clean readable versions (e.g. "v4.2", "2026.09.10")
            // The asset filename is only used to find the download URL.
            var tagName = release.Tag.Length > 0 ? release.Tag : "unknown";
            var match = release.FindAsset(a => pack.AssetExt == null ||
                                               a.Name.EndsWith(pack.AssetExt, StringComparison.OrdinalIgnoreCase));
            if (match != null)
                return (match.Url, tagName);

            // Fall back to source code zipball
            if (!string.IsNullOrEmpty(release.ZipballUrl))
                return (release.ZipballUrl, tagName);

            CrashReporter.Log($"[ShaderPackService.ResolveGhRelease] [{pack.Id}] No suitable asset found");
            return (null, "");
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[ShaderPackService.ResolveGhRelease] [{pack.Id}] GH API error — {ex.Message}");
            return (null, "");
        }
    }

    // Direct-download packs are checked once per minute, not once per game in the same pass.
    // Failed lookups ("unknown") are never remembered.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string token, DateTime atUtc)> _directVersionMemo
        = new(StringComparer.OrdinalIgnoreCase);

    internal static void ClearDirectVersionMemo(string url) => _directVersionMemo.TryRemove(url, out _);

    private async Task<string> ResolveDirectUrlVersion(ShaderPack pack)
    {
        try
        {
            if (_directVersionMemo.TryGetValue(pack.Url, out var memo) && DateTime.UtcNow - memo.atUtc < TimeSpan.FromSeconds(60))
                return memo.token;
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var req = new HttpRequestMessage(HttpMethod.Head, pack.Url);
            req.Headers.Add("User-Agent", "RHI");
            using var resp = await _http.SendAsync(req, cts.Token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return "unknown";
            var etag = resp.Headers.ETag?.Tag;
            var modified = resp.Content.Headers.LastModified?.ToString("O");
            var token = etag ?? modified ?? "unknown";
            if (token != "unknown") _directVersionMemo[pack.Url] = (token, DateTime.UtcNow);
            return token;
        }
        catch (Exception ex) { CrashReporter.Log($"[ShaderPackService.ResolveDirectUrlVersion] Failed to resolve version for URL — {ex.Message}"); return "unknown"; }
    }

    // ── Settings persistence ──────────────────────────────────────────────────────

    // Shader pack records live in the shared settings.json. Reads use SettingsFile's snapshot
    // (re-read only when the file changes); writes use SettingsFile.Update so they never
    // overwrite keys other services saved in the meantime.

    /// <summary>Keeps this service's read-modify-write sequences in order (async callers).</summary>
    private static readonly SemaphoreSlim _settingsLock = new(1, 1);

    private static IReadOnlyDictionary<string, string> ReadSettings() => SettingsFile.Snapshot();

    private string VersionKey(string packId) => $"ShaderPack_{packId}_Version";

    private async Task<string?> LoadStoredVersionAsync(string packId)
    {
        await _settingsLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var d = ReadSettings();
            return d.TryGetValue(VersionKey(packId), out var v) ? v : null;
        }
        catch (Exception ex) { CrashReporter.Log($"[ShaderPackService.LoadStoredVersionAsync] Failed to load stored version for '{packId}' — {ex.Message}"); return null; }
        finally { _settingsLock.Release(); }
    }

    private async Task SaveStoredVersionAsync(string packId, string version)
    {
        await _settingsLock.WaitAsync().ConfigureAwait(false);
        try
        {
            SettingsFile.Update(d => {
            d[VersionKey(packId)] = version;
            }, "ShaderPackService.Settings");
        }
        catch (Exception ex) { CrashReporter.Log($"[ShaderPackService.SaveStoredVersionAsync] Failed to save version for '{packId}' — {ex.Message}"); }
        finally { _settingsLock.Release(); }
    }
}

// Re-open the partial class to add exclusion storage (same file pattern)
public partial class ShaderPackService
{
    // ── Per-file exclusion storage ────────────────────────────────────────────────

    private static string ExcludedFilesKey(string packId) => $"excluded_{packId}";

    /// <summary>Gets the set of shader filenames explicitly excluded by the user for this pack.</summary>
    public HashSet<string> GetExcludedFiles(string packId)
    {
        _settingsLock.Wait();
        try
        {
            var d = ReadSettings();
            if (!d.TryGetValue(ExcludedFilesKey(packId), out var json) || string.IsNullOrEmpty(json))
                return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var list = JsonSerializer.Deserialize<List<string>>(json) ?? new();
            return new HashSet<string>(list, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[ShaderPackService.GetExcludedFiles] Failed for '{packId}' — {ex.Message}");
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
        finally { _settingsLock.Release(); }
    }

    /// <summary>Gets the set of shader filenames explicitly excluded by the user for this pack (async-safe).</summary>
    public async Task<HashSet<string>> GetExcludedFilesAsync(string packId)
    {
        await _settingsLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var d = ReadSettings();
            if (!d.TryGetValue(ExcludedFilesKey(packId), out var json) || string.IsNullOrEmpty(json))
                return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var list = JsonSerializer.Deserialize<List<string>>(json) ?? new();
            return new HashSet<string>(list, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[ShaderPackService.GetExcludedFilesAsync] Failed for '{packId}' — {ex.Message}");
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
        finally { _settingsLock.Release(); }
    }

    /// <summary>Clears the settings.json registration entries for a pack (async-safe version).</summary>
    public async Task ClearPackRegistrationAsync(string packId)
    {
        await _settingsLock.WaitAsync().ConfigureAwait(false);
        try
        {
            SettingsFile.Update(d => {
            d.Remove($"ShaderPack_{packId}_Files");
            d.Remove($"ShaderPack_{packId}_Version");
            d.Remove($"ShaderPack_{packId}_CacheTimestamp");
            d.Remove(ExcludedFilesKey(packId));
            }, "ShaderPackService.Settings");
        }
        catch (Exception ex) { CrashReporter.Log($"[ShaderPackService.ClearPackRegistrationAsync] Failed for '{packId}' — {ex.Message}"); }
        finally { _settingsLock.Release(); }
        _lastVerifiedUtc.TryRemove(packId, out _);
        RemovePersistedCheckedUtc(packId);
    }

    public void SetExcludedFiles(string packId, IEnumerable<string> excluded)
    {
        _settingsLock.Wait();
        try
        {
            var list = excluded.ToList();
            SettingsFile.Update(d => {
            if (list.Count > 0)
                d[ExcludedFilesKey(packId)] = JsonSerializer.Serialize(list);
            else
                d.Remove(ExcludedFilesKey(packId));
            }, "ShaderPackService.Settings");
            CrashReporter.Log($"[ShaderPackService.SetExcludedFiles] Saved {list.Count} exclusion(s) for '{packId}'");
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[ShaderPackService.SetExcludedFiles] Failed for '{packId}' — {ex.Message}");
        }
        finally { _settingsLock.Release(); }
    }

    /// <summary>
    /// Scans the pack's staging subfolder and records all found files in settings.json.
    /// Used after importing shader files from an archive.
    /// </summary>
    public void RecordExtractedFilesFromDir(string packId)
    {
        var packShadersDir = Path.Combine(ShadersDir, packId);
        var packTexturesDir = Path.Combine(TexturesDir, packId);
        var files = new List<string>();

        if (Directory.Exists(packShadersDir))
        {
            foreach (var file in Directory.EnumerateFiles(packShadersDir, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(packShadersDir, file);
                files.Add(Path.Combine("Shaders", packId, rel));
            }
        }
        if (Directory.Exists(packTexturesDir))
        {
            foreach (var file in Directory.EnumerateFiles(packTexturesDir, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(packTexturesDir, file);
                files.Add(Path.Combine("Textures", packId, rel));
            }
        }

        _settingsLock.Wait();
        try
        {
            SettingsFile.Update(d => {
            d[FileListKey(packId)] = JsonSerializer.Serialize(files);
            // No version token — leave any existing version as-is
            }, "ShaderPackService.Settings");
            CrashReporter.Log($"[ShaderPackService.RecordExtractedFilesFromDir] Recorded {files.Count} file(s) for pack '{packId}'");
        }
        finally { _settingsLock.Release(); }
    }

}
