using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RenoDXCommander.Models;
using SharpCompress.Archives;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

/// <summary>
/// Manages addon lifecycle: fetch, parse, download, update, deploy.
/// Mirrors ShaderPackService pattern.
/// </summary>
public class AddonPackService : IAddonPackService
{
    private static readonly string AddonsIniUrl =
        "https://raw.githubusercontent.com/crosire/reshade-shaders/list/Addons.ini";

    private static readonly string StagingDir =
        RhiPaths.Combine("addons");

    private static readonly string CachePath =
        RhiPaths.Combine("addons_cache.ini");

    private static readonly string VersionsJsonPath =
        Path.Combine(StagingDir, "versions.json");

    private static readonly string DeploymentsJsonPath =
        RhiPaths.Combine("addon_deployments.json");

    private static readonly string CustomAddonsDir =
        RhiPaths.Combine("Custom", "Addons");

    private readonly HttpClient _http;
    private List<AddonEntry> _basePacks = new();
    private List<AddonEntry> _packs = new();
    private readonly SemaphoreSlim _downloadLock = new(1, 1);
    private readonly object _ensureLock = new();
    private Task? _ensureTask;
    private DateTime _lastCheckedUtc;
    private string? _addonsIniEtag;
    private static readonly TimeSpan EnsureFreshFor = TimeSpan.FromSeconds(60);

    // RenoDX DevKit addon — injected alongside Addons.ini entries
    private static readonly AddonEntry RenoDxDevKitEntry = new(
        SectionId: "renodx-devkit",
        PackageName: "RenoDX DevKit",
        PackageDescription: N("RenoDX development tools addon for ReShade"),
        DownloadUrl: null,
        DownloadUrl32: "https://github.com/clshortfuse/renodx/releases/download/snapshot/renodx-devkit.addon32",
        DownloadUrl64: "https://github.com/clshortfuse/renodx/releases/download/snapshot/renodx-devkit.addon64",
        RepositoryUrl: "https://github.com/clshortfuse/renodx",
        EffectInstallPath: null);

    // RenoDX DLSS5 addon — enables Neural Rendering support in RenoDX mods
    private static readonly AddonEntry Renodx5Entry = new(
        SectionId: "renodx-dlss5",
        PackageName: "DLSS5 Tool",
        PackageDescription: N("Enables DLSS Neural Rendering in any DLSS-compatible game. Supports RTX 20, 30, 40 and 50 Series GPUs. RHI automatically deploys nvngx_dlssnr.dll to the game folder alongside this addon."),
        DownloadUrl: null,
        DownloadUrl32: null,
        DownloadUrl64: null,
        RepositoryUrl: "https://discord.com/channels/1408098019194310818/1543802634991968366",
        EffectInstallPath: null,
        DeployFileName: "renodx-dlss5",
        HideFromPicker: true);

    // ShortFuse SF variant — DX12/DX11/DX9 support, co-deploys full DLSS+Streamline stack
    private static readonly AddonEntry Renodx5SfEntry = new(
        SectionId: "renodx-dlss-sf",
        PackageName: "DLSS Tool (ShortFuse)",
        PackageDescription: N("ShortFuse's DLSS5 addon. Supports DX12, DX11 and DX9. For non-DLSS games enable Load DLSS Libraries and set Hook Method to On Present. Supports RTX 20-50 Series. Still WIP — fall back to DLSS5 Tool if you have issues."),
        DownloadUrl: null,
        DownloadUrl32: null,
        DownloadUrl64: null,
        RepositoryUrl: "https://discord.com/channels/1408098019194310818/1543975158937821315",
        EffectInstallPath: null,
        DeployFileName: "renodx-dlss",
        HideFromPicker: true);

    // DLSS Fix addon — fixes DLSS frame generation locking to 2× in Unreal Engine games
    private static readonly AddonEntry DlssFixEntry = new(
        SectionId: "renodx-dlssfix",
        PackageName: "DLSS Fix",
        PackageDescription: N("Makes ReShade draw on native game frames instead of frame gen frames. Also hides DLSS upscaling from ReShade."),
        DownloadUrl: "https://github.com/clshortfuse/renodx/releases/download/snapshot/renodx-dlssfix.addon64",
        DownloadUrl32: null,
        DownloadUrl64: "https://github.com/clshortfuse/renodx/releases/download/snapshot/renodx-dlssfix.addon64",
        RepositoryUrl: "https://github.com/clshortfuse/renodx/wiki/Mods#unreal-engine-",
        EffectInstallPath: null,
        DeployFileName: "renodx-dlssfix");

    /// <summary>Shared GitHub release client for release lookups (null only where none is supplied: plain requests).</summary>
    private readonly IGitHubReleaseClient? _releases;

    public AddonPackService(HttpClient http, IGitHubReleaseClient? releases = null)
    {
        _http = http;
        _releases = releases;
        try { Directory.CreateDirectory(StagingDir); } catch (Exception ex) { CrashReporter.Log($"[AddonPackService.ctor] Failed to create staging folder — {ex.Message}"); }
        try { Directory.CreateDirectory(CustomAddonsDir); } catch (Exception ex) { CrashReporter.Log($"[AddonPackService.ctor] Failed to create custom addons folder — {ex.Message}"); }

        // One-time migration: eagerly remove stale "RenoDX DLSS5.addon64" at construction time
        // so it can't be deployed before EnsureLatestAsync runs.
        try
        {
            var staleStaging = Path.Combine(StagingDir, "RenoDX DLSS5.addon64");
            if (File.Exists(staleStaging)) File.Delete(staleStaging);
            var staleCustom = Path.Combine(CustomAddonsDir, "RenoDX DLSS5.addon64");
            if (File.Exists(staleCustom)) File.Delete(staleCustom);
        }
        catch (Exception ex) { CrashReporter.Log($"[AddonPackService.ctor] Stale 'RenoDX DLSS5.addon64' cleanup failed — {ex.Message}"); }
    }

    // ── Public properties ─────────────────────────────────────────────────────────

    /// <inheritdoc />
    public IReadOnlyList<AddonEntry> AvailablePacks => _packs.AsReadOnly();

    /// <inheritdoc />
    public IReadOnlyList<string> DownloadedAddonNames
    {
        get
        {
            if (!Directory.Exists(StagingDir))
                return Array.Empty<string>();

            return Directory.EnumerateFiles(StagingDir)
                .Where(f =>
                {
                    var ext = Path.GetExtension(f);
                    return ext.Equals(".addon32", StringComparison.OrdinalIgnoreCase)
                        || ext.Equals(".addon64", StringComparison.OrdinalIgnoreCase);
                })
                .Select(f => Path.GetFileNameWithoutExtension(f))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList()
                .AsReadOnly();
        }
    }

    /// <inheritdoc />
    public bool IsDownloaded(string packageName)
    {
        // RenoDX DLSS5 is staged by Renodx5AddonService — check its staging dir directly
        if (packageName.Equals("RenoDX DLSS5", StringComparison.OrdinalIgnoreCase)
            || packageName.Equals("DLSS5 Tool", StringComparison.OrdinalIgnoreCase))
        {
            var rdx5Service = App.Services.GetRequiredService<Renodx5AddonService>();
            return rdx5Service.IsStagingReady;
        }

        // DLSS Tool (ShortFuse) — check SF staging
        if (packageName.Equals("DLSS Tool (ShortFuse)", StringComparison.OrdinalIgnoreCase))
        {
            var rdx5Service = App.Services.GetRequiredService<Renodx5AddonService>();
            return rdx5Service.IsSfStagingReady;
        }

        if (!Directory.Exists(StagingDir))
            return false;

        var safeName = SanitizeFileName(packageName);
        return File.Exists(Path.Combine(StagingDir, safeName + ".addon32"))
            || File.Exists(Path.Combine(StagingDir, safeName + ".addon64"));
    }

    /// <inheritdoc />
    public string? GetVersionLabel(string sectionId)
    {
        if (sectionId.Equals("renodx-dlss5", StringComparison.OrdinalIgnoreCase))
        {
            var rdx5Service = App.Services.GetRequiredService<Renodx5AddonService>();
            var v = rdx5Service.StagedVersion;
            return string.IsNullOrEmpty(v) ? null : $"v{v}";
        }
        if (sectionId.Equals("renodx-dlss-sf", StringComparison.OrdinalIgnoreCase))
        {
            var rdx5Service = App.Services.GetRequiredService<Renodx5AddonService>();
            var v = rdx5Service.SfStagedVersion;
            return string.IsNullOrEmpty(v) ? null : $"v{v}";
        }
        // Generic fallback: version stored in versions.json after first download (covers releaseApiUrl addons)
        var pack = _packs.FirstOrDefault(e => e.SectionId.Equals(sectionId, StringComparison.OrdinalIgnoreCase));
        if (pack != null)
        {
            var v = LoadAddonVersion(pack.PackageName);
            return string.IsNullOrEmpty(v) ? null : (v.StartsWith("v", StringComparison.OrdinalIgnoreCase) ? v : $"v{v}");
        }
        return null;
    }

    /// <inheritdoc />
    public void RemoveAddon(string packageName)
    {
        var safeName = SanitizeFileName(packageName);
        var file32 = Path.Combine(StagingDir, safeName + ".addon32");
        var file64 = Path.Combine(StagingDir, safeName + ".addon64");

        try
        {
            if (File.Exists(file32)) File.Delete(file32);
            if (File.Exists(file64)) File.Delete(file64);

            // Remove from version tracking
            var versions = LoadVersions();
            if (versions.Remove(packageName))
                SaveVersions(versions);

            CrashReporter.Log($"[AddonPackService.RemoveAddon] Removed '{packageName}' from staging.");
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[AddonPackService.RemoveAddon] Failed for '{packageName}' — {ex.Message}");
        }
    }

    // ── Core fetch / parse / cache ────────────────────────────────────────────────

    /// <inheritdoc />
    public Task EnsureLatestAsync() => EnsureLatestAsync(forceRefresh: false);

    /// <summary>
    /// Coalesces concurrent fetches and skips redundant network requests within a 60 s freshness window
    /// unless <paramref name="forceRefresh"/> is true or the disk cache is missing.
    /// </summary>
    public Task EnsureLatestAsync(bool forceRefresh)
    {
        lock (_ensureLock)
        {
            if (_ensureTask != null && !_ensureTask.IsCompleted)
                return _ensureTask;
            if (!forceRefresh && _packs.Count > 0 && DateTime.UtcNow - _lastCheckedUtc < EnsureFreshFor && File.Exists(CachePath))
                return Task.CompletedTask;
            _ensureTask = EnsureLatestCoreAsync();
            return _ensureTask;
        }
    }

    private async Task EnsureLatestCoreAsync()
    {
        try
        {
            await EnsureLatestCoreInnerAsync().ConfigureAwait(false);
        }
        finally
        {
            lock (_ensureLock) _ensureTask = null;
        }
    }

