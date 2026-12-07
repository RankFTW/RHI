// MainViewModel.BuildCards.cs -- Card building, engine detection, and game matching.

using System.Collections.Concurrent;
using CommunityToolkit.Mvvm.Input;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json;
using RenoDXCommander.Models;
using RenoDXCommander.Services;

namespace RenoDXCommander.ViewModels;

public partial class MainViewModel
{
    private List<GameCardViewModel> BuildCards(
        List<DetectedGame> detectedGames,
        List<InstalledModRecord> records,
        List<AuxInstalledRecord> auxRecords,
        Dictionary<string, bool> addonCache,
        Dictionary<string, string> genericNotes)
    {
        var cards = new List<GameCardViewModel>();
        var genericUnreal = MakeGenericUnreal();
        var genericUnity  = MakeGenericUnity();

        // ── Apply splitGames manifest entries ─────────────────────────────────
        if (_manifest?.SplitGames != null && _manifest.SplitGames.Count > 0)
        {
            var expanded = new List<DetectedGame>();
            foreach (var game in detectedGames)
            {
                if (_manifest.SplitGames.TryGetValue(game.Name, out var splits) && splits.Count > 0)
                {
                    // Replace the single entry with N split entries
                    var basePath = game.InstallPath;
                    // If the detected path already includes a subpath (e.g. from installPathOverrides),
                    // go up to the common root first
                    foreach (var split in splits)
                    {
                        var splitPath = Path.Combine(basePath, split.SubPath);
                        // The sub-path comes from the remote manifest: it must stay inside the game folder
                        // (an empty sub-path means the game folder itself).
                        bool splitInside = string.IsNullOrEmpty(split.SubPath) || FileHelper.SafeCombine(basePath, split.SubPath) != null;
                        if (!splitInside)
                            _crashReporter.Log($"[BuildCards] splitGames sub-path for '{game.Name}' leaves the game folder, ignored: '{split.SubPath}'");
                        if (splitInside && Directory.Exists(splitPath))
                        {
                            expanded.Add(new DetectedGame
                            {
                                Name = split.Name,
                                InstallPath = splitPath,
                                Source = game.Source,
                                SteamAppId = game.SteamAppId,
                                EpicCatalogNamespace = game.EpicCatalogNamespace,
                                EpicCatalogItemId = game.EpicCatalogItemId,
                                EpicAppName = game.EpicAppName,
                            });
                        }
                    }
                    _crashReporter.Log($"[BuildCards] Split '{game.Name}' into {splits.Count} sub-games");
                }
                else
                {
                    expanded.Add(game);
                }
            }
            detectedGames = expanded;
        }

        // Load RE Framework install records for matching to cards
        var refRecords = _refService.GetRecords();
        var gyroRecords = Gyro4AllSvc.GetRecords();

        // Thread-safe caches populated during parallel detection, saved to library afterwards.
        var newEngineTypeCache   = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var newResolvedPathCache = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var newBitnessCache      = new ConcurrentDictionary<string, MachineType>(StringComparer.OrdinalIgnoreCase);
        var newEngineFolderStamps = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // Unknown-engine reuse: one folder fingerprint per game per run, shared by the
        // "is the cached Unknown still valid?" check and the value saved for next launch.
        var computedStamps = new ConcurrentDictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        string? StampFor(string rootKey, string root) =>
            computedStamps.GetOrAdd(rootKey, _ => EngineFolderStamp.Compute(root));
        bool UnknownStillValid(string rootKey, string root) =>
            _engineFolderStamps.TryGetValue(rootKey, out var saved) && saved == StampFor(rootKey, root);
        int engineScans = 0, unknownReused = 0, pcgwSkips = 0, wikiUnmatched = 0;

        // True when PCGW names an engine other than the ones detection looks for. Unreal (any
        // version), Unity and RE Engine — or no PCGW entry — still get the full scan, so a wrong
        // or missing PCGW entry can't stop a supported engine being detected.
        bool PcgwSaysOtherEngine(string gameName, int? steamAppId, out string? pcgwEngine)
        {
            pcgwEngine = _pcgwService.GetCachedApiInfo(gameName, steamAppId)?.Engine;
            if (string.IsNullOrWhiteSpace(pcgwEngine)) return false;
            return !(pcgwEngine.Contains("Unreal", StringComparison.OrdinalIgnoreCase)
                  || pcgwEngine.Contains("Unity", StringComparison.OrdinalIgnoreCase)
                  || pcgwEngine.Contains("RE Engine", StringComparison.OrdinalIgnoreCase));
        }
        long engineScanMs = 0;
        var detectTimer = System.Diagnostics.Stopwatch.StartNew();

        var gameInfos = detectedGames.AsParallel().Select(game =>
        {
            string installPath;
            EngineType engine;

            var rootKey = game.InstallPath.TrimEnd('\\', '/').ToLowerInvariant();

            // Check for manifest engine override first — if one exists, skip the
            // expensive filesystem-based engine detection entirely since the result
            // would be overridden anyway. This prevents repeated full directory
            // traversals for games with custom engine names (e.g. Northlight, Anvil)
            // that map to EngineType.Unknown and bypass the engine cache.
            var engineOverrideLabel = ResolveEngineOverride(game.Name, out var engineOverride);

            if (engineOverrideLabel != null
                && _resolvedPathCache.TryGetValue(rootKey, out var overrideCachedPath)
                && Directory.Exists(overrideCachedPath))
            {
                // Manifest override + cached path → skip detection completely
                installPath = overrideCachedPath;
                engine = engineOverride;
            }
            else if (engineOverrideLabel != null)
            {
                // Manifest override but no cached path → detect path only, use override engine
                (installPath, _) = _gameDetectionService.DetectEngineAndPath(game.InstallPath);
                engine = engineOverride;
            }
            else if (_engineTypeCache.TryGetValue(rootKey, out var cachedEngine)
                && _resolvedPathCache.TryGetValue(rootKey, out var cachedPath)
                && Directory.Exists(cachedPath)
                && (!string.Equals(cachedEngine, nameof(EngineType.Unknown), StringComparison.OrdinalIgnoreCase)
                    || UnknownStillValid(rootKey, game.InstallPath)))
            {
                // Known engines are reused as-is. Unknown is reused only while the folder
                // fingerprint is unchanged — a game still downloading or just patched re-scans.
                installPath = cachedPath;
                engine = Enum.TryParse<EngineType>(cachedEngine, out var e) ? e : EngineType.Unknown;
                if (engine == EngineType.Unknown) Interlocked.Increment(ref unknownReused);
            }
            else if (PcgwSaysOtherEngine(game.Name, game.SteamAppId, out var pcgwEngine))
            {
                // PCGW names an engine RHI has no special handling for (Frostbite, RAGE, Northlight…),
                // so the marker scan would only end in Unknown. Just find the exe folder.
                installPath = _gameDetectionService.DetectExeFolder(game.InstallPath);
                engine = EngineType.Unknown;
                Interlocked.Increment(ref pcgwSkips);
            }
            else
            {
                var scanTimer = System.Diagnostics.Stopwatch.StartNew();
                (installPath, engine) = _gameDetectionService.DetectEngineAndPath(game.InstallPath);
                Interlocked.Increment(ref engineScans);
                Interlocked.Add(ref engineScanMs, scanTimer.ElapsedMilliseconds);
            }

            // Apply manifest engine override (takes priority over auto-detection and cache)
            if (engineOverrideLabel != null) engine = engineOverride;

            // Record for saving
            newEngineTypeCache[rootKey]   = engine.ToString();
            newResolvedPathCache[rootKey] = installPath;
            if (engine == EngineType.Unknown && engineOverrideLabel == null)
            {
                var stamp = StampFor(rootKey, game.InstallPath);
                if (stamp != null) newEngineFolderStamps[rootKey] = stamp;
            }

            // Scan said Unknown or UE3 but the RHI DB / manifest says UE4/UE5 → treat as Unreal.
            // (A stray .u/.upk file makes a UE5 game look like UE3.) Applied after caching so
            // the saved scan result is left as it was.
            if ((engine == EngineType.Unknown || engine == EngineType.UnrealLegacy)
                && engineOverrideLabel == null
                && KnownUnrealFromData(game.Name, _manifest))
            {
                _crashReporter.Log($"[BuildCards] '{game.Name}': engine scan said {engine} — using Unreal from RHI DB/manifest");
                engine = EngineType.Unreal;
            }

            // Apply per-game install path overrides (e.g. Cyberpunk 2077 → bin\x64)
            // Supports pipe-separated paths (try each, use first that exists)
            if (_installPathOverrides.TryGetValue(game.Name, out var subPath))
            {
                var candidates = subPath.Split('|');
                foreach (var candidate in candidates)
                {
                    var trimmed = candidate.Trim();
                    var overridePath = Path.GetFullPath(Path.Combine(game.InstallPath, trimmed));
                    if (trimmed.StartsWith("..") || Directory.Exists(overridePath))
                    {
                        installPath = overridePath;
                        break;
                    }
                }
                // Moved install folders search for DLSS files from the game's root
                if (_installPathMigrationGames.Contains(game.Name))
                    DlssStreamlineService.RegisterMovedInstallRoot(installPath, game.InstallPath);
            }

            // Detect bitness: use cached value if available, otherwise run PE detection.
            // Cached 32-bit results are re-checked (cheap, few games): older versions could read
            // a 32-bit uninstaller (GOG unins000.exe) instead of the game's exe.
            MachineType machineType;
            var resolvedKey = installPath.ToLowerInvariant();
            if (_bitnessCache.TryGetValue(resolvedKey, out var cachedMachine) && cachedMachine != MachineType.I386)
            {
                machineType = cachedMachine;
            }
            else
            {
                machineType = _peHeaderService.DetectGameArchitecture(installPath);
            }
            newBitnessCache[resolvedKey] = machineType;

            var mod      = _gameDetectionService.MatchGame(game, _allMods, _nameMappings);
            if (mod == null) Interlocked.Increment(ref wikiUnmatched);
            // Wiki unlink: completely disconnect the game from wiki — no mod, no generic fallback
            bool isWikiUnlinked = _manifestWikiUnlinks.Contains(game.Name);
            if (isWikiUnlinked) mod = null;
            // Source engine games (RenoDXdb-source.json) share one addon
            if (mod == null && !isWikiUnlinked) mod = MakeGenericSourceFor(game.Name);
            // UnrealLegacy (UE3 and below) cannot use the RenoDX addon system — no fallback mod offered.
            var fallback = (mod == null && !isWikiUnlinked)
                           ? (engine == EngineType.Unreal      ? genericUnreal
                            : engine == EngineType.Unity       ? genericUnity : null) : null;

            // If the wiki mod matched but has no download URL (common for games listed
            // in the generic engine tables), inject the generic engine addon URL so the
            // install button works. The wiki mod's status and notes are preserved.
            if (mod != null && mod.SnapshotUrl == null && mod.NexusUrl == null && mod.DiscordUrl == null)
            {
                var engineFallback = engine == EngineType.Unreal ? genericUnreal
                                   : engine == EngineType.Unity  ? genericUnity : null;
                if (engineFallback != null)
                {
                    mod = new GameMod
                    {
                        Name            = mod.Name,
                        Maintainer      = engineFallback.Maintainer,
                        SnapshotUrl     = engineFallback.SnapshotUrl,
                        SnapshotUrl32   = engineFallback.SnapshotUrl32,
                        Status          = mod.Status,
                        Notes           = mod.Notes,
                        NameUrl         = mod.NameUrl,
                        IsGenericUnreal = engineFallback.IsGenericUnreal,
                        IsGenericUnity  = engineFallback.IsGenericUnity,
                    };
                    fallback = engineFallback;
                }
            }

            return (game, installPath, engine, mod, fallback, machineType, engineOverrideLabel);
        }).ToList();

        // Snapshot the new caches for SaveLibrary.
        _engineTypeCache   = new Dictionary<string, string>(newEngineTypeCache, StringComparer.OrdinalIgnoreCase);
        _resolvedPathCache = new Dictionary<string, string>(newResolvedPathCache, StringComparer.OrdinalIgnoreCase);
        _bitnessCache      = new Dictionary<string, MachineType>(newBitnessCache, StringComparer.OrdinalIgnoreCase);
        _engineFolderStamps = new Dictionary<string, string>(newEngineFolderStamps, StringComparer.OrdinalIgnoreCase);
        _crashReporter.Log($"[BuildCards] Engine detection: {detectTimer.ElapsedMilliseconds} ms for {gameInfos.Count} games — "
            + $"{engineScans} folder scans ({engineScanMs} ms total), {unknownReused} unchanged Unknown reused, "
            + $"{pcgwSkips} skipped via PCGW engine; {wikiUnmatched} games with no wiki match");
        var newAddonFileCache = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var safeAddonCache = new ConcurrentDictionary<string, bool>(addonCache, StringComparer.OrdinalIgnoreCase);
        var cardBag = new ConcurrentBag<GameCardViewModel>();

        var slowGameThresholdMs = 500; // Log games that take longer than this
        var gameTimings = new ConcurrentBag<(string name, long ms)>();

        // Check Vulkan layer status once before the parallel loop (avoid registry reads per-card)
        var vulkanLayerInstalled = VulkanLayerService.IsLayerInstalled();

        // Luma and DXVK install records, read once for the whole pass and only read inside the loop
        // (GetRecordByPath / FindRecord re-read their file on every call).
        var lumaRecords = LumaService.GetAllRecords();
        var dxvkRecords = _dxvkService.LoadAllRecords();

        // Pre-index normalized generic notes once for O(1) lookup inside Parallel.ForEach
        var normalizedGenericNotes = BuildNormalizedGenericNotes(genericNotes);

        // Batch DLSS scan-cache & trusted-path JSON flushes across the entire parallel build
        _dlssStreamlineService.BeginScanBatch();
        try
        {
        Parallel.ForEach(gameInfos, (item) =>
        {
            var gameStopwatch = System.Diagnostics.Stopwatch.StartNew();
            var (game, installPath, engine, mod, origFallback, detectedMachine, engineOverrideLabel) = item;

            // ── Targeted timing for slow games ───────────────────────────────────
            var phaseTimer = System.Diagnostics.Stopwatch.StartNew();
            void LogPhase(string phase)
            {
                var ms = phaseTimer.ElapsedMilliseconds;
                if (ms > 50) _crashReporter.Log($"[BuildCards.Phase] '{game.Name}' — {phase} took {ms}ms");
                phaseTimer.Restart();
            }
            // ─────────────────────────────────────────────────────────────────────
            // Always show every detected game — even if no wiki mod exists.
            // The card will have no install button if there's no snapshot URL,
            // but a RenoDX addon already on disk will still be detected and shown.
            // Wiki exclusion overrides everything — user explicitly wants no wiki match
            var fallback     = origFallback;  // mutable local copy
            var effectiveMod = _wikiExclusions.Contains(game.Name) ? null : (mod ?? fallback);

            var record = records.FirstOrDefault(r =>
                r.GameName.Equals(game.Name, StringComparison.OrdinalIgnoreCase) &&
                r.Store.Equals(game.Source ?? "", StringComparison.OrdinalIgnoreCase))
                ?? records.FirstOrDefault(r =>
                    r.GameName.Equals(game.Name, StringComparison.OrdinalIgnoreCase) &&
                    r.InstallPath.Equals(installPath, StringComparison.OrdinalIgnoreCase));

            // ── Path reconciliation for RenoDX mod records ────────────────────────
            // Xbox/Microsoft Store games change install paths on every update
            // (e.g. version number embedded in the WindowsApps folder name).
            // When the record's GameName matches but InstallPath differs, try to
            // migrate the addon file to the new path so the mod stays detected.
            if (record != null
                && !record.InstallPath.Equals(installPath, StringComparison.OrdinalIgnoreCase)
                && !ShouldDeferPathReconciliation(game.Name, game.Source, record.InstallPath))
            {
                var oldPath = record.InstallPath;

                // Skip reconciliation if the old path is a parent of the new path (subfolder case).
                // e.g. old="\The Witcher 3", new="\The Witcher 3\bin\x64_dx12" — the new path is
                // just a corrected subfolder, not a genuine move. Copying the old addon here would
                // overwrite a newly-installed different addon with the wrong file.
                bool oldIsParentOfNew = installPath.StartsWith(oldPath.TrimEnd('\\', '/') + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase);

                if (!oldIsParentOfNew)
                {
                var addonFile = record.AddonFileName;
                // Check both raw install path and addon deploy subfolder
                var newDeployPath = ModInstallService.GetAddonDeployPath(installPath);
                var newFilePath = string.IsNullOrEmpty(addonFile) ? null : Path.Combine(newDeployPath, addonFile);
                var newFilePathRoot = string.IsNullOrEmpty(addonFile) ? null : Path.Combine(installPath, addonFile);
                var oldDeployPath = Directory.Exists(oldPath) ? ModInstallService.GetAddonDeployPath(oldPath) : oldPath;
                var oldFilePath = string.IsNullOrEmpty(addonFile) ? null : Path.Combine(oldDeployPath, addonFile);
                var oldFilePathRoot = string.IsNullOrEmpty(addonFile) ? null : Path.Combine(oldPath, addonFile);

                if ((newFilePath != null && File.Exists(newFilePath)) || (newFilePathRoot != null && File.Exists(newFilePathRoot)))
                {
                    // Addon already exists at the new path (user may have reinstalled)
                    _crashReporter.Log($"[BuildCards] Path reconciliation: '{game.Name}' path changed '{oldPath}' → '{installPath}', addon already at new path");
                }
                else if ((oldFilePath != null && File.Exists(oldFilePath)) || (oldFilePathRoot != null && File.Exists(oldFilePathRoot)))
                {
                    var sourceFile = (oldFilePath != null && File.Exists(oldFilePath)) ? oldFilePath : oldFilePathRoot!;
                    // Try to copy the addon from the old path to the new path
                    try
                    {
                        Directory.CreateDirectory(newDeployPath);
                        File.Copy(sourceFile, newFilePath ?? Path.Combine(newDeployPath, addonFile!), overwrite: true);
                        _crashReporter.Log($"[BuildCards] Path reconciliation: '{game.Name}' copied addon '{addonFile}' from '{oldPath}' → '{installPath}'");
                    }
                    catch (Exception ex)
                    {
                        // WindowsApps or other restricted paths may deny access — that's OK
                        _crashReporter.Log($"[BuildCards] Path reconciliation: '{game.Name}' failed to copy addon from '{oldPath}' → '{installPath}' — {ex.Message}");
                    }
                }
                else
                {
                    _crashReporter.Log($"[BuildCards] Path reconciliation: '{game.Name}' path changed '{oldPath}' → '{installPath}', addon not found at either path (mod lost during game update)");
                }
                } // end !oldIsParentOfNew

                // Always update the record to the new detected path
                record.InstallPath = installPath;
                _installer.SaveRecordPublic(record);
            }

            // Fallback: match by InstallPath for records saved with mod name instead of game name
            // (e.g. "Generic Unreal Engine" from before the fix).
            if (record == null)
            {
                record = records.FirstOrDefault(r =>
                    r.InstallPath.Equals(installPath, StringComparison.OrdinalIgnoreCase));
                if (record != null)
                {
                    // Fix the record's GameName so future lookups work correctly
                    record.GameName = game.Name;
                    _installer.SaveRecordPublic(record);
                }
            }

            // Always scan disk for renodx-* addon files — catches manual installs and
            // games not yet on the wiki that already have a mod installed.
            // Use the addon file cache to skip expensive recursive scans on subsequent launches.
            // Skip for emulator cards — they manage their own addon state.
            string? addonOnDisk = null;
            var cacheKey = installPath.ToLowerInvariant();
            bool isEmulatorGame = game.Name.Equals("Ryubing", StringComparison.OrdinalIgnoreCase);

            if (isEmulatorGame)
            {
                // Emulator cards skip addon scan — handled by emulator setup below
            }
            else if (record != null)
            {
                var expectedFile = record.AddonFileName;
                if (!string.IsNullOrEmpty(expectedFile)
                    && File.Exists(Path.Combine(installPath, expectedFile)))
                {
                    addonOnDisk = expectedFile;
                }
                else
                {
                    // Record exists but file not at expected location — rescan
                    addonOnDisk = ScanForInstalledAddon(installPath, effectiveMod);
                }
            }
            else if (_addonFileCache.TryGetValue(cacheKey, out var cachedAddonFile))
            {
                if (!string.IsNullOrEmpty(cachedAddonFile)
                    && File.Exists(Path.Combine(installPath, cachedAddonFile)))
                {
                    addonOnDisk = cachedAddonFile;
                }
                else if (!string.IsNullOrEmpty(cachedAddonFile))
                {
                    // Cache says an addon was here but the file is gone — rescan
                    addonOnDisk = ScanForInstalledAddon(installPath, effectiveMod);
                }
                else
                {
                    // Cache says "" (no addon on previous scan) — do a quick direct check
                    // in case the user installed one since the last full scan.
                    addonOnDisk = ScanForInstalledAddonQuick(installPath, effectiveMod);
                }
            }
            else if (safeAddonCache.TryGetValue(cacheKey, out _))
            {
                addonOnDisk = ScanForInstalledAddon(installPath, effectiveMod);
            }
            else
            {
                addonOnDisk = ScanForInstalledAddon(installPath, effectiveMod);
                safeAddonCache[cacheKey] = addonOnDisk != null;
            }
            newAddonFileCache[cacheKey] = addonOnDisk ?? "";
            LogPhase("AddonScan");
            // The addon's real name: "renodx-x (1).addon64" (a second download) is renodx-x.addon64.
            // Used for every "which addon is this" check; the record keeps the name on disk.
            string? addonName = addonOnDisk == null ? null : AddonFileNames.Canonical(addonOnDisk);

            if (addonOnDisk != null && record == null)
            {
                // Use ResolveAddonUrl so files like renodx-ue-extended.addon64 get their
                // correct source URL rather than the generic CDN URL from effectiveMod.
                record = new InstalledModRecord
                {
                    GameName      = game.Name,
                    InstallPath   = installPath,
                    Store         = game.Source ?? "",
                    AddonFileName = addonOnDisk,
                    InstalledAt   = FoundAddonWriteTimeUtc(installPath, addonOnDisk),
                    SnapshotUrl   = ResolveAddonUrl(addonName!),
                };
                _installer.SaveRecordPublic(record);
            }
            else if (addonOnDisk == null && record != null)
            {
                // DB record exists but addon file is no longer on disk — user manually removed it.
                // Remove the stale record so the card shows Available rather than Installed.
                _installer.RemoveRecord(record);
                record = null;
            }
            else if (addonOnDisk != null && record != null)
                FollowRenamedAddon(record, addonOnDisk);

            // If the installed addon on disk has a different source URL than what the
            // wiki mod specifies (e.g. renodx-ue-extended.addon64 on a generic UE card),
            // patch effectiveMod so the install/update button uses the correct URL.
            if (addonOnDisk != null && effectiveMod?.SnapshotUrl != null
                && _addonFileUrlOverrides.TryGetValue(addonName!, out var addonOverrideUrl))
            {
                effectiveMod = new GameMod
                {
                    Name        = effectiveMod.Name,
                    Maintainer  = effectiveMod.Maintainer,
                    SnapshotUrl = addonOverrideUrl,
                    Status      = effectiveMod.Status,
                    Notes       = effectiveMod.Notes,
                    NexusUrl    = effectiveMod.NexusUrl,
                    DiscordUrl  = effectiveMod.DiscordUrl,
                    NameUrl     = effectiveMod.NameUrl,
                    IsGenericUnreal = effectiveMod.IsGenericUnreal,
                    IsGenericUnity  = effectiveMod.IsGenericUnity,
                    IsGenericSource = effectiveMod.IsGenericSource,
                };
            }

            // Named addon found on disk but no wiki entry exists → show Discord link
            // so the user can find support/info for their mod.
            if (addonOnDisk != null && effectiveMod == null)
            {
                effectiveMod = new GameMod
                {
                    Name       = game.Name,
                    Status     = "💬",
                    DiscordUrl = "https://discord.gg/gF4GRJWZ2A",
                };
            }

            // ── Manifest snapshot override ────────────────────────────────────────
            // If the manifest provides a direct snapshot URL for this game, inject it
            // into the effectiveMod. This handles cases where the wiki parser fails to
            // capture the snapshot link or the name mapping doesn't resolve correctly.
            if (_manifest?.SnapshotOverrides != null
                && _manifest.SnapshotOverrides.TryGetValue(game.Name, out var snapshotOverrideUrl)
                && !string.IsNullOrEmpty(snapshotOverrideUrl))
            {
                if (effectiveMod != null)
                {
                    effectiveMod.SnapshotUrl = snapshotOverrideUrl;
                }
                else
                {
                    effectiveMod = new GameMod
                    {
                        Name        = game.Name,
                        SnapshotUrl = snapshotOverrideUrl,
                        Status      = "✅",
                    };
                }
            }

            // Apply UE-Extended preference.
            // New default: all games with only the generic UE fallback (no named mod) use UE-Extended.
            // Overrides (highest priority first):
            //   1. NativeHDR games → always UE-Extended
            //   2. Manifest noUeExtendedGames → always standard generic
            //   3. User opt-out (_ueExtendedOptOutGames) → standard generic
            //   4. Addon already on disk → respect whatever is installed
            //   5. Explicit user opt-in (_ueExtendedGames) → UE-Extended
            //   6. Default: any generic UE card (IsGenericUnreal) → UE-Extended
            bool isNativeHdr = IsNativeHdrGameMatch(game.Name);
            bool noUeExtended = (_manifestNoUeExtendedGames.Contains(game.Name))
                             || (_gameNameService.UeExtendedOptOutGames.Contains(game.Name));
            // Only apply UE-Extended when there is no named mod available.
            // A named mod (non-generic) always takes priority — UE-Extended is only for games
            // without a dedicated RenoDX mod on the wiki.
            bool hasNamedMod = effectiveMod != null && !effectiveMod.IsGenericUnreal && !effectiveMod.IsGenericUnity
                             && effectiveMod.SnapshotUrl != null;
            // Also block UE-Extended if a non-UE-Extended addon is already on disk
            // (e.g. a Discord mod that was drag-dropped — DiscordUrl set, SnapshotUrl null)
            bool hasNamedAddonOnDisk = addonName != null
                                    && !addonName.Equals(UeExtendedFile, StringComparison.OrdinalIgnoreCase)
                                    && !addonName.Equals(GenericUnrealFile, StringComparison.OrdinalIgnoreCase);
            // When a named addon is on disk but no wiki mod exists, replace the generic
            // engine fallback with a Discord link so the button shows "Download from Discord"
            // instead of "Reinstall RenoDX/UE-Extended".
            if (hasNamedAddonOnDisk && effectiveMod?.IsGenericUnreal == true)
            {
                effectiveMod = new GameMod
                {
                    Name       = game.Name,
                    Status     = "💬",
                    DiscordUrl = "https://discord.gg/gF4GRJWZ2A",
                };
            }
            // User explicit opt-in bypasses the hasNamedMod gate
            bool userExplicitUeExt = IsUeExtendedGameMatch(game.Name);
            bool useUeExt = !noUeExtended && (!hasNamedMod || isNativeHdr || userExplicitUeExt) && !hasNamedAddonOnDisk
                         && ((UeExtendedFile.Equals(addonName, StringComparison.OrdinalIgnoreCase))
                             || userExplicitUeExt
                             || isNativeHdr
                             || (effectiveMod?.IsGenericUnreal == true));
            if (useUeExt && effectiveMod != null)
            {
                // Create or override the mod to use UE-Extended URL
                effectiveMod = new GameMod
                {
                    Name            = effectiveMod?.Name ?? "Generic Unreal Engine",
                    Maintainer      = effectiveMod?.Maintainer ?? "ShortFuse",
                    SnapshotUrl     = UeExtendedUrl,
                    Status          = effectiveMod?.Status ?? "✅",
                    Notes           = effectiveMod?.Notes,
                    IsGenericUnreal = true,
                };
                // Persist preference if it was detected from disk or the game is native HDR
                if (UeExtendedFile.Equals(addonName, StringComparison.OrdinalIgnoreCase) || isNativeHdr)
                    _ueExtendedGames.Add(game.Name);
            }
            // UE-Extended whitelist games that have no engine detected — force them to use UE-Extended
            else if (useUeExt && effectiveMod == null)
            {
                effectiveMod = new GameMod
                {
                    Name            = "Generic Unreal Engine",
                    Maintainer      = "ShortFuse",
                    SnapshotUrl     = UeExtendedUrl,
                    Status          = "✅",
                    IsGenericUnreal = true,
                };
                fallback = effectiveMod;
                if (isNativeHdr)
                    _ueExtendedGames.Add(game.Name);
            }

            // UE-Extended whitelist supersedes Nexus/Discord external links — force installable
            if (useUeExt && effectiveMod != null)
            {
                // Strip Nexus/Discord links so the card shows install/update/reinstall buttons
                effectiveMod.NexusUrl   = null;
                effectiveMod.DiscordUrl = null;
            }

            // Look up aux records for this game
            var rsRec = auxRecords.FirstOrDefault(r =>
                r.GameName.Equals(game.Name, StringComparison.OrdinalIgnoreCase) &&
                r.Store.Equals(game.Source ?? "", StringComparison.OrdinalIgnoreCase) &&
                (r.AddonType == AuxInstallService.TypeReShade || r.AddonType == AuxInstallService.TypeReShadeNormal))
                ?? auxRecords.FirstOrDefault(r =>
                    r.GameName.Equals(game.Name, StringComparison.OrdinalIgnoreCase) &&
                    r.InstallPath.Equals(installPath, StringComparison.OrdinalIgnoreCase) &&
                    (r.AddonType == AuxInstallService.TypeReShade || r.AddonType == AuxInstallService.TypeReShadeNormal));

            // ── Path reconciliation for ReShade aux records ───────────────────────
            // Same Xbox/Microsoft Store path-change issue as RenoDX mod records above.
            if (rsRec != null
                && !rsRec.InstallPath.Equals(installPath, StringComparison.OrdinalIgnoreCase)
                && !ShouldDeferPathReconciliation(game.Name, game.Source, rsRec.InstallPath))
            {
                var oldRsPath = rsRec.InstallPath;
                var rsFile = rsRec.InstalledAs;
                var newRsFilePath = string.IsNullOrEmpty(rsFile) ? null : Path.Combine(installPath, rsFile);
                var oldRsFilePath = string.IsNullOrEmpty(rsFile) ? null : Path.Combine(oldRsPath, rsFile);

                if (newRsFilePath != null && File.Exists(newRsFilePath))
                {
                    _crashReporter.Log($"[BuildCards] RS path reconciliation: '{game.Name}' path changed '{oldRsPath}' → '{installPath}', ReShade already at new path");
                }
                else if (oldRsFilePath != null && File.Exists(oldRsFilePath))
                {
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(newRsFilePath!)!);
                        File.Copy(oldRsFilePath, newRsFilePath!, overwrite: true);
                        _crashReporter.Log($"[BuildCards] RS path reconciliation: '{game.Name}' copied ReShade '{rsFile}' from '{oldRsPath}' → '{installPath}'");
                    }
                    catch (Exception ex)
                    {
                        _crashReporter.Log($"[BuildCards] RS path reconciliation: '{game.Name}' failed to copy ReShade from '{oldRsPath}' → '{installPath}' — {ex.Message}");
                    }
                }
                else
                {
                    _crashReporter.Log($"[BuildCards] RS path reconciliation: '{game.Name}' path changed '{oldRsPath}' → '{installPath}', ReShade not found at either path");
                }

                rsRec.InstallPath = installPath;
                _auxInstaller.SaveAuxRecord(rsRec);
            }

            // Verify DB records against disk — if the file no longer exists the record is stale.
            // This handles the case where the user manually deleted files without using RDXC.
            // Exception: WindowsApps games pending auto-reinstall — keep the record so the card
            // still shows as installed and the reinstall can proceed.
            if (rsRec != null && !File.Exists(Path.Combine(rsRec.InstallPath, rsRec.InstalledAs)))
            {
                _auxInstaller.RemoveRecord(rsRec);
                rsRec = null;
            }

            // ── Disk detection for ReShade ────────────────────────────────────────
            // If no DB record exists, scan disk for the known filenames so that
            // manually installed or previously installed instances are shown correctly.
            //
            // IMPORTANT: Skip filenames that are already claimed by DC via its
            // AuxInstalledRecord or DLL override config, to avoid misidentifying
            // a renamed DC file as ReShade.
            var dcRecForExclusion = auxRecords.FirstOrDefault(r =>
                r.GameName.Equals(game.Name, StringComparison.OrdinalIgnoreCase) &&
                r.Store.Equals(game.Source ?? "", StringComparison.OrdinalIgnoreCase) &&
                r.AddonType == "DisplayCommander")
                ?? auxRecords.FirstOrDefault(r =>
                    r.GameName.Equals(game.Name, StringComparison.OrdinalIgnoreCase) &&
                    r.InstallPath.Equals(installPath, StringComparison.OrdinalIgnoreCase) &&
                    r.AddonType == "DisplayCommander");
            var dcClaimedFileName = dcRecForExclusion?.InstalledAs;

            if (rsRec == null)
            {
                // Custom DLLs the user installed through RHI are never ReShade (a ReShade fork dropped in Custom\DLLs\ would match)
                var customDllNames = CustomDllService.OwnersInFolder(installPath);
                // dxgi.dll — only attribute to ReShade if positively identified as ReShade
                // AND not already claimed by DC
                var dxgiPath = Path.Combine(installPath, AuxInstallService.RsNormalName);
                bool dxgiClaimedByDc = dcClaimedFileName != null &&
                    dcClaimedFileName.Equals(AuxInstallService.RsNormalName, StringComparison.OrdinalIgnoreCase);
                if (!dxgiClaimedByDc && !customDllNames.ContainsKey(AuxInstallService.RsNormalName) && File.Exists(dxgiPath) && AuxInstallService.IsReShadeFile(dxgiPath))
                {
                    rsRec = new AuxInstalledRecord
                    {
                        GameName    = game.Name,
                        InstallPath = installPath,
                        Store       = game.Source ?? "",
                        AddonType   = AuxInstallService.TypeReShade,
                        InstalledAs = AuxInstallService.RsNormalName,
                        InstalledAt = File.GetLastWriteTimeUtc(dxgiPath),
                    };
                }
                else
                {
                    // Content-based fallback: scan known proxy DLL names for ReShade binary signatures.
                    // ReShade can only inject via specific Windows system DLL proxies, so we only
                    // check those names rather than every DLL in the folder.
                    // Skip WindowsApps paths — always access-denied
                    bool isWinAppsRs = XboxPaths.IsWindowsApps(installPath);
                    if (!isWinAppsRs)
                    try
                    {
                        foreach (var proxyName in DllOverrideConstants.CommonDllNames)
                        {
                            // Skip filenames already checked above
                            if (proxyName.Equals(AuxInstallService.RsNormalName, StringComparison.OrdinalIgnoreCase))
                                continue;

                            // Skip filenames claimed by DC via override
                            if (dcClaimedFileName != null &&
                                proxyName.Equals(dcClaimedFileName, StringComparison.OrdinalIgnoreCase))
                                continue;

                            if (customDllNames.ContainsKey(proxyName))
                                continue;

                            var candidatePath = Path.Combine(installPath, proxyName);
                            if (!File.Exists(candidatePath))
                                continue;

                            if (AuxInstallService.IsReShadeFileStrict(candidatePath))
                            {
                                rsRec = new AuxInstalledRecord
                                {
                                    GameName    = game.Name,
                                    InstallPath = installPath,
                                    Store       = game.Source ?? "",
                                    AddonType   = AuxInstallService.TypeReShade,
                                    InstalledAs = proxyName,
                                    InstalledAt = File.GetLastWriteTimeUtc(candidatePath),
                                };
                                break;
                            }
                        }
                    }
                    catch (Exception) { /* Permission or IO errors — skip gracefully */ }
                }
            }

            // Composite key for per-game settings lookups
            var gameKey = GameKey.FromCard(game.Name, game.Source).ToKey();

            // Pre-compute Luma match before card initializer (needed for LumaRenodxCompatible)
            var lumaMatch = MatchLumaGame(game.Name);
            LogPhase("LumaMatch");

            var newCard = new GameCardViewModel
            {
                GameName               = game.Name,
                Mod                    = effectiveMod,
                DetectedGame           = game,
                InstallPath            = installPath,
                Source                 = game.Source ?? "",
                InstalledRecord        = record,
                Status                 = record != null ? GameStatus.Installed : GameStatus.Available,
                WikiStatus             = _wikiExclusions.Contains(game.Name)
                                          ? "—"
                                          : (effectiveMod?.SnapshotUrl == null && effectiveMod?.DiscordUrl != null && effectiveMod?.NexusUrl == null)
                                          ? "💬"
                                          : (mod == null && fallback != null && !useUeExt && !isNativeHdr)
                                            ? "?"
                                            : effectiveMod?.Status ?? "—",
                Maintainer             = effectiveMod?.Maintainer ?? "",
                IsGenericMod           = useUeExt || (fallback != null && mod == null),
                EngineHint             = engineOverrideLabel != null
                                       ? (useUeExt && engine == EngineType.Unknown ? FormatEngineHint(EngineType.Unreal, installPath) : engineOverrideLabel)
                                       : (useUeExt && engine == EngineType.Unknown) ? FormatEngineHint(EngineType.Unreal, installPath)
                                       : engine == EngineType.Unreal       ? FormatEngineHint(EngineType.Unreal, installPath)
                                       : engine == EngineType.UnrealLegacy ? "Unreal (Legacy)"
                                       : engine == EngineType.Unity        ? "Unity"
                                       : engine == EngineType.REEngine     ? "RE Engine" : "",
                Notes                  = effectiveMod != null ? BuildNotes(game.Name, effectiveMod, fallback, genericNotes, isNativeHdr, normalizedGenericNotes) : "",
                InstalledAddonFileName = record?.AddonFileName,
                RdxInstalledVersion = record != null ? AuxInstallService.ReadInstalledVersion(record.InstallPath, record.AddonFileName) : null,
                IsHidden               = _hiddenGames.Contains(gameKey),
                IsFavourite            = _favouriteGames.Contains(gameKey),
                IsManuallyAdded        = game.IsManuallyAdded,
                UseUeExtended          = useUeExt,
                IsRtxHdrEnabled        = _gameNameService.RtxHdrGames.Contains(game.Name),
                IsAutoHdrEnabled       = _gameNameService.AutoHdrGames.Contains(game.Name),
                AutoHdrStrength        = _gameNameService.AutoHdrStrengths.TryGetValue(game.Name, out var ahStr) ? ahStr : 50,
                IsExternalOnly         = _wikiExclusions.Contains(game.Name)
                                         ? false
                                         : effectiveMod?.SnapshotUrl == null &&
                                           (effectiveMod?.NexusUrl != null || effectiveMod?.DiscordUrl != null),
                ExternalUrl            = _wikiExclusions.Contains(game.Name)
                                         ? ""
                                         : effectiveMod?.NexusUrl ?? effectiveMod?.DiscordUrl ?? "",
                ExternalLabel          = _wikiExclusions.Contains(game.Name)
                                         ? ""
                                         : effectiveMod?.NexusUrl != null ? "Download from Nexus Mods" : "Download from Discord",
                NexusUrl               = effectiveMod?.NexusUrl,
                DiscordUrl             = _wikiExclusions.Contains(game.Name)
                                         ? null
                                         : effectiveMod?.DiscordUrl,
                NameUrl                = effectiveMod?.NameUrl,
                ExcludeFromUpdateAllReShade = _gameNameService.UpdateAllExcludedReShade.Contains(gameKey),
                ExcludeFromUpdateAllRenoDx  = _gameNameService.UpdateAllExcludedRenoDx.Contains(gameKey),
                ExcludeFromUpdateAllUl      = _gameNameService.UpdateAllExcludedUl.Contains(gameKey),
                ExcludeFromUpdateAllDc      = _gameNameService.UpdateAllExcludedDc.Contains(gameKey),
                ExcludeFromUpdateAllOs      = _gameNameService.UpdateAllExcludedOs.Contains(gameKey),
                ExcludeFromUpdateAllRef     = _gameNameService.UpdateAllExcludedRef.Contains(gameKey),
                UseNormalReShade           = _gameNameService.NormalReShadeGames.Contains(gameKey),
                ShaderModeOverride     = _perGameShaderMode.TryGetValue(gameKey, out var smBc) ? smBc : null,
                Is32Bit                = ResolveIs32Bit(game.Name, detectedMachine, game.Source ?? ""),
                GraphicsApi            = DetectGraphicsApi(installPath, engine, game.Name, game.Source),
                DetectedApis           = _DetectAllApisForCard(installPath, game.Name, game.Source),
                VulkanRenderingPath    = _vulkanRenderingPaths.TryGetValue(gameKey, out var vrpBc) ? vrpBc : "DirectX",
                DllOverrideEnabled     = _dllOverrides.ContainsKey(game.Name),
                IsNativeHdrGame        = isNativeHdr,
                IsManifestUeExtended   = useUeExt && !isNativeHdr,
                LumaRenodxCompatible   = lumaMatch != null,
                EngineIniProjectOverride = _manifest?.EngineIniPathOverrides?.TryGetValue(game.Name, out var eiOverride) == true ? eiOverride : null,
                RsRecord               = rsRec,
                RsStatus               = rsRec != null ? GameStatus.Installed : GameStatus.NotInstalled,
                RsInstalledFile        = rsRec?.InstalledAs,
                RsInstalledVersion     = rsRec != null ? AuxInstallService.ReadInstalledVersion(rsRec.InstallPath, rsRec.InstalledAs) : null,
                IsREEngineGame         = engine == EngineType.REEngine,
            };
            LogPhase("CardInit"); // audit P9(b): marks inside the old "ReLimiter" span

            // ── Emulator detection ─────────────────────────────────────────────────
            if (game.Name.Equals("Ryubing", StringComparison.OrdinalIgnoreCase))
            {
                newCard.IsEmulator = true;
                newCard.VulkanRenderingPath = "Vulkan";
                if (_manifest?.EmulatorGames?.TryGetValue("Ryubing", out var emuConfigBc) == true)
                {
                    newCard.EmulatorAddonNames = emuConfigBc.Addons;
                    newCard.Mod = new GameMod
                    {
                        Name = "Ryubing (9 games)",
                        Maintainer = "Souperman9",
                        SnapshotUrl = "emulator-bundle",
                        Status = "✅",
                    };

                    // Detect existing addons
                    var emuDeployPath = ModInstallService.GetAddonDeployPath(installPath);
                    int emuFoundCount = 0;
                    foreach (var wikiName in emuConfigBc.Addons)
                    {
                        var emuMod = _allMods.FirstOrDefault(m => m.Name.Equals(wikiName, StringComparison.OrdinalIgnoreCase));
                        if (emuMod?.SnapshotUrl == null) continue;
                        var emuFileName = Path.GetFileName(emuMod.SnapshotUrl);
                        if (File.Exists(Path.Combine(emuDeployPath, emuFileName)) || File.Exists(Path.Combine(installPath, emuFileName)))
                            emuFoundCount++;
                    }
                    if (emuFoundCount > 0)
                    {
                        newCard.Status = GameStatus.Installed;
                        newCard.InstalledAddonFileName = $"{emuFoundCount} addons";
                    }
                }
            }

            // Strip DX11 from UE5+ games — they default to DX12; DX11 is a legacy import shim
            // Skip if user or manifest explicitly overrode the API
            var ue5ApiKey = GameKey.FromCard(game.Name, game.Source).ToKey();
            bool hasUserApiOverride = _apiOverrides.ContainsKey(ue5ApiKey) || _apiOverrides.ContainsKey(game.Name);
            if (engine == EngineType.Unreal
                && newCard.EngineHint.Contains("Unreal Engine 5.", StringComparison.OrdinalIgnoreCase)
                && !hasUserApiOverride
                && (_manifest?.GraphicsApiOverrides?.ContainsKey(game.Name) != true))
            {
                newCard.DetectedApis.Remove(GraphicsApiType.DirectX11);
                if (newCard.GraphicsApi == GraphicsApiType.DirectX11)
                    newCard.GraphicsApi = GraphicsApiType.DirectX12;
            }

            // Unreal Legacy (UE1/2/3) games ran DX9. If PE scan picked up a DX11 shim
            // (common in older UE titles that added partial DX11 support), cap back to DX9.
            if (newCard.EngineHint == "Unreal (Legacy)"
                && !hasUserApiOverride
                && (_manifest?.GraphicsApiOverrides?.ContainsKey(game.Name) != true)
                && newCard.DetectedApis.Contains(GraphicsApiType.DirectX9))
            {
                newCard.DetectedApis.Remove(GraphicsApiType.DirectX11);
                if (newCard.GraphicsApi == GraphicsApiType.DirectX11)
                    newCard.GraphicsApi = GraphicsApiType.DirectX9;
                if (!string.IsNullOrEmpty(installPath))
                    CacheGameApi(installPath, newCard.GraphicsApi, newCard.DetectedApis);
            }

            // Source engine mod: the game runs its default DirectX 9 renderer (ReShade d3d9.dll loading DXVK).
            // Valve's optional Vulkan renderer (bin\shaderapivk.dll, e.g. Portal 2) mustn't make RHI install
            // the Vulkan ReShade layer instead.
            if (newCard.Mod?.IsGenericSource == true
                && !hasUserApiOverride
                && (_manifest?.GraphicsApiOverrides?.ContainsKey(game.Name) != true)
                && (newCard.DetectedApis.Contains(GraphicsApiType.Vulkan) || newCard.GraphicsApi == GraphicsApiType.Vulkan))
            {
                newCard.DetectedApis = new HashSet<GraphicsApiType>(newCard.DetectedApis.Where(a => a != GraphicsApiType.Vulkan))
                    { GraphicsApiType.DirectX9 };
                newCard.GraphicsApi = GraphicsApiType.DirectX9;
            }

            newCard.IsDualApiGame = GraphicsApiDetector.IsDualApi(newCard.DetectedApis);

            // Cache the API detection results for subsequent launches
            if (!string.IsNullOrEmpty(installPath))
                CacheGameApi(installPath, newCard.GraphicsApi, newCard.DetectedApis);

            // PCGW upgrade: if PE scan gave DX11 (or Unknown) but PCGW confirms DX12,
            // promote the primary API — only when no user/manifest override exists.
            // Also: when PE scan returned Unknown (e.g. Unity games that only import UnityPlayer.dll),
            // trust PCGW for any API it reports — not just DX12.
            if (!hasUserApiOverride && _manifest?.GraphicsApiOverrides?.ContainsKey(game.Name) != true)
            {
                var pcgwInfo = _pcgwService.GetCachedApiInfo(game.Name, game.SteamAppId);
                if (pcgwInfo != null && pcgwInfo.HasDirectX12
                    && (newCard.GraphicsApi == GraphicsApiType.DirectX11
                        || newCard.GraphicsApi == GraphicsApiType.Unknown))
                {
                    newCard.GraphicsApi = GraphicsApiType.DirectX12;
                    newCard.DetectedApis.Add(GraphicsApiType.DirectX12);
                    // For non-UE games: remove DX11 from DetectedApis (it was a false PE scan artefact)
                    // For UE games: keep DX11 so Luma eligibility is preserved (UE supports -dx11 launch arg)
                    bool isUnreal = engine == EngineType.Unreal
                        || (newCard.EngineHint?.Contains("Unreal", StringComparison.OrdinalIgnoreCase) == true);
                    if (!isUnreal)
                        newCard.DetectedApis.Remove(GraphicsApiType.DirectX11);
                    if (!string.IsNullOrEmpty(installPath))
                        CacheGameApi(installPath, newCard.GraphicsApi, newCard.DetectedApis);
                }
                else if (pcgwInfo != null && newCard.GraphicsApi == GraphicsApiType.Unknown)
                {
                    // PE scan returned Unknown (e.g. Unity games that only import UnityPlayer.dll) —
                    // use PCGW's highest-priority API as the primary, since it reflects actual runtime behaviour.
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
                        if (!string.IsNullOrEmpty(installPath))
                            CacheGameApi(installPath, newCard.GraphicsApi, newCard.DetectedApis);
                        _crashReporter.Log($"[BuildCards] '{game.Name}': PE scan returned Unknown, PCGW set API to {pcgwApi}");
                    }
                }
                else if (pcgwInfo != null
                    && newCard.GraphicsApi == GraphicsApiType.DirectX9
                    && !pcgwInfo.HasDirectX9
                    && (pcgwInfo.HasDirectX11 || pcgwInfo.HasDirectX12 || pcgwInfo.HasVulkan))
                {
                    // PE scan returned DX9 but PCGW says the game doesn't support DX9 at all.
                    // Common for NW.js/Electron games whose runtime DLLs import legacy D3D shims
                    // but the game itself runs on DX11/DX12. Trust PCGW.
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
                        if (!string.IsNullOrEmpty(installPath))
                            CacheGameApi(installPath, newCard.GraphicsApi, newCard.DetectedApis);
                        _crashReporter.Log($"[BuildCards] '{game.Name}': PE scan returned DX9 but PCGW says {pcgwApi} — corrected");
                    }
                }

                // Apply scraped config file path to EngineIniProjectOverride for UE games —
                // only when manifest hasn't already set one. Allows correct Engine.ini placement
                // even when the user installs UE-Extended before the game's first launch.
                // Use the Xbox-specific path for Xbox/Game Pass cards when available.
                if (newCard.EngineIniProjectOverride == null
                    && (pcgwInfo?.ConfigPath != null || pcgwInfo?.ConfigPathXbox != null))
                {
                    bool isXboxCard = string.Equals(game.Source, "Xbox", StringComparison.OrdinalIgnoreCase)
                                   || string.Equals(game.Source, "Game Pass", StringComparison.OrdinalIgnoreCase);

                    // For Xbox/Game Pass cards: only apply when PCGW has an explicit Microsoft Store
                    // path. If it only has a Windows path, skip — ResolveEngineIniDir's store-aware
                    // fallback (WinGDK) handles it correctly without us overriding to the wrong folder.
                    if (isXboxCard && pcgwInfo?.ConfigPathXbox == null)
                    {
                        // no-op: let auto-detection handle WinGDK fallback
                    }
                    else
                    {
                        var chosenPath = AuxInstallService.PcgwConfigPathToCandidates(isXboxCard
                            ? pcgwInfo?.ConfigPathXbox
                            : pcgwInfo?.ConfigPath);

                        if (chosenPath != null
                            && (engine == EngineType.Unreal
                                || newCard.EngineHint?.Contains("Unreal", StringComparison.OrdinalIgnoreCase) == true))
                        {
                            newCard.EngineIniProjectOverride = chosenPath;
                            _crashReporter.Log($"[BuildCards] '{game.Name}': EngineIniProjectOverride from PCGW = '{chosenPath}'" + (isXboxCard ? " (Xbox)" : ""));
                        }
                    }
                }
            }

