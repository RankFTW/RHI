// SettingsHandler.OsDefaultVariant.cs — Settings › Components › OptiScaler: default OptiScaler version.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public partial class SettingsHandler
{
    private const string OsDefaultVariantRowTag = "OsDefaultVariantRow";

    // The dropdown's internal values, in order (built-ins, then custom builds: OsVariants.All)
    private List<string> _osDefaultVariantValues = new();

    private ComboBox? _osDefaultVariantCombo;

    /// <summary>
    /// Adds the "Default version" row above GPU type (once), built in C# because of the
    /// MainWindow.xaml constraint, and selects the saved value.
    /// </summary>
    private void EnsureOsDefaultVariantRow()
    {
        try
        {
            if (_osDefaultVariantCombo == null)
            {
                // Found by searching down from the Settings cards: FrameworkElement.Parent can be
                // null here before the page has been laid out
                if (FindRowOf(_window.SettingsCardsPanel, _window.OsGpuCombo) is not { } found)
                {
                    CrashReporter.Log("[SettingsHandler.EnsureOsDefaultVariantRow] GPU type row not found");
                    return;
                }
                var (list, gpuRow) = found;

                var row = new Grid { ColumnSpacing = 10, Tag = OsDefaultVariantRowTag };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = 210 });
                var label = new TextBlock { Text = L("Default version") };
                if (Application.Current.Resources.TryGetValue("SettingsLabelStyle", out var ls) && ls is Style labelStyle)
                    label.Style = labelStyle;
                row.Children.Add(label);

                var combo = new ComboBox();
                if (Application.Current.Resources.TryGetValue("SettingsComboStyle", out var cs) && cs is Style comboStyle)
                    combo.Style = comboStyle;
                _osDefaultVariantCombo = combo;
                FillOsDefaultVariants();
                ToolTipService.SetToolTip(combo,
                    L("The OptiScaler version installed in games where you haven't picked one in the game's OptiScaler ⚙. " +
                    "Games that already have OptiScaler keep the version they have. " +
                    "Stable is the official release, Nightly the daily build, DLSS NR and F5 DLSSNR the Neural Rendering forks. " +
                    "Custom builds you add below are listed too."));
                Grid.SetColumn(combo, 1);
                row.Children.Add(combo);
                list.Children.Insert(list.Children.IndexOf(gpuRow), row);
                _osDefaultVariantCombo = combo;
                SelectOsDefaultVariant();
                combo.SelectionChanged += OsDefaultVariantCombo_SelectionChanged;
                // Custom builds added / removed: refresh the list (the event can come from any thread)
                OsCustomBuildService.Changed += () => _window.DispatcherQueue.TryEnqueue(() =>
                {
                    FillOsDefaultVariants();
                    SelectOsDefaultVariant();
                });
                list.Children.Insert(list.Children.IndexOf(gpuRow), MakeOsNightlyCleanupRow());
                return;
            }
            FillOsDefaultVariants();
            SelectOsDefaultVariant();
            if (_osNightlyCleanupCombo != null) _osNightlyCleanupCombo.SelectedIndex = ViewModel.Settings.OsNightlyCleanup ? 1 : 0;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[SettingsHandler.EnsureOsDefaultVariantRow] {ex.Message}");
        }
    }

    /// <summary>The panel holding the row that contains <paramref name="target"/>, and that row.</summary>
    private static (Panel List, FrameworkElement Row)? FindRowOf(DependencyObject root, UIElement target)
    {
        if (root is Panel panel)
        {
            foreach (var child in panel.Children)
            {
                if (child is Panel row && row.Children.Contains(target) && child is FrameworkElement fe)
                    return (panel, fe);
                if (FindRowOf(child, target) is { } hit) return hit;
            }
        }
        else if (root is Border { Child: { } bc }) return FindRowOf(bc, target);
        else if (root is ScrollViewer { Content: DependencyObject sc }) return FindRowOf(sc, target);
        else if (root is ContentControl { Content: DependencyObject cc }) return FindRowOf(cc, target);
        return null;
    }

    private ComboBox? _osNightlyCleanupCombo;

    /// <summary>"Remove old Nightly builds" Off / On, under Default version.</summary>
    private Grid MakeOsNightlyCleanupRow()
    {
        var row = new Grid { ColumnSpacing = 10 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = 210 });
        row.Children.Add(new TextBlock { Text = L("Remove old Nightly builds"), Style = FindStyle("SettingsLabelStyle") });
        var combo = new ComboBox { Style = FindStyle("SettingsComboStyle") };
        combo.Items.Add(L("Off"));
        combo.Items.Add(L("On"));
        combo.SelectedIndex = ViewModel.Settings.OsNightlyCleanup ? 1 : 0;
        ToolTipService.SetToolTip(combo,
            L("RHI keeps a copy of every OptiScaler Nightly build it downloads, about 200-300 MB each. " +
            "On: when a new Nightly build is downloaded, older ones are deleted. RHI keeps the newest build " +
            "and any build a game is pinned to in its OptiScaler ⚙. A deleted build downloads again if you pick it later. " +
            "Games that already have OptiScaler installed aren't affected."));
        combo.SelectionChanged += (s, e) =>
        {
            if (combo.SelectedIndex < 0) return;
            bool on = combo.SelectedIndex == 1;
            if (on == ViewModel.Settings.OsNightlyCleanup) return;
            ViewModel.Settings.OsNightlyCleanup = on;
            ViewModel.SaveSettingsPublic();
            CrashReporter.Log($"[SettingsHandler.OsNightlyCleanup] {(on ? "On" : "Off")}");
            if (!on) return;
            // Clear the builds that have piled up so far
            _ = Task.Run(() =>
            {
                var (removed, bytes) = ViewModel.CleanUpOldNightlyBuilds();
                if (removed == 0) return;
                var size = bytes >= 1024L * 1024 * 1024
                    ? $"{bytes / (1024.0 * 1024 * 1024):0.0} GB"
                    : $"{bytes / (1024 * 1024)} MB";
                _window.DispatcherQueue.TryEnqueue(() => _window.ShowStatusBarMessage(
                    removed == 1 ? L("Removed 1 old OptiScaler Nightly build ({0} freed)", size)
                                 : L("Removed {0} old OptiScaler Nightly builds ({1} freed)", removed, size),
                    TimeSpan.FromSeconds(8)));
            });
        };
        Grid.SetColumn(combo, 1);
        row.Children.Add(combo);
        _osNightlyCleanupCombo = combo;
        return row;
    }

    private void FillOsDefaultVariants()
    {
        if (_osDefaultVariantCombo == null) return;
        _osDefaultVariantSelecting = true;
        var all = OsVariants.All();
        _osDefaultVariantValues = all.Select(v => v.Value).ToList();
        _osDefaultVariantCombo.Items.Clear();
        foreach (var (_, label) in all) _osDefaultVariantCombo.Items.Add(label);
        _osDefaultVariantSelecting = false;
    }

    private bool _osDefaultVariantSelecting;

    private void SelectOsDefaultVariant()
    {
        if (_osDefaultVariantCombo == null) return;
        _osDefaultVariantSelecting = true;
        int idx = _osDefaultVariantValues.IndexOf(ViewModel.Settings.OsDefaultVariant);
        _osDefaultVariantCombo.SelectedIndex = idx >= 0 ? idx : 0;
        _osDefaultVariantSelecting = false;
    }

    private void OsDefaultVariantCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_osDefaultVariantSelecting || _osDefaultVariantCombo == null) return;
        try
        {
            int idx = _osDefaultVariantCombo.SelectedIndex;
            if (idx < 0 || idx >= _osDefaultVariantValues.Count) return;
            ViewModel.SetOsDefaultVariant(_osDefaultVariantValues[idx]);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[SettingsHandler.OsDefaultVariantCombo_SelectionChanged] {ex.Message}");
        }
    }
}
