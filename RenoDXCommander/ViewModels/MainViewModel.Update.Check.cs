using Microsoft.Extensions.DependencyInjection;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.ViewModels;

public partial class MainViewModel
{
    // ── Update checking ───────────────────────────────────────────────────────────

    // One update check at a time: the hourly check, Refresh and Check for updates used to run side by side,
    // each downloading the same large add-ons (seen on a slow connection, 27 Nov 2026).
    private readonly SemaphoreSlim _updateCheckGate = new(1, 1);
    private volatile bool _updateCheckRunning;
    private ActivityScope? _updateCheckActivity;
    private readonly object _updateCheckDownloadsLock = new();
    private readonly Dictionary<string, (long Received, long? Total)> _updateCheckDownloads = new(StringComparer.OrdinalIgnoreCase);
    private string? _updateCheckLastDownload;

    /// <summary>True while an update check is running (the Check for updates button doesn't start a second one).</summary>
    public bool IsUpdateCheckRunning => _updateCheckRunning;

    /// <summary>Runs a user/CLI-initiated update check across all loaded cards.</summary>
    internal Task CheckForUpdatesNowAsync()
        => CheckForUpdatesAsync(_allCards.ToList(), _installer.LoadAll(), _auxInstaller.LoadAll(), userInitiated: true);

    internal void SaveNameMappingsPublic() => SaveNameMappings();

    private async Task CheckForUpdatesAsync(List<GameCardViewModel> cards, List<InstalledModRecord> records, List<AuxInstalledRecord> auxRecords, bool userInitiated = false)
    {
        if (!_updateCheckGate.Wait(0))
        {
            _crashReporter.Log("[MainViewModel.CheckForUpdatesAsync] Another update check is running — waiting for it to finish");
            await _updateCheckGate.WaitAsync();
        }
        _updateCheckRunning = true;
        lock (_updateCheckDownloadsLock) { _updateCheckDownloads.Clear(); _updateCheckLastDownload = null; }
        ModInstallService.UpdateCheckDownloadProgress += OnUpdateCheckDownloadProgress;
        try
        {
            await CheckForUpdatesCoreAsync(cards, records, auxRecords, userInitiated);
        }
        finally
        {
            ModInstallService.UpdateCheckDownloadProgress -= OnUpdateCheckDownloadProgress;
            _updateCheckActivity = null;
            _updateCheckRunning = false;
            _updateCheckGate.Release();
        }
    }

    /// <summary>Shows a running add-on download in the update check's status text, e.g. "downloading x (12 of 65 MB)".</summary>
    private void OnUpdateCheckDownloadProgress(string file, long received, long? total, bool finished)
    {
        var activity = _updateCheckActivity;
        if (activity == null) return;
        string text;
        lock (_updateCheckDownloadsLock)
        {
            if (finished) _updateCheckDownloads.Remove(file);
            else { _updateCheckDownloads[file] = (received, total); _updateCheckLastDownload = file; }
            if (_updateCheckLastDownload == null || !_updateCheckDownloads.TryGetValue(_updateCheckLastDownload, out var shown))
            {
                _updateCheckLastDownload = _updateCheckDownloads.Keys.FirstOrDefault();
                shown = _updateCheckLastDownload != null ? _updateCheckDownloads[_updateCheckLastDownload] : default;
            }
            if (_updateCheckLastDownload == null) text = UpdateCheckIdleText;
            else
            {
                static string Mb(long b) => (b / 1048576.0).ToString(b < 10 * 1048576 ? "0.0" : "0", System.Globalization.CultureInfo.InvariantCulture);
                var size = shown.Total is long t && t > 0 ? L("{0} of {1} MB", Mb(shown.Received), Mb(t)) : L("{0} MB", Mb(shown.Received));
                int others = _updateCheckDownloads.Count - 1;
                text = others > 0
                    ? L("Checking for updates: downloading {0} ({1}) and {2} more", _updateCheckLastDownload, size, others)
                    : L("Checking for updates: downloading {0} ({1})", _updateCheckLastDownload, size);
            }
        }
        activity.SetText(text);
    }

    private static string UpdateCheckIdleText => L("Checking for updates...");