            // Pre-compute the game's AppData/Documents config root path so the UI thread
            // never does filesystem I/O when painting the detail panel (AppData button visibility).
            newCard.GameConfigRootPath = AuxInstallService.ResolveGameConfigRoot(
                newCard.InstallPath, newCard.EngineIniProjectOverride, newCard.GameName);
            LogPhase("ApiAndConfigRoot");

            // For Vulkan games, RS is installed when reshade.ini exists in the game folder.
            if (newCard.RequiresVulkanInstall)
            {
                bool rsIniExists = File.Exists(Path.Combine(newCard.InstallPath, "reshade.ini"));
                newCard.RsStatus = rsIniExists ? GameStatus.Installed : GameStatus.NotInstalled;
                newCard.RsInstalledVersion = rsIniExists
                    ? AuxInstallService.ReadInstalledVersion(VulkanLayerService.LayerDirectory, VulkanLayerService.LayerDllName)
                    : null;
            }

            newCard.LumaFeatureEnabled = LumaFeatureEnabled;

            // Populate cached INI/backup state — must run on background thread (does I/O).
            // Games without DLSS never call ApplyDlssDetection so this is the only guaranteed path.
            newCard.RefreshBackupState();
            LogPhase("BackupState");

            // ── ReLimiter detection ────────────────────────────────────────────
            if (!string.IsNullOrEmpty(installPath) && Directory.Exists(installPath))
            {
                var ulDeployPath = ModInstallService.GetAddonDeployPath(installPath);
                var ulFileName = GetUlFileName(newCard.Is32Bit);
                var legacyUlFileName = newCard.Is32Bit ? LegacyUltraLimiterFileName32 : LegacyUltraLimiterFileName;
                if (File.Exists(Path.Combine(ulDeployPath, ulFileName))
                    || File.Exists(Path.Combine(installPath, ulFileName))
                    || File.Exists(Path.Combine(ulDeployPath, legacyUlFileName))
                    || File.Exists(Path.Combine(installPath, legacyUlFileName)))
                {
                    newCard.UlStatus = GameStatus.Installed;
                    newCard.UlInstalledFile = ulFileName;
                    newCard.UlInstalledVersion = UlVersionForCard(newCard.GameName, newCard.Source, newCard.Is32Bit, installPath);
                }
            }
            LogPhase("ReLimiter");