    private async Task EnsureLatestCoreInnerAsync()
    {
        // One-time migration: remove stale "RenoDX DLSS5.addon64" and spurious "renodx-dlss5.addon64"
        // Guarded by a marker file so subsequent launches / refreshes skip parsing game_library.json & scanning folders.
        var migrationMarker = Path.Combine(StagingDir, ".dlss5_cleanup_v1.done");
        if (!File.Exists(migrationMarker))
        {
        try
        {
            const string staleName = "RenoDX DLSS5.addon64";
            var staleStaging = Path.Combine(StagingDir, staleName);
            if (File.Exists(staleStaging))
            {
                File.Delete(staleStaging);
                CrashReporter.Log("[AddonPackService] Deleted stale 'RenoDX DLSS5.addon64' from staging");
            }
            var versions = LoadVersions();
            if (versions.Remove("RenoDX DLSS5")) SaveVersions(versions);

            // Also remove from any game folder it may have been deployed to
            var deployments = LoadDeployments();
            bool deploymentsChanged = false;
            foreach (var (path, files) in deployments)
            {
                if (!files.Contains(staleName)) continue;
                var gameFile = Path.Combine(path, staleName);
                try { if (File.Exists(gameFile)) { File.Delete(gameFile); CrashReporter.Log($"[AddonPackService] Removed stale '{staleName}' from '{path}'"); } } catch (Exception ex) { CrashReporter.Log($"[AddonPackService.EnsureLatestAsync] Failed to remove stale '{staleName}' from '{path}' — {ex.Message}"); }
                files.Remove(staleName);
                deploymentsChanged = true;
            }
            if (deploymentsChanged) SaveDeployments(deployments);

            // Also scan the library for any game folders that have the stale file but weren't tracked
            try
            {
                var libPath = RhiPaths.Combine("game_library.json");
                if (File.Exists(libPath))
                {
                    var libJson = File.ReadAllText(libPath);
                    using var libDoc = System.Text.Json.JsonDocument.Parse(libJson);
                    var allPaths = new List<string>();
                    if (libDoc.RootElement.TryGetProperty("Games", out var games))
                        foreach (var g in games.EnumerateArray())
                            if (g.TryGetProperty("InstallPath", out var p) && !string.IsNullOrEmpty(p.GetString()))
                                allPaths.Add(p.GetString()!);
                    if (libDoc.RootElement.TryGetProperty("ManualGames", out var manual))
                        foreach (var g in manual.EnumerateArray())
                            if (g.TryGetProperty("InstallPath", out var p) && !string.IsNullOrEmpty(p.GetString()))
                                allPaths.Add(p.GetString()!);
                    foreach (var installPath in allPaths)
                    {
                        var staleGame = Path.Combine(installPath, staleName);
                        try { if (File.Exists(staleGame)) { File.Delete(staleGame); CrashReporter.Log($"[AddonPackService] Removed stale '{staleName}' from game folder '{installPath}'"); } } catch (Exception ex) { CrashReporter.Log($"[AddonPackService.EnsureLatestAsync] Failed to remove stale '{staleName}' from '{installPath}' — {ex.Message}"); }
                    }
                }
            }
            catch (Exception ex) { CrashReporter.Log($"[AddonPackService.EnsureLatestAsync] Library scan for stale addon failed — {ex.Message}"); }
        }
        catch (Exception ex) { CrashReporter.Log($"[AddonPackService] Stale file migration failed — {ex.Message}"); }

        // One-time migration: remove spurious renodx-dlss5.addon64 from game folders where
        // NR is managed by ShortFuse or Feeder. These files were deployed globally via the
        // addon picker (before it was removed) and are redundant alongside a real NR install.
        // The guard in DeployAddonsForGame won't remove them because nvngx_dlssnr.dll is present.
        try
        {
            const string dlss5Addon = "renodx-dlss5.addon64";
            var deployments = LoadDeployments();
            bool deploymentsChanged = false;
            foreach (var (path, files) in deployments)
            {
                if (!files.Contains(dlss5Addon)) continue;
                // Only remove if NR is managed by ShortFuse — SF has its own renodx-dlss.addon64
                // and renodx-dlss5.addon64 is genuinely redundant there.
                // For Feeder, renodx-dlss5.addon64 IS the neural consumer — do NOT remove it.
                var manifest = Models.RhiInstallManifest.Read(path);
                var nrMethod = manifest?.NrMethod;
                bool nrSectionOwnsGame = string.Equals(nrMethod, "ShortFuse", StringComparison.OrdinalIgnoreCase);
                if (!nrSectionOwnsGame) continue;
                var gameFile = Path.Combine(path, dlss5Addon);
                try { if (File.Exists(gameFile)) { File.Delete(gameFile); CrashReporter.Log($"[AddonPackService] Removed spurious '{dlss5Addon}' (NR={nrMethod}) from '{path}'"); } } catch (Exception ex) { CrashReporter.Log($"[AddonPackService.EnsureLatestAsync] Failed to remove spurious '{dlss5Addon}' from '{path}' — {ex.Message}"); }
                files.Remove(dlss5Addon);
                deploymentsChanged = true;
            }
            if (deploymentsChanged) SaveDeployments(deployments);
        }
        catch (Exception ex) { CrashReporter.Log($"[AddonPackService] DLSS5 spurious addon cleanup failed — {ex.Message}"); }

        try { Directory.CreateDirectory(StagingDir); File.WriteAllText(migrationMarker, "1"); }
        catch (Exception ex) { CrashReporter.Log($"[AddonPackService] Failed to write migration marker — {ex.Message}"); }
        }

        await _downloadLock.WaitAsync();
        try
        {
        List<AddonEntry>? parsed = null;

        try
        {
            CrashReporter.Log("[AddonPackService.EnsureLatestAsync] Fetching Addons.ini...");
            using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            using var req = new HttpRequestMessage(HttpMethod.Get, AddonsIniUrl);
            if (!string.IsNullOrEmpty(_addonsIniEtag) && File.Exists(CachePath)
                && System.Net.Http.Headers.EntityTagHeaderValue.TryParse(_addonsIniEtag, out var parsedEtag))
                req.Headers.IfNoneMatch.Add(parsedEtag);

            using var resp = await _http.SendAsync(req, timeoutCts.Token).ConfigureAwait(false);
            if (resp.StatusCode == System.Net.HttpStatusCode.NotModified && File.Exists(CachePath))
            {
                _lastCheckedUtc = DateTime.UtcNow;
                if (_packs.Count > 0)
                {
                    CrashReporter.Log("[AddonPackService.EnsureLatestAsync] Addons.ini unchanged (304 Not Modified).");
                    return;
                }
                var cachedIni = await File.ReadAllTextAsync(CachePath, timeoutCts.Token).ConfigureAwait(false);
                parsed = AddonsIniParser.Parse(cachedIni,
                    warning => CrashReporter.Log($"[AddonPackService] Cache parse warning: {warning}"));
            }
            else
            {
                resp.EnsureSuccessStatusCode();
                var iniContent = await resp.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
                _addonsIniEtag = resp.Headers.ETag?.ToString();

                parsed = AddonsIniParser.Parse(iniContent,
                    warning => CrashReporter.Log($"[AddonPackService] Parse warning: {warning}"));

                // Cache the raw INI content for offline fallback (skip rewrite when byte-identical)
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(CachePath)!);
                    bool unchanged = File.Exists(CachePath)
                        && string.Equals(await File.ReadAllTextAsync(CachePath).ConfigureAwait(false), iniContent, StringComparison.Ordinal);
                    if (!unchanged)
                    {
                        FileHelper.WriteAllTextAtomic(CachePath, iniContent, "AddonPackService.EnsureLatestAsync");
                        CrashReporter.Log("[AddonPackService.EnsureLatestAsync] Cached Addons.ini to disk.");
                    }
                }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[AddonPackService.EnsureLatestAsync] Failed to write cache — {ex.Message}");
                }
                _lastCheckedUtc = DateTime.UtcNow;
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[AddonPackService.EnsureLatestAsync] Fetch failed — {ex.Message}");

            // Fall back to cached file
            if (File.Exists(CachePath))
            {
                try
                {
                    CrashReporter.Log("[AddonPackService.EnsureLatestAsync] Falling back to cached Addons.ini.");
                    var cachedContent = await File.ReadAllTextAsync(CachePath);
                    parsed = AddonsIniParser.Parse(cachedContent,
                        warning => CrashReporter.Log($"[AddonPackService] Cache parse warning: {warning}"));
                }
                catch (Exception cacheEx)
                {
                    CrashReporter.Log($"[AddonPackService.EnsureLatestAsync] Cache read failed — {cacheEx.Message}");
                }
            }
        }

        parsed ??= new List<AddonEntry>();

        // Insert RenoDX DLSS5 entry at top (above Addons.ini entries including RenoDX Upgrade)
        // Download URL is null here — the file is managed by Renodx5AddonService from staging.
        // The addon picker deploys from %LocalAppData%\RHI\rdx5\ via the service, not via URL.
        if (!parsed.Any(e => e.SectionId.Equals(Renodx5Entry.SectionId, StringComparison.OrdinalIgnoreCase)))
            parsed.Insert(0, Renodx5Entry);

        // Insert SF variant immediately after DLSS5 Tool
        if (!parsed.Any(e => e.SectionId.Equals(Renodx5SfEntry.SectionId, StringComparison.OrdinalIgnoreCase)))
        {
            int rdx5Idx = parsed.FindIndex(e => e.SectionId.Equals(Renodx5Entry.SectionId, StringComparison.OrdinalIgnoreCase));
            parsed.Insert(rdx5Idx >= 0 ? rdx5Idx + 1 : 1, Renodx5SfEntry);
        }

        // Append RenoDX DevKit entry (always present)
        if (!parsed.Any(e => e.PackageName.Equals(RenoDxDevKitEntry.PackageName, StringComparison.OrdinalIgnoreCase)))
            parsed.Add(RenoDxDevKitEntry);

        // Append DLSS Fix entry (always present)
        if (!parsed.Any(e => e.PackageName.Equals(DlssFixEntry.PackageName, StringComparison.OrdinalIgnoreCase)))
            parsed.Add(DlssFixEntry);

