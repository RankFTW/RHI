// MainViewModel.Update.cs -- Update-all commands, update checking, UL caching, and version management.

using Microsoft.Extensions.DependencyInjection;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.ViewModels;

public partial class MainViewModel
{
    private System.Threading.Timer? _updateCheckTimer;
    private System.Threading.Timer? _heartbeatTimer;
    private volatile string _lastUiAction = "none";
    private readonly object _backgroundTimerLock = new();
    private volatile bool _backgroundStopped;
    private readonly CancellationTokenSource _backgroundLifetime = new();

    /// <summary>Native thread ID of the UI thread — captured once at startup for CPU sampling.</summary>
    internal uint UiThreadNativeId { get; set; }

    /// <summary>HWND of the main window — captured once at startup for pump-responsiveness probe.</summary>
    internal IntPtr MainWindowHwnd { get; set; }

    /// <summary>WindowStateManager — used to read LastResumeUtcTicks for sleep-resume grace period.</summary>
    internal WindowStateManager? WindowStateManagerRef { get; set; }

    /// <summary>Prevents more than one stack capture per freeze event.</summary>
    private int _freezeStackCaptured; // 0 = not captured, 1 = captured; Interlocked

    /// <summary>Timestamp of the last DispatcherQueueTimer tick — for true freeze onset detection.</summary>
    private long _dispatcherTimerLastTickUtc; // DateTime.UtcNow.Ticks — read/write via Interlocked

    /// <summary>Held in a field to prevent GC collection — DispatcherQueueTimer is a COM object.</summary>
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _freezeDiagTimer;

    private System.Threading.Timer? _resourceLogTimer;

    /// <summary>
    /// Consecutive High-probe failures needed before freeze diagnostics fire.
    /// Reset to 0 on any successful probe. Interlocked.
    /// </summary>
    private int _consecutiveProbeFailures;

