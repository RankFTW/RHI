// SettingsHandler.RtxVideo.cs -- Settings › Displays › "RTX Video" card (built in C#, XAML constraint): RTX Video
// Super Resolution and RTX Video HDR, the NVIDIA App's System › Video settings for video in browsers and players.
// Without the NVIDIA App the driver's own nvcpl.dll is used (state.Basic): only SR mode and HDR on/off, like the
// classic NVIDIA Control Panel, with its Active / Inactive status; GPU priority and the HDR sliders are hidden. The
// indicators then go through the driver's registry (admin) and apply when the graphics driver restarts
// (RvDriverIndicatorChangedAsync).
// Inserted after the DLDSR card the first time Settings opens; re-read from the driver each time Settings opens.
// Driver calls: Services/RtxVideoService.cs (background thread). Changes apply at once (sliders 400 ms after the
// last move). While the card is on screen the two status lines are re-read every 2 s (ReadStatus, status only, so
// the combos aren't rebuilt), like the NVIDIA Control Panel; the poll stops when Settings is left.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public partial class SettingsHandler
{
    private StackPanel? _rvBody;
    private bool _rvCardFailed;
    private int _rvLoadId;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _rvSliderTimer;
    private Func<Task>? _rvPendingSlider;
    private TextBlock? _rvSrStatus, _rvHdrStatus;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _rvStatusTimer;
    private bool _rvStatusBusy;
    private bool _rvRestarting; // GPU restart in progress: no driver calls from this process

    private static readonly string[] RvSrModes = { N("Off"), N("Auto"), N("Very low"), N("Low"), N("Medium"), N("High") };
    private static readonly string[] RvPriorities = { N("Low"), N("Medium"), N("High") };

    private void EnsureRtxVideoCard()
    {
        if (_rvBody != null) { _ = LoadRtxVideoCardAsync(); return; }
        if (_rvCardFailed) return;
        try
        {
            StackPanel? section = null;
            foreach (var child in _window.SettingsCardsPanel.Children)
                if (child is StackPanel sp && sp.Tag is string t && t == "Section:Display") { section = sp; break; }
            if (section == null)
            {
                _rvCardFailed = true;
                CrashReporter.Log("[SettingsHandler.EnsureRtxVideoCard] Display section not found — card not added");
                return;
            }

            var card = new Border { Style = FindStyle("SettingsCardStyle") };
            var outer = new StackPanel { Spacing = 10 };
            card.Child = outer;
            outer.Children.Add(MakeCardHead("RTX Video",
                L("Super Resolution and HDR for videos in browsers and video players, not games."),
                L("RTX Video Super Resolution and RTX Video HDR for videos in browsers and video players, not games. "
                + "The same settings as in the NVIDIA App (System › Video) and the NVIDIA Control Panel (Video); changes apply straight away.")));
            _rvBody = new StackPanel { Spacing = 10 };
            outer.Children.Add(_rvBody);

            int idx = section.Children.IndexOf(_window.DldsrControlCard);
            if (idx >= 0) section.Children.Insert(idx + 1, card);
            else section.Children.Add(card);
            _ = LoadRtxVideoCardAsync();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or ArgumentException)
        {
            _rvCardFailed = true;
            _rvBody = null;
            CrashReporter.Log($"[SettingsHandler.EnsureRtxVideoCard] Failed — {ex.Message}");
        }
    }

    private async Task LoadRtxVideoCardAsync()
    {
        if (_rvBody == null) return;
        if (_rvRestarting) return; // GPU restart running: no driver calls (re-read when it's done)
        int id = ++_rvLoadId;
        if (_rvBody.Children.Count == 0) SetRtxVideoMessage(L("Reading the driver's settings..."));
        RtxVideoState? state = null;
        try
        {
            state = await Task.Run(RtxVideoService.Read);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.SEHException)
        {
            CrashReporter.Log($"[SettingsHandler.LoadRtxVideoCardAsync] Read failed — {ex.Message}");
        }
        if (id != _rvLoadId || _rvBody == null) return;
        if (state == null || (!state.SrSupported && !state.HdrSupported))
        {
            SetRtxVideoMessage(L("Not available: needs an NVIDIA RTX graphics card with a recent driver."));
            return;
        }
        BuildRtxVideoBody(state);
        if (!state.RegistryOnly)
            StartRtxVideoStatusPoll();
    }

    private static string RvSrStatusText(int status) => status is >= 1 and <= 4
        ? L("Status: active (quality level {0})", status) : L("Status: inactive (no video using it right now)");

    private static string RvHdrStatusText(int status) => status == 1
        ? L("Status: active") : L("Status: inactive (no video using it right now)");

    /// <summary>Re-reads the live status every 2 s while Settings is open; stops itself when Settings is left.</summary>
    private void StartRtxVideoStatusPoll()
    {
        if (_rvSrStatus == null && _rvHdrStatus == null) return;
        if (_rvStatusTimer == null)
        {
            _rvStatusTimer = _window.DispatcherQueue.CreateTimer();
            _rvStatusTimer.Interval = TimeSpan.FromSeconds(2);
            _rvStatusTimer.IsRepeating = true;
            _rvStatusTimer.Tick += async (t, _) =>
            {
                try
                {
                    if (_window.IsShuttingDown || _window.SettingsPanel.Visibility != Visibility.Visible) { t.Stop(); return; }
                    if (_rvStatusBusy || _rvRestarting || !RvStatusOnScreen()) return;
                    _rvStatusBusy = true;
                    int[]? st = null;
                    try { st = await Task.Run(RtxVideoService.ReadStatus); }
                    finally { _rvStatusBusy = false; }
                    if (st == null) return;
                    if (_rvSrStatus != null) _rvSrStatus.Text = RvSrStatusText(st[0]);
                    if (_rvHdrStatus != null && st[1] >= 0) _rvHdrStatus.Text = RvHdrStatusText(st[1]);
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.SEHException or System.Runtime.InteropServices.COMException)
                {
                    t.Stop();
                    CrashReporter.Log($"[SettingsHandler.RtxVideoStatusPoll] Stopped — {ex.Message}");
                }
            };
        }
        if (!_rvStatusTimer.IsRunning) _rvStatusTimer.Start();
    }

    /// <summary>The status lines are visible (not in a hidden Settings tab / filtered out by a search).</summary>
    private bool RvStatusOnScreen()
    {
        DependencyObject? el = (DependencyObject?)_rvSrStatus ?? _rvHdrStatus;
        while (el != null)
        {
            if (el is UIElement u && u.Visibility != Visibility.Visible) return false;
            if (ReferenceEquals(el, _window.SettingsPanel)) return true;
            el = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(el);
        }
        return false;
    }

    private void SetRtxVideoMessage(string text)
    {
        if (_rvBody == null) return;
        _rvBody.Children.Clear();
        _rvBody.Children.Add(new TextBlock { Text = text, Style = FindStyle("SettingsNoteStyle"), TextWrapping = TextWrapping.Wrap });
    }

    private void BuildRtxVideoBody(RtxVideoState s)
    {
        if (_rvBody == null) return;
        _rvBody.Children.Clear();
        _rvSrStatus = _rvHdrStatus = null;

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var left = new StackPanel { Spacing = 9, Margin = new Thickness(0, 0, 20, 0) };
        var divider = new Border { Width = 1, Background = UIFactory.Brush(ResourceKeys.BorderDefaultBrush) };
        var right = new StackPanel { Spacing = 9, Margin = new Thickness(20, 0, 0, 0) };
        Grid.SetColumn(divider, 1);
        Grid.SetColumn(right, 2);
        grid.Children.Add(left);
        grid.Children.Add(divider);
        grid.Children.Add(right);
        _rvBody.Children.Add(grid);
        if (s.RegistryOnly)
        {
            BuildRtxVideoRegistryOnlyBody(left, right, s);
            return;
        }
        if (s.Basic)
            _rvBody.Children.Add(new TextBlock
            {
                Text = L("GPU priority and the HDR sliders need the NVIDIA App."),
                Style = FindStyle("SettingsHelpStyle"),
                TextWrapping = TextWrapping.Wrap,
            });

        // ── Super Resolution ──
        left.Children.Add(new TextBlock { Text = L("Super Resolution"), Style = FindStyle("SettingsHeadStyle") });
        if (!s.SrSupported)
            left.Children.Add(new TextBlock { Text = L("Not supported on this graphics card."), Style = FindStyle("SettingsNoteStyle"), TextWrapping = TextWrapping.Wrap });
        else
        {
            // Combo order: Off, Auto, Very low .. High  ↔  driver 0, 5, 1 .. 4
            int srIndex = s.SrMode switch { 5 => 1, >= 1 and <= 4 => s.SrMode + 1, _ => 0 };
            var srCombo = RvCombo(RvSrModes, srIndex, L("Super Resolution"),
                L("Uses AI to upscale video and clean up compression artefacts in supported browsers and players. "
                + "Auto picks the quality level from the GPU priority below; the others are fixed quality levels (Very low uses the least GPU)."));
            var prioCombo = RvCombo(RvPriorities, s.SrGpuPriority, L("GPU priority"),
                L("Auto mode only: how much GPU time Super Resolution may use. High allows higher quality levels."));
            prioCombo.IsEnabled = srIndex == 1;
            srCombo.SelectionChanged += (_, _) =>
            {
                int i = srCombo.SelectedIndex;
                if (i < 0) return;
                int mode = i switch { 0 => 0, 1 => 5, _ => i - 1 };
                prioCombo.IsEnabled = i == 1;
                _ = RtxVideoWriteAsync(() => RtxVideoService.SetSuperResolution(mode), reload: true);
            };
            prioCombo.SelectionChanged += (_, _) =>
            {
                int i = prioCombo.SelectedIndex;
                if (i >= 0) _ = RtxVideoWriteAsync(() => RtxVideoService.SetGpuPriority(i), reload: false);
            };
            left.Children.Add(SettingRow(L("Super Resolution"), srCombo));
            if (!s.Basic) left.Children.Add(SettingRow(L("GPU priority"), prioCombo));
            left.Children.Add(SettingRow(L("Status indicator"), RvIndicatorCombo(s.SrIndicator, RtxVideoService.FlagSrIndicator,
                L("Shows a small RTX VSR label on the video while Super Resolution is working."), s.Basic)));
            _rvSrStatus = new TextBlock
            {
                Text = RvSrStatusText(s.SrStatus),
                Style = FindStyle("SettingsHelpStyle"),
                TextWrapping = TextWrapping.Wrap,
            };
            left.Children.Add(_rvSrStatus);
        }

        // ── HDR ──
        right.Children.Add(new TextBlock { Text = "HDR", Style = FindStyle("SettingsHeadStyle") });
        if (!s.HdrSupported)
        {
            right.Children.Add(new TextBlock { Text = L("Not supported on this graphics card or display."), Style = FindStyle("SettingsNoteStyle"), TextWrapping = TextWrapping.Wrap });
            return;
        }
        var hdrCombo = RvCombo(new[] { N("Off"), N("On") }, s.HdrOn ? 1 : 0, L("Video HDR"),
            L("Uses AI to turn SDR video into HDR in supported browsers and players. Needs Windows HDR turned on."));
        right.Children.Add(SettingRow("HDR", hdrCombo));
        hdrCombo.SelectionChanged += (_, _) =>
        {
            int i = hdrCombo.SelectedIndex;
            if (i >= 0) _ = RtxVideoWriteAsync(() => RtxVideoService.SetHdrEnabled(i == 1), reload: false);
        };
        if (s.HdrStatus >= 0)
        {
            _rvHdrStatus = new TextBlock
            {
                Text = RvHdrStatusText(s.HdrStatus),
                Style = FindStyle("SettingsHelpStyle"),
                TextWrapping = TextWrapping.Wrap,
            };
            right.Children.Add(_rvHdrStatus);
        }
        if (s.Basic)
        {
            right.Children.Add(SettingRow(L("Status indicator"), RvIndicatorCombo(s.HdrIndicator, RtxVideoService.FlagHdrIndicator,
                L("Shows a small RTX HDR label on the video while Video HDR is working."), true)));
            right.Children.Add(new TextBlock
            {
                Text = L("Needs Windows HDR on (Win + Alt + B)."),
                Style = FindStyle("SettingsHelpStyle"),
                TextWrapping = TextWrapping.Wrap,
            });
            return;
        }

        int peakMin = s.HdrPeakMin > 0 ? s.HdrPeakMin : 400;
        int peakMax = s.HdrPeakMax >= peakMin ? s.HdrPeakMax : Math.Max(peakMin, 2000);
        var peak = RvSlider(peakMin, peakMax, Math.Clamp(s.HdrPeak, peakMin, peakMax), "",
            L("Brightest highlight in nits. Set it to your display's peak brightness."));
        var mid = RvSlider(10, 100, Math.Clamp(s.HdrMiddleGrey, 10, 100), "",
            L("Brightness of mid-tones in nits. Higher makes the whole picture brighter."));
        var contrast = RvSlider(-100, 100, Math.Clamp(s.HdrContrast, -100, 100), "%", L("Contrast of the HDR picture."));
        var saturation = RvSlider(-100, 100, Math.Clamp(s.HdrSaturation, -100, 100), "%", L("Colour saturation of the HDR picture."));
        right.Children.Add(SettingRow(L("Peak brightness (nits)"), peak.Row));
        right.Children.Add(SettingRow(L("Middle grey (nits)"), mid.Row));
        right.Children.Add(SettingRow(L("Contrast"), contrast.Row));
        right.Children.Add(SettingRow(L("Saturation"), saturation.Row));
        right.Children.Add(SettingRow(L("Status indicator"), RvIndicatorCombo(s.HdrIndicator, RtxVideoService.FlagHdrIndicator,
            L("Shows a small RTX HDR label on the video while Video HDR is working."))));
        right.Children.Add(new TextBlock
        {
            Text = L("Needs Windows HDR on (Win + Alt + B). The sliders can be set while HDR is off."),
            Style = FindStyle("SettingsHelpStyle"),
            TextWrapping = TextWrapping.Wrap,
        });

        void SlidersChanged()
        {
            int p = (int)peak.Slider.Value, m = (int)mid.Slider.Value, c = (int)contrast.Slider.Value, sa = (int)saturation.Slider.Value;
            QueueRtxVideoSliderWrite(() => RtxVideoWriteAsync(() => RtxVideoService.SetHdrValues(p, m, c, sa), reload: false));
        }
        foreach (var sl in new[] { peak.Slider, mid.Slider, contrast.Slider, saturation.Slider })
            sl.ValueChanged += (_, _) => SlidersChanged();
    }

    private void BuildRtxVideoRegistryOnlyBody(StackPanel left, StackPanel right, RtxVideoState s)
    {
        if (_rvBody == null) return;

        left.Children.Add(new TextBlock { Text = L("Super Resolution"), Style = FindStyle("SettingsHeadStyle") });
        int srIndex = s.SrMode switch { 5 => 1, >= 1 and <= 4 => s.SrMode + 1, _ => 0 };
        var srCombo = RvCombo(RvSrModes, srIndex, L("Super Resolution"),
            L("Uses AI to upscale video and clean up compression artefacts in supported browsers and players. "
            + "Auto picks the quality level automatically; the others are fixed quality levels (Very low uses the least GPU)."));
        var srIndCombo = RvCombo(new[] { N("Off"), N("On") }, s.SrIndicator ? 1 : 0, L("Status indicator"),
            L("Shows a small RTX VSR label on the video while Super Resolution is working."));
        left.Children.Add(SettingRow(L("Super Resolution"), srCombo));
        left.Children.Add(SettingRow(L("Status indicator"), srIndCombo));

        right.Children.Add(new TextBlock { Text = "HDR", Style = FindStyle("SettingsHeadStyle") });
        var hdrCombo = RvCombo(new[] { N("Off"), N("On") }, s.HdrOn ? 1 : 0, L("Video HDR"),
            L("Uses AI to turn SDR video into HDR in supported browsers and players. Needs Windows HDR turned on."));
        var hdrIndCombo = RvCombo(new[] { N("Off"), N("On") }, s.HdrIndicator ? 1 : 0, L("Status indicator"),
            L("Shows a small RTX HDR label on the video while Video HDR is working."));
        right.Children.Add(SettingRow("HDR", hdrCombo));
        right.Children.Add(SettingRow(L("Status indicator"), hdrIndCombo));
        right.Children.Add(new TextBlock
        {
            Text = L("Needs Windows HDR on (Win + Alt + B)."),
            Style = FindStyle("SettingsHelpStyle"),
            TextWrapping = TextWrapping.Wrap,
        });

        var applyBtn = MakeCustomFoldersButton(L("Apply"), primary: true,
            L("Writes Super Resolution, Video HDR, and status indicator flags directly to the NVIDIA driver's registry (admin) and lets you restart the graphics driver so changes apply immediately."));
        applyBtn.HorizontalAlignment = HorizontalAlignment.Left;
        applyBtn.Click += (_, _) =>
        {
            int idx = srCombo.SelectedIndex;
            int mode = idx switch { 0 => 0, 1 => 5, >= 2 => idx - 1, _ => 0 };
            bool hdrOn = hdrCombo.SelectedIndex == 1;
            int flags = (srIndCombo.SelectedIndex == 1 ? RtxVideoService.FlagSrIndicator : 0)
                      | (hdrIndCombo.SelectedIndex == 1 ? RtxVideoService.FlagHdrIndicator : 0);
            _ = RvSaveRegistryOnlyAsync(mode, hdrOn, flags);
        };
        _rvBody.Children.Add(applyBtn);

        _rvBody.Children.Add(new TextBlock
        {
            Text = L("NVIDIA Control Panel / App not detected (stripped driver). Click Apply to save changes to the driver's registry (admin) and restart the graphics driver. GPU priority and HDR sliders need the NVIDIA App."),
            Style = FindStyle("SettingsHelpStyle"),
            TextWrapping = TextWrapping.Wrap,
        });
    }

    private async Task RvSaveRegistryOnlyAsync(int srMode, bool hdrOn, int flags)
    {
        try
        {
            var dialog = new ContentDialog
            {
                Title = "RTX Video",
                Content = new TextBlock
                {
                    Text = L("Without the NVIDIA App or Control Panel, the graphics driver reads RTX Video settings from the registry when it starts. RHI saves them with admin rights (Windows asks), then the driver needs a restart: restart it now, or restart Windows later.")
                        + "\n\n" + L("Restarting the driver turns your screens black for a few seconds and running games may close, "
                        + "so close them first. Afterwards, close and reopen your browser or video player: until then video "
                        + "plays without RTX Video.")
                        + "\n\n" + GSyncMonitorService.OverclockResetNote,
                    TextWrapping = TextWrapping.Wrap,
                },
                PrimaryButtonText = L("Save and restart driver"),
                SecondaryButtonText = L("Save only"),
                CloseButtonText = L("Cancel"),
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = _window.Content?.XamlRoot,
            };
            var result = await DialogService.ShowSafeAsync(dialog);
            if (result == ContentDialogResult.None) return;

            bool restart = result == ContentDialogResult.Primary;
            if (restart) { _rvRestarting = true; await Task.Delay(300); }
            bool ok;
            try
            {
                ok = await RtxVideoService.SaveDriverRegistrySettingsAsync(srMode, hdrOn, flags, restart);
                if (ok && restart) await Task.Delay(15000);
            }
            finally { _rvRestarting = false; }

            var message = !ok
                ? N("RTX Video: settings weren't saved (admin rights were refused or the save failed). See the log for details.")
                : restart
                    ? N("RTX Video: the graphics driver restarted with the new settings. Reopen your browser or video player.")
                    : N("RTX Video: settings saved and will apply after the next Windows restart.");
            CrashReporter.Log($"[SettingsHandler.RvSaveRegistryOnlyAsync] {message}");
            _window.ShowStatusBarMessage(L(message), TimeSpan.FromSeconds(12));
            await LoadRtxVideoCardAsync();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            _rvRestarting = false;
            CrashReporter.Log($"[SettingsHandler.RvSaveRegistryOnlyAsync] Failed — {ex.Message}");
        }
    }

    private ComboBox RvCombo(string[] items, int selected, string name, string tooltip)
    {
        var combo = new ComboBox { Style = FindStyle("SettingsComboStyle") };
        foreach (var it in items) combo.Items.Add(new ComboBoxItem { Content = L(it) });
        combo.SelectedIndex = Math.Clamp(selected, 0, items.Length - 1); // before any handler is attached
        ToolTipService.SetToolTip(combo, tooltip);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(combo, name);
        return combo;
    }

    private ComboBox RvIndicatorCombo(bool on, int flag, string tooltip, bool viaDriver = false)
    {
        var combo = RvCombo(new[] { N("Off"), N("On") }, on ? 1 : 0, L("Status indicator"), tooltip);
        combo.SelectionChanged += (_, _) =>
        {
            int i = combo.SelectedIndex;
            if (i < 0) return;
            if (viaDriver) _ = RvDriverIndicatorChangedAsync(flag, i == 1);
            else _ = RtxVideoWriteAsync(() => RtxVideoService.SetIndicator(flag, i == 1), reload: false);
        };
        return combo;
    }

    /// <summary>
    /// Without the NVIDIA App: the indicator is a driver registry value (admin) that the driver reads when it starts.
    /// Asks whether to restart the graphics driver now (same elevated step) or at the next Windows restart. GPU
    /// restart flow as in the G-SYNC ⚙: no driver calls from RHI for 15 s afterwards.
    /// </summary>
    private async Task RvDriverIndicatorChangedAsync(int flag, bool on)
    {
        try
        {
            int current = await Task.Run(RtxVideoService.ReadDriverIndicatorFlags);
            int flags = on ? current | flag : current & ~flag;
            var dialog = new ContentDialog
            {
                Title = L("Status indicator"),
                Content = new TextBlock
                {
                    Text = L("Without the NVIDIA App, the graphics driver reads this setting only when it starts. RHI saves it "
                        + "with admin rights (Windows asks), then the driver needs a restart: restart it now, or restart Windows later.")
                        + "\n\n" + L("Restarting the driver turns your screens black for a few seconds and running games may close, "
                        + "so close them first. Afterwards, close and reopen your browser or video player: until then video "
                        + "plays without RTX Video.")
                        + "\n\n" + GSyncMonitorService.OverclockResetNote,
                    TextWrapping = TextWrapping.Wrap,
                },
                PrimaryButtonText = L("Save and restart driver"),
                SecondaryButtonText = L("Save only"),
                CloseButtonText = L("Cancel"),
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = _window.Content?.XamlRoot,
            };
            var result = await DialogService.ShowSafeAsync(dialog);
            if (result == ContentDialogResult.None)
            {
                await LoadRtxVideoCardAsync(); // put the combo back
                return;
            }
            bool restart = result == ContentDialogResult.Primary;
            if (restart) { _rvRestarting = true; await Task.Delay(300); }
            bool ok;
            try
            {
                ok = await RtxVideoService.SaveDriverIndicatorsAsync(flags, restart);
                if (ok && restart) await Task.Delay(15000);
            }
            finally { _rvRestarting = false; }
            var message = !ok
                ? N("RTX Video: the status indicator wasn't saved (admin rights were refused or the save failed). See the log for details.")
                : restart
                    ? N("RTX Video: the graphics driver restarted with the new status indicator. Reopen your browser or video player.")
                    : N("RTX Video: the status indicator is saved and applies after the next Windows restart.");
            CrashReporter.Log($"[SettingsHandler.RvDriverIndicatorChangedAsync] {message}");
            _window.ShowStatusBarMessage(L(message), TimeSpan.FromSeconds(12));
            await LoadRtxVideoCardAsync();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            _rvRestarting = false;
            CrashReporter.Log($"[SettingsHandler.RvDriverIndicatorChangedAsync] Failed — {ex.Message}");
        }
    }

    private (Grid Row, Slider Slider) RvSlider(int min, int max, int value, string suffix, string tooltip)
    {
        var slider = new Slider { Minimum = min, Maximum = max, StepFrequency = 1, Value = value, VerticalAlignment = VerticalAlignment.Center };
        var text = new TextBlock
        {
            Text = $"{value}{suffix}",
            Style = FindStyle("SettingsLabelStyle"),
            VerticalAlignment = VerticalAlignment.Center,
            MinWidth = 44,
            TextAlignment = TextAlignment.Right,
        };
        slider.ValueChanged += (_, e) => text.Text = $"{(int)e.NewValue}{suffix}";
        ToolTipService.SetToolTip(slider, tooltip);
        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(slider);
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        return (row, slider);
    }

    /// <summary>Slider writes wait until the slider has been still for 400 ms.</summary>
    private void QueueRtxVideoSliderWrite(Func<Task> write)
    {
        _rvPendingSlider = write;
        if (_rvSliderTimer == null)
        {
            _rvSliderTimer = _window.DispatcherQueue.CreateTimer();
            _rvSliderTimer.Interval = TimeSpan.FromMilliseconds(400);
            _rvSliderTimer.IsRepeating = false;
            _rvSliderTimer.Tick += (_, _) =>
            {
                var w = _rvPendingSlider;
                _rvPendingSlider = null;
                if (w != null) _ = w();
            };
        }
        _rvSliderTimer.Stop();
        _rvSliderTimer.Start();
    }

    private async Task RtxVideoWriteAsync(Func<bool> write, bool reload)
    {
        bool ok;
        try { ok = await Task.Run(write); }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.SEHException)
        {
            CrashReporter.Log($"[SettingsHandler.RtxVideoWriteAsync] Failed — {ex.Message}");
            ok = false;
        }
        if (!ok)
        {
            _window.ShowStatusBarMessage(L("RTX Video: the driver didn't accept the change. See the log for details."), TimeSpan.FromSeconds(8));
            reload = true; // show what the driver really has
        }
        if (reload) await LoadRtxVideoCardAsync();
    }
}