    private async Task CheckForUpdatesCoreAsync(List<GameCardViewModel> cards, List<InstalledModRecord> records, List<AuxInstalledRecord> auxRecords, bool userInitiated)
    {
        // ── Cooldown: skip update checks if last check was recent ──────────────
        // Same as the periodic interval: 1h with a GitHub token, 4h without
        var cooldown = PeriodicUpdateCheckInterval;
        var forceCheck = _forceUpdateCheck;
        _forceUpdateCheck = false;

        if (!forceCheck && DateTime.TryParse(_settingsViewModel.LastUpdateCheckUtc,
            System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.RoundtripKind, out var lastCheck))
        {
            var elapsed = DateTime.UtcNow - lastCheck;
            if (elapsed < cooldown)
            {
                _crashReporter.Log($"[MainViewModel.CheckForUpdatesAsync] Cooldown active — last check was {elapsed.TotalMinutes:F0}m ago, skipping API calls");
                return;
            }
        }

        // Nexus GraphQL calls are gated by the "Background Update Checks" setting.
        // "On" (default): full checks including Nexus. "Minimal": Nexus only on explicit user action.
        // forceCheck = true when user clicks Refresh/Update All, so Nexus always runs on explicit action.
        bool nexusEnabled = userInitiated || _settingsViewModel.BackgroundUpdateChecks == "On";

        // "Minimal" background checks: skip all component update checks unless user explicitly triggered.
        // Manifests, PCGW, DLSS manifest, and shader packs still run (they're in RunBackgroundScanAndMergeAsync).
        if (!userInitiated && _settingsViewModel.BackgroundUpdateChecks == "Minimal")
        {
            _crashReporter.Log("[MainViewModel.CheckForUpdatesAsync] BackgroundUpdateChecks=Minimal — skipping all component update checks (user-initiated only)");
            return;
        }

        using var activity = BeginActivity(UpdateCheckIdleText);
        _updateCheckActivity = activity;

        // If the user changed the channel to Custom after the last install, the record's Channel
        // is stale — patch it here so CheckReShadeUpdateLocal correctly skips custom/legacy channels.
        foreach (var card in cards)
        {
            if (card.RsRecord == null) continue;
            var effectiveChannel = ResolveReShadeChannel(card.GameName, card.Source ?? "");
            if (!string.Equals(card.RsRecord.Channel, effectiveChannel, StringComparison.OrdinalIgnoreCase))
            {
                _crashReporter.Log($"[CheckForUpdatesAsync] Patching RS channel for '{card.GameName}': '{card.RsRecord.Channel}' → '{effectiveChannel}'");
                card.RsRecord.Channel = effectiveChannel;
            }
        }

        await _updateOrchestrationService.CheckForUpdatesAsync(
            cards, records, auxRecords, DispatcherQueue,
            () =>
            {
                HasUpdatesAvailable = AnyUpdateAvailable;
                OnPropertyChanged(nameof(AnyUpdateAvailable));
                OnPropertyChanged(nameof(UpdateAllBtnBackground));
                OnPropertyChanged(nameof(UpdateAllBtnForeground));
                OnPropertyChanged(nameof(UpdateAllBtnBorder));
            },
            skipRdx: _settingsViewModel.GlobalSkipRdxUpdates,
            skipRs: _settingsViewModel.GlobalSkipRsUpdates,
            skipRef: _settingsViewModel.GlobalSkipRefUpdates,
            vulkanChannelResolver: (gameName, store) => GetReShadeChannelOverride(gameName, store ?? ""));

        // ── Rate-limit guard: if earlier checks triggered 403, skip remaining API calls ──
        // Note: Nexus check uses a different API (GraphQL, not GitHub) so it runs regardless
        if (_etagCache.IsRateLimited)
        {
            _crashReporter.Log("[MainViewModel.CheckForUpdatesAsync] GitHub API rate limited — skipping remaining GitHub-based update checks");

            // Still run the Nexus check (uses Nexus GraphQL API, not GitHub) — only if background checks are enabled
            if (nexusEnabled)
            try
            {
                var nexusModsToCheck = cards
                    .Where(c => !c.ExcludeFromUpdateAllRenoDx
                        && (c.Status == GameStatus.Installed || c.Status == GameStatus.Available || c.Status == GameStatus.NotInstalled))
                    .Select(c =>
                    {
                        string? nexusUrl = null;
                        if (c.IsExternalOnly && !string.IsNullOrEmpty(c.ExternalUrl)
                            && c.ExternalUrl.Contains("nexusmods.com", StringComparison.OrdinalIgnoreCase))
                            nexusUrl = c.ExternalUrl;
                        else if (!string.IsNullOrEmpty(c.NexusUrl))
                            nexusUrl = c.NexusUrl;
                        return (c.GameName, NexusUrl: nexusUrl, c.RdxInstalledVersion);
                    })
                    .Where(x => !string.IsNullOrEmpty(x.NexusUrl))
                    .Select(x => (x.GameName, x.NexusUrl!, x.RdxInstalledVersion))
                    .ToList();

                if (nexusModsToCheck.Count > 0)
                {
                    var nexusUpdated = await _nexusUpdateService.CheckForUpdatesAsync(nexusModsToCheck).ConfigureAwait(false);
                    if (nexusUpdated.Count > 0)
                    {
                        DispatcherQueue?.TryEnqueue(() =>
                        {
                            foreach (var card in cards.Where(c => nexusUpdated.Contains(c.GameName)))
                            {
                                if (card.Status == GameStatus.Installed)
                                    card.Status = GameStatus.UpdateAvailable;
                            }
                        });
                    }
                }
            }
            catch (Exception ex)
            {
                _crashReporter.Log($"[MainViewModel.CheckForUpdatesAsync] Nexus update check failed (rate-limited path) — {ex.Message}");
            }

            // ── Nexus update check for Luma mods (rate-limited path) ──
            if (nexusEnabled) await CheckLumaNexusUpdatesAsync(cards).ConfigureAwait(false);

            // Record successful check time even if rate-limited, so we don't hammer the API again immediately
            _settingsViewModel.LastUpdateCheckUtc = DateTime.UtcNow.ToString("o");
            SaveSettingsPublic();
            SaveLibrary();
            _crashReporter.Log("[MainViewModel.CheckForUpdatesAsync] Update check complete (partial, rate limited) — cooldown timestamp saved");
            return;
        }

        // The checks below are independent (each has its own service, its own card fields and its own
        // try/catch), so they run side by side instead of one after another. Kept in order inside one task:
        // the OptiScaler checks, the components that copy updates into game folders, and the two Nexus checks.

        async Task CheckUlAsync()
        {
            // Check ReLimiter for updates (single global check, applies to all cards with UL installed)
            if (!_settingsViewModel.GlobalSkipUlUpdates)
            {
            try
            {
                // Per game: v4 games against the latest release, games staying on v3 against the last v3 release
                var ulOutdated = await CheckUlUpdateAsync(cards).ConfigureAwait(false);
                _crashReporter.Log($"[MainViewModel.CheckForUpdatesAsync] UL update result: {(ulOutdated == null ? "check failed" : ulOutdated.Count + " game(s)")}, cards with UL installed: {cards.Count(c => c.UlStatus == GameStatus.Installed)}");
                if (ulOutdated != null)
                {
                    var outdated = new HashSet<GameCardViewModel>(ulOutdated);
                    DispatcherQueue?.TryEnqueue(() =>
                    {
                        foreach (var card in cards.Where(c => !IsUlPinned(c)))
                        {
                            if (outdated.Contains(card) && card.UlStatus == GameStatus.Installed)
                                card.UlStatus = GameStatus.UpdateAvailable;
                            // e.g. the game's v3 / v4 choice changed since the last check
                            else if (!outdated.Contains(card) && card.UlStatus == GameStatus.UpdateAvailable)
                                card.UlStatus = GameStatus.Installed;
                        }

                        HasUpdatesAvailable = AnyUpdateAvailable;
                        OnPropertyChanged(nameof(AnyUpdateAvailable));
                        OnPropertyChanged(nameof(UpdateAllBtnBackground));
                        OnPropertyChanged(nameof(UpdateAllBtnForeground));
                        OnPropertyChanged(nameof(UpdateAllBtnBorder));
                    });
                }
            }
            catch (Exception ex)
            {
                _crashReporter.Log($"[MainViewModel.CheckForUpdatesAsync] UL update check failed — {ex.Message}");
            }
            }
        }

        async Task CheckDcAsync()
        {
            // Check Display Commander for updates (single global check, applies to all cards with DC installed)
            if (!_settingsViewModel.GlobalSkipDcUpdates)
            {
            try
            {
                var dcUpdateAvailable = await CheckDcUpdateAsync(cards).ConfigureAwait(false);
                _crashReporter.Log($"[MainViewModel.CheckForUpdatesAsync] DC update result: {dcUpdateAvailable}, cards with DC installed: {cards.Count(c => c.DcStatus == GameStatus.Installed)}");
                if (dcUpdateAvailable)
                {
                    DispatcherQueue?.TryEnqueue(() =>
                    {
                        foreach (var card in cards.Where(c => c.DcStatus == GameStatus.Installed))
                            card.DcStatus = GameStatus.UpdateAvailable;

                        HasUpdatesAvailable = AnyUpdateAvailable;
                        OnPropertyChanged(nameof(AnyUpdateAvailable));
                        OnPropertyChanged(nameof(UpdateAllBtnBackground));
                        OnPropertyChanged(nameof(UpdateAllBtnForeground));
                        OnPropertyChanged(nameof(UpdateAllBtnBorder));
                    });
                }
            }
            catch (Exception ex)
            {
                _crashReporter.Log($"[MainViewModel.CheckForUpdatesAsync] DC update check failed — {ex.Message}");
            }
            }
        }

        async Task CheckOptiScalerAsync()
        {
            // Check OptiScaler for updates (single global check, applies to all cards with OS installed)
            if (!_settingsViewModel.GlobalSkipOsUpdates)
            {
            try
            {
                // Run all applicable OptiScaler channel/fork update checks concurrently
                var osCheckTasks = new List<Task>
                {
                    Task.Run(async () =>
                    {
                        await _optiScalerService.CheckForUpdateAsync().ConfigureAwait(false);
                        _crashReporter.Log($"[MainViewModel.CheckForUpdatesAsync] OS stable update result: {_optiScalerService.HasUpdate}, cards with OS installed: {cards.Count(c => c.OsStatus == GameStatus.Installed)}");
                    })
                };

                bool anyNightly = cards.Any(c => c.OsStatus == GameStatus.Installed && GetOsVariant(c.GameName, c.Source ?? "") == "Nightly");
                if (anyNightly)
                {
                    osCheckTasks.Add(Task.Run(async () =>
                    {
                        await _optiScalerService.CheckForNightlyUpdateAsync().ConfigureAwait(false);
                        _ = _optiScalerService.FetchAvailableNightlyBuildsAsync();
                        _crashReporter.Log($"[MainViewModel.CheckForUpdatesAsync] OS nightly update result: {_optiScalerService.HasUpdateNightly}");
                    }));
                }

                bool anyDlssNr = cards.Any(c => c.OsStatus == GameStatus.Installed && GetOsVariant(c.GameName, c.Source ?? "") == "DlssNr");
                if (anyDlssNr)
                {
                    osCheckTasks.Add(Task.Run(async () =>
                    {
                        await _optiScalerService.CheckForDlssNrUpdateAsync().ConfigureAwait(false);
                        _crashReporter.Log($"[MainViewModel.CheckForUpdatesAsync] OS DLSS NR update result: {_optiScalerService.HasUpdateDlssNr}");
                    }));
                }

                bool anyF5 = cards.Any(c => c.OsStatus == GameStatus.Installed && GetOsVariant(c.GameName, c.Source ?? "") == "F5");
                if (anyF5)
                {
                    osCheckTasks.Add(Task.Run(async () =>
                    {
                        await _optiScalerService.CheckForF5UpdateAsync().ConfigureAwait(false);
                        _crashReporter.Log($"[MainViewModel.CheckForUpdatesAsync] OS F5 DLSSNR update result: {_optiScalerService.HasUpdateF5}");
                    }));
                }

                foreach (var forkVariant in cards.Where(c => c.OsStatus == GameStatus.Installed)
                             .Select(c => GetOsVariant(c.GameName, c.Source ?? "")).Where(OsVariants.IsFork).Distinct().ToList())
                {
                    var capturedFork = forkVariant;
                    osCheckTasks.Add(Task.Run(async () =>
                    {
                        var forkUpdate = await OsForkService.CheckForUpdateAsync(capturedFork).ConfigureAwait(false);
                        _crashReporter.Log($"[MainViewModel.CheckForUpdatesAsync] OS fork {capturedFork} update result: {forkUpdate}");
                    }));
                }

                await Task.WhenAll(osCheckTasks).ConfigureAwait(false);

                DispatcherQueue?.TryEnqueue(() =>
                {
                    foreach (var card in cards.Where(c => c.OsStatus == GameStatus.Installed))
                    {
                        var osVariant = GetOsVariant(card.GameName, card.Source ?? "");
                        bool osHasUpdate = osVariant switch {
                            "Nightly" => _optiScalerService.HasUpdateNightly,
                            "DlssNr"  => _optiScalerService.HasUpdateDlssNr,
                            "F5"      => _optiScalerService.HasUpdateF5,
                            _ when OsVariants.IsCustom(osVariant) => false, // custom builds are never updated
                            _ when OsVariants.IsFork(osVariant)   => OsForkService.HasUpdate(osVariant),
                            _         => _optiScalerService.HasUpdate
                        };
                        // A game pinned to a release stays on it
                        if (osHasUpdate && GetOsPinnedRelease(card.GameName, card.Source ?? "") != null) osHasUpdate = false;
                        if (osHasUpdate) card.OsStatus = GameStatus.UpdateAvailable;
                    }

                    HasUpdatesAvailable = AnyUpdateAvailable;
                    OnPropertyChanged(nameof(AnyUpdateAvailable));
                    OnPropertyChanged(nameof(UpdateAllBtnBackground));
                    OnPropertyChanged(nameof(UpdateAllBtnForeground));
                    OnPropertyChanged(nameof(UpdateAllBtnBorder));
                });

                // Check OptiPatcher update and auto-deploy if newer version available
                try
                {
                    bool optiPatcherHasUpdate = await _optiScalerService.CheckOptiPatcherUpdateAsync().ConfigureAwait(false);
                    if (optiPatcherHasUpdate)
                    {
                        _crashReporter.Log("[MainViewModel.CheckForUpdatesAsync] OptiPatcher update available — downloading and auto-deploying");
                        await _optiScalerService.EnsureOptiPatcherStagingAsync().ConfigureAwait(false);
                    }
                    else
                    {
                        // No new build: still bring games whose copy is out of date (game was running last time)
                        _optiScalerService.SyncOptiPatcherToGames();
                    }
                }
                catch (Exception ex)
                {
                    _crashReporter.Log($"[MainViewModel.CheckForUpdatesAsync] OptiPatcher update check failed — {ex.Message}");
                }
            }
            catch (Exception ex)
            {
                _crashReporter.Log($"[MainViewModel.CheckForUpdatesAsync] OS update check failed — {ex.Message}");
            }
            }
        }

        // DLSS Enabler, RTX Encore, DLSS5 add-ons: these can copy an update into game folders, so one at a time.
        // As before, they are skipped together with the OptiScaler checks (Update inclusion).
        async Task CheckGameFolderComponentsAsync()
        {
            // Check DLSS Enabler update and auto-deploy if newer version available
            try
            {
                var dlssEnablerService = App.Services.GetRequiredService<DlssEnablerService>();
                bool deHasUpdate = await dlssEnablerService.CheckForUpdateAsync().ConfigureAwait(false);
                if (deHasUpdate)
                {
                    await dlssEnablerService.EnsureStagingAsync().ConfigureAwait(false);
                    dlssEnablerService.AutoUpdateStandaloneInstalls(_allCards, this);
                }
            }
            catch (Exception ex)
            {
                _crashReporter.Log($"[MainViewModel.CheckForUpdatesAsync] DLSS Enabler check failed — {ex.Message}");
            }

            // Check RTX Encore update and auto-deploy to installed games
            try
            {
                var rtxEncoreSvc = App.Services.GetRequiredService<RtxEncoreService>();
                var rtxOldVersion = rtxEncoreSvc.StagedVersion;
                await rtxEncoreSvc.CheckForUpdateAsync().ConfigureAwait(false);
                if (rtxEncoreSvc.HasUpdate)
                {
                    await rtxEncoreSvc.EnsureStagingAsync().ConfigureAwait(false);
                    if (rtxEncoreSvc.IsStagingReady)
                    {
                        App.Services.GetRequiredService<IUpdateLogService>().Record(new Models.UpdateLogEntry
                        {
                            Timestamp     = DateTime.UtcNow,
                            Category      = "Component",
                            ComponentName = "RTX Encore",
                            OldVersion    = rtxOldVersion,
                            NewVersion    = rtxEncoreSvc.StagedVersion ?? "",
                        });
                        foreach (var c in cards.Where(c => !c.IsHidden && !string.IsNullOrEmpty(c.InstallPath))) // hidden games are left alone
                        {
                            var installedAs = GetRtxEncoreInstalledAs(c.GameName, c.Source ?? "");
                            if (!string.IsNullOrEmpty(installedAs) && rtxEncoreSvc.IsInstalledIn(c.InstallPath!, installedAs))
                                await rtxEncoreSvc.InstallAsync(c.InstallPath!, installedAs, installedAs).ConfigureAwait(false);
                        }
                    }
                }
                _crashReporter.Log($"[MainViewModel.CheckForUpdatesAsync] RTX Encore: cached={rtxOldVersion}, remote={rtxEncoreSvc.LatestVersion}, hasUpdate={rtxEncoreSvc.HasUpdate}");
            }
            catch (Exception ex)
            {
                _crashReporter.Log($"[MainViewModel.CheckForUpdatesAsync] RTX Encore check failed — {ex.Message}");
            }

            // Check RenoDX DLSS5 addon update and auto-deploy if newer version available
            try
            {
                var rdx5Service = App.Services.GetRequiredService<Renodx5AddonService>();
                bool rdx5HasUpdate = await rdx5Service.CheckForUpdateAsync().ConfigureAwait(false);
                if (rdx5HasUpdate)
                    await rdx5Service.EnsureStagingAsync().ConfigureAwait(false);
                // Also refresh the available versions cache (used by the NR section addon version picker)
                await rdx5Service.FetchAndCacheAvailableVersionsAsync().ConfigureAwait(false);
                await rdx5Service.UpdateFoveatedGamesAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _crashReporter.Log($"[MainViewModel.CheckForUpdatesAsync] RenoDX DLSS5 addon check failed — {ex.Message}");
            }

            // Check DLSS Tool (ShortFuse) SF variant update
            try
            {
                var rdx5Service = App.Services.GetRequiredService<Renodx5AddonService>();
                bool sfHasUpdate = await rdx5Service.CheckForSfUpdateAsync().ConfigureAwait(false);
                if (sfHasUpdate)
                    await rdx5Service.EnsureSfStagingAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _crashReporter.Log($"[MainViewModel.CheckForUpdatesAsync] DLSS Tool SF check failed — {ex.Message}");
            }
        }

        async Task CheckDxvkAsync()
        {
            // Check DXVK for updates — check each variant that's actually in use
            try
            {
                var dxvkCards = cards.Where(c => c.DxvkStatus == GameStatus.Installed).ToList();
                var variantsInUse = dxvkCards
                    .Select(c => ResolveDxvkVariant(c.GameName, c.Source ?? ""))
                    .Distinct()
                    .ToList();

                _crashReporter.Log($"[MainViewModel.CheckForUpdatesAsync] DXVK variants in use: [{string.Join(", ", variantsInUse)}], cards with DXVK installed: {dxvkCards.Count}");

                foreach (var variant in variantsInUse)
                {
                    // Temporarily switch the service variant to check this one
                    var savedVariant = _dxvkService.SelectedVariant;
                    _dxvkService.SelectedVariant = variant;
                    await _dxvkService.CheckForUpdateAsync().ConfigureAwait(false);
                    var hasUpdate = _dxvkService.HasUpdate;
                    _dxvkService.SelectedVariant = savedVariant;

                    _crashReporter.Log($"[MainViewModel.CheckForUpdatesAsync] DXVK {variant} update result: {hasUpdate}");

                    if (hasUpdate)
                    {
                        var capturedVariant = variant;
                        DispatcherQueue?.TryEnqueue(() =>
                        {
                            int flagged = 0;
                            foreach (var card in dxvkCards)
                            {
                                var resolvedVariant = ResolveDxvkVariant(card.GameName, card.Source ?? "");
                                if (resolvedVariant == capturedVariant)
                                {
                                    card.DxvkStatus = GameStatus.UpdateAvailable;
                                    flagged++;
                                }
                            }
                            _crashReporter.Log($"[MainViewModel.CheckForUpdatesAsync] DXVK {capturedVariant}: flagged {flagged} card(s) as UpdateAvailable");

                            HasUpdatesAvailable = AnyUpdateAvailable;
                            OnPropertyChanged(nameof(AnyUpdateAvailable));
                            OnPropertyChanged(nameof(UpdateAllBtnBackground));
                            OnPropertyChanged(nameof(UpdateAllBtnForeground));
                            OnPropertyChanged(nameof(UpdateAllBtnBorder));
                        });
                    }
                }
            }
            catch (Exception ex)
            {
                _crashReporter.Log($"[MainViewModel.CheckForUpdatesAsync] DXVK update check failed — {ex.Message}");
            }
        }

        async Task CheckNexusAsync()
        {
            // ── Nexus Mods update check (external-only games with Nexus URLs) ─────────
            if (nexusEnabled)
            try
            {
                // For external-only games, the Nexus URL is in ExternalUrl (set by manifest forceExternalOnly).
                // For wiki-matched games with both Snapshot+Nexus, it's in NexusUrl (from GameMod).
                var nexusModsToCheck = cards
                    .Where(c => !c.ExcludeFromUpdateAllRenoDx
                        && (c.Status == GameStatus.Installed || c.Status == GameStatus.Available || c.Status == GameStatus.NotInstalled))
                    .Select(c =>
                    {
                        // Resolve the Nexus URL: ExternalUrl for external-only, NexusUrl for wiki-matched
                        string? nexusUrl = null;
                        if (c.IsExternalOnly && !string.IsNullOrEmpty(c.ExternalUrl)
                            && c.ExternalUrl.Contains("nexusmods.com", StringComparison.OrdinalIgnoreCase))
                            nexusUrl = c.ExternalUrl;
                        else if (!string.IsNullOrEmpty(c.NexusUrl))
                            nexusUrl = c.NexusUrl;
                        return (c.GameName, NexusUrl: nexusUrl, c.RdxInstalledVersion);
                    })
                    .Where(x => !string.IsNullOrEmpty(x.NexusUrl))
                    .Select(x => (x.GameName, x.NexusUrl!, x.RdxInstalledVersion))
                    .ToList();

                if (nexusModsToCheck.Count > 0)
                {
                    var nexusUpdated = await _nexusUpdateService.CheckForUpdatesAsync(nexusModsToCheck).ConfigureAwait(false);
                    if (nexusUpdated.Count > 0)
                    {
                        DispatcherQueue?.TryEnqueue(() =>
                        {
                            foreach (var card in cards.Where(c => nexusUpdated.Contains(c.GameName)))
                            {
                                if (card.Status == GameStatus.Installed)
                                    card.Status = GameStatus.UpdateAvailable;
                            }
                            // Nexus updates do NOT contribute to Update All button
                        });
                    }
                }
            }
            catch (Exception ex)
            {
                _crashReporter.Log($"[MainViewModel.CheckForUpdatesAsync] Nexus update check failed — {ex.Message}");
            }

            // ── Nexus Mods update check for Luma mods ──
            if (nexusEnabled) await CheckLumaNexusUpdatesAsync(cards).ConfigureAwait(false);
        }

        async Task CheckEmulatorAsync()
        {
            try
            {
                var emuCards = cards.Where(c => c.IsEmulator && c.Status == GameStatus.Installed && c.EmulatorAddonNames?.Count > 0).ToList();
                _crashReporter.Log($"[CheckForUpdatesAsync] Emulator update check: {emuCards.Count} card(s) eligible (total emulators={cards.Count(c => c.IsEmulator)}, installed={cards.Count(c => c.IsEmulator && c.Status == GameStatus.Installed)}, hasAddons={cards.Count(c => c.IsEmulator && c.EmulatorAddonNames?.Count > 0)})");
                foreach (var emuCard in emuCards)
                {
                    var deployPath = ModInstallService.GetAddonDeployPath(emuCard.InstallPath);
                    bool anyUpdate = false;

                    // Check missing files first (cheap local disk check), then run HEAD requests concurrently
                    var remoteChecks = new List<(string WikiName, string AddonUrl, long LocalSize)>();
                    foreach (var wikiName in emuCard.EmulatorAddonNames!)
                    {
                        var (addonUrl, fileName) = ResolveEmulatorAddon(wikiName);
                        if (addonUrl == null || fileName == null) { _crashReporter.Log($"[CheckForUpdatesAsync] Emulator addon '{wikiName}' — no manifest URL or wiki SnapshotUrl"); continue; }

                        var localFile = Path.Combine(deployPath, fileName);
                        if (!File.Exists(localFile)) { _crashReporter.Log($"[CheckForUpdatesAsync] Emulator addon '{wikiName}' — file missing: {fileName}"); anyUpdate = true; break; }
                        remoteChecks.Add((wikiName, addonUrl, new FileInfo(localFile).Length));
                    }

                    if (!anyUpdate && remoteChecks.Count > 0)
                    {
                        using var emuGate = new SemaphoreSlim(6, 6);
                        var headResults = await Task.WhenAll(remoteChecks.Select(async item =>
                        {
                            await emuGate.WaitAsync().ConfigureAwait(false);
                            try
                            {
                                using var req = new HttpRequestMessage(HttpMethod.Head, item.AddonUrl);
                                using var headResp = await _http.SendAsync(req).ConfigureAwait(false);
                                if (headResp.IsSuccessStatusCode && headResp.Content.Headers.ContentLength.HasValue
                                    && headResp.Content.Headers.ContentLength.Value != item.LocalSize)
                                {
                                    _crashReporter.Log($"[CheckForUpdatesAsync] Emulator addon '{item.WikiName}' — size mismatch: local={item.LocalSize}, remote={headResp.Content.Headers.ContentLength.Value}");
                                    return true;
                                }
                            }
                            catch { /* Skip on error — don't flag as update */ }
                            finally { emuGate.Release(); }
                            return false;
                        })).ConfigureAwait(false);
                        anyUpdate = headResults.Any(r => r);
                    }

                    if (anyUpdate)
                    {
                        _crashReporter.Log($"[CheckForUpdatesAsync] Emulator '{emuCard.GameName}' has updates available");
                        DispatcherQueue?.TryEnqueue(() =>
                        {
                            emuCard.Status = GameStatus.UpdateAvailable;
                            HasUpdatesAvailable = AnyUpdateAvailable;
                            OnPropertyChanged(nameof(AnyUpdateAvailable));
                            OnPropertyChanged(nameof(UpdateAllBtnBackground));
                            OnPropertyChanged(nameof(UpdateAllBtnForeground));
                            OnPropertyChanged(nameof(UpdateAllBtnBorder));
                        });
                    }
                    else
                    {
                        _crashReporter.Log($"[CheckForUpdatesAsync] Emulator '{emuCard.GameName}' is up to date");
                    }
                }
            }
            catch (Exception ex)
            {
                _crashReporter.Log($"[MainViewModel.CheckForUpdatesAsync] Emulator update check failed — {ex.Message}");
            }
        }

        async Task CheckDofFixAsync()
        {
            // ── DOF Fix update check ──────────────────────────────────────────────
            try
            {
                await _dofFixService.CheckForUpdateAsync().ConfigureAwait(false);
                if (_dofFixService.HasUpdate)
                {
                    DispatcherQueue?.TryEnqueue(() =>
                    {
                        foreach (var card in cards.Where(c => c.IsDofFixEligible && c.DofFixStatus == GameStatus.Installed))
                            card.DofFixStatus = GameStatus.UpdateAvailable;

                        HasUpdatesAvailable = AnyUpdateAvailable;
                        OnPropertyChanged(nameof(AnyUpdateAvailable));
                        OnPropertyChanged(nameof(UpdateAllBtnBackground));
                        OnPropertyChanged(nameof(UpdateAllBtnForeground));
                        OnPropertyChanged(nameof(UpdateAllBtnBorder));
                    });
                }
            }
            catch (Exception ex)
            {
                _crashReporter.Log($"[MainViewModel.CheckForUpdatesAsync] DOF Fix update check failed — {ex.Message}");
            }
        }

        await Task.WhenAll(
            CheckUlAsync(),
            CheckDcAsync(),
            CheckOptiScalerAsync(),
            _settingsViewModel.GlobalSkipOsUpdates ? Task.CompletedTask : CheckGameFolderComponentsAsync(),
            CheckDxvkAsync(),
            CheckNexusAsync(),
            CheckEmulatorAsync(),
            CheckDofFixAsync()).ConfigureAwait(false);

        // Record successful check time
        _settingsViewModel.LastUpdateCheckUtc = DateTime.UtcNow.ToString("o");
        SaveSettingsPublic();
        SaveLibrary();
        _crashReporter.Log("[MainViewModel.CheckForUpdatesAsync] Update check complete — cooldown timestamp saved");
    }

