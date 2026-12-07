// SettingsHandler.ControlPipe.cs -- the "RHI.Cli (scripts and agents)" row in Settings › General › Windows and
// Admin Mode, under Controller support. Built in C# (XAML constraint), added the first time Settings opens.
// Off stops the control pipe at once, so RHI.Cli can't reach this RHI.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public partial class SettingsHandler
{
    private ComboBox? _controlPipeCombo;
    private bool _controlPipeRowFailed;

    private void EnsureControlPipeSetting()
    {
        if (_controlPipeCombo != null)
        {
            _controlPipeCombo.SelectedIndex = ViewModel.Settings.ControlPipeEnabled ? 1 : 0;
            return;
        }
        if (_controlPipeRowFailed || _controllerCombo == null) return;
        try
        {
            if (FindRowWith(_window.SettingsCardsPanel, _controllerCombo, null) is not (Grid controllerRow, StackPanel column))
            {
                _controlPipeRowFailed = true;
                CrashReporter.Log("[SettingsHandler.EnsureControlPipeSetting] Controller support row not found — setting not added");
                return;
            }

            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = 210 });
            row.Children.Add(new TextBlock
            {
                Text = L("RHI.Cli (scripts and agents)"),
                Style = FindStyle("SettingsLabelStyle"),
                VerticalAlignment = VerticalAlignment.Center,
            });

            var combo = new ComboBox { Style = FindStyle("SettingsComboStyle") };
            combo.Items.Add(new ComboBoxItem { Content = L("Off") });
            combo.Items.Add(new ComboBoxItem { Content = L("On") });
            combo.SelectedIndex = ViewModel.Settings.ControlPipeEnabled ? 1 : 0;
            ToolTipService.SetToolTip(combo, L(
                "Lets scripts and AI coding agents use RHI through RHI.Cli.exe, next to RHI.exe: list your games, check one,\n"
              + "and install or remove ReShade and RenoDX the way their buttons do. Only your Windows account can use it,\n"
              + "and while RHI runs as administrator only an elevated terminal can.\n"
              + "Off: RHI.Cli can't reach RHI. Run .\\RHI.Cli --help for the commands."));
            combo.SelectionChanged += (s, e) =>
            {
                if (combo.SelectedIndex < 0) return;
                bool on = combo.SelectedIndex == 1;
                if (on == ViewModel.Settings.ControlPipeEnabled) return;
                ViewModel.Settings.ControlPipeEnabled = on;
                ViewModel.SaveSettingsPublic();
                CrashReporter.Log($"[SettingsHandler.ControlPipeEnabled] {(on ? "On" : "Off")}");
                _window.SetControlPipeEnabled(on);
            };
            Grid.SetColumn(combo, 1);
            row.Children.Add(combo);

            column.Children.Insert(column.Children.IndexOf(controllerRow) + 1, row);
            _controlPipeCombo = combo;
        }
        catch (Exception ex)
        {
            _controlPipeRowFailed = true;
            CrashReporter.Log($"[SettingsHandler.EnsureControlPipeSetting] Failed — {ex.Message}");
        }
    }
}
