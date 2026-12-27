// MainViewModel.StartupSteps.cs -- what both scan paths share.
// A normal launch shows the saved library and scans behind it (RunBackgroundScanAndMergeAsync). A launch without one, and
// Refresh, scan first (InitializeCoreAsync). A step written into only one of them is missing from the other: put it here.

using Microsoft.Extensions.DependencyInjection;
using RenoDXCommander.Models;
using RenoDXCommander.Services;

namespace RenoDXCommander.ViewModels;

public partial class MainViewModel
{
    // ── Downloads ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Downloads the OptiScaler builds the games use besides Stable (Nightly, DLSS NR, F5). Needs the cards; each build has
    /// its own task, so one slow download doesn't hold up another.
    /// </summary>
    private Task StageUsedOptiScalerVariantsAsync(string caller) => Task.WhenAll(
        Task.Run(async () =>
        {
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
            catch (Exception ex) { _crashReporter.Log($"[{caller}] OptiScaler nightly staging task failed — {ex.Message}"); }
        }),
        Task.Run(async () =>
        {
            try
            {
                if (_allCards.Any(c => GetOsVariant(c.GameName, c.Source ?? "") == "DlssNr"))
                    await _optiScalerService.EnsureDlssNrStagingAsync();
            }
            catch (Exception ex) { _crashReporter.Log($"[{caller}] OptiScaler DLSS NR staging task failed — {ex.Message}"); }
        }),
        Task.Run(async () =>
        {
            try
            {
                if (_allCards.Any(c => GetOsVariant(c.GameName, c.Source ?? "") == "F5"))
                    await _optiScalerService.EnsureF5StagingAsync();
            }
            catch (Exception ex) { _crashReporter.Log($"[{caller}] OptiScaler F5 staging task failed — {ex.Message}"); }
        }));

    /// <summary>
    /// Stages the NR Cost Scaler and updates the Neural Sliders copy. True when an update was staged: EnsureStagingAsync
    /// clears HasUpdate, so the deploy step can't ask that any more.
    /// </summary>
    private async Task<bool> StageCostScalerAsync(string caller)
    {
        bool updated = false;
        try
        {
            await _nrCostScalerService.CheckForUpdateAsync();
            if (!_nrCostScalerService.IsStagingReady || _nrCostScalerService.HasUpdate)
            {
                bool hadUpdate = _nrCostScalerService.HasUpdate;
                await _nrCostScalerService.EnsureStagingAsync();
                updated = hadUpdate && _nrCostScalerService.IsStagingReady;
            }
            // Keep DLSS 5 Neural Sliders staged copy up to date if already staged
            if (_neuralSlidersService.IsStagingReady)
            {
                await _neuralSlidersService.CheckForUpdateAsync();
                if (_neuralSlidersService.HasUpdate)
                    await _neuralSlidersService.EnsureStagingAsync();
            }
        }
        catch (Exception ex) { _crashReporter.Log($"[{caller}] NR Cost Scaler staging failed — {ex.Message}"); }
        return updated;
    }

    /// <summary>Keeps Universal MFG Unlocker up to date while a game uses it.</summary>
    private async Task StageRtx40MfgAsync(string caller)
    {
        try
        {
            // Only kept up to date while a game uses it: installing downloads it.
            if (ShouldAutoStageRtx40Mfg(caller))
            {
                await _rtx40MfgService.CheckForUpdateAsync();
                if ((!_rtx40MfgService.IsStagingReady || _rtx40MfgService.HasUpdate)
                    && !AntivirusGuard.IsBlocked(Rtx40MfgService.AntivirusComponentName, _rtx40MfgService.LatestVersion))
                    await _rtx40MfgService.EnsureStagingAsync();
            }
        }
        catch (Exception ex) { _crashReporter.Log($"[{caller}] RTX40MFG staging failed — {ex.Message}"); }
    }

    private async Task UpdateBfiPresenterAsync(string caller)
    {
        try { await UpdateBfiPresenterInstallsAsync(); }
        catch (Exception ex) { _crashReporter.Log($"[{caller}] BFI Presenter update failed — {ex.Message}"); }
    }

