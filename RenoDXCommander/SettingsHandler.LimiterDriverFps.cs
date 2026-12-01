// SettingsHandler.LimiterDriverFps.cs -- "Driver FPS limit on install" row in Settings › Components › ReLimiter,
// under Pacing preference. Built in C# (XAML constraint). Settings.LimiterTurnsOffDriverFps: Turn off (default) =
// installing ReLimiter / Display Commander sets the game's NVIDIA FPS limit Off and uninstalling clears it (and a
// global driver cap turns it Off in every limiter game); Leave alone = none of that touches the per-game limit.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public partial class SettingsHandler
{
    private ComboBox? _limiterDriverFpsCombo;
    private bool _limiterDriverFpsRowFailed;
    private bool _limiterDriverFpsFilling;

    /// <summary>Adds the row once (after Pacing preference, else DLSS hooks), then shows the saved value.</summary>
    private void EnsureLimiterDriverFpsRow()
    {
        if (_limiterDriverFpsCombo == null && !_limiterDriverFpsRowFailed)
        {
            try
            {
                var anchor = (UIElement?)_ulPacingCombo ?? _window.UlDlssHooksCombo;
                if (FindRowWith(_window.SettingsCardsPanel, anchor, null) is not (Grid anchorRow, StackPanel column))
                {
                    _limiterDriverFpsRowFailed = true;
                    CrashReporter.Log("[SettingsHandler.EnsureLimiterDriverFpsRow] Anchor row not found — setting not added");
                    return;
                }

                var tip = L("What installing ReLimiter or Display Commander does to the game's NVIDIA FPS limit (its driver profile).\n"
                    + "Turn off: sets the game's FPS limit to Off so the two limiters don't fight, and removing the limiter "
                    + "puts the game back on the global limit. Choosing a global FPS limit in Settings › Driver also turns it Off "
                    + "in every game with ReLimiter or Display Commander.\n"
                    + "Leave alone: installing, removing and the global FPS limit leave each game's own FPS limit as it is.");

                var row = new Grid { ColumnSpacing = 10 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = 210 });
                var label = new TextBlock
                {
                    Text = L("Driver FPS limit on install"),
                    Style = FindStyle("SettingsLabelStyle"),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                ToolTipService.SetToolTip(label, tip);
                row.Children.Add(label);

                var combo = new ComboBox { Style = FindStyle("SettingsComboStyle"), HorizontalAlignment = HorizontalAlignment.Stretch };
                combo.Items.Add(new ComboBoxItem { Content = L("Turn off") });
                combo.Items.Add(new ComboBoxItem { Content = L("Leave alone") });
                ToolTipService.SetToolTip(combo, tip);
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(combo, L("Driver FPS limit on install"));
                combo.SelectionChanged += LimiterDriverFpsCombo_SelectionChanged;
                Grid.SetColumn(combo, 1);
                row.Children.Add(combo);

                column.Children.Insert(column.Children.IndexOf(anchorRow) + 1, row);
                _limiterDriverFpsCombo = combo;
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or ArgumentException)
            {
                _limiterDriverFpsRowFailed = true;
                CrashReporter.Log($"[SettingsHandler.EnsureLimiterDriverFpsRow] Failed — {ex.Message}");
                return;
            }
        }
        if (_limiterDriverFpsCombo == null) return;
        _limiterDriverFpsFilling = true;
        _limiterDriverFpsCombo.SelectedIndex = ViewModel.Settings.LimiterTurnsOffDriverFps ? 0 : 1;
        _limiterDriverFpsFilling = false;
    }

    private void LimiterDriverFpsCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_limiterDriverFpsFilling || _limiterDriverFpsCombo is not { SelectedIndex: >= 0 } combo) return;
        bool turnOff = combo.SelectedIndex == 0;
        if (turnOff == ViewModel.Settings.LimiterTurnsOffDriverFps) return;
        ViewModel.Settings.LimiterTurnsOffDriverFps = turnOff;
        ViewModel.SaveSettingsPublic();
        CrashReporter.Log($"[SettingsHandler.LimiterDriverFps] {(turnOff ? "Turn off" : "Leave alone")}");
    }
}
