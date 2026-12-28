// SettingsHandler.Monitors.cs -- Settings › Displays › "Monitors" card (built in C#, XAML constraint): desktop
// resolution, refresh rate, Windows HDR and colour profile for each connected monitor, plus buttons for Windows'
// calibration tools. Inserted as the section's first card (above
// Colour) the first time Settings opens; re-read each time Settings opens. A resolution or refresh rate change
// shows "Keep these display settings?" and goes back after 15 seconds unless kept, like Windows does.
// Windows calls: Services/HdrToggleService.Monitors.cs, Services/ResolutionToggleService.Monitors.cs and
// Services/ColorProfileService.cs.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using DisplayResolution = RenoDXCommander.Services.ResolutionToggleService.DisplayResolution;

namespace RenoDXCommander;

public partial class SettingsHandler
{
    private const int MonRevertSeconds = 15;

    private StackPanel? _monBody;
    private bool _monCardFailed;
    private int _monLoadId;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _monRevertTimer;
    private TextBlock? _monCountdownText;
    private MonPendingChange? _monPending;

    private sealed record MonitorView(HdrToggleService.MonitorTarget Target, bool Primary, DisplayResolution? Current, List<DisplayResolution> Modes,
        ColorProfileService.MonitorProfiles Profiles, double WhiteNits);

    private const string HdrCalibrationFamily = "MicrosoftCorporationII.WindowsHDRCalibration_8wekyb3d8bbwe";

    private sealed class MonPendingChange
    {
        public required string Device { get; init; }
        public required string Name { get; init; }
        public required DisplayResolution RevertTo { get; init; }
        public int SecondsLeft { get; set; } = MonRevertSeconds;
    }

    private void EnsureMonitorsCard()
    {
        if (_monBody != null) { if (_monPending == null) _ = LoadMonitorsCardAsync(); return; }
        if (_monCardFailed) return;
        try
        {
            StackPanel? section = null;
            foreach (var child in _window.SettingsCardsPanel.Children)
                if (child is StackPanel sp && sp.Tag is string t && t == "Section:Display") { section = sp; break; }
            if (section == null)
            {
                _monCardFailed = true;
                CrashReporter.Log("[SettingsHandler.EnsureMonitorsCard] Display section not found — card not added");
                return;
            }

            var card = new Border { Style = FindStyle("SettingsCardStyle") };
            var outer = new StackPanel { Spacing = 10 };
            card.Child = outer;
            outer.Children.Add(MakeCardHead(L("Monitors"),
                L("Desktop resolution, refresh rate, Windows HDR and colour profile for each connected monitor. Changes apply straight away."),
                L("After a resolution or refresh rate change, choose Keep within {0} seconds or it goes back, "
                + "so a monitor that goes blank comes back on its own.", MonRevertSeconds)));
            _monBody = new StackPanel { Spacing = 14 };
            outer.Children.Add(_monBody);
            outer.Children.Add(MakeCalibrationRow());

            // First card of the section: the monitors as they are now, then Colour, DLDSR and RTX Video
            int idx = section.Children.IndexOf(_window.ResolutionControlCard);
            if (idx >= 0) section.Children.Insert(idx, card);
            else section.Children.Add(card);
            _ = LoadMonitorsCardAsync();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or ArgumentException)
        {
            _monCardFailed = true;
            _monBody = null;
            CrashReporter.Log($"[SettingsHandler.EnsureMonitorsCard] Failed — {ex.Message}");
        }
    }

    /// <summary>Redraws the card after a monitor changed outside it (control pipe). Not while "Keep this mode?" is waiting.</summary>
    internal void ReloadMonitorsCard() { if (_monBody != null && _monPending == null) _ = LoadMonitorsCardAsync(); }