    private async Task UpdateHdrBridgeAsync(string caller)
    {
        try { await UpdateHdrBridgeInstallsAsync(); }
        catch (Exception ex) { _crashReporter.Log($"[{caller}] HDR Bridge update failed — {ex.Message}"); }
    }

    private async Task UpdateUnityBridgeAsync(string caller)
    {
        try { await UpdateUnityBridgeInstallsAsync(); }
        catch (Exception ex) { _crashReporter.Log($"[{caller}] Unity Upscaler Bridge update failed — {ex.Message}"); }
    }

    private async Task StageDlssg2030Async(string caller)
    {
        try
        {
            await _dlssg2030Service.CheckForUpdateAsync();
            if (!_dlssg2030Service.IsStagingReady || _dlssg2030Service.HasUpdate)
                await _dlssg2030Service.EnsureStagingAsync();
        }
        catch (Exception ex) { _crashReporter.Log($"[{caller}] Dlssg2030 staging failed — {ex.Message}"); }
    }

    /// <summary>Updates staged ASI Loader builds and, when automatic component updates are on, redeploys them to RHI-managed games.</summary>
    private async Task UpdateAsiLoadersAsync(string caller)
    {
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
            // Never silently take over mod-bundled ASI Loaders on startup, and only overwrite
            // RHI-managed installs when automatic component updates are enabled.
            if (!_settingsViewModel.AutoUpdateComponents || SafeModeService.Default.AnyActive) return;
            await _ualService.AutoUpdateInstalledGamesAsync(_allCards);
        }
        catch (Exception ex) { _crashReporter.Log($"[{caller}] UAL task failed — {ex.Message}"); }
    }

    /// <summary>
    /// DLSS 5 Tool: fetches the version lists for the picker (1 h cache unless <paramref name="forceRefresh"/>), downloads a
    /// newer version than the staged one, and updates games on the Foveated build's "Latest". Not tied to the update check:
    /// that one has a 4 h cooldown.
    /// </summary>
    private async Task RefreshDlss5ToolAsync(string caller, bool forceRefresh)
    {
        try
        {
            var rdx5Svc = App.Services.GetRequiredService<Renodx5AddonService>();
            await rdx5Svc.FetchAndCacheAvailableVersionsAsync(forceRefresh: forceRefresh).ConfigureAwait(false);
            // GITC Uplift's version list for the same picker (1-hour cooldown too)
            await App.Services.GetRequiredService<UpliftService>().FetchAvailableVersionsAsync(forceRefresh: forceRefresh).ConfigureAwait(false);
            await App.Services.GetRequiredService<NrNexusService>().FetchAvailableVersionsAsync(forceRefresh: forceRefresh).ConfigureAwait(false);
            // If the version list shows a newer version than what's staged, download it.
            // This handles the case where the user has "Latest" selected but hasn't run
            // the update check yet (4-hour cooldown) — the version list fetch is independent.
            await rdx5Svc.EnsureStagingAsync().ConfigureAwait(false);
            await rdx5Svc.EnsureSfStagingAsync().ConfigureAwait(false);
            if (_settingsViewModel.AutoUpdateComponents)
                await rdx5Svc.UpdateFoveatedGamesAsync().ConfigureAwait(false);
        }
        catch (Exception ex) { _crashReporter.Log($"[{caller}] NR addon versions fetch failed — {ex.Message}"); }
    }

    // ── Migrations ────────────────────────────────────────────────────────────

    /// <summary>
    /// DLSS5_Feed.fx used to come from the repo zip and now comes out of the Feeder add-on's zip. Deletes the old pack so the
    /// new file gets staged, and keeps the pack's entry in settings.json in line with what's on disk.
    /// </summary>
    private async Task MigrateFeederShadersAsync(string caller)
    {
        try
        {
            var feederPackCacheZip = Path.Combine(DownloadPaths.Shaders, "shaders_DLSS5Feeder.zip");
            var feederShadersDir   = Path.Combine(ShaderPackService.ShadersDir, "DLSS5Feeder");
            if (File.Exists(feederPackCacheZip))
            {
                try { File.Delete(feederPackCacheZip); } catch (Exception ex) { CrashReporter.Log($"[{caller}] Failed to delete stale DLSS5Feeder zip — {ex.Message}"); }
                if (Directory.Exists(feederShadersDir))
                    try { Directory.Delete(feederShadersDir, true); } catch (Exception ex) { CrashReporter.Log($"[{caller}] Failed to delete stale DLSS5Feeder shaders — {ex.Message}"); }
                _crashReporter.Log($"[{caller}] Wiped stale DLSS5Feeder shader pack cache — will be re-seeded from addon zip on next Feeder install");
            }

            // Also clear stale settings.json entries that point to a file that no longer exists —
            // prevents EnsurePackAsync from treating a missing file as "up to date".
            var feederFxStaged = Path.Combine(ShaderPackService.ShadersDir, "DLSS5Feeder", "DLSS5_Feed.fx");
            bool registered = SettingsFile.Snapshot().ContainsKey("ShaderPack_DLSS5Feeder_Files");
            if (!File.Exists(feederFxStaged) && !registered)
            {
                // Feeder was never downloaded: nothing to fix
            }
            else if (!File.Exists(feederFxStaged))
            {
                await _shaderPackService.ClearPackRegistrationAsync("DLSS5Feeder");
                _crashReporter.Log($"[{caller}] Cleared stale DLSS5Feeder settings entries — file missing from staging");
            }
            else if (!registered)
            {
                // File is staged but settings.json record is missing — re-register so SyncGameFolder can deploy it.
                _shaderPackService.RecordExtractedFilesFromDir("DLSS5Feeder");
                _crashReporter.Log($"[{caller}] Re-registered DLSS5Feeder staging files — settings.json record was missing");
            }
        }
        catch (Exception ex) { _crashReporter.Log($"[{caller}] DLSS5Feeder migration failed — {ex.Message}"); }
    }

    /// <summary>
    /// One-time migration of the old global Nightly setting: every game without its own ReShade channel gets Nightly.
    /// Needs the cards, so GameNameService only flags it.
    /// </summary>
    private void MigrateGlobalNightlyChannel(string caller)
    {
        if (_reShadeChannelOverrides.Remove("__nightly_migration_pending"))
        {
            int migrated = 0;
            foreach (var card in _allCards)
            {
                var key = GameKey.FromCard(card.GameName, card.Source).ToKey();
                if (GetReShadeChannelOverride(card.GameName, card.Source ?? "") == null)
                {
                    _reShadeChannelOverrides[key] = "Nightly";
                    migrated++;
                }
            }
            _reShadeChannelOverrides["__nightly_migration_done"] = "true";
            SaveNameMappings();
            _crashReporter.Log($"[{caller}] Nightly migration complete — {migrated} games set to Nightly");
        }
    }

    // ── DLL names ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Manifest DLL names first, then the default name for games without one. Run on the cards a scan has just updated.
    /// Games whose ReShade, Display Commander or DXVK is being installed right now are left to that install.
    /// </summary>
    private void ApplyDllNaming()
    {
        var idle = CardsToRename(_allCards);
        ApplyManifestDllRenames(idle);
        ReconcileDefaultNaming(idle);
    }

    internal static List<GameCardViewModel> CardsToRename(IEnumerable<GameCardViewModel> cards) =>
        cards.Where(c => (c.InstallingParts & (CardParts.ReShade | CardParts.DisplayCommander | CardParts.Dxvk)) == 0).ToList();

    // ── After the scan ────────────────────────────────────────────────────────

    /// <summary>
    /// The launch's update pass, once the cards are up to date: checks for updates, installs what's set to update by itself,
    /// refreshes the add-ons and tools in game folders and starts the timers. Put off while a game runs or is in safe mode.
    /// </summary>
    private async Task RunStartupUpdatePassAsync(string caller, List<InstalledModRecord> records, List<AuxInstalledRecord> auxRecords, bool costScalerUpdated)
    {
        if (_backgroundStopped) return;
        if ((_settingsViewModel.DeferUpdatesWhileGaming && IsAnyGameRunningFromRhi) || SafeModeService.Default.AnyActive)
        {
            Interlocked.Exchange(ref _periodicUpdateDeferred, 1);
            _crashReporter.Log($"[{caller}] Background update check deferred — a game launched through RHI is running");
            // Without the timers, this session would get no periodic checks at all
            StartPeriodicUpdateCheckTimer();
            StartHeartbeatTimer();
            return;
        }
        try { await CheckForUpdatesAsync(_allCards, records, auxRecords); }
        catch (Exception ex) { _crashReporter.Log($"[{caller}] Background update check failed — {ex}"); }

        // DLSS 5 Tool: version list, staging and games on the Foveated build's "Latest". The check above skips these
        // while its cooldown runs; nothing is fetched twice (1 h cache). Minimal means no component updates at launch.
        if (_settingsViewModel.BackgroundUpdateChecks != "Minimal")
            await RefreshDlss5ToolAsync(caller, forceRefresh: false);

        // DLSS/Streamline auto-update (runs after manifest is fetched and cards have detection)
        try { await RunDlssAutoUpdateAsync(); }
        catch (Exception ex) { _crashReporter.Log($"[{caller}] DLSS auto-update failed — {ex.Message}"); }

        // Silent component auto-update (runs after update check flags pending updates)
        try { _autoUpdateService.TriggerAsync(); }
        catch (Exception ex) { _crashReporter.Log($"[{caller}] Component auto-update trigger failed — {ex.Message}"); }

        // Auto-deploy Cost Scaler + RTX40MFG + DLSSG 20/30 to installed games only when automatic component updates are on
        if (_settingsViewModel.AutoUpdateComponents)
        {
            try
            {
                if (_nrCostScalerService.IsStagingReady)
                    foreach (var c in _allCards.Where(c => !c.IsHidden && !string.IsNullOrEmpty(c.InstallPath)
                        && DlssNrCostScalerService.IsInstalled(c.InstallPath)
                        && costScalerUpdated))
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
                await ReconcileMfgLatewarpForAllGamesAsync().ConfigureAwait(false);
                ReconcileRtxEncoreFiles();
                UpdateDlssg2030Installs();
            }
            catch (Exception ex) { _crashReporter.Log($"[{caller}] Cost Scaler/RTX40MFG auto-deploy failed — {ex.Message}"); }
        }

        // Custom DLLs: newer files from Custom\DLLs\ over RHI's copies, then watch the folder
        try
        {
            RedeployCustomDlls(caller);
            StartCustomDllWatcher();
        }
        catch (Exception ex) { _crashReporter.Log($"[{caller}] Custom DLL redeploy failed — {ex.Message}"); }

        // Kick off GPU info query + run all independent add-on / tool update refreshes concurrently
        _ = GpuInfoService.GetNvidiaGpusAsync();
        await Task.WhenAll(
            RefreshUpliftInstallsAsync(caller),
            RefreshNrNexusInstallsAsync(caller),
            RefreshHsfInstallsAsync(caller),
            RefreshUrtiInstallsAsync(caller),
            RefreshCrcgiInstallsAsync(caller),
            RefreshFrameWarpInstallsAsync(caller),
            RefreshReflex2WarpInstallsAsync(caller),
            RefreshMfgUnlockInstallsAsync(caller),
            UpdateZeroHookIfEnabledAsync(caller),
            UpdateStarlitObservatoryAsync(caller));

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
                    if (_pcgwService.GetCachedApiInfo(card.GameName, card.DetectedGame?.SteamAppId) != null) continue;
                    // Rate limiting (serialization + minimum gap between requests)
                    // is enforced inside PcgwService — no caller-side delay needed.
                    await _pcgwService.FetchApiInfoAsync(card.GameName, card.PcgwUrl).ConfigureAwait(false);
                    scraped++;
                }
                if (scraped > 0)
                    _crashReporter.Log($"[{caller}] Scraped PCGW API info for {scraped} game(s) (cap={ApiScrapeCap})");
            }
            catch (Exception ex)
            {
                _crashReporter.Log($"[{caller}] PCGW API scrape task failed — {ex.Message}");
            }
        });
    }

    /// <summary>Copies Streamline again into every OptiScaler game set to deploy it. After OptiScaler's staging.</summary>
    private async Task RedeployStreamlineAsync(string caller)
    {
        _crashReporter.Log($"[{caller}] Deferred: Streamline redeploy starting");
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
        catch (Exception ex) { _crashReporter.Log($"[{caller}] Streamline redeploy loop failed — {ex.Message}"); }
    }
}
