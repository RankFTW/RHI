using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using RenoDXCommander.Models;

namespace RenoDXCommander.Services;

/// <summary>
/// Manages DLSS and Streamline DLL detection, version swapping, backup/restore,
/// and on-demand downloading. Implemented as a partial class.
/// </summary>
public partial class DlssStreamlineService : IDlssStreamlineService
{
    // ── Constants ─────────────────────────────────────────────────────────────

    private const string DlssDllName = "nvngx_dlss.dll";
    private const string DlssdDllName = "nvngx_dlssd.dll";
    private const string DlssgDllName = "nvngx_dlssg.dll";
    private const string DlssnrDllName = "nvngx_dlssnr.dll";
    private const string StreamlineIndicator = "sl.common.dll";
    private const string BackupExtension = ".original";

    /// <summary>Known Streamline DLL filenames.</summary>
    public static readonly string[] KnownStreamlineDlls =
    [
        "sl.common.dll",
        "sl.deepdvc.dll",
        "sl.directsr.dll",
        "sl.dlss.dll",
        "sl.dlss_d.dll",
        "sl.dlss_g.dll",
        "sl.interposer.dll",
        "sl.nis.dll",
        "sl.nvperf.dll",
        "sl.pcl.dll",
        "sl.reflex.dll",
    ];

    // ── Staging directories ───────────────────────────────────────────────────

    private static readonly string BaseStagingDir = RhiPaths.DataDir;

    private static readonly string DlssCacheDir = Path.Combine(BaseStagingDir, "DLSS");
    private static readonly string DlssdCacheDir = Path.Combine(BaseStagingDir, "DLSS-D");
    private static readonly string DlssgCacheDir = Path.Combine(BaseStagingDir, "DLSS-G");
    private static readonly string DlssnrCacheDir = Path.Combine(BaseStagingDir, "DLSS-NR");
    private static readonly string StreamlineCacheDir = Path.Combine(BaseStagingDir, "Streamline");
    private static readonly string DlssCustomDir = Path.Combine(BaseStagingDir, "Custom", "DLSS");
    private static readonly string StreamlineCustomDir = Path.Combine(BaseStagingDir, "Custom", "Streamline");

    /// <summary>AppData backup root for game-original Streamline DLLs — one subfolder per game name.</summary>
    internal static readonly string StreamlineBackupsDir = Path.Combine(BaseStagingDir, "StreamlineBackups");

    // ── Manifest URL ──────────────────────────────────────────────────────────

    private const string DlssManifestUrl =
        "https://raw.githubusercontent.com/RankFTW/RHI/main/dlss_manifest.json";

    private static readonly string ManifestCachePath = Path.Combine(BaseStagingDir, "dlss_manifest.json");

    // ── Dependencies ──────────────────────────────────────────────────────────

    private readonly HttpClient _http;

    // ── State ─────────────────────────────────────────────────────────────────

    private DlssManifestData? _manifest;
    private static readonly object _cacheSaveLock = new();
    private static string? s_manifestETag;
    private static readonly ConcurrentDictionary<string, (long Length, long LastWriteTicksUtc, string? Version)> s_fileVersionCache =
        new(StringComparer.OrdinalIgnoreCase);

    internal static void SeedFileVersionCache(Dictionary<string, CachedFileVersion>? cache)
    {
        if (cache == null || cache.Count == 0) return;
        foreach (var (path, entry) in cache)
        {
            if (string.IsNullOrEmpty(path) || entry == null || entry.LastWriteTicksUtc == 0) continue;
            s_fileVersionCache.TryAdd(path, (entry.Length, entry.LastWriteTicksUtc, entry.Version));
        }
    }

    internal static Dictionary<string, CachedFileVersion> ExportFileVersionCache()
    {
        var export = new Dictionary<string, CachedFileVersion>(s_fileVersionCache.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var (path, entry) in s_fileVersionCache)
        {
            if (entry.LastWriteTicksUtc == 0) continue;
            export[path] = new CachedFileVersion
            {
                Length = entry.Length,
                LastWriteTicksUtc = entry.LastWriteTicksUtc,
                Version = entry.Version,
            };
        }
        return export;
    }

    internal static void ClearFileVersionCache() => s_fileVersionCache.Clear();

    public IReadOnlyList<string> DlssVersions => BuildVersionList(_manifest?.Dlss, _manifest?.DlssDev);
    public string? LatestStableDlssVersion => _manifest?.Dlss?.FirstOrDefault() is { } stable ? FormatVersion(stable.Version) : null;
    public IReadOnlyList<string> DlssdVersions => BuildVersionList(_manifest?.Dlssd, _manifest?.DlssdDev);
    public IReadOnlyList<string> DlssgVersions => BuildVersionList(_manifest?.Dlssg, _manifest?.DlssgDev);
    public IReadOnlyList<string> DlssnrVersions => BuildVersionList(_manifest?.Dlssnr, _manifest?.DlssnrDev);
    public IReadOnlyList<string> StreamlineVersions => BuildVersionList(_manifest?.Streamline, _manifest?.StreamlineDev);

    private static IReadOnlyList<string> BuildVersionList(
        List<DlssManifestEntry>? regular,
        List<DlssManifestEntry>? dev)
    {
        var entries = regular ?? new List<DlssManifestEntry>();
        if (DevUnlockService.IsUnlocked && dev != null && dev.Count > 0)
            entries = dev.Concat(entries).ToList(); // dev entries first (newest)
        return entries.Select(e => FormatVersion(e.Version)).ToList().AsReadOnly();
    }

