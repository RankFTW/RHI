// OverlayWindow.Capture.cs — right-side Recording & Instant Replay flyout in the RHI Overlay
// (matching OverlayWindow.UltraPlus.cs): shrinks to a 480px panel on the right of the monitor so the
// game stays visible and unpaused on the left. Can be opened from the Overlay's "Recording" button
// (Back returns to the dashboard) or directly via its own dedicated hotkey (default Alt+Z), bypassing
// the full Overlay completely (Close / Esc / hotkey again returns straight to the game).

using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Overlay;

internal sealed partial class OverlayWindow
{
    private const double CaptureFlyoutWidth = 480; // layout units

    private Grid? _capRoot;
    private bool _capFlyoutMode;
    private bool _capFlyoutDirect;
    private TextBlock? _ovCapStatus;
    private Button? _ovCapRecBtn;
    private Button? _ovCapReplayToggleBtn;
    private Button? _ovCapReplaySaveBtn;

    internal bool IsCaptureFlyoutOpen => IsOpen && _capFlyoutMode;

    internal Func<Task<CaptureSaveResult>>? OnToggleCaptureReplay { get; set; }
    internal Func<Task<CaptureSaveResult>>? OnRecordRegion { get; set; }
    internal Func<Task<CaptureScreenshotResult>>? OnSnipImage { get; set; }
    internal Action? OnCaptureSettingsChanged { get; set; }

    private static readonly int[] OvReplayDurations = { 15, 30, 60, 120, 300 };
    private static readonly int[] OvFpsChoices = { 30, 60, 120 };
    private static readonly int[] OvResChoices = { 0, 1440, 1080 };
    private static readonly int[] OvMaxSizeChoices = { 0, 10, 25, 50, 99, 250, 500 };
    private static readonly string[] OvCornerChoices =
    {
        CaptureProtocol.CornerTopLeft,
        CaptureProtocol.CornerTopRight,
        CaptureProtocol.CornerBottomLeft,
        CaptureProtocol.CornerBottomRight,
    };
    private static readonly string[] OvAudioQualityChoices =
    {
        CaptureProtocol.AudioAac128,
        CaptureProtocol.AudioAac192,
        CaptureProtocol.AudioFlac,
    };

    /// <summary>Switches an already-open Overlay dashboard into the right-side Recording flyout.</summary>
    internal void EnterCaptureFlyout()
    {
        if (_capFlyoutMode || !IsOpen) return;
        if (_upMode) ExitUltraPlus();

        var scale = Math.Max(1, _dashRoot.XamlRoot?.RasterizationScale ?? 1);
        var title = _game?.Card?.GameName ?? _title.Text;
        _capFlyoutDirect = false;
        _capRoot = BuildCaptureFlyoutRoot(title, direct: false);
        _capFlyoutMode = true;
        Content = _capRoot;
        GamePauser.Resume(); // keep the game live while adjusting capture settings

        PositionCaptureFlyout(scale);
        UpdateOverlayCaptureCard();
        CrashReporter.Log($"[OverlayWindow.Capture] Entered flyout from overlay for '{title}'");
    }

