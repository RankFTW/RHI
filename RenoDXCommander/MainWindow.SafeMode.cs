// MainWindow.SafeMode.cs -- "Launch in safe mode (no mods)": sets a game's mods aside (SafeModeService), launches it,
// and puts them back when it closes. While a game is in safe mode its page can't be changed, and Refresh / Update All
// wait: RHI would otherwise take the missing files for uninstalled mods.
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    /// <summary>How long a safe mode launch may take until the game's process shows up (cloud saves, a store update).</summary>
    private static readonly TimeSpan SafeModeStartTimeout = TimeSpan.FromMinutes(5);

    private readonly HashSet<string> _safeModeWatched = new(StringComparer.OrdinalIgnoreCase);
    private Border? _safeBar;
    private TextBlock? _safeBarText;
    private Button? _safeBarButton;
    private bool _safeModeHooked;

    // ── Launch ────────────────────────────────────────────────────────────────

    /// <summary>"Launch in safe mode (no mods)" for the Launch menu and the game menu.</summary>
    internal MenuFlyoutItem BuildSafeModeItem(GameCardViewModel card)
    {
        var item = new MenuFlyoutItem { Text = L("Launch in safe mode (no mods)"), IsEnabled = !card.IsRunning };
        ToolTipService.SetToolTip(item, L("Starts the game without the mods RHI installed, to see whether one of them causes a problem. They come back when the game closes."));
        item.Click += (_, _) => LaunchInSafeModeFromMenuAsync(card).SafeFireAndForget("MainWindow.LaunchInSafeMode");
        return item;
    }

    /// <summary>The Launch menu's and game menu's entry: launches in safe mode and shows why when it can't.</summary>
    internal async Task LaunchInSafeModeFromMenuAsync(GameCardViewModel card)
    {
        var (problem, _) = await LaunchInSafeModeAsync(card);
        if (problem != null)
            await ShowTuneMessageAsync(L("Couldn't launch {0} in safe mode", card.GameName), problem, Content?.XamlRoot);
    }

    /// <summary>
    /// Sets the mods aside and launches. Returns the reason when the game wasn't launched (nothing is changed then), and
    /// the mod files beside the exe that aren't RHI's, which stay active.
    /// </summary>
    internal async Task<(string? Problem, List<string> OtherMods)> LaunchInSafeModeAsync(GameCardViewModel card)
    {
        var none = new List<string>();
        var path = card.InstallPath;
        if (string.IsNullOrEmpty(path) || !await Task.Run(() => Directory.Exists(path)))
            return (L("The game's folder wasn't found."), none);
        if (InstallFolderMover.IsWindowsApps(path))
            return (L("RHI can't change files in Game Pass / Microsoft Store (WindowsApps) folders."), none);
        if (_tuneBusyGames.Contains(MainViewModel.DisplayModeKey(card)) || ViewModel.IsLoading || ViewModel.IsLibraryOperationRunning)
            return (L("RHI is still busy with this game or scanning your library. Try again in a moment."), none);
        if (card.IsRunning || await Task.Run(() => IsGameRunningNow(path)))
            return (L("The game is running. Close it first."), none);
        if (await PutModsBackForLaunchAsync(card) is { } stuck) return (stuck, none);

        var (problem, files, others) = await Task.Run(() => SetAsideForSafeMode(card));
        if (problem != null) return (problem, others);

        if (files > 0) WatchSafeMode(path);
        string? refused = null; // why the launch was refused, when RHI knows
        if (!await LaunchGameCoreAsync(card, problemText => refused = problemText, safeMode: true))
        {
            if (files > 0) await Task.Run(() => SafeModeService.Default.TurnOff(path));
            return (refused ?? L("RHI didn't find a way to start this game. Set its Launch executable in the game settings."), others);
        }
        var message = files == 0
            ? L("RHI has nothing installed in {0}, so it starts as it is.", card.GameName)
            : L("{0} starts without its mods. They come back when the game closes.", card.GameName);
        if (others.Count > 0)
            message += " " + L("Not from RHI, so still active: {0}.", string.Join(", ", others));
        ShowStatusBarMessage(message, TimeSpan.FromSeconds(others.Count > 0 ? 25 : 12));
        return (null, others);
    }

    /// <summary>Works out what to set aside and does it (background thread).</summary>
    private (string? Problem, int Files, List<string> OtherMods) SetAsideForSafeMode(GameCardViewModel card)
    {
        try
        {
            var files = SafeModeService.PlanFiles(ViewModel.BuildInstallInventory(card),
                DlssStreamlineService.ResolveSearchRoot(card.InstallPath));
            var others = SafeModeService.OtherMods(card.InstallPath, files);
            if (others.Count > 0)
                _crashReporter.Log($"[MainWindow.SafeMode] '{card.GameName}': not RHI's, left alone: {string.Join(", ", others)}");
            if (files.Count == 0) return (null, 0, others);
            return (SafeModeService.Default.TurnOn(card.GameName, card.Source ?? "", card.InstallPath, files), files.Count, others);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _crashReporter.Log($"[MainWindow.SafeMode] '{card.GameName}' — {ex.Message}");
            return (ex.Message, 0, new());
        }
    }

    /// <summary>Before any launch: mods left aside by an earlier safe mode launch come back first. The reason when they can't.</summary>
    private async Task<string?> PutModsBackForLaunchAsync(GameCardViewModel card)
    {
        var path = card.InstallPath;
        if (!SafeModeService.Default.IsActive(path) || await Task.Run(() => IsGameRunningNow(path))) return null;
        var failed = await Task.Run(() => SafeModeService.Default.TurnOff(path));
        return failed.Count == 0 ? null
            : L("These mod files couldn't be put back, because something still uses them: {0}.", string.Join(", ", failed));
    }

    private static bool IsGameRunningNow(string installPath)
    {
        try
        {
            var procs = FindGameProcesses(GameProcessSearchRoots(installPath));
            foreach (var p in procs) p.Dispose();
            return procs.Count > 0;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            CrashReporter.Log($"[MainWindow.IsGameRunningNow] {ex.Message}");
            return false;
        }
    }

    /// <summary>The first library load, after any mods left aside are back.</summary>
    private async Task StartLibraryAsync()
    {
        HookSafeMode();
        if (SafeModeService.Default.GetAll().Count > 0)
        {
            try { await ResumeSafeModeAsync(); }
            catch (Exception ex) { _crashReporter.Log($"[MainWindow.StartLibraryAsync] Safe mode: {ex.Message}"); }
        }
        await ViewModel.InitializeAsync();
    }

    // ── Watching ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Startup, before the library loads: games that closed while RHI was off get their mods back now, so the scan sees
    /// them; one that's still running is watched again.
    /// </summary>
    internal async Task ResumeSafeModeAsync()
    {
        HookSafeMode();
        var games = SafeModeService.Default.GetAll();
        foreach (var g in games)
        {
            bool running = await Task.Run(() => IsGameRunningNow(g.InstallPath));
            _crashReporter.Log($"[MainWindow.ResumeSafeModeAsync] '{g.GameName}' was left in safe mode — {(running ? "still running" : "putting its mods back")}");
            if (!running && (await Task.Run(() => SafeModeService.Default.TurnOff(g.InstallPath))).Count == 0) continue;
            WatchSafeMode(g.InstallPath);
        }
        RefreshSafeModeUi();
    }

    private void WatchSafeMode(string installPath)
    {
        HookSafeMode();
        lock (_safeModeWatched) { if (!_safeModeWatched.Add(installPath)) return; }
        _ = Task.Run(() => WatchSafeModeAsync(installPath));
    }

    private async Task WatchSafeModeAsync(string installPath)
    {
        try
        {
            if (SafeModeService.Default.Find(installPath) is not { } game) return;
            var roots = GameProcessSearchRoots(installPath);
            var wait = game.StartedUtc + SafeModeStartTimeout - DateTime.UtcNow;
            var deadline = DateTime.UtcNow + (wait < TimeSpan.FromSeconds(2) ? TimeSpan.FromSeconds(2) : wait);
            List<System.Diagnostics.Process> procs = new();
            while (procs.Count == 0 && DateTime.UtcNow < deadline)
            {
                if (IsShuttingDown || !SafeModeService.Default.IsActive(installPath)) return; // put back by hand
                procs = await FindGameProcessesForAsync(roots, TimeSpan.FromSeconds(2));
            }
            bool seen = procs.Count > 0;
            if (seen)
            {
                _crashReporter.Log($"[MainWindow.WatchSafeModeAsync] '{game.GameName}' is running ({DescribeProcesses(procs)}); its mods come back when it closes");
                await WaitForGameExitAsync(roots, procs);
            }
            else _crashReporter.Log($"[MainWindow.WatchSafeModeAsync] '{game.GameName}' didn't start within {SafeModeStartTimeout.TotalMinutes:0} minutes — putting its mods back");

            for (int attempt = 0; !IsShuttingDown && SafeModeService.Default.IsActive(installPath); attempt++)
            {
                if (SafeModeFolderGone(installPath))
                {
                    _crashReporter.Log($"[MainWindow.WatchSafeModeAsync] '{installPath}' no longer exists — nothing to put back");
                    SafeModeService.Default.Forget(installPath);
                    return;
                }
                var failed = SafeModeService.Default.TurnOff(installPath);
                if (failed.Count == 0)
                {
                    ShowSafeModeMessage(seen
                        ? L("{0}: its mods are back in place.", game.GameName)
                        : L("{0} didn't start, so its mods are back in place.", game.GameName));
                    return;
                }
                // A closing game can hold its files for a few seconds
                if (attempt == 10)
                    ShowSafeModeMessage(L("{0}: these mod files are still in use and come back as soon as they're free: {1}.",
                        game.GameName, string.Join(", ", failed)));
                await Task.Delay(attempt < 10 ? 1000 : 15000);
            }
        }
        catch (Exception ex)
        {
            // Stays saved: the next start of RHI puts the mods back
            _crashReporter.Log($"[MainWindow.WatchSafeModeAsync] '{installPath}' — {ex.Message}");
        }
        finally { lock (_safeModeWatched) _safeModeWatched.Remove(installPath); }
        // Launched in safe mode again while this watch was ending
        if (!IsShuttingDown && SafeModeService.Default.IsActive(installPath)) { await Task.Delay(2000); WatchSafeMode(installPath); }
    }

    /// <summary>The game was uninstalled meanwhile (its drive is there, its folder isn't).</summary>
    private static bool SafeModeFolderGone(string installPath) =>
        !Directory.Exists(installPath) && Path.GetPathRoot(installPath) is { Length: > 0 } root && Directory.Exists(root);

    private void ShowSafeModeMessage(string text) =>
        DispatcherQueue?.TryEnqueue(() => ShowStatusBarMessage(text, TimeSpan.FromSeconds(12)));

    // ── Window ────────────────────────────────────────────────────────────────

    private void HookSafeMode()
    {
        if (_safeModeHooked) return;
        _safeModeHooked = true;
        SafeModeService.Default.Changed += () => DispatcherQueue?.TryEnqueue(OnSafeModeChanged);
    }

    private void OnSafeModeChanged()
    {
        if (IsShuttingDown) return;
        RefreshSafeModeUi();
        ViewModel.OnSafeModeChanged();
    }

    /// <summary>True (with a message) while a game is in safe mode: for Refresh, Update All and the like.</summary>
    private bool WaitsForSafeMode()
    {
        if (!SafeModeService.Default.AnyActive) return false;
        ShowStatusBarMessage(SafeModeWaitText(), TimeSpan.FromSeconds(10));
        return true;
    }

    private static string SafeModeWaitText() =>
        L("{0} is in safe mode. Close the game first, so its mods are back.",
            string.Join(", ", SafeModeService.Default.GetAll().Select(g => g.GameName)));

    /// <summary>The bar above the footer and the shown game's locked sections. Also after another game is shown.</summary>
    internal void RefreshSafeModeUi()
    {
        try
        {
            var games = SafeModeService.Default.GetAll();
            _detailPanelBuilder.Layout.SetSectionsLocked(ViewModel.SelectedGame is { } c && SafeModeService.Default.IsActive(c.InstallPath));
            if (games.Count == 0)
            {
                if (_safeBar != null) _safeBar.Visibility = Visibility.Collapsed;
                return;
            }
            if (!EnsureSafeBar()) return;
            _safeBarText!.Text = games.Count == 1
                ? L("{0} is in safe mode: its mods come back when it closes.", games[0].GameName)
                : L("In safe mode, with their mods set aside: {0}.", string.Join(", ", games.Select(g => g.GameName)));
            _safeBar!.Visibility = Visibility.Visible;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            CrashReporter.Log($"[MainWindow.RefreshSafeModeUi] {ex.Message}");
        }
    }

    private bool EnsureSafeBar()
    {
        if (_safeBar != null) return true;
        if (VisualTreeHelper.GetParent(GameViewPanel) is not Grid host) return false;
        _safeBarText = new TextBlock
        {
            FontSize = 13,
            Foreground = TabsTheme.B(TabsTheme.TextPrimary),
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 640,
        };
        _safeBarButton = new Button { Content = L("Put mods back"), Padding = new Thickness(14, 0, 14, 0) };
        TabsTheme.Apply(_safeBarButton, TabsTheme.AmberButton, height: 32, fontSize: 12);
        ToolTipService.SetToolTip(_safeBarButton, L("Puts the mods back now, for example when the game didn't start. Close the game first."));
        _safeBarButton.Click += (_, _) => PutModsBackNowAsync().SafeFireAndForget("MainWindow.PutModsBackNow");
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 };
        row.Children.Add(_safeBarText);
        row.Children.Add(_safeBarButton);
        _safeBar = new Border
        {
            Background = TabsTheme.B("#F01A2336"),
            BorderBrush = TabsTheme.B("#5A4520"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16, 8, 10, 8),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 14), // just above the footer
            Child = row,
        };
        Canvas.SetZIndex(_safeBar, 55);
        Grid.SetRowSpan(_safeBar, Math.Max(1, host.RowDefinitions.Count));
        Grid.SetColumnSpan(_safeBar, Math.Max(1, host.ColumnDefinitions.Count));
        host.Children.Add(_safeBar);
        return true;
    }

    private async Task PutModsBackNowAsync()
    {
        if (_safeBarButton != null) _safeBarButton.IsEnabled = false;
        try
        {
            foreach (var g in SafeModeService.Default.GetAll())
            {
                if (await Task.Run(() => IsGameRunningNow(g.InstallPath)))
                {
                    ShowStatusBarMessage(L("{0} is running. Close it first.", g.GameName), TimeSpan.FromSeconds(10));
                    continue;
                }
                var failed = await Task.Run(() => SafeModeService.Default.TurnOff(g.InstallPath));
                ShowStatusBarMessage(failed.Count == 0
                    ? L("{0}: its mods are back in place.", g.GameName)
                    : L("These mod files couldn't be put back, because something still uses them: {0}.", string.Join(", ", failed)),
                    TimeSpan.FromSeconds(failed.Count == 0 ? 10 : 20));
            }
        }
        finally { if (_safeBarButton != null) _safeBarButton.IsEnabled = true; }
    }
}