            // ── Display Commander detection ────────────────────────────────────
            if (!string.IsNullOrEmpty(installPath) && Directory.Exists(installPath))
            {
                var dcDeployPath = ModInstallService.GetAddonDeployPath(installPath);
                var dcFileName = GetDcFileName(newCard.Is32Bit);

                // Check for default DC addon files on disk
                if (File.Exists(Path.Combine(dcDeployPath, dcFileName))
                    || File.Exists(Path.Combine(installPath, dcFileName)))
                {
                    newCard.DcStatus = GameStatus.Installed;
                    newCard.DcInstalledFile = dcFileName;
                    // Try PE file version first, fall back to meta
                    var dcFilePath = File.Exists(Path.Combine(dcDeployPath, dcFileName))
                        ? Path.Combine(dcDeployPath, dcFileName)
                        : Path.Combine(installPath, dcFileName);
                    var peVer = AuxInstallService.ReadInstalledVersion(
                        Path.GetDirectoryName(dcFilePath)!, Path.GetFileName(dcFilePath));
                    var metaVer = ReadDcInstalledVersion(newCard.Is32Bit);
                    if (metaVer == "latest_build") metaVer = null;
                    newCard.DcInstalledVersion = peVer ?? metaVer;
                }
                // Also detect legacy DC Lite files for migration
                else
                {
                    var legacyDcFileName = GetLegacyDcFileName(newCard.Is32Bit);
                    if (File.Exists(Path.Combine(dcDeployPath, legacyDcFileName))
                        || File.Exists(Path.Combine(installPath, legacyDcFileName)))
                    {
                        newCard.DcStatus = GameStatus.UpdateAvailable;
                        newCard.DcInstalledFile = legacyDcFileName;
                        var legacyFilePath = File.Exists(Path.Combine(dcDeployPath, legacyDcFileName))
                            ? Path.Combine(dcDeployPath, legacyDcFileName)
                            : Path.Combine(installPath, legacyDcFileName);
                        var peVer = AuxInstallService.ReadInstalledVersion(
                            Path.GetDirectoryName(legacyFilePath)!, Path.GetFileName(legacyFilePath));
                        var metaVer = ReadDcInstalledVersion(newCard.Is32Bit);
                        if (metaVer == "latest_build") metaVer = null;
                        newCard.DcInstalledVersion = peVer ?? metaVer;
                        _crashReporter.Log($"[BuildCards] Legacy DC Lite detected for '{game.Name}' — marking for migration");
                    }
                    else
                    {
                        // Check for DC with custom DLL override name via AuxInstalledRecord
                        var dcRec = auxRecords.FirstOrDefault(r =>
                            r.GameName.Equals(game.Name, StringComparison.OrdinalIgnoreCase) &&
                            r.Store.Equals(game.Source ?? "", StringComparison.OrdinalIgnoreCase) &&
                            r.AddonType == "DisplayCommander")
                            ?? auxRecords.FirstOrDefault(r =>
                                r.GameName.Equals(game.Name, StringComparison.OrdinalIgnoreCase) &&
                                r.InstallPath.Equals(installPath, StringComparison.OrdinalIgnoreCase) &&
                                r.AddonType == "DisplayCommander");

                        // ── Path reconciliation for DC aux records ────────────────────
                        if (dcRec != null
                            && !dcRec.InstallPath.Equals(installPath, StringComparison.OrdinalIgnoreCase)
                            && !ShouldDeferPathReconciliation(game.Name, game.Source, dcRec.InstallPath))
                        {
                            var oldDcPath = dcRec.InstallPath;
                            var dcFile = dcRec.InstalledAs;
                            var newDcFilePath = string.IsNullOrEmpty(dcFile) ? null : Path.Combine(installPath, dcFile);
                            var oldDcFilePath = string.IsNullOrEmpty(dcFile) ? null : Path.Combine(oldDcPath, dcFile);

                            if (newDcFilePath != null && File.Exists(newDcFilePath))
                            {
                                _crashReporter.Log($"[BuildCards] DC path reconciliation: '{game.Name}' path changed, DC already at new path");
                            }
                            else if (oldDcFilePath != null && File.Exists(oldDcFilePath))
                            {
                                try
                                {
                                    Directory.CreateDirectory(Path.GetDirectoryName(newDcFilePath!)!);
                                    File.Copy(oldDcFilePath, newDcFilePath!, overwrite: true);
                                    _crashReporter.Log($"[BuildCards] DC path reconciliation: '{game.Name}' copied DC '{dcFile}' from '{oldDcPath}' → '{installPath}'");
                                }
                                catch (Exception ex)
                                {
                                    _crashReporter.Log($"[BuildCards] DC path reconciliation: '{game.Name}' failed to copy DC — {ex.Message}");
                                }
                            }
                            else
                            {
                                _crashReporter.Log($"[BuildCards] DC path reconciliation: '{game.Name}' path changed, DC not found at either path");
                            }

                            dcRec.InstallPath = installPath;
                            _auxInstaller.SaveAuxRecord(dcRec);
                        }

                        if (dcRec != null && File.Exists(Path.Combine(dcRec.InstallPath, dcRec.InstalledAs)))
                        {
                            newCard.DcStatus = GameStatus.Installed;
                            newCard.DcInstalledFile = dcRec.InstalledAs;
                            var peVer2 = AuxInstallService.ReadInstalledVersion(dcRec.InstallPath, dcRec.InstalledAs);
                            var metaVer2 = ReadDcInstalledVersion(newCard.Is32Bit);
                            if (metaVer2 == "latest_build") metaVer2 = null;
                            newCard.DcInstalledVersion = peVer2 ?? metaVer2;
                        }
                        else if (dcRec != null)
                        {
                            // Record exists but file not on disk — stale record
                            _auxInstaller.RemoveRecord(dcRec);
                        }
                    }
                }
            }
            LogPhase("DC");