    /// <summary>
    /// Opens the right-side Recording flyout directly over the foreground monitor/game, bypassing the full
    /// RHI Overlay dashboard (triggered by the dedicated Recording menu hotkey, default Alt+Z).
    /// </summary>
    internal void OpenCaptureFlyoutDirect(ForegroundGame? game, IntPtr targetHwnd)
    {
        _game = game;
        _openCount++;
        _gameStart = null;
        if (_upMode) ExitUltraPlus(closing: true);

        // Determine the monitor of the foreground window (or primary monitor)
        var info = new OverlayNative.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<OverlayNative.MONITORINFO>() };
        var monitor = OverlayNative.MonitorFromWindow(targetHwnd != IntPtr.Zero ? targetHwnd : _hwnd, OverlayNative.MONITOR_DEFAULTTONEAREST);
        if (monitor != IntPtr.Zero && OverlayNative.GetMonitorInfo(monitor, ref info))
        {
            var r = info.rcMonitor;
            _monitorRect = new RectInt32(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
        }

        var title = game?.Card?.GameName
            ?? (game?.ExePath != null ? Path.GetFileNameWithoutExtension(game.ExePath) : L("Desktop"));

        _capFlyoutDirect = true;
        _capRoot = BuildCaptureFlyoutRoot(title, direct: true);
        _capFlyoutMode = true;
        Content = _capRoot;

        var scale = Math.Max(1, _capRoot.XamlRoot?.RasterizationScale ?? _dashRoot.XamlRoot?.RasterizationScale ?? 1);
        PositionCaptureFlyout(scale);

        IsOpen = true;
        _closing = false;
        AppWindow.Show(true);
        Activate();
        if (!OverlayNative.SetForegroundWindow(_hwnd))
        {
            NativeInterop.keybd_event(NativeInterop.VK_MENU, 0, 0, UIntPtr.Zero);
            NativeInterop.keybd_event(NativeInterop.VK_MENU, 0, NativeInterop.KEYEVENTF_KEYUP, UIntPtr.Zero);
            OverlayNative.SetForegroundWindow(_hwnd);
        }

        // Re-apply scaled width once XamlRoot reports exact monitor DPI
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (IsOpen && _capFlyoutMode && _capRoot?.XamlRoot is { } xr)
                PositionCaptureFlyout(Math.Max(1, xr.RasterizationScale));
        });

        UpdateOverlayCaptureCard();
        _timer.Start();
        CrashReporter.Log($"[OverlayWindow.Capture] Opened direct flyout for '{title}'");
    }

    private void PositionCaptureFlyout(double scale)
    {
        if (_monitorRect.Width <= 0 || _monitorRect.Height <= 0) return;
        int width = (int)Math.Min(Math.Round(CaptureFlyoutWidth * scale), _monitorRect.Width * 0.45);
        AppWindow.MoveAndResize(new RectInt32(_monitorRect.X + _monitorRect.Width - width, _monitorRect.Y, width, _monitorRect.Height));
    }

    /// <summary>
    /// Exits the Recording flyout. When opened directly via hotkey, closes the window back to the game;
    /// when opened from the Overlay dashboard, returns to the full dashboard.
    /// When <paramref name="closing"/> is true, leaves content in the window (avoiding WinUI resize+hide crash).
    /// </summary>
    private void ExitCaptureFlyout(bool closing = false)
    {
        if (!_capFlyoutMode) return;
        bool wasDirect = _capFlyoutDirect;
        _capFlyoutMode = false;
        _capFlyoutDirect = false;
        _ovCapStatus = null;
        _ovCapRecBtn = null;
        _ovCapReplayToggleBtn = null;
        _ovCapReplaySaveBtn = null;
        if (closing) return;
        if (wasDirect)
        {
            Close(returnToGame: true);
            return;
        }
        Content = _dashRoot;
        if (_monitorRect.Width > 0) AppWindow.MoveAndResize(_monitorRect);
        if (_settings().RhiOverlayPauseGame && _game?.Card != null)
            PauseGameAsync(_game).SafeFireAndForget("OverlayWindow.PauseGame");
        UpdateCaptureButtons();
        _backButton.Focus(FocusState.Programmatic);
    }

    private Grid BuildCaptureFlyoutRoot(string gameName, bool direct)
    {
        var st = _settings();
        var cap = App.Services.GetRequiredService<ICaptureService>();

        var root = new Grid
        {
            Background = UIFactory.ThemedBrush(Windows.UI.Color.FromArgb(0xDC, 0x0B, 0x0F, 0x17)),
            Padding = new Thickness(22, 22, 22, 16),
            RowSpacing = 14,
        };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // header
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // status + action buttons
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // scrollable settings
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // footer hint
        root.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Escape)
            {
                e.Handled = true;
                ExitCaptureFlyout();
            }
        };

        // Header
        var header = new Grid { ColumnSpacing = 12 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titles = new StackPanel { Spacing = 2 };
        titles.Children.Add(new TextBlock
        {
            Text = L("RECORDING & INSTANT REPLAY"),
            FontSize = 11,
            CharacterSpacing = 120,
            Foreground = TabsTheme.B(TabsTheme.TextMuted),
        });
        titles.Children.Add(new TextBlock
        {
            Text = gameName,
            FontSize = 22,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = TabsTheme.B(TabsTheme.TextPrimary),
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        header.Children.Add(titles);

        var closeBtn = new Button { Content = direct ? L("Close") : L("Back") };
        TabsTheme.Apply(closeBtn, TabsTheme.BlueButton, height: 36, fontSize: 13);
        closeBtn.Click += (_, _) => ExitCaptureFlyout();
        Grid.SetColumn(closeBtn, 1);
        header.Children.Add(closeBtn);
        root.Children.Add(header);

        // Status + Actions card
        var topBox = new StackPanel { Spacing = 10 };
        _ovCapStatus = new TextBlock
        {
            FontSize = 13,
            Foreground = TabsTheme.B(TabsTheme.TextSecondary),
            TextWrapping = TextWrapping.Wrap,
        };
        topBox.Children.Add(_ovCapStatus);

        var actions = new Controls.WrapPanel { HorizontalSpacing = 8, VerticalSpacing = 8 };
        _ovCapRecBtn = new Button { Content = L("Record") };
        TabsTheme.Apply(_ovCapRecBtn, TabsTheme.BlueButton, height: 36, fontSize: 13);
        _ovCapRecBtn.Click += async (_, _) =>
        {
            if (OnToggleCaptureRecord == null) return;
            _ovCapRecBtn.IsEnabled = false;
            try
            {
                await OnToggleCaptureRecord();
                UpdateCaptureButtons();
            }
            catch (Exception ex) { CrashReporter.Log($"[OverlayWindow.Capture] Record click — {ex.Message}"); }
            finally { if (_ovCapRecBtn != null) _ovCapRecBtn.IsEnabled = true; }
        };
        actions.Children.Add(_ovCapRecBtn);

        var regionRecBtn = new Button { Content = L("Record region") };
        TabsTheme.Apply(regionRecBtn, TabsTheme.IconButton, height: 36, fontSize: 13);
        ToolTipService.SetToolTip(regionRecBtn, L("Drag a box on the screen or game window to record just that region (copies to clipboard when stopped)."));
        regionRecBtn.Click += (_, _) =>
        {
            if (OnRecordRegion == null) return;
            OnRecordRegion().SafeFireAndForget("OverlayWindow.Capture.RegionRecord");
        };
        actions.Children.Add(regionRecBtn);

        var snipImgBtn = new Button { Content = L("Snip image") };
        TabsTheme.Apply(snipImgBtn, TabsTheme.IconButton, height: 36, fontSize: 13);
        ToolTipService.SetToolTip(snipImgBtn, L("Drag a box on the screen or game window to save an HDR PNG (or SDR PNG) and copy it to the clipboard."));
        snipImgBtn.Click += (_, _) =>
        {
            if (OnSnipImage == null) return;
            OnSnipImage().SafeFireAndForget("OverlayWindow.Capture.SnipImage");
        };
        actions.Children.Add(snipImgBtn);

        _ovCapReplayToggleBtn = new Button { Content = L("Start replay") };
        TabsTheme.Apply(_ovCapReplayToggleBtn, TabsTheme.IconButton, height: 36, fontSize: 13);
        _ovCapReplayToggleBtn.Click += async (_, _) =>
        {
            if (OnToggleCaptureReplay == null) return;
            _ovCapReplayToggleBtn.IsEnabled = false;
            try
            {
                await OnToggleCaptureReplay();
                UpdateCaptureButtons();
            }
            catch (Exception ex) { CrashReporter.Log($"[OverlayWindow.Capture] Replay toggle — {ex.Message}"); }
            finally { if (_ovCapReplayToggleBtn != null) _ovCapReplayToggleBtn.IsEnabled = true; }
        };
        actions.Children.Add(_ovCapReplayToggleBtn);

        _ovCapReplaySaveBtn = new Button { Content = L("Save replay") };
        TabsTheme.Apply(_ovCapReplaySaveBtn, TabsTheme.IconButton, height: 36, fontSize: 13);
        _ovCapReplaySaveBtn.Click += async (_, _) =>
        {
            if (OnSaveCaptureReplay == null) return;
            _ovCapReplaySaveBtn.IsEnabled = false;
            _ovCapReplaySaveBtn.Content = L("Saving...");
            try
            {
                var res = await OnSaveCaptureReplay();
                if (_ovCapReplaySaveBtn != null)
                    _ovCapReplaySaveBtn.Content = res.Ok ? L("Replay saved") : L("Save failed");
                await Task.Delay(1500);
                UpdateCaptureButtons();
            }
            catch (Exception ex) { CrashReporter.Log($"[OverlayWindow.Capture] Save replay — {ex.Message}"); }
            finally { if (_ovCapReplaySaveBtn != null) _ovCapReplaySaveBtn.IsEnabled = true; }
        };
        actions.Children.Add(_ovCapReplaySaveBtn);

        var openFolderBtn = new Button { Content = L("Open folder") };
        TabsTheme.Apply(openFolderBtn, TabsTheme.IconButton, height: 36, fontSize: 13);
        openFolderBtn.Click += (_, _) =>
        {
            var rootDir = string.IsNullOrWhiteSpace(st.CaptureOutputFolder)
                ? CaptureProtocol.DefaultOutputFolder()
                : st.CaptureOutputFolder;
            var dir = Path.Combine(rootDir, CaptureProtocol.SanitizeName(gameName));
            try
            {
                Directory.CreateDirectory(dir);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dir) { UseShellExecute = true });
            }
            catch (Exception ex) { CrashReporter.Log($"[OverlayWindow.Capture] Open folder — {ex.Message}"); }
        };
        actions.Children.Add(openFolderBtn);

        topBox.Children.Add(actions);
        var topCard = MakeCard(L("Controls"), topBox, stretch: true);
        Grid.SetRow(topCard, 1);
        root.Children.Add(topCard);

        // Scrollable settings card
        var settingsPanel = new StackPanel { Spacing = 10 };

        void AddSectionHeader(string title, bool isFirst = false)
        {
            if (!isFirst)
            {
                settingsPanel.Children.Add(new Border
                {
                    Height = 1,
                    Background = UIFactory.Brush(ResourceKeys.BorderDefaultBrush),
                    Margin = new Thickness(0, 6, 0, 2),
                });
            }
            settingsPanel.Children.Add(new TextBlock
            {
                Text = title.ToUpperInvariant(),
                FontSize = 11,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                CharacterSpacing = 80,
                Foreground = TabsTheme.B(TabsTheme.TextMuted),
                Margin = new Thickness(0, isFirst ? 0 : 2, 0, 0),
            });
        }

        var presets = new CapturePresetControls();
        ComboBox AddOpt(string label, string tip, string[] items, int selectedIdx, Action<int> onChanged)
        {
            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(185) });
            var lbl = new TextBlock
            {
                Text = label,
                FontSize = 13,
                Foreground = TabsTheme.B(TabsTheme.TextPrimary),
                VerticalAlignment = VerticalAlignment.Center,
            };
            var cb = new ComboBox
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                FontSize = 12.5,
            };
            foreach (var it in items) cb.Items.Add(new ComboBoxItem { Content = it });
            cb.SelectedIndex = Math.Clamp(selectedIdx, 0, Math.Max(0, items.Length - 1));
            ToolTipService.SetToolTip(lbl, tip);
            ToolTipService.SetToolTip(cb, tip);
            cb.SelectionChanged += (_, _) =>
            {
                if (presets.Updating || cb.SelectedIndex < 0) return;
                onChanged(cb.SelectedIndex);
                _saveSettings();
                OnCaptureSettingsChanged?.Invoke();
                UpdateOverlayCaptureCard();
            };
            Grid.SetColumn(cb, 1);
            row.Children.Add(lbl);
            row.Children.Add(cb);
            settingsPanel.Children.Add(row);
            return cb;
        }

        AddSectionHeader(L("Video & Quality"), isFirst: true);

        var presetCombo = AddOpt(L("Recording preset"), CapturePresets.Tip, CapturePresets.Labels,
            Array.IndexOf(CapturePresets.Names, st.CapturePreset), i => st.ApplyCapturePreset(CapturePresets.Names[i]));
        var presetSummary = new TextBlock
        {
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = TabsTheme.B(TabsTheme.TextMuted),
        };
        settingsPanel.Children.Add(presetSummary);

        AddOpt(L("Capture target"),
            L("Auto records the active game window when one is in front, or the desktop otherwise. Desktop always records the full monitor."),
            new[] { L("Auto (game / desktop)"), L("Desktop (full monitor)") },
            string.Equals(st.CaptureTarget, CaptureProtocol.TargetDesktop, StringComparison.OrdinalIgnoreCase) ? 1 : 0,
            i => st.CaptureTarget = i == 1 ? CaptureProtocol.TargetDesktop : CaptureProtocol.TargetAuto);

        int codecIdx = st.CaptureCodec switch { CaptureProtocol.CodecAv1 => 1, CaptureProtocol.CodecH264 => 2, _ => 0 };
        var codecCombo = AddOpt(L("Video codec"),
            L("HEVC (H.265) for 10-bit HDR10, AV1 for smaller files on supported GPUs, H.264 for SDR."),
            new[] { "HEVC (H.265)", "AV1", "H.264" }, codecIdx,
            i => st.CaptureCodec = i switch { 1 => CaptureProtocol.CodecAv1, 2 => CaptureProtocol.CodecH264, _ => CaptureProtocol.CodecHevc });

        int hdrIdx = st.CaptureHdrMode switch { CaptureProtocol.HdrTonemap => 1, CaptureProtocol.HdrSdr => 2, _ => 0 };
        var hdrCombo = AddOpt(L("HDR recording"),
            L("Auto records 10-bit HDR10 when Windows HDR is active; Tonemap converts HDR to SDR."),
            new[] { L("Auto (10-bit HDR10)"), L("Tonemap to SDR"), L("SDR only") }, hdrIdx,
            i => st.CaptureHdrMode = i switch { 1 => CaptureProtocol.HdrTonemap, 2 => CaptureProtocol.HdrSdr, _ => CaptureProtocol.HdrAuto });

        var rangeCombo = AddOpt(L("Colour range"),
            L("Limited (standard): TV/broadcast range (16–235 / 64–940) — best compatibility with YouTube, Discord, browsers and TVs. Full: uses the entire 0–255 / 0–1023 range for extra precision in DaVinci Resolve, Premiere, mpv and madVR."),
            new[] { L("Limited (standard)"), L("Full") },
            string.Equals(st.CaptureColorRange, CaptureProtocol.RangeFull, StringComparison.OrdinalIgnoreCase) ? 1 : 0,
            i => st.CaptureColorRange = i == 1 ? CaptureProtocol.RangeFull : CaptureProtocol.RangeLimited);

        var fpsCombo = AddOpt(L("Frame rate"),
            L("Target recording frame rate."),
            new[] { "30 fps", "60 fps", "120 fps" }, Math.Max(0, Array.IndexOf(OvFpsChoices, st.CaptureFps)),
            i => st.CaptureFps = OvFpsChoices[i]);

        var resolutionCombo = AddOpt(L("Resolution"),
            L("Native records full resolution; 1440p and 1080p downscale on the GPU."),
            new[] { L("Native"), "1440p", "1080p" }, Math.Max(0, Array.IndexOf(OvResChoices, st.CaptureMaxHeight)),
            i => st.CaptureMaxHeight = OvResChoices[i]);

        var bitrateCombo = AddOpt(L("Bitrate"),
            L("Higher bitrate gives sharper video in fast motion and 4K HDR."),
            CapturePresets.BitrateLabels, Math.Max(0, Array.IndexOf(CapturePresets.Bitrates, st.CaptureBitrateMbps)),
            i => st.CaptureBitrateMbps = CapturePresets.Bitrates[i]);

        int ovMaxPreset = Array.IndexOf(OvMaxSizeChoices, st.CaptureMaxFileSizeMb);
        bool ovIsCustomMax = ovMaxPreset < 0 && st.CaptureMaxFileSizeMb > 0;
        var ovCustomRow = new Grid
        {
            ColumnSpacing = 10,
            Visibility = ovIsCustomMax ? Visibility.Visible : Visibility.Collapsed,
        };
        ovCustomRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ovCustomRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(185) });
        ovCustomRow.Children.Add(new TextBlock
        {
            Text = L("Custom max size (MB)"),
            FontSize = 13,
            Foreground = TabsTheme.B(TabsTheme.TextPrimary),
            VerticalAlignment = VerticalAlignment.Center,
        });
        var ovCustomBox = new TextBox
        {
            Text = (st.CaptureMaxFileSizeMb > 0 ? st.CaptureMaxFileSizeMb : 100).ToString(System.Globalization.CultureInfo.InvariantCulture),
            PlaceholderText = "100",
            FontSize = 12.5,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        void CommitOvCustomMax()
        {
            if (int.TryParse(ovCustomBox.Text.Trim(), out int mb) && mb > 0)
            {
                mb = Math.Clamp(mb, 1, 102400);
                ovCustomBox.Text = mb.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (st.CaptureMaxFileSizeMb != mb)
                {
                    st.CaptureMaxFileSizeMb = mb;
                    _saveSettings();
                    OnCaptureSettingsChanged?.Invoke();
                    UpdateOverlayCaptureCard();
                }
            }
        }
        ovCustomBox.LostFocus += (_, _) => CommitOvCustomMax();
        ovCustomBox.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Enter)
            {
                e.Handled = true;
                CommitOvCustomMax();
            }
        };
        Grid.SetColumn(ovCustomBox, 1);
        ovCustomRow.Children.Add(ovCustomBox);

        AddOpt(L("Max file size"),
            L("Caps saved MP4 size (e.g. 99 MB for Discord or web uploads). Instant Replay trims the oldest frames to stay under the cap; manual recording stops cleanly at the cap."),
            new[] { L("Unlimited"), "10 MB", "25 MB", "50 MB", "99 MB", "250 MB", "500 MB", L("Custom") },
            ovIsCustomMax ? OvMaxSizeChoices.Length : Math.Max(0, ovMaxPreset),
            i =>
            {
                bool custom = i >= OvMaxSizeChoices.Length;
                ovCustomRow.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;
                if (custom)
                    CommitOvCustomMax();
                else
                    st.CaptureMaxFileSizeMb = OvMaxSizeChoices[i];
            });
        settingsPanel.Children.Add(ovCustomRow);

        AddSectionHeader(L("Instant Replay"));

        AddOpt(L("Replay length"),
            L("How many seconds Instant Replay keeps in RAM."),
            new[] { L("15 seconds"), L("30 seconds"), L("1 minute"), L("2 minutes"), L("5 minutes") },
            Math.Max(0, Array.IndexOf(OvReplayDurations, st.CaptureReplaySeconds)),
            i => st.CaptureReplaySeconds = OvReplayDurations[i]);

        AddOpt(L("Arm replay only in games"),
            L("When On, Instant Replay automatically arms when a tracked game starts and disarms when it closes, keeping your GPU encoder completely idle on the desktop."),
            new[] { L("Off"), L("On") }, st.CaptureReplayOnlyInGame ? 1 : 0,
            i => st.CaptureReplayOnlyInGame = i == 1);

        AddSectionHeader(L("Audio"));

        AddOpt(L("System audio"),
            L("Capture game and Windows system audio."),
            new[] { L("Off"), L("On") }, st.CaptureAudioEnabled ? 1 : 0,
            i => st.CaptureAudioEnabled = i == 1);

        var audioCombo = AddOpt(L("Audio quality"),
            L("192 kbps (AAC) is the highest built-in Windows AAC bitrate and plays everywhere (Discord, browsers, phones). 128 kbps (AAC) makes slightly smaller files. Lossless (FLAC) records bit-perfect 48 kHz audio for video editors and VLC."),
            new[] { L("128 kbps (AAC)"), L("192 kbps (AAC)"), L("Lossless (FLAC)") },
            Math.Max(0, Array.IndexOf(OvAudioQualityChoices, CaptureProtocol.NormalizeAudioQuality(st.CaptureAudioQuality))),
            i => st.CaptureAudioQuality = OvAudioQualityChoices[i]);
        presets.Attach(st, presetCombo, presetSummary, codecCombo, hdrCombo, rangeCombo, fpsCombo,
            resolutionCombo, bitrateCombo, audioCombo, UpdateOverlayCaptureCard);

        AddOpt(L("Audio channels"),
            L("Stereo (downmix) mixes 5.1/7.1 down to stereo for best compatibility everywhere (Discord, browsers, headphones). Surround keeps native 5.1 on AAC/FLAC and native 7.1 on Lossless FLAC (7.1 folds to 5.1 on AAC; stereo devices always record stereo)."),
            new[] { L("Stereo (downmix)"), L("Surround (keep 5.1 / 7.1)") },
            string.Equals(st.CaptureAudioChannels, CaptureProtocol.AudioChannelsSurround, StringComparison.OrdinalIgnoreCase) ? 1 : 0,
            i => st.CaptureAudioChannels = i == 1 ? CaptureProtocol.AudioChannelsSurround : CaptureProtocol.AudioChannelsStereo);

        AddOpt(L("Microphone"),
            L("Capture your default microphone."),
            new[] { L("Off"), L("On") }, st.CaptureMicEnabled ? 1 : 0,
            i => st.CaptureMicEnabled = i == 1);

        AddOpt(L("Separate mic audio track"),
            L("When On, saves your microphone on a second audio track in the MP4 so you can adjust or mute it separately in a video editor. When Off, mixes mic into the main audio track."),
            new[] { L("Off"), L("On") }, st.CaptureSeparateMicTrack ? 1 : 0,
            i => st.CaptureSeparateMicTrack = i == 1);

        AddOpt(L("Snip / clip sound"),
            L("Plays a short ding sound when a screenshot snip, snipped video, or Instant Replay finishes saving."),
            new[] { L("Off"), L("On") }, st.CaptureSoundEnabled ? 1 : 0,
            i => st.CaptureSoundEnabled = i == 1);

        AddSectionHeader(L("Indicators & Cursor"));

        AddOpt(L("Instant Replay indicator"),
            L("Shows a small green dot in the chosen screen corner while Instant Replay is armed (excluded from recordings and never steals game focus)."),
            new[] { L("Off"), L("On") }, st.CaptureReplayIndicator ? 1 : 0,
            i => st.CaptureReplayIndicator = i == 1);

        AddOpt(L("Recording indicator"),
            L("Shows a small red dot in the chosen screen corner while recording (excluded from recordings and never steals game focus)."),
            new[] { L("Off"), L("On") }, st.CaptureRecordIndicator ? 1 : 0,
            i => st.CaptureRecordIndicator = i == 1);

        AddOpt(L("Indicator corner"),
            L("Which corner of the screen shows the Instant Replay (green) and Recording (red) indicator dots."),
            new[] { L("Top left"), L("Top right"), L("Bottom left"), L("Bottom right") },
            Math.Max(0, Array.IndexOf(OvCornerChoices, CaptureProtocol.NormalizeCorner(st.CaptureIndicatorCorner))),
            i => st.CaptureIndicatorCorner = OvCornerChoices[i]);

        AddOpt(L("Include mouse cursor"),
            L("Include the Windows cursor in recordings."),
            new[] { L("Off"), L("On") }, st.CaptureIncludeCursor ? 1 : 0,
            i => st.CaptureIncludeCursor = i == 1);

        AddOpt(L("Save snipped images to disk"),
            L("When On, snipped images are saved to your Screenshots folder and copied to the clipboard. When Off, snipped images go straight to the clipboard without saving a file to disk."),
            new[] { L("Off (clipboard only)"), L("On") }, st.CaptureSaveSnipToDisk ? 1 : 0,
            i => st.CaptureSaveSnipToDisk = i == 1);

        if (cap.Capabilities is { } c)
        {
            settingsPanel.Children.Add(new TextBlock
            {
                Text = c.Codecs.Count > 0
                    ? $"{c.GpuName} · {string.Join("/", c.Codecs.Select(x => x.ToUpperInvariant()))}{(c.Hdr10Supported ? " · HDR10" : "")}"
                    : L("No hardware video encoder found on {0} — video recording requires NVENC, AMD AMF, or Intel QSV (image snips still work).",
                        string.IsNullOrWhiteSpace(c.GpuName) ? L("this GPU") : c.GpuName),
                FontSize = 11.5,
                Foreground = c.Codecs.Count > 0 ? TabsTheme.B(TabsTheme.TextMuted) : UIFactory.Brush(ResourceKeys.AccentAmberBrush),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0),
            });
        }

        var settingsScroll = new ScrollViewer
        {
            Content = MakeCard(L("Capture settings"), settingsPanel, stretch: true),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        Grid.SetRow(settingsScroll, 2);
        root.Children.Add(settingsScroll);

        var hint = new TextBlock
        {
            Text = direct
                ? L("Press {0} or Esc to close", HotkeyManager.FormatHotkeyDisplay(st.CaptureOverlayHotkey))
                : L("Press Esc to return to the overlay"),
            FontSize = 12,
            Foreground = TabsTheme.B(TabsTheme.TextMuted),
        };
        Grid.SetRow(hint, 3);
        root.Children.Add(hint);

        return root;
    }

    internal void RefreshCaptureStatus() => UpdateCaptureButtons();

    private void UpdateOverlayCaptureCard()
    {
        if (_ovCapStatus == null) return;
        var cap = App.Services.GetRequiredService<ICaptureService>();
        var st = _settings();
        var s = cap.LastStatus;

        if (_ovCapRecBtn != null && _ovCapRecBtn.IsEnabled)
            _ovCapRecBtn.Content = s.Recording ? L("Stop REC") : L("Record");
        if (_ovCapReplayToggleBtn != null && _ovCapReplayToggleBtn.IsEnabled)
            _ovCapReplayToggleBtn.Content = s.ReplayArmed ? L("Stop replay") : L("Start replay");
        if (_ovCapReplaySaveBtn != null)
        {
            _ovCapReplaySaveBtn.IsEnabled = s.ReplayArmed;
            if (s.ReplayArmed && _ovCapReplaySaveBtn.Content is string txt && txt != L("Saving...") && txt != L("Replay saved"))
                _ovCapReplaySaveBtn.Content = L("Save replay");
        }

        int ramMb = CaptureProtocol.EstimateReplayRamMb(st.CaptureReplaySeconds, st.CaptureBitrateMbps, st.CaptureMaxFileSizeMb);
        if (s.Recording)
            _ovCapStatus.Text = L("Recording ({0}{1}) · Changes apply to the next recording.", (s.ActiveCodec ?? st.CaptureCodec).ToUpperInvariant(), s.HdrActive ? " HDR10" : "");
        else if (s.ReplayArmed)
            _ovCapStatus.Text = L("Instant Replay armed ({0}s, ~{1} MB RAM) · Settings apply automatically.", st.CaptureReplaySeconds, ramMb);
        else
            _ovCapStatus.Text = L("Ready · Record: {0} · Save replay: {1}", HotkeyManager.FormatHotkeyDisplay(st.CaptureRecordHotkey), HotkeyManager.FormatHotkeyDisplay(st.CaptureReplaySaveHotkey));
    }
}
