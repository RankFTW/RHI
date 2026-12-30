// OverlayWindow.cs -- the RHI overlay: a borderless, always-on-top RHI window shown over the game's monitor
// when the overlay hotkey is pressed (MainWindow.Overlay.cs). Nothing is loaded into the game. Created on
// first use, then hidden and reused so it opens instantly. Built in C# (no XAML).
// Closing: the hotkey again, Esc, Back to game, the game closing, or the overlay losing focus.
// Layout: top bar (game, clock, Back to game), left menu, the chosen panel (OverlayWindow.Panels.cs).
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

using Microsoft.UI.Xaml.Input;

using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Overlay;

internal sealed partial class OverlayWindow : Window
{
    private readonly Func<string> _hotkeyText;
    private readonly Func<RemoteManifest?> _manifest;
    private readonly Func<RenoDXCommander.ViewModels.SettingsViewModel> _settings;
    private readonly Action _saveSettings;  // after the overlay changes a setting (hidden achievements)
    private readonly Func<string, string?> _screenshotFolder; // RHI's screenshot folder for a game name
    private readonly Func<string, string, string?> _customScreenshotFolder; // the folder the user chose for (game name, store), or null
    private readonly Action<RenoDXCommander.ViewModels.GameCardViewModel, int>? _onSuspendGame;
    private readonly Func<IReadOnlyList<SuspendedGameEntry>>? _getSuspendedGames;
    private readonly Func<long>? _getGpuTotalVramBytes;
    private readonly Action<RenoDXCommander.ViewModels.GameCardViewModel, int, string>? _onSwitchToSuspendedGame;
    private readonly Func<RenoDXCommander.ViewModels.GameCardViewModel?, IReadOnlyList<RenoDXCommander.ViewModels.GameCardViewModel>>? _getRecentGames;
    private readonly Action<RenoDXCommander.ViewModels.GameCardViewModel, int, RenoDXCommander.ViewModels.GameCardViewModel>? _onLaunchRecentGame;
    private readonly Func<GamepadBatteryInfo?>? _getGamepadBattery;
    private readonly IntPtr _hwnd;
    private readonly TextBlock _title = new();
    private readonly TextBlock _subtitle = new();
    private readonly TextBlock _clock = new();
    private readonly Border _batteryPill = new();
    private readonly Border _batteryFill = new();
    private readonly TextBlock _batteryText = new();
    private readonly TextBlock _hint = new();
    private readonly Button _suspendButton;
    private readonly Button _recordButton;
    private readonly Button _replayButton;
    private readonly Button _captureSettingsButton;
    private readonly Button _ultraPlusButton;
    private readonly Button _backButton;
    internal Func<Task<CaptureSaveResult>>? OnToggleCaptureRecord { get; set; }
    internal Func<Task<CaptureSaveResult>>? OnSaveCaptureReplay { get; set; }
    private readonly DispatcherQueueTimer _timer;
    private ForegroundGame? _game;
    private DateTime? _gameStart;
    private readonly Func<RenoDXCommander.ViewModels.GameCardViewModel, string>? _storeFolderOf;
    private int _openCount;     // bumped on every open: background reads drop results meant for an earlier one
    private int _batteryTick;
    private bool _batteryReading;
    private bool _closing;      // our own Close(): ignore the deactivation it causes
    private bool _allowDestroy; // only RHI shutting down really closes the window

    /// <summary>True while the overlay is shown.</summary>
    internal bool IsOpen { get; private set; }
    internal ForegroundGame? GameBehind(IntPtr foreground) =>
        IsOpen && foreground == _hwnd ? _game : null;

