// SettingsHandler.DriverUpdates.cs -- Settings › Driver Settings › "Driver updates" card (built in C#, XAML constraint),
// inserted at the top of Section:Driver: installed / newest NVIDIA driver, Check now, Download and install, Release notes,
// driver type, notification and default install type. Hidden without an NVIDIA driver. Flow: MainWindow.DriverUpdate.cs.

using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public partial class SettingsHandler
{
    private Border? _driverUpdateCard;
    private TextBlock? _driverInstalledText;
    private TextBlock? _driverLatestText;
    private Button? _driverInstallBtn;
    private Button? _driverNotesBtn;
    private bool _driverUpdateSetupFailed;
    private bool _driverCardRefreshing;

    private static readonly string[] DriverBranches = { "GameReady", "Studio" };
    private static readonly string[] DriverModes = { "DriverOnly", "Full", "Custom" };

    private void EnsureDriverUpdatesCard()
    {
        if (_driverUpdateCard != null) { RefreshDriverUpdatesCard(); return; }
        if (_driverUpdateSetupFailed) return;
        try
        {
            StackPanel? section = null;
            foreach (var child in _window.SettingsCardsPanel.Children)
                if (child is StackPanel sp && sp.Tag is string t && t == "Section:Driver") { section = sp; break; }
            if (section == null)
            {
                _driverUpdateSetupFailed = true;
                CrashReporter.Log("[SettingsHandler.EnsureDriverUpdatesCard] Driver section not found — card not added");
                return;
            }

            var settings = ViewModel.Settings;
            var outer = new StackPanel { Spacing = 12 };
            outer.Children.Add(MakeCardHead(L("Driver updates"),
                L("RHI checks NVIDIA for a newer driver for your graphics card and can download and install it, with or without the extras (NVIDIA App, HD Audio, PhysX).")));

            // Two columns: the driver you have and the newest one on the left, the options on the right
            outer.Children.Add(MakeTwoColumns(out var stateCol, out var optionsCol));
            stateCol.Children.Add(new TextBlock { Text = L("Your driver"), Style = FindStyle("SettingsHeadStyle") });
            optionsCol.Children.Add(new TextBlock { Text = L("Options"), Style = FindStyle("SettingsHeadStyle") });
            _driverInstalledText = new TextBlock { Style = FindStyle("SettingsLabelStyle"), TextWrapping = TextWrapping.Wrap };
            _driverLatestText = new TextBlock { Style = FindStyle("SettingsLabelStyle"), TextWrapping = TextWrapping.Wrap };
            stateCol.Children.Add(_driverInstalledText);
            stateCol.Children.Add(_driverLatestText);

            var buttons = new Controls.WrapPanel { HorizontalSpacing = 8, VerticalSpacing = 8 };
            var check = DriverButton(L("Check now"), false, L("Ask NVIDIA for the newest driver now."));
            check.Click += async (s, e) =>
            {
                try
                {
                    check.IsEnabled = false;
                    await ViewModel.RunDriverUpdateCheckAsync("settings", force: true);
                }
                catch (Exception ex) { CrashReporter.Log($"[SettingsHandler.DriverUpdates] Check now failed — {ex.Message}"); }
                finally { check.IsEnabled = true; RefreshDriverUpdatesCard(); }
            };
            buttons.Children.Add(check);
            _driverInstallBtn = DriverButton(L("Download and install"), true, L("Back up your driver profiles, download the driver and run NVIDIA's installer. RHI closes while it installs."));
            _driverInstallBtn.Click += (s, e) => _window.StartDriverUpdateFlowAsync((s as FrameworkElement)?.XamlRoot)
                .SafeFireAndForget("MainWindow.StartDriverUpdateFlow");
            buttons.Children.Add(_driverInstallBtn);
            _driverNotesBtn = DriverButton(L("Release notes"), false, L("Open NVIDIA's page for this driver in the browser."));
            _driverNotesBtn.Click += (s, e) => _window.OpenDriverReleaseNotes();
            buttons.Children.Add(_driverNotesBtn);
            stateCol.Children.Add(buttons);

            var branch = new ComboBox { Style = FindStyle("SettingsComboStyle") };
            branch.Items.Add(new ComboBoxItem { Content = L("Game Ready") });
            branch.Items.Add(new ComboBoxItem { Content = L("Studio") });
            branch.SelectedIndex = Math.Max(0, Array.IndexOf(DriverBranches, settings.DriverUpdateBranch));
            ToolTipService.SetToolTip(branch, L("Game Ready drivers are tuned for new games. Studio drivers are tested for creative apps. Changing it checks again."));
            branch.SelectionChanged += (s, e) => UIFactory.Safe(async () => {
                if (_driverCardRefreshing || branch.SelectedIndex < 0) return;
                ViewModel.SetDriverUpdateOption("Branch", DriverBranches[branch.SelectedIndex]);
                try { await ViewModel.RunDriverUpdateCheckAsync("branch changed", force: true); }
                catch (Exception ex) { CrashReporter.Log($"[SettingsHandler.DriverUpdates] Check failed — {ex.Message}"); }
                RefreshDriverUpdatesCard();
            });
            optionsCol.Children.Add(SettingRow(L("Driver type"), branch));

            var notify = new ComboBox { Style = FindStyle("SettingsComboStyle") };
            notify.Items.Add(new ComboBoxItem { Content = L("Off") });
            notify.Items.Add(new ComboBoxItem { Content = L("On") });
            notify.SelectedIndex = settings.DriverUpdateNotify ? 1 : 0;
            ToolTipService.SetToolTip(notify, L("On shows a pop-up once for each new driver. Off keeps it quiet; this card and the game page still show it."));
            notify.SelectionChanged += (s, e) =>
            {
                if (_driverCardRefreshing || notify.SelectedIndex < 0) return;
                ViewModel.SetDriverUpdateOption("Notify", notify.SelectedIndex == 1 ? "true" : "false");
            };
            optionsCol.Children.Add(SettingRow(L("Tell me about new drivers"), notify));

            var mode = new ComboBox { Style = FindStyle("SettingsComboStyle") };
            mode.Items.Add(new ComboBoxItem { Content = L("Driver only (recommended)") });
            mode.Items.Add(new ComboBoxItem { Content = L("Full NVIDIA installer") });
            mode.Items.Add(new ComboBoxItem { Content = L("Choose components...") });
            mode.SelectedIndex = Math.Max(0, Array.IndexOf(DriverModes, settings.DriverInstallMode));
            ToolTipService.SetToolTip(mode, L("What the install dialog starts with. You can still change it each time."));
            mode.SelectionChanged += (s, e) =>
            {
                if (_driverCardRefreshing || mode.SelectedIndex < 0) return;
                ViewModel.SetDriverUpdateOption("Mode", DriverModes[mode.SelectedIndex]);
            };
            optionsCol.Children.Add(SettingRow(L("Install type"), mode));

            _driverUpdateCard = new Border { Style = FindStyle("SettingsCardStyle"), Child = outer };
            int index = Math.Min(1, section.Children.Count); // after the heading + description block
            section.Children.Insert(index, _driverUpdateCard);
            ViewModel.DriverUpdateChanged += () => { if (_window.SettingsPanel.Visibility == Visibility.Visible) RefreshDriverUpdatesCard(); };
            RefreshDriverUpdatesCard();
            // The first look may come before NVAPI has started: check once so the card isn't stuck on "not checked"
            _ = ViewModel.RunDriverUpdateCheckAsync("settings opened");
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or ArgumentException)
        {
            _driverUpdateSetupFailed = true;
            _driverUpdateCard = null;
            CrashReporter.Log($"[SettingsHandler.EnsureDriverUpdatesCard] Failed — {ex.Message}");
        }
    }

    private void RefreshDriverUpdatesCard()
    {
        if (_driverUpdateCard == null) return;
        try
        {
            _driverCardRefreshing = true;
            var svc = App.Services.GetRequiredService<INvidiaDriverUpdateService>();
            var installed = svc.InstalledVersion;
            _driverUpdateCard.Visibility = string.IsNullOrEmpty(installed) ? Visibility.Collapsed : Visibility.Visible;
            if (string.IsNullOrEmpty(installed)) return;

            _driverInstalledText!.Text = L("Installed driver: {0}", installed);
            var latest = svc.Latest;
            if (latest == null) _driverLatestText!.Text = L("Newest driver: not checked yet");
            else
            {
                var released = latest.Released is { } d ? " (" + L("released {0}", d.ToLocalTime().ToString("d", System.Globalization.CultureInfo.CurrentCulture)) + ")" : "";
                _driverLatestText!.Text = svc.UpdateAvailable
                    ? L("Newest driver: {0}", latest.Version) + released
                    : L("Newest driver: {0}. You have the newest driver.", latest.Version);
            }
            _driverInstallBtn!.IsEnabled = svc.UpdateAvailable;
            _driverNotesBtn!.IsEnabled = latest != null && !string.IsNullOrEmpty(latest.DetailsUrl);
        }
        finally { _driverCardRefreshing = false; }
    }

    private static Button DriverButton(string text, bool primary, string tooltip)
    {
        var btn = new Button { Content = text, Style = FindStyle(primary ? "SettingsPrimaryButtonStyle" : "SettingsButtonStyle") };
        var key = primary ? "SettingsButtonBlueBrush" : ResourceKeys.SettingsLabelBrush;
        if (Application.Current.Resources.TryGetValue(key, out var v) && v is Brush brush)
        {
            btn.Foreground = brush;
            // Keep the text colour on hover / press (WinUI hover colour sticks otherwise)
            btn.Resources["ButtonForegroundPointerOver"] = brush;
            btn.Resources["ButtonForegroundPressed"] = brush;
        }
        ToolTipService.SetToolTip(btn, tooltip);
        return btn;
    }
}