    public DlssStreamlineService(HttpClient http)
    {
        _http = http;

        // Try load cached manifest synchronously for immediate availability
        LoadCachedManifest();

        // Migrate old custom folders to new unified Custom\ structure
        MigrateCustomFolders();

        // Ensure custom folders exist so users can drop files in
        try { Directory.CreateDirectory(DlssCustomDir); } catch (Exception ex) { CrashReporter.Log($"[DlssStreamlineService.ctor] Failed to create DLSS custom folder — {ex.Message}"); }
        try { Directory.CreateDirectory(StreamlineCustomDir); } catch (Exception ex) { CrashReporter.Log($"[DlssStreamlineService.ctor] Failed to create Streamline custom folder — {ex.Message}"); }
        try { Directory.CreateDirectory(RsCustomDir); } catch (Exception ex) { CrashReporter.Log($"[DlssStreamlineService.ctor] Failed to create ReShade custom folder — {ex.Message}"); }
    }

    /// <summary>Custom ReShade folder path — exposed for AuxInstallService.</summary>
    public static string RsCustomDir => RhiPaths.Combine("Custom", "ReShade");

    /// <summary>
    /// One-time migration: moves files from old DLSS-Custom/Streamline-Custom to Custom\DLSS and Custom\Streamline.
    /// </summary>
    private static void MigrateCustomFolders()
    {
        try
        {
            var oldDlssCustom = Path.Combine(BaseStagingDir, "DLSS-Custom");
            var oldStreamlineCustom = Path.Combine(BaseStagingDir, "Streamline-Custom");

            MigrateFolder(oldDlssCustom, DlssCustomDir);
            MigrateFolder(oldStreamlineCustom, StreamlineCustomDir);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssStreamlineService.MigrateCustomFolders] Migration failed — {ex.Message}");
        }
    }

    private static void MigrateFolder(string oldPath, string newPath)
    {
        if (!Directory.Exists(oldPath)) return;

        var files = Directory.GetFiles(oldPath);
        if (files.Length == 0)
        {
            // Empty old folder — just delete it
            try { Directory.Delete(oldPath, false); } catch (Exception ex) { CrashReporter.Log($"[DlssStreamlineService.MigrateFolder] Failed to delete empty folder '{oldPath}' — {ex.Message}"); }
            return;
        }

        Directory.CreateDirectory(newPath);
        foreach (var file in files)
        {
            var destFile = Path.Combine(newPath, Path.GetFileName(file));
            if (!File.Exists(destFile))
                File.Move(file, destFile);
            else
                File.Delete(file); // new location already has the file
        }

        // Remove old folder if now empty
        try
        {
            if (Directory.GetFiles(oldPath).Length == 0 && Directory.GetDirectories(oldPath).Length == 0)
                Directory.Delete(oldPath, false);
        }
        catch (Exception ex) { CrashReporter.Log($"[DlssStreamlineService.MigrateFolder] Failed to delete old folder '{oldPath}' — {ex.Message}"); }
    }

    // ── Manifest fetching ─────────────────────────────────────────────────────

    public async Task FetchManifestAsync()
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            using var req = new HttpRequestMessage(HttpMethod.Get, DlssManifestUrl);
            if (!string.IsNullOrEmpty(s_manifestETag) && File.Exists(ManifestCachePath)
                && System.Net.Http.Headers.EntityTagHeaderValue.TryParse(s_manifestETag, out var etag))
                req.Headers.IfNoneMatch.Add(etag);

            using var resp = await _http.SendAsync(req, cts.Token).ConfigureAwait(false);
            if (resp.StatusCode == System.Net.HttpStatusCode.NotModified)
            {
                if (_manifest == null) LoadCachedManifest();
                return;
            }
            resp.EnsureSuccessStatusCode();

            var json = await resp.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(json))
            {
                var manifest = JsonSerializer.Deserialize<DlssManifestData>(json, s_caseInsensitiveJson);

                if (manifest != null)
                {
                    _manifest = manifest;
                    if (resp.Headers.ETag != null)
                        s_manifestETag = resp.Headers.ETag.ToString();

                    // Cache to disk only when content actually changed
                    try
                    {
                        var existing = File.Exists(ManifestCachePath)
                            ? await File.ReadAllTextAsync(ManifestCachePath, cts.Token).ConfigureAwait(false)
                            : null;
                        if (!string.Equals(existing, json, StringComparison.Ordinal))
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(ManifestCachePath)!);
                            FileHelper.WriteAllTextAtomic(ManifestCachePath, json, "DlssStreamlineService.FetchManifestAsync");
                        }
                    }
                    catch (Exception ex)
                    {
                        CrashReporter.Log($"[DlssStreamlineService.FetchManifestAsync] Cache write failed — {ex.Message}");
                    }
                }

                CrashReporter.Log($"[DlssStreamlineService.FetchManifestAsync] Loaded: " +
                    $"{_manifest?.Dlss?.Count ?? 0} SR, {_manifest?.Dlssd?.Count ?? 0} RR, " +
                    $"{_manifest?.Dlssg?.Count ?? 0} FG, {_manifest?.Dlssnr?.Count ?? 0} NR, {_manifest?.Streamline?.Count ?? 0} SL versions");
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssStreamlineService.FetchManifestAsync] Fetch failed — {ex.Message}");
            // Fall back to cached
            LoadCachedManifest();
        }
    }

    private void LoadCachedManifest()
    {
        try
        {
            if (File.Exists(ManifestCachePath))
            {
                var json = File.ReadAllText(ManifestCachePath);
                _manifest = JsonSerializer.Deserialize<DlssManifestData>(json, s_caseInsensitiveJson);
                CrashReporter.Log($"[DlssStreamlineService.LoadCachedManifest] Loaded from cache");
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssStreamlineService.LoadCachedManifest] Failed — {ex.Message}");
        }
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Returns the path of the sl.*.dll with the highest file version in the given folder,
    /// excluding sl.common.dll (which is the primary version source).
    /// Used as the version source when sl.common.dll is not present.
    /// </summary>
    private string? GetHighestVersionedSlDll(string folder)
    {
        string? bestPath = null;
        Version? bestVersion = null;
        foreach (var dll in KnownStreamlineDlls)
        {
            if (string.Equals(dll, StreamlineIndicator, StringComparison.OrdinalIgnoreCase)) continue;
            var path = Path.Combine(folder, dll);
            if (!File.Exists(path)) continue;
            var vStr = GetFileVersion(path);
            if (vStr != null && Version.TryParse(vStr, out var v) && (bestVersion == null || v > bestVersion))
            {
                bestVersion = v;
                bestPath = path;
            }
        }
        return bestPath;
    }

    /// <summary>Returns true if <paramref name="a"/> is a higher version than <paramref name="b"/>.</summary>
    private static bool IsHigherVersion(string? a, string? b)
    {
        if (a == null) return false;
        if (b == null) return true;
        return Version.TryParse(a, out var va) && Version.TryParse(b, out var vb) && va > vb;
    }

    public string? GetFileVersion(string dllPath)
    {
        try
        {
            if (string.IsNullOrEmpty(dllPath)) return null;
            var fi = new FileInfo(dllPath);
            if (!fi.Exists)
            {
                s_fileVersionCache.TryRemove(dllPath, out _);
                return null;
            }

            long len = fi.Length;
            long ticks = fi.LastWriteTimeUtc.Ticks;
            if (ticks != 0 && s_fileVersionCache.TryGetValue(dllPath, out var cached)
                && cached.Length == len && cached.LastWriteTicksUtc == ticks)
                return cached.Version;

            var info = FileVersionInfo.GetVersionInfo(dllPath);
            var version = $"{info.FileMajorPart}.{info.FileMinorPart}.{info.FileBuildPart}.{info.FilePrivatePart}";
            if (ticks != 0)
                s_fileVersionCache[dllPath] = (len, ticks, version);
            return version;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssStreamlineService.GetFileVersion] Failed for '{dllPath}' — {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Formats a raw 4-part version (e.g. "3.10.6.0") by removing only the last ".0" if present.
    /// Always keeps a minimum of 3 parts (e.g. "310.6.0" stays as-is, "2.7.32.0" → "2.7.32" is wrong,
    /// so we only trim if there are 4+ parts and the last is "0").
    /// </summary>
    public static string FormatVersion(string? rawVersion)
    {
        if (string.IsNullOrEmpty(rawVersion)) return "Unknown";

        // Only trim the last .0 if there are 4 parts and the last part is "0"
        var parts = rawVersion.Split('.');
        if (parts.Length == 4 && parts[3] == "0")
            return $"{parts[0]}.{parts[1]}.{parts[2]}";

        return rawVersion;
    }

    public bool HasBackup(string dllPath) => File.Exists(dllPath + BackupExtension);

    // ── DLSS scan skip cache ──────────────────────────────────────────────────

    private static readonly JsonSerializerOptions s_indentedJson = new() { WriteIndented = true };
    internal static readonly JsonSerializerOptions s_caseInsensitiveJson = new() { PropertyNameCaseInsensitive = true };

    private int _scanBatchDepth;
    private volatile bool _scanSkipCacheDirty;
    private volatile bool _trustedPathCacheDirty;

    public void BeginScanBatch() => Interlocked.Increment(ref _scanBatchDepth);

    public void EndScanBatch()
    {
        if (Interlocked.Decrement(ref _scanBatchDepth) > 0) return;
        if (_scanSkipCacheDirty)
        {
            _scanSkipCacheDirty = false;
            SaveScanCacheCore();
        }
        if (_trustedPathCacheDirty)
        {
            _trustedPathCacheDirty = false;
            SaveTrustedCacheCore();
        }
    }

    // "_v2": 2.9.7 and 2.9.7.1 could skip-list games that do have DLSS (issue #257), so the old
    // dlss_scan_cache.json is no longer read and every game is scanned again.
    private static readonly string ScanSkipCachePath = Path.Combine(BaseStagingDir, "dlss_scan_cache_v2.json");
    private Dictionary<string, int>? _scanSkipCache;
    private static readonly object _scanSkipCacheLock = new();
    private const int SkipThreshold = 3;

    /// <summary>
    /// Returns true if this game has been scanned 3+ times with no DLSS found.
    /// </summary>
    public bool ShouldSkipScan(string gameName)
    {
        lock (_scanSkipCacheLock)
        {
            EnsureScanCacheLoaded_Unlocked();
            return _scanSkipCache!.TryGetValue(gameName, out var count) && count >= SkipThreshold;
        }
    }

    /// <summary>
    /// Records that a scan found no DLSS for this game. Increments the counter.
    /// </summary>
    public void RecordNoDlssFound(string gameName)
    {
        lock (_scanSkipCacheLock)
        {
            EnsureScanCacheLoaded_Unlocked();
            _scanSkipCache!.TryGetValue(gameName, out var count);
            _scanSkipCache[gameName] = count + 1;
        }
        SaveScanCache();
    }

    /// <summary>
    /// Records that DLSS was found — removes the game from the skip cache.
    /// </summary>
    public void RecordDlssFound(string gameName)
    {
        bool removed;
        lock (_scanSkipCacheLock)
        {
            EnsureScanCacheLoaded_Unlocked();
            removed = _scanSkipCache!.Remove(gameName);
        }
        if (removed)
            SaveScanCache();
    }

    /// <summary>
    /// On standard refresh (background scan), re-scans games that are in the skip cache
    /// (confirmed no DLSS after 3+ scans). If DLSS is now found (e.g. preloaded game
    /// got its files on release day), removes the game from the skip cache so it flows
    /// into the trusted path system on the next BuildCards pass.
    /// Does NOT increment counts or change anything for games that still have no DLSS.
    /// </summary>
    public void RecheckSkipList(IReadOnlyList<DetectedGame> games)
    {
        int cacheCount;
        lock (_scanSkipCacheLock)
        {
            EnsureScanCacheLoaded_Unlocked();
            cacheCount = _scanSkipCache!.Count;
        }
        CrashReporter.Log($"[DlssStreamlineService.RecheckSkipList] Starting recheck, skip cache has {cacheCount} entries");
        if (cacheCount == 0) return;

        var candidates = new List<DetectedGame>();
        foreach (var game in games)
        {
            if (!ShouldSkipScan(game.Name)) continue;
            if (string.IsNullOrEmpty(game.InstallPath) || !Directory.Exists(game.InstallPath)) continue;
            candidates.Add(game);
        }

        var toRemove = new ConcurrentBag<string>();
        Parallel.ForEach(candidates, new ParallelOptions { MaxDegreeOfParallelism = 4 }, game =>
        {
            try
            {
                var result = Detect(game.InstallPath);
                if (result.HasAny)
                {
                    toRemove.Add(game.Name);
                    CrashReporter.Log($"[DlssStreamlineService.RecheckSkipList] '{game.Name}' — DLSS now found, removing from skip cache");
                }
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[DlssStreamlineService.RecheckSkipList] '{game.Name}' scan failed — {ex.Message}");
            }
        });

        if (!toRemove.IsEmpty)
        {
            lock (_scanSkipCacheLock)
            {
                foreach (var name in toRemove)
                    _scanSkipCache!.Remove(name);
            }
            SaveScanCache();
            CrashReporter.Log($"[DlssStreamlineService.RecheckSkipList] Removed {toRemove.Count} game(s) from skip cache");
        }
        CrashReporter.Log($"[DlssStreamlineService.RecheckSkipList] Done");
    }

    /// <summary>
    /// Invalidates trusted path entries that have null components (partial detection).
    /// Games with fully populated paths keep their trusted status.
    /// Called on Full Refresh to detect newly added DLLs (e.g. game update adds RR/FG).
    /// Also clears the scan skip cache so reinstalled games are re-scanned.
    /// </summary>
    // ── Trusted path cache version ────────────────────────────────────────────
    // Bump this when new DLL types are added to detection (e.g. DlssnrPath).
    // Causes a one-time full rescan on the next Full Refresh for all existing entries.
    private const int CurrentTrustedCacheVersion = 2; // bumped to force rescan of entries missing DlssnrPath

    public void ClearScanCaches()
    {
        // Clear the scan skip cache entirely — reinstalled games may now have DLSS
        bool hadEntries;
        lock (_scanSkipCacheLock)
        {
            EnsureScanCacheLoaded_Unlocked();
            hadEntries = _scanSkipCache!.Count > 0;
            if (hadEntries)
            {
                CrashReporter.Log($"[DlssStreamlineService.ClearScanCaches] Clearing scan skip cache ({_scanSkipCache.Count} entries)");
                _scanSkipCache.Clear();
            }
        }
        if (hadEntries)
            SaveScanCache();

        // Invalidate trusted entries that are:
        // - Partial (any required path is null) — new DLLs may have appeared
        // - Outdated (cache version < current) — new DLL types were added since entry was created
        EnsureTrustedCacheLoaded();
        List<string> toRemove;
        lock (_trustedLock)
        {
            toRemove = _trustedPathCache!
                .Where(kvp => kvp.Value.DlssPath == null || kvp.Value.DlssdPath == null
                           || kvp.Value.DlssgPath == null || kvp.Value.StreamlineFolder == null
                           || kvp.Value.CacheVersion < CurrentTrustedCacheVersion)
                .Select(kvp => kvp.Key)
                .ToList();
            foreach (var key in toRemove)
                _trustedPathCache!.Remove(key);
        }

        if (toRemove.Count > 0)
        {
            SaveTrustedCache();
            CrashReporter.Log($"[DlssStreamlineService.ClearScanCaches] Invalidated {toRemove.Count} partial/outdated trusted entries for re-scan");
        }
    }

    /// <summary>
    /// Must be called while holding _scanSkipCacheLock.
    /// </summary>
    private void EnsureScanCacheLoaded_Unlocked()
    {
        if (_scanSkipCache != null) return;
        try
        {
            if (File.Exists(ScanSkipCachePath))
            {
                var json = File.ReadAllText(ScanSkipCachePath);
                _scanSkipCache = JsonSerializer.Deserialize<Dictionary<string, int>>(json)
                    ?? new(StringComparer.OrdinalIgnoreCase);
            }
            else
            {
                _scanSkipCache = new(StringComparer.OrdinalIgnoreCase);
            }
        }
        catch
        {
            _scanSkipCache = new(StringComparer.OrdinalIgnoreCase);
        }
    }

    private void SaveScanCache()
    {
        if (Volatile.Read(ref _scanBatchDepth) > 0)
        {
            _scanSkipCacheDirty = true;
            return;
        }
        SaveScanCacheCore();
    }

    private void SaveScanCacheCore()
    {
        lock (_cacheSaveLock)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ScanSkipCachePath)!);
                // Serialise under the cache's own lock: other threads change it during the parallel scan
                string json;
                lock (_scanSkipCacheLock)
                    json = JsonSerializer.Serialize(_scanSkipCache, s_indentedJson);
                FileHelper.WriteAllTextAtomic(ScanSkipCachePath, json, "DlssStreamlineService.SaveScanCache");
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[DlssStreamlineService.SaveScanCache] Failed — {ex.Message}");
            }
        }
    }

    // ── Trusted path cache (skip full scan for games with confirmed DLL locations) ──

    private static readonly string TrustedPathCachePath = Path.Combine(BaseStagingDir, "dlss_trusted_paths.json");
    private Dictionary<string, TrustedPathEntry>? _trustedPathCache;
    /// <summary>Guards every read and write of _trustedPathCache and its entries (BuildCards uses it from many
    /// threads). Never held during file reads or writes, or the parallel scan would run one game at a time.</summary>
    private readonly object _trustedLock = new();

    /// <summary>
    /// Attempts a fast detection using trusted cached paths. Returns a valid result if all
    /// cached paths still exist and are within the game's install path, or null if a full scan is needed.
    /// </summary>
    public DlssDetectionResult? TryFastDetect(string gameName, string installPath, bool anyConfirmCount = false)
    {
        EnsureTrustedCacheLoaded();
        TrustedPathEntry entry;
        lock (_trustedLock)
        {
            if (!_trustedPathCache!.TryGetValue(gameName, out var live) || (!anyConfirmCount && live.ConfirmCount < SkipThreshold))
                return null;
            entry = live.Clone(); // a copy: the file checks below run outside the lock
        }

        // Validate cached paths are inside the game's install tree (not a sibling game)
        var searchRoot = ResolveSearchRoot(installPath);
        if (!PathsAreWithin(entry, searchRoot))
        {
            CrashReporter.Log($"[DlssStreamlineService.TryFastDetect] Cached paths for '{gameName}' are outside install path — invalidating");
            InvalidateTrustedPath(gameName);
            return null;
        }

        // A cached path that is now one of RTX Encore's NVIDIA files (games without DLSS) isn't the game's:
        // full scan, which skips them
        var encoreMarkers = new Dictionary<string, List<RtxEncoreNvidiaMarker.Entry>>(StringComparer.OrdinalIgnoreCase);
        if ((entry.DlssPath != null && RtxEncoreNvidiaMarker.IsOwnedFile(entry.DlssPath, encoreMarkers))
            || (entry.DlssgPath != null && RtxEncoreNvidiaMarker.IsOwnedFile(entry.DlssgPath, encoreMarkers))
            || (entry.StreamlineFolder != null
                && RtxEncoreNvidiaMarker.IsOwnedFile(Path.Combine(entry.StreamlineFolder, StreamlineIndicator), encoreMarkers)))
        {
            CrashReporter.Log($"[DlssStreamlineService.TryFastDetect] Cached paths for '{gameName}' include RTX Encore's NVIDIA files — rescanning");
            InvalidateTrustedPath(gameName);
            return null;
        }

        // Verify cached paths still exist
        var result = new DlssDetectionResult();
        bool anyValid = false;

        if (entry.DlssPath != null)
        {
            if (File.Exists(entry.DlssPath)) { result.DlssPath = entry.DlssPath; result.DlssVersion = GetFileVersion(entry.DlssPath); anyValid = true; }
            else { InvalidateTrustedPath(gameName); return null; }
        }
        if (entry.DlssdPath != null)
        {
            if (File.Exists(entry.DlssdPath)) { result.DlssdPath = entry.DlssdPath; result.DlssdVersion = GetFileVersion(entry.DlssdPath); anyValid = true; }
            else { InvalidateTrustedPath(gameName); return null; }
        }
        if (entry.DlssgPath != null)
        {
            if (File.Exists(entry.DlssgPath)) { result.DlssgPath = entry.DlssgPath; result.DlssgVersion = GetFileVersion(entry.DlssgPath); anyValid = true; }
            else { InvalidateTrustedPath(gameName); return null; }
        }
        if (entry.DlssnrPath != null)
        {
            if (File.Exists(entry.DlssnrPath)) { result.DlssnrPath = entry.DlssnrPath; result.DlssnrVersion = GetFileVersion(DlssNrCostScalerService.ResolveRealNrDllPath(entry.DlssnrPath)); anyValid = true; } // real DLL behind an NR Cost Scaler proxy
            else { InvalidateTrustedPath(gameName); return null; }
        }
        if (entry.StreamlineFolder != null)
        {
            var (versionSourcePath, slVersion) = PickBestStreamlineDll(entry.StreamlineFolder, GetFileVersion);

            if (versionSourcePath != null)
            {
                result.StreamlineInterposerPath = versionSourcePath;
                result.StreamlineFolder = entry.StreamlineFolder;
                result.StreamlineVersion = slVersion;
                PopulateStreamlineFiles(result);
                anyValid = true;
            }
            else { InvalidateTrustedPath(gameName); return null; }
        }

        // Always compute original versions from disk backups (in-game .original first; AppData zip for Streamline)
        // so stale/poisoned dlss_trusted_paths.json entries self-heal immediately.
        result.OriginalDlssVersion = ResolveOriginalDllVersion(result.DlssPath, result.DlssVersion);
        result.OriginalDlssdVersion = ResolveOriginalDllVersion(result.DlssdPath, result.DlssdVersion);
        result.OriginalDlssgVersion = ResolveOriginalDllVersion(result.DlssgPath, result.DlssgVersion);
        result.OriginalDlssnrVersion = ResolveOriginalDllVersion(result.DlssnrPath, result.DlssnrVersion);
        result.OriginalStreamlineVersion = ResolveOriginalStreamlineVersion(result.StreamlineFolder, result.StreamlineInterposerPath, result.StreamlineVersion, installPath);

        bool needsSave = false;
        lock (_trustedLock)
        {
            if (_trustedPathCache!.TryGetValue(gameName, out var live))
            {
                if (!string.Equals(live.OriginalDlssVersion, result.OriginalDlssVersion, StringComparison.Ordinal))
                { live.OriginalDlssVersion = result.OriginalDlssVersion; needsSave = true; }
                if (!string.Equals(live.OriginalDlssdVersion, result.OriginalDlssdVersion, StringComparison.Ordinal))
                { live.OriginalDlssdVersion = result.OriginalDlssdVersion; needsSave = true; }
                if (!string.Equals(live.OriginalDlssgVersion, result.OriginalDlssgVersion, StringComparison.Ordinal))
                { live.OriginalDlssgVersion = result.OriginalDlssgVersion; needsSave = true; }
                if (!string.Equals(live.OriginalDlssnrVersion, result.OriginalDlssnrVersion, StringComparison.Ordinal))
                { live.OriginalDlssnrVersion = result.OriginalDlssnrVersion; needsSave = true; }
                if (!string.Equals(live.OriginalStreamlineVersion, result.OriginalStreamlineVersion, StringComparison.Ordinal))
                { live.OriginalStreamlineVersion = result.OriginalStreamlineVersion; needsSave = true; }
            }
        }
        if (needsSave)
            SaveTrustedCache();

        return anyValid ? result : null;
    }

    /// <summary>
    /// Records a successful detection result. Increments confirmation count if paths match.
    /// </summary>
    public void RecordTrustedPath(string gameName, DlssDetectionResult detection)
    {
        EnsureTrustedCacheLoaded();
        lock (_trustedLock)
        {
            if (_trustedPathCache!.TryGetValue(gameName, out var existing))
            {
                bool dlssChanged = !string.Equals(existing.DlssPath, detection.DlssPath, StringComparison.OrdinalIgnoreCase);
                bool dlssdChanged = !string.Equals(existing.DlssdPath, detection.DlssdPath, StringComparison.OrdinalIgnoreCase);
                bool dlssgChanged = !string.Equals(existing.DlssgPath, detection.DlssgPath, StringComparison.OrdinalIgnoreCase);
                bool dlssnrChanged = !string.Equals(existing.DlssnrPath, detection.DlssnrPath, StringComparison.OrdinalIgnoreCase);
                bool slChanged = !string.Equals(existing.StreamlineFolder, detection.StreamlineFolder, StringComparison.OrdinalIgnoreCase);

                if (!dlssChanged && !dlssdChanged && !dlssgChanged && !dlssnrChanged && !slChanged)
                    existing.ConfirmCount++;
                else
                {
                    existing.DlssPath = detection.DlssPath; existing.DlssdPath = detection.DlssdPath;
                    existing.DlssgPath = detection.DlssgPath; existing.DlssnrPath = detection.DlssnrPath;
                    existing.StreamlineFolder = detection.StreamlineFolder;
                    existing.ConfirmCount = 1;
                }
                // Always keep CacheVersion current so future version bumps don't force unnecessary rescans
                existing.CacheVersion = CurrentTrustedCacheVersion;
                // Update original versions per component: overwrite on path change, or when detection resolved a non-null version
                if (dlssChanged || detection.OriginalDlssVersion != null)
                    existing.OriginalDlssVersion = detection.OriginalDlssVersion;
                if (dlssdChanged || detection.OriginalDlssdVersion != null)
                    existing.OriginalDlssdVersion = detection.OriginalDlssdVersion;
                if (dlssgChanged || detection.OriginalDlssgVersion != null)
                    existing.OriginalDlssgVersion = detection.OriginalDlssgVersion;
                if (dlssnrChanged || detection.OriginalDlssnrVersion != null)
                    existing.OriginalDlssnrVersion = detection.OriginalDlssnrVersion;
                if (slChanged || detection.OriginalStreamlineVersion != null)
                    existing.OriginalStreamlineVersion = detection.OriginalStreamlineVersion;
            }
            else
            {
                _trustedPathCache[gameName] = new TrustedPathEntry
                {
                    DlssPath = detection.DlssPath, DlssdPath = detection.DlssdPath,
                    DlssgPath = detection.DlssgPath, DlssnrPath = detection.DlssnrPath,
                    StreamlineFolder = detection.StreamlineFolder,
                    ConfirmCount = 1,
                    CacheVersion = CurrentTrustedCacheVersion,
                    OriginalDlssVersion = detection.OriginalDlssVersion,
                    OriginalDlssdVersion = detection.OriginalDlssdVersion,
                    OriginalDlssgVersion = detection.OriginalDlssgVersion,
                    OriginalDlssnrVersion = detection.OriginalDlssnrVersion,
                    OriginalStreamlineVersion = detection.OriginalStreamlineVersion,
                };
            }
        }
        SaveTrustedCache();
    }

    /// <summary>Checks if all non-null paths in the entry are within the given root directory.</summary>
    private static bool PathsAreWithin(TrustedPathEntry entry, string root)
    {
        // Normalize to backslashes so mixed forward/backslash paths don't cause false mismatches
        var normalizedRoot = root.Replace('/', '\\').TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        var dlssPath = entry.DlssPath?.Replace('/', '\\');
        var dlssdPath = entry.DlssdPath?.Replace('/', '\\');
        var dlssgPath = entry.DlssgPath?.Replace('/', '\\');
        var dlssnrPath = entry.DlssnrPath?.Replace('/', '\\');
        var streamlineFolder = entry.StreamlineFolder?.Replace('/', '\\');

        // Cached before RHI skipped these mod-owned folders: scan again
        if (DlssStreamlineService.IsInModOwnedFolder(dlssPath) || DlssStreamlineService.IsInModOwnedFolder(dlssdPath)
            || DlssStreamlineService.IsInModOwnedFolder(dlssgPath) || DlssStreamlineService.IsInModOwnedFolder(dlssnrPath)
            || DlssStreamlineService.IsInModOwnedFolder(streamlineFolder))
            return false;

        if (dlssPath != null && !dlssPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
            return false;
        if (dlssdPath != null && !dlssdPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
            return false;
        if (dlssgPath != null && !dlssgPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
            return false;
        if (dlssnrPath != null && !dlssnrPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
            return false;
        if (streamlineFolder != null
            && !streamlineFolder.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(streamlineFolder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                              root.Replace('/', '\\').TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                              StringComparison.OrdinalIgnoreCase))
            return false;
        return true;
    }

    /// <summary>
    /// Forgets everything RHI remembers about one game's DLSS files (its "no DLSS" count and its trusted paths),
    /// so the next card build scans it from scratch. Full Refresh for one game (Refresh on the selected game).
    /// </summary>
    public void ForgetGame(string gameName)
    {
        bool hadSkip;
        lock (_scanSkipCacheLock)
        {
            EnsureScanCacheLoaded_Unlocked();
            hadSkip = _scanSkipCache!.Remove(gameName);
        }
        if (hadSkip) SaveScanCache();
        EnsureTrustedCacheLoaded();
        bool hadTrusted;
        lock (_trustedLock) hadTrusted = _trustedPathCache!.Remove(gameName);
        if (hadTrusted) SaveTrustedCache();
        CrashReporter.Log($"[DlssStreamlineService.ForgetGame] '{gameName}' — skip entry {(hadSkip ? "removed" : "none")}, trusted paths {(hadTrusted ? "removed" : "none")}");
    }

    /// <summary>Removes a game from the trusted path cache.</summary>
    public void InvalidateTrustedPath(string gameName)
    {
        EnsureTrustedCacheLoaded();
        bool removed;
        lock (_trustedLock) removed = _trustedPathCache!.Remove(gameName);
        if (removed) SaveTrustedCache();
    }

    private void EnsureTrustedCacheLoaded()
    {
        lock (_trustedLock)
        {
            if (_trustedPathCache != null) return;
            try
            {
                if (File.Exists(TrustedPathCachePath))
                {
                    var json = File.ReadAllText(TrustedPathCachePath);
                    _trustedPathCache = JsonSerializer.Deserialize<Dictionary<string, TrustedPathEntry>>(json,
                        s_caseInsensitiveJson)
                        ?? new(StringComparer.OrdinalIgnoreCase);
                }
                else _trustedPathCache = new(StringComparer.OrdinalIgnoreCase);
            }
            catch { _trustedPathCache = new(StringComparer.OrdinalIgnoreCase); }
        }
    }

    private void SaveTrustedCache()
    {
        if (Volatile.Read(ref _scanBatchDepth) > 0)
        {
            _trustedPathCacheDirty = true;
            return;
        }
        SaveTrustedCacheCore();
    }

    private void SaveTrustedCacheCore()
    {
        lock (_cacheSaveLock)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(TrustedPathCachePath)!);
                // Serialise under the cache's lock (other threads change it during the parallel scan);
                // the file write stays outside it.
                string json;
                lock (_trustedLock)
                    json = JsonSerializer.Serialize(_trustedPathCache, s_indentedJson);
                FileHelper.WriteAllTextAtomic(TrustedPathCachePath, json, "DlssStreamlineService.SaveTrustedCache");
            }
            catch (Exception ex) { CrashReporter.Log($"[DlssStreamlineService.SaveTrustedCache] Failed — {ex.Message}"); }
        }
    }

    public async Task<string?> EnsureNewestDlssCachedAsync()
    {
        var newest = _manifest?.Dlss?.FirstOrDefault();
        if (newest == null) return null;

        var cachedDir = Path.Combine(DlssCacheDir, newest.Version);
        var cachedDll = Path.Combine(cachedDir, DlssDllName);

        if (File.Exists(cachedDll))
            return cachedDll;

        // Download on-demand
        await DownloadAndCacheAsync(newest.Url, cachedDir, DlssDllName).ConfigureAwait(false);
        if (!File.Exists(cachedDll)) return null;
        RecordNewestCached("DLSS (nvngx_dlss.dll)", _manifest?.Dlss, DlssCacheDir, DlssDllName, false);
        return cachedDll;
    }

    /// <summary>
    /// Returns the cached path for the newest DLSS RR DLL, downloading if needed.
    /// </summary>
    public async Task<string?> EnsureNewestDlssdCachedAsync()
    {
        var newest = _manifest?.Dlssd?.FirstOrDefault();
        if (newest == null) return null;

        var cachedDir = Path.Combine(DlssdCacheDir, newest.Version);
        var cachedDll = Path.Combine(cachedDir, DlssdDllName);

        if (File.Exists(cachedDll))
            return cachedDll;

        await DownloadAndCacheAsync(newest.Url, cachedDir, DlssdDllName).ConfigureAwait(false);
        if (!File.Exists(cachedDll)) return null;
        RecordNewestCached("DLSS RR (nvngx_dlssd.dll)", _manifest?.Dlssd, DlssdCacheDir, DlssdDllName, false);
        return cachedDll;
    }

    /// <summary>
    /// Returns the cached path for the newest DLSS FG DLL, downloading if needed.
    /// </summary>
    public async Task<string?> EnsureNewestDlssgCachedAsync()
    {
        var newest = _manifest?.Dlssg?.FirstOrDefault();
        if (newest == null) return null;

        var cachedDir = Path.Combine(DlssgCacheDir, newest.Version);
        var cachedDll = Path.Combine(cachedDir, DlssgDllName);

        if (File.Exists(cachedDll))
            return cachedDll;

        await DownloadAndCacheAsync(newest.Url, cachedDir, DlssgDllName).ConfigureAwait(false);
        if (!File.Exists(cachedDll)) return null;
        RecordNewestCached("DLSS FG (nvngx_dlssg.dll)", _manifest?.Dlssg, DlssgCacheDir, DlssgDllName, false);
        return cachedDll;
    }

    /// <summary>
    /// Returns the cached path for the newest DLSS NR DLL, downloading if needed.
    /// </summary>
    public async Task<string?> EnsureNewestDlssnrCachedAsync()
    {
        var newest = _manifest?.Dlssnr?.FirstOrDefault();
        if (newest == null) return null;

        var cachedDir = Path.Combine(DlssnrCacheDir, SanitizeVersionForPath(newest.Version));
        var cachedDll = Path.Combine(cachedDir, DlssnrDllName);

        if (File.Exists(cachedDll))
            return cachedDll;

        await DownloadAndCacheAsync(newest.Url, cachedDir, DlssnrDllName).ConfigureAwait(false);
        if (!File.Exists(cachedDll)) return null;
        RecordNewestCached("DLSS NR (nvngx_dlssnr.dll)", _manifest?.Dlssnr, DlssnrCacheDir, DlssnrDllName, true);
        return cachedDll;
    }

    /// <summary>
    /// Returns the cached path for a specific DLSS NR DLL version (e.g. "310.8.2"), downloading if needed.
    /// Returns null if the version is not in the manifest or download fails.
    /// </summary>
    public async Task<string?> EnsureSpecificDlssnrCachedAsync(string version)
    {
        var entry = FindDlssnrEntry(version);
        if (entry == null)
        {
            CrashReporter.Log($"[DlssStreamlineService.EnsureSpecificDlssnrCachedAsync] Version '{version}' not found in manifest");
            return null;
        }

        var cachedDir = Path.Combine(DlssnrCacheDir, SanitizeVersionForPath(version));
        var cachedDll = Path.Combine(cachedDir, DlssnrDllName);

        if (File.Exists(cachedDll))
            return cachedDll;

        await DownloadAndCacheAsync(entry.Url, cachedDir, DlssnrDllName).ConfigureAwait(false);
        return File.Exists(cachedDll) ? cachedDll : null;
    }

    /// <inheritdoc />
    public async Task<string?> EnsureNewestStreamlineCachedAsync()
    {
        var newest = _manifest?.Streamline?.FirstOrDefault();
        if (newest == null) return null;

        var cachedDir = Path.Combine(StreamlineCacheDir, newest.Version);
        var indicator = Path.Combine(cachedDir, StreamlineIndicator);
        var fallback  = Path.Combine(cachedDir, "sl.common.dll");

        if (File.Exists(indicator) || File.Exists(fallback))
            return cachedDir;

        await DownloadAndCacheStreamlineAsync(newest.Url, cachedDir).ConfigureAwait(false);
        if (!File.Exists(indicator) && !File.Exists(fallback)) return null;
        RecordNewestCached("Streamline", _manifest?.Streamline, StreamlineCacheDir, StreamlineIndicator, false);
        return cachedDir;
    }

    /// <summary>
    /// Update History entry when the newest manifest version has just been cached: the previous
    /// version is the newest older manifest entry that is still cached. Nothing cached before = first download, not recorded.
    /// </summary>
    private static void RecordNewestCached(string componentName, List<DlssManifestEntry>? entries,
        string cacheDir, string markerFile, bool sanitizeDir)
    {
        if (entries == null || entries.Count == 0) return;
        string? previous = null;
        try
        {
            previous = entries.Skip(1).FirstOrDefault(e => !string.IsNullOrEmpty(e.Version) && File.Exists(Path.Combine(cacheDir,
                sanitizeDir ? SanitizeVersionForPath(e.Version) : e.Version, markerFile)))?.Version;
        }
        catch (ArgumentException ex)
        {
            CrashReporter.Log($"[DlssStreamlineService.RecordNewestCached] {componentName}: could not read the cache — {ex.Message}");
        }
        UpdateHistory.Record("DLSS", componentName, previous, entries[0].Version);
    }
}