    internal OverlayWindow(Func<string> hotkeyText, Func<RemoteManifest?> manifest,
        Func<RenoDXCommander.ViewModels.SettingsViewModel> settings, Action saveSettings, Func<string, string?> screenshotFolder,
        Func<string, string, string?> customScreenshotFolder,
        Action<RenoDXCommander.ViewModels.GameCardViewModel, int>? onSuspendGame = null,
        Func<IReadOnlyList<SuspendedGameEntry>>? getSuspendedGames = null,
        Func<long>? getGpuTotalVramBytes = null,
        Action<RenoDXCommander.ViewModels.GameCardViewModel, int, string>? onSwitchToSuspendedGame = null,
        Func<RenoDXCommander.ViewModels.GameCardViewModel?, IReadOnlyList<RenoDXCommander.ViewModels.GameCardViewModel>>? getRecentGames = null,
        Action<RenoDXCommander.ViewModels.GameCardViewModel, int, RenoDXCommander.ViewModels.GameCardViewModel>? onLaunchRecentGame = null,
        Func<GamepadBatteryInfo?>? getGamepadBattery = null,
        Func<RenoDXCommander.ViewModels.GameCardViewModel, string>? storeFolderOf = null)
    {
        _hotkeyText = hotkeyText;
        _manifest = manifest;
        _settings = settings;
        _saveSettings = saveSettings;
        _screenshotFolder = screenshotFolder;
        _customScreenshotFolder = customScreenshotFolder;
        _onSuspendGame = onSuspendGame;
        _getSuspendedGames = getSuspendedGames;
        _getGpuTotalVramBytes = getGpuTotalVramBytes;
        _onSwitchToSuspendedGame = onSwitchToSuspendedGame;
        _getRecentGames = getRecentGames;
        _onLaunchRecentGame = onLaunchRecentGame;
        _getGamepadBattery = getGamepadBattery;
        _storeFolderOf = storeFolderOf;
        Title = "RHI Overlay";
        _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);

        try { SystemBackdrop = new OverlayBackdrop(); }
        catch (Exception ex) { CrashReporter.Log($"[OverlayWindow] Acrylic unavailable, solid backdrop — {ex.Message}"); }

        var presenter = OverlappedPresenter.Create();
        presenter.SetBorderAndTitleBar(false, false);
        presenter.IsResizable = false;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;
        presenter.IsAlwaysOnTop = true;
        AppWindow.SetPresenter(presenter);
        AppWindow.IsShownInSwitchers = false; // not in Alt+Tab or the taskbar

        _suspendButton = new Button { Content = L("Suspend game") };
        TabsTheme.Apply(_suspendButton, TabsTheme.IconButton, height: 44, fontSize: 15);
        ToolTipService.SetToolTip(_suspendButton, L("Freezes the game (0% CPU/GPU), flushes its RAM to your SSD pagefile and returns to RHI."));
        _suspendButton.Click += (_, _) =>
        {
            var g = _game;
            if (g?.Card == null || _onSuspendGame == null) return;
            // Close overlay first (which resumes GamePauser if active so suspend count returns to 0)
            Close(returnToGame: false);
            _onSuspendGame(g.Card, g.ProcessId);
        };

        _recordButton = new Button { Content = L("Record"), Visibility = Visibility.Collapsed };
        TabsTheme.Apply(_recordButton, TabsTheme.IconButton, height: 44, fontSize: 15);
        _recordButton.Click += async (_, _) =>
        {
            if (OnToggleCaptureRecord == null) return;
            _recordButton.IsEnabled = false;
            try
            {
                await OnToggleCaptureRecord();
                UpdateCaptureButtons();
            }
            catch (Exception ex) { CrashReporter.Log($"[OverlayWindow.RecordButton] {ex.Message}"); }
            finally { _recordButton.IsEnabled = true; }
        };

        _replayButton = new Button { Content = L("Save replay"), Visibility = Visibility.Collapsed };
        TabsTheme.Apply(_replayButton, TabsTheme.IconButton, height: 44, fontSize: 15);
        _replayButton.Click += async (_, _) =>
        {
            if (OnSaveCaptureReplay == null) return;
            _replayButton.IsEnabled = false;
            _replayButton.Content = L("Saving...");
            try
            {
                var res = await OnSaveCaptureReplay();
                _replayButton.Content = res.Ok ? L("Replay saved") : L("Save failed");
                await Task.Delay(1500);
                UpdateCaptureButtons();
            }
            catch (Exception ex) { CrashReporter.Log($"[OverlayWindow.ReplayButton] {ex.Message}"); }
            finally { _replayButton.IsEnabled = true; }
        };

        _captureSettingsButton = new Button { Content = L("Recording"), Visibility = Visibility.Collapsed };
        TabsTheme.Apply(_captureSettingsButton, TabsTheme.IconButton, height: 44, fontSize: 15);
        ToolTipService.SetToolTip(_captureSettingsButton, L("Open Recording & Instant Replay settings flyout"));
        _captureSettingsButton.Click += (_, _) => EnterCaptureFlyout();

