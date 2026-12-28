using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public partial class SettingsHandler
{
    private UIElement MakeGammaSettings(MonitorView view, ComboBox profiles, bool enabled, bool unique)
    {
        var path = view.Target.DevicePath;
        var options = GammaService.Get(path);
        var root = new StackPanel { Spacing = 6 };
        var toggle = new ToggleSwitch
        {
            Header = L("SDR gamma correction (experimental)"), IsOn = options.Enabled,
            OnContent = L("On"), OffContent = L("Off"), IsEnabled = enabled && unique
        };
        root.Children.Add(toggle);
        TextBlock Help(string message) => new()
        {
            Text = message, Style = FindStyle("SettingsHelpStyle"), TextWrapping = TextWrapping.Wrap
        };
        root.Children.Add(Help(unique
            ? L("Deepens washed-out SDR shadows in Windows HDR. Affects the entire monitor, including HDR video. Requires a Windows HDR Calibration profile.")
            : L("Use a separate, identifiable display to enable gamma correction.")));
        if (!unique) return root;

        var whiteRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        var paper = new NumberBox
        {
            Header = L("SDR paper white (nits)"), Minimum = 80, Maximum = 480, Value = options.PaperWhite,
            SmallChange = 1, LargeChange = 10, Width = 180, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact
        };
        var follow = new CheckBox
        {
            Content = L("Follow Windows SDR brightness"), IsChecked = options.FollowWindows,
            VerticalAlignment = VerticalAlignment.Bottom, IsEnabled = enabled
        };
        whiteRow.Children.Add(paper);
        whiteRow.Children.Add(follow);
        root.Children.Add(whiteRow);
        var whiteInfo = Help("");
        root.Children.Add(whiteInfo);
        var whiteHint = Help(L("Manual mode changes Windows SDR brightness for this HDR display. Following Windows or exiting RHI restores the previous level. Moving the Windows slider takes control back."));
        root.Children.Add(whiteHint);
        double measured = view.WhiteNits;

        var details = new StackPanel { Spacing = 6 };
        var controls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        var curve = new ComboBox { Header = L("Gamma"), MinWidth = 100 };
        curve.Items.Add("2.2");
        curve.Items.Add("2.4");
        curve.SelectedIndex = options.Gamma == 2.4 ? 1 : 0;
        var floor = new NumberBox
        {
            Header = L("Black floor (nits)"), Minimum = 0, Maximum = 1, Value = options.BlackFloor,
            SmallChange = 0.01, LargeChange = 0.1, Width = 160, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact
        };
        controls.Children.Add(curve);
        controls.Children.Add(floor);
        details.Children.Add(controls);
        var pause = new CheckBox { Content = L("Pause for detected HDR games"), IsChecked = options.PauseForHdr };
        var exit = new CheckBox { Content = L("Restore original calibration when RHI exits"), IsChecked = options.RestoreOnExit };
        details.Children.Add(pause);
        details.Children.Add(exit);
        details.Children.Add(Help(L("Game detection is approximate. Use Game settings to choose Always apply or Never apply for a game.")));
        root.Children.Add(new ContentControl { Content = details, IsEnabled = enabled, HorizontalContentAlignment = HorizontalAlignment.Stretch });
        var boost = new ToggleSwitch
        {
            Header = L("Desktop EOTF Boost (experimental)"), IsOn = options.EotfBoost,
            OnContent = L("On"), OffContent = L("Off"), IsEnabled = enabled
        };
        root.Children.Add(boost);
        root.Children.Add(Help(L("Brightens the HDR desktop with a fixed curve. Pauses for detected games, including SDR games. Requires a per-user HDR calibration profile.")));
        var boostDetails = new StackPanel { Spacing = 6 };
        var levels = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        var strength = new NumberBox
        {
            Header = L("Boost strength (%)"), Minimum = 0, Maximum = 100, Value = options.BoostStrength,
            SmallChange = 5, LargeChange = 10, Width = 160, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact
        };
        var peak = new NumberBox
        {
            Header = L("Peak brightness (nits)"), Minimum = 80, Maximum = 10000,
            Value = options.BoostPeak == 0 ? double.NaN : options.BoostPeak,
            PlaceholderText = L("From profile"), SmallChange = 10, LargeChange = 100,
            Width = 180, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact
        };
        levels.Children.Add(strength);
        levels.Children.Add(peak);
        boostDetails.Children.Add(levels);
        var rollOff = new CheckBox { Content = L("Highlight roll-off"), IsChecked = options.BoostRollOff };
        boostDetails.Children.Add(rollOff);
        boostDetails.Children.Add(Help(L("Clear the peak to use your calibration. Roll-off reduces boost near the peak to preserve detail. With boost enabled, RHI always restores the original profile on exit.")));
        root.Children.Add(new ContentControl { Content = boostDetails, IsEnabled = enabled, HorizontalContentAlignment = HorizontalAlignment.Stretch });
        var status = Help("");
        root.Children.Add(status);
        var restore = new Button { Content = L("Restore original calibration"), IsEnabled = enabled };
        root.Children.Add(restore);

        bool saving = false, failed = false;
        var timer = root.DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(2);
        void Refresh()
        {
            var result = GammaService.Status(path);
            bool pending = GammaService.Original(path) != null;
            if (!saving && result.State == "Recovered" && (toggle.IsOn || boost.IsOn))
            {
                saving = true;
                toggle.IsOn = boost.IsOn = false;
                saving = false;
            }
            bool any = toggle.IsOn || boost.IsOn;
            if (result.WindowsWhiteNits > 0) measured = result.WindowsWhiteNits;
            if (!saving)
            {
                saving = true;
                options = GammaService.Get(path);
                follow.IsChecked = options.FollowWindows;
                if (options.FollowWindows || !paper.IsEnabled || double.IsNaN(paper.Value) || (int)Math.Round(paper.Value) != options.PaperWhite)
                    paper.Value = options.FollowWindows && measured is >= 80 and <= 480
                        ? Math.Round(measured) : options.PaperWhite;
                saving = false;
            }
            bool manual = follow.IsChecked != true;
            bool restoring = result.PaperWhiteState == "RestorePending";
            paper.IsEnabled = enabled && manual;
            whiteHint.Visibility = manual ? Visibility.Visible : Visibility.Collapsed;
            whiteInfo.Text = result.PaperWhiteState switch
            {
                "Unavailable" => L("Windows couldn’t set SDR paper white. Check the RHI log."),
                "RestorePending" => L("RHI will retry restoring SDR brightness when the HDR display is available."),
                "ExternalChange" => L("Windows SDR brightness changed. RHI is following Windows again."),
                "HdrOff" => L("Waiting for Windows HDR."),
                _ when measured > 0 => L("Windows SDR white level · {0} nits", Math.Round(measured, 2)),
                _ => L("Waiting for Windows HDR.")
            };
            boostDetails.Visibility = boost.IsOn ? Visibility.Visible : Visibility.Collapsed;
            exit.Visibility = boost.IsOn || manual ? Visibility.Collapsed : Visibility.Visible;
            if (!pending && !any && !manual && !restoring) timer.Stop();
            else if (root.IsLoaded && !timer.IsRunning) timer.Start();
            details.Visibility = toggle.IsOn ? Visibility.Visible : Visibility.Collapsed;
            restore.Visibility = any || pending || manual || restoring ? Visibility.Visible : Visibility.Collapsed;
            profiles.IsEnabled = enabled && view.Profiles.Profiles.Count > 0 && !any && !pending;
            status.Text = failed ? L("Couldn’t save gamma settings. Try again.") : result.State switch
            {
                "Recovered" => L("RHI restored the original profile after an interrupted session. Turn correction on again when ready."),
                "GammaOnly" => L("SDR gamma active · Desktop EOTF Boost paused for this game."),
                "Active" when boost.IsOn && !toggle.IsOn => L("Desktop EOTF Boost active"),
                "Active" => L("Active · SDR white level {0} nits", Math.Round(result.WhiteNits, 1)),
                "Paused" => L("Paused for the current game."),
                "HdrOff" => L("Waiting for Windows HDR."),
                "Disconnected" => L("Waiting for this display to reconnect."),
                "CalibrationRequired" => L("Select a compatible Windows HDR Calibration profile for this display."),
                "ProfileChanged" => L("The Windows colour profile changed. Turn correction off and on to use the new profile."),
                "RestorePending" => L("Couldn’t finish restoring the original calibration. RHI will retry."),
                "Unsupported" => L("Requires per-user colour profiles and a display driver with MHC2 support."),
                "Failed" => L("Windows couldn’t apply the profile. Check colour profile permissions and the RHI log."),
                "Unavailable" => L("Gamma settings unavailable. Check the RHI log."),
                _ => ""
            };
            status.Visibility = status.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
        async Task SaveAsync()
        {
            if (saving || curve.SelectedIndex < 0) return;
            saving = true;
            root.IsHitTestVisible = false;
            try
            {
                if (double.IsNaN(floor.Value)) floor.Value = options.BlackFloor;
                strength.Value = double.IsNaN(strength.Value) ? options.BoostStrength : Math.Round(strength.Value);
                if (!double.IsNaN(peak.Value)) peak.Value = Math.Round(peak.Value);
                int nits = follow.IsChecked == true || double.IsNaN(paper.Value)
                    ? options.PaperWhite : (int)Math.Round(paper.Value);
                var next = new GammaOptions(toggle.IsOn, curve.SelectedIndex == 0 ? 2.2 : 2.4,
                    floor.Value, pause.IsChecked == true, exit.IsChecked == true, boost.IsOn,
                    (int)strength.Value, double.IsNaN(peak.Value) ? 0 : (int)peak.Value, rollOff.IsChecked == true,
                    follow.IsChecked == true, nits);
                await GammaService.SetAsync(path, next);
                options = GammaService.Get(path);
                if (options.FollowWindows && view.Target.HdrOn)
                    measured = await Task.Run(() => ColorProfileService.ReadWhiteNits(view.Target));
                failed = false;
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[SettingsHandler.Gamma] {ex.Message}");
                failed = true;
                boost.IsOn = options.EotfBoost;
                strength.Value = options.BoostStrength;
                peak.Value = options.BoostPeak == 0 ? double.NaN : options.BoostPeak;
                rollOff.IsChecked = options.BoostRollOff;
                toggle.IsOn = options.Enabled;
                curve.SelectedIndex = options.Gamma == 2.4 ? 1 : 0;
                floor.Value = options.BlackFloor;
                pause.IsChecked = options.PauseForHdr;
                exit.IsChecked = options.RestoreOnExit;
            }
            finally
            {
                saving = false;
                root.IsHitTestVisible = true;
                Refresh();
            }
        }
        follow.Click += (_, _) =>
        {
            if (saving) return;
            saving = true;
            if (follow.IsChecked != true) paper.Value = options.PaperWhite;
            saving = false;
            _ = SaveAsync();
        };
        paper.ValueChanged += (_, _) =>
        {
            if (follow.IsChecked != true) _ = SaveAsync();
        };
        toggle.Toggled += (_, _) => _ = SaveAsync();
        pause.Click += (_, _) => _ = SaveAsync();
        exit.Click += (_, _) => _ = SaveAsync();
        curve.SelectionChanged += (_, _) => _ = SaveAsync();
        floor.ValueChanged += (_, _) => _ = SaveAsync();
        boost.Toggled += (_, _) => _ = SaveAsync();
        rollOff.Click += (_, _) => _ = SaveAsync();
        strength.ValueChanged += (_, _) => _ = SaveAsync();
        peak.ValueChanged += (_, _) => _ = SaveAsync();
        restore.Click += (_, _) =>
        {
            if (saving) return;
            saving = true;
            toggle.IsOn = boost.IsOn = false;
            follow.IsChecked = true;
            saving = false;
            _ = SaveAsync();
        };
        timer.Tick += (_, _) => Refresh();
        root.Loaded += (_, _) => Refresh();
        root.Unloaded += (_, _) => timer.Stop();
        Refresh();
        return root;
    }
}