    /// <summary>Logs process resource counters — private bytes, GC heap, handles, GDI/USER objects, system memory.</summary>
    private static void LogResourceCounters(string context)
    {
        try
        {
            using var proc = System.Diagnostics.Process.GetCurrentProcess();
            proc.Refresh();
            long privateBytes  = proc.PrivateMemorySize64;
            long workingSet    = proc.WorkingSet64;
            long gcHeap        = GC.GetTotalMemory(false);
            int  handleCount   = proc.HandleCount;
            int  threadCount   = proc.Threads.Count;

            // GDI and USER objects — diagnostic for WinUI dispatcher failure from resource exhaustion
            var hProc = proc.Handle;
            uint gdiObj  = NativeInterop.GetGuiResources(hProc, NativeInterop.GR_GDIOBJECTS);
            uint userObj = NativeInterop.GetGuiResources(hProc, NativeInterop.GR_USEROBJECTS);

            // System memory
            var mem = new NativeInterop.MEMORYSTATUSEX { dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NativeInterop.MEMORYSTATUSEX>() };
            NativeInterop.GlobalMemoryStatusEx(ref mem);
            long availPhysMB   = (long)(mem.ullAvailPhys   / 1024 / 1024);
            long availPageMB   = (long)(mem.ullAvailPageFile / 1024 / 1024);
            uint memLoadPct    = mem.dwMemoryLoad;

            // OS build + GPU driver (at-freeze only, too slow for periodic)
            string osBuild = "", gpuDriver = "";
            if (context == "at-freeze")
            {
                osBuild = App.GetWindowsBuildNumber();
                try
                {
                    var gd = proc.Modules.Cast<System.Diagnostics.ProcessModule>()
                        .FirstOrDefault(m => m.ModuleName?.StartsWith("nvwgf2", StringComparison.OrdinalIgnoreCase) == true
                                          || m.ModuleName?.StartsWith("atig", StringComparison.OrdinalIgnoreCase) == true
                                          || m.ModuleName?.StartsWith("atio", StringComparison.OrdinalIgnoreCase) == true);
                    if (gd?.FileName != null)
                    {
                        var fi = System.Diagnostics.FileVersionInfo.GetVersionInfo(gd.FileName);
                        gpuDriver = $" | GPU driver: {gd.ModuleName} v{fi.FileVersion}";
                    }
                }
                catch (Exception) { /* at-freeze diagnostic only; driver version is optional */ }
            }

            CrashReporter.LogSync(
                $"[Resources] {context} | " +
                $"Private={privateBytes/1024/1024}MB WS={workingSet/1024/1024}MB GC={gcHeap/1024/1024}MB | " +
                $"Handles={handleCount} Threads={threadCount} GDI={gdiObj} USER={userObj} | " +
                $"SysAvailPhys={availPhysMB}MB AvailPage={availPageMB}MB MemLoad={memLoadPct}%" +
                (osBuild.Length > 0 ? $" | OS={osBuild}{gpuDriver}" : ""));
        }
        catch (Exception ex)
        {
            CrashReporter.LogSync($"[Resources] {context} — failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    internal void StopBackgroundWork()
    {
        Microsoft.UI.Dispatching.DispatcherQueueTimer? freezeTimer;
        lock (_backgroundTimerLock)
        {
            _backgroundStopped = true;
            _heartbeatTimer?.Dispose();
            _heartbeatTimer = null;
            _updateCheckTimer?.Dispose();
            _updateCheckTimer = null;
            _resourceLogTimer?.Dispose();
            _resourceLogTimer = null;
            freezeTimer = _freezeDiagTimer;
            _freezeDiagTimer = null;
        }
        if (freezeTimer != null)
            DispatcherQueue?.TryEnqueue(() => { try { freezeTimer.Stop(); } catch { } });
        _backgroundLifetime.Cancel();
        PeriodicAppUpdateCheck = null;
        _autoUpdateService.Stop();
    }

    /// <summary>Tracks the last action dispatched to the UI thread for freeze diagnostics.</summary>
    internal void SetLastUiAction(string action)
    {
        _lastUiAction = action;
        var entry = $"[{DateTime.Now:HH:mm:ss.fff}] [UIAction] {action}";
        _crashReporter.Log($"[UIAction] {action}");
        CrashReporter.RecordUiAction(entry); // dedicated ring buffer, never contaminated by diagnostic output
        // Also record as a callback-start in the enqueue ring so it appears in the dispatcher timeline
        var callerThread = System.Threading.Thread.CurrentThread;
        CrashReporter.RecordEnqueueAction($"[{DateTime.Now:HH:mm:ss.fff}] [Callback:Start] N UI({callerThread.ManagedThreadId}) {action}");
    }

    /// <summary>
    /// Starts a repeating 4-hour timer that re-runs all update checks.
    /// Called after the initial background scan completes.
    /// </summary>
    internal void StartPeriodicUpdateCheckTimer()
    {
        lock (_backgroundTimerLock)
        {
            if (_backgroundStopped || _updateCheckTimer != null) return;
            var now = DateTime.UtcNow;
            DateTime? lastCheck = DateTime.TryParse(_settingsViewModel.LastUpdateCheckUtc,
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.RoundtripKind, out var parsed)
                ? parsed.ToUniversalTime() : null;
            bool minimal = _settingsViewModel.BackgroundUpdateChecks == "Minimal";
            var firstDelay = ComputeFirstPeriodicCheckDelay(lastCheck, now, minimal);
            _updateCheckTimer = CreatePeriodicUpdateCheckTimer(firstDelay);
            SetNextUpdateCheck(now + firstDelay);
            _crashReporter.Log($"[MainViewModel] Periodic update check timer started (first in {firstDelay.TotalMinutes:F0}m, then every {PeriodicUpdateCheckInterval.TotalHours:0}h)");
        }
    }

    /// <summary>Shortest wait before the first periodic check, so a just-opened RHI doesn't re-check straight away.</summary>
    internal static readonly TimeSpan MinFirstPeriodicCheckDelay = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Delay before the first periodic check: "last full check + interval", so a full check happens at least
    /// once per interval across restarts (the launch check skips when the last one was more recent).
    /// Minimal mode, or no/future last check: a full interval (Minimal never moves the last check).
    /// </summary>
    internal static TimeSpan ComputeFirstPeriodicCheckDelay(DateTime? lastCheckUtc, DateTime nowUtc, bool minimalMode, TimeSpan? intervalOverride = null)
    {
        var interval = intervalOverride ?? PeriodicUpdateCheckInterval;
        if (minimalMode || lastCheckUtc == null || lastCheckUtc.Value > nowUtc) return interval;
        var due = lastCheckUtc.Value + interval - nowUtc;
        if (due < MinFirstPeriodicCheckDelay) return MinFirstPeriodicCheckDelay;
        return due > interval ? interval : due;
    }

    /// <summary>
    /// How often the periodic background check runs while RHI is open: every hour with a GitHub token,
    /// every 4 hours without (a full check uses most of the 60 requests an hour GitHub allows without one).
    /// </summary>
    internal static TimeSpan PeriodicUpdateCheckInterval => GitHubTokenHandler.HasToken ? TimeSpan.FromHours(1) : TimeSpan.FromHours(4);

    /// <summary>UTC ticks of the next periodic check; 0 = timer not started yet (startup scan still running).</summary>
    private long _nextUpdateCheckTicks;

    /// <summary>
    /// When the periodic background check fires next, or null before the timer has started
    /// (startup scan still running) or after background work has stopped. Safe to read from any thread.
    /// </summary>
    public DateTime? NextUpdateCheckUtc
    {
        get
        {
            if (_backgroundStopped) return null;
            var ticks = System.Threading.Interlocked.Read(ref _nextUpdateCheckTicks);
            return ticks == 0 ? null : new DateTime(ticks, DateTimeKind.Utc);
        }
    }

    private void SetNextUpdateCheck(DateTime utc)
        => System.Threading.Interlocked.Exchange(ref _nextUpdateCheckTicks, utc.Ticks);

    /// <summary>
    /// Restarts the periodic countdown after a user-initiated "Check for updates", so the next
    /// background check is a full interval away. Re-arms the existing timer (never creates a
    /// second one, never fires immediately). No-op before the timer has started or after shutdown.
    /// </summary>
    internal void RestartPeriodicUpdateCheckTimer()
    {
        lock (_backgroundTimerLock)
        {
            if (_backgroundStopped || _updateCheckTimer == null) return;
            try
            {
                var interval = PeriodicUpdateCheckInterval;
                _updateCheckTimer.Change(interval, interval);
                SetNextUpdateCheck(DateTime.UtcNow + interval);
                _crashReporter.Log($"[MainViewModel.RestartPeriodicUpdateCheckTimer] Periodic update check countdown restarted ({interval.TotalHours:0}h)");
            }
            catch (ObjectDisposedException ex)
            {
                _crashReporter.Log($"[MainViewModel.RestartPeriodicUpdateCheckTimer] Timer already disposed — {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Runs the periodic update pass now (every component's check, staging and game updates) and keeps the
    /// usual interval after it. Used by Component Updates' Roll back (PulledReleases). No-op before the timer starts.
    /// </summary>
    internal void RunPeriodicUpdateCheckNow(string reason)
    {
        lock (_backgroundTimerLock)
        {
            if (_backgroundStopped || _updateCheckTimer == null)
            {
                _crashReporter.Log($"[MainViewModel.RunPeriodicUpdateCheckNow] {reason}: timer not running — the next check picks it up");
                return;
            }
            try
            {
                _updateCheckTimer.Change(TimeSpan.Zero, PeriodicUpdateCheckInterval);
                _crashReporter.Log($"[MainViewModel.RunPeriodicUpdateCheckNow] {reason}: update pass started");
            }
            catch (ObjectDisposedException ex)
            {
                _crashReporter.Log($"[MainViewModel.RunPeriodicUpdateCheckNow] Timer already disposed — {ex.Message}");
            }
        }
    }

    private void OnPulledReleaseRollBack(PulledRelease p) => RunPeriodicUpdateCheckNow($"Roll back {p.Component} to {p.Latest}");

    /// <summary>1 while a periodic check runs; a tick that finds the last one still going is skipped.</summary>
    private int _periodicCheckRunning;

    /// <summary>1 when a periodic/background update check was deferred because a game launched through RHI is running.</summary>
    private int _periodicUpdateDeferred;

    private TimeSpan _periodicCheckInterval;

    /// <summary>Runs a deferred periodic update check if one was held back while a game was running.</summary>
    internal void TriggerDeferredPeriodicCheckIfPending(string reason)
    {
        if (_backgroundStopped) return;
        if (Interlocked.Exchange(ref _periodicUpdateDeferred, 0) != 1) return;
        _crashReporter.Log($"[MainViewModel] Running deferred update check ({reason})");
        _ = Task.Run(async () =>
        {
            if (_backgroundStopped) return;
            if (Interlocked.Exchange(ref _periodicCheckRunning, 1) == 1)
            {
                _crashReporter.Log("[MainViewModel] Deferred update check skipped — a check is already running");
                return;
            }
            try { await RunPeriodicCheckCoreAsync(resetTimer: true); }
            finally { Interlocked.Exchange(ref _periodicCheckRunning, 0); }
        });
    }

    private System.Threading.Timer CreatePeriodicUpdateCheckTimer(TimeSpan firstDelay)
    {
        _periodicCheckInterval = PeriodicUpdateCheckInterval;
        return new System.Threading.Timer(async _ =>
        {
            if (_backgroundStopped) return;
            // The previous run is still going (slow connection): skip this one rather than run two side by side
            if (Interlocked.Exchange(ref _periodicCheckRunning, 1) == 1)
            {
                _crashReporter.Log("[MainViewModel] Periodic update check skipped — the previous one is still running");
                return;
            }
            try { await RunPeriodicCheckCoreAsync(resetTimer: false); }
            finally { Interlocked.Exchange(ref _periodicCheckRunning, 0); }
        }, null, firstDelay, _periodicCheckInterval);
    }

    private async Task RunPeriodicCheckCoreAsync(bool resetTimer)
    {
        if ((_settingsViewModel.DeferUpdatesWhileGaming && IsAnyGameRunningFromRhi) || SafeModeService.Default.AnyActive)
        {
            Interlocked.Exchange(ref _periodicUpdateDeferred, 1);
            _crashReporter.Log("[MainViewModel] Periodic update check deferred — a game launched through RHI is running");
            return;
        }

        // Follow a token added or removed since the timer started (1h with a token, 4h without)
        var current = PeriodicUpdateCheckInterval;
        if (current != _periodicCheckInterval || resetTimer)
        {
            _periodicCheckInterval = current;
            lock (_backgroundTimerLock)
            {
                try { if (!_backgroundStopped) _updateCheckTimer?.Change(_periodicCheckInterval, _periodicCheckInterval); }
                catch (ObjectDisposedException) { return; }
            }
        }
        SetNextUpdateCheck(DateTime.UtcNow + _periodicCheckInterval);
        try
        {
            _crashReporter.Log($"[MainViewModel] Periodic update check triggered ({_periodicCheckInterval.TotalHours:0}h timer)");
                using var activity = BeginActivity(L("Refreshing mod lists..."));

                // Re-fetch manifest (picks up new game entries, overrides, etc.)
                try
                {
                    var freshManifest = await _manifestService.FetchAsync();
                    if (freshManifest != null)
                    {
                        _manifest = freshManifest;
                        AuxInstallService.GlobalManifest = _manifest;
                        ApplyManifest(_manifest);
                        OsForkService.SetDefinitions(_manifest.OsForks);
                        _ = Task.Run(() => LanguageUpdateService.SyncAsync(_http, _manifest?.Languages)); // manifest "languages": used from the next start
                        _pcgwService.CheckManifestCacheVersion(_manifest);
                        _crashReporter.Log("[MainViewModel] Periodic manifest refresh complete");
                    }
                }
                catch (Exception ex) { _crashReporter.Log($"[MainViewModel] Periodic manifest fetch failed — {ex.Message}"); }

                // Automatic backup (Settings › Backup and restore): reads cards, so it starts on the UI thread
                DispatcherQueue?.TryEnqueue(() => _ = MaybeAutoBackupAsync("periodic"));

                // NVIDIA driver check (cached 6 h, so most ticks do nothing)
                _ = RunDriverUpdateCheckAsync("periodic");

                // The list fetches below don't depend on each other or on the component refreshes further down,
                // so they run alongside them and are awaited before the update check.

                async Task RefreshWikiAsync()
                {
                    // Re-fetch wiki to detect new mods
                    try
                    {
                        var wikiResult = await _wikiService.FetchAllAsync();
                        if (wikiResult.Mods != null)
                        {
                            _allMods = wikiResult.Mods;
                            _genericNotes = wikiResult.GenericNotes ?? new();
                            _crashReporter.Log($"[MainViewModel] Periodic wiki refresh complete — {_allMods.Count} mods");

                            // Detect new wiki mods
                            var currentModNames = _allMods
                                .Where(m => m.SnapshotUrl != null || m.NexusUrl != null)
                                .Select(m => m.Name)
                                .ToList();
                            _crashReporter.Log($"[MainViewModel] Periodic wiki mods check: {currentModNames.Count} downloadable mods");
                            var newMods = _seenWikiModsService.GetNewMods(currentModNames);
                            _crashReporter.Log($"[MainViewModel] Periodic new wiki mods: {newMods.Count} (seen: {_seenWikiModsService.GetSeenMods().Count})");
                            if (newMods.Count > 0)
                            {
                                _crashReporter.Log($"[MainViewModel] Periodic new mods: {string.Join(", ", newMods.Take(10))}{(newMods.Count > 10 ? "..." : "")}");
                                DispatcherQueue?.TryEnqueue(() => NewWikiMods = newMods);
                            }
                        }
                    }
                    catch (Exception ex) { _crashReporter.Log($"[MainViewModel] Periodic wiki fetch failed — {ex.Message}"); }
                }

                async Task RefreshUltraPlusAsync()
                {
                    // Re-fetch Ultra+ mods and detect new ones
                    try
                    {
                        await _ultraPlusService.InitAsync();
                        var currentUltraPlusMods = _ultraPlusService.GetAllGameNames().ToList();
                        _crashReporter.Log($"[MainViewModel] Periodic Ultra+ mods check: {currentUltraPlusMods.Count} mods");
                        var newUltraPlusMods = _seenUltraPlusModsService.GetNewMods(currentUltraPlusMods);
                        _crashReporter.Log($"[MainViewModel] Periodic new Ultra+ mods: {newUltraPlusMods.Count} (seen: {_seenUltraPlusModsService.GetSeenMods().Count})");
                        if (newUltraPlusMods.Count > 0)
                        {
                            _crashReporter.Log($"[MainViewModel] Periodic new Ultra+ mods: {string.Join(", ", newUltraPlusMods.Take(10))}{(newUltraPlusMods.Count > 10 ? "..." : "")}");
                            DispatcherQueue?.TryEnqueue(() => NewUltraPlusMods = newUltraPlusMods);
                        }
                    }
                    catch (Exception ex) { _crashReporter.Log($"[MainViewModel] Periodic Ultra+ fetch failed — {ex.Message}"); }
                }

                async Task RefreshLumaAsync()
                {
                    // Re-fetch Luma mods and detect new ones
                    try
                    {
                        // Wiki + releases, merged as at startup (wiki alone dropped the release-only mods)
                        var lumaTask    = _lumaService.FetchCompletedModsAsync();
                        var lumaRelTask = _lumaService.FetchReleasesModsAsync();
                        var wikiLuma = await lumaTask;
                        var relLuma  = await lumaRelTask;
                        _lumaMods = LumaService.MergeLumaMods(wikiLuma, relLuma, _manifest?.LumaExtraMods);
                        var currentLumaMods = _lumaMods.Select(m => m.Name).ToList();
                        _crashReporter.Log($"[MainViewModel] Periodic Luma mods check: {currentLumaMods.Count} mods");
                        var newLumaMods = _seenLumaModsService.GetNewMods(currentLumaMods);
                        _crashReporter.Log($"[MainViewModel] Periodic new Luma mods: {newLumaMods.Count} (seen: {_seenLumaModsService.GetSeenMods().Count})");
                        if (newLumaMods.Count > 0)
                        {
                            _crashReporter.Log($"[MainViewModel] Periodic new Luma mods: {string.Join(", ", newLumaMods.Take(10))}{(newLumaMods.Count > 10 ? "..." : "")}");
                            DispatcherQueue?.TryEnqueue(() => NewLumaMods = newLumaMods);
                        }
                    }
                    catch (Exception ex) { _crashReporter.Log($"[MainViewModel] Periodic Luma fetch failed — {ex.Message}"); }
                }

                async Task RefreshDlssManifestAsync()
                {
                    try { await _dlssStreamlineService.FetchManifestAsync(); }
                    catch (Exception ex) { _crashReporter.Log($"[MainViewModel] Periodic DLSS manifest fetch failed — {ex.Message}"); }
                }

                var listsTask = Task.WhenAll(RefreshWikiAsync(), RefreshUltraPlusAsync(), RefreshLumaAsync(),
                    RefreshDlssManifestAsync(), OsPresetService.FetchManifestAsync(_http));

                // Check and re-stage Cost Scaler + RTX40MFG, auto-deploy to installed games
                try
                {
                    await _nrCostScalerService.CheckForUpdateAsync();
                    if (_nrCostScalerService.HasUpdate)
                    {
                        await _nrCostScalerService.EnsureStagingAsync();
                        if (_settingsViewModel.AutoUpdateComponents && _nrCostScalerService.IsStagingReady)
                            foreach (var c in _allCards.Where(c => !c.IsHidden && !string.IsNullOrEmpty(c.InstallPath)
                                && DlssNrCostScalerService.IsInstalled(c.InstallPath)))
                                _nrCostScalerService.Install(c.InstallPath);
                    }
                    if (_neuralSlidersService.IsStagingReady)
                    {
                        await _neuralSlidersService.CheckForUpdateAsync();
                        if (_neuralSlidersService.HasUpdate)
                            await _neuralSlidersService.EnsureStagingAsync();
                        if (_settingsViewModel.AutoUpdateComponents)
                            foreach (var c in _allCards.Where(c => !c.IsHidden && !string.IsNullOrEmpty(c.InstallPath)
                                && NeuralSlidersService.IsInstalled(c.InstallPath)))
                                _neuralSlidersService.UpdateIfInstalled(c.InstallPath);
                    }
                }
                catch (Exception ex) { _crashReporter.Log($"[MainViewModel] Periodic NR Cost Scaler check failed — {ex.Message}"); }

                await RefreshUpliftInstallsAsync("MainViewModel.Periodic");
                await RefreshNrNexusInstallsAsync("MainViewModel.Periodic");
                await RefreshHsfInstallsAsync("MainViewModel.Periodic");
                await RefreshUrtiInstallsAsync("MainViewModel.Periodic");
                await RefreshCrcgiInstallsAsync("MainViewModel.Periodic");
                await RefreshFrameWarpInstallsAsync("MainViewModel.Periodic");
                await RefreshReflex2WarpInstallsAsync("MainViewModel.Periodic");
                await RefreshMfgUnlockInstallsAsync("MainViewModel.Periodic");
                await UpdateZeroHookIfEnabledAsync("MainViewModel.Periodic");
                await UpdateStarlitObservatoryAsync("MainViewModel.Periodic");

                try
                {
                    if (ShouldAutoStageRtx40Mfg("PeriodicRefresh"))
                    {
                        await _rtx40MfgService.CheckForUpdateAsync();
                        if (_rtx40MfgService.HasUpdate
                            && !AntivirusGuard.IsBlocked(Rtx40MfgService.AntivirusComponentName, _rtx40MfgService.LatestVersion))
                            await _rtx40MfgService.EnsureStagingAsync();
                    }
                    if (_settingsViewModel.AutoUpdateComponents)
                    {
                        _rtx40MfgService.UpdateInstalledGames(GetRtx40MfgInstalls());
                        ReconcileMfgAdaXessFiles();
                        await ReconcileMfgLatewarpForAllGamesAsync();
                        ReconcileRtxEncoreFiles();
                    }
                }
                catch (Exception ex) { _crashReporter.Log($"[MainViewModel] Periodic RTX40MFG check failed — {ex.Message}"); }

                try
                {
                    await _dlssg2030Service.CheckForUpdateAsync();
                    if (_dlssg2030Service.HasUpdate)
                        await _dlssg2030Service.EnsureStagingAsync();
                    if (_settingsViewModel.AutoUpdateComponents)
                        UpdateDlssg2030Installs();
                }
                catch (Exception ex) { _crashReporter.Log($"[MainViewModel] Periodic Dlssg2030 check failed — {ex.Message}"); }

                try
                {
                    var rtxEncoreSvc = App.Services.GetRequiredService<RtxEncoreService>();
                    await rtxEncoreSvc.CheckForUpdateAsync();
                    if (rtxEncoreSvc.HasUpdate)
                    {
                        await rtxEncoreSvc.EnsureStagingAsync();
                        if (_settingsViewModel.AutoUpdateComponents && rtxEncoreSvc.IsStagingReady)
                            foreach (var c in _allCards.Where(c => !c.IsHidden && !string.IsNullOrEmpty(c.InstallPath)))
                            {
                                var installedAs = GetRtxEncoreInstalledAs(c.GameName, c.Source ?? "");
                                if (!string.IsNullOrEmpty(installedAs) && rtxEncoreSvc.IsInstalledIn(c.InstallPath!, installedAs))
                                    await rtxEncoreSvc.InstallAsync(c.InstallPath!, installedAs, installedAs);
                            }
                    }
                }
                catch (Exception ex) { _crashReporter.Log($"[MainViewModel] Periodic RTX Encore check failed — {ex.Message}"); }

                try { await UpdateBfiPresenterInstallsAsync(); }
                catch (Exception ex) { _crashReporter.Log($"[MainViewModel] Periodic BFI Presenter check failed — {ex.Message}"); }

                try { await UpdateHdrBridgeInstallsAsync(); }
                catch (Exception ex) { _crashReporter.Log($"[MainViewModel] Periodic HDR Bridge check failed — {ex.Message}"); }

                try { await UpdateUnityBridgeInstallsAsync(); }
                catch (Exception ex) { _crashReporter.Log($"[MainViewModel] Periodic Unity Upscaler Bridge check failed — {ex.Message}"); }

                try { await listsTask; }
                catch (Exception ex) { _crashReporter.Log($"[MainViewModel] Periodic list refresh failed — {ex.Message}"); }

                _forceUpdateCheck = true; // bypass cooldown since we ARE the cooldown
                var records = _installer.LoadAll();
                var auxRecords = _auxInstaller.LoadAll();
                await CheckForUpdatesAsync(_allCards, records, auxRecords, userInitiated: false);

                // Check for custom ReShade DLL changes and redeploy
                try
                {
                    var redeployed = _customReShadeHashService.CheckAndRedeploy(_allCards, userStarted: false, ShowCustomLayerWaiting);
                    if (redeployed > 0)
                        _crashReporter.Log($"[MainViewModel] Periodic custom ReShade redeploy — {redeployed} game(s) updated");
                }
                catch (Exception ex) { _crashReporter.Log($"[MainViewModel] Custom ReShade hash check failed — {ex.Message}"); }

                // Custom DLLs: newer files from Custom\DLLs\ over RHI's copies (the watcher normally gets there first)
                RedeployCustomDlls("MainViewModel.Periodic");

                // Silent component auto-update (runs after update check flags pending updates)
                try { _autoUpdateService.TriggerAsync(fromTimer: true); }
                catch (Exception ex) { _crashReporter.Log($"[MainViewModel] Periodic component auto-update trigger failed — {ex.Message}"); }
            }
            catch (Exception ex)
            {
                _crashReporter.Log($"[MainViewModel] Periodic update check failed — {ex.Message}");
            }

            // Also check for RHI app updates on the UI thread
            DispatcherQueue?.TryEnqueue(() =>
            {
                CrashReporter.Log("[RefreshTrigger] Periodic timer — PeriodicAppUpdateCheck dispatched to UI thread");
                PeriodicAppUpdateCheck?.Invoke();
            });
    }

    /// <summary>Callback set by MainWindow to trigger app update check from the periodic timer.</summary>
    public Action? PeriodicAppUpdateCheck { get; set; }

    /// <summary>Triggers a silent auto-install pass — safe to call from any thread.</summary>
    public void TriggerAutoUpdate() => _autoUpdateService.TriggerAsync();

    internal void NotifyUpdateButtonChanged()
    {
        HasUpdatesAvailable = AnyUpdateAvailable;
        OnPropertyChanged(nameof(AnyUpdateAvailable));
        OnPropertyChanged(nameof(UpdateAllBtnBackground));
        OnPropertyChanged(nameof(UpdateAllBtnForeground));
        OnPropertyChanged(nameof(UpdateAllBtnBorder));
    }

    /// <summary>
    /// Every version section of the bundled RHI_PatchNotes.md, newest first: the heading text
    /// ("v2.9.0 Beta 3") and the section's Markdown, plus the text above the first version
    /// (the GitHub token tip). Empty list if the file is missing or unreadable.
    /// </summary>
    public static (string Preamble, List<(string Version, string Body)> Sections) GetPatchNoteSections()
    {
        var sections = new List<(string, string)>();
        try
        {
            var path = AppPaths.InExeDir("RHI_PatchNotes.md");
            if (!File.Exists(path)) return ("", sections);

            var preamble = new List<string>();
            string? version = null;
            var current = new List<string>();
            void Flush()
            {
                if (version != null) sections.Add((version, string.Join("\n", current).Trim()));
                current.Clear();
            }
            foreach (var line in File.ReadAllLines(path))
            {
                if (line.StartsWith("## v"))
                {
                    Flush();
                    version = line[3..].Trim();
                    current.Add(line);
                }
                else if (version == null) preamble.Add(line);
                else if (line.Trim() != "---") current.Add(line);
            }
            Flush();
            return (string.Join("\n", preamble).Trim(), sections);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainViewModel.GetPatchNoteSections] {ex.Message}");
            return ("", sections);
        }
    }

    /// <summary>
    /// ZeroHook: silent update unless ZeroHook installs its own updates (its settings.json has CheckForUpdates and
    /// AutoInstallUpdates both on), so it stays up to date whichever way the user set it up.
    /// </summary>
    private async Task UpdateZeroHookIfEnabledAsync(string caller)
    {
        var zeroHook = App.Services.GetRequiredService<IZeroHookService>();
        if (await Task.Run(zeroHook.UpdatesItself)) return;
        await zeroHook.UpdateIfNewerAsync(caller);
    }

    private static Task UpdateStarlitObservatoryAsync(string caller) =>
        App.Services.GetRequiredService<IStarlitObservatoryService>().UpdateIfNewerAsync(caller);

    /// <summary>Updates Standalone and 32-bit MFG Unlock installs when a newer release is available.</summary>
    private async Task RefreshMfgUnlockInstallsAsync(string caller)
    {
        try
        {
            var svc = App.Services.GetRequiredService<MfgUnlockService>();
            var standaloneGames = new List<string>();
            var helper32Games   = new List<string>();
            foreach (var c in _allCards.ToList())
            {
                if (c.IsHidden || string.IsNullOrEmpty(c.InstallPath)) continue;
                var info = MfgUnlockService.DetectInstall(c.InstallPath);
                if (info.Kind == MfgUnlockInstallKind.Standalone) standaloneGames.Add(c.InstallPath);
                else if (info.Kind == MfgUnlockInstallKind.Helper32) helper32Games.Add(c.InstallPath);
            }
            if (standaloneGames.Count == 0 && helper32Games.Count == 0) return;
            await svc.CheckForUpdateAsync().ConfigureAwait(false);
            if (!_settingsViewModel.AutoUpdateComponents) return;
            if (standaloneGames.Count > 0 && await svc.EnsureStandaloneStagedAsync().ConfigureAwait(false))
            {
                int updated = MfgUnlockService.UpdateEach(standaloneGames, svc.UpdateInstalled);
                if (updated > 0) _crashReporter.Log($"[{caller}] Updated MFG Unlock Standalone in {updated} game(s) to v{svc.StandaloneStagedVersion}");
            }
            if (helper32Games.Count > 0 && await svc.EnsureHelper32StagedAsync().ConfigureAwait(false))
            {
                int updated = MfgUnlockService.UpdateEach(helper32Games, svc.UpdateInstalled);
                if (updated > 0) _crashReporter.Log($"[{caller}] Updated MFG Unlock 32-bit helper in {updated} game(s) to v{svc.Helper32StagedVersion}");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException or TaskCanceledException)
        {
            _crashReporter.Log($"[{caller}] MFG Unlock refresh failed — {ex.Message}");
        }
    }
}