    /// <summary>Baseline key for Luma mods checked by Nexus date, kept apart from RenoDX Nexus baselines (keyed by game name).</summary>
    internal static string LumaNexusKey(string gameName) => "Luma|" + gameName;

    /// <summary>
    /// Nexus update check for Luma mods.
    /// Nexus Premium installs compare the installed Nexus file ID (keyed by game name).
    /// Other mods the wiki lists as Nexus-only compare the mod's Nexus "updated" date with a baseline
    /// taken when first seen; a new install (new InstalledAt) resets the baseline.
    /// </summary>
    private async Task CheckLumaNexusUpdatesAsync(IReadOnlyList<GameCardViewModel> cards)
    {
        try
        {
            var installed = cards
                .Where(c => c.LumaStatus is GameStatus.Installed or GameStatus.UpdateAvailable
                         && !c.IsHidden
                         && c.LumaNexusUrl != null
                         && c.LumaRecord != null)
                .ToList();

            var premium = installed
                .Where(c => c.LumaRecord!.NexusFileId != null && c.LumaStatus == GameStatus.Installed)
                .Select(c => (c.GameName, c.LumaNexusUrl!, (string?)c.LumaRecord!.NexusFileId!.Value.ToString()));
            var nexusOnly = installed
                .Where(c => c.LumaRecord!.NexusFileId == null && c.LumaMod?.DownloadUrl == null)
                .Select(c => (LumaNexusKey(c.GameName), c.LumaNexusUrl!, (string?)c.LumaRecord!.InstalledAt.ToString("o")));
            var toCheck = premium.Concat(nexusOnly).ToList();
            if (toCheck.Count == 0) return;

            _crashReporter.Log($"[MainViewModel.CheckLumaNexusUpdatesAsync] Checking {toCheck.Count} Luma Nexus mod(s) for updates");
            var updated = await _nexusUpdateService.CheckForUpdatesAsync(toCheck).ConfigureAwait(false);
            if (updated.Count == 0) return;

            DispatcherQueue?.TryEnqueue(() =>
            {
                foreach (var card in installed.Where(c => updated.Contains(c.GameName) || updated.Contains(LumaNexusKey(c.GameName))))
                {
                    if (card.LumaStatus == GameStatus.Installed)
                        card.LumaStatus = GameStatus.UpdateAvailable;
                }
                NotifyUpdateButtonChanged();
            });
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[MainViewModel.CheckLumaNexusUpdatesAsync] Luma Nexus update check failed — {ex.Message}");
        }
    }
}