        _ultraPlusButton = new Button { Content = L("Ultra+ settings"), Visibility = Visibility.Collapsed };
        TabsTheme.Apply(_ultraPlusButton, TabsTheme.PurpleButton, height: 44, fontSize: 15);
        ToolTipService.SetToolTip(_ultraPlusButton, L("Change this game's Ultra+ settings and watch them change in the game"));
        _ultraPlusButton.Click += (_, _) => EnterUltraPlusSafeAsync().SafeFireAndForget("OverlayWindow.EnterUltraPlus");

        _backButton = new Button { Content = L("Back to game") };
        TabsTheme.Apply(_backButton, TabsTheme.BlueButton, height: 44, fontSize: 15);
        _backButton.Click += (_, _) => Close(returnToGame: true);

        _dashRoot = BuildContent();
        Content = _dashRoot;

        _timer = DispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(1);
        _timer.Tick += (_, _) => Tick();

        Activated += (_, e) =>
        {
            // Clicking another window or Alt+Tab hides the overlay without forcing the game back to the front
            if (e.WindowActivationState == WindowActivationState.Deactivated && IsOpen && !_closing)
                Close(returnToGame: false);
        };
        Closed += (_, e) =>
        {
            if (_allowDestroy) return;
            e.Handled = true; // Alt+F4 and the like: hide, keep the window for next time
            Close(returnToGame: true);
        };
    }

    private Grid BuildContent()
    {
        var root = new Grid
        {
            Background = UIFactory.ThemedBrush(Windows.UI.Color.FromArgb(0x40, 0x0B, 0x0F, 0x17)), // light dim; the game stays visible
            Padding = new Thickness(56, 40, 56, 32),
        };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Escape) { e.Handled = true; GoBack(); }
            else if (ViewerOpen && e.Key == Windows.System.VirtualKey.Left && FocusManager.GetFocusedElement(root.XamlRoot) is not TextBox)
            { e.Handled = true; OpenViewer(_viewerIndex - 1); }
            else if (ViewerOpen && e.Key == Windows.System.VirtualKey.Right && FocusManager.GetFocusedElement(root.XamlRoot) is not TextBox)
            { e.Handled = true; OpenViewer(_viewerIndex + 1); }
        };

        // Top: game name and store on the left, clock and Back to game on the right
        var top = new Grid { ColumnSpacing = 24 };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titles = new StackPanel { Spacing = 4 };
        titles.Children.Add(new TextBlock { Text = "RHI OVERLAY", FontSize = 12, CharacterSpacing = 120, Foreground = TabsTheme.B(TabsTheme.TextMuted) });
        _title.FontSize = 36;
        _title.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        _title.Foreground = TabsTheme.B(TabsTheme.TextPrimary);
        _title.TextTrimming = TextTrimming.CharacterEllipsis;
        titles.Children.Add(_title);
        _subtitle.FontSize = 15;
        _subtitle.Foreground = TabsTheme.B(TabsTheme.TextSecondary);
        titles.Children.Add(_subtitle);
        top.Children.Add(titles);

        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 20, VerticalAlignment = VerticalAlignment.Top };
        BuildBatteryPill();
        right.Children.Add(_batteryPill);
        _clock.FontSize = 30;
        _clock.Foreground = TabsTheme.B(TabsTheme.TextPrimary);
        _clock.VerticalAlignment = VerticalAlignment.Center;
        right.Children.Add(_clock);
        right.Children.Add(_recordButton);
        right.Children.Add(_replayButton);
        right.Children.Add(_captureSettingsButton);
        right.Children.Add(_ultraPlusButton);
        right.Children.Add(_suspendButton);
        right.Children.Add(_backButton);
        Grid.SetColumn(right, 1);
        top.Children.Add(right);
        root.Children.Add(top);

        // Body: the dashboard (columns that adapt to the width) and the screenshot viewer over it
        var body = BuildDashboardShell();
        body.Margin = new Thickness(0, 28, 0, 14);
        Grid.SetRow(body, 1);
        root.Children.Add(body);

        _hint.FontSize = 13;
        _hint.Foreground = TabsTheme.B(TabsTheme.TextMuted);
        Grid.SetRow(_hint, 2);
        root.Children.Add(_hint);
        return root;
    }

    /// <summary>Shows the overlay over <paramref name="game"/>'s monitor.</summary>
    internal void Open(ForegroundGame game)
    {
        _game = game;
        _openCount++;
        _gameStart = null;
        // Closed from the Ultra+ settings last time: its content is still in the window (see ExitUltraPlus)
        bool swapped = !ReferenceEquals(Content, _dashRoot);
        if (swapped) Content = _dashRoot;
        try { _gameStart = System.Diagnostics.Process.GetProcessById(game.ProcessId).StartTime; }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            CrashReporter.Log($"[OverlayWindow.Open] Can't read the game's start time — {ex.Message}");
        }

        var card = game.Card;
        _title.Text = card?.GameName ?? (game.ExePath != null ? Path.GetFileNameWithoutExtension(game.ExePath) : L("Unknown game"));
        _subtitle.Text = card?.Source ?? "";
        // Cover the game's whole monitor (not just the work area); its shape sizes the screenshot thumbnails
        var info = new OverlayNative.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<OverlayNative.MONITORINFO>() };
        var monitor = OverlayNative.MonitorFromWindow(game.Hwnd, OverlayNative.MONITOR_DEFAULTTONEAREST);
        if (monitor != IntPtr.Zero && OverlayNative.GetMonitorInfo(monitor, ref info))
        {
            var r = info.rcMonitor;
            _monitorRect = new RectInt32(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
            AppWindow.MoveAndResize(_monitorRect);
            if (r.Right > r.Left && r.Bottom > r.Top) _thumbAspect = (double)(r.Bottom - r.Top) / (r.Right - r.Left);
        }

        UpdateHint();
        UpdateCaptureButtons();
        _ultraPlusButton.Visibility = Visibility.Collapsed;
        if (card?.InstallPath is { Length: > 0 } upDir)
        {
            int upSeq = _openCount;
            _ = Task.Run(() => Services.UltraPlus.UltraPlusFiles.Find(upDir) != null).ContinueWith(t =>
            {
                if (t.IsCompletedSuccessfully && t.Result)
                    DispatcherQueue.TryEnqueue(() => { if (upSeq == _openCount && IsOpen) _ultraPlusButton.Visibility = Visibility.Visible; });
            }, TaskScheduler.Default);
        }
        // Enforce mandatory VRAM Evict add-on and 2-suspended-game cap (3 games total) in the overlay header.
        const int maxSuspended = 2;
        var currentKey = card != null ? GameKey.FromCard(card.GameName, card.Source).ToKey() : "";
        var othersSuspended = _getSuspendedGames?.Invoke()
            .Where(e => !e.GameKey.Equals(currentKey, StringComparison.OrdinalIgnoreCase))
            .ToList();
        bool hasAddon = card != null && !card.UseNormalReShade && VramEvictClient.IsAddonInstalled(card.InstallPath, card.Is32Bit, card.RequiresVulkanInstall);
        if (!hasAddon)
        {
            _suspendButton.IsEnabled = false;
            ToolTipService.SetToolTip(_suspendButton,
                L("Requires ReShade (with add-ons) and Quick Switch enabled in Settings → Overlay, Quick Switch & Achievements or this game's ReShade ⚙."));
        }
        else if (othersSuspended != null && othersSuspended.Count >= maxSuspended)
        {
            _suspendButton.IsEnabled = false;
            ToolTipService.SetToolTip(_suspendButton,
                L("Up to {0} games can be suspended at a time. Use Quick switch below to swap, or resume one first.", maxSuspended));
        }
        else
        {
            _suspendButton.IsEnabled = true;
            ToolTipService.SetToolTip(_suspendButton,
                L("Freezes the game (0% CPU/GPU), flushes its RAM to your SSD pagefile and returns to RHI."));
        }

        // Build only the lightweight Home/Quick Switch/Recently Played panel BEFORE showing the window
        // so the overlay pops up instantaneously (< 15 ms), then populate the heavier panels on the next frame.
        BuildDashboardFast();
        Tick();

        IsOpen = true;
        _closing = false;
        Activate();
        if (!OverlayNative.SetForegroundWindow(_hwnd))
        {
            // Opened from the controller, Windows may refuse (the last input went to the game): one Alt tap
            // lifts the foreground lock, as when RHI comes back after a game closes (MainWindow.ReturnAfterGame.cs)
            NativeInterop.keybd_event(NativeInterop.VK_MENU, 0, 0, UIntPtr.Zero);
            NativeInterop.keybd_event(NativeInterop.VK_MENU, 0, NativeInterop.KEYEVENTF_KEYUP, UIntPtr.Zero);
            if (!OverlayNative.SetForegroundWindow(_hwnd)) CrashReporter.Log("[OverlayWindow.Open] Windows refused to bring the overlay to the front");
        }
        _backButton.Focus(FocusState.Programmatic);
        if (swapped) // content just put back isn't loaded yet, so the focus above may not have taken
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => { if (IsOpen && !_upMode && !_capFlyoutMode) _backButton.Focus(FocusState.Programmatic); });

        int openSeq = _openCount;
        _batteryTick = 0;
        RefreshBatteryAsync(openSeq);
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (openSeq != _openCount || !IsOpen) return;
            BuildDashboardDeferred();
        });
        _timer.Start();
        // Optional: freeze the game so it doesn't react to the controller (Settings › RHI overlay, off by default)
        if (_settings().RhiOverlayPauseGame && card != null)
            PauseGameAsync(game).SafeFireAndForget("OverlayWindow.PauseGame");
        // Closed while changing Ultra+ settings: come back to them for the same game
        if (_upReopenFor != null && card != null && _upReopenFor == card.GameName)
            EnterUltraPlusSafeAsync().SafeFireAndForget("OverlayWindow.EnterUltraPlus");
        CrashReporter.Log($"[OverlayWindow.Open] Over '{_title.Text}' (PID {game.ProcessId}, known: {card != null}, notification state {OverlayNative.QueryNotificationState()})");
    }

    /// <summary>
    /// Freezes the game while the overlay is open, unless it has anti-cheat (looked up off the UI thread). Nothing happens
    /// when the overlay was closed, reopened or switched to Ultra+ settings meanwhile.
    /// </summary>
    private async Task PauseGameAsync(ForegroundGame game)
    {
        if (game.Card is not { } card) return;
        int openSeq = _openCount;
        var storeFolder = _storeFolderOf?.Invoke(card);
        bool blocked = await Task.Run(() =>
            GamePauser.IsBlockedByAntiCheat(card.IsVacProtected, card.IsDxvkBlacklisted, card.InstallPath, storeFolder, game.ProcessId));
        if (blocked)
        {
            CrashReporter.Log($"[OverlayWindow.PauseGameAsync] '{card.GameName}' not paused — anti-cheat");
            return;
        }
        if (openSeq != _openCount || !IsOpen || _upMode || _capFlyoutMode || _allowDestroy) return;
        GamePauser.Pause(game.ProcessId);
    }

    /// <summary>Hides the overlay; <paramref name="returnToGame"/> puts the game back in front.</summary>
    internal void Close(bool returnToGame)
    {
        if (!IsOpen) return;
        CloseNotes();
        CancelShotThumbLoads();
        StopShotWatcher();
        _upReopenFor = _upMode && !_upDirect ? _game?.Card?.GameName : null;
        ExitUltraPlus(closing: true);
        ExitCaptureFlyout(closing: true);
        IsOpen = false;
        _closing = true;
        _timer.Stop();
        _padUsed = false;
        try
        {
            GamePauser.Resume(); // before the game gets the focus back
            AppWindow.Hide();
            if (returnToGame && _game != null && OverlayNative.IsWindow(_game.Hwnd))
                OverlayNative.SetForegroundWindow(_game.Hwnd);
        }
        finally { _closing = false; }
        CrashReporter.Log($"[OverlayWindow.Close] Closed (back to game: {returnToGame})");
    }

    /// <summary>RHI is shutting down: really close the window.</summary>
    internal void Destroy()
    {
        _timer.Stop();
        IsOpen = false;
        _openCount++;
        _allowDestroy = true;
        GamePauser.Resume();
        CloseNotes(); // notes typed just before RHI exits (the caller saves the journal after this)
        try { base.Close(); }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            CrashReporter.Log($"[OverlayWindow.Destroy] {ex.Message}");
        }
    }

    private void Tick()
    {
        _clock.Text = DateTime.Now.ToString("t");
        if (_game != null && IsOpen && !OverlayNative.IsWindow(_game.Hwnd))
        {
            Close(returnToGame: false); // the game closed
            return;
        }
        UpdateSessionText();
        UpdateCaptureButtons();
        if (++_batteryTick >= 10)
        {
            _batteryTick = 0;
            RefreshBatteryAsync(_openCount);
        }
    }

    private void UpdateCaptureButtons()
    {
        var st = _settings();
        var cap = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<ICaptureService>(App.Services);
        bool show = st.CaptureEnabled && cap.IsHelperAvailable;
        _recordButton.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        _captureSettingsButton.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show)
        {
            _replayButton.Visibility = Visibility.Collapsed;
            return;
        }
        var status = cap.LastStatus;
        if (_recordButton.IsEnabled)
            _recordButton.Content = status.Recording ? L("Stop REC") : L("Record");
        _replayButton.Visibility = status.ReplayArmed ? Visibility.Visible : Visibility.Collapsed;
        if (_replayButton.IsEnabled && status.ReplayArmed)
            _replayButton.Content = L("Save replay");
        UpdateOverlayCaptureCard();
    }

    private void BuildBatteryPill()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };

        // Minimal drawn battery shell (20x11) + 2x5 terminal nub — no emojis
        var meter = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _batteryFill.Height = 7;
        _batteryFill.Width = 16;
        _batteryFill.HorizontalAlignment = HorizontalAlignment.Left;
        _batteryFill.CornerRadius = new CornerRadius(1);
        var shell = new Border
        {
            Width = 20,
            Height = 11,
            Padding = new Thickness(1),
            CornerRadius = new CornerRadius(2),
            BorderThickness = new Thickness(1),
            BorderBrush = TabsTheme.B(TabsTheme.TextSecondary),
            Child = _batteryFill,
        };
        var nub = new Border
        {
            Width = 2,
            Height = 5,
            Margin = new Thickness(1, 0, 0, 0),
            CornerRadius = new CornerRadius(0, 1, 1, 0),
            Background = TabsTheme.B(TabsTheme.TextSecondary),
            VerticalAlignment = VerticalAlignment.Center,
        };
        meter.Children.Add(shell);
        meter.Children.Add(nub);
        row.Children.Add(meter);

        _batteryText.FontSize = 13;
        _batteryText.Foreground = TabsTheme.B(TabsTheme.TextPrimary);
        _batteryText.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(_batteryText);

        _batteryPill.Child = row;
        _batteryPill.Background = UIFactory.ThemedBrush(Windows.UI.Color.FromArgb(0xE6, 0x12, 0x18, 0x24));
        _batteryPill.BorderBrush = TabsTheme.B(TabsTheme.CardBorder);
        _batteryPill.BorderThickness = new Thickness(1);
        _batteryPill.CornerRadius = new CornerRadius(8);
        _batteryPill.Padding = new Thickness(10, 6, 10, 6);
        _batteryPill.VerticalAlignment = VerticalAlignment.Center;
        _batteryPill.Visibility = Visibility.Collapsed;
    }

    private void RefreshBatteryAsync(int openSeq)
    {
        if (_getGamepadBattery == null || _batteryReading) return;
        _batteryReading = true;
        _ = Task.Run(() =>
        {
            GamepadBatteryInfo? info = null;
            try { info = _getGamepadBattery(); }
            catch (Exception ex) { CrashReporter.Log($"[OverlayWindow.RefreshBattery] {ex.Message}"); }
            DispatcherQueue.TryEnqueue(() =>
            {
                _batteryReading = false;
                if (openSeq != _openCount || !IsOpen) return;
                ApplyBatteryUi(info);
            });
        });
    }

    private void ApplyBatteryUi(GamepadBatteryInfo? info)
    {
        if (info is not { } b)
        {
            _batteryPill.Visibility = Visibility.Collapsed;
            return;
        }

        _batteryText.Text = GamepadBatteryService.FormatLabel(b);
        _batteryFill.Width = Math.Max(2, Math.Round(16.0 * GamepadBatteryService.FillFraction(b)));

        Brush accent = b.Status == GamepadBatteryStatus.Wired
            ? TabsTheme.B(TabsTheme.TextSecondary)
            : GamepadBatteryService.IsLow(b)
                ? UIFactory.GetBrush("#E86868")
                : GamepadBatteryService.IsMedium(b)
                    ? UIFactory.GetBrush("#E8B84A")
                    : UIFactory.GetBrush("#5ECB7D");
        _batteryFill.Background = accent;
        _batteryText.Foreground = GamepadBatteryService.IsLow(b) ? accent : TabsTheme.B(TabsTheme.TextPrimary);
        _batteryPill.Visibility = Visibility.Visible;
    }

    /// <summary>The game the overlay is open over (null when closed).</summary>
    internal RenoDXCommander.ViewModels.GameCardViewModel? CurrentCard => IsOpen ? _game?.Card : null;

    /// <summary>Esc / B: out of the screenshot viewer first, then back to the game.</summary>
    private void GoBack()
    {
        if (_upMode) { ExitUltraPlus(); return; }
        if (_capFlyoutMode) { ExitCaptureFlyout(); return; }
        if (ViewerOpen) { CloseViewer(); return; }
        Close(returnToGame: true);
    }

    private bool _padUsed;

    private void UpdateHint()
    {
        _hint.Text = _padUsed
            ? L("D-pad: move    A: select    B: back    LB / RB: previous / next column (screenshot when one is open)    Right stick: scroll    Hold View + Menu: close")
            : L("Press {0} or Esc to go back to the game", _hotkeyText());
    }

    /// <summary>A controller action while the overlay is open (MainWindow.Overlay.cs reads the controller).</summary>
    internal void HandlePad(PadAction action)
    {
        if (!IsOpen || Content?.XamlRoot is not { } xamlRoot) return;
        // Ultra+ settings: no controller yet (the game reads the pad too); B still goes back to the dashboard
        if (_upMode) { if (action == PadAction.Back) ExitUltraPlus(); return; }
        if (_capFlyoutMode) { if (action == PadAction.Back) ExitCaptureFlyout(); return; }
        if (!_padUsed) { _padUsed = true; UpdateHint(); }
        var focused = FocusManager.GetFocusedElement(xamlRoot) as DependencyObject;
        switch (action)
        {
            case PadAction.Up:
            case PadAction.Down:
            case PadAction.Left:
            case PadAction.Right:
                var dir = action switch
                {
                    PadAction.Up => Microsoft.UI.Xaml.Input.FocusNavigationDirection.Up,
                    PadAction.Down => Microsoft.UI.Xaml.Input.FocusNavigationDirection.Down,
                    PadAction.Left => Microsoft.UI.Xaml.Input.FocusNavigationDirection.Left,
                    _ => Microsoft.UI.Xaml.Input.FocusNavigationDirection.Right,
                };
                // The screenshot viewer: left / right step through screenshots unless a button row has focus
                if (focused is not Button && ViewerOpen && action is PadAction.Left or PadAction.Right)
                {
                    OpenViewer(_viewerIndex + (action == PadAction.Left ? -1 : 1));
                    break;
                }
                var options = new Microsoft.UI.Xaml.Input.FindNextElementOptions { SearchRoot = Content };
                if (focused == null) { FocusColumn(0); break; }
                if (Microsoft.UI.Xaml.Input.FocusManager.FindNextElement(dir, options) is Control next)
                    next.Focus(FocusState.Keyboard);
                break;
            case PadAction.Select:
                if (focused is Button b && b.IsEnabled
                    && new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(b) is { } peer)
                    peer.Invoke();
                else if (focused is TextBox tb) tb.Focus(FocusState.Keyboard);
                break;
            case PadAction.Back:
                GoBack();
                break;
            case PadAction.PrevGame:
                if (ViewerOpen) OpenViewer(_viewerIndex - 1, "Previous"); // a screenshot is open: previous one
                else StepColumn(focused, -1);
                break;
            case PadAction.NextGame:
                if (ViewerOpen) OpenViewer(_viewerIndex + 1, "Next");
                else StepColumn(focused, 1);
                break;
        }
    }

    /// <summary>Right stick: scroll the column with focus (or the screenshot viewer).</summary>
    internal void PadScroll(double pixels)
    {
        if (!IsOpen || pixels == 0 || Content?.XamlRoot is not { } xamlRoot) return;
        if (_upMode) return;
        var sv = ViewerOpen ? _viewerScroller
            : ScrollerOf(FocusManager.GetFocusedElement(xamlRoot) as DependencyObject) ?? FirstVisibleScroller();
        sv?.ChangeView(null, Math.Max(0, sv.VerticalOffset + pixels), null, disableAnimation: true);
    }

    internal static string FormatDuration(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        if (t.TotalMinutes < 1) return L("less than a minute");
        if (t.TotalHours < 1) return L("{0} min", (int)t.TotalMinutes);
        return L("{0} h {1} min", (int)t.TotalHours, t.Minutes);
    }
}