// ── Manifest data model ───────────────────────────────────────────────────────

public class DlssManifestData
{
    public List<DlssManifestEntry>? Dlss { get; set; }
    public List<DlssManifestEntry>? Dlssd { get; set; }
    public List<DlssManifestEntry>? Dlssg { get; set; }
    public List<DlssManifestEntry>? Dlssnr { get; set; }
    public List<DlssManifestEntry>? Streamline { get; set; }

    /// <summary>Dev-only DLSS SR versions (only shown when unlock.txt is present).</summary>
    public List<DlssManifestEntry>? DlssDev { get; set; }
    /// <summary>Dev-only DLSS RR versions (only shown when unlock.txt is present).</summary>
    public List<DlssManifestEntry>? DlssdDev { get; set; }
    /// <summary>Dev-only DLSS FG versions (only shown when unlock.txt is present).</summary>
    public List<DlssManifestEntry>? DlssgDev { get; set; }
    /// <summary>Dev-only DLSS NR versions (only shown when unlock.txt is present).</summary>
    public List<DlssManifestEntry>? DlssnrDev { get; set; }
    /// <summary>Dev-only Streamline versions (only shown when unlock.txt is present).</summary>
    public List<DlssManifestEntry>? StreamlineDev { get; set; }
}

public class DlssManifestEntry
{
    public string Version { get; set; } = "";
    public string Url { get; set; } = "";
}

public class TrustedPathEntry
{
    public string? DlssPath { get; set; }
    public string? DlssdPath { get; set; }
    public string? DlssgPath { get; set; }
    public string? DlssnrPath { get; set; }
    public string? StreamlineFolder { get; set; }
    public int ConfirmCount { get; set; }

    /// <summary>Schema version when this entry was written — used to force rescans when new DLL types are added.</summary>
    public int CacheVersion { get; set; }

    // Cached original/default versions (from .original backup or initial detection)
    public string? OriginalDlssVersion { get; set; }
    public string? OriginalDlssdVersion { get; set; }
    public string? OriginalDlssgVersion { get; set; }
    public string? OriginalDlssnrVersion { get; set; }
    public string? OriginalStreamlineVersion { get; set; }

    /// <summary>A copy to read outside the cache lock.</summary>
    internal TrustedPathEntry Clone() => (TrustedPathEntry)MemberwiseClone();
}