            // ── OptiScaler detection ───────────────────────────────────────
            if (!string.IsNullOrEmpty(installPath) && Directory.Exists(installPath) && !newCard.Is32Bit)
            {
                // First check for an existing tracking record
                var osRec = auxRecords.FirstOrDefault(r =>
                    r.GameName.Equals(game.Name, StringComparison.OrdinalIgnoreCase) &&
                    r.Store.Equals(game.Source ?? "", StringComparison.OrdinalIgnoreCase) &&
                    r.AddonType == OptiScalerService.AddonType)
                    ?? auxRecords.FirstOrDefault(r =>
                        r.GameName.Equals(game.Name, StringComparison.OrdinalIgnoreCase) &&
                        r.InstallPath.Equals(installPath, StringComparison.OrdinalIgnoreCase) &&
                        r.AddonType == OptiScalerService.AddonType);

                // ── Path reconciliation for OptiScaler aux records ────────────────
                if (osRec != null
                    && !osRec.InstallPath.Equals(installPath, StringComparison.OrdinalIgnoreCase)
                    && !ShouldDeferPathReconciliation(game.Name, game.Source, osRec.InstallPath))
                {
                    var oldOsPath = osRec.InstallPath;
                    var osFile = osRec.InstalledAs;
                    var newOsFilePath = string.IsNullOrEmpty(osFile) ? null : Path.Combine(installPath, osFile);
                    var oldOsFilePath = string.IsNullOrEmpty(osFile) ? null : Path.Combine(oldOsPath, osFile);

                    if (newOsFilePath != null && File.Exists(newOsFilePath))
                    {
                        _crashReporter.Log($"[BuildCards] OS path reconciliation: '{game.Name}' path changed, OptiScaler already at new path");
                    }
                    else if (oldOsFilePath != null && File.Exists(oldOsFilePath))
                    {
                        try
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(newOsFilePath!)!);
                            File.Copy(oldOsFilePath, newOsFilePath!, overwrite: true);
                            _crashReporter.Log($"[BuildCards] OS path reconciliation: '{game.Name}' copied OptiScaler '{osFile}' from '{oldOsPath}' → '{installPath}'");
                        }
                        catch (Exception ex)
                        {
                            _crashReporter.Log($"[BuildCards] OS path reconciliation: '{game.Name}' failed to copy OptiScaler — {ex.Message}");
                        }
                    }
                    else
                    {
                        _crashReporter.Log($"[BuildCards] OS path reconciliation: '{game.Name}' path changed, OptiScaler not found at either path");
                    }

