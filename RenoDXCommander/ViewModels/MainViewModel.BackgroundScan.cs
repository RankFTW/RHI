// MainViewModel.BackgroundScan.cs -- Background scanning, card merging, and staging migrations.

using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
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
    // ── Phase 2: Background scan and merge ──────────────────────────────────────

    /// <summary>
    /// Phase 2 background path: runs the full detection + network pipeline
    /// (identical to InitializeAsync) and merges fresh results into the
    /// already-displayed cached cards. Runs as fire-and-forget after Phase 1.
    /// </summary>
    private async Task RunBackgroundScanAndMergeAsync(SavedGameLibrary savedLib, bool isStartup = false)
    {
        IsBackgroundScanning = true;
        BackgroundScanStatusText = L("Scanning for changes...");
        using var activity = BeginActivity(L("Checking for new games and mod info..."));
        _crashReporter.Log("[MainViewModel.RunBackgroundScanAndMergeAsync] Starting background scan...");

        try
        {
            // Wait for startup GitHub OAuth token validation before firing GitHub requests
            // (cached cards are already visible on screen at this point).
            await App.GitHubTokenReadyTask;

            bool wikiFetchFailed = false;
            Task rsTask = Task.CompletedTask;
            Task normalRsTask = Task.CompletedTask;
            Task osTask = Task.CompletedTask;
            Task dlssTask = Task.CompletedTask;

            // Start Nexus Mods + PCGW + Lyall initialization early (network I/O)
            var nexusInitTask = Task.Run(async () => {
                try { await _nexusModsService.InitAsync(); }
                catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] NexusModsService init failed — {ex.Message}"); }
            });
            var pcgwCacheTask = Task.Run(async () => {
                try { await _pcgwService.LoadCacheAsync(); await _pcgwService.LoadApiCacheAsync(); }
                catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] PcgwService cache load failed — {ex.Message}"); }
            });
            var pcgwCentralTask = Task.Run(async () => {
                try { await _pcgwService.LoadCentralDataAsync(); }
                catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] PcgwService central data load failed — {ex.Message}"); }
            });
            var uwFixInitTask = Task.Run(async () => {
                try { await _uwFixService.InitAsync(); }
                catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] UltrawideFixService init failed — {ex.Message}"); }
            });
            var ultraPlusInitTask = Task.Run(async () => {
                try { await _ultraPlusService.InitAsync(); }
                catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] UltraPlusService init failed — {ex.Message}"); }
            });

            // Launch all background tasks (identical to InitializeAsync)
            var wikiTask        = _wikiService.FetchAllAsync();
            var lumaTask        = _lumaService.FetchCompletedModsAsync();
            var lumaRelTask     = _lumaService.FetchReleasesModsAsync();
            var lumaUeTask      = _lumaService.FetchGenericUeTableAsync();
            var manifestTask    = _manifestService.FetchAsync();
            var dbTask = !string.Equals(_settingsViewModel.RenoDxDbSource, "WikiOnly", StringComparison.OrdinalIgnoreCase)
                ? _renoDxDbService.FetchAllAsync()
                : Task.FromResult(new DbFetchResult(new(), new(StringComparer.OrdinalIgnoreCase), new(StringComparer.OrdinalIgnoreCase), new(StringComparer.OrdinalIgnoreCase)));
            var detectTask   = DetectAllGamesDedupedAsync();
            var osWikiTask   = Task.Run(async () => {
                try { await _optiScalerWikiService.FetchAsync(); }
                catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] OptiScaler wiki fetch failed — {ex.Message}"); }
            });
            var hdrDbTask    = Task.Run(async () => {
                try { await _hdrDatabaseService.FetchAsync(); }
                catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] HDR database fetch failed — {ex.Message}"); }
            });
            rsTask           = Task.Run(async () => {
                try
                {
                    // Always download both stable and nightly so per-game overrides work
                    var stableTask = _rsUpdateService.EnsureLatestAsync();
                    var nightlyTask = _rsNightlyService.EnsureLatestAsync();
                    await Task.WhenAll(stableTask, nightlyTask);
                }
                catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] ReShade update task failed — {ex.Message}"); }
            });
            normalRsTask     = Task.Run(async () => {
                try { await _normalRsUpdateService.EnsureLatestAsync(); }
                catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] Normal ReShade update task failed — {ex.Message}"); }
            });
            // Shader packs are already being fetched by the shaderPackReadyTask started in MainWindow
            // (either full EnsureLatestAsync when CacheAllShaders=true, or Task.CompletedTask).
            // Do NOT start a second concurrent EnsureLatestAsync here — it races with the first,
            // causing packs to be skipped ("already being downloaded") and never extracted.
            // The deferred section below awaits _shaderPackReadyTask before SyncShaders.
            var addonPackTask = Task.Run(async () => {
                try {
                    await _addonPackService.EnsureLatestAsync();
                    // Note: CheckAndUpdateAllAsync is called after ApplyManifestOverrides below,
                    // so manifest-driven entries (releaseApiUrl etc.) are available for version resolution.
                }
                catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] Addon pack task failed — {ex.Message}"); }
            });
            osTask           = Task.Run(async () => {
                try { await _optiScalerService.EnsureStagingAsync(); }
                catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] OptiScaler staging task failed — {ex.Message}"); }
            });
            var osNightlyTask2 = Task.Run(async () => {
                try
                {
                    if (_allCards.Any(c => GetOsVariant(c.GameName, c.Source ?? "") == "Nightly"))
                    {
                        await _optiScalerService.EnsureNightlyStagingAsync();
                        // Fetch available builds list so the cog build selector is populated immediately
                        await _optiScalerService.FetchAvailableNightlyBuildsAsync();
                    }
                    else
                    {
                        // Fetch the list even when no nightly game is installed — user may switch variant
                        _ = _optiScalerService.FetchAvailableNightlyBuildsAsync();
                    }
                    // Settings › OptiScaler › Remove old Nightly builds (no-op when off)
                    CleanUpOldNightlyBuilds();
                }
                catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] OptiScaler nightly staging task failed — {ex.Message}"); }
            });
            // Not awaited: a DLSS NR / F5 build is ~1 GB, and the game list shouldn't wait for it. An install or
            // update that needs it meanwhile waits for this download (the staging lock in OptiScalerService).
            _ = Task.Run(async () => {
                try
                {
                    if (_allCards.Any(c => GetOsVariant(c.GameName, c.Source ?? "") == "DlssNr"))
                        await _optiScalerService.EnsureDlssNrStagingAsync();
                }
                catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] OptiScaler DLSS NR staging task failed — {ex.Message}"); }
            });
            // F5 DLSSNR: stage it at startup too when a game uses it (was only staged on demand)
            _ = Task.Run(async () => {
                try
                {
                    if (_allCards.Any(c => GetOsVariant(c.GameName, c.Source ?? "") == "F5"))
                        await _optiScalerService.EnsureF5StagingAsync();
                }
                catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] OptiScaler F5 staging task failed — {ex.Message}"); }
            });
            dlssTask         = Task.Run(async () => {
                try { await _optiScalerService.EnsureDlssStagingAsync(); }
                catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] DLSS staging task failed — {ex.Message}"); }
            });
            var dlssManifestTask2 = Task.Run(async () => {
                try { await _dlssStreamlineService.FetchManifestAsync(); }
                catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] DLSS manifest fetch failed — {ex.Message}"); }
                await OsPresetService.FetchManifestAsync(_http);
                await Services.UltraPlus.UltraPlusData.FetchAsync(_http); // unlock_extra.txt only
            });
            var dxvkTask     = Task.Run(async () => {
                try
                {
                    // Sync the saved DXVK variant to the service first (only the full-scan path did,
                    // so a normal launch staged and resolved Lilium HDR for every game; review 3.1)
                    _dxvkService.SelectedVariant = GlobalDxvkVariant();
                    // Only download the globally selected variant, and only when a game uses DXVK.
                    // Other variants, and first installs, download on demand.
                    if (ShouldAutoStageDxvk("RunBackgroundScanAndMergeAsync"))
                        await _dxvkService.EnsureStagingAsync();
                }
                catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] DXVK staging task failed — {ex.Message}"); }
            });
            var dofFixTask2 = Task.Run(async () => {
                try { await _dofFixService.EnsureStagingAsync(); }
                catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] DOF Fix staging task failed — {ex.Message}"); }
            });
            // EnsureStagingAsync clears HasUpdate, so remember whether an update was staged
            // for the deploy step after the scan (it used to check HasUpdate and never fired).
            bool nrCostScalerUpdated = false;
            bool nrWasReady = _nrCostScalerService.IsStagingReady;
            var nrCostScalerTask = Task.Run(async () => {
                try
                {
                    await _nrCostScalerService.CheckForUpdateAsync();
                    if (!_nrCostScalerService.IsStagingReady || _nrCostScalerService.HasUpdate)
                    {
                        bool hadUpdate = _nrCostScalerService.HasUpdate;
                        await _nrCostScalerService.EnsureStagingAsync();
                        nrCostScalerUpdated = hadUpdate && _nrCostScalerService.IsStagingReady;
                    }
                    // Keep DLSS 5 Neural Sliders staged copy up to date if already staged
                    if (_neuralSlidersService.IsStagingReady)
                    {
                        await _neuralSlidersService.CheckForUpdateAsync();
                        if (_neuralSlidersService.HasUpdate)
                            await _neuralSlidersService.EnsureStagingAsync();
                    }
                }
                catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] NR Cost Scaler staging failed — {ex.Message}"); }
            });
            var rtx40MfgTask = Task.Run(async () => {
                try
                {
                    // Only kept up to date while a game uses it: installing downloads it.
                    if (ShouldAutoStageRtx40Mfg("RunBackgroundScanAndMergeAsync"))
                    {
                        await _rtx40MfgService.CheckForUpdateAsync();
                        if ((!_rtx40MfgService.IsStagingReady || _rtx40MfgService.HasUpdate)
                            && !AntivirusGuard.IsBlocked(Rtx40MfgService.AntivirusComponentName, _rtx40MfgService.LatestVersion))
                            await _rtx40MfgService.EnsureStagingAsync();
                    }
                }
                catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] RTX40MFG staging failed — {ex.Message}"); }
            });
            var bfiTask = Task.Run(async () => {
                try { await UpdateBfiPresenterInstallsAsync(); }
                catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] BFI Presenter update failed — {ex.Message}"); }
            });
            var dlssg2030Task = Task.Run(async () => {
                try
                {
                    await _dlssg2030Service.CheckForUpdateAsync();
                    if (!_dlssg2030Service.IsStagingReady || _dlssg2030Service.HasUpdate)
                        await _dlssg2030Service.EnsureStagingAsync();
                }
                catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] Dlssg2030 staging failed — {ex.Message}"); }
            });
            var ualTask = Task.Run(async () => {
                try
                {
                    await _ualService.CheckForUpdateAsync();
                    // Each call is a no-op unless that bitness is staged and outdated.
                    if (_ualService.HasUpdate64) await _ualService.EnsureStagingAsync(is32Bit: false);
                    if (_ualService.HasUpdate32) await _ualService.EnsureStagingAsync(is32Bit: true);
                    // Takeovers of a name kept free for another mod (CET's version.dll in Cyberpunk 2077) are given back
                    var releasedUal = _ualService.ReleaseReservedAdoptions(_allCards);
                    if (releasedUal.Count > 0)
                        DispatcherQueue?.TryEnqueue(() =>
                        {
                            foreach (var c in releasedUal)
                                SetUalInstalledAs(c.GameName, null, c.Source ?? "");
                            if (SelectedGame is { } sel && releasedUal.Any(c => ReferenceEquals(c, sel)))
                                RequestCardRebuild?.Invoke(sel);
                        });
                    // ASI Loaders that came bundled with a mod: RHI takes them over (mod's copy kept as .original)
                    var adoptedUal = await _ualService.AdoptBundledLoadersAsync(_allCards);
                    if (adoptedUal.Count > 0)
                        DispatcherQueue?.TryEnqueue(() =>
                        {
                            foreach (var a in adoptedUal)
                                SetUalInstalledAs(a.Card.GameName, a.DllName, a.Card.Source ?? "");
                            if (SelectedGame is { } sel && adoptedUal.Any(a => ReferenceEquals(a.Card, sel)))
                                RequestCardRebuild?.Invoke(sel);
                        });
                    // Always runs: copies the staged file into any game whose copy differs,
                    // including games that were running during an earlier update.
                    await _ualService.AutoUpdateInstalledGamesAsync(_allCards);
                }
                catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] UAL task failed — {ex.Message}"); }
            });

            // Await detection first — this never needs network
            var freshGames = await detectTask;

            // Await network tasks individually so failures don't block
            try { await wikiTask; } catch (Exception ex) { wikiFetchFailed = true; _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] Wiki fetch failed (offline?) — {ex.Message}"); }
            try { await lumaTask; } catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] Luma fetch failed (offline?) — {ex.Message}"); }
            try { await lumaRelTask; } catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] Luma releases fetch failed (offline?) — {ex.Message}"); }
            try { await lumaUeTask; } catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] Luma UE table fetch failed (offline?) — {ex.Message}"); }
            try { _manifest = await manifestTask; AuxInstallService.GlobalManifest = _manifest; } catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] Manifest fetch failed — {ex.Message}"); }
            try { await osWikiTask; } catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] OptiScaler wiki task failed — {ex.Message}"); }
            try { await hdrDbTask; } catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] HDR database task failed — {ex.Message}"); }
            try { await addonPackTask; } catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] Addon pack await failed — {ex.Message}"); }
            try { await nrCostScalerTask; } catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] NR Cost Scaler staging await failed — {ex.Message}"); }
            // If Cost Scaler staging just became ready, rebuild the selected card's NR section so the toggle un-greys
            if (!nrWasReady && _nrCostScalerService.IsStagingReady)
            {
                var sel = SelectedGame;
                if (sel != null)
                {
                    _crashReporter.Log($"[RefreshTrigger] NrCostScaler staging ready — dispatching RequestCardRebuild for '{sel.GameName}'");
                    DispatcherQueue?.TryEnqueue(() => RequestCardRebuild?.Invoke(sel));
                }
            }
            try { await rtx40MfgTask; } catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] RTX40MFG staging await failed — {ex.Message}"); }
            try { await bfiTask; } catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] BFI Presenter await failed — {ex.Message}"); }
            try { await dlssg2030Task; } catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] Dlssg2030 staging await failed — {ex.Message}"); }

            // Apply manifest-driven shader pack and addon pack overrides
            (_shaderPackService as ShaderPackService)?.ApplyManifestOverrides(_manifest);
            QueueManifestShaderPackCheck();
            (_addonPackService as AddonPackService)?.ApplyManifestOverrides(_manifest);
            DlssPresetService.ApplyManifestPresets(_manifest);

            // The addon update check needs the manifest overrides applied above (releaseApiUrl entries).
            // It is started further down, alongside card building, and awaited after the merge.
            _dlssPresetService.ApplyManifestProfileConfig(_manifest);
            FeatureFlags.ApplyManifest(_manifest?.FeatureFlags);
            OsForkService.SetDefinitions(_manifest?.OsForks); // recommended OptiScaler forks
            _ = Task.Run(() => LanguageUpdateService.SyncAsync(_http, _manifest?.Languages)); // manifest "languages": used from the next start
            _dofFixService.SetSkipGames(_manifest?.DofFixSkipGames);
            _dofFixService.SetForceGames(_manifest?.DofFixForceGames);
            if (_manifest?.ComponentUrls?.TryGetValue("ueDofFix", out var dofFixUrl2) == true)
                _dofFixService.ManifestUrlOverride = dofFixUrl2;
            if (_manifest?.ComponentUrls?.TryGetValue("dc", out var dcApiUrl2) == true && !string.IsNullOrEmpty(dcApiUrl2))
                DcReleasesApiUrlOverride = dcApiUrl2;
            WikiService.ApplyManifestUnityUrls(_manifest?.ComponentUrls); // generic Unity addon links
            FrameWarpService.ApplyManifestUrls(_manifest?.ComponentUrls); // NVIDIA Latewarp link / hash

            // Extract wiki/luma results
            var wikiResult = !wikiFetchFailed ? await wikiTask : default;
            _allMods      = wikiResult.Mods ?? new();
            _genericNotes = wikiResult.GenericNotes ?? new();
            // Extract DB results and merge with wiki according to source setting
            try
            {
                var dbResult = await dbTask;
                _dbMods = dbResult.Mods;
                _dbUnrealEntries = dbResult.UnrealEntries;
                _dbUnityEntries  = dbResult.UnityEntries;
                _dbSourceEntries = dbResult.SourceEntries;
                _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] DB fetch: {_dbMods.Count} mods, {_dbUnrealEntries.Count} UE entries, {_dbUnityEntries.Count} Unity entries, {_dbSourceEntries.Count} Source entries");
            }
            catch (Exception ex)
            {
                _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] DB fetch failed — {ex.Message}");
                _dbMods = new(); _dbUnrealEntries = new(StringComparer.OrdinalIgnoreCase); _dbUnityEntries = new(StringComparer.OrdinalIgnoreCase); _dbSourceEntries = new(StringComparer.OrdinalIgnoreCase);
            }
            MergeDbSources();
            try
            {
                var wikiLuma = lumaTask.IsCompletedSuccessfully ? await lumaTask : new();
                var relLuma  = lumaRelTask.IsCompletedSuccessfully ? await lumaRelTask : new();
                _lumaMods = LumaService.MergeLumaMods(wikiLuma, relLuma);
                _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] Luma mods: {wikiLuma.Count} wiki + {relLuma.Count} releases = {_lumaMods.Count} merged");
            }
            catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] Luma mods deserialization failed — {ex.Message}"); _lumaMods = new(); }
            try { _lumaGenericEntries = lumaUeTask.IsCompletedSuccessfully ? await lumaUeTask : new(StringComparer.OrdinalIgnoreCase); }
            catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] Luma UE entries failed — {ex.Message}"); _lumaGenericEntries = new(StringComparer.OrdinalIgnoreCase); }

            // ── Detect new wiki mods ────────────────────────────────────────────
            if (!wikiFetchFailed)
            {
                var currentModNames = _allMods
                    .Where(m => m.SnapshotUrl != null || m.NexusUrl != null) // Mods with any downloadable source
                    .Select(m => m.Name)
                    .ToList();

                _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] Wiki mods check: {currentModNames.Count} downloadable mods");

                // Seed on first launch so everything isn't shown as "new"
                _seenWikiModsService.SeedIfEmpty(currentModNames);

                var newMods = _seenWikiModsService.GetNewMods(currentModNames);
                _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] New wiki mods: {newMods.Count} (seen: {_seenWikiModsService.GetSeenMods().Count})");
                if (newMods.Count > 0)
                {
                    _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] New mods: {string.Join(", ", newMods.Take(10))}{(newMods.Count > 10 ? "..." : "")}");
                    DispatcherQueue?.TryEnqueue(() => NewWikiMods = newMods);
                }
            }
            else
            {
                _crashReporter.Log("[RunBackgroundScanAndMergeAsync] Wiki fetch failed, skipping new mods check");
            }

            // ── Detect new Ultra+ mods ────────────────────────────────────────────
            {
                var currentUltraPlusMods = _ultraPlusService.GetAllGameNames().ToList();
                _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] Ultra+ mods check: {currentUltraPlusMods.Count} mods");

                _seenUltraPlusModsService.SeedIfEmpty(currentUltraPlusMods);

                var newUltraPlusMods = _seenUltraPlusModsService.GetNewMods(currentUltraPlusMods);
                _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] New Ultra+ mods: {newUltraPlusMods.Count} (seen: {_seenUltraPlusModsService.GetSeenMods().Count})");
                if (newUltraPlusMods.Count > 0)
                {
                    _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] New Ultra+ mods: {string.Join(", ", newUltraPlusMods.Take(10))}{(newUltraPlusMods.Count > 10 ? "..." : "")}");
                    DispatcherQueue?.TryEnqueue(() => NewUltraPlusMods = newUltraPlusMods);
                }
            }

            // ── Detect new Luma completed mods ───────────────────────────────────
            if (_lumaMods.Count > 0)
            {
                var currentLumaMods = _lumaMods.Select(m => m.Name).ToList();
                _seenLumaModsService.SeedIfEmpty(currentLumaMods);
                var newLumaMods = _seenLumaModsService.GetNewMods(currentLumaMods);
                _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] New Luma mods: {newLumaMods.Count} (seen: {_seenLumaModsService.GetSeenMods().Count})");
                if (newLumaMods.Count > 0)
                {
                    _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] New Luma mods: {string.Join(", ", newLumaMods.Take(10))}{(newLumaMods.Count > 10 ? "..." : "")}");
                    DispatcherQueue?.TryEnqueue(() => NewLumaMods = newLumaMods);
                }
            }

            // Merge fresh games with cached games (same logic as InitializeAsync)
            ApplyGameRenames(freshGames);
            var cachedGames = _gameLibraryService.ToDetectedGames(savedLib);
            var freshKeys = freshGames
                .Where(g => !string.IsNullOrEmpty(g.InstallPath))
                .Select(g => (
                    Name: _gameDetectionService.NormalizeName(g.Name),
                    Source: (g.Source ?? "").ToLowerInvariant()))
                .ToHashSet();
            var detectedGames = freshGames
                .Concat(cachedGames.Where(g =>
                {
                    if (string.IsNullOrEmpty(g.InstallPath)) return true;
                    var key = (
                        Name: _gameDetectionService.NormalizeName(g.Name),
                        Source: (g.Source ?? "").ToLowerInvariant());
                    return !freshKeys.Contains(key);
                }))
                .ToList();
            _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] Merged library: {freshGames.Count} detected + {cachedGames.Count} cached → {detectedGames.Count} total");

            // Apply persisted renames and folder overrides
            ApplyGameRenames(detectedGames);
            // Only the freshly scanned games still hold the store's folder (cached ones carry saved paths)
            ApplyFolderOverrides(freshGames, fromStoreScan: true);
            ApplyFolderOverrides(detectedGames);

            // Combine auto-detected + manual games
            var manualNames = _manualGames.Select(g => _gameDetectionService.NormalizeName(g.Name))
                                          .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var allGames = detectedGames
                .Where(g => !manualNames.Contains(_gameDetectionService.NormalizeName(g.Name)))
                .Concat(_manualGames)
                .ToList();

            // Apply remote manifest data
            ApplyManifest(_manifest);
            _pcgwService.CheckManifestCacheVersion(_manifest);

            // Apply manifest-driven legacy ReShade version overrides
            if (_manifest?.LegacyReShadeVersions != null)
            {
                foreach (var (gameName, version) in _manifest.LegacyReShadeVersions)
                {
                    // Check for any existing override — either legacy name-only or composite key
                    bool hasOverride = _reShadeChannelOverrides.ContainsKey(gameName)
                        || _reShadeChannelOverrides.Keys.Any(k => k.StartsWith($"{gameName}|", StringComparison.OrdinalIgnoreCase));
                    if (!hasOverride)
                        SetReShadeChannelOverride(gameName, version);
                }
            }

            if (_manifest != null)
                GameCardViewModel.MergeManifestAuthorData(_manifest.DonationUrls, _manifest.AuthorDisplayNames, _manifest.AuthorRoles, _manifest.PatreonUrls);
            ApplyManifestStatusOverrides();

            // Remove manifest-blacklisted entries
            if (_manifestBlacklist.Count > 0 || _manifestBlacklistPrefixes.Count > 0)
                allGames = allGames.Where(g => !_manifestBlacklist.Contains(g.Name)
                    && !_manifestBlacklistPrefixes.Any(p => g.Name.StartsWith(p, StringComparison.OrdinalIgnoreCase))).ToList();

            // 32-bit Source engine games install into bin\ (moved there below like a manifest folder change)
            { var sourceGames = allGames; await Task.Run(() => ApplySourceEngineFolders(sourceGames)); }
            // Move installs whose folder the manifest changed, before records are read (so they match)
            await RunManifestFolderMigrationsAsync(allGames);

            _crashReporter.Log("[RunBackgroundScanAndMergeAsync] Loading install records...");
            var records    = _installer.LoadAll();
            var auxRecords = _auxInstaller.LoadAll();
            _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] Records loaded: {records.Count} mod, {auxRecords.Count} aux");
            var addonCache = savedLib.AddonScanCache ?? new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

            // Ensure Nexus Mods dictionary and PCGW AppID cache are ready before building cards
            _crashReporter.Log("[RunBackgroundScanAndMergeAsync] Awaiting background init tasks...");
            await nexusInitTask;
            await pcgwCacheTask;
            await pcgwCentralTask;
            await uwFixInitTask;
            await ultraPlusInitTask;
            _crashReporter.Log("[RunBackgroundScanAndMergeAsync] Background init tasks complete");

            // On standard refresh, re-check games in the DLSS skip list.
            // If a previously-skipped game now has DLSS (e.g. preloaded game released),
            // it's removed from the skip cache so BuildCards will scan it normally.
            // Skip on startup — only run when the user explicitly triggers a refresh.
            if (!isStartup)
                _dlssStreamlineService.RecheckSkipList(allGames);

            // Build fresh cards
            _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] Building cards for {allGames.Count} games...");
            // Addon update check: runs while the cards are built instead of holding them up. Started only
            // here, after the folder migrations above, because it can copy updated addons into game folders.
            // Everything after the merge (shader / addon sync, update checks) still waits for it.
            var addonCheckTask = Task.Run(async () =>
            {
                try { await _addonPackService.CheckAndUpdateAllAsync(); }
                catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] Addon update check failed — {ex.Message}"); }
                await EnsureSelectedAddonsDownloadedAsync(); // selected but never downloaded (after a restore / purge)
            });

            var freshCards = await Task.Run(() => BuildCards(allGames, records, auxRecords, addonCache, _genericNotes));
            _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] BuildCards complete: {freshCards.Count} cards");
            GraphicsApiDetector.SaveCache();
            SaveGameApiCache();

            // Apply card overrides and manifest card overrides
            ApplyCardOverrides(freshCards);
            ApplyManifestCardOverrides(_manifest, freshCards);

            // Apply manifest DLL name overrides
            ApplyManifestDllRenames();

            // Reconcile default naming
            ReconcileDefaultNaming();

            // Merge fresh cards into displayed cards
            await MergeCardsAsync(freshCards);
            await addonCheckTask; // never throws (both steps catch their own errors)
            PublishFolderMigrationNotices();
            ApplyManifestNoAddonReShade("RunBackgroundScanAndMergeAsync"); // manifest noAddonReShadeGames, once per game

            // Save updated library
            _ = Task.Run(() => { try { SaveLibrary(); } catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] Fire-and-forget SaveLibrary failed — {ex.Message}"); } });

            RaiseLibraryScanned("background scan");

            // Check for updates (async, parallel, non-blocking)
            _crashReporter.Log("[RunBackgroundScanAndMergeAsync] Starting background update checks...");
            _ = Task.Run(async () =>
            {
                if (_backgroundStopped) return;
                if (_settingsViewModel.DeferUpdatesWhileGaming && IsAnyGameRunningFromRhi)
                {
                    Interlocked.Exchange(ref _periodicUpdateDeferred, 1);
                    _crashReporter.Log("[RunBackgroundScanAndMergeAsync] Background update check deferred — a game launched through RHI is running");
                    return;
                }
                try { await CheckForUpdatesAsync(_allCards, records, auxRecords); }
                catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] Background update check failed — {ex}"); }

                // DLSS/Streamline auto-update (runs after manifest is fetched and cards have detection)
                try { await RunDlssAutoUpdateAsync(); }
                catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] DLSS auto-update failed — {ex.Message}"); }

                // Silent component auto-update (runs after update check flags pending updates)
                try { _autoUpdateService.TriggerAsync(); }
                catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] Component auto-update trigger failed — {ex.Message}"); }

                // Auto-deploy Cost Scaler + RTX40MFG to installed games now that _allCards is populated
                try
                {
                    if (_nrCostScalerService.IsStagingReady)
                        foreach (var c in _allCards.Where(c => !c.IsHidden && !string.IsNullOrEmpty(c.InstallPath)
                            && DlssNrCostScalerService.IsInstalled(c.InstallPath)
                            && nrCostScalerUpdated))
                            _nrCostScalerService.Install(c.InstallPath);
                    if (_neuralSlidersService.IsStagingReady)
                        foreach (var c in _allCards.Where(c => !c.IsHidden && !string.IsNullOrEmpty(c.InstallPath)
                            && NeuralSlidersService.IsInstalled(c.InstallPath)))
                            _neuralSlidersService.UpdateIfInstalled(c.InstallPath);
                    // Compare file contents rather than HasUpdate: EnsureStagingAsync clears HasUpdate
                    // after downloading, so a flag check here never fired. This also catches up games
                    // that missed an earlier update (e.g. game was running).
                    _optiScalerService.MoveOptiPatcherForAllGames(); // one-off fix for nightly / F5 / DLSS NR installs
                    ReconcileMfgPlacementForAllGames();              // mod as OptiScaler plugin where OptiScaler 10 is installed
                    _rtx40MfgService.UpdateInstalledGames(GetRtx40MfgInstalls());
                    ReconcileMfgAdaXessFiles();
                    ReconcileRtxEncoreFiles();
                    UpdateDlssg2030Installs();
                }
                catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] Cost Scaler/RTX40MFG auto-deploy failed — {ex.Message}"); }

                // Custom DLLs: newer files from Custom\DLLs\ over RHI's copies, then watch the folder
                try
                {
                    RedeployCustomDlls("RunBackgroundScanAndMergeAsync");
                    StartCustomDllWatcher();
                }
                catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] Custom DLL redeploy failed — {ex.Message}"); }

                // Kick off GPU info query + run all independent add-on / tool update refreshes concurrently
                _ = GpuInfoService.GetNvidiaGpusAsync();
                await Task.WhenAll(
                    RefreshUpliftInstallsAsync("RunBackgroundScanAndMergeAsync"),
                    RefreshHsfInstallsAsync("RunBackgroundScanAndMergeAsync"),
                    RefreshUrtiInstallsAsync("RunBackgroundScanAndMergeAsync"),
                    RefreshCrcgiInstallsAsync("RunBackgroundScanAndMergeAsync"),
                    RefreshFrameWarpInstallsAsync("RunBackgroundScanAndMergeAsync"),
                    UpdateZeroHookIfEnabledAsync("RunBackgroundScanAndMergeAsync"));

                // Start periodic update check timer (fires every 4h while app is running)
                StartPeriodicUpdateCheckTimer();

                // Start heartbeat timer (fires every 10s on a background thread)
                // Keeps logging even when the UI is frozen — lets us pinpoint freeze timing.
                StartHeartbeatTimer();

                // Fire-and-forget: scrape PCGW API info for games that have a URL but no cached info yet.
                // Runs after BuildCards so _allCards is fully populated.
                // Capped at 20 per session — spreads the load across multiple launches.
                _ = Task.Run(async () =>
                {
                    try
                    {
                        const int ApiScrapeCap = 20;
                        int scraped = 0;
                        foreach (var card in _allCards)
                        {
                            if (scraped >= ApiScrapeCap) break;
                            if (string.IsNullOrEmpty(card.PcgwUrl)) continue;
                            // Skip if the centralized pcgw_data.json already covers this game —
                            // the centralized data is authoritative and the per-page scrape is redundant.
                            if (_pcgwService.IsInCentralData(card.GameName, card.DetectedGame?.SteamAppId)) continue;
                            if (_pcgwService.GetCachedApiInfo(card.GameName) != null) continue;
                            // Rate limiting (serialization + minimum gap between requests)
                            // is enforced inside PcgwService — no caller-side delay needed.
                            await _pcgwService.FetchApiInfoAsync(card.GameName, card.PcgwUrl).ConfigureAwait(false);
                            scraped++;
                        }
                        if (scraped > 0)
                            _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] Scraped PCGW API info for {scraped} game(s) (cap={ApiScrapeCap})");
                    }
                    catch (Exception ex)
                    {
                        _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] PCGW API scrape task failed — {ex.Message}");
                    }
                });
            });

            // Custom game folders: offer games the store scan didn't find (background, only with folders set)
            StartCustomFolderScan("BackgroundScan");

            // Update status text with final counts
            var offlineMode = wikiFetchFailed;
            DispatcherQueue?.TryEnqueue(() =>
            {
                SetScanStatus(detectedGames.Count, offlineMode);
                SubStatusText = "";

                // Re-scroll to selected game after merge (cards may have shifted)
                ScrollToSelectedGame?.Invoke();

                // Force a detail panel rebuild on the currently selected card so the UI
                // reflects the fresh manifest data (presets, notes, NR column, etc.)
                // that wasn't available during Phase 1 cache load.
                // Delay slightly beyond the 150ms SelectionChanged debounce timer so our
                // rebuild runs last and doesn't get overwritten by TryRestoreSelection.
                if (!string.IsNullOrEmpty(LastSelectedGameName))
                {
                    var parsed = GameKey.Parse(LastSelectedGameName);
                    var selectedCard = _allCards.FirstOrDefault(c =>
                        c.GameName.Equals(parsed.Name, StringComparison.OrdinalIgnoreCase)
                        && (string.IsNullOrEmpty(parsed.Store) || c.Source == parsed.Store));
                    if (selectedCard != null)
                    {
                        var cardToRebuild = selectedCard;
                        _ = Task.Delay(300).ContinueWith(_ =>
                            DispatcherQueue?.TryEnqueue(() =>
                            {
                                _crashReporter.Log($"[RefreshTrigger] BackgroundScan deferred rebuild for '{cardToRebuild.GameName}' (300ms after merge)");
                                SetLastUiAction($"BackgroundScan.PanelRebuild({cardToRebuild.GameName})");
                                cardToRebuild.NotifyAll();
                                RequestCardRebuild?.Invoke(cardToRebuild);
                            }));
                    }
                    else
                    {
                        _crashReporter.Log($"[BackgroundScan] Could not find selected card for '{LastSelectedGameName}' — skipping panel rebuild");
                    }
                }
            });

            // ── Deferred background work: ReShade staging + OptiScaler staging + shader sync ──
            _ = Task.Run(async () =>
            {
                if (_backgroundStopped) return;
                try
                {
                    await Task.WhenAll(rsTask, normalRsTask, osTask, dlssTask, dxvkTask);
                }
                catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] Deferred ReShade sync failed — {ex.Message}"); }

                if (_backgroundStopped) return;
                _crashReporter.Log("[RunBackgroundScanAndMergeAsync] Deferred: Streamline redeploy starting");
                // Redeploy Streamline to all games where it's enabled (after OptiScaler staging is ready)
                try
                {
                    var ensuredSl = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var card in _allCards.Where(c => c.IsOsInstalled && !c.IsHidden && !string.IsNullOrEmpty(c.InstallPath)
                        && GetOsDeployStreamline(c.GameName, c.Source ?? "")).ToList())
                    {
                        var slVersion = GetOsStreamlineVersion(card.GameName, card.Source ?? "");
                        // Download the game's Streamline version if it isn't staged (a restored or purged RHI folder
                        // has none; the redeploy only copies). No network when it's already there.
                        if (ensuredSl.Add(slVersion ?? ""))
                        {
                            try
                            {
                                if (!string.IsNullOrEmpty(slVersion)) await _dlssStreamlineService.EnsureSpecificStreamlineCachedAsync(slVersion);
                                else await _dlssStreamlineService.EnsureNewestStreamlineCachedAsync();
                            }
                            catch (Exception ex) { _crashReporter.Log($"[StreamlineRedeploy] Couldn't stage Streamline {slVersion ?? "(newest)"} — {ex.Message}"); }
                        }
                        try { _optiScalerService.DeployStreamlineToGame(card.InstallPath!, slVersion); }
                        catch (Exception ex) { _crashReporter.Log($"[StreamlineRedeploy] Failed for '{card.GameName}' — {ex.Message}"); }
                    }
                }
                catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] Streamline redeploy loop failed — {ex.Message}"); }

                _crashReporter.Log("[RunBackgroundScanAndMergeAsync] Deferred: ShaderPackReady await starting");
                if (_backgroundStopped) return;
                if (_shaderPackReadyTask != null)
                {
                    try { await _shaderPackReadyTask; }
                    catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] ShaderPackReady failed — {ex.Message}"); }
                }

                _crashReporter.Log("[RunBackgroundScanAndMergeAsync] Deferred: SyncShaders starting");
                if (_backgroundStopped) return;
                // Deploy shaders to all installed game locations
                try
                {
                    var rsCards = _allCards
                        .Where(card => !card.IsHidden && !string.IsNullOrEmpty(card.InstallPath))
                        .Where(card => card.RequiresVulkanInstall
                            ? VulkanFootprintService.Exists(card.InstallPath)
                            : card.RsStatus == GameStatus.Installed || card.RsStatus == GameStatus.UpdateAvailable)
                        .ToList();

                    var allNeededPacks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var card in rsCards)
                    {
                        var sel = ResolveShaderSelection(card.GameName, card.ShaderModeOverride, card.Source ?? "");
                        if (sel != null) allNeededPacks.UnionWith(sel);
                    }
                    if (allNeededPacks.Count > 0)
                        await _shaderPackService.EnsurePacksAsync(allNeededPacks);

                    // Read exclusions once per unique pack ID instead of inside every game sync task
                    var allExclusions = new Dictionary<string, HashSet<string>>(allNeededPacks.Count, StringComparer.OrdinalIgnoreCase);
                    foreach (var packId in allNeededPacks)
                        allExclusions[packId] = _shaderPackService.GetExcludedFiles(packId);

                    using var shaderSyncGate = new SemaphoreSlim(4, 4);
                    var syncTasks = rsCards
                        .Select(async card =>
                        {
                            var effectiveSelection = ResolveShaderSelection(card.GameName, card.ShaderModeOverride, card.Source ?? "");
                            if (CrashReporter.VerboseLogging || effectiveSelection == null)
                                _crashReporter.Log($"[BackgroundScan.SyncShaders] '{card.GameName}' — ShaderMode={card.ShaderModeOverride ?? "null"}, sel={(effectiveSelection == null ? "null" : string.Join(",", effectiveSelection))}");
                            await shaderSyncGate.WaitAsync().ConfigureAwait(false);
                            try
                            {
                                await Task.Run(() =>
                                {
                                    Dictionary<string, HashSet<string>>? exclusions = null;
                                    if (effectiveSelection != null)
                                    {
                                        exclusions = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
                                        foreach (var id in effectiveSelection)
                                            exclusions[id] = allExclusions.TryGetValue(id, out var exSet)
                                                ? exSet
                                                : _shaderPackService.GetExcludedFiles(id);
                                    }
                                    _shaderPackService.SyncGameFolder(card.InstallPath, effectiveSelection, exclusions);
                                }).ConfigureAwait(false);
                            }
                            finally { shaderSyncGate.Release(); }
                        });
                    await Task.WhenAll(syncTasks);
                }
                catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] SyncShaders failed — {ex.Message}"); }

                _crashReporter.Log("[RunBackgroundScanAndMergeAsync] Deferred: SyncAddons starting");
                if (_backgroundStopped) return;
                // BFI Presenter left the add-on list for Extras: take over its copies before the sync deletes them
                MigrateBfiPresenterAddonPack();

                // Deploy managed addons to all installed game locations (bounded concurrency to avoid disk thrash)
                try
                {
                    using var addonSyncGate = new SemaphoreSlim(4, 4);
                    var addonTasks = _allCards
                        .Where(card => !string.IsNullOrEmpty(card.InstallPath))
                        .Where(card => card.RequiresVulkanInstall
                            ? VulkanFootprintService.Exists(card.InstallPath)
                            : card.RsStatus == GameStatus.Installed || card.RsStatus == GameStatus.UpdateAvailable)
                        .Select(async card =>
                        {
                            await addonSyncGate.WaitAsync().ConfigureAwait(false);
                            try
                            {
                                if (card.UseNormalReShade)
                                {
                                    return await Task.Run(() => _addonPackService.DeployAddonsForGame(
                                        card.GameName, card.InstallPath, card.Is32Bit,
                                        useGlobalSet: true, perGameSelection: new List<string>())).ConfigureAwait(false);
                                }

                                string addonMode = GetPerGameAddonMode(card.GameName, card.Source ?? "");
                                bool useGlobalSet = addonMode != "Select";
                                List<string>? selection = useGlobalSet
                                    ? _settingsViewModel.EnabledGlobalAddons
                                    : (_gameNameService.PerGameAddonSelection.TryGetValue(GameKey.FromCard(card.GameName, card.Source ?? "").ToKey(), out var sel) ? sel : null);
                                return await Task.Run(() => _addonPackService.DeployAddonsForGame(
                                    card.GameName, card.InstallPath, card.Is32Bit, useGlobalSet, selection)).ConfigureAwait(false);
                            }
                            finally { addonSyncGate.Release(); }
                        });
                    var copiedPerGame = await Task.WhenAll(addonTasks);
                    _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] SyncAddons: {copiedPerGame.Length} games checked, {copiedPerGame.Sum()} file(s) copied");
                }
                catch (Exception ex) { _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] SyncAddons failed — {ex.Message}"); }

                finally
                {
                    DispatcherQueue?.TryEnqueue(() => { SubStatusText = ""; });
                }
            });
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[RunBackgroundScanAndMergeAsync] Background scan failed — {ex.Message}");
            _crashReporter.WriteCrashReport("RunBackgroundScanAndMergeAsync", ex);
            // Leave cached cards in place — user sees stale data but app remains functional
            // Still schedule the 4 h update checks if the scan failed before starting them (no-op if running).
            if (isStartup) StartPeriodicUpdateCheckTimer();
        }
        finally
        {
            IsBackgroundScanning = false;
            BackgroundScanStatusText = "";
            // Release the 56k-game in-memory PCGW dictionaries now that library matching is done (~60-100 MB RAM).
            _pcgwService.ReleaseCentralDatabase();
        }
    }

    /// <summary>
    /// Reconciles fresh cards from the background scan with the currently displayed
    /// cached cards. Updates existing cards in-place (so WinUI bindings fire),
    /// adds new games, and removes stale games.
    /// </summary>
    private async Task MergeCardsAsync(List<GameCardViewModel> freshCards)
    {
        _crashReporter.Log($"[MergeCards] Merging {freshCards.Count} fresh cards into {_allCards.Count} existing cards...");

        // Zero-detection guard: if background scan returned 0 games but we have cached cards,
        // this likely indicates a transient failure — skip merge to preserve cached state.
        if (freshCards.Count == 0 && _allCards.Count > 0)
        {
            _crashReporter.Log("[MergeCards] Background scan returned 0 games — skipping merge to preserve cached state.");
            return;
        }

        // Build lookup of existing cards by composite key (GameName|Source) for multi-store support
        var existingByKey = new Dictionary<string, GameCardViewModel>(StringComparer.OrdinalIgnoreCase);
        foreach (var card in _allCards)
        {
            var key = GameKey.FromCard(card.GameName, card.Source).ToKey();
            existingByKey.TryAdd(key, card);
        }

        // Build set of fresh composite keys for stale detection
        var freshKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var fc in freshCards)
            freshKeys.Add(GameKey.FromCard(fc.GameName, fc.Source).ToKey());

        var cardsToAdd = new List<GameCardViewModel>();

        // Collect update actions — we'll batch them on the UI thread to avoid cross-thread PropertyChanged
        var updateActions = new List<Action>();
        // Fresh cards whose DLSS state is copied onto an existing card (files are re-read below, off the UI thread)
        var dlssFresh = new List<GameCardViewModel>();

        // For each fresh card: update existing or mark as new
        foreach (var fresh in freshCards)
        {
            var freshKey = GameKey.FromCard(fresh.GameName, fresh.Source).ToKey();
            if (existingByKey.TryGetValue(freshKey, out var existing))
            {
                // Capture for closure
                var e = existing;
                var f = fresh;

                // Queue the property updates to run on UI thread
                updateActions.Add(() =>
                {
                    // Update mutable properties in-place so WinUI bindings fire
                    // Preserve UpdateAvailable status if the fresh scan shows Installed
                    // (the update check already determined an update exists — don't lose it)
                    e.Status             = (e.Status == GameStatus.UpdateAvailable && f.Status == GameStatus.Installed) ? GameStatus.UpdateAvailable : f.Status;
                    e.RsStatus           = (e.RsStatus == GameStatus.UpdateAvailable && f.RsStatus == GameStatus.Installed) ? GameStatus.UpdateAvailable : f.RsStatus;
                    e.UlStatus           = (e.UlStatus == GameStatus.UpdateAvailable && f.UlStatus == GameStatus.Installed) ? GameStatus.UpdateAvailable : f.UlStatus;
                    e.DcStatus           = (e.DcStatus == GameStatus.UpdateAvailable && f.DcStatus == GameStatus.Installed) ? GameStatus.UpdateAvailable : f.DcStatus;
                    e.OsStatus           = (e.OsStatus == GameStatus.UpdateAvailable && f.OsStatus == GameStatus.Installed) ? GameStatus.UpdateAvailable : f.OsStatus;
                    e.RefStatus          = (e.RefStatus == GameStatus.UpdateAvailable && f.RefStatus == GameStatus.Installed) ? GameStatus.UpdateAvailable : f.RefStatus;
                    e.LumaStatus         = (e.LumaStatus == GameStatus.UpdateAvailable && f.LumaStatus == GameStatus.Installed) ? GameStatus.UpdateAvailable : f.LumaStatus;
                    e.Mod                = f.Mod;
                    e.InstalledRecord    = f.InstalledRecord;
                    e.RsRecord           = f.RsRecord;
                    e.NexusModsUrl       = f.NexusModsUrl;
                    e.PcgwUrl            = f.PcgwUrl;
                    e.UwFixUrl        = f.UwFixUrl;
                    e.UwFixSource     = f.UwFixSource;
                    e.UltraPlusUrl    = f.UltraPlusUrl;
                    e.EngineHint         = f.EngineHint;
                    e.GraphicsApi        = f.GraphicsApi;
                    e.Is32Bit            = f.Is32Bit;
                    e.WikiStatus         = f.WikiStatus;
                    e.Maintainer         = f.Maintainer;
                    e.InstallPath        = f.InstallPath;
                    e.Source             = f.Source;
                    e.IsGenericMod       = f.IsGenericMod;
                    e.IsExternalOnly     = f.IsExternalOnly;
                    e.ExternalUrl        = f.ExternalUrl;
                    e.ExternalLabel      = f.ExternalLabel;
                    e.NexusUrl           = f.NexusUrl;
                    e.DiscordUrl         = f.DiscordUrl;
                    e.NameUrl            = f.NameUrl;
                    e.Notes              = f.Notes;
                    e.NotesUrl           = f.NotesUrl;
                    e.NotesUrlLabel      = f.NotesUrlLabel;
                    e.UseUeExtended      = f.UseUeExtended;
                    e.IsRtxHdrEnabled    = f.IsRtxHdrEnabled;
                    e.InstalledAddonFileName = f.InstalledAddonFileName;
                    e.RdxInstalledVersion    = f.RdxInstalledVersion;
                    e.RsInstalledFile        = f.RsInstalledFile;
                    e.RsInstalledVersion     = f.RsInstalledVersion;
                    e.DetectedGame           = f.DetectedGame;
                    e.DetectedApis           = f.DetectedApis;
                    e.IsDualApiGame          = f.IsDualApiGame;
                    e.LumaMod                = f.LumaMod;
                    e.IsLumaMode             = false;
                    e.LumaRecord             = f.LumaRecord;
                    e.LumaNotes              = f.LumaNotes;
                    e.LumaNotesUrl           = f.LumaNotesUrl;
                    e.LumaNotesUrlLabel      = f.LumaNotesUrlLabel;
                    e.LumaHdrSupported       = f.LumaHdrSupported;
                    e.LumaDlssFsrSupported   = f.LumaDlssFsrSupported;
                    e.IsNativeHdrGame        = f.IsNativeHdrGame;
                    e.IsManifestUeExtended   = f.IsManifestUeExtended;
                    e.LumaRenodxCompatible   = f.LumaMod != null;
                    e.EngineIniProjectOverride = f.EngineIniProjectOverride;
                    e.GameConfigRootPath      = f.GameConfigRootPath;
                    e.DllOverrideEnabled      = f.DllOverrideEnabled;
                    e.ExcludeFromUpdateAllReShade = f.ExcludeFromUpdateAllReShade;
                    e.ExcludeFromUpdateAllRenoDx  = f.ExcludeFromUpdateAllRenoDx;
                    e.ExcludeFromUpdateAllUl      = f.ExcludeFromUpdateAllUl;
                    e.ExcludeFromUpdateAllDc      = f.ExcludeFromUpdateAllDc;
                    e.UseNormalReShade        = f.UseNormalReShade;
                    e.ShaderModeOverride      = f.ShaderModeOverride;
                    e.UlInstalledFile         = f.UlInstalledFile;
                    e.UlInstalledVersion      = f.UlInstalledVersion;
                    e.DcInstalledFile         = f.DcInstalledFile;
                    e.DcInstalledVersion      = f.DcInstalledVersion;
                    e.OsInstalledFile         = f.OsInstalledFile;
                    e.OsInstalledVersion      = f.OsInstalledVersion;
                    e.RefRecord               = f.RefRecord;
                    e.RefInstalledVersion     = f.RefInstalledVersion;
                    e.Gyro4AllRecord          = f.Gyro4AllRecord;

                    // ── Manifest per-game flags ──────────────────────────────
                    // The cache phase has no manifest yet (ApplyManifestCardOverrides is a no-op there), so
                    // without these the anti-cheat list / DXVK API overrides stayed off until Refresh.
                    e.IsDxvkBlacklisted       = f.IsDxvkBlacklisted;
                    if (e.DetectedGame != null && f.DetectedGame != null)
                        e.DetectedGame.IsVacProtected = f.DetectedGame.IsVacProtected;
                    e.HasDxvkApiOverride      = f.HasDxvkApiOverride;
                    // A game update can change the engine (RE Framework row), and the emulator's add-on
                    // list comes from the manifest, which the cache phase may not have had.
                    e.IsREEngineGame          = f.IsREEngineGame;
                    if (f.IsEmulator) e.EmulatorAddonNames = f.EmulatorAddonNames;

                    // ── DOF Fix (eligibility uses the manifest's skip / force lists, unknown in the cache phase) ──
                    e.IsDofFixEligible        = f.IsDofFixEligible;
                    e.DofFixStatus            = (e.DofFixStatus == GameStatus.UpdateAvailable && f.DofFixStatus == GameStatus.Installed) ? GameStatus.UpdateAvailable : f.DofFixStatus;
                    e.DofFixInstalledVersion  = f.DofFixInstalledVersion;

                    // ── DXVK fields ──────────────────────────────────────────
                    // Keep an update the check already found, like the other components
                    e.DxvkStatus              = (e.DxvkStatus == GameStatus.UpdateAvailable && f.DxvkStatus == GameStatus.Installed) ? GameStatus.UpdateAvailable : f.DxvkStatus;
                    e.DxvkInstalledVersion    = f.DxvkInstalledVersion;
                    e.DxvkRecord              = f.DxvkRecord;
                    e.DxvkEnabled             = f.DxvkEnabled;
                    e.ExcludeFromUpdateAllDxvk = f.ExcludeFromUpdateAllDxvk;

                    // ── DLSS / Streamline fields ─────────────────────────────
                    // The fresh card's versions and backup flags were re-read from disk just before this
                    // UI step (see below), so this only copies values: no file access on the UI thread.
                    if (f.DlssDetection != null)
                        e.CopyDlssStateFrom(f);
                });
                if (f.DlssDetection != null) dlssFresh.Add(f);
            }
            else
            {
                // New game detected — add to list
                cardsToAdd.Add(fresh);
            }
        }

        // Games removed from RHI stay out of the list (kept aside for Restore)
        cardsToAdd = WithoutRemovedGames(cardsToAdd);

        // Remove stale games (not in fresh set AND not manually added)
        var cardsToRemove = _allCards
            .Where(c => !freshKeys.Contains(GameKey.FromCard(c.GameName, c.Source).ToKey()) && !c.IsManuallyAdded)
            .ToList();

        _crashReporter.Log($"[MergeCards] Updated {freshCards.Count - cardsToAdd.Count} existing, added {cardsToAdd.Count} new, removed {cardsToRemove.Count} stale");

        // Re-read DLSS / Streamline versions and backup flags from disk on the fresh cards, so a swap the user
        // made during the scan isn't overwritten by the pre-swap version the scan captured. This used to run
        // per game inside the UI step below (measured: 455 of its 457 ms for 71 games).
        var dlssRead = System.Diagnostics.Stopwatch.StartNew();
        if (dlssFresh.Count > 0)
        {
            await Task.Run(() => Parallel.ForEach(dlssFresh, f =>
            {
                try
                {
                    f.RefreshDlssVersions(_dlssStreamlineService);
                    f.RefreshBackupState();
                }
                catch (Exception ex)
                {
                    _crashReporter.Log($"[MergeCards] DLSS re-read failed for '{f.GameName}' — {ex.Message}");
                }
            }));
        }
        dlssRead.Stop();

        // Execute all mutations on the UI thread to prevent cross-thread PropertyChanged issues
        await UiDispatch.InvokeAsync(action => DispatcherQueue?.TryEnqueue(() => action()) == true, () =>
        {
            // Apply all property updates
            var uiStep = System.Diagnostics.Stopwatch.StartNew();
            foreach (var action in updateActions)
                action();
            _crashReporter.Log($"[MergeCards] UI step: {updateActions.Count} card updates in {uiStep.ElapsedMilliseconds} ms (DLSS files for {dlssFresh.Count} game(s) re-read beforehand, off the UI thread, in {dlssRead.ElapsedMilliseconds} ms)");

            // Remove stale cards
            foreach (var stale in cardsToRemove)
                _allCards.Remove(stale);

            // Add new games
            foreach (var newCard in cardsToAdd)
                newCard.DispatcherQueue = DispatcherQueue;
            _allCards.AddRange(cardsToAdd);

            // Preserve SelectedGame: if still in list keep it, if removed select first card
            if (SelectedGame != null && !_allCards.Contains(SelectedGame))
                SelectedGame = _allCards.Count > 0 ? _allCards[0] : null;

            // Re-sort by game name
            _allCards = _allCards.OrderBy(c => c.GameName, StringComparer.OrdinalIgnoreCase).ToList();

            MarkRunningGames();

            // Push to FilterViewModel, apply filter
            _filterViewModel.SetAllCards(_allCards);
            _filterViewModel.UpdateCounts();
            _filterViewModel.ApplyFilter();

            // Refresh the selected game's detail panel so merged data (LumaMod, wiki, etc.) is visible
            SelectedGame?.NotifyAll();

            try { CardsMerged?.Invoke(); }
            catch (Exception ex) { _crashReporter.Log($"[MergeCards] CardsMerged handler failed — {ex.Message}"); }

            return true;
        }, _backgroundLifetime.Token);
    }

    /// <summary>Raised on the UI thread after the background scan has merged fresh data into the cards.</summary>
    public event Action? CardsMerged;

    private static string FormatAge(DateTime utc)
    {
        var age = DateTime.UtcNow - utc;
        if (age.TotalMinutes < 1) return L("just now");
        if (age.TotalHours   < 1) return L("{0}m ago", (int)age.TotalMinutes);
        if (age.TotalDays    < 1) return L("{0}h ago", (int)age.TotalHours);
        return L("{0}d ago", (int)age.TotalDays);
    }

    /// <summary>
    /// Cleanup: scan all installed OptiScaler game folders for orphaned <c>.original</c> sentinel
    /// files whose base filename no longer matches the current installed DLL name. These were
    /// left behind by earlier versions when the DLL naming override renamed the DLL without also
    /// renaming the accompanying sentinel. Safe to run on every startup — no-op when all sentinels
    /// are correctly named.
    /// </summary>
    private void CleanOrphanedOptiScalerSentinels()
    {
        try
        {
            var auxRecords = _auxInstaller.LoadAll();
            var osRecords = auxRecords.Where(r =>
                r.AddonType.Equals(OptiScalerService.AddonType, StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrEmpty(r.InstallPath)
                && !string.IsNullOrEmpty(r.InstalledAs));

            // The set of filenames whose .original we legitimately expect to exist
            static HashSet<string> ExpectedSentinelBases(AuxInstalledRecord rec)
            {
                var expected = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    rec.InstalledAs,                          // main DLL e.g. d3d11.dll
                    "nvngx_dlss.dll",
                    "nvngx_dlssd.dll",
                    "nvngx_dlssg.dll",
                    "nvngx_dlssnr.dll",
                    OptiScalerService.ReShadeCoexistName,     // ReShade64.dll
                };
                // Also include any companion files from the CompanionFiles list
                foreach (var cf in OptiScalerService.CompanionFiles)
                    expected.Add(cf);
                return expected;
            }

            int cleaned = 0;
            foreach (var rec in osRecords)
            {
                if (!Directory.Exists(rec.InstallPath)) continue;
                var expected = ExpectedSentinelBases(rec);

                foreach (var originalFile in Directory.GetFiles(rec.InstallPath, "*.original", SearchOption.TopDirectoryOnly))
                {
                    // Strip .original to get the base filename
                    var baseName = Path.GetFileNameWithoutExtension(originalFile);
                    if (expected.Contains(baseName)) continue;

                    // Orphaned sentinel — base filename not in the expected set
                    try
                    {
                        File.Delete(originalFile);
                        cleaned++;
                        _crashReporter.Log($"[CleanOrphanedOptiScalerSentinels] Deleted orphaned sentinel '{Path.GetFileName(originalFile)}' in '{rec.InstallPath}'");
                    }
                    catch (Exception delEx)
                    {
                        _crashReporter.Log($"[CleanOrphanedOptiScalerSentinels] Failed to delete '{Path.GetFileName(originalFile)}' — {delEx.Message}");
                    }
                }
            }

            if (cleaned > 0)
                _crashReporter.Log($"[CleanOrphanedOptiScalerSentinels] Cleaned {cleaned} orphaned sentinel file(s)");
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[CleanOrphanedOptiScalerSentinels] Failed (non-fatal) — {ex.Message}");
        }
    }
}
