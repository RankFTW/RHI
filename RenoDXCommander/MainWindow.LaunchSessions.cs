// MainWindow.LaunchSessions.cs -- watches games launched from RHI and puts HDR / resolution / display layout back when
// they exit. Sessions are saved (LaunchSessionStore), so this still happens after a Refresh or after
// RHI was restarted while the game was running.
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    // Without this, a game closed while RHI wasn't running for longer than this is just forgotten:
    // the user may have changed HDR / resolution themselves since.
    private static readonly TimeSpan StaleSessionAge = TimeSpan.FromHours(24);
    private static readonly TimeSpan GameStartTimeout = LaunchSessionStore.StartTimeout;
    private static readonly TimeSpan LateStartWindow = TimeSpan.FromMinutes(45);

    /// <summary>
    /// Watches the started game (its launch is already saved). <paramref name="proc"/> is the started process for
    /// direct exe launches, null for store launches (the game process is searched for in its folder).
    /// </summary>
    private void MonitorLaunch(System.Diagnostics.Process? proc, LaunchSession session)
    {
        if (proc == null && string.IsNullOrEmpty(session.InstallPath))
        {
            _crashReporter.Log($"[MainWindow.MonitorLaunch] '{session.GameName}' has no install folder to watch — display changes won't be reverted on exit");
            LaunchSessionStore.Default.Remove(session.Id);
            return;
        }
        session.GameSeen = proc != null;
        LaunchSessionStore.Default.Add(session); // only when it couldn't be saved earlier
        if (proc != null) LaunchSessionStore.Default.MarkSeen(session.Id);
        bool minimised = MinimiseForGameLaunch(session.GameName);
        _ = Task.Run(() => WatchLaunchAsync(session, proc, resumed: false, minimised));
    }

    /// <summary>
    /// Startup: picks up games launched from RHI before it was restarted. Still running = watched
    /// again; closed while RHI wasn't running = HDR / resolution put back now.
    /// </summary>
    private void ResumeLaunchSessions()
    {
        var sessions = LaunchSessionStore.Default.GetAll();
        if (sessions.Count == 0) return;
        _crashReporter.Log($"[MainWindow.ResumeLaunchSessions] {sessions.Count} saved launch(es): {string.Join(", ", sessions.Select(s => $"'{s.GameName}'"))}");
        foreach (var s in sessions)
            _ = Task.Run(() => WatchLaunchAsync(s, null, resumed: true));
    }

    /// <summary>
    /// UI thread: watches a suspended game that wasn't launched from RHI, so its card doesn't stay Running / Suspended
    /// after it closes. RHI changed no display settings for it, so nothing is put back then.
    /// </summary>
    private void WatchSuspendedGameWithoutLaunch(ViewModels.GameCardViewModel card)
    {
        if (string.IsNullOrEmpty(card.InstallPath)
            || LaunchSessionStore.Default.GetAll().Any(s => s.Matches(card.GameName, card.Source))) return;
        var session = new LaunchSession
        {
            GameName = card.GameName, Store = card.Source ?? "", InstallPath = card.InstallPath, GameSeen = true,
            StartedUtc = DateTime.UtcNow - StartupHandoffWindow, // already running: no wait for a launcher's hand-over
        };
        LaunchSessionStore.Default.Add(session);
        _crashReporter.Log($"[MainWindow.WatchSuspendedGameWithoutLaunch] '{card.GameName}' wasn't launched from RHI — watching it until it closes");
        _ = Task.Run(() => WatchLaunchAsync(session, null, resumed: true));
    }

    /// <summary>
    /// UI thread: launches a game by name (desktop shortcut, jump list). While the library is still loading, for example
    /// on a start without a cached library, it waits for the game to appear, at most two minutes.
    /// </summary>
    internal void LaunchByNameWhenLoaded(string name)
    {
        ViewModels.GameCardViewModel? Find() => ViewModel.AllCards.FirstOrDefault(c =>
            c.GameName.Equals(name, StringComparison.OrdinalIgnoreCase));

        _launchTimer?.Stop(); // the newest request wins
        if (Find() is { } loaded)
        {
            LaunchGameAsync(loaded).SafeFireAndForget("MainWindow.LaunchByName");
            return;
        }
        var giveUpAt = Environment.TickCount64 + 120_000;
        // A DispatcherTimer to wait for cards to be built (avoids TryEnqueue + async + Task.Delay deadlock risk)
        var launchTimer = _launchTimer = new Microsoft.UI.Xaml.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        launchTimer.Tick += (_, _) =>
        {
            var card = Find();
            if (card == null && !IsShuttingDown && Environment.TickCount64 < giveUpAt
                && (ViewModel.IsLoading || ViewModel.IsBackgroundScanning)) return;
            launchTimer.Stop();
            if (IsShuttingDown) return;
            if (card != null)
            {
                LaunchGameAsync(card).SafeFireAndForget("MainWindow.LaunchByName");
                return;
            }
            _crashReporter.Log($"[MainWindow.LaunchByNameWhenLoaded] '{name}' isn't in the library — not launched");
            ShowStatusBarMessage(L("{0} wasn't found.", name), TimeSpan.FromSeconds(15));
        };
        launchTimer.Start();
    }

    /// <param name="minimised">RHI was minimised for this launch: put it back when watching ends.</param>
    private async Task WatchLaunchAsync(LaunchSession session, System.Diagnostics.Process? proc, bool resumed, bool minimised = false)
    {
        var gameName = session.GameName;
        bool counted = false;
        try
        {
            var roots = string.IsNullOrEmpty(session.InstallPath)
                ? new List<string>()
                : GameProcessSearchRoots(session.InstallPath);
            List<System.Diagnostics.Process> procs = new();

            if (proc != null)
            {
                // Direct exe launch: wait for it, then check whether it was a wrapper (SKSE, MO2)
                // that handed over to the real game in the same folder.
                SetLaunchRunning(session, true);
                ViewModel.NoteGameRunning(true);
                counted = true;
                await proc.WaitForExitAsync();
                if (roots.Count > 0)
                {
                    var grace = GetRelaunchGracePeriod(session.StartedUtc, DateTime.UtcNow);
                    procs = await FindGameProcessesForAsync(roots, grace);
                    if (procs.Count > 0)
                        _crashReporter.Log($"[MainWindow.MonitorProcess] '{gameName}' wrapper exited, found surviving process(es) {DescribeProcesses(procs)}");
                }
            }
            else
            {
                if (roots.Count == 0) { FinishLaunch(session, "no install folder"); return; }
                // Store launch, or a session saved before RHI restarted: find the game's process.
                // A session whose game was already seen gets a short look; one still starting
                // gets whatever is left of the start timeout.
                var wait = session.GameSeen
                    ? TimeSpan.FromSeconds(3)
                    : session.StartedUtc + GameStartTimeout - DateTime.UtcNow;
                if (wait < TimeSpan.FromSeconds(1)) wait = TimeSpan.FromSeconds(1);
                _crashReporter.Log($"[MainWindow.MonitorProcess] Polling for '{gameName}' in {string.Join(", ", roots.Select(r => $"'{r}'"))}...");
                procs = await FindGameProcessesForAsync(roots, wait);

                if (procs.Count == 0)
                {
                    if (DateTime.UtcNow - session.StartedUtc >= StaleSessionAge)
                    {
                        _crashReporter.Log($"[MainWindow.MonitorProcess] '{gameName}' — game process not found (old saved launch dropped)");
                        LaunchSessionStore.Default.Remove(session.Id);
                        SetLaunchRunning(session, false);
                    }
                    else
                    {
                        // Closed while RHI wasn't running, or it never started (cancelled in the store's window).
                        _crashReporter.Log($"[MainWindow.MonitorProcess] '{gameName}' {(session.GameSeen ? "was closed while RHI wasn't running" : $"— game process not found after {GameStartTimeout.TotalSeconds:0}s")} — reverting display changes");
                        RevertLaunchChanges(session, neverStarted: !session.GameSeen);
                        if (!session.GameSeen) _ = Task.Run(() => WatchForLateStartAsync(session, roots));
                    }
                    return;
                }

                LaunchSessionStore.Default.MarkSeen(session.Id);
                SetLaunchRunning(session, true);
                ViewModel.NoteGameRunning(true);
                counted = true;
                _crashReporter.Log($"[MainWindow.MonitorProcess] '{gameName}' — found {DescribeProcesses(procs)}, waiting for exit{(resumed ? " (resumed after RHI restart)" : "")}...");
            }

            if (procs.Count > 0) await WaitForGameExitAsync(roots, procs, session.StartedUtc);
            RevertLaunchChanges(session);

            // If another game is currently suspended, automatically resume it instead of returning
            // to the desktop or stealing focus back to RHI.
            var nextSuspended = GameSuspend.GetAll()
                .FirstOrDefault(e => !session.Matches(e.GameName, e.Store));
            if (nextSuspended != null)
            {
                // RestoreAfterGameLaunch (below) still runs, to count this launch down. It leaves RHI minimised
                // while a game is suspended or running, so RHI doesn't come up over the resumed game.
                var targetKey = nextSuspended.GameKey;
                DispatcherQueue?.TryEnqueue(() => AutoResumeSuspendedAfterExitAsync(targetKey, gameName)
                    .SafeFireAndForget("MainWindow.AutoResumeAfterExit"));
            }
            else
            {
                DispatcherQueue?.TryEnqueue(() => RefocusAfterGameExitAsync(gameName)
                    .SafeFireAndForget("MainWindow.RefocusAfterGameExit"));
            }
        }
        catch (Exception ex)
        {
            // The session stays saved, so the next start of RHI checks the game again.
            SetLaunchRunning(session, false);
            _crashReporter.Log($"[MainWindow.MonitorProcess] '{gameName}' monitoring failed — {ex.Message}");
        }
        finally
        {
            if (counted) ViewModel.NoteGameRunning(false);
            if (minimised) DispatcherQueue?.TryEnqueue(() => RestoreAfterGameLaunch(gameName));
        }
    }

    /// <summary>
    /// After a launch was given up and the display put back: a big store update or a sign-in can take longer than
    /// <see cref="GameStartTimeout"/>, so RHI keeps looking and treats the game as launched when it does appear.
    /// </summary>
    private async Task WatchForLateStartAsync(LaunchSession missed, List<string> roots)
    {
        var giveUpAt = DateTime.UtcNow + LateStartWindow;
        while (DateTime.UtcNow < giveUpAt && !IsShuttingDown)
        {
            await Task.Delay(5000);
            // Launched again, or suspended and watched by now
            if (LaunchSessionStore.Default.GetAll().Any(s => s.Matches(missed.GameName, missed.Store))) return;
            try
            {
                var procs = FindGameProcesses(roots);
                if (procs.Count == 0) continue;
                _crashReporter.Log($"[MainWindow.WatchForLateStartAsync] '{missed.GameName}' started after all — found {DescribeProcesses(procs)}");
                foreach (var p in procs) p.Dispose();
                DispatcherQueue?.TryEnqueue(() => AdoptLateStartAsync(missed).SafeFireAndForget("MainWindow.AdoptLateStart"));
                return;
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                CrashReporter.Log($"[MainWindow.WatchForLateStartAsync] Process scan failed — {ex.Message}");
            }
        }
    }

    /// <summary>UI thread: sets the display again for a game that started late (only what its launch had changed) and watches it.</summary>
    private async Task AdoptLateStartAsync(LaunchSession missed)
    {
        var card = ViewModel.AllCards.FirstOrDefault(c => missed.Matches(c.GameName, c.Source));
        if (card == null) return;
        var session = new LaunchSession
        {
            GameName = missed.GameName, Store = missed.Store, InstallPath = missed.InstallPath,
            StartedUtc = DateTime.UtcNow, GameSeen = true,
        };
        LaunchSessionStore.Default.Add(session);
        void Note(Action<LaunchSession> change) // before the change is made, as in a launch
        {
            change(session);
            LaunchSessionStore.Default.Update(session.Id, change);
        }
        try
        {
            var plan = ResolveDisplayPlan(card);
            if (missed.LayoutToggled && plan.Layout is { } layout)
            {
                var (snap, result) = await Task.Run(() =>
                {
                    var before = DisplayLayoutService.Capture();
                    if (before == null) return (before, new DisplayLayoutResult(false, "couldn't read the current layout"));
                    Note(s => { s.LayoutToggled = true; s.LayoutToRestore = before; });
                    return (before, DisplayLayoutService.Apply(layout));
                });
                if (result.Changed) await Task.Delay(1500); // let Windows settle before HDR / resolution changes
                else if (snap != null)
                    session.LayoutToggled = LaunchSessionStore.Default.KeepUnchangedLayout(session.Id, snap, inUse: result.Error == null);
            }
            if (missed.HdrToggled && plan.Hdr)
            {
                Note(s => { s.HdrToggled = true; s.HdrTargets = plan.HdrTargets; });
                await Task.Run(() => HdrToggleService.EnableHdr(plan.HdrTargets));
            }
            if (missed.ResToggled && plan.Resolution is { } target)
            {
                var current = ResolutionToggleService.GetCurrentResolution()?.Key;
                Note(s => { s.ResToggled = true; s.ResolutionToRestore = current; });
                await Task.Run(() => ResolutionToggleService.SetResolution(target));
            }
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[MainWindow.AdoptLateStartAsync] Display settings for '{missed.GameName}' failed — {ex.Message}");
        }
        _ = Task.Run(() => WatchLaunchAsync(session, null, resumed: true)); // puts back whatever was noted
    }

    /// <summary>Looks for the game's processes once a second until found or <paramref name="timeout"/> passes.</summary>
    private static async Task<List<System.Diagnostics.Process>> FindGameProcessesForAsync(List<string> roots, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        List<System.Diagnostics.Process> found = new();
        do
        {
            await Task.Delay(1000);
            try { found = FindGameProcesses(roots); }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // Process enumeration can fail transiently; the next pass retries.
                CrashReporter.Log($"[MainWindow.FindGameProcessesForAsync] Process scan failed — {ex.Message}");
            }
        } while (found.Count == 0 && DateTime.UtcNow < deadline);
        return found;
    }

    /// <summary>
    /// Puts HDR, resolution and display layout back (unless another game launched from RHI still needs them), in the
    /// reverse order of the launch: HDR off, resolution, then the layout from before.
    /// </summary>
    /// <param name="neverStarted">
    /// The game didn't start, so no suspended game is resumed after this: one doesn't keep the changes on the desktop.
    /// </param>
    private void RevertLaunchChanges(LaunchSession session, bool neverStarted = false)
    {
        var suspended = neverStarted ? GameSuspend.GetAll() : Array.Empty<SuspendedGameEntry>();
        var r = LaunchSessionStore.Default.Finish(session.Id, x => suspended.Any(e => x.Matches(e.GameName, e.Store)));
        if (r.RevertHdr) HdrToggleService.DisableHdr(session.HdrTargets);
        if (r.RevertResolution)
        {
            var res = ResolutionToggleService.DisplayResolution.Parse(r.ResolutionToRestore);
            if (res != null) ResolutionToggleService.SetResolution(res);
            else ResolutionToggleService.RestoreResolution();
        }
        string layout = "";
        if (r.RevertLayout && r.LayoutToRestore != null)
        {
            var lr = DisplayLayoutService.Restore(r.LayoutToRestore);
            layout = lr.Error == null ? $" — display layout put back ({r.LayoutToRestore.Summary})" : $" — display layout NOT put back: {lr.Error}";
            if (lr.Error != null)
                DispatcherQueue?.TryEnqueue(() => ShowStatusBarMessage(
                    L("RHI couldn't put your display layout back ({0}). Use Win+P or Windows display settings.", L(lr.Error)), TimeSpan.FromSeconds(20)));
        }
        SetLaunchRunning(session, false);
        var kept = (session.HdrToggled && !r.RevertHdr) || (session.ResToggled && !r.RevertResolution) || (session.LayoutToggled && !r.RevertLayout)
            ? " — another game launched from RHI is still running, so its display changes stay" : "";
        _crashReporter.Log($"[MainWindow.MonitorProcess] '{session.GameName}' exited{(r.RevertHdr ? " — HDR disabled" : "")}{(r.RevertResolution ? " — resolution restored" : "")}{layout}{kept}");
    }

    private void FinishLaunch(LaunchSession session, string reason)
    {
        _crashReporter.Log($"[MainWindow.MonitorProcess] '{session.GameName}' — {reason}; saved launch dropped");
        LaunchSessionStore.Default.Remove(session.Id);
    }

    /// <summary>Marks the game's card(s) as running / not running. Looked up each time: Refresh replaces cards.</summary>
    private void SetLaunchRunning(LaunchSession session, bool running)
    {
        DispatcherQueue?.TryEnqueue(() =>
        {
            foreach (var card in ViewModel.AllCards)
                if (session.Matches(card.GameName, card.Source))
                {
                    card.IsRunning = running;
                    if (!running && card.IsSuspended)
                    {
                        card.IsSuspended = false;
                        _gameSuspendService?.ClearIfExited(Models.GameKey.FromCard(card.GameName, card.Source).ToKey());
                    }
                }
            OnGameRunningStateChanged();
        });
    }
}