                    osRec.InstallPath = installPath;
                    _auxInstaller.SaveAuxRecord(osRec);
                }

                // A record the old OptiScaler.ini fallback made for another mod's DLL (DLSS Enabler's ini +
                // ReShade's dxgi.dll): drop it, so uninstalling "OptiScaler" can't touch that file
                if (osRec != null && File.Exists(Path.Combine(osRec.InstallPath, osRec.InstalledAs))
                    && OptiScalerService.IsMisdetectedRecord(osRec.InstallPath, osRec.InstalledAs, out var osWrongProduct))
                {
                    _crashReporter.Log($"[BuildCards] '{game.Name}': OptiScaler record pointed at '{osRec.InstalledAs}', which is {osWrongProduct} — record removed");
                    _auxInstaller.RemoveRecord(osRec);
                    osRec = null;
                }

                if (osRec != null && File.Exists(Path.Combine(osRec.InstallPath, osRec.InstalledAs)))
                {
                    newCard.OsStatus = GameStatus.Installed;
                    newCard.OsInstalledFile = osRec.InstalledAs;
                    // Prefer the version recorded in rhi_install.txt (written at actual install/update
                    // time) so the displayed version matches what was deployed, not the current staging
                    // version (which may differ after a new download between restarts).
                    var osGameManifest = RhiInstallManifest.Read(installPath);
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
                else if (osRec != null)
                {
                    // Record exists but file not on disk — stale record (OptiScaler manually deleted)
                    _auxInstaller.RemoveRecord(osRec);

                    // If ReShade64.dll exists, rename it back to the correct ReShade filename
                    try
                    {
                        var rsCoexistPath = Path.Combine(installPath, OptiScalerService.ReShadeCoexistName);
                        if (File.Exists(rsCoexistPath))
                        {
                            var resolvedName = _dllOverrideService.GetEffectiveRsName(game.Name);
                            var resolvedPath = Path.Combine(installPath, resolvedName);

                            if (!resolvedName.Equals(OptiScalerService.ReShadeCoexistName, StringComparison.OrdinalIgnoreCase)
                                && !File.Exists(resolvedPath))
                            {
                                File.Move(rsCoexistPath, resolvedPath);
                                CrashReporter.Log($"[BuildCards] Restored ReShade '{OptiScalerService.ReShadeCoexistName}' → '{resolvedName}' for {game.Name}");

                                // Update ReShade tracking record
                                var rsRecord = auxRecords.FirstOrDefault(r =>
                                    r.GameName.Equals(game.Name, StringComparison.OrdinalIgnoreCase) &&
                                    r.Store.Equals(game.Source ?? "", StringComparison.OrdinalIgnoreCase) &&
                                    (r.AddonType == AuxInstallService.TypeReShade || r.AddonType == AuxInstallService.TypeReShadeNormal))
                                    ?? auxRecords.FirstOrDefault(r =>
                                        r.GameName.Equals(game.Name, StringComparison.OrdinalIgnoreCase) &&
                                        r.InstallPath.Equals(installPath, StringComparison.OrdinalIgnoreCase) &&
                                        (r.AddonType == AuxInstallService.TypeReShade || r.AddonType == AuxInstallService.TypeReShadeNormal));
                                if (rsRecord != null)
                                {
                                    rsRecord.InstalledAs = resolvedName;
                                    _auxInstaller.SaveAuxRecord(rsRecord);
                                }

                                // Update card RS state
                                newCard.RsInstalledFile = resolvedName;
                            }
                        }
                    }
                    catch (Exception rsEx)
                    {
                        CrashReporter.Log($"[BuildCards] ReShade restore after stale OS record failed for {game.Name} — {rsEx.Message}");
                    }
                }
                else
                {
                    // No tracking record — try binary signature detection
                    // Skip WindowsApps paths — always access-denied, wastes time on retries
                    bool isWindowsApps = XboxPaths.IsWindowsApps(installPath);
                    var detectedDll = isWindowsApps ? null : _optiScalerService.DetectInstallation(installPath);
                    if (detectedDll != null)
                    {
                        // Create a tracking record for the detected installation
                        var newOsRec = new AuxInstalledRecord
                        {
                            GameName    = game.Name,
                            InstallPath = installPath,
                            Store       = game.Source ?? "",
                            AddonType   = OptiScalerService.AddonType,
                            InstalledAs = detectedDll,
                            InstalledAt = File.GetLastWriteTimeUtc(Path.Combine(installPath, detectedDll)),
                        };
                        _auxInstaller.SaveAuxRecord(newOsRec);

                        newCard.OsStatus = GameStatus.Installed;
                        newCard.OsInstalledFile = detectedDll;
                        // No tracking record — no manifest either; fall back to staged version
                        newCard.OsInstalledVersion = _optiScalerService.StagedVersion;
                    }
                }
            }

            // ── RE Framework record matching ───────────────────────────────────
            if (newCard.IsREEngineGame)
            {
                var refRec = refRecords.FirstOrDefault(r =>
                    r.GameName.Equals(game.Name, StringComparison.OrdinalIgnoreCase) &&
                    r.Store.Equals(game.Source ?? "", StringComparison.OrdinalIgnoreCase))
                    ?? refRecords.FirstOrDefault(r =>
                        r.GameName.Equals(game.Name, StringComparison.OrdinalIgnoreCase) &&
                        r.InstallPath.Equals(installPath, StringComparison.OrdinalIgnoreCase));
                if (refRec != null)
                {
                    newCard.RefRecord = refRec;
                    newCard.RefStatus = GameStatus.Installed;
                    newCard.RefInstalledVersion = refRec.InstalledVersion;
                }
            }
            ApplyGyro4AllRecord(newCard, gyroRecords);
            LogPhase("OptiScaler");

            // ── DXVK detection ─────────────────────────────────────────────────
            if (!string.IsNullOrEmpty(installPath) && Directory.Exists(installPath))
            {
                // First check for an existing tracking record
                var dxvkRec = dxvkRecords.Find(r =>
                    string.Equals(r.GameName, game.Name, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(r.InstallPath, installPath, StringComparison.OrdinalIgnoreCase));
                if (dxvkRec != null)
                {
                    newCard.DxvkRecord = dxvkRec;
                    newCard.DxvkStatus = GameStatus.Installed;
                    newCard.DxvkInstalledVersion = dxvkRec.DxvkVersion;

                    // Backfill per-game variant override for existing installs that predate
                    // the auto-persist-on-install change. IsLiliumHdrMode is the only variant
                    // flag stored on the record — use it to lock in LiliumHdr for those games
                    // so the global setting can no longer cause a wrong-variant update.
                    var existingOverride = GetDxvkVariantOverride(game.Name, game.Source ?? "");
                    if (existingOverride == null && dxvkRec.IsLiliumHdrMode)
                        SetDxvkVariantOverride(game.Name, "LiliumHdr", game.Source ?? "");

                    // Direct DX9 mode (any variant): game runs Vulkan via DXVK.
                    // Keep the original native API in DetectedApis so it still shows in
                    // DX9 searches and the badge shows "DX9 / VLK" instead of just "VLK".
                    // If no API was detected (e.g. manually-added game with no PE scan), seed
                    // DX9 from the tracking record — d3d9.dll proves it's a DX9 game.
                    // IsDualApiGame is forced false — DXVK controls Vulkan, the user didn't
                    // toggle it; we don't want the rendering-path toggle to appear.
                    //
                    // DX10/DX11 installs (dxgi.dll / d3d11.dll) also run Vulkan via DXVK —
                    // detect them via the persisted VulkanRenderingPath="Vulkan" (set by
                    // SetVulkanRenderingPath during install and loaded from _vulkanRenderingPaths
                    // into newCard.VulkanRenderingPath at card construction above).
                    bool isDxvkVulkan = dxvkRec.IsLiliumHdrMode
                        || dxvkRec.InstalledDlls.Contains("d3d9.dll")
                        || newCard.VulkanRenderingPath == "Vulkan";

                    if (isDxvkVulkan)
                    {
                        // Only flip GraphicsApi to Vulkan for DX9 direct mode (d3d9.dll / Lilium HDR).
                        // DX10/DX11+DXVK is a translation layer — keep GraphicsApi=DirectX11 so
                        // SwitchReShadeForDxvk, uninstall, and IsDxvkToggleVisible work correctly.
                        bool isDx9Dxvk = dxvkRec.IsLiliumHdrMode || dxvkRec.InstalledDlls.Contains("d3d9.dll");
                        if (isDx9Dxvk)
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
                else
                {
                    // No tracking record — try binary signature detection
                    bool isWindowsApps = XboxPaths.IsWindowsApps(installPath);
                    if (!isWindowsApps)
                    {
                        var detectedVersion = _dxvkService.DetectInstallation(installPath, newCard.GraphicsApi);
                        if (detectedVersion != null)
                        {
                            // Unmanaged DXVK detected — show as installed with detected version
                            newCard.DxvkStatus = GameStatus.Installed;
                            newCard.DxvkInstalledVersion = detectedVersion;
                        }
                    }
                }

                // Restore saved DXVK overrides from GameNameService / saved library (using composite keys)
                var dxvkCompositeKey = GameKey.FromCard(game.Name, game.Source).ToKey();
                if (_dxvkEnabledGames.Contains(dxvkCompositeKey))
                    newCard.DxvkEnabled = true;
                if (_excludeFromUpdateAllDxvk.Contains(dxvkCompositeKey))
                    newCard.ExcludeFromUpdateAllDxvk = true;
            }

            // ── Re-check Vulkan RS after DXVK detection (Lilium HDR sets GraphicsApi=Vulkan above) ──
            if (newCard.RequiresVulkanInstall && newCard.RsStatus == GameStatus.NotInstalled)
            {
                bool rsIniExists = File.Exists(Path.Combine(newCard.InstallPath, "reshade.ini"));
                if (rsIniExists)
                {
                    newCard.RsStatus = GameStatus.Installed;
                    newCard.RsInstalledVersion = AuxInstallService.ReadInstalledVersion(
                        VulkanLayerService.LayerDirectory, VulkanLayerService.LayerDllName);
                    newCard.RefreshBackupState(); // populate VulkanRsIniExists so the panel shows correctly
                }
            }

            // ── Engine version manifest override (for Game Pass / undetectable games) ──
            if (_manifest?.EngineHintOverrides != null
                && _manifest.EngineHintOverrides.TryGetValue(game.Name, out var manifestEngineHint))
                newCard.EngineHint = manifestEngineHint;

            // ── Engine version user override (for games where detection failed) ──
            if (newCard.EngineHint == "Unreal Engine" && _gameNameService.EngineVersionOverrides.TryGetValue(game.Name, out var evOverride))
                newCard.EngineHint = evOverride;

            // ── PCGW engine fallback — fills EngineHint when PE detection returned nothing ──
            // Only applies when EngineHint is still empty (PE scan didn't identify a known engine).
            // Manifest engineHintOverrides and user overrides take precedence and are already set above.
            if (string.IsNullOrEmpty(newCard.EngineHint))
            {
                var pcgwInfoForEngine = _pcgwService.GetCachedApiInfo(game.Name, game.SteamAppId);
                if (pcgwInfoForEngine?.Engine != null)
                {
                    newCard.EngineHint = pcgwInfoForEngine.Engine;
                    _crashReporter.Log($"[BuildCards] '{game.Name}': EngineHint from PCGW = '{pcgwInfoForEngine.Engine}'");
                }
            }
            // Source engine mod games: a clear engine badge (PCGW only says "Source")
            if (newCard.Mod?.IsGenericSource == true
                && (string.IsNullOrEmpty(newCard.EngineHint) || newCard.EngineHint.Equals("Source", StringComparison.OrdinalIgnoreCase)))
                newCard.EngineHint = SourceEngineHint;

            // ── DOF Fix detection ────────────────────────────────────────────────
            LogPhase("DXVK");
            newCard.IsDofFixEligible = _dofFixService.IsGameEligible(newCard.EngineHint, newCard.Is32Bit, game.Name);
            if (newCard.IsDofFixEligible && !string.IsNullOrEmpty(installPath) && Directory.Exists(installPath))
            {
                if (_dofFixService.IsInstalledIn(installPath))
                {
                    newCard.DofFixStatus = GameStatus.Installed;
                    newCard.DofFixInstalledVersion = _dofFixService.StagedVersion;
                }
            }

            // ── DLSS / Streamline detection ──────────────────────────────────────
            LogPhase("DofFix+CardInit");
            bool dlssSkipped = _manifest?.DlssSkipGames?.Contains(game.Name, StringComparer.OrdinalIgnoreCase) == true
                || _dlssStreamlineService.ShouldSkipScan(game.Name);
            // A game can be on the skip list from scans of an old install folder while its saved DLSS
            // paths are still valid (PBZ after moving to platform\steam). The saved paths cost ~1 ms.
            if (dlssSkipped && !string.IsNullOrEmpty(installPath) && Directory.Exists(installPath))
            {
                try
                {
                    var trusted = _dlssStreamlineService.TryFastDetect(game.Name, installPath, anyConfirmCount: true);
                    if (trusted != null && trusted.HasAny)
                    {
                        newCard.ApplyDlssDetection(trusted);
                        _dlssStreamlineService.RecordDlssFound(game.Name);
                        _crashReporter.Log($"[BuildCards] '{game.Name}' was on the DLSS skip list but its saved DLSS paths are valid — using them");
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _crashReporter.Log($"[BuildCards] Saved DLSS paths check failed for '{game.Name}' — {ex.Message}");
                }
            }
            if (!dlssSkipped && !string.IsNullOrEmpty(installPath) && Directory.Exists(installPath))
            {
                try
                {
                    // Manifest override: check if a known DLSS path is specified (avoids deep recursive scan)
                    if (_manifest?.DlssPathOverrides?.TryGetValue(game.Name, out var dlssRelPath) == true
                        && !string.IsNullOrEmpty(dlssRelPath))
                    {
                        var dlssAbsPath = Path.Combine(game.InstallPath, dlssRelPath);
                        // Manifest paths must stay inside the game folder (DLSS swaps write there)
                        bool dlssInside = FileHelper.SafeCombine(game.InstallPath, dlssRelPath) != null;
                        if (!dlssInside)
                            _crashReporter.Log($"[BuildCards] DLSS manifest path override for '{game.Name}' leaves the game folder, ignored: '{dlssRelPath}'");
                        if (dlssInside && Directory.Exists(dlssAbsPath))
                        {
                            string? slAbsPath = null;
                            if (_manifest?.StreamlinePathOverrides?.TryGetValue(game.Name, out var slRelPath) == true
                                && !string.IsNullOrEmpty(slRelPath))
                            {
                                if (FileHelper.SafeCombine(game.InstallPath, slRelPath) != null)
                                    slAbsPath = Path.Combine(game.InstallPath, slRelPath);
                                else
                                    _crashReporter.Log($"[BuildCards] Streamline manifest path override for '{game.Name}' leaves the game folder, ignored: '{slRelPath}'");
                            }

                            var overrideResult = _dlssStreamlineService.DetectFromExactPath(dlssAbsPath, slAbsPath);
                            if (overrideResult.HasAny)
                            {
                                newCard.ApplyDlssDetection(overrideResult);
                                _dlssStreamlineService.RecordDlssFound(game.Name);
                                _dlssStreamlineService.RecordTrustedPath(game.Name, overrideResult);
                                _crashReporter.Log($"[BuildCards] DLSS manifest path override for '{game.Name}': {dlssAbsPath}");
                            }
                            else
                                _crashReporter.Log($"[BuildCards] DLSS manifest path override for '{game.Name}' found no DLLs in '{dlssAbsPath}'");
                            goto dlssDone;
                        }
                        else
                            _crashReporter.Log($"[BuildCards] DLSS manifest path override for '{game.Name}' — dir not found: '{dlssAbsPath}'");
                    }

                    // Try fast path first (trusted cached paths — no recursive scan)
                    var fastResult = _dlssStreamlineService.TryFastDetect(game.Name, installPath);
                    if (fastResult != null)
                    {
                        newCard.ApplyDlssDetection(fastResult);
                    }
                    else
                    {
                        // Full recursive scan
                        var sw = System.Diagnostics.Stopwatch.StartNew();
                        var dlssDetection = _dlssStreamlineService.Detect(installPath);
                        sw.Stop();
                        if (sw.ElapsedMilliseconds > 200)
                            _crashReporter.Log($"[BuildCards] DLSS scan for '{game.Name}' took {sw.ElapsedMilliseconds}ms (full scan, fast path missed)");
                        if (dlssDetection.HasAny)
                        {
                            newCard.ApplyDlssDetection(dlssDetection);
                            _dlssStreamlineService.RecordDlssFound(game.Name);
                            _dlssStreamlineService.RecordTrustedPath(game.Name, dlssDetection);
                        }
                        else
                        {
                            _dlssStreamlineService.RecordNoDlssFound(game.Name);
                        }
                    }
                }
                catch (Exception ex)
                {
                    _crashReporter.Log($"[BuildCards] DLSS detection failed for '{game.Name}' — {ex.Message}");
                }
                dlssDone:;
            }

            if (lumaMatch != null)
            {
                newCard.LumaMod = lumaMatch;
                newCard.IsLumaMode = false;
                LogPhase("DLSS");
                // Check if Luma is installed on disk
                var lumaRec = lumaRecords.FirstOrDefault(r => r.InstallPath.Equals(installPath, StringComparison.OrdinalIgnoreCase));
                if (lumaRec != null)
                {
                    newCard.LumaRecord = lumaRec;
                    newCard.LumaStatus = GameStatus.Installed;
                }
            }
            else if (LumaFeatureEnabled
                && (engine == EngineType.Unreal || engine == EngineType.UnrealLegacy || newCard.EngineHint?.Contains("Unreal") == true)
                && (newCard.GraphicsApi == GraphicsApiType.DirectX11
                    || newCard.DetectedApis.Contains(GraphicsApiType.DirectX11))
                && (!IsUe5OrHigher(game.Name) || hasUserApiOverride))
            {
                // Check if the wiki entry explicitly blocks this game (⛔ DLSS/FSR AND no HDR either)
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
                    // Populate notes from the scraped UE wiki table if available
                    if (_lumaGenericEntries.TryGetValue(game.Name, out var genericEntry))
                        genericLuma.SpecialNotes = genericEntry.Notes;
                    newCard.LumaMod = genericLuma;
                    newCard.LumaRenodxCompatible = true;
                    newCard.IsLumaMode = false;
                    // Populate feature flags from the scraped wiki entry
                    if (_lumaGenericEntries.TryGetValue(game.Name, out var bcEntry))
                    {
                        newCard.LumaHdrSupported = bcEntry.HdrSupported;
                        newCard.LumaDlssFsrSupported = bcEntry.DlssFsrSupported;
                    }
                    var lumaRec = lumaRecords.FirstOrDefault(r => r.InstallPath.Equals(installPath, StringComparison.OrdinalIgnoreCase));
                    if (lumaRec != null)
                    {
                        newCard.LumaRecord = lumaRec;
                        newCard.LumaStatus = GameStatus.Installed;
                    }
                }
            }

            // ── Bespoke drag-dropped Luma fallback ─────────────────────────────
            // If a LumaRecord exists on disk but no LumaMod was injected (e.g. DX9 game with
            // a bespoke mod not on the wiki), synthesize a Discord-style LumaMod so the row shows.
            if (newCard.LumaMod == null)
            {
                var bespokeLumaRec = lumaRecords.FirstOrDefault(r => r.InstallPath.Equals(installPath, StringComparison.OrdinalIgnoreCase));
                if (bespokeLumaRec != null)
                {
                    newCard.LumaMod = new LumaMod
                    {
                        Name = game.Name,
                        IsGenericLuma = false,
                        Status = "✅",
                    };
                    newCard.LumaRenodxCompatible = true;
                    newCard.LumaRecord = bespokeLumaRec;
                    newCard.LumaStatus = GameStatus.Installed;
                }
            }

            // ── Nexus Mods & PCGW link resolution ──────────────────────────────
            try
            {
                newCard.NexusModsUrl = _nexusModsService.ResolveUrl(game.Name, _manifest);
            }
            catch (Exception ex) { _crashReporter.Log($"[BuildCards] NexusModsUrl resolve failed for '{game.Name}' — {ex.Message}"); }

            // Use synchronous cache-only check inside parallel loop to avoid thread pool starvation.
            // Cards needing network lookup will be resolved post-loop.
            try
            {
                newCard.PcgwUrl = _pcgwService.TryResolveUrlFromCache(game.Name, _manifest);
            }
            catch (Exception ex) { _crashReporter.Log($"[BuildCards] PcgwUrl cache check failed for '{game.Name}' — {ex.Message}"); }

            try
            {
                newCard.UwFixUrl = _uwFixService.ResolveUrl(game.Name, _manifest);
                newCard.UwFixSource = _uwFixService.ResolveSource(game.Name, _manifest);
            }
            catch (Exception ex) { _crashReporter.Log($"[BuildCards] UwFixUrl resolve failed for '{game.Name}' — {ex.Message}"); }

            try
            {
                newCard.UltraPlusUrl = _ultraPlusService.ResolveUrl(game.Name, _manifest);
            }
            catch (Exception ex) { _crashReporter.Log($"[BuildCards] UltraPlusUrl resolve failed for '{game.Name}' — {ex.Message}"); }

            // Set cached Vulkan layer state (checked once before parallel loop)
            newCard.SetVulkanLayerInstalled(vulkanLayerInstalled);

            // Set cached MFG state for Extras panel (avoid File.Exists on UI thread)
            {
                var mfgAdaPath = !string.IsNullOrEmpty(installPath)
                    ? Path.Combine(ModInstallService.GetAddonDeployPath(installPath), "renodx-mfgunlock.addon64")
                    : null;
                bool mfgAdaInstalled = mfgAdaPath != null && File.Exists(mfgAdaPath);

                var rtx40MfgDll = GetRtx40MfgInstalledAs(game.Name, game.Source ?? "");
                bool rtx40MfgInstalled = !string.IsNullOrEmpty(rtx40MfgDll)
                    && !string.IsNullOrEmpty(installPath)
                    && File.Exists(Path.Combine(installPath, rtx40MfgDll));

                newCard.SetMfgState(mfgAdaInstalled, rtx40MfgInstalled, rtx40MfgInstalled);
            }

            cardBag.Add(newCard);

            gameStopwatch.Stop();
            var elapsedMs = gameStopwatch.ElapsedMilliseconds;
            gameTimings.Add((game.Name, elapsedMs));
            if (elapsedMs > slowGameThresholdMs)
                _crashReporter.Log($"[BuildCards] SLOW: '{game.Name}' took {elapsedMs}ms ({installPath})");
            });
        }
        finally
        {
            _dlssStreamlineService.EndScanBatch();
        }

        cards.AddRange(cardBag);

        // ── Post-loop PCGW URL resolution for cache misses ────────────────────
        // TryResolveUrlFromCache returns null for any game not yet in the local cache.
        // Resolve those in the background so the cache warms up for this and future sessions.
        // Capped at 15 per session to limit PCGW request volume — remaining misses resolve
        // on the next launch after the cache is warm enough.
        var pcgwMissCards = cards
            .Where(c => c.PcgwUrl == null && !string.IsNullOrEmpty(c.InstallPath))
            .ToList();
        const int PcgwPostLoopCap = 15;
        if (pcgwMissCards.Count > 0)
        {
            var pcgwBatch = pcgwMissCards.Take(PcgwPostLoopCap).ToList();
            int skipped = pcgwMissCards.Count - pcgwBatch.Count;
            _ = Task.Run(async () =>
            {
                _crashReporter.Log($"[BuildCards] PCGW post-loop resolving {pcgwBatch.Count} cache miss(es) (cap={PcgwPostLoopCap}, skipped={skipped})");
                foreach (var card in pcgwBatch)
                {
                    try
                    {
                        var url = await _pcgwService.ResolveUrlAsync(
                            card.GameName,
                            card.DetectedGame?.SteamAppId,
                            card.InstallPath,
                            _manifest).ConfigureAwait(false);
                        if (url != null)
                        {
                            card.PcgwUrl = url;
                            _crashReporter.Log($"[BuildCards] PCGW resolved post-loop: '{card.GameName}' → {url}");
                            // If this card is currently selected, trigger a panel rebuild so the PCGW button appears
                            if (SelectedGame == card)
                            {
                                _crashReporter.Log($"[RefreshTrigger] PCGW URL resolved for selected '{card.GameName}' — dispatching RequestCardRebuild");
                                DispatcherQueue?.TryEnqueue(() => RequestCardRebuild?.Invoke(card));
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        _crashReporter.Log($"[BuildCards] PCGW post-loop failed for '{card.GameName}' — {ex.Message}");
                    }
                }
            });
        }

        // ── Sync RTX HDR state from driver ────────────────────────────────────
        // IsRtxHdrEnabled is initially set from the persisted _rtxHdrGames HashSet.
        // After building, reconcile with the actual driver profile so changes made
        // outside RHI (e.g. via NVIDIA App or driver update clearing settings) are reflected.
        if (_dlssPresetService.IsSupported)
        {
            foreach (var card in cards)
            {
                if (string.IsNullOrEmpty(card.InstallPath)) continue;
                try
                {
                    bool driverEnabled = _dlssPresetService.GetRtxHdrEnable(card.GameName, card.InstallPath) == 0x01;
                    if (driverEnabled != card.IsRtxHdrEnabled)
                    {
                        card.IsRtxHdrEnabled = driverEnabled;
                        if (driverEnabled)
                            _gameNameService.RtxHdrGames.Add(card.GameName);
                        else
                            _gameNameService.RtxHdrGames.Remove(card.GameName);
                        _crashReporter.Log($"[BuildCards] RTX HDR sync: '{card.GameName}' driver={driverEnabled}, was={!driverEnabled}");
                    }
                }
                catch (Exception ex)
                {
                    _crashReporter.Log($"[BuildCards] RTX HDR sync failed for '{card.GameName}' — {ex.Message}");
                }
            }
        }

        // Log BuildCards timing summary
        var sortedTimings = gameTimings.OrderByDescending(t => t.ms).ToList();
        var totalBuildMs = sortedTimings.Sum(t => t.ms);
        var slowCount = sortedTimings.Count(t => t.ms > slowGameThresholdMs);
        _crashReporter.Log($"[BuildCards] Timing: {sortedTimings.Count} games, {slowCount} slow (>{slowGameThresholdMs}ms), total CPU time {totalBuildMs}ms");
        foreach (var (name, ms) in sortedTimings.Take(10))
            _crashReporter.Log($"[BuildCards] Top: '{name}' = {ms}ms");

        ApplyCardOverrides(cards);
        ApplyManifestCardOverrides(_manifest, cards);

        // Persist the addon file cache for next launch.
        _addonFileCache = new Dictionary<string, string>(newAddonFileCache, StringComparer.OrdinalIgnoreCase);

        return cards;
    }
}
