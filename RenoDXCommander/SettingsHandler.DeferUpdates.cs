// SettingsHandler.DeferUpdates.cs -- the "Defer while gaming" row in Settings › General › Updates,
// in the right-hand "Automatic updates" column. Built in C# (XAML constraint), added the first time
// Settings opens.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public partial class SettingsHandler
{
    private ComboBox? _deferUpdatesWhileGamingCombo;
    private bool _deferUpdatesRowFailed;

    private void EnsureDeferUpdatesSetting()
    {
        if (_deferUpdatesWhileGamingCombo != null)
        {
            _deferUpdatesWhileGamingCombo.SelectedIndex = ViewModel.Settings.DeferUpdatesWhileGaming ? 1 : 0;
            return;
        }
        if (_deferUpdatesRowFailed) return;
        try
        {
            if (FindRowWith(_window.SettingsCardsPanel, _window.AutoUpdateComponentsCombo, null) is not (Grid _, StackPanel column))
            {
                _deferUpdatesRowFailed = true;
                CrashReporter.Log("[SettingsHandler.EnsureDeferUpdatesSetting] Automatic updates column not found — setting not added");
                return;
            }

            var row = new Grid
            {
                ColumnSpacing = 10,
                Margin = new Thickness(0, 6, 0, 0),
            };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = 210 });
            row.Children.Add(new TextBlock
            {
                Text = L("Defer while gaming"),
                Style = FindStyle("SettingsLabelStyle"),
                VerticalAlignment = VerticalAlignment.Center,
            });

            var combo = new ComboBox { Style = FindStyle("SettingsComboStyle") };
            combo.Items.Add(new ComboBoxItem { Content = L("Off") });
            combo.Items.Add(new ComboBoxItem { Content = L("On") });
            combo.SelectedIndex = ViewModel.Settings.DeferUpdatesWhileGaming ? 1 : 0;
            ToolTipService.SetToolTip(combo,
                L("When On, RHI pauses all background update checks while a game launched through RHI is running and runs them once it closes."));
            combo.SelectionChanged += (s, e) =>
            {
                try
                {
                    if (combo.SelectedIndex < 0) return;
                    bool on = combo.SelectedIndex == 1;
                    if (on == ViewModel.Settings.DeferUpdatesWhileGaming) return;
                    ViewModel.Settings.DeferUpdatesWhileGaming = on;
                    ViewModel.SaveSettingsPublic();
                    CrashReporter.Log($"[SettingsHandler.DeferUpdates] {(on ? "On" : "Off")}");
                    if (!on) ViewModel.TriggerDeferredPeriodicCheckIfPending("setting disabled");
                }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[SettingsHandler.DeferUpdates] Failed — {ex.Message}");
                }
            };
            Grid.SetColumn(combo, 1);
            row.Children.Add(combo);

            var help = new TextBlock
            {
                Text = L("Pause background update checks while a game launched through RHI is running, and run them once it closes."),
                Style = FindStyle("SettingsHelpStyle"),
                TextWrapping = TextWrapping.Wrap,
            };

            column.Children.Add(row);
            column.Children.Add(help);

            _deferUpdatesWhileGamingCombo = combo;
        }
        catch (Exception ex)
        {
            _deferUpdatesRowFailed = true;
            CrashReporter.Log($"[SettingsHandler.EnsureDeferUpdatesSetting] Failed — {ex.Message}");
        }
    }
}
