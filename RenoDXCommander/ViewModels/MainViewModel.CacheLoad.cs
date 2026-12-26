// MainViewModel.CacheLoad.cs -- Helper methods, library persistence, and cache-based card loading.

using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.ViewModels;

public partial class MainViewModel
{

    /// <summary>Formats the engine hint with UE version if detectable. E.g. "Unreal Engine 5.4".</summary>
    private static string FormatEngineHint(EngineType engine, string installPath)
    {
        if (engine == EngineType.Unreal)
        {
            var version = GameDetectionService.DetectUeVersion(installPath);
            return version != null ? $"Unreal Engine {version}" : "Unreal Engine";
        }
        return "Unreal Engine";
    }

    private sealed class StringPairIgnoreCaseComparer : IEqualityComparer<(string A, string B)>
    {
        public static readonly StringPairIgnoreCaseComparer Instance = new();
        public bool Equals((string A, string B) x, (string A, string B) y) =>
            StringComparer.OrdinalIgnoreCase.Equals(x.A, y.A) && StringComparer.OrdinalIgnoreCase.Equals(x.B, y.B);
        public int GetHashCode((string A, string B) obj) =>
            HashCode.Combine(
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.A ?? ""),
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.B ?? ""));
    }

    private string BuildNotes(
        string gameName,
        GameMod effectiveMod,
        GameMod? fallback,
        Dictionary<string, string> genericNotes,
        bool isNativeHdr = false,
        Dictionary<string, string>? normalizedGenericNotes = null)
    {
        // Native HDR / UE-Extended whitelisted games always get the HDR warning,
        // whether they have a specific wiki mod or are using the generic UE fallback.
        if (isNativeHdr)
        {
            var parts = new List<string>();
            parts.Add("⚠ In-game HDR must be turned ON for UE-Extended to work correctly in this title.");

            // Include wiki tooltip if present (from a specific mod entry)
            if (fallback == null && !string.IsNullOrWhiteSpace(effectiveMod.Notes))
            {
                parts.Add("");
                parts.Add(effectiveMod.Notes);
            }

            // Include DB Comments for this game (game-specific notes from rhi-repo database)
            var dbComment = GetGenericNote(gameName, genericNotes, normalizedGenericNotes);
            if (!string.IsNullOrEmpty(dbComment))
            {
                parts.Add("");
                parts.Add(dbComment);
            }

            return string.Join("\n", parts);
        }

        // Specific mod — wiki tooltip note (may be null/empty if no tooltip)
        // Also append any DB comment (game-specific notes from rhi-repo database).
        if (fallback == null)
        {
            var dbComment = GetGenericNote(gameName, genericNotes, normalizedGenericNotes);
            if (!string.IsNullOrEmpty(dbComment))
            {
                var wikiNote = effectiveMod.Notes ?? "";
                return string.IsNullOrEmpty(wikiNote)
                    ? dbComment
                    : wikiNote + "\n\n" + dbComment;
            }
            return effectiveMod.Notes ?? "";
        }

        // Generic Unreal / Unity — game-specific DB comment only
        var specific = GetGenericNote(gameName, genericNotes, normalizedGenericNotes);
        return string.IsNullOrEmpty(specific)
            ? ""
            : L("📋 Game-specific settings:") + "\n" + specific;
    }

    /// <summary>
    /// Returns true if the filename is a game-specific RenoDX addon (not a global utility addon).
    /// Global addons like renodx-devkit, renodx-dlssfix, renodx-upgrade, renodx-universal_ue_dof_fix
    /// are excluded — they're managed by the addon system, not game-specific mods.
    /// </summary>
    private static bool IsGameSpecificRenodxAddon(string fileName) => AddonFileNames.IsGameMod(fileName);

    internal static string? ScanForInstalledAddon(string installPath, GameMod? mod)
    {
        if (!Directory.Exists(installPath)) return null;
        // Skip WindowsApps paths — always access-denied for file scanning
        if (XboxPaths.IsWindowsApps(installPath))
            return null;
        try
        {
            // Check the AddonPath subfolder from reshade.ini first
            var addonSearchPath = ModInstallService.ResolveAddonSearchPath(installPath);
            if (addonSearchPath != null && Directory.Exists(addonSearchPath))
            {
                if (mod?.AddonFileName != null && File.Exists(Path.Combine(addonSearchPath, mod.AddonFileName)))
                    return mod.AddonFileName;
                foreach (var ext in new[] { "*.addon64", "*.addon32" })
                {
                    var found = Directory.GetFiles(addonSearchPath, ext)
                        .FirstOrDefault(f => IsGameSpecificRenodxAddon(Path.GetFileName(f)));
                    if (found != null) return Path.GetFileName(found);
                }
            }

            if (mod?.AddonFileName != null && File.Exists(Path.Combine(installPath, mod.AddonFileName)))
                return mod.AddonFileName;
            // First try direct files in the folder
            foreach (var ext in new[] { "*.addon64", "*.addon32" })
            {
                var found = Directory.GetFiles(installPath, ext)
                    .FirstOrDefault(f => IsGameSpecificRenodxAddon(Path.GetFileName(f)));
                if (found != null) return Path.GetFileName(found);
            }

            // Search common subdirectories (Binaries/Win64, Binaries/Win32) and fallback to a limited recursive search
            var commonPaths = new[] { "Binaries\\Win64", "Binaries\\Win32", "Binaries\\x86", "x64", "x86" };
            foreach (var sub in commonPaths)
            {
                try
                {
                    var sp = Path.Combine(installPath, sub);
                    if (!Directory.Exists(sp)) continue;
                    foreach (var ext in new[] { "*.addon64", "*.addon32" })
                    {
                        var found = Directory.GetFiles(sp, ext)
                            .FirstOrDefault(f => IsGameSpecificRenodxAddon(Path.GetFileName(f)));
                        if (found != null) return Path.GetFileName(found);
                    }
                }
                catch (Exception ex) { CrashReporter.Log($"[MainViewModel.ScanForInstalledAddon] Subdir scan failed for '{sub}' in '{installPath}' — {ex.Message}"); }
            }

            // Last resort: depth-limited recursive search (catch and ignore access issues).
            // Addon files are always near the game exe, so 4 levels is sufficient.
            try
            {
                foreach (var ext in new[] { "*.addon64", "*.addon32" })
                {
                    var found = ScanAddonShallow(installPath, ext, 4);
                    if (found != null) return found;
                }
            }
            catch (Exception ex) { CrashReporter.Log($"[MainViewModel.ScanForInstalledAddon] Recursive scan failed for '{installPath}' — {ex.Message}"); }
        }
        catch (Exception ex) { CrashReporter.Log($"[MainViewModel.ScanForInstalledAddon] Top-level scan failed for '{installPath}' — {ex.Message}"); }
        return null;
    }

    private static string? ScanAddonShallow(string dir, string pattern, int depth)
    {
        if (depth < 0 || !Directory.Exists(dir)) return null;
        try
        {
            var found = Directory.GetFiles(dir, pattern)
                .FirstOrDefault(f => IsGameSpecificRenodxAddon(Path.GetFileName(f)));
            if (found != null) return Path.GetFileName(found);
            if (depth > 0)
            {
                string[] subdirs;
                try { subdirs = Directory.GetDirectories(dir); }
                catch (DirectoryNotFoundException) { return null; }
                catch (UnauthorizedAccessException) { return null; }

                foreach (var sub in subdirs)
                {
                    // Skip subdirectories that no longer exist (symlinks, junctions, race conditions)
                    if (!Directory.Exists(sub)) continue;
                    var r = ScanAddonShallow(sub, pattern, depth - 1);
                    if (r != null) return r;
                }
            }
        }
        catch (DirectoryNotFoundException) { /* Expected for broken symlinks/junctions — suppress noise */ }
        catch (UnauthorizedAccessException) { /* Expected for protected directories — suppress noise */ }
        catch (Exception ex) { CrashReporter.Log($"[MainViewModel.ScanAddonShallow] Scan failed for '{dir}' — {ex.Message}"); }
        return null;
    }

    /// <summary>
    /// Lightweight addon scan: checks the direct folder and common subdirs only.
    /// Skips the expensive depth-limited recursive search. Used on normal Refresh
    /// when the cache indicates no addon was previously found. Full Refresh forces
    /// a deep rescan via ScanForInstalledAddon.
    /// </summary>
    private static string? ScanForInstalledAddonQuick(string installPath, GameMod? mod)
    {
        if (!Directory.Exists(installPath)) return null;
        // Skip WindowsApps paths — always access-denied for file scanning
        if (XboxPaths.IsWindowsApps(installPath))
            return null;
        try
        {
            // Check the AddonPath subfolder from reshade.ini first
            var addonSearchPath = ModInstallService.ResolveAddonSearchPath(installPath);
            if (addonSearchPath != null && Directory.Exists(addonSearchPath))
            {
                if (mod?.AddonFileName != null && File.Exists(Path.Combine(addonSearchPath, mod.AddonFileName)))
                    return mod.AddonFileName;
                foreach (var ext in new[] { "*.addon64", "*.addon32" })
                {
                    var found = Directory.GetFiles(addonSearchPath, ext)
                        .FirstOrDefault(f => IsGameSpecificRenodxAddon(Path.GetFileName(f)));
                    if (found != null) return Path.GetFileName(found);
                }
            }

            if (mod?.AddonFileName != null && File.Exists(Path.Combine(installPath, mod.AddonFileName)))
                return mod.AddonFileName;
            foreach (var ext in new[] { "*.addon64", "*.addon32" })
            {
                var found = Directory.GetFiles(installPath, ext)
                    .FirstOrDefault(f => IsGameSpecificRenodxAddon(Path.GetFileName(f)));
                if (found != null) return Path.GetFileName(found);
            }
            var commonPaths = new[] { "Binaries\\Win64", "Binaries\\Win32", "Binaries\\x86", "x64", "x86" };
            foreach (var sub in commonPaths)
            {
                try
                {
                    var sp = Path.Combine(installPath, sub);
                    if (!Directory.Exists(sp)) continue;
                    foreach (var ext in new[] { "*.addon64", "*.addon32" })
                    {
                        var found = Directory.GetFiles(sp, ext)
                            .FirstOrDefault(f => IsGameSpecificRenodxAddon(Path.GetFileName(f)));
                        if (found != null) return Path.GetFileName(found);
                    }
                }
                catch (Exception ex) { CrashReporter.Log($"[MainViewModel.ScanForInstalledAddonQuick] Subdir scan failed for '{sub}' in '{installPath}' — {ex.Message}"); }
            }
        }
        catch (Exception ex) { CrashReporter.Log($"[MainViewModel.ScanForInstalledAddonQuick] Scan failed for '{installPath}' — {ex.Message}"); }
        return null;
    }

    private readonly object _saveLibraryLock = new();
    private (GameLibraryService Service, SavedGameLibrary Snapshot)? _queuedSaveLibrary;
    private Task _activeSaveLibraryTask = Task.CompletedTask;
    private Dictionary<string, string?>? _gameConfigRootsCache;

    public void SaveLibraryPublic() => SaveLibrary();

    /// <summary>Waits for any queued asynchronous library save to finish (called on shutdown).</summary>
    public void FlushSaveLibrary()
    {
        try
        {
            while (true)
            {
                Task active;
                lock (_saveLibraryLock)
                {
                    active = _activeSaveLibraryTask;
                    if (active.IsCompleted && _queuedSaveLibrary == null)
                        return;
                }
                active.GetAwaiter().GetResult();
            }
        }
        catch (Exception ex) { CrashReporter.Log($"[MainViewModel.FlushSaveLibrary] {ex.Message}"); }
    }

    /// <summary>
    /// Saves the library on the UI thread after background updates. Queued behind the status changes the installs
    /// queued there (card.XxxStatus = Installed), so the saved snapshot no longer says "update available".
    /// </summary>
    public void SaveLibraryAfterUpdates() => DispatcherQueue?.TryEnqueue(() =>
    {
        try { SaveLibrary(); }
        catch (Exception ex) { CrashReporter.Log($"[MainViewModel.SaveLibraryAfterUpdates] {ex.Message}"); }
    });
    private void SaveLibrary()
    {
        // Build addon cache safely — multiple DLC cards can share the same install path,
        // so use a plain dict with [] assignment instead of ToDictionary (which throws on dupes).
        var addonCache = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var cardsSnapshot = _allCards;
        foreach (var c in cardsSnapshot)
        {
            if (string.IsNullOrEmpty(c.InstallPath)) continue;
            var key = c.InstallPath.ToLowerInvariant();
            addonCache[key] = !string.IsNullOrEmpty(c.InstalledAddonFileName);
            if (!string.IsNullOrEmpty(c.InstalledAddonFileName))
                _addonFileCache[key] = c.InstalledAddonFileName;
            else if (!_addonFileCache.ContainsKey(key))
                _addonFileCache[key] = "";
        }

        // Snapshot mutable collections on the calling thread before offloading serialization & disk write.
        var detectedGames = cardsSnapshot
            .Where(c => !c.IsManuallyAdded && c.DetectedGame != null)
            .Select(c => c.DetectedGame!)
            .ToList();
        var manualGamesSnapshot = _manualGames.ToList();
        var hiddenSnapshot = new HashSet<string>(_hiddenGames, StringComparer.OrdinalIgnoreCase);
        var favouriteSnapshot = new HashSet<string>(_favouriteGames, StringComparer.OrdinalIgnoreCase);
        var engineTypeSnapshot = new Dictionary<string, string>(_engineTypeCache, StringComparer.OrdinalIgnoreCase);
        var resolvedPathSnapshot = new Dictionary<string, string>(_resolvedPathCache, StringComparer.OrdinalIgnoreCase);
        var addonFileSnapshot = new Dictionary<string, string>(_addonFileCache, StringComparer.OrdinalIgnoreCase);
        var bitnessSnapshot = new Dictionary<string, MachineType>(_bitnessCache, StringComparer.OrdinalIgnoreCase);
        var engineStampsSnapshot = new Dictionary<string, string>(_engineFolderStamps, StringComparer.OrdinalIgnoreCase);
        var lastSelectedSnapshot = LastSelectedGameName;

        // Collect DXVK state, update snapshot, DLSS paths, and RS/RDX versions in a single pass.
        var dxvkEnabledGames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var dxvkInstalledVersions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var excludeFromUpdateAllDxvk = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var updateSnapshot = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var dlssPathsCache = new Dictionary<string, DlssPathCache>(StringComparer.OrdinalIgnoreCase);
        var rsVersions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var rdxVersions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var c in cardsSnapshot)
        {
            var compositeKey = GameKey.FromCard(c.GameName, c.Source).ToKey();
            if (c.DxvkEnabled) dxvkEnabledGames.Add(compositeKey);
            if (!string.IsNullOrEmpty(c.DxvkInstalledVersion)) dxvkInstalledVersions[compositeKey] = c.DxvkInstalledVersion;
            if (c.ExcludeFromUpdateAllDxvk) excludeFromUpdateAllDxvk.Add(compositeKey);

            var flags = new List<string>();
            if (c.Status == GameStatus.UpdateAvailable && !c.IsExternalOnly) flags.Add("RDX");
            if (c.RsStatus == GameStatus.UpdateAvailable) flags.Add("RS");
            if (c.UlStatus == GameStatus.UpdateAvailable) flags.Add("UL");
            if (c.DcStatus == GameStatus.UpdateAvailable) flags.Add("DC");
            if (c.OsStatus == GameStatus.UpdateAvailable) flags.Add("OS");
            if (c.RefStatus == GameStatus.UpdateAvailable) flags.Add("REF");
            if (c.DxvkStatus == GameStatus.UpdateAvailable) flags.Add("DXVK");
            if (c.LumaStatus == GameStatus.UpdateAvailable) flags.Add("LUMA");
            if (flags.Count > 0) updateSnapshot[compositeKey] = string.Join(",", flags);

            if (c.DlssDetection != null && c.DlssDetection.HasAny)
            {
                dlssPathsCache[compositeKey] = new DlssPathCache
                {
                    DlssPath = c.DlssDetection.DlssPath,
                    DlssdPath = c.DlssDetection.DlssdPath,
                    DlssgPath = c.DlssDetection.DlssgPath,
                    DlssnrPath = c.DlssDetection.DlssnrPath,
                    StreamlineFolder = c.DlssDetection.StreamlineFolder,
                    StreamlineFiles = c.DlssDetection.StreamlineFiles.Count > 0 ? c.DlssDetection.StreamlineFiles.ToList() : null,
                    OriginalDlssVersion = c.DlssHasBackup ? c.DlssDetection.OriginalDlssVersion : null,
                    OriginalDlssdVersion = c.DlssdHasBackup ? c.DlssDetection.OriginalDlssdVersion : null,
                    OriginalDlssgVersion = c.DlssgHasBackup ? c.DlssDetection.OriginalDlssgVersion : null,
                    OriginalDlssnrVersion = c.DlssnrHasBackup ? c.DlssDetection.OriginalDlssnrVersion : null,
                    OriginalStreamlineVersion = c.StreamlineHasBackup ? c.DlssDetection.OriginalStreamlineVersion : null,
                };
            }

            if (!string.IsNullOrEmpty(c.RsInstalledVersion)) rsVersions[compositeKey] = c.RsInstalledVersion;
            if (!string.IsNullOrEmpty(c.RdxInstalledVersion)) rdxVersions[compositeKey] = c.RdxInstalledVersion;
        }

        var fileVersionSnapshot = DlssStreamlineService.ExportFileVersionCache();
        var configRootsSnapshot = _gameConfigRootsCache != null
            ? new Dictionary<string, string?>(_gameConfigRootsCache, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        // Keep Phase 2 resolved GameConfigRootPath values in sync so newly created config folders aren't stuck at cached null
        foreach (var c in cardsSnapshot)
        {
            if (string.IsNullOrEmpty(c.InstallPath)) continue;
            var rootKey = $"{c.InstallPath}\0{c.EngineIniProjectOverride ?? ""}\0{c.GameName}";
            if (!string.IsNullOrEmpty(c.GameConfigRootPath))
                configRootsSnapshot[rootKey] = c.GameConfigRootPath;
        }
        if (configRootsSnapshot.Count == 0) configRootsSnapshot = null;

        if (_gameLibraryService is GameLibraryService gls)
        {
            var lib = new SavedGameLibrary
            {
                AddonScanCache = addonCache,
                HiddenGames = hiddenSnapshot,
                FavouriteGames = favouriteSnapshot,
                Games = detectedGames.Select(g => new SavedGame
                {
                    Name = g.Name, InstallPath = g.InstallPath, Source = g.Source,
                    SteamAppId = g.SteamAppId, EpicCatalogNamespace = g.EpicCatalogNamespace,
                    EpicCatalogItemId = g.EpicCatalogItemId,
                    EpicAppName = g.EpicAppName, XboxAumid = g.XboxAumid,
                }).ToList(),
                ManualGames = manualGamesSnapshot.Select(g => new SavedGame
                {
                    Name = g.Name, InstallPath = g.InstallPath, Source = "Manual", IsManuallyAdded = true
                }).ToList(),
                EngineTypeCache = engineTypeSnapshot,
                ResolvedPathCache = resolvedPathSnapshot,
                AddonFileCache = addonFileSnapshot,
                BitnessCache = bitnessSnapshot,
                LastSelectedGame = lastSelectedSnapshot,
                DxvkEnabledGames = dxvkEnabledGames,
                DxvkInstalledVersions = dxvkInstalledVersions,
                ExcludeFromUpdateAllDxvk = excludeFromUpdateAllDxvk,
                UpdateAvailableSnapshot = updateSnapshot,
                DlssPathsCache = dlssPathsCache,
                RsInstalledVersions = rsVersions,
                RdxInstalledVersions = rdxVersions,
                EngineFolderStamps = engineStampsSnapshot,
                FileVersionCache = fileVersionSnapshot,
                GameConfigRoots = configRootsSnapshot,
            };

            // Coalesced single-writer loop: guarantees strict newest-wins ordering and reliable shutdown flush.
            lock (_saveLibraryLock)
            {
                _queuedSaveLibrary = (gls, lib);
                if (_activeSaveLibraryTask.IsCompleted)
                {
                    _activeSaveLibraryTask = Task.Run(() =>
                    {
                        while (true)
                        {
                            (GameLibraryService Service, SavedGameLibrary Snapshot) next;
                            lock (_saveLibraryLock)
                            {
                                if (_queuedSaveLibrary == null) return;
                                next = _queuedSaveLibrary.Value;
                                _queuedSaveLibrary = null;
                            }
                            try { next.Service.SaveSnapshot(next.Snapshot); }
                            catch (Exception ex) { CrashReporter.Log($"[MainViewModel.SaveLibrary] Background save failed — {ex.Message}"); }
                        }
                    });
                }
            }
            return;
        }

        _gameLibraryService.Save(detectedGames, addonCache, hiddenSnapshot, favouriteSnapshot, manualGamesSnapshot,
            engineTypeSnapshot, resolvedPathSnapshot, addonFileSnapshot, bitnessSnapshot, lastSelectedSnapshot,
            dxvkEnabledGames, dxvkInstalledVersions, excludeFromUpdateAllDxvk, updateSnapshot, dlssPathsCache,
            rsVersions, rdxVersions, engineStampsSnapshot);
    }

    /// <summary>
    /// Phase 1 fast path: loads cached data from the saved library and builds
    /// cards immediately without any network calls or filesystem traversal.
    /// Creates lightweight GameCardViewModel objects directly from saved library
    /// data + installed records. Skips PE header scanning, ReShade detection,
    /// addon scanning, PCGW/Nexus/Lyall lookups, and wiki matching.
    /// Phase 2's MergeCards fills in the remaining data.
    /// </summary>
    private async Task LoadCacheAndBuildCardsAsync(SavedGameLibrary savedLib)
    {
        _crashReporter.Log("[MainViewModel.LoadCacheAndBuildCardsAsync] Starting cache-based card load...");

        // 1. Restore hidden/favourite sets from savedLib
        if (savedLib.HiddenGames != null)
            foreach (var g in savedLib.HiddenGames) _hiddenGames.Add(g);
        if (savedLib.FavouriteGames != null)
            foreach (var g in savedLib.FavouriteGames) _favouriteGames.Add(g);

        // 2. Restore manual games
        _manualGames = _gameLibraryService.ToManualGames(savedLib);

        // 3. Restore all caches from the saved library
        _engineTypeCache   = savedLib.EngineTypeCache   ?? new(StringComparer.OrdinalIgnoreCase);
        _resolvedPathCache = savedLib.ResolvedPathCache ?? new(StringComparer.OrdinalIgnoreCase);
        _needsResolvedPathRefresh = savedLib.ResolvedPathCacheVersion < SavedGameLibrary.CurrentResolvedPathCacheVersion;
        _addonFileCache    = savedLib.AddonFileCache    ?? new(StringComparer.OrdinalIgnoreCase);
        _bitnessCache      = savedLib.BitnessCache      ?? new(StringComparer.OrdinalIgnoreCase);
        _engineFolderStamps = savedLib.EngineFolderStamps ?? new(StringComparer.OrdinalIgnoreCase);
        LastSelectedGameName = savedLib.LastSelectedGame;

        // 4. Convert cached games to DetectedGame list and deduplicate
        //    (the saved library may contain duplicates from older versions)
        var cachedGames = _gameLibraryService.ToDetectedGames(savedLib);
        cachedGames = cachedGames
            .GroupBy(g => (
                Name: _gameDetectionService.NormalizeName(g.Name),
                Source: (g.Source ?? "").ToLowerInvariant()))
            .Select(grp => grp.First())
            .ToList();

        // 5. Apply game renames and folder overrides
        ApplyGameRenames(cachedGames);
        ApplyFolderOverrides(cachedGames);

        // 6. Combine with manual games (manual games override auto-detected with same name)
        var manualNames = _manualGames.Select(g => _gameDetectionService.NormalizeName(g.Name))
                                      .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var allGames = cachedGames
            .Where(g => !manualNames.Contains(_gameDetectionService.NormalizeName(g.Name)))
            .Concat(_manualGames)
            .ToList();

        // 7. Load cached manifest and apply blacklist so DLC/non-game entries
        //    don't appear during the cache phase.
        var cachedManifest = _manifestService.LoadCached();
        if (cachedManifest?.Blacklist != null)
        {
            var blacklist = new HashSet<string>(cachedManifest.Blacklist, StringComparer.OrdinalIgnoreCase);
            allGames = allGames.Where(g => !blacklist.Contains(g.Name)).ToList();
            _crashReporter.Log($"[MainViewModel.LoadCacheAndBuildCardsAsync] Applied cached blacklist ({blacklist.Count} entries), {allGames.Count} games remaining");
        }

        // Apply 32-bit/64-bit overrides from cached manifest so bitness is correct before card build
        if (cachedManifest?.ThirtyTwoBitGames != null)
            foreach (var game in cachedManifest.ThirtyTwoBitGames)
                _manifest32BitGames.Add(game);
        if (cachedManifest?.SixtyFourBitGames != null)
            foreach (var game in cachedManifest.SixtyFourBitGames)
                _manifest64BitGames.Add(game);

        // Apply manifest DLSS preset overrides from cache so dropdowns are correct during Phase 1
        DlssPresetService.ApplyManifestPresets(cachedManifest);
        FeatureFlags.ApplyManifest(cachedManifest?.FeatureFlags);
        OsForkService.SetDefinitions(cachedManifest?.OsForks); // recommended OptiScaler forks
        WikiService.ApplyManifestUnityUrls(cachedManifest?.ComponentUrls); // generic Unity addon links
        FrameWarpService.ApplyManifestUrls(cachedManifest?.ComponentUrls); // NVIDIA Latewarp link / hash
        Reflex2WarpService.ApplyManifestUrls(cachedManifest?.ComponentUrls);
        SetRtxEncoreDllNames(cachedManifest); // RTX Encore picker's recommended name

        // Manifest DLL names from cache, so ReconcileDefaultNaming below leaves those games alone.
        // Without them it renamed e.g. 007 First Light's dinput8.dll ReShade to dxgi.dll on every start,
        // and ApplyManifestDllRenames renamed it back once the fresh manifest arrived.
        if (_manifestDllNameOverrides.Count == 0 && cachedManifest?.DllNameOverrides != null)
            foreach (var (key, value) in cachedManifest.DllNameOverrides)
                _manifestDllNameOverrides[key] = value;

        // Apply install path overrides from cached manifest so Phase 1 uses the correct subfolder
        // (e.g. Witcher 2 → bin\, Cyberpunk → bin\x64). Without this, games added to the manifest
        // after the cache was written would show the wrong path until a Refresh.
        if (cachedManifest?.InstallPathOverrides != null)
            foreach (var (key, value) in cachedManifest.InstallPathOverrides)
                _installPathOverrides.TryAdd(key, value);
        if (cachedManifest?.InstallPathMigrations != null)
            foreach (var (key, value) in cachedManifest.InstallPathMigrations)
                _installPathOverrides[key] = value; // migrations win over installPathOverrides
        NoteInstallPathMigrations(cachedManifest?.InstallPathMigrations);

        // 8. Load installed records and aux records from disk (fast local reads)
        var records    = _installer.LoadAll();
        var auxRecords = _auxInstaller.LoadAll();

        // 9. Build cards from cached data — lightweight path that creates
        //    GameCardViewModel objects directly from saved library data +
        //    installed records. NO filesystem access (no PE scanning, no
        //    ReShade detection, no addon scanning, no PCGW/Nexus/Lyall lookups).
        //    Phase 2's MergeCards will fill in wiki status, URLs, and other
        //    network/filesystem-dependent data.
        _crashReporter.Log($"[MainViewModel.LoadCacheAndBuildCardsAsync] Building lightweight cards for {allGames.Count} cached games...");

        // Load RE Framework + Luma records for matching
        var refRecords = _refService.GetRecords();
        var gyroRecords = Gyro4AllSvc.GetRecords();

        // Load DXVK installed records for matching
        var dxvkRecords = _dxvkService.LoadAllRecords();
        // Luma install records, read once for the whole pass (GetRecordByPath re-reads the file per call)
        var lumaRecords = LumaService.GetAllRecords();

        // Pre-index all loaded record lists for O(1) lookup inside the UI-thread card loop
        // (TryAdd preserves FirstOrDefault precedence when duplicates exist).
        var pairCmp = StringPairIgnoreCaseComparer.Instance;
        var recordsByNameStore = new Dictionary<(string, string), InstalledModRecord>(records.Count, pairCmp);
        var recordsByNamePath  = new Dictionary<(string, string), InstalledModRecord>(records.Count, pairCmp);
        var recordsByPath      = new Dictionary<string, InstalledModRecord>(records.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var r in records)
        {
            recordsByNameStore.TryAdd((r.GameName, r.Store), r);
            recordsByNamePath.TryAdd((r.GameName, r.InstallPath), r);
            recordsByPath.TryAdd(r.InstallPath, r);
        }

        var rsByNameStore = new Dictionary<(string, string), AuxInstalledRecord>(pairCmp);
        var rsByNamePath  = new Dictionary<(string, string), AuxInstalledRecord>(pairCmp);
        var dcByNameStore = new Dictionary<(string, string), AuxInstalledRecord>(pairCmp);
        var dcByNamePath  = new Dictionary<(string, string), AuxInstalledRecord>(pairCmp);
        var osByNameStore = new Dictionary<(string, string), AuxInstalledRecord>(pairCmp);
        var osByNamePath  = new Dictionary<(string, string), AuxInstalledRecord>(pairCmp);
        var osInstallPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in auxRecords)
        {
            if (r.AddonType == AuxInstallService.TypeReShade || r.AddonType == AuxInstallService.TypeReShadeNormal)
            {
                rsByNameStore.TryAdd((r.GameName, r.Store), r);
                rsByNamePath.TryAdd((r.GameName, r.InstallPath), r);
            }
            else if (r.AddonType == "DisplayCommander")
            {
                dcByNameStore.TryAdd((r.GameName, r.Store), r);
                dcByNamePath.TryAdd((r.GameName, r.InstallPath), r);
            }
            else if (r.AddonType == OptiScalerService.AddonType)
            {
                osByNameStore.TryAdd((r.GameName, r.Store), r);
                osByNamePath.TryAdd((r.GameName, r.InstallPath), r);
                if (!string.IsNullOrEmpty(r.InstallPath)) osInstallPaths.Add(r.InstallPath);
            }
        }

        var refByNameStore = new Dictionary<(string, string), REFrameworkInstalledRecord>(refRecords.Count, pairCmp);
        var refByNamePath  = new Dictionary<(string, string), REFrameworkInstalledRecord>(refRecords.Count, pairCmp);
        foreach (var r in refRecords)
        {
            refByNameStore.TryAdd((r.GameName, r.Store), r);
            refByNamePath.TryAdd((r.GameName, r.InstallPath), r);
        }

        var dxvkByNameStore = new Dictionary<(string, string), DxvkInstalledRecord>(dxvkRecords.Count, pairCmp);
        var dxvkByNamePath  = new Dictionary<(string, string), DxvkInstalledRecord>(dxvkRecords.Count, pairCmp);
        foreach (var r in dxvkRecords)
        {
            dxvkByNameStore.TryAdd((r.GameName, r.Store), r);
            dxvkByNamePath.TryAdd((r.GameName, r.InstallPath), r);
        }

        var lumaByPath = new Dictionary<string, LumaInstalledRecord>(lumaRecords.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var r in lumaRecords)
            lumaByPath.TryAdd(r.InstallPath, r);

        var cards = new List<GameCardViewModel>(allGames.Count);

        // Check Vulkan layer status once before the loop (avoid registry reads per-card)
        var vulkanLayerInstalled = VulkanLayerService.IsLayerInstalled();

        // Audit D5: read all file versions, Unreal versions, backup markers, manifests, and config roots
        // the loop needs on a background thread first so the UI-thread card loop does minimal/zero disk I/O.
        long prefetchStart = System.Diagnostics.Stopwatch.GetTimestamp();
        var prefetch = await PrefetchCacheFileInfoAsync(savedLib, allGames, cachedManifest, osInstallPaths);
        await App.GameApiCacheReadyTask;
        var globalBackup = prefetch.GlobalBackup;
        _gameConfigRootsCache = prefetch.ExportConfigRoots();
        long prefetchTicks = System.Diagnostics.Stopwatch.GetTimestamp() - prefetchStart;

        // Audit P9(a): where the card loop's time goes (measurement only; feeds the D5 decision)
        long loopStart = System.Diagnostics.Stopwatch.GetTimestamp();
        long dlssTicks = 0, backupTicks = 0, engineHintTicks = 0;

        foreach (var game in allGames)
        {
            var rootKey = game.InstallPath.TrimEnd('\\', '/').ToLowerInvariant();

            // Resolve install path from cache (no filesystem fallback)
            var installPath = _resolvedPathCache.TryGetValue(rootKey, out var cachedPath)
                ? cachedPath
                : game.InstallPath;

            // Apply per-game install path overrides (e.g. Cyberpunk 2077 → bin\x64)
            // Resolved off the UI thread by PrefetchCacheFileInfoAsync (fallback runs only on cache miss).
            if (_installPathOverrides.TryGetValue(game.Name, out var subPath))
            {
                string? resolvedOverride;
                if (!prefetch.TryGetResolvedOverride(game.InstallPath, game.Name, out resolvedOverride))
                {
                    prefetch.ReadOverrideResolution(game.InstallPath, game.Name, subPath);
                    prefetch.TryGetResolvedOverride(game.InstallPath, game.Name, out resolvedOverride);
                }
                if (resolvedOverride != null)
                    installPath = resolvedOverride;
                else
                    _crashReporter.Log($"[CacheLoad] '{game.Name}': no manifest subfolder '{subPath}' under '{game.InstallPath}' — keeping '{installPath}'");
                if (resolvedOverride != null && _installPathMigrationGames.Contains(game.Name))
                    DlssStreamlineService.RegisterMovedInstallRoot(installPath, game.InstallPath);
            }

            // Resolve engine from cache
            var engine = EngineType.Unknown;
            if (_engineTypeCache.TryGetValue(rootKey, out var cachedEngine))
                engine = Enum.TryParse<EngineType>(cachedEngine, out var e) ? e : EngineType.Unknown;

            // Resolve engine override label (manifest overrides)
            var engineOverrideLabel = ResolveEngineOverride(game.Name, out var engineOverride);
            if (engineOverrideLabel != null)
                engine = engineOverride;
            // Same as BuildCards: scan said Unknown/UE3 but the RHI DB / manifest says UE4/UE5.
            else if ((engine == EngineType.Unknown || engine == EngineType.UnrealLegacy)
                     && KnownUnrealFromData(game.Name, cachedManifest))
                engine = EngineType.Unreal;

            // Resolve bitness from cache
            var resolvedKey = installPath.ToLowerInvariant();
            var machineType = _bitnessCache.TryGetValue(resolvedKey, out var cachedMachine)
                ? cachedMachine
                : MachineType.x64; // default to 64-bit when no cache

            // Resolve graphics API from game API cache (defensive copy so mutations don't corrupt cache)
            var graphicsApi = GraphicsApiType.Unknown;
            HashSet<GraphicsApiType> detectedApis = new();
            if (_gameApiCache.TryGetValue(installPath, out var cachedApi))
            {
                graphicsApi = cachedApi.Primary;
                detectedApis = new HashSet<GraphicsApiType>(cachedApi.All);
            }

            // For WindowsApps (Xbox/Game Pass) Unreal Engine 5+ games, infer DX12.
            // Overrides both cache misses AND stale DX11 cache entries since WindowsApps
            // paths are access-denied and the DX11 value was a fallback, never scanned.
            if (XboxPaths.IsWindowsApps(installPath)
                && (graphicsApi == GraphicsApiType.Unknown || graphicsApi == GraphicsApiType.DirectX11))
            {
                string? hint = null;
                cachedManifest?.EngineHintOverrides?.TryGetValue(game.Name, out hint);
                if (hint != null && hint.Contains("Unreal Engine 5.", StringComparison.Ordinal))
                    graphicsApi = GraphicsApiType.DirectX12;
            }

            // Look up installed RenoDX record (O(1) pre-indexed): Name+Store → Name+InstallPath → InstallPath
            var gameStore = game.Source ?? "";
            if (!recordsByNameStore.TryGetValue((game.Name, gameStore), out var record)
                && !recordsByNamePath.TryGetValue((game.Name, installPath), out record))
                recordsByPath.TryGetValue(installPath, out record);

            // Look up aux records (ReShade, DC, OptiScaler) via O(1) pre-indexed maps
            if (!rsByNameStore.TryGetValue((game.Name, gameStore), out var rsRec))
                rsByNamePath.TryGetValue((game.Name, installPath), out rsRec);
            if (!dcByNameStore.TryGetValue((game.Name, gameStore), out var dcRec))
                dcByNamePath.TryGetValue((game.Name, installPath), out dcRec);
            if (!osByNameStore.TryGetValue((game.Name, gameStore), out var osRec))
                osByNamePath.TryGetValue((game.Name, installPath), out osRec);

            // Build engine hint string
            long engineHintStart = System.Diagnostics.Stopwatch.GetTimestamp();
            var engineHint = engineOverrideLabel != null
                ? engineOverrideLabel
                : engine == EngineType.Unreal       ? prefetch.EngineHint(installPath)
                : engine == EngineType.UnrealLegacy ? "Unreal (Legacy)"
                : engine == EngineType.Unity        ? "Unity"
                : engine == EngineType.REEngine     ? "RE Engine" : "";
            engineHintTicks += System.Diagnostics.Stopwatch.GetTimestamp() - engineHintStart;

            var is32Bit = ResolveIs32Bit(game.Name, machineType, game.Source ?? "");

            // Build composite key for savedLib lookups (collections now use "GameName|Store" format)
            var savedLibKey = GameKey.FromCard(game.Name, game.Source).ToKey();

            var newCard = new GameCardViewModel
            {
                GameName               = game.Name,
                DetectedGame           = game,
                InstallPath            = installPath,
                Source                 = game.Source ?? "",
                InstalledRecord        = record,
                Status                 = record != null ? GameStatus.Installed : GameStatus.Available,
                InstalledAddonFileName = record?.AddonFileName,
                RdxInstalledVersion    = savedLib.RdxInstalledVersions?.TryGetValue(savedLibKey, out var rdxVer) == true ? rdxVer : null, // Cached from last session; Phase 2 updates if file changed
                EngineHint             = engineHint,
                Is32Bit                = is32Bit,
                GraphicsApi            = graphicsApi,
                DetectedApis           = detectedApis,
                IsHidden               = _hiddenGames.Contains(savedLibKey),
                IsFavourite            = _favouriteGames.Contains(savedLibKey),
                IsManuallyAdded        = game.IsManuallyAdded,
                IsREEngineGame         = engine == EngineType.REEngine,

                // ReShade state from aux records
                RsRecord               = rsRec,
                RsStatus               = rsRec != null ? GameStatus.Installed : GameStatus.NotInstalled,
                RsInstalledFile        = rsRec?.InstalledAs,
                RsInstalledVersion     = savedLib.RsInstalledVersions?.TryGetValue(savedLibKey, out var rsVer) == true ? rsVer : null, // Cached from last session; Phase 2 updates if file changed

                // Per-game settings from GameNameService
                ExcludeFromUpdateAllReShade = _gameNameService.UpdateAllExcludedReShade.Contains(savedLibKey),
                ExcludeFromUpdateAllRenoDx  = _gameNameService.UpdateAllExcludedRenoDx.Contains(savedLibKey),
                ExcludeFromUpdateAllUl      = _gameNameService.UpdateAllExcludedUl.Contains(savedLibKey),
                ExcludeFromUpdateAllDc      = _gameNameService.UpdateAllExcludedDc.Contains(savedLibKey),
                ExcludeFromUpdateAllOs      = _gameNameService.UpdateAllExcludedOs.Contains(savedLibKey),
                ExcludeFromUpdateAllRef     = _gameNameService.UpdateAllExcludedRef.Contains(savedLibKey),
                ExcludeFromUpdateAllLuma    = _gameNameService.UpdateAllExcludedLuma.Contains(savedLibKey),
                UseNormalReShade           = _gameNameService.NormalReShadeGames.Contains(savedLibKey),
                IsRtxHdrEnabled            = _gameNameService.RtxHdrGames.Contains(game.Name),
                IsAutoHdrEnabled           = _gameNameService.AutoHdrGames.Contains(game.Name),
                AutoHdrStrength            = _gameNameService.AutoHdrStrengths.TryGetValue(game.Name, out var ahStrC) ? ahStrC : 50,
                ShaderModeOverride     = _perGameShaderMode.TryGetValue(savedLibKey, out var smCache) ? smCache : null,
                VulkanRenderingPath    = _vulkanRenderingPaths.TryGetValue(savedLibKey, out var vrpCache) ? vrpCache : "DirectX",
                DllOverrideEnabled     = _dllOverrides.ContainsKey(game.Name),
                LumaFeatureEnabled     = LumaFeatureEnabled,
                IsLumaMode             = false,

                // Wiki/mod data left empty — Phase 2 MergeCards will fill these in:
                // Mod, WikiStatus, Maintainer, Notes, IsGenericMod, IsExternalOnly,
                // ExternalUrl, ExternalLabel, NexusUrl, DiscordUrl, NameUrl,
                // NexusModsUrl, PcgwUrl, UwFixUrl, UseUeExtended, IsNativeHdrGame
                WikiStatus             = "—",
            };

            // Dual-API state
            newCard.IsDualApiGame = GraphicsApiDetector.IsDualApi(newCard.DetectedApis);

            // Backup state is applied once below (after DLSS detection) from background-prefetched values,
            // avoiding 3× redundant UI-thread RefreshBackupState() disk scans per card.

            // ── Emulator detection (cached path) ───────────────────────────────
            if (game.Name.Equals("Ryubing", StringComparison.OrdinalIgnoreCase))
            {
                newCard.IsEmulator = true;
                newCard.VulkanRenderingPath = "Vulkan";
                if ((_manifest ?? cachedManifest)?.EmulatorGames?.TryGetValue("Ryubing", out var emuConfigCache) == true)
                {
                    newCard.EmulatorAddonNames = emuConfigCache.Addons;
                    newCard.Mod = new GameMod
                    {
                        Name = "Ryubing (9 games)",
                        Maintainer = "Souperman9",
                        SnapshotUrl = "emulator-bundle",
                        Status = "✅",
                    };
                }
            }

            // Display Commander from aux record (no filesystem scanning)
            if (dcRec != null)
            {
                newCard.DcStatus = GameStatus.Installed;
                newCard.DcInstalledFile = dcRec.InstalledAs;
                newCard.DcInstalledVersion = null; // Filled by Phase 2
            }

            // OptiScaler from aux record (no filesystem scanning)
            if (osRec != null && !is32Bit)
            {
                newCard.OsStatus = GameStatus.Installed;
                newCard.OsInstalledFile = osRec.InstalledAs;
                // Prefer the version recorded in rhi_install.txt — prefetched off UI thread.
                var osGameManifest = prefetch.InstallManifest(installPath);
                newCard.OsInstalledVersion = !string.IsNullOrEmpty(osGameManifest?.Version)
                    ? osGameManifest.Version
                    : osRec.OsVariant switch {
                        "Nightly" => !string.IsNullOrEmpty(osRec.OsNightlyBuild)
                            ? osRec.OsNightlyBuild
                            : _optiScalerService.StagedVersionNightly,
                        "DlssNr"  => _optiScalerService.StagedVersionDlssNr,
                        "F5"      => _optiScalerService.StagedVersionF5,
                        _ when OsVariants.IsCustom(osRec.OsVariant) => OsCustomBuildService.Get(osRec.OsVariant)?.Name ?? "Custom build",
                        _ when OsVariants.IsFork(osRec.OsVariant) => OsForkService.Get(osRec.OsVariant)?.StagedTag ?? "Fork",
                        _         => _optiScalerService.StagedVersion
                    };
            }

            // RE Framework from pre-indexed records: prefer Name+Store match, fallback to Name+InstallPath
            if (newCard.IsREEngineGame)
            {
                if (!refByNameStore.TryGetValue((game.Name, gameStore), out var refRec))
                    refByNamePath.TryGetValue((game.Name, installPath), out refRec);
                if (refRec != null)
                {
                    newCard.RefRecord = refRec;
                    newCard.RefStatus = GameStatus.Installed;
                    newCard.RefInstalledVersion = refRec.InstalledVersion;
                }
            }

            ApplyGyro4AllRecord(newCard, gyroRecords);

            // DXVK state from pre-indexed tracking records: prefer Name+Store match, fallback to Name+InstallPath
            if (!dxvkByNameStore.TryGetValue((game.Name, gameStore), out var dxvkRec))
                dxvkByNamePath.TryGetValue((game.Name, installPath), out dxvkRec);
            if (dxvkRec != null)
            {
                newCard.DxvkRecord = dxvkRec;
                newCard.DxvkStatus = GameStatus.Installed;
                newCard.DxvkInstalledVersion = dxvkRec.DxvkVersion;

                // Backfill per-game variant override for existing installs that predate
                // the auto-persist-on-install change. Same logic as BuildCards.
                var existingOverride = GetDxvkVariantOverride(game.Name, game.Source ?? "");
                if (existingOverride == null && dxvkRec.IsLiliumHdrMode)
                    SetDxvkVariantOverride(game.Name, "LiliumHdr", game.Source ?? "");

                // Any DXVK install (DX9 d3d9.dll, Lilium HDR, or DX10/DX11 dxgi.dll+d3d11.dll)
                // runs Vulkan via the DXVK layer. Detect DX10/DX11 installs via the
                // persisted VulkanRenderingPath="Vulkan" (loaded from _vulkanRenderingPaths
                // into newCard.VulkanRenderingPath at card construction above).
                bool isDxvkVulkanCache = dxvkRec.IsLiliumHdrMode
                    || dxvkRec.InstalledDlls.Contains("d3d9.dll")
                    || newCard.VulkanRenderingPath == "Vulkan";

                if (isDxvkVulkanCache)
                {
                    // Only flip GraphicsApi to Vulkan for DX9 direct mode.
                    // DX10/DX11+DXVK keeps GraphicsApi=DirectX11 so all guards work.
                    bool isDx9DxvkCache = dxvkRec.IsLiliumHdrMode || dxvkRec.InstalledDlls.Contains("d3d9.dll");
                    if (isDx9DxvkCache)
                    {
                        var originalApi = newCard.GraphicsApi;
                        if (originalApi is GraphicsApiType.DirectX8
                                        or GraphicsApiType.DirectX9
                                        or GraphicsApiType.DirectX10)
                            newCard.DetectedApis.Add(originalApi);
                        else if (newCard.DetectedApis.Count == 0 || !newCard.DetectedApis.Any(
                            a => a is GraphicsApiType.DirectX8 or GraphicsApiType.DirectX9 or GraphicsApiType.DirectX10))
                            newCard.DetectedApis.Add(GraphicsApiType.DirectX9);

                        newCard.DetectedApis.Add(GraphicsApiType.Vulkan);
                        newCard.GraphicsApi = GraphicsApiType.Vulkan;
                        newCard.IsDualApiGame = false;
                    }

                    newCard.VulkanRenderingPath = "Vulkan";

                    // The old DX aux record (e.g. d3d9.dll / dxgi.dll) is now stale —
                    // DXVK owns that file. Clear it so the Vulkan RS re-check fires below.
                    if (newCard.RsRecord != null
                        && dxvkRec.InstalledDlls.Any(d => d.Equals(newCard.RsRecord.InstalledAs, StringComparison.OrdinalIgnoreCase)))
                    {
                        newCard.RsRecord = null;
                        newCard.RsStatus = GameStatus.NotInstalled;
                        newCard.RsInstalledFile = null;
                    }
                }
            }
            // Game-name-keyed collections use composite keys: "GameName|Store"
            if (savedLib.DxvkEnabledGames.Contains(savedLibKey))
                newCard.DxvkEnabled = true;
            if (savedLib.DxvkInstalledVersions.TryGetValue(savedLibKey, out var savedDxvkVer) && newCard.DxvkInstalledVersion == null)
                newCard.DxvkInstalledVersion = savedDxvkVer;
            if (savedLib.ExcludeFromUpdateAllDxvk.Contains(savedLibKey))
                newCard.ExcludeFromUpdateAllDxvk = true;

            // Vulkan RS detection: if Lilium HDR mode set the game to Vulkan, RS status
            // depends on reshade.ini existence (prefetched off UI thread).
            bool vulkanRsIniExists = !string.IsNullOrEmpty(newCard.InstallPath)
                && prefetch.Exists(Path.Combine(newCard.InstallPath, "reshade.ini"));
            if (newCard.RequiresVulkanInstall && newCard.RsStatus == GameStatus.NotInstalled)
            {
                if (vulkanRsIniExists)
                {
                    newCard.RsStatus = GameStatus.Installed;
                    newCard.RsInstalledVersion = savedLib.RsInstalledVersions?.TryGetValue(savedLibKey, out var vulkanVer) == true
                        ? vulkanVer
                        : (!string.IsNullOrEmpty(globalBackup.VulkanLayerVersion)
                            ? globalBackup.VulkanLayerVersion
                            : AuxInstallService.ReadInstalledVersion(VulkanLayerService.LayerDirectory, VulkanLayerService.LayerDllName));
                }
            }

            // Engine version manifest override (for Game Pass / undetectable games)
            if (cachedManifest?.EngineHintOverrides != null
                && cachedManifest.EngineHintOverrides.TryGetValue(game.Name, out var manifestEngineHint2))
                newCard.EngineHint = manifestEngineHint2;

            // Engine version user override (for games where detection failed)
            if (newCard.EngineHint == "Unreal Engine" && _gameNameService.EngineVersionOverrides.TryGetValue(game.Name, out var evOverride2))
                newCard.EngineHint = evOverride2;

            // PCGW engine fallback — fills EngineHint when PE detection returned nothing.
            // Only applies when EngineHint is still empty after all other sources.
            if (string.IsNullOrEmpty(newCard.EngineHint))
            {
                var pcgwEngineInfo = _pcgwService.GetCachedApiInfo(game.Name, game.SteamAppId);
                if (pcgwEngineInfo?.Engine != null)
                    newCard.EngineHint = pcgwEngineInfo.Engine;
            }

            // Engine.ini path manifest override — fixes UE-Extended deployment to wrong folder
            // during Phase 1 (cache display) for games that have an engineIniPathOverrides entry.
            if (cachedManifest?.EngineIniPathOverrides != null
                && cachedManifest.EngineIniPathOverrides.TryGetValue(game.Name, out var eiOverrideCache)
                && !string.IsNullOrEmpty(eiOverrideCache))
                newCard.EngineIniProjectOverride = eiOverrideCache;

            // DOF Fix detection (prefetched off UI thread)
            newCard.IsDofFixEligible = _dofFixService.IsGameEligible(newCard.EngineHint, newCard.Is32Bit, game.Name);
            if (newCard.IsDofFixEligible && !string.IsNullOrEmpty(installPath) && prefetch.DofInstalled(installPath))
            {
                newCard.DofFixStatus = GameStatus.Installed;
                newCard.DofFixInstalledVersion = _dofFixService.StagedVersion;
            }

            // DLSS / Streamline: restore from cached paths (versions & backup markers prefetched off UI thread)
            long dlssStart = System.Diagnostics.Stopwatch.GetTimestamp();
            bool dlssHasBackup = false, dlssdHasBackup = false, dlssgHasBackup = false, dlssnrHasBackup = false;
            bool streamlineHasBackup = false, dlssnrIsCustom = false, streamlineIsCustom = false;
            if (savedLib.DlssPathsCache != null && savedLib.DlssPathsCache.TryGetValue(savedLibKey, out var dlssCache))
            {
                var detection = new DlssDetectionResult
                {
                    DlssPath = dlssCache.DlssPath,
                    DlssdPath = dlssCache.DlssdPath,
                    DlssgPath = dlssCache.DlssgPath,
                    DlssnrPath = dlssCache.DlssnrPath,
                    StreamlineFolder = dlssCache.StreamlineFolder,
                    StreamlineFiles = dlssCache.StreamlineFiles ?? new(),
                };
                // Set the interposer path using the canonical Streamline DLL rule (matching Detect / TryFastDetect)
                if (dlssCache.StreamlineFolder != null)
                {
                    var (bestSlPath, bestSlVer) = prefetch.PickBestStreamlineDll(dlssCache.StreamlineFolder);
                    detection.StreamlineInterposerPath = bestSlPath;
                    detection.StreamlineVersion = bestSlVer;
                    streamlineHasBackup = prefetch.StreamlineHasBackup(dlssCache.StreamlineFolder);
                    streamlineIsCustom = prefetch.StreamlineIsCustom(dlssCache.StreamlineFolder);
                }

                // Read current versions, backup markers, and disk-verified original versions from prefetched data.
                // Never reuse a stale cached Original*Version when no backup exists on disk.
                if (detection.DlssPath != null)
                {
                    detection.DlssVersion = prefetch.Version(detection.DlssPath);
                    dlssHasBackup = prefetch.Exists(detection.DlssPath + ".original");
                    detection.OriginalDlssVersion = dlssHasBackup
                        ? prefetch.ResolveOriginalDllVersion(detection.DlssPath, detection.DlssVersion)
                        : (DlssStreamlineService.IsUsableFileVersion(detection.DlssVersion) ? detection.DlssVersion : null);
                }
                if (detection.DlssdPath != null)
                {
                    detection.DlssdVersion = prefetch.Version(detection.DlssdPath);
                    dlssdHasBackup = prefetch.Exists(detection.DlssdPath + ".original");
                    detection.OriginalDlssdVersion = dlssdHasBackup
                        ? prefetch.ResolveOriginalDllVersion(detection.DlssdPath, detection.DlssdVersion)
                        : (DlssStreamlineService.IsUsableFileVersion(detection.DlssdVersion) ? detection.DlssdVersion : null);
                }
                if (detection.DlssgPath != null)
                {
                    detection.DlssgVersion = prefetch.Version(detection.DlssgPath);
                    dlssgHasBackup = prefetch.Exists(detection.DlssgPath + ".original");
                    detection.OriginalDlssgVersion = dlssgHasBackup
                        ? prefetch.ResolveOriginalDllVersion(detection.DlssgPath, detection.DlssgVersion)
                        : (DlssStreamlineService.IsUsableFileVersion(detection.DlssgVersion) ? detection.DlssgVersion : null);
                }
                if (detection.DlssnrPath != null)
                {
                    detection.DlssnrVersion = prefetch.NrVersion(detection.DlssnrPath); // real DLL behind an NR Cost Scaler proxy
                    dlssnrHasBackup = prefetch.Exists(detection.DlssnrPath + ".original");
                    dlssnrIsCustom = prefetch.Exists(detection.DlssnrPath + ".rhi_custom");
                    detection.OriginalDlssnrVersion = dlssnrHasBackup
                        ? prefetch.ResolveOriginalDllVersion(detection.DlssnrPath, detection.DlssnrVersion)
                        : (DlssStreamlineService.IsUsableFileVersion(detection.DlssnrVersion) ? detection.DlssnrVersion : null);
                }
                if (detection.StreamlineFolder != null && detection.StreamlineInterposerPath != null)
                {
                    detection.OriginalStreamlineVersion = streamlineHasBackup
                        ? (prefetch.StreamlineOriginalVersion(detection.StreamlineFolder, detection.StreamlineInterposerPath, detection.StreamlineVersion, installPath)
                            ?? (DlssStreamlineService.IsUsableFileVersion(dlssCache.OriginalStreamlineVersion) ? dlssCache.OriginalStreamlineVersion : null))
                        : (DlssStreamlineService.IsUsableFileVersion(detection.StreamlineVersion) ? detection.StreamlineVersion : null);
                }

                if (detection.HasAny)
                    newCard.ApplyDlssDetection(detection, refreshBackupState: false, prefetchedStreamlineIsCustom: streamlineIsCustom);
            }
            dlssTicks += System.Diagnostics.Stopwatch.GetTimestamp() - dlssStart;

            long backupStart = System.Diagnostics.Stopwatch.GetTimestamp();
            newCard.ApplyPrefetchedBackupState(
                dlssHasBackup, dlssdHasBackup, dlssgHasBackup, dlssnrHasBackup,
                streamlineHasBackup, dlssnrIsCustom, streamlineIsCustom,
                vulkanRsIniExists, in globalBackup);
            backupTicks += System.Diagnostics.Stopwatch.GetTimestamp() - backupStart;

            // DLSS / Streamline detection is NOT done via full recursive scan here (cache path)
            // because it's too slow for the UI thread. The background scan handles fresh detection.

            // ReLimiter detection (prefetched off UI thread — zero sync FileVersionInfo on UI thread)
            var ulDeployPathForCard = !string.IsNullOrEmpty(installPath) ? prefetch.AddonDeployPath(installPath) : null;
            if (!string.IsNullOrEmpty(installPath) && ulDeployPathForCard != null)
            {
                var ulFileName = GetUlFileName(is32Bit);
                var ulInAddon = Path.Combine(ulDeployPathForCard, ulFileName);
                var ulDirect = Path.Combine(installPath, ulFileName);
                string? ulFoundPath = prefetch.Exists(ulInAddon) ? ulInAddon
                    : (prefetch.Exists(ulDirect) ? ulDirect : null);
                if (ulFoundPath != null)
                {
                    newCard.UlStatus = GameStatus.Installed;
                    newCard.UlInstalledFile = ulFileName;
                    newCard.UlInstalledVersion = prefetch.UlAddonVersion(ulFoundPath)
                        ?? GetUlPinnedVersion(newCard.GameName, newCard.Source ?? "")?.TrimStart('v', 'V')
                        ?? prefetch.UlMetaVersion(is32Bit);
                }
            }

            // Strip DX11 from UE5+ games in cache phase too
            var clApiKey = GameKey.FromCard(game.Name, game.Source).ToKey();
            // The user's or the manifest's API wins over the guesses below. _manifest isn't loaded yet in this phase.
            bool clHasApiOverride = _apiOverrides.ContainsKey(clApiKey) || _apiOverrides.ContainsKey(game.Name)
                || cachedManifest?.GraphicsApiOverrides?.ContainsKey(game.Name) == true;
            if (engine == EngineType.Unreal
                && newCard.EngineHint.Contains("Unreal Engine 5.", StringComparison.OrdinalIgnoreCase)
                && !clHasApiOverride)
            {
                detectedApis.Remove(GraphicsApiType.DirectX11);
                if (graphicsApi == GraphicsApiType.DirectX11)
                    graphicsApi = GraphicsApiType.DirectX12;
                newCard.DetectedApis = detectedApis;
                newCard.GraphicsApi = graphicsApi;
            }

            // Unreal Legacy (UE1/2/3) games ran DX9. Cap DX11 shim back to DX9.
            if (newCard.EngineHint == "Unreal (Legacy)"
                && !clHasApiOverride
                && detectedApis.Contains(GraphicsApiType.DirectX9))
            {
                detectedApis.Remove(GraphicsApiType.DirectX11);
                if (graphicsApi == GraphicsApiType.DirectX11)
                    graphicsApi = GraphicsApiType.DirectX9;
                newCard.DetectedApis = detectedApis;
                newCard.GraphicsApi = graphicsApi;
            }

            // PCGW upgrade: promote DX11→DX12 when PCGW confirms DX12 (no override).
            // Also: when PE scan returned Unknown, trust PCGW's highest-priority API.
            if (!clHasApiOverride)
            {
                var pcgwInfo = _pcgwService.GetCachedApiInfo(game.Name, game.SteamAppId);
                if (pcgwInfo != null && pcgwInfo.HasDirectX12
                    && (newCard.GraphicsApi == GraphicsApiType.DirectX11
                        || newCard.GraphicsApi == GraphicsApiType.Unknown))
                {
                    newCard.GraphicsApi = GraphicsApiType.DirectX12;
                    newCard.DetectedApis.Add(GraphicsApiType.DirectX12);
                    bool isUnreal = engine == EngineType.Unreal
                        || (newCard.EngineHint?.Contains("Unreal", StringComparison.OrdinalIgnoreCase) == true);
                    if (!isUnreal)
                        newCard.DetectedApis.Remove(GraphicsApiType.DirectX11);
                }
                else if (pcgwInfo != null && newCard.GraphicsApi == GraphicsApiType.Unknown)
                {
                    var pcgwApi =
                        pcgwInfo.HasDirectX12 ? GraphicsApiType.DirectX12 :
                        pcgwInfo.HasVulkan    ? GraphicsApiType.Vulkan    :
                        pcgwInfo.HasDirectX11 ? GraphicsApiType.DirectX11 :
                        pcgwInfo.HasDirectX10 ? GraphicsApiType.DirectX10 :
                        pcgwInfo.HasDirectX9  ? GraphicsApiType.DirectX9  :
                        pcgwInfo.HasOpenGL    ? GraphicsApiType.OpenGL    :
                        GraphicsApiType.Unknown;
                    if (pcgwApi != GraphicsApiType.Unknown)
                    {
                        newCard.GraphicsApi = pcgwApi;
                        newCard.DetectedApis.Add(pcgwApi);
                    }
                }
                else if (pcgwInfo != null
                    && newCard.GraphicsApi == GraphicsApiType.DirectX9
                    && !pcgwInfo.HasDirectX9
                    && (pcgwInfo.HasDirectX11 || pcgwInfo.HasDirectX12 || pcgwInfo.HasVulkan))
                {
                    // PE scan returned DX9 but PCGW says the game doesn't support DX9 at all.
                    // Common for NW.js/Electron games whose runtime imports legacy D3D shims.
                    var pcgwApi =
                        pcgwInfo.HasDirectX12 ? GraphicsApiType.DirectX12 :
                        pcgwInfo.HasVulkan    ? GraphicsApiType.Vulkan    :
                        pcgwInfo.HasDirectX11 ? GraphicsApiType.DirectX11 :
                        GraphicsApiType.Unknown;
                    if (pcgwApi != GraphicsApiType.Unknown)
                    {
                        newCard.GraphicsApi = pcgwApi;
                        newCard.DetectedApis.Remove(GraphicsApiType.DirectX9);
                        newCard.DetectedApis.Add(pcgwApi);
                    }
                }

                // Apply scraped config file path to EngineIniProjectOverride for UE games —
                // only when manifest hasn't already set one (same logic as BuildCards).
                if (newCard.EngineIniProjectOverride == null
                    && (pcgwInfo?.ConfigPath != null || pcgwInfo?.ConfigPathXbox != null)
                    && (engine == EngineType.Unreal
                        || newCard.EngineHint?.Contains("Unreal", StringComparison.OrdinalIgnoreCase) == true))
                {
                    bool isXboxCard = string.Equals(game.Source, "Xbox", StringComparison.OrdinalIgnoreCase)
                                   || string.Equals(game.Source, "Game Pass", StringComparison.OrdinalIgnoreCase);
                    // Xbox: only apply when PCGW has an explicit Microsoft Store path
                    if (!isXboxCard || pcgwInfo?.ConfigPathXbox != null)
                    {
                        var chosenPath = AuxInstallService.PcgwConfigPathToCandidates(
                            isXboxCard ? pcgwInfo?.ConfigPathXbox : pcgwInfo?.ConfigPath);
                        if (chosenPath != null)
                            newCard.EngineIniProjectOverride = chosenPath;
                    }
                }
            }

            // Pre-compute the game's AppData/Documents config root path (prefetched off UI thread)
            newCard.GameConfigRootPath = !string.IsNullOrEmpty(newCard.InstallPath)
                ? prefetch.ConfigRoot(newCard.InstallPath, newCard.EngineIniProjectOverride, newCard.GameName)
                : null;

            // Luma matching (in-memory only, O(1) pre-indexed record lookup)
            var lumaMatch = MatchLumaGame(game.Name, cachedManifest, is32Bit: newCard.Is32Bit);
            if (lumaMatch != null)
            {
                newCard.LumaMod = lumaMatch;
                newCard.IsLumaMode = false;
                if (lumaByPath.TryGetValue(installPath, out var lumaRec))
                {
                    newCard.LumaRecord = lumaRec;
                    newCard.LumaStatus = GameStatus.Installed;
                }
            }
            else if (LumaFeatureEnabled
                && (engine == EngineType.Unreal || engine == EngineType.UnrealLegacy)
                && (graphicsApi == GraphicsApiType.DirectX11
                    || detectedApis.Contains(GraphicsApiType.DirectX11)
                    || IsUe4Hint(newCard.EngineHint))
                && !IsUe5OrHigher(game.Name, null))
            {
                bool lumaBlocked = _lumaGenericEntries.TryGetValue(game.Name, out var blockCheck)
                    && blockCheck.DlssFsrBlocked && !blockCheck.HdrSupported;
                if (!lumaBlocked)
                {
                // Generic Luma UE mod — available for all DX11 Unreal Engine games
                var genericLuma = new LumaMod
                {
                    Name = game.Name,
                    IsGenericLuma = true,
                    Author = "Pumbo",
                    DownloadUrl = "https://github.com/Filoppi/Luma-Framework/releases/latest/download/Luma-Unreal_Engine.zip",
                    Status = "✅",
                };
                // Notes from the scraped UE wiki table — populated when Phase 2 merge runs
                // (_lumaGenericEntries may be empty during cache phase; MergeCards will update)
                if (_lumaGenericEntries.TryGetValue(game.Name, out var cachedGenericEntry))
                    genericLuma.SpecialNotes = cachedGenericEntry.Notes;
                newCard.LumaMod = genericLuma;
                newCard.IsLumaMode = false;
                if (_lumaGenericEntries.TryGetValue(game.Name, out var clEntry))
                {
                    newCard.LumaHdrSupported = clEntry.HdrSupported;
                    newCard.LumaDlssFsrSupported = clEntry.DlssFsrSupported;
                }
                if (lumaByPath.TryGetValue(installPath, out var lumaRec))
                {
                    newCard.LumaRecord = lumaRec;
                    newCard.LumaStatus = GameStatus.Installed;
                }
                }
            }

            // ── Bespoke drag-dropped Luma fallback ─────────────────────────────
            if (newCard.LumaMod == null)
            {
                if (lumaByPath.TryGetValue(installPath, out var bespokeLumaRec))
                {
                    newCard.LumaMod = new LumaMod
                    {
                        Name = game.Name,
                        IsGenericLuma = false,
                        Status = "✅",
                    };
                    newCard.LumaRecord = bespokeLumaRec;
                    newCard.LumaStatus = GameStatus.Installed;
                }
            }

            // Restore update-available statuses from the saved snapshot
            if (savedLib.UpdateAvailableSnapshot != null
                && savedLib.UpdateAvailableSnapshot.TryGetValue(savedLibKey, out var updateFlags))
            {
                var flags = updateFlags.Split(',');
                foreach (var flag in flags)
                {
                    switch (flag.Trim())
                    {
                        case "RDX":  if (newCard.Status != GameStatus.NotInstalled && !newCard.ExcludeFromUpdateAllRenoDx) newCard.Status = GameStatus.UpdateAvailable; break;
                        case "RS":   if (newCard.RsStatus != GameStatus.NotInstalled && !newCard.ExcludeFromUpdateAllReShade) newCard.RsStatus = GameStatus.UpdateAvailable; break;
                        case "UL":   if (newCard.UlStatus != GameStatus.NotInstalled && !newCard.ExcludeFromUpdateAllUl && !IsUlPinned(newCard)) newCard.UlStatus = GameStatus.UpdateAvailable; break;
                        case "DC":   if (newCard.DcStatus != GameStatus.NotInstalled && !newCard.ExcludeFromUpdateAllDc) newCard.DcStatus = GameStatus.UpdateAvailable; break;
                        case "OS":   if (newCard.OsStatus != GameStatus.NotInstalled && !newCard.ExcludeFromUpdateAllOs) newCard.OsStatus = GameStatus.UpdateAvailable; break;
                        case "REF":  if (!newCard.ExcludeFromUpdateAllRef) newCard.RefStatus = GameStatus.UpdateAvailable; break;
                        case "DXVK": if (newCard.DxvkStatus != GameStatus.NotInstalled && !newCard.ExcludeFromUpdateAllDxvk) newCard.DxvkStatus = GameStatus.UpdateAvailable; break;
                        case "LUMA":
                            // Only restore Luma update indicator when NexusFileId is set (known Nexus file).
                            // Otherwise the background Nexus check decides again. (This used to reset the
                            // baseline keyed by the game's name, which is the RenoDX one, not Luma's.)
                            if (newCard.LumaRecord?.NexusFileId != null && !newCard.ExcludeFromUpdateAllLuma)
                                newCard.LumaStatus = GameStatus.UpdateAvailable;
                            break;
                    }
                }
            }

            // Set cached Vulkan layer state (checked once before the loop)
            newCard.SetVulkanLayerInstalled(vulkanLayerInstalled);

            // Set cached MFG state for Extras panel (prefetched off UI thread)
            {
                var installPathForMfg = newCard.InstallPath ?? "";
                var mfgAdaPath = !string.IsNullOrEmpty(installPathForMfg)
                    ? Path.Combine(ulDeployPathForCard ?? prefetch.AddonDeployPath(installPathForMfg), "renodx-mfgunlock.addon64")
                    : null;
                bool mfgAdaInstalled = (mfgAdaPath != null && prefetch.Exists(mfgAdaPath))
                    || (!string.IsNullOrEmpty(installPathForMfg)
                        && (prefetch.Exists(Path.Combine(installPathForMfg, MfgUnlockService.StandaloneMarkerFile))
                            || prefetch.Exists(Path.Combine(installPathForMfg, MfgUnlockService.Helper32Folder, MfgUnlockService.Helper32MarkerName))));

                var rtx40MfgDll = GetRtx40MfgInstalledAs(game.Name, game.Source ?? "");
                bool rtx40MfgInstalled = !string.IsNullOrEmpty(rtx40MfgDll)
                    && !string.IsNullOrEmpty(installPathForMfg)
                    && prefetch.Exists(Path.Combine(installPathForMfg, rtx40MfgDll));

                newCard.SetMfgState(mfgAdaInstalled, rtx40MfgInstalled, rtx40MfgInstalled);
            }

            cards.Add(newCard);
        }

        _allCards = cards;
        PropagateDispatcherToCards();
        static long Ms(long ticks) => ticks * 1000 / System.Diagnostics.Stopwatch.Frequency;
        long loopTicks = System.Diagnostics.Stopwatch.GetTimestamp() - loopStart;
        _crashReporter.Log($"[MainViewModel.LoadCacheAndBuildCardsAsync] Lightweight card build complete: {_allCards.Count} cards — "
            + $"loop {Ms(loopTicks)} ms: DLSS versions {Ms(dlssTicks)} ms, backup state {Ms(backupTicks)} ms, "
            + $"engine hint {Ms(engineHintTicks)} ms, other {Ms(loopTicks - dlssTicks - backupTicks - engineHintTicks)} ms; "
            + $"prefetch {Ms(prefetchTicks)} ms off the UI thread ({prefetch.Summary})");

        // 10. Apply card overrides and manifest card overrides
        //     (the cached manifest: _manifest isn't loaded yet in this phase)
        ApplyCardOverrides(_allCards);
        ApplyManifestCardOverrides(cachedManifest, _allCards);

        // Reconcile default naming for games without overrides
        ReconcileDefaultNaming();

        // Games removed from RHI stay out of the list
        _allCards = WithoutRemovedGames(_allCards);

        // Sort cards by game name
        _allCards = _allCards.OrderBy(c => c.GameName, StringComparer.OrdinalIgnoreCase).ToList();

        MarkRunningGames();

        // 11. Push to FilterViewModel, apply filter
        _filterViewModel.SetAllCards(_allCards);
        _filterViewModel.UpdateCounts();
        _filterViewModel.ApplyFilter();

        // Refresh the Update All button state from cached update statuses
        // Restore Nexus update indicators from persisted baselines
        var cachedNexusUpdates = _nexusUpdateService.GetCachedUpdates();
        if (cachedNexusUpdates.Count > 0)
        {
            foreach (var card in _allCards.Where(c => cachedNexusUpdates.Contains(c.GameName)
                && c.IsExternalOnly && c.Status == GameStatus.Installed && !c.ExcludeFromUpdateAllRenoDx))
            {
                card.Status = GameStatus.UpdateAvailable;
            }
            _crashReporter.Log($"[MainViewModel] Restored {cachedNexusUpdates.Count} Nexus update indicator(s) from cache");
        }
        NotifyUpdateButtonChanged();

        // 12. Cards are ready — suppress skeleton and show game list simultaneously.
        // IsLoading must go false BEFORE MarkInitialized so the UISync handler
        // sees HasInitialized=false and calls RemoveSkeletons().
        IsLoading = false;

        // 13. Restore selection from LastSelectedGameName (composite key format: "GameName|Store")
        if (!string.IsNullOrEmpty(LastSelectedGameName))
        {
            var key = GameKey.Parse(LastSelectedGameName);
            _crashReporter.Log($"[CacheLoad.Selection] Restoring from LastSelectedGameName='{LastSelectedGameName}' → parsed key Name='{key.Name}', Store='{key.Store}'");
            
            // Prefer exact match (name + store), fallback to name-only match
            var exactMatch = _allCards.FirstOrDefault(c => key.Matches(c.GameName, c.Source));
            var nameOnlyMatch = _allCards.FirstOrDefault(c => key.MatchesName(c.GameName));
            
            _crashReporter.Log($"[CacheLoad.Selection] exactMatch={(exactMatch != null ? $"'{exactMatch.GameName}|{exactMatch.Source}'" : "null")}, nameOnlyMatch={(nameOnlyMatch != null ? $"'{nameOnlyMatch.GameName}|{nameOnlyMatch.Source}'" : "null")}");
            
            var match = exactMatch ?? nameOnlyMatch;
            if (match != null)
            {
                _crashReporter.Log($"[CacheLoad.Selection] Selected '{match.GameName}|{match.Source}'");
                SelectedGame = match;
            }
        }

        // 14. Set StatusText to show cached game count
        StatusText    = Plural(_allCards.Count, "1 game", "{0} games");
        SubStatusText = "";

        _crashReporter.Log($"[MainViewModel.LoadCacheAndBuildCardsAsync] Cache phase complete — {_allCards.Count} cards displayed");
    }

}
