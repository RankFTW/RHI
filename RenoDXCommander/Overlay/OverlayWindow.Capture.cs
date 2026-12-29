// OverlayWindow.Capture.cs — in-game Recording & Instant Replay card inside the RHI Overlay:
// start/stop recording, arm/disarm and save Instant Replay, and change capture settings live
// without leaving the game.

using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Overlay;

internal sealed partial class OverlayWindow
{
    private TextBlock? _ovCapStatus;
    private Button? _ovCapRecBtn;
    private Button? _ovCapReplayToggleBtn;
    private Button? _ovCapReplaySaveBtn;

    internal Func<Task<CaptureSaveResult>>? OnToggleCaptureReplay { get; set; }
    internal Action? OnCaptureSettingsChanged { get; set; }

    private static readonly int[] OvReplayDurations = { 15, 30, 60, 120, 300 };
    private static readonly int[] OvFpsChoices = { 30, 60, 120 };
    private static readonly int[] OvResChoices = { 0, 1440, 1080 };
    private static readonly int[] OvBitrateChoices = { 20, 40, 60, 80, 100 };

    private void BuildCaptureCard()
    {
        var cap = App.Services.GetRequiredService<ICaptureService>();
        if (!cap.IsHelperAvailable) return;
        var st = _settings();
        if (!st.CaptureEnabled) return;

        var body = new StackPanel { Spacing = 10 };

        _ovCapStatus = new TextBlock
        {
            FontSize = 13,
            Foreground = TabsTheme.B(TabsTheme.TextSecondary),
            TextWrapping = TextWrapping.Wrap,
        };
        body.Children.Add(_ovCapStatus);

        // Action buttons
        var actions = new Controls.WrapPanel { HorizontalSpacing = 8, VerticalSpacing = 8 };
        _ovCapRecBtn = new Button { Content = L("Record") };
        TabsTheme.Apply(_ovCapRecBtn, TabsTheme.BlueButton, height: 34, fontSize: 13);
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
            finally { _ovCapRecBtn.IsEnabled = true; }
        };
        actions.Children.Add(_ovCapRecBtn);