    private async Task LoadMonitorsCardAsync()
    {
        if (_monBody == null) return;
        int id = ++_monLoadId;
        if (_monBody.Children.Count == 0) SetMonitorsMessage(L("Reading your monitors..."));
        List<MonitorView> views;
        try
        {
            views = await Task.Run(() => HdrToggleService.GetMonitors().Select(t =>
            {
                var (current, primary) = ResolutionToggleService.GetCurrentMode(t.GdiName);
                return new MonitorView(t, primary, current, ResolutionToggleService.GetSupportedResolutions(t.GdiName),
                    ColorProfileService.GetProfiles(t), ColorProfileService.ReadWhiteNits(t));
            }).ToList());
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.ExternalException)
        {
            CrashReporter.Log($"[SettingsHandler.LoadMonitorsCardAsync] Failed — {ex.Message}");
            views = new();
        }
        if (id != _monLoadId || _monBody == null) return;
        if (views.Count == 0) { SetMonitorsMessage(L("Couldn't read your monitors from Windows.")); return; }
        BuildMonitorsBody(views);
    }

    private void SetMonitorsMessage(string text)
    {
        if (_monBody == null) return;
        _monBody.Children.Clear();
        _monBody.Children.Add(new TextBlock { Text = text, Style = FindStyle("SettingsNoteStyle"), TextWrapping = TextWrapping.Wrap });
    }

    private void BuildMonitorsBody(List<MonitorView> views)
    {
        if (_monBody == null) return;
        _monBody.Children.Clear();
        _monCountdownText = null;
        if (_monPending is { } pending) _monBody.Children.Add(MakeMonitorKeepBanner(pending));
        var targets = views.Select(v => v.Target).ToList();
        foreach (var v in views.OrderByDescending(v => v.Primary))
            _monBody.Children.Add(MakeMonitorBlock(v, _monPending == null, ControlCommands.CanAdjustGamma(v.Target, targets)));
    }