        _basePacks = parsed;
        _packs = new List<AddonEntry>(parsed);
        CrashReporter.Log($"[AddonPackService.EnsureLatestAsync] Loaded {_packs.Count} addon entries.");
        }
        finally { _downloadLock.Release(); }
    }

    // ── Manifest-driven addon overrides ───────────────────────────────────────────

    /// <summary>
    /// Applies manifest overrides to the loaded addon pack list.
    /// Can add new addons, override fields on existing ones, or disable addons entirely.
    /// Call after EnsureLatestAsync has populated _packs from Addons.ini.
    /// </summary>
    public void ApplyManifestOverrides(RemoteManifest? manifest)
    {
        var baseList = _basePacks.Count > 0 ? _basePacks : _packs;
        if (manifest?.AddonPacks == null || manifest.AddonPacks.Count == 0)
        {
            if (_basePacks.Count > 0)
                _packs = new List<AddonEntry>(_basePacks);
            return;
        }

        var merged = new List<AddonEntry>(baseList);

        foreach (var (id, entry) in manifest.AddonPacks)
        {
            // disabled → remove from list
            if (entry.Disabled == true)
            {
                merged.RemoveAll(p => p.SectionId.Equals(id, StringComparison.OrdinalIgnoreCase));
                continue;
            }

            var existingIdx = merged.FindIndex(p => p.SectionId.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (existingIdx >= 0)
            {
                // Override non-null fields on existing entry
                var existing = merged[existingIdx];
                merged[existingIdx] = existing with
                {
                    PackageName = entry.PackageName ?? existing.PackageName,
                    PackageDescription = entry.Description ?? existing.PackageDescription,
                    DownloadUrl = entry.DownloadUrl ?? existing.DownloadUrl,
                    DownloadUrl32 = entry.DownloadUrl32 ?? existing.DownloadUrl32,
                    DownloadUrl64 = entry.DownloadUrl64 ?? existing.DownloadUrl64,
                    RepositoryUrl = entry.RepositoryUrl ?? existing.RepositoryUrl,
                    EffectInstallPath = entry.EffectInstallPath ?? existing.EffectInstallPath,
                    DeployFileName = entry.DeployFileName ?? existing.DeployFileName,
                    ReleaseApiUrl = entry.ReleaseApiUrl ?? existing.ReleaseApiUrl,
                };
            }
            else
            {
                // New addon from manifest — requires at minimum a PackageName and at least one URL
                if (string.IsNullOrEmpty(entry.PackageName))
                    continue;
                if (string.IsNullOrEmpty(entry.DownloadUrl) && string.IsNullOrEmpty(entry.DownloadUrl32) && string.IsNullOrEmpty(entry.DownloadUrl64) && string.IsNullOrEmpty(entry.ReleaseApiUrl))
                    continue;

                merged.Insert(0, new AddonEntry(
                    SectionId: id,
                    PackageName: entry.PackageName,
                    PackageDescription: entry.Description,
                    DownloadUrl: entry.DownloadUrl,
                    DownloadUrl32: entry.DownloadUrl32,
                    DownloadUrl64: entry.DownloadUrl64,
                    RepositoryUrl: entry.RepositoryUrl,
                    EffectInstallPath: entry.EffectInstallPath,
                    DeployFileName: entry.DeployFileName,
                    ReleaseApiUrl: entry.ReleaseApiUrl
                ));
            }
        }

        _packs = merged;

        // Mark NR-specific addons as hidden from the picker — they are installed via
        // the Neural Rendering section and Extras section, not the addon picker.
        var pickerHiddenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "renodx-dlss5", "renodx-dlss-sf", "mfgunlock", "dlss5-feed", "dlss5-dx11-bridge",
            "bfi-presenter", // installed per game from Extras (BfiPresenterService), never as an add-on for every game
        };
        for (int i = 0; i < _packs.Count; i++)
        {
            if (pickerHiddenIds.Contains(_packs[i].SectionId) && !_packs[i].HideFromPicker)
                _packs[i] = _packs[i] with { HideFromPicker = true };
        }

        // Always keep renodx-dlss5 at the top of the list regardless of manifest insertion order
        var rdx5Idx = _packs.FindIndex(p => p.SectionId.Equals("renodx-dlss5", StringComparison.OrdinalIgnoreCase));
        if (rdx5Idx > 0)
        {
            var rdx5Entry = _packs[rdx5Idx];
            _packs.RemoveAt(rdx5Idx);
            _packs.Insert(0, rdx5Entry);
        }

        // Keep SF variant immediately after DLSS5 Tool
        var sfIdx = _packs.FindIndex(p => p.SectionId.Equals("renodx-dlss-sf", StringComparison.OrdinalIgnoreCase));
        var rdx5FinalIdx = _packs.FindIndex(p => p.SectionId.Equals("renodx-dlss5", StringComparison.OrdinalIgnoreCase));
        if (sfIdx >= 0 && sfIdx != rdx5FinalIdx + 1)
        {
            var sfEntry = _packs[sfIdx];
            _packs.RemoveAt(sfIdx);
            _packs.Insert(rdx5FinalIdx + 1, sfEntry);
        }

        CrashReporter.Log($"[AddonPackService.ApplyManifestOverrides] Applied {manifest.AddonPacks.Count} override(s), {_packs.Count} addons active.");
    }

    // ── Download, deploy and update ───────────────────────────────────────────────

    /// <inheritdoc />
    public async Task DownloadAddonAsync(AddonEntry entry, IProgress<(string msg, double pct)>? progress = null, string? versionOverride = null)
    {
        try
        {
            Directory.CreateDirectory(StagingDir);
            var safeName = SanitizeFileName(entry.PackageName);

            // RenoDX DLSS5 is managed by Renodx5AddonService — route to that service
            if (entry.SectionId.Equals("renodx-dlss5", StringComparison.OrdinalIgnoreCase)
                || entry.PackageName.Equals("DLSS5 Tool", StringComparison.OrdinalIgnoreCase))
            {
                progress?.Report((L("Downloading RenoDX DLSS5 addon..."), 10));
                var rdx5Service = App.Services.GetRequiredService<Renodx5AddonService>();
                await rdx5Service.EnsureStagingAsync(progress).ConfigureAwait(false);
                if (!rdx5Service.IsStagingReady)
                {
                    CrashReporter.Log("[AddonPackService.DownloadAddonAsync] RenoDX DLSS5 staging not ready after EnsureStaging");
                    progress?.Report((L("RenoDX DLSS5 download failed"), 0));
                }
                return;
            }

            // SF variant — route to Renodx5AddonService.EnsureSfStagingAsync
            if (entry.SectionId.Equals("renodx-dlss-sf", StringComparison.OrdinalIgnoreCase))
            {
                progress?.Report((L("Downloading DLSS Tool (ShortFuse)..."), 10));
                var rdx5Service = App.Services.GetRequiredService<Renodx5AddonService>();
                await rdx5Service.EnsureSfStagingAsync(progress).ConfigureAwait(false);
                if (!rdx5Service.IsSfStagingReady)
                {
                    CrashReporter.Log("[AddonPackService.DownloadAddonAsync] SF staging not ready after EnsureStaging");
                    progress?.Report((L("DLSS Tool (ShortFuse) download failed"), 0));
                }
                return;
            }

            // Collect URLs to download
            var downloads = new List<(string url, string extension)>();

            // If releaseApiUrl is set, resolve the actual asset URL + version tag dynamically
            if (!string.IsNullOrEmpty(entry.ReleaseApiUrl))
            {
                var (resolvedUrl64, resolvedUrl32, resolvedTag) = await ResolveDownloadUrlFromApiAsync(entry.ReleaseApiUrl).ConfigureAwait(false);
                if (resolvedUrl64 == null && resolvedUrl32 == null)
                {
                    CrashReporter.Log($"[AddonPackService.DownloadAddonAsync] Could not resolve asset URL from API for '{entry.PackageName}'");
                    progress?.Report((L("❌ Failed to resolve download URL for {0}", entry.PackageName), 0));
                    return;
                }
                versionOverride ??= resolvedTag;
                if (resolvedUrl64 != null) downloads.Add((resolvedUrl64, ClassifyUrlExtension(resolvedUrl64)));
                if (resolvedUrl32 != null) downloads.Add((resolvedUrl32, ".addon32"));
            }
            else if (!string.IsNullOrEmpty(entry.DownloadUrl32) && !string.IsNullOrEmpty(entry.DownloadUrl64))
            {
                // Both 32/64 variants provided
                downloads.Add((entry.DownloadUrl32, ".addon32"));
                downloads.Add((entry.DownloadUrl64, ".addon64"));
            }
            else if (!string.IsNullOrEmpty(entry.DownloadUrl32))
            {
                downloads.Add((entry.DownloadUrl32, ".addon32"));
            }
            else if (!string.IsNullOrEmpty(entry.DownloadUrl64))
            {
                downloads.Add((entry.DownloadUrl64, ".addon64"));
            }
            else if (!string.IsNullOrEmpty(entry.DownloadUrl))
            {
                // Single URL — determine extension from URL or default to .addon64
                var ext = ClassifyUrlExtension(entry.DownloadUrl);
                downloads.Add((entry.DownloadUrl, ext));
            }

            if (downloads.Count == 0)
            {
                CrashReporter.Log($"[AddonPackService.DownloadAddonAsync] No download URLs for '{entry.PackageName}'");
                return;
            }

            // Use the caller-provided version if available (avoids ETag drift for /latest/ URLs)
            string? versionToken = versionOverride;
            bool anySucceeded = false;

            for (int i = 0; i < downloads.Count; i++)
            {
                var (url, ext) = downloads[i];
                var pctBase = (double)i / downloads.Count * 100;
                var pctRange = 100.0 / downloads.Count;

                progress?.Report((L("Downloading {0}...", entry.PackageName), pctBase));
                CrashReporter.Log($"[AddonPackService.DownloadAddonAsync] Downloading '{entry.PackageName}' from {url}");

                try
                {
                    if (IsZipUrl(url))
                    {
                        // Download zip to temp, extract .addon32/.addon64 files
                        versionToken ??= await ResolveVersionToken(url);
                        await DownloadAndExtractZipAsync(url, safeName, progress, pctBase, pctRange);
                    }
                    else
                    {
                        // Direct .addon32/.addon64 save
                        versionToken ??= await ResolveVersionToken(url);
                        var destPath = Path.Combine(StagingDir, safeName + ext);
                        await DownloadFileAsync(url, destPath, entry.PackageName, progress, pctBase, pctRange);

                        // Persist OriginalName so the backfill check doesn't re-download every session
                        var originalName = Path.GetFileNameWithoutExtension(
                            Uri.UnescapeDataString(url.Split('/').Last().Split('?').First()));
                        if (!string.IsNullOrEmpty(originalName))
                        {
                            var vData = LoadVersions();
                            if (!vData.TryGetValue(entry.PackageName, out var vInfo))
                                vInfo = new AddonVersionInfo();
                            if (ext.Equals(".addon32", StringComparison.OrdinalIgnoreCase))
                                vInfo.OriginalName32 = originalName;
                            else
                                vInfo.OriginalName64 = originalName;
                            vData[entry.PackageName] = vInfo;
                            SaveVersions(vData);
                        }
                    }
                    anySucceeded = true;
                }
                catch (Exception urlEx)
                {
                    CrashReporter.Log($"[AddonPackService.DownloadAddonAsync] Failed for '{entry.PackageName}' url={url} — {urlEx.Message}. Continuing with remaining URLs.");
                }
            }

            if (!anySucceeded)
            {
                progress?.Report((L("❌ Download failed for {0}", entry.PackageName), 0));
                return;
            }

            // Track version
            versionToken ??= "unknown";
            SaveAddonVersion(entry.PackageName, versionToken, safeName);

            progress?.Report((L("{0} downloaded.", entry.PackageName), 100));
            CrashReporter.Log($"[AddonPackService.DownloadAddonAsync] '{entry.PackageName}' download complete. Version = {versionToken}");
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[AddonPackService.DownloadAddonAsync] Failed for '{entry.PackageName}' — {ex.Message}");
            progress?.Report((L("❌ Download failed: {0}", ex.Message), 0));
        }
    }

    /// <inheritdoc />
    public async Task CheckAndUpdateAllAsync()
    {
        var versions = LoadVersions();
        var downloadedNames = DownloadedAddonNames.ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Also include addons that are deployed to game folders but whose staging file was
        // deleted or never persisted (e.g. MFG Ada Unlock installed on a previous session).
        // Match deployed filenames against OriginalName64/32 in versions.json.
        var deployedOriginalNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var deploymentSnapshot = LoadDeployments();
        foreach (var (_, trackedFiles) in deploymentSnapshot)
        {
            foreach (var trackedFile in trackedFiles)
            {
                var nameNoExt = Path.GetFileNameWithoutExtension(trackedFile);
                deployedOriginalNames.Add(nameNoExt);
            }
        }
        foreach (var (pkgName, info) in versions)
        {
            if (deployedOriginalNames.Contains(info.OriginalName64 ?? "")
                || deployedOriginalNames.Contains(info.OriginalName32 ?? "")
                || deployedOriginalNames.Contains(SanitizeFileName(pkgName)))
            {
                downloadedNames.Add(SanitizeFileName(pkgName));
            }
        }

        if (downloadedNames.Count == 0)
        {
            CrashReporter.Log("[AddonPackService.CheckAndUpdateAllAsync] No downloaded addons to update.");
            return;
        }

        CrashReporter.Log($"[AddonPackService.CheckAndUpdateAllAsync] Checking {downloadedNames.Count} addon(s) for updates...");

        // Start every version lookup now so they run together; the loop below uses the results in order.
        var apiTasks  = new Dictionary<string, Task<(string? downloadUrl64, string? downloadUrl32, string? versionTag)>>(StringComparer.OrdinalIgnoreCase);
        var headTasks = new Dictionary<string, Task<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in downloadedNames)
        {
            var e = _packs.FirstOrDefault(p => SanitizeFileName(p.PackageName).Equals(name, StringComparison.OrdinalIgnoreCase));
            if (e == null) continue;
            if (!string.IsNullOrEmpty(e.ReleaseApiUrl))
                apiTasks[name] = ResolveDownloadUrlFromApiAsync(e.ReleaseApiUrl);
            else
            {
                var url = e.DownloadUrl64 ?? e.DownloadUrl32 ?? e.DownloadUrl;
                if (!string.IsNullOrEmpty(url)) headTasks[name] = ResolveVersionToken(url);
            }
        }

        foreach (var name in downloadedNames)
        {
            // Find matching AddonEntry in AvailablePacks
            var entry = _packs.FirstOrDefault(e =>
                SanitizeFileName(e.PackageName).Equals(name, StringComparison.OrdinalIgnoreCase));

            if (entry == null)
            {
                CrashReporter.Log($"[AddonPackService.CheckAndUpdateAllAsync] No matching pack entry for '{name}', skipping.");
                continue;
            }

            try
            {
                // Pick a representative URL for version resolution
                // For API-based addons, resolve the version tag from the GitHub API
                string remoteVersion;
                if (!string.IsNullOrEmpty(entry.ReleaseApiUrl))
                {
                    var (_, _, tag) = await apiTasks[name].ConfigureAwait(false);
                    if (tag == null)
                    {
                        CrashReporter.Log($"[AddonPackService.CheckAndUpdateAllAsync] Could not resolve version from API for '{entry.PackageName}', skipping.");
                        continue;
                    }
                    remoteVersion = tag;
                }
                else
                {
                    var versionUrl = entry.DownloadUrl64
                        ?? entry.DownloadUrl32
                        ?? entry.DownloadUrl;

                    if (string.IsNullOrEmpty(versionUrl))
                    {
                        CrashReporter.Log($"[AddonPackService.CheckAndUpdateAllAsync] No download URL for '{entry.PackageName}', skipping.");
                        continue;
                    }

                    remoteVersion = await headTasks[name];
                }
                var storedVersion = versions.TryGetValue(entry.PackageName, out var info)
                    ? info.Version
                    : null;

                if (string.Equals(remoteVersion, storedVersion, StringComparison.Ordinal))
                {
                    // Check if OriginalName is missing — if so, re-download to capture it
                    // API-based addons always download a zip, so check them unconditionally
                    bool isZipBased = !string.IsNullOrEmpty(entry.ReleaseApiUrl)
                        || (entry.DownloadUrl64 ?? entry.DownloadUrl32 ?? entry.DownloadUrl ?? "").Contains(".zip", StringComparison.OrdinalIgnoreCase);
                    var needsNameBackfill = info != null
                        && string.IsNullOrEmpty(info.OriginalName64)
                        && string.IsNullOrEmpty(info.OriginalName32)
                        && isZipBased;

                    if (needsNameBackfill)
                    {
                        CrashReporter.Log($"[AddonPackService.CheckAndUpdateAllAsync] '{entry.PackageName}' is current but missing OriginalName — re-downloading to capture filename.");
                        await _downloadLock.WaitAsync();
                        try { await DownloadAddonAsync(entry, versionOverride: storedVersion); }
                        finally { _downloadLock.Release(); }
                    }
                    else
                    {
                        CrashReporter.Log($"[AddonPackService.CheckAndUpdateAllAsync] '{entry.PackageName}' is up to date (version: {storedVersion}).");
                    }
                    continue;
                }

                // If remote version resolved to "unknown" (HEAD failed), skip — don't overwrite a valid stored version with unknown
                if (remoteVersion == "unknown")
                {
                    CrashReporter.Log($"[AddonPackService.CheckAndUpdateAllAsync] '{entry.PackageName}' remote version resolved to 'unknown' — skipping update to avoid false update.");
                    continue;
                }
                // If stored version is "unknown" and remote is now valid, allow re-download to establish a baseline
                CrashReporter.Log($"[AddonPackService.CheckAndUpdateAllAsync] Update available for '{entry.PackageName}': {storedVersion} → {remoteVersion}. Downloading...");

                await _downloadLock.WaitAsync();
                try { await DownloadAddonAsync(entry, versionOverride: remoteVersion); }
                finally { _downloadLock.Release(); }
                CrashReporter.Log($"[AddonPackService.CheckAndUpdateAllAsync] '{entry.PackageName}' updated to {remoteVersion}.");
                App.Services.GetRequiredService<IUpdateLogService>().Record(new Models.UpdateLogEntry
                {
                    Timestamp     = DateTime.UtcNow,
                    Category      = "Addon",
                    ComponentName = entry.PackageName,
                    OldVersion    = storedVersion,
                    NewVersion    = remoteVersion,
                });

                // Auto-redeploy the updated file to all game folders that have it installed.
                // Without this, the staged file is updated but game folders keep the old version
                // until the user manually reinstalls (reported as "update shows as latest but wasn't").
                RedeployToTrackedGames(entry, onlyIfStale: false);
            }
            catch (Exception ex)
            {
                // Retain existing version on failure
                CrashReporter.Log($"[AddonPackService.CheckAndUpdateAllAsync] Update failed for '{entry.PackageName}' — {ex.Message}. Retaining existing version.");
            }
        }

        // Catch-up pass: the redeploy above only runs in the session that downloads an update.
        // If a copy failed then (game running, file locked), the game kept the old addon forever
        // while RHI showed the new version. Refresh any tracked copy that differs from staging.
        foreach (var name in downloadedNames)
        {
            var entry = _packs.FirstOrDefault(e =>
                SanitizeFileName(e.PackageName).Equals(name, StringComparison.OrdinalIgnoreCase));
            if (entry != null) RedeployToTrackedGames(entry, onlyIfStale: true);
        }

        CrashReporter.Log("[AddonPackService.CheckAndUpdateAllAsync] Update check complete.");
    }

    /// <summary>
    /// Copies the staged addon over every tracked copy of it in game folders.
    /// Copies that no longer exist are skipped (the user removed them; never reinstall).
    /// With <paramref name="onlyIfStale"/>, copies already matching staging are left alone.
    /// A file RHI copied keeps the staged file's size and modified time, so comparing
    /// those two is enough to spot an outdated copy without reading either file.
    /// </summary>
    private int RedeployToTrackedGames(AddonEntry entry, bool onlyIfStale)
    {
        int redeployed = 0;
        try
        {
            var safeName = SanitizeFileName(entry.PackageName);
            var staged64 = Path.Combine(StagingDir, safeName + ".addon64");
            var staged32 = Path.Combine(StagingDir, safeName + ".addon32");

            // Deployed filenames that belong to this addon
            LoadVersions().TryGetValue(entry.PackageName, out var vInfo);
            var knownNames = new[] { safeName, vInfo?.OriginalName64, vInfo?.OriginalName32 }
                .Where(n => !string.IsNullOrEmpty(n))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var (gamePath, trackedFiles) in LoadDeployments())
            {
                foreach (var trackedFile in trackedFiles)
                {
                    if (!knownNames.Contains(Path.GetFileNameWithoutExtension(trackedFile))) continue;

                    var ext = Path.GetExtension(trackedFile);
                    string? staged = ext.Equals(".addon64", StringComparison.OrdinalIgnoreCase) ? staged64
                                   : ext.Equals(".addon32", StringComparison.OrdinalIgnoreCase) ? staged32
                                   : null;
                    if (staged == null || !File.Exists(staged)) continue;

                    var dest = FileHelper.SafeCombine(gamePath, trackedFile);
                    if (dest == null || !File.Exists(dest) || IsBridgeAddon(gamePath, dest)) continue;

                    try
                    {
                        if (onlyIfStale)
                        {
                            var s = new FileInfo(staged);
                            var d = new FileInfo(dest);
                            if (s.Length == d.Length && s.LastWriteTimeUtc == d.LastWriteTimeUtc) continue;
                        }
                        File.Copy(staged, dest, overwrite: true);
                        redeployed++;
                        if (onlyIfStale)
                            CrashReporter.Log($"[AddonPackService.RedeployToTrackedGames] Refreshed outdated '{trackedFile}' at '{gamePath}'");
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        CrashReporter.Log($"[AddonPackService.RedeployToTrackedGames] Could not update '{trackedFile}' at '{gamePath}' (will retry next launch) — {ex.Message}");
                    }
                }
            }
            if (redeployed > 0)
                CrashReporter.Log($"[AddonPackService.RedeployToTrackedGames] {(onlyIfStale ? "Caught up" : "Auto-redeployed")} '{entry.PackageName}' in {redeployed} game folder(s).");
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[AddonPackService.RedeployToTrackedGames] Pass failed for '{entry.PackageName}' — {ex.Message}");
        }
        return redeployed;
    }

    /// <inheritdoc />
    private bool IsPickerHiddenAddon(string packageName)
    {
        if (packageName.Equals("RenoDX DLSS5", StringComparison.OrdinalIgnoreCase)
            || packageName.Equals("DLSS5 Tool", StringComparison.OrdinalIgnoreCase)
            || packageName.Equals("renodx-dlss5", StringComparison.OrdinalIgnoreCase)
            || packageName.Equals("DLSS Tool (ShortFuse)", StringComparison.OrdinalIgnoreCase)
            || packageName.Equals("renodx-dlss-sf", StringComparison.OrdinalIgnoreCase)
            || packageName.Equals("MFG Ada Unlock", StringComparison.OrdinalIgnoreCase)
            || packageName.Equals("mfgunlock", StringComparison.OrdinalIgnoreCase)
            || packageName.Equals("DLSS5 Feeder", StringComparison.OrdinalIgnoreCase)
            || packageName.Equals("dlss5-feed", StringComparison.OrdinalIgnoreCase)
            || packageName.Equals("DLSS5 DX11 Bridge", StringComparison.OrdinalIgnoreCase)
            || packageName.Equals("dlss5-dx11-bridge", StringComparison.OrdinalIgnoreCase)
            || packageName.Equals("BFI Presenter", StringComparison.OrdinalIgnoreCase)
            || packageName.Equals("bfi-presenter", StringComparison.OrdinalIgnoreCase))
            return true;

        var entry = _packs.FirstOrDefault(p =>
            p.PackageName.Equals(packageName, StringComparison.OrdinalIgnoreCase)
            || p.SectionId.Equals(packageName, StringComparison.OrdinalIgnoreCase));
        return entry?.HideFromPicker == true;
    }

    private static bool IsBridgeFrontendName(string name) =>
        name.Equals(NrNexusBridgeInstall.Frontend(32), StringComparison.OrdinalIgnoreCase)
        || name.Equals(NrNexusBridgeInstall.Frontend(64), StringComparison.OrdinalIgnoreCase);

    // The receipt stays in the game root even if ReShade's AddonPath changes.
    // Borrowing an existing host does not change ownership of the frontend.
    internal static string? BridgeFrontendPath(string installPath)
    {
        string root = NrNexusBridgeInstall.InstalledRoot(installPath);
        if (NrNexusBridgeInstall.IsPresent(root))
        {
            try { return FileHelper.SafeCombine(root, NrNexusBridgeInstall.InstalledTarget(root).Front); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                CrashReporter.Log($"[AddonPackService.BridgeFrontendPath] Checking the install manifest instead — {ex.Message}");
            }
        }
        var tracked = RhiInstallManifest.GetComponentFiles(root, NrNexusService.Component)
            .FirstOrDefault(path => IsBridgeFrontendName(Path.GetFileName(path)));
        return FileHelper.SafeCombine(root, tracked);
    }

    internal static bool IsBridgeAddon(string installPath, string destination)
    {
        string name = Path.GetFileName(destination);
        bool frontend = IsBridgeFrontendName(name);
        if (!frontend && !name.Equals(NrNexusService.Addon64, StringComparison.OrdinalIgnoreCase)) return false;

        string path = Path.GetFullPath(destination, Path.GetFullPath(installPath));
        string folder = Path.GetDirectoryName(path)!;
        if (!frontend)
            return PeHeaderService.IsNexusCarrierFolder(folder) && AuxInstallService.HasBridgeReShade(folder);
        if (BridgeFrontendPath(installPath) is { } front)
            return path.Equals(front, StringComparison.OrdinalIgnoreCase);

        // Preserve an orphaned frontend when both ownership records are gone.
        return AuxInstallService.HasBridgeReShade(folder);
    }

    public int DeployAddonsForGame(string gameName, string installPath, bool is32Bit,
        bool useGlobalSet, List<string>? perGameSelection)
    {
        if (CrashReporter.VerboseLogging)
            CrashReporter.Log($"[AddonPackService.DeployAddonsForGame] gameName={gameName}, installPath={installPath}, is32Bit={is32Bit}, useGlobalSet={useGlobalSet}");
        if (SafeModeService.ShouldSkip(installPath, "Add-on deployment")) return 0;
        int copied = 0;

        // 1. Determine active addon selection
        var activeSelection = useGlobalSet
            ? perGameSelection ?? new List<string>()  // caller passes EnabledGlobalAddons for global mode
            : perGameSelection ?? new List<string>();

        // 2. Determine correct bitness extension
        var bitnessExt = is32Bit ? ".addon32" : ".addon64";

        // 3. Resolve where ReShade loads addons from (reshade.ini AddonPath, else the game folder)
        //    and create it if missing. Game-root files (e.g. nvngx_dlssnr.dll) are still checked in installPath.
        //    Never create the game folder itself: a game the user deleted (often a manually added one, whose
        //    card and install record stay) had its folder re-made with add-ons in it on every sync.
        if (!Directory.Exists(installPath))
        {
            CrashReporter.Log($"[AddonPackService.DeployAddonsForGame] Skipping '{gameName}' — game folder no longer exists: {installPath}");
            return 0;
        }
        string deployDir;
        try
        {
            deployDir = ModInstallService.GetAddonDeployPath(installPath);
            Directory.CreateDirectory(deployDir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[AddonPackService.DeployAddonsForGame] Failed to create deploy directory for '{installPath}' — {ex.Message}");
            return 0;
        }
        bool usesAddonPath = !string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(deployDir)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(installPath)), StringComparison.OrdinalIgnoreCase);
        if (usesAddonPath)
            CrashReporter.Log($"[AddonPackService.DeployAddonsForGame] reshade.ini AddonPath in use — deploying to '{deployDir}'");

        // 4. Deploy each addon in the active selection
        var deployedFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var packageName in activeSelection)
        {
            // Never deploy addons that moved out of the addon picker into Neural Rendering / Extras
            // (stale per-game selections from older versions would otherwise keep re-deploying an
            // invisible addon the user can't turn off in the picker).
            if (IsPickerHiddenAddon(packageName))
            {
                CrashReporter.Log($"[AddonPackService.DeployAddonsForGame] Skipping '{packageName}' — managed outside the addon picker (Neural Rendering / Extras).");
                continue;
            }

            var safeName = SanitizeFileName(packageName);
            // Per addon: the DLSS5 / ShortFuse tools switch to .addon64 for themselves only
            // (changing the shared value made later addons in a 32-bit game deploy as .addon64)
            var ext = bitnessExt;
            var stagingFile = Path.Combine(StagingDir, safeName + ext);
            var isCustom = false;

            if (!File.Exists(stagingFile))
            {
                // RenoDX DLSS5 is staged by Renodx5AddonService in its own directory
                if (packageName.Equals("RenoDX DLSS5", StringComparison.OrdinalIgnoreCase)
                    || packageName.Equals("DLSS5 Tool", StringComparison.OrdinalIgnoreCase)
                    || packageName.Equals("renodx-dlss5", StringComparison.OrdinalIgnoreCase))
                {
                    var rdx5Service = App.Services.GetRequiredService<Renodx5AddonService>();
                    stagingFile = rdx5Service.StagedFilePath;
                    if (!File.Exists(stagingFile))
                    {
                        CrashReporter.Log($"[AddonPackService.DeployAddonsForGame] Skipping '{packageName}' — rdx5 staging not ready.");
                        continue;
                    }
                    ext = ".addon64"; // always deploy as .addon64 regardless of game bitness
                }
                else if (packageName.Equals("DLSS Tool (ShortFuse)", StringComparison.OrdinalIgnoreCase)
                    || packageName.Equals("renodx-dlss-sf", StringComparison.OrdinalIgnoreCase))
                {
                    var rdx5Service = App.Services.GetRequiredService<Renodx5AddonService>();
                    stagingFile = rdx5Service.SfStagedFilePath;
                    if (!File.Exists(stagingFile))
                    {
                        CrashReporter.Log($"[AddonPackService.DeployAddonsForGame] Skipping 'DLSS Tool (ShortFuse)' — SF staging not ready.");
                        continue;
                    }
                    ext = ".addon64"; // always deploy as .addon64 regardless of game bitness
                }
                else
                {
                // Check if this is a custom addon (deployed directly from Custom\Addons folder)
                var customPath = Path.Combine(CustomAddonsDir, packageName + ext);
                if (File.Exists(customPath))
                {
                    stagingFile = customPath;
                    isCustom = true;
                }
                else
                {
                    CrashReporter.Log($"[AddonPackService.DeployAddonsForGame] Skipping '{packageName}' — no {ext} variant in staging or custom folder.");
                    continue;
                }
                } // end else (non-rdx5 path)
            }

            // Use DeployFileName if the entry specifies one, otherwise use the original
            // filename from the zip/URL to preserve the addon's real name.
            var entry = _packs.FirstOrDefault(e =>
                e.PackageName.Equals(packageName, StringComparison.OrdinalIgnoreCase));
            string deployName;
            if (!string.IsNullOrEmpty(entry?.DeployFileName))
            {
                deployName = entry.DeployFileName;
            }
            else
            {
                // Check versions.json for original filename from zip extraction
                var versionData = LoadVersions();
                string? originalName = null;
                if (versionData.TryGetValue(packageName, out var vInfo))
                    originalName = is32Bit ? vInfo.OriginalName32 : vInfo.OriginalName64;

                if (!string.IsNullOrEmpty(originalName))
                {
                    deployName = originalName;
                }
                else
                {
                    // Fallback: try to extract the original filename from the download URL
                    // Only use URL filename for direct addon downloads, not for zip archives
                    var downloadUrl = is32Bit ? entry?.DownloadUrl32 : entry?.DownloadUrl64;
                    downloadUrl ??= entry?.DownloadUrl;
                    if (!string.IsNullOrEmpty(downloadUrl)
                        && !downloadUrl.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    {
                        var urlFileName = Path.GetFileNameWithoutExtension(new Uri(downloadUrl).AbsolutePath);
                        // Strip the .addon64/.addon32 extension if doubled (e.g. "file.addon64" from URL)
                        if (urlFileName.EndsWith(".addon64", StringComparison.OrdinalIgnoreCase)
                            || urlFileName.EndsWith(".addon32", StringComparison.OrdinalIgnoreCase))
                            urlFileName = Path.GetFileNameWithoutExtension(urlFileName);
                        deployName = !string.IsNullOrEmpty(urlFileName) ? urlFileName : safeName;
                    }
                    else
                    {
                        deployName = safeName;
                    }
                }
            }

            // For custom addons, always use the original filename
            if (isCustom)
            {
                deployName = packageName;
            }

            var destFile = Path.Combine(deployDir, deployName + ext);
            if (IsBridgeAddon(installPath, destFile)) continue;
            try
            {
                // File.Copy keeps the source's modified time, so same size + time means this copy is already current.
                var src = new FileInfo(stagingFile);
                var dst = new FileInfo(destFile);
                if (dst.Exists && dst.Length == src.Length && dst.LastWriteTimeUtc == src.LastWriteTimeUtc)
                {
                    deployedFileNames.Add(deployName + ext);
                }
                else
                {
                    File.Copy(stagingFile, destFile, overwrite: true);
                    deployedFileNames.Add(deployName + ext);
                    copied++;
                    CrashReporter.Log($"[AddonPackService.DeployAddonsForGame] Deployed '{deployName}{ext}' to '{deployDir}'.");
                }
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[AddonPackService.DeployAddonsForGame] Failed to copy '{deployName}{ext}' — {ex.Message}");
            }
        }

        // Record deployed files in the tracker (keyed by the folder the files are actually in)
        var deployments = LoadDeployments();
        // Every entry as text, to tell at the end which ones this call changed
        static string Sig(HashSet<string> files) => string.Join(",", files.OrderBy(f => f, StringComparer.OrdinalIgnoreCase));
        var before = deployments.ToDictionary(kv => kv.Key, kv => Sig(kv.Value), StringComparer.OrdinalIgnoreCase);
        if (!deployments.TryGetValue(deployDir, out var trackedFiles))
        {
            trackedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            deployments[deployDir] = trackedFiles;
        }
        foreach (var f in deployedFileNames)
            trackedFiles.Add(f);

        // With AddonPath set, ReShade ignores addons in the game folder. Remove copies RHI
        // put there earlier for addons that now live in the AddonPath folder.
        if (usesAddonPath)
            MoveOutOfGameRoot(deployments, installPath, deployDir, deployedFileNames);

        // 5. Remove stale addon files — only remove files that RHI previously deployed to this path
        //    and that are no longer in the active selection. User-placed files are never touched.
        try
        {
            foreach (var file in Directory.EnumerateFiles(deployDir))
            {
                var ext = Path.GetExtension(file);
                if (!ext.Equals(".addon32", StringComparison.OrdinalIgnoreCase) &&
                    !ext.Equals(".addon64", StringComparison.OrdinalIgnoreCase))
                    continue;

                var fileName = Path.GetFileName(file);

                // Only touch files that RHI previously deployed (in the tracker)
                if (!trackedFiles.Contains(fileName) || IsBridgeAddon(installPath, file))
                    continue;

                // Don't remove files we just deployed
                if (deployedFileNames.Contains(fileName))
                    continue;

                // Don't remove the opposite-bitness twin of an addon we just deployed.
                // Example: we deployed renodx-unityengine.addon32 (because Is32Bit is currently true),
                // but renodx-unityengine.addon64 is still tracked from a previous 64-bit install.
                // If Is32Bit was mis-detected this session, removing the .addon64 would permanently
                // destroy the user's correct 64-bit installation. Keep both and let the user sort it out.
                var fileBase = Path.GetFileNameWithoutExtension(fileName);
                var fileExt  = Path.GetExtension(fileName);
                var twinExt  = fileExt.Equals(".addon64", StringComparison.OrdinalIgnoreCase) ? ".addon32" : ".addon64";
                if (deployedFileNames.Contains(fileBase + twinExt, StringComparer.OrdinalIgnoreCase))
                    continue;

                // Don't remove renodx-dlss5 addon if the Neural Rendering section owns it
                // (detected by presence of nvngx_dlssnr.dll or its sentinel in the same folder)
                if (fileName.Equals("renodx-dlss5.addon64", StringComparison.OrdinalIgnoreCase)
                    || fileName.Equals("renodx-dlss5.addon32", StringComparison.OrdinalIgnoreCase))
                {
                    if (File.Exists(Path.Combine(installPath, "nvngx_dlssnr.dll"))
                        || File.Exists(Path.Combine(installPath, "nvngx_dlssnr.dll.original"))
                        || NrNexusService.IsInstalledIn(installPath))
                        continue; // NR section manages this — leave it alone
                }

                // Don't remove renodx-dlss (ShortFuse) addon if the NR section owns it
                // Only guard when RHI placed nvngx_dlssnr.dll (sentinel present) — not when the game ships with it natively
                if (fileName.Equals("renodx-dlss.addon64", StringComparison.OrdinalIgnoreCase)
                    || fileName.Equals("renodx-dlss.addon32", StringComparison.OrdinalIgnoreCase)
                    || fileName.Equals(Renodx5AddonService.SfZzzDeployFileName, StringComparison.OrdinalIgnoreCase))
                {
                    if (File.Exists(Path.Combine(installPath, "nvngx_dlssnr.dll.original")))
                        continue; // ShortFuse NR section placed the NR DLL — leave addon alone
                }

                // Don't remove dlssnr-companion addon — managed by Cost Scaler, not tracked here
                if (fileName.Equals(DlssNrCostScalerService.CompanionAddonName, StringComparison.OrdinalIgnoreCase))
                    continue;

                // Don't remove renodx-dlss5sliders — managed by the Neural Rendering section
                if (fileName.Equals(NeuralSlidersService.AddonFileName, StringComparison.OrdinalIgnoreCase))
                    continue;

                // Don't remove MFG Ada Unlock — managed by the Extras row, not the addon pack selection
                if (fileName.Equals("renodx-mfgunlock.addon64", StringComparison.OrdinalIgnoreCase)
                    || fileName.Equals("renodx-mfgunlock.addon32", StringComparison.OrdinalIgnoreCase))
                    continue;

                try
                {
                    File.Delete(file);
                    trackedFiles.Remove(fileName);
                    CrashReporter.Log($"[AddonPackService.DeployAddonsForGame] Removed stale addon '{fileName}' from '{deployDir}'.");

                // If DLSS5 Tool addon was removed, also clean up the NR dll via sentinel pattern.
                    if (fileName.Equals("renodx-dlss5.addon64", StringComparison.OrdinalIgnoreCase)
                        || fileName.Equals("renodx-dlss5.addon32", StringComparison.OrdinalIgnoreCase))
                    {
                        var rdx5Svc = App.Services.GetRequiredService<Renodx5AddonService>();
                        rdx5Svc.RemoveNrDll(installPath, "Dlss5Tool");
                    }
                }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[AddonPackService.DeployAddonsForGame] Failed to remove stale addon '{fileName}' — {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[AddonPackService.DeployAddonsForGame] Failed to enumerate deploy directory for stale removal — {ex.Message}");
        }

        // Save updated tracker.
        // Write only this call's own changes onto the newest file, so parallel games can't overwrite each other
        // (and nothing is written when nothing changed). An empty set is the same as a missing key.
        var changedKeys = deployments.Keys.Union(before.Keys, StringComparer.OrdinalIgnoreCase)
            .Where(k => (deployments.TryGetValue(k, out var now) && now.Count > 0 ? Sig(now) : "")
                     != (before.TryGetValue(k, out var was) ? was : ""))
            .ToList();
        if (changedKeys.Count > 0)
        {
            lock (_deploymentsLock)
            {
                var fresh = LoadDeployments();
                foreach (var k in changedKeys)
                {
                    if (deployments.TryGetValue(k, out var set) && set.Count > 0) fresh[k] = set;
                    else fresh.Remove(k);
                }
                SaveDeployments(fresh);
            }
        }

        if (CrashReporter.VerboseLogging)
            CrashReporter.Log($"[AddonPackService.DeployAddonsForGame] Deployment complete for '{gameName}'. Deployed {deployedFileNames.Count} addon(s).");
        return copied;
    }

    // ── Custom Addons ───────────────────────────────────────────────────────────

    /// <inheritdoc />
    public IReadOnlyList<AddonEntry> GetCustomAddons()
    {
        if (!Directory.Exists(CustomAddonsDir))
            return Array.Empty<AddonEntry>();

        var results = new List<AddonEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var file in Directory.EnumerateFiles(CustomAddonsDir))
        {
            var ext = Path.GetExtension(file);
            if (!ext.Equals(".addon64", StringComparison.OrdinalIgnoreCase) &&
                !ext.Equals(".addon32", StringComparison.OrdinalIgnoreCase))
                continue;

            var baseName = Path.GetFileNameWithoutExtension(file);
            if (!seen.Add(baseName)) continue; // Avoid duplicates if both 32/64 present

            results.Add(new AddonEntry(
                SectionId: $"custom-{baseName}",
                PackageName: baseName,
                PackageDescription: "Custom addon (local file)",
                DownloadUrl: null,
                DownloadUrl32: null,
                DownloadUrl64: null,
                RepositoryUrl: null,
                EffectInstallPath: null,
                DeployFileName: baseName));
        }

        return results.AsReadOnly();
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    // ── Download helpers ──────────────────────────────────────────────────────────

    /// <summary>
    /// Downloads a file from <paramref name="url"/> to <paramref name="destPath"/>,
    /// reporting progress through the IProgress callback.
    /// </summary>
    private async Task DownloadFileAsync(string url, string destPath, string displayName,
        IProgress<(string msg, double pct)>? progress, double pctBase, double pctRange)
    {
        var tempPath = destPath + ".tmp";
        try
        {
            using var resp = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
            if (!resp.IsSuccessStatusCode)
            {
                CrashReporter.Log($"[AddonPackService.DownloadFileAsync] HTTP {resp.StatusCode} for {url}");
                throw new HttpRequestException($"HTTP {resp.StatusCode}");
            }

            var total = resp.Content.Headers.ContentLength ?? -1L;
            long received = 0;
            var buf = new byte[1024 * 1024];

            using (var net = await resp.Content.ReadAsStreamAsync())
            using (var file = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 1024 * 1024, useAsync: true))
            {
                int read;
                while ((read = await net.ReadAsync(buf)) > 0)
                {
                    await file.WriteAsync(buf.AsMemory(0, read));
                    received += read;
                    if (total > 0)
                    {
                        var filePct = pctBase + (double)received / total * pctRange;
                        progress?.Report((L("Downloading {0}... {1} KB / {2} KB", displayName, received / 1024, total / 1024), filePct));
                    }
                }
            }

            // A connection that closes early ends the stream without an error: never stage a cut-off file
            if (total > 0 && received != total)
                throw new IOException($"Download of {displayName} was cut off ({received} of {total} bytes)");
            if (received == 0)
                throw new IOException($"Download of {displayName} was empty");

            File.Move(tempPath, destPath, overwrite: true);
        }
        catch
        {
            if (File.Exists(tempPath)) try { File.Delete(tempPath); } catch (Exception) { /* best-effort temp cleanup; the original exception is rethrown below */ }
            throw;
        }
    }

    /// <summary>
    /// Extracts one archive entry to <paramref name="destPath"/> through a temp file, so a failed or cut-off
    /// extraction never leaves a partial file that later checks (<c>File.Exists</c>) would accept.
    /// </summary>
    private static Task ExtractEntryAtomicAsync(SharpCompress.Archives.IArchiveEntry entry, string destPath)
        => FileHelper.WriteStreamAtomicAsync(entry.OpenEntryStream, destPath, entry.Size);

    /// <summary>
    /// Downloads a zip from <paramref name="url"/>, extracts .addon32/.addon64 files
    /// to the staging directory with the given <paramref name="safeName"/> prefix.
    /// </summary>
    private async Task DownloadAndExtractZipAsync(string url, string safeName,
        IProgress<(string msg, double pct)>? progress, double pctBase, double pctRange)
    {
        var tempZip = Path.Combine(Path.GetTempPath(), $"rhi_addon_{safeName}_{Guid.NewGuid():N}.zip");
        try
        {
            await DownloadFileAsync(url, tempZip, safeName, progress, pctBase, pctRange * 0.8);

            progress?.Report((L("Extracting {0}...", safeName), pctBase + pctRange * 0.8));

            using var archive = ArchiveFactory.Open(tempZip);
            foreach (var archiveEntry in archive.Entries)
            {
                if (archiveEntry.IsDirectory) continue;
                var key = archiveEntry.Key?.Replace('\\', '/') ?? "";
                var fileName = Path.GetFileName(key);
                var ext = Path.GetExtension(fileName);

                if (!ext.Equals(".addon32", StringComparison.OrdinalIgnoreCase) &&
                    !ext.Equals(".addon64", StringComparison.OrdinalIgnoreCase))
                {
                    // Also extract the Feeder host64 exe (needed for 32-bit game support)
                    if (ext.Equals(".exe", StringComparison.OrdinalIgnoreCase)
                        && key.Contains("host64", StringComparison.OrdinalIgnoreCase))
                    {
                        var exeDestPath = Path.Combine(StagingDir, safeName + "_host64.exe");
                        await ExtractEntryAtomicAsync(archiveEntry, exeDestPath);
                        CrashReporter.Log($"[AddonPackService.DownloadAndExtractZipAsync] Extracted host64 exe '{fileName}' → '{exeDestPath}'");
                    }
                    // Also extract DLSS5_Feed.fx from Feeder zips into the DLSS5Feeder shader pack staging folder
                    else if (fileName.Equals("DLSS5_Feed.fx", StringComparison.OrdinalIgnoreCase))
                    {
                        var feederShadersDir = Path.Combine(ShaderPackService.ShadersDir, "DLSS5Feeder");
                        Directory.CreateDirectory(feederShadersDir);
                        var fxDestPath = Path.Combine(feederShadersDir, "DLSS5_Feed.fx");
                        await ExtractEntryAtomicAsync(archiveEntry, fxDestPath);
                        CrashReporter.Log($"[AddonPackService.DownloadAndExtractZipAsync] Extracted DLSS5_Feed.fx → '{fxDestPath}'");
                        // Register the file in the DLSS5Feeder pack so GetPackShaderFiles returns it
                        // and EnsurePackAsync stops trying to re-download the pack.
                        // Must await — install continues immediately and calls GetPackShaderFiles.
                        await Task.Run(() => App.Services.GetRequiredService<IShaderPackService>().RecordExtractedFilesFromDir("DLSS5Feeder")).ConfigureAwait(false);
                    }
                    continue;
                }

                var destPath = Path.Combine(StagingDir, safeName + ext);
                await ExtractEntryAtomicAsync(archiveEntry, destPath);

                // Store the original filename from inside the zip for deploy naming
                var originalName = Path.GetFileNameWithoutExtension(fileName);
                var versions = LoadVersions();
                var packageName = _packs.FirstOrDefault(p => SanitizeFileName(p.PackageName) == safeName)?.PackageName ?? safeName;
                if (!versions.TryGetValue(packageName, out var info))
                    info = new AddonVersionInfo();
                if (ext.Equals(".addon32", StringComparison.OrdinalIgnoreCase))
                    info.OriginalName32 = originalName;
                else
                    info.OriginalName64 = originalName;
                versions[packageName] = info;
                SaveVersions(versions);

                CrashReporter.Log($"[AddonPackService.DownloadAndExtractZipAsync] Extracted '{fileName}' → '{destPath}' (originalName={originalName})");
            }

            progress?.Report((L("Extracted {0}.", safeName), pctBase + pctRange));
        }
        finally
        {
            if (File.Exists(tempZip)) try { File.Delete(tempZip); } catch (Exception ex) { CrashReporter.Log($"[AddonPackService.DownloadAndExtractZipAsync] Failed to delete temp zip '{tempZip}' — {ex.Message}"); }
        }
    }

    // ── URL classification ────────────────────────────────────────────────────────

    /// <summary>
    /// Returns true if the URL points to a .zip archive.
    /// </summary>
    internal static bool IsZipUrl(string url)
    {
        var path = GetUrlPath(url);
        return path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Resolves the latest release asset download URL and version tag from a GitHub releases API URL.
    /// Prefers .addon64 > .addon32 > .zip assets. Returns both addon64 and addon32 URLs when both exist.
    /// Returns (downloadUrl64, downloadUrl32, versionTag) or (null, null, null) on failure.
    /// </summary>
    internal async Task<(string? downloadUrl64, string? downloadUrl32, string? versionTag)> ResolveDownloadUrlFromApiAsync(string releaseApiUrl)
    {
        try
        {
            var effectiveUrl = releaseApiUrl;

            string json;
            if (_releases != null)
            {
                // Through the shared ETag cache: an unchanged release answers 304, which doesn't count
                // against GitHub's 60-an-hour limit, and while rate-limited the last answer is still used.
                var cachedOrFresh = await _releases.GetJsonAsync(effectiveUrl).ConfigureAwait(false);
                if (cachedOrFresh == null)
                {
                    CrashReporter.Log($"[AddonPackService.ResolveDownloadUrlFromApiAsync] No answer for {effectiveUrl}");
                    return (null, null, null);
                }
                json = cachedOrFresh;
            }
            else
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, effectiveUrl);
                req.Headers.Add("User-Agent", "RHI");
                req.Headers.Add("Accept", "application/vnd.github+json");
                // GitHub token is attached by GitHubTokenHandler for GitHub hosts only
                // (releaseApiUrl comes from the manifest and could point anywhere).
                using var resp = await _http.SendAsync(req).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    CrashReporter.Log($"[AddonPackService.ResolveDownloadUrlFromApiAsync] HTTP {(int)resp.StatusCode} for {effectiveUrl}");
                    return (null, null, null);
                }
                json = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            }

            // Handle both /releases/latest (object) and /releases list (array)
            var release = json.TrimStart().StartsWith('[')
                ? GitHubReleaseClient.ParseReleases(json)?.FirstOrDefault()
                : GitHubReleaseClient.ParseRelease(json);
            if (release == null)
            {
                CrashReporter.Log($"[AddonPackService.ResolveDownloadUrlFromApiAsync] Failed — not a release at {releaseApiUrl}");
                return (null, null, null);
            }

            // Extract version tag
            string? tag = release.Tag.Length == 0 ? null : release.Tag;

            // Find assets: collect both .addon64 and .addon32 when available, with .zip as fallback
            string? addon64 = null, addon32 = null, zip = null;
            long bestZipSize = -1;
            bool bestZipIsConfig = true;
            foreach (var asset in release.Assets)
            {
                var name = asset.Name;
                var url  = asset.Url;

                if (name.EndsWith(".addon64", StringComparison.OrdinalIgnoreCase)) addon64 ??= url;
                else if (name.EndsWith(".addon32", StringComparison.OrdinalIgnoreCase)) addon32 ??= url;
                else if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    long size = asset.Size < 0 ? 0 : asset.Size;
                    bool isConfig = name.Contains("config", StringComparison.OrdinalIgnoreCase);
                    // Prefer non-config zips over config-only zips, and larger zips (the actual addon archive) over tiny ones
                    if (zip == null || (bestZipIsConfig && !isConfig) || (bestZipIsConfig == isConfig && size > bestZipSize))
                    {
                        zip = url;
                        bestZipSize = size;
                        bestZipIsConfig = isConfig;
                    }
                }
            }

            // Primary URL: addon64 (or zip fallback when no explicit addon64)
            var primary = addon64 ?? zip;
            if (primary != null || addon32 != null)
                CrashReporter.Log($"[AddonPackService.ResolveDownloadUrlFromApiAsync] Resolved 64='{primary}' 32='{addon32}' (tag={tag}) from {releaseApiUrl}");
            else
                CrashReporter.Log($"[AddonPackService.ResolveDownloadUrlFromApiAsync] No suitable asset found at {releaseApiUrl}");

            return (primary, addon32, tag);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[AddonPackService.ResolveDownloadUrlFromApiAsync] Failed — {ex.Message}");
            return (null, null, null);
        }
    }

    /// <summary>
    /// Classifies a URL's extension. Returns ".addon32", ".addon64", or ".addon64" as default
    /// for single-URL entries.
    /// </summary>
    internal static string ClassifyUrlExtension(string url)
    {
        var path = GetUrlPath(url);
        if (path.EndsWith(".addon32", StringComparison.OrdinalIgnoreCase)) return ".addon32";
        if (path.EndsWith(".addon64", StringComparison.OrdinalIgnoreCase)) return ".addon64";
        if (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return ".zip";
        return ".addon64"; // default for ambiguous single URLs
    }

    private static string GetUrlPath(string url)
    {
        try { return new Uri(url).AbsolutePath; }
        catch { return url; }
    }

    // ── Version tracking (versions.json) ──────────────────────────────────────────

    /// <summary>
    /// Resolves a version token for a download URL. For GitHub release URLs,
    /// extracts the tag from the URL path. For other URLs, uses a HEAD request
    /// to get ETag or Last-Modified.
    /// </summary>
    private async Task<string> ResolveVersionToken(string url)
    {
        try
        {
            // GitHub release download URLs contain the tag: .../releases/download/{tag}/...
            var uri = new Uri(url);
            var segments = uri.AbsolutePath.Split('/');
            for (int i = 0; i < segments.Length - 1; i++)
            {
                if (segments[i].Equals("download", StringComparison.OrdinalIgnoreCase) && i > 0 &&
                    segments[i - 1].Equals("releases", StringComparison.OrdinalIgnoreCase))
                {
                    var tag = segments[i + 1];
                    // Skip rolling tags that never change — fall through to HEAD check
                    if (!tag.Equals("snapshot", StringComparison.OrdinalIgnoreCase)
                        && !tag.Equals("latest", StringComparison.OrdinalIgnoreCase))
                    {
                        return tag;
                    }
                    break; // Fall through to HEAD request
                }
            }

            // Fall back to HEAD request for ETag/Last-Modified/Content-Length
            using var req = new HttpRequestMessage(HttpMethod.Head, url);
            req.Headers.Add("User-Agent", "RHI");
            using var resp = await _http.SendAsync(req);
            if (!resp.IsSuccessStatusCode) return "unknown";
            // Prefer Content-Length (most reliable for binary files)
            var contentLength = resp.Content.Headers.ContentLength;
            if (contentLength.HasValue) return contentLength.Value.ToString();
            var etag = resp.Headers.ETag?.Tag;
            var modified = resp.Content.Headers.LastModified?.ToString("O");
            return etag ?? modified ?? "unknown";
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[AddonPackService.ResolveVersionToken] Failed — {ex.Message}");
            return "unknown";
        }
    }

    /// <summary>
    private static readonly JsonSerializerOptions s_indentedJson = new() { WriteIndented = true };
    private static readonly object s_versionsCacheLock = new();
    private static Dictionary<string, AddonVersionInfo>? s_versionsCache;
    private static DateTime s_versionsWriteUtc;
    private static long s_versionsLength;

    /// <summary>
    /// Reads the versions.json file from the staging directory (cached by mtime+length; returns a fresh copy).
    /// Returns an empty dictionary if the file doesn't exist or is corrupted.
    /// </summary>
    internal static Dictionary<string, AddonVersionInfo> LoadVersions()
    {
        try
        {
            lock (s_versionsCacheLock)
            {
                var fi = new FileInfo(VersionsJsonPath);
                if (!fi.Exists)
                {
                    s_versionsCache = null;
                    return new();
                }
                if (s_versionsCache != null && fi.LastWriteTimeUtc == s_versionsWriteUtc && fi.Length == s_versionsLength)
                    return new Dictionary<string, AddonVersionInfo>(s_versionsCache);

                var json = File.ReadAllText(VersionsJsonPath);
                var parsed = JsonSerializer.Deserialize<Dictionary<string, AddonVersionInfo>>(json) ?? new();
                fi.Refresh();
                s_versionsCache = parsed;
                s_versionsWriteUtc = fi.LastWriteTimeUtc;
                s_versionsLength = fi.Length;
                return new Dictionary<string, AddonVersionInfo>(parsed);
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[AddonPackService.LoadVersions] Failed to read versions.json — {ex.Message}");
            return new();
        }
    }

    /// <summary>
    /// Writes the versions dictionary to versions.json in the staging directory.
    /// </summary>
    internal static void SaveVersions(Dictionary<string, AddonVersionInfo> versions)
    {
        try
        {
            lock (s_versionsCacheLock)
            {
                Directory.CreateDirectory(StagingDir);
                var json = JsonSerializer.Serialize(versions, s_indentedJson);
                FileHelper.WriteAllTextAtomic(VersionsJsonPath, json, "AddonPackService.SaveVersions");
                s_versionsCache = null;
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[AddonPackService.SaveVersions] Failed to write versions.json — {ex.Message}");
        }
    }

    /// <summary>
    /// Saves version info for a single addon into versions.json.
    /// </summary>
    private void SaveAddonVersion(string packageName, string version, string safeName)
    {
        var versions = LoadVersions();
        var has32 = File.Exists(Path.Combine(StagingDir, safeName + ".addon32"));
        var has64 = File.Exists(Path.Combine(StagingDir, safeName + ".addon64"));

        // Preserve OriginalName values if they were set during zip extraction
        var existing = versions.TryGetValue(packageName, out var prev) ? prev : null;

        versions[packageName] = new AddonVersionInfo
        {
            Version = version,
            LastChecked = DateTime.UtcNow.ToString("O"),
            FileName32 = has32 ? safeName + ".addon32" : null,
            FileName64 = has64 ? safeName + ".addon64" : null,
            OriginalName32 = existing?.OriginalName32,
            OriginalName64 = existing?.OriginalName64
        };

        SaveVersions(versions);
    }

    /// <summary>
    /// Reads the stored version for a specific addon from versions.json.
    /// </summary>
    internal static string? LoadAddonVersion(string packageName)
    {
        var versions = LoadVersions();
        return versions.TryGetValue(packageName, out var info) ? info.Version : null;
    }

    /// <summary>
    /// Converts a package name to a safe filename by replacing invalid characters.
    /// </summary>
    internal static string SanitizeFileName(string packageName)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sanitized = new char[packageName.Length];
        for (int i = 0; i < packageName.Length; i++)
            sanitized[i] = Array.IndexOf(invalid, packageName[i]) >= 0 ? '_' : packageName[i];
        return new string(sanitized);
    }

    // Expose paths for testing and other services
    internal static string GetStagingDir() => StagingDir;

    /// <summary>
    /// Adds a deployed addon filename to the tracker for the given install path.
    /// Called by components (e.g. Neural Rendering section) that deploy addons directly
    /// without going through DeployAddonsForGame.
    /// </summary>
    /// <summary>
    /// Deletes RHI-tracked copies of <paramref name="fileNames"/> from the game folder once they
    /// have been deployed to the reshade.ini AddonPath folder instead, and untracks them there.
    /// Only files RHI tracked in the game folder are touched; user-placed files are left alone.
    /// </summary>
    internal static void MoveOutOfGameRoot(Dictionary<string, HashSet<string>> deployments,
        string installPath, string deployDir, IEnumerable<string> fileNames)
    {
        if (!deployments.TryGetValue(installPath, out var rootTracked)) return;
        foreach (var fileName in fileNames)
        {
            var oldCopy = Path.Combine(installPath, fileName);
            if (!rootTracked.Contains(fileName) || IsBridgeAddon(installPath, oldCopy)) continue;
            try
            {
                if (File.Exists(oldCopy) && File.Exists(Path.Combine(deployDir, fileName)))
                    File.Delete(oldCopy);
                if (!File.Exists(oldCopy))
                {
                    rootTracked.Remove(fileName);
                    CrashReporter.Log($"[AddonPackService.MoveOutOfGameRoot] Moved '{fileName}' from '{installPath}' to AddonPath '{deployDir}'");
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                CrashReporter.Log($"[AddonPackService.MoveOutOfGameRoot] Could not remove old '{fileName}' from '{installPath}' — {ex.Message}");
            }
        }
        if (rootTracked.Count == 0) deployments.Remove(installPath);
    }

    /// <summary>Addon file names the tracker lists for a folder (trailing-slash differences ignored).</summary>
    public static List<string> GetTrackedAddons(string folder)
    {
        var key = folder.Replace('/', '\\').TrimEnd('\\');
        return LoadDeployments()
            .Where(kv => kv.Key.Replace('/', '\\').TrimEnd('\\').Equals(key, StringComparison.OrdinalIgnoreCase))
            .SelectMany(kv => kv.Value)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Install folder migration: moves the tracked addon names for <paramref name="oldFolder"/> to
    /// <paramref name="newFolder"/> (merged with any already tracked there). Only call once the files moved.
    /// </summary>
    public static void RepointDeployments(string oldFolder, string newFolder)
    {
        try
        {
            lock (_deploymentsLock)
            {
                var deployments = LoadDeployments();
                var oldKey = oldFolder.Replace('/', '\\').TrimEnd('\\');
                var keys = deployments.Keys
                    .Where(k => k.Replace('/', '\\').TrimEnd('\\').Equals(oldKey, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                if (keys.Count == 0) return;
                var newKey = newFolder.Replace('/', '\\').TrimEnd('\\');
                if (!deployments.TryGetValue(newKey, out var target))
                    deployments[newKey] = target = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var k in keys)
                {
                    if (k.Equals(newKey, StringComparison.OrdinalIgnoreCase)) continue;
                    target.UnionWith(deployments[k]);
                    deployments.Remove(k);
                }
                SaveDeployments(deployments);
                CrashReporter.Log($"[AddonPackService.RepointDeployments] '{oldFolder}' → '{newFolder}' ({target.Count} addons tracked)");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            CrashReporter.Log($"[AddonPackService.RepointDeployments] Failed — {ex.Message}");
        }
    }

    public static void TrackAddonDeployment(string installPath, string addonFileName)
    {
        try
        {
            var deployments = LoadDeployments();
            if (!deployments.TryGetValue(installPath, out var tracked))
            {
                tracked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                deployments[installPath] = tracked;
            }
            tracked.Add(addonFileName);
            SaveDeployments(deployments);
            CrashReporter.Log($"[AddonPackService.TrackAddonDeployment] Tracked '{addonFileName}' at '{installPath}'");
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[AddonPackService.TrackAddonDeployment] Failed — {ex.Message}");
        }
    }

    /// <summary>
    /// Removes a deployed addon filename from the tracker, so updates stop redeploying it there.
    /// Counterpart to <see cref="TrackAddonDeployment"/> for components that remove addons directly.
    /// </summary>
    public static void UntrackAddonDeployment(string installPath, string addonFileName)
    {
        try
        {
            var deployments = LoadDeployments();
            if (deployments.TryGetValue(installPath, out var tracked) && tracked.Remove(addonFileName))
            {
                SaveDeployments(deployments);
                CrashReporter.Log($"[AddonPackService.UntrackAddonDeployment] Untracked '{addonFileName}' at '{installPath}'");
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[AddonPackService.UntrackAddonDeployment] Failed — {ex.Message}");
        }
    }

    // ── Deployment tracker ────────────────────────────────────────────────────────

    private static readonly object _deploymentsLock = new();

    /// <summary>
    /// Returns true if the given addon filename is tracked as intentionally deployed to the given install path.
    /// Used by Renodx5AddonService to prevent auto-redeploy of files the user removed.
    /// </summary>
    public static bool IsAddonTrackedInDeployments(string installPath, string addonFileName)
    {
        try
        {
            var deployments = _staticDeploymentCache ??= LoadDeploymentsStatic();
            if (deployments.TryGetValue(installPath, out var files))
                return files.Contains(addonFileName);
        }
        catch (Exception) { /* unreadable deployments data: treat as not tracked (called per game) */ }
        return false;
    }

    private static Dictionary<string, HashSet<string>>? _staticDeploymentCache;
    private static DateTime _deploymentsWriteUtc;
    private static long _deploymentsLength;

    private static Dictionary<string, HashSet<string>> LoadDeploymentsStatic()
    {
        try
        {
            if (!File.Exists(DeploymentsJsonPath)) return new(StringComparer.OrdinalIgnoreCase);
            var json = File.ReadAllText(DeploymentsJsonPath);
            var raw = JsonSerializer.Deserialize<Dictionary<string, List<string>>>(json);
            if (raw == null) return new(StringComparer.OrdinalIgnoreCase);
            var result = new Dictionary<string, HashSet<string>>(raw.Count, StringComparer.OrdinalIgnoreCase);
            foreach (var (path, files) in raw)
                result[path] = new HashSet<string>(files, StringComparer.OrdinalIgnoreCase);
            return result;
        }
        catch { return new(StringComparer.OrdinalIgnoreCase); }
    }

    /// <summary>
    /// Loads the deployment tracker: maps install path → set of addon filenames RHI deployed there.
    /// Reuses an mtime-validated in-memory snapshot and returns a mutable deep copy so loops avoid repeated JSON parses.
    /// </summary>
    private static Dictionary<string, HashSet<string>> LoadDeployments()
    {
        lock (_deploymentsLock)
        {
            try
            {
                var fi = new FileInfo(DeploymentsJsonPath);
                if (!fi.Exists)
                {
                    _staticDeploymentCache = null;
                    return new(StringComparer.OrdinalIgnoreCase);
                }
                if (_staticDeploymentCache == null || fi.LastWriteTimeUtc != _deploymentsWriteUtc || fi.Length != _deploymentsLength)
                {
                    var json = File.ReadAllText(DeploymentsJsonPath);
                    var raw = JsonSerializer.Deserialize<Dictionary<string, List<string>>>(json);
                    var parsed = new Dictionary<string, HashSet<string>>(raw?.Count ?? 0, StringComparer.OrdinalIgnoreCase);
                    if (raw != null)
                        foreach (var (path, files) in raw)
                            parsed[path] = new HashSet<string>(files, StringComparer.OrdinalIgnoreCase);
                    fi.Refresh();
                    _staticDeploymentCache = parsed;
                    _deploymentsWriteUtc = fi.LastWriteTimeUtc;
                    _deploymentsLength = fi.Length;
                }
                var copy = new Dictionary<string, HashSet<string>>(_staticDeploymentCache.Count, StringComparer.OrdinalIgnoreCase);
                foreach (var (path, files) in _staticDeploymentCache)
                    copy[path] = new HashSet<string>(files, StringComparer.OrdinalIgnoreCase);
                return copy;
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[AddonPackService.LoadDeployments] Failed — {ex.Message}");
                return new(StringComparer.OrdinalIgnoreCase);
            }
        }
    }

    /// <summary>
    /// Saves the deployment tracker to disk.
    /// </summary>
    private static void SaveDeployments(Dictionary<string, HashSet<string>> deployments)
    {
        lock (_deploymentsLock)
        {
            _staticDeploymentCache = null; // invalidate read cache
            try
            {
                var dir = Path.GetDirectoryName(DeploymentsJsonPath);
                if (dir != null) Directory.CreateDirectory(dir);
                // Convert HashSet to List for JSON serialization
                var raw = new Dictionary<string, List<string>>(deployments.Count, StringComparer.OrdinalIgnoreCase);
                foreach (var (path, files) in deployments)
                {
                    if (files.Count > 0)
                        raw[path] = files.ToList();
                }
                var json = JsonSerializer.Serialize(raw, s_indentedJson);
                FileHelper.WriteAllTextAtomic(DeploymentsJsonPath, json, "AddonPackService.SaveDeployments");
                _staticDeploymentCache = null; // invalidate cache so AutoRedeployAsync reads fresh data
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[AddonPackService.SaveDeployments] Failed — {ex.Message}");
            }
        }
    }
}

/// <summary>
/// Version tracking info for a single addon, stored in versions.json.
/// </summary>
public class AddonVersionInfo
{
    public string? Version { get; set; }
    public string? LastChecked { get; set; }
    public string? FileName32 { get; set; }
    public string? FileName64 { get; set; }
    /// <summary>Original addon filename from inside the zip (without extension), used for deploy naming.</summary>
    public string? OriginalName32 { get; set; }
    /// <summary>Original addon filename from inside the zip (without extension), used for deploy naming.</summary>
    public string? OriginalName64 { get; set; }
}