        _ovCapReplayToggleBtn = new Button { Content = L("Start replay") };
        TabsTheme.Apply(_ovCapReplayToggleBtn, TabsTheme.IconButton, height: 34, fontSize: 13);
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
            finally { _ovCapReplayToggleBtn.IsEnabled = true; }
        };
        actions.Children.Add(_ovCapReplayToggleBtn);

        _ovCapReplaySaveBtn = new Button { Content = L("Save replay") };
        TabsTheme.Apply(_ovCapReplaySaveBtn, TabsTheme.IconButton, height: 34, fontSize: 13);
        _ovCapReplaySaveBtn.Click += async (_, _) =>
        {
            if (OnSaveCaptureReplay == null) return;
            _ovCapReplaySaveBtn.IsEnabled = false;
            _ovCapReplaySaveBtn.Content = L("Saving...");
            try
            {
                var res = await OnSaveCaptureReplay();
                _ovCapReplaySaveBtn.Content = res.Ok ? L("Replay saved") : L("Save failed");
                await Task.Delay(1500);
                UpdateCaptureButtons();
            }
            catch (Exception ex) { CrashReporter.Log($"[OverlayWindow.Capture] Save replay — {ex.Message}"); }
            finally { _ovCapReplaySaveBtn.IsEnabled = true; }
        };
        actions.Children.Add(_ovCapReplaySaveBtn);
        body.Children.Add(actions);

        // Compact in-game settings rows
        var grid = new StackPanel { Spacing = 6 };

        void AddOpt(string label, string tip, string[] items, int selectedIdx, Action<int> onChanged)
        {
            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(165) });
            var lbl = new TextBlock
            {
                Text = label,
                FontSize = 13,
                Foreground = TabsTheme.B(TabsTheme.TextSecondary),
                VerticalAlignment = VerticalAlignment.Center,
            };
            var cb = new ComboBox
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                FontSize = 12,
            };
            foreach (var it in items) cb.Items.Add(new ComboBoxItem { Content = it });
            cb.SelectedIndex = Math.Clamp(selectedIdx, 0, Math.Max(0, items.Length - 1));
            ToolTipService.SetToolTip(lbl, tip);
            ToolTipService.SetToolTip(cb, tip);
            cb.SelectionChanged += (_, _) =>
            {
                if (cb.SelectedIndex < 0) return;
                onChanged(cb.SelectedIndex);
                _saveSettings();
                OnCaptureSettingsChanged?.Invoke();
                UpdateOverlayCaptureCard();
            };
            Grid.SetColumn(cb, 1);
            row.Children.Add(lbl);
            row.Children.Add(cb);
            grid.Children.Add(row);
        }

        int codecIdx = st.CaptureCodec switch { CaptureProtocol.CodecAv1 => 1, CaptureProtocol.CodecH264 => 2, _ => 0 };
        AddOpt(L("Video codec"),
            L("HEVC (H.265) for 10-bit HDR10, AV1 for smaller files on supported GPUs, H.264 for SDR."),
            new[] { "HEVC (H.265)", "AV1", "H.264" }, codecIdx,
            i => st.CaptureCodec = i switch { 1 => CaptureProtocol.CodecAv1, 2 => CaptureProtocol.CodecH264, _ => CaptureProtocol.CodecHevc });

        int hdrIdx = st.CaptureHdrMode switch { CaptureProtocol.HdrTonemap => 1, CaptureProtocol.HdrSdr => 2, _ => 0 };
        AddOpt(L("HDR recording"),
            L("Auto records 10-bit HDR10 when Windows HDR is active; Tonemap converts HDR to SDR."),
            new[] { L("Auto (10-bit HDR10)"), L("Tonemap to SDR"), L("SDR only") }, hdrIdx,
            i => st.CaptureHdrMode = i switch { 1 => CaptureProtocol.HdrTonemap, 2 => CaptureProtocol.HdrSdr, _ => CaptureProtocol.HdrAuto });

        AddOpt(L("Frame rate"),
            L("Target recording frame rate."),
            new[] { "30 fps", "60 fps", "120 fps" }, Math.Max(0, Array.IndexOf(OvFpsChoices, st.CaptureFps)),
            i => st.CaptureFps = OvFpsChoices[i]);

        AddOpt(L("Resolution"),
            L("Native records full resolution; 1440p and 1080p downscale on the GPU."),
            new[] { L("Native"), "1440p", "1080p" }, Math.Max(0, Array.IndexOf(OvResChoices, st.CaptureMaxHeight)),
            i => st.CaptureMaxHeight = OvResChoices[i]);

        AddOpt(L("Bitrate"),
            L("Higher bitrate gives sharper video in fast motion and 4K HDR."),
            new[] { "20 Mbps", "40 Mbps", "60 Mbps", "80 Mbps", "100 Mbps" }, Math.Max(0, Array.IndexOf(OvBitrateChoices, st.CaptureBitrateMbps)),
            i => st.CaptureBitrateMbps = OvBitrateChoices[i]);

        AddOpt(L("Replay length"),
            L("How many seconds Instant Replay keeps in RAM."),
            new[] { L("15 seconds"), L("30 seconds"), L("1 minute"), L("2 minutes"), L("5 minutes") },
            Math.Max(0, Array.IndexOf(OvReplayDurations, st.CaptureReplaySeconds)),
            i => st.CaptureReplaySeconds = OvReplayDurations[i]);

        AddOpt(L("System audio"),
            L("Capture game and Windows system audio."),
            new[] { L("Off"), L("On") }, st.CaptureAudioEnabled ? 1 : 0,
            i => st.CaptureAudioEnabled = i == 1);

        AddOpt(L("Microphone"),
            L("Capture your default microphone."),
            new[] { L("Off"), L("On") }, st.CaptureMicEnabled ? 1 : 0,
            i => st.CaptureMicEnabled = i == 1);

        AddOpt(L("Include mouse cursor"),
            L("Include the Windows cursor in recordings."),
            new[] { L("Off"), L("On") }, st.CaptureIncludeCursor ? 1 : 0,
            i => st.CaptureIncludeCursor = i == 1);

        body.Children.Add(grid);
        _homeBox.Children.Add(MakeCard(L("Recording"), body, stretch: true));
        UpdateOverlayCaptureCard();
    }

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

        int ramMb = CaptureProtocol.EstimateReplayRamMb(st.CaptureReplaySeconds, st.CaptureBitrateMbps);
        if (s.Recording)
            _ovCapStatus.Text = L("Recording ({0}{1}) · Changes apply to the next recording.", (s.ActiveCodec ?? st.CaptureCodec).ToUpperInvariant(), s.HdrActive ? " HDR10" : "");
        else if (s.ReplayArmed)
            _ovCapStatus.Text = L("Instant Replay armed ({0}s, ~{1} MB RAM) · Restart replay to apply changes.", st.CaptureReplaySeconds, ramMb);
        else
            _ovCapStatus.Text = L("Ready · Record: {0} · Save replay: {1}", HotkeyManager.FormatHotkeyDisplay(st.CaptureRecordHotkey), HotkeyManager.FormatHotkeyDisplay(st.CaptureReplaySaveHotkey));
    }
}