    private UIElement MakeMonitorBlock(MonitorView v, bool enabled, bool unique)
    {
        var block = new StackPanel { Spacing = 6 };
        block.Children.Add(new TextBlock
        {
            Text = v.Primary ? L("{0} (main display)", v.Target.Name) : v.Target.Name,
            Style = FindStyle("SettingsHeadStyle"),
        });

        var grid = new Grid { ColumnSpacing = 12 };
        for (int i = 0; i < 4; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        block.Children.Add(grid);

        // ── Resolution + refresh rate ──
        var sizes = v.Modes.Select(m => (m.Width, m.Height)).Distinct().ToList();
        var resCombo = new ComboBox { Style = FindStyle("SettingsComboStyle"), HorizontalAlignment = HorizontalAlignment.Stretch, IsEnabled = enabled && sizes.Count > 0 };
        foreach (var (w, h) in sizes) resCombo.Items.Add(new ComboBoxItem { Content = $"{w} x {h}" });
        int curSize = v.Current is { } c0 ? sizes.IndexOf((c0.Width, c0.Height)) : -1;
        if (curSize >= 0) resCombo.SelectedIndex = curSize;
        ToolTipService.SetToolTip(resCombo, L("The desktop resolution of this monitor."));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(resCombo, L("{0} resolution", v.Target.Name));

        var rateCombo = new ComboBox { Style = FindStyle("SettingsComboStyle"), HorizontalAlignment = HorizontalAlignment.Stretch, IsEnabled = enabled };
        ToolTipService.SetToolTip(rateCombo, L("The refresh rates Windows offers at the selected resolution. "
            + "Windows lists rates such as 239.96 Hz as 239; the exact rate in use is shown below."));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(rateCombo, L("{0} refresh rate", v.Target.Name));
        List<uint> rates = new();
        bool filling = false;
        void FillRates(uint want)
        {
            filling = true;
            rateCombo.Items.Clear();
            rates = resCombo.SelectedIndex < 0 ? new()
                : v.Modes.Where(m => (m.Width, m.Height) == sizes[resCombo.SelectedIndex]).Select(m => m.RefreshRate).Distinct().OrderByDescending(r => r).ToList();
            foreach (var r in rates) rateCombo.Items.Add(new ComboBoxItem { Content = $"{r} Hz" });
            int at = rates.IndexOf(want);
            rateCombo.SelectedIndex = at >= 0 ? at : (rates.Count > 0 ? 0 : -1);
            filling = false;
        }
        FillRates(v.Current?.RefreshRate ?? 0);

        resCombo.SelectionChanged += (_, _) =>
        {
            if (resCombo.SelectedIndex < 0) return;
            FillRates(v.Current?.RefreshRate ?? 0); // same rate if this size has it, else the highest
            ApplySelectedMode();
        };
        rateCombo.SelectionChanged += (_, _) => { if (!filling) ApplySelectedMode(); };
        void ApplySelectedMode()
        {
            if (resCombo.SelectedIndex < 0 || rateCombo.SelectedIndex < 0) return;
            var (w, h) = sizes[resCombo.SelectedIndex];
            _ = ApplyMonitorModeAsync(v, new DisplayResolution(w, h, rates[rateCombo.SelectedIndex]));
        }

        // ── HDR ──
        var hdrCombo = new ComboBox { Style = FindStyle("SettingsComboStyle"), HorizontalAlignment = HorizontalAlignment.Stretch };
        hdrCombo.Items.Add(new ComboBoxItem { Content = L("Off") });
        hdrCombo.Items.Add(new ComboBoxItem { Content = L("On") });
        hdrCombo.SelectedIndex = v.Target.HdrOn ? 1 : 0;
        hdrCombo.IsEnabled = enabled && v.Target.HdrSupported;
        ToolTipService.SetToolTip(hdrCombo, v.Target.HdrSupported
            ? L("Windows HDR for this monitor only (Settings › System › Display › Use HDR).")
            : L("Windows says this monitor doesn't support HDR."));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(hdrCombo, L("{0} HDR", v.Target.Name));
        hdrCombo.SelectionChanged += (_, _) =>
        {
            if (hdrCombo.SelectedIndex >= 0) _ = SetMonitorHdrAsync(v, hdrCombo.SelectedIndex == 1);
        };

        grid.Children.Add(MonitorCell(L("Resolution"), resCombo, 0));
        grid.Children.Add(MonitorCell(L("Refresh rate"), rateCombo, 1));
        grid.Children.Add(MonitorCell(v.Target.HdrSupported ? "HDR" : L("HDR (not supported)"), hdrCombo, 2));
        var profiles = MakeProfileCombo(v, enabled);
        grid.Children.Add(MonitorCell(L("Colour profile"), profiles, 3));

        string now = v.Current is { } c
            ? (v.Target.HdrOn
                ? L("Now {0} x {1} at {2} Hz, HDR on.", c.Width, c.Height, FormatMonitorHz(v.Target.RefreshHz, c.RefreshRate))
                : L("Now {0} x {1} at {2} Hz, HDR off.", c.Width, c.Height, FormatMonitorHz(v.Target.RefreshHz, c.RefreshRate)))
            : L("Windows didn't report this monitor's current mode.");
        block.Children.Add(new TextBlock { Text = now, Style = FindStyle("SettingsHelpStyle"), TextWrapping = TextWrapping.Wrap });
        if (v.Target.HdrSupported) block.Children.Add(MakeGammaSettings(v, profiles, enabled, unique));
        return block;
    }

    // ── Colour profile ──
    // The list Windows uses in the monitor's current mode: the HDR / Auto Colour Management list, or the SDR list.
    private ComboBox MakeProfileCombo(MonitorView v, bool enabled)
    {
        var p = v.Profiles;
        var combo = new ComboBox { Style = FindStyle("SettingsComboStyle"), HorizontalAlignment = HorizontalAlignment.Stretch };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(combo, L("{0} colour profile", v.Target.Name));
        if (p.Profiles.Count == 0)
        {
            combo.Items.Add(new ComboBoxItem { Content = L("None") });
            combo.SelectedIndex = 0;
            combo.IsEnabled = false;
            ToolTipService.SetToolTip(combo, p.AdvancedColor
                ? L("No HDR colour profiles are added for this monitor. Windows HDR Calibration makes one, or add one in "
                  + "Windows Settings › System › Display › Colour profile.")
                : L("No colour profiles are added for this monitor. Add one in Windows Settings › System › Display › Colour profile."));
            return combo;
        }
        foreach (var name in p.Profiles)
            combo.Items.Add(new ComboBoxItem { Content = Path.GetFileNameWithoutExtension(name) });
        int cur = p.Current == null ? -1 : p.Profiles.FindIndex(n => n.Equals(p.Current, StringComparison.OrdinalIgnoreCase));
        if (cur >= 0) combo.SelectedIndex = cur;
        combo.IsEnabled = enabled;
        ToolTipService.SetToolTip(combo, p.AdvancedColor
            ? L("The colour profile Windows uses for this monitor in HDR (Settings › System › Display › Colour profile). "
              + "Windows HDR Calibration profiles are listed here.")
            : L("The colour profile Windows uses for this monitor in SDR (Settings › System › Display › Colour profile)."));
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedIndex >= 0 && combo.SelectedIndex != cur) _ = SetMonitorProfileAsync(v, p.Profiles[combo.SelectedIndex]);
        };
        return combo;
    }

    private async Task SetMonitorProfileAsync(MonitorView v, string profile)
    {
        bool ok;
        try { ok = await Task.Run(() => ColorProfileService.SetProfile(v.Target, profile)); }
        catch (InvalidOperationException ex) { CrashReporter.Log($"[SettingsHandler.SetMonitorProfileAsync] {ex.Message}"); ok = false; }
        if (!ok)
            _window.ShowStatusBarMessage(L("Windows didn't switch {0} to the colour profile {1}.", v.Target.Name, Path.GetFileNameWithoutExtension(profile)), TimeSpan.FromSeconds(8));
        await LoadMonitorsCardAsync();
    }

    // ── Calibration tools ──
    private UIElement MakeCalibrationRow()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };

        var hdr = new Button { Content = L("Windows HDR Calibration"), Style = FindStyle("SettingsButtonStyle") };
        ToolTipService.SetToolTip(hdr, L("Opens Microsoft's Windows HDR Calibration app, which makes an HDR colour profile for "
            + "the monitor it runs on. Opens its Microsoft Store page when it isn't installed."));
        hdr.Click += (_, _) => OpenHdrCalibration();
        row.Children.Add(hdr);

        var sdr = new Button { Content = L("Display colour calibration"), Style = FindStyle("SettingsButtonStyle") };
        ToolTipService.SetToolTip(sdr, L("Opens Windows' display colour calibration (gamma, brightness, contrast and colour balance) for SDR."));
        sdr.Click += (_, _) => StartShell("dccw.exe");
        row.Children.Add(sdr);
        return row;
    }

    private void OpenHdrCalibration()
    {
        string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages", HdrCalibrationFamily);
        bool installed = Directory.Exists(data);
        CrashReporter.Log($"[SettingsHandler.OpenHdrCalibration] installed={installed}");
        if (installed) StartShell("explorer.exe", $@"shell:AppsFolder\{HdrCalibrationFamily}!App");
        else StartShell($"ms-windows-store://pdp/?PFN={HdrCalibrationFamily}");
    }

    private void StartShell(string target, string? args = null)
    {
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo(target) { UseShellExecute = true };
            if (args != null) psi.Arguments = args;
            System.Diagnostics.Process.Start(psi);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            CrashReporter.Log($"[SettingsHandler.StartShell] '{target}' failed — {ex.Message}");
            _window.ShowStatusBarMessage(L("Couldn't open {0}.", target), TimeSpan.FromSeconds(6));
        }
    }

    private StackPanel MonitorCell(string label, ComboBox combo, int column)
    {
        var cell = new StackPanel { Spacing = 4 };
        cell.Children.Add(new TextBlock { Text = label, Style = FindStyle("SettingsLabelStyle") });
        cell.Children.Add(combo);
        Grid.SetColumn(cell, column);
        return cell;
    }

    private static string FormatMonitorHz(double exact, uint fallback)
    {
        if (exact < 1) return fallback.ToString();
        return Math.Abs(exact - Math.Round(exact)) < 0.005 ? Math.Round(exact).ToString("0") : exact.ToString("0.00");
    }

    private Border MakeMonitorKeepBanner(MonPendingChange p)
    {
        var banner = new Border
        {
            BorderBrush = UIFactory.Brush(ResourceKeys.BorderDefaultBrush),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12, 10, 12, 10),
        };
        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _monCountdownText = new TextBlock
        {
            Text = MonCountdownLabel(p),
            Style = FindStyle("SettingsLabelStyle"),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
        };
        row.Children.Add(_monCountdownText);
        var keep = new Button { Content = L("Keep"), Style = FindStyle("SettingsButtonStyle") };
        keep.Click += (_, _) => KeepMonitorChange();
        Grid.SetColumn(keep, 1);
        row.Children.Add(keep);
        var revert = new Button { Content = L("Revert"), Style = FindStyle("SettingsButtonStyle") };
        revert.Click += (_, _) => _ = RevertMonitorChangeAsync();
        Grid.SetColumn(revert, 2);
        row.Children.Add(revert);
        banner.Child = row;
        return banner;
    }

    private static string MonCountdownLabel(MonPendingChange p) =>
        L("Keep these display settings for {0}? Going back to {1} x {2} at {3} Hz in {4} s.", p.Name, p.RevertTo.Width, p.RevertTo.Height, p.RevertTo.RefreshRate, p.SecondsLeft);

    private async Task ApplyMonitorModeAsync(MonitorView v, DisplayResolution target)
    {
        if (v.Current is not { } old || old == target || _monPending != null) return;
        int rc;
        try { rc = await Task.Run(() => ResolutionToggleService.SetResolution(v.Target.GdiName, target)); }
        catch (InvalidOperationException ex) { CrashReporter.Log($"[SettingsHandler.ApplyMonitorModeAsync] {ex.Message}"); rc = -1; }
        if (rc != 0)
        {
            _window.ShowStatusBarMessage(L("Windows didn't accept {0} x {1} at {2} Hz for {3} (code {4}).", target.Width, target.Height, target.RefreshRate, v.Target.Name, rc), TimeSpan.FromSeconds(8));
            await LoadMonitorsCardAsync();
            return;
        }
        _monPending = new MonPendingChange { Device = v.Target.GdiName, Name = v.Target.Name, RevertTo = old };
        if (_monRevertTimer == null)
        {
            _monRevertTimer = _window.DispatcherQueue.CreateTimer();
            _monRevertTimer.Interval = TimeSpan.FromSeconds(1);
            _monRevertTimer.IsRepeating = true;
            _monRevertTimer.Tick += (_, _) => MonitorRevertTick();
        }
        _monRevertTimer.Stop();
        _monRevertTimer.Start();
        await LoadMonitorsCardAsync();
    }

    private void MonitorRevertTick()
    {
        if (_monPending is not { } p) { _monRevertTimer?.Stop(); return; }
        p.SecondsLeft--;
        if (p.SecondsLeft <= 0) { _ = RevertMonitorChangeAsync(); return; }
        if (_monCountdownText != null) _monCountdownText.Text = MonCountdownLabel(p);
    }

    private void KeepMonitorChange()
    {
        _monRevertTimer?.Stop();
        if (_monPending is { } p) CrashReporter.Log($"[SettingsHandler.KeepMonitorChange] Kept new mode on '{p.Device}'");
        _monPending = null;
        _ = LoadMonitorsCardAsync();
    }

    private async Task RevertMonitorChangeAsync()
    {
        _monRevertTimer?.Stop();
        if (_monPending is not { } p) return;
        _monPending = null;
        int rc;
        try { rc = await Task.Run(() => ResolutionToggleService.SetResolution(p.Device, p.RevertTo)); }
        catch (InvalidOperationException ex) { CrashReporter.Log($"[SettingsHandler.RevertMonitorChangeAsync] {ex.Message}"); rc = -1; }
        CrashReporter.Log($"[SettingsHandler.RevertMonitorChangeAsync] '{p.Device}' back to {p.RevertTo.Label} → rc={rc}");
        if (rc != 0)
            _window.ShowStatusBarMessage(L("Couldn't put {0} back to {1} x {2} (code {3}).", p.Name, p.RevertTo.Width, p.RevertTo.Height, rc), TimeSpan.FromSeconds(8));
        await LoadMonitorsCardAsync();
    }

    private async Task SetMonitorHdrAsync(MonitorView v, bool on)
    {
        if (on == v.Target.HdrOn) return;
        bool ok;
        try { ok = await Task.Run(() => HdrToggleService.SetHdr(v.Target, on)); }
        catch (InvalidOperationException ex) { CrashReporter.Log($"[SettingsHandler.SetMonitorHdrAsync] {ex.Message}"); ok = false; }
        if (!ok)
            _window.ShowStatusBarMessage(on ? L("Windows didn't turn HDR on for {0}.", v.Target.Name) : L("Windows didn't turn HDR off for {0}.", v.Target.Name), TimeSpan.FromSeconds(8));
        await LoadMonitorsCardAsync();
    }
}
