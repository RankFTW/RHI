// SettingsHandler.MinimiseForGame.cs -- the "Minimise while a game runs" row in Settings › Launch & presets ›
// When a game starts (right column, top; under Start with Windows in General if that section couldn't be made).
// Built in C# (XAML constraint).

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public partial class SettingsHandler
{
    private ComboBox? _minimiseForGameCombo;
    private bool _minimiseForGameRowFailed;

    private void EnsureMinimiseForGameSetting()
    {
        if (_minimiseForGameCombo != null)
        {
            _minimiseForGameCombo.SelectedIndex = ViewModel.Settings.MinimiseWhileGameRuns ? 1 : 0;
            return;
        }
        if (_minimiseForGameRowFailed) return;
        try
        {
            // Launch & presets › When a game starts, right column (top); else General, under Start with Windows
            EnsureLaunchSection();
            var launchCol = _launchRightCol;
            Grid? startRow = null;
            StackPanel? column = null;
            if (launchCol == null)
            {
                if (FindRowWith(_window.SettingsCardsPanel, _window.StartWithWindowsCombo, null) is not (Grid r, StackPanel c))
                {
                    _minimiseForGameRowFailed = true;
                    CrashReporter.Log("[SettingsHandler.EnsureMinimiseForGameSetting] Start with Windows row not found — setting not added");
                    return;
                }
                (startRow, column) = (r, c);
            }

            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = 210 });
            row.Children.Add(new TextBlock
            {
                Text = L("Minimise while a game runs"),
                Style = FindStyle("SettingsLabelStyle"),
                VerticalAlignment = VerticalAlignment.Center,
            });

            var combo = new ComboBox { Style = FindStyle("SettingsComboStyle") };
            combo.Items.Add(new ComboBoxItem { Content = L("Off") });
            combo.Items.Add(new ComboBoxItem { Content = L("On") });
            combo.SelectedIndex = ViewModel.Settings.MinimiseWhileGameRuns ? 1 : 0;
            ToolTipService.SetToolTip(combo,
                L("RHI minimises when you launch a game from it, and comes back as it was (normal or maximised) when the game closes.\n"
              + "If you bring RHI back or close it to the tray while the game runs, it's left as you put it."));
            combo.SelectionChanged += (s, e) =>
            {
                if (combo.SelectedIndex < 0) return;
                bool on = combo.SelectedIndex == 1;
                if (on == ViewModel.Settings.MinimiseWhileGameRuns) return;
                ViewModel.Settings.MinimiseWhileGameRuns = on;
                ViewModel.SaveSettingsPublic();
                CrashReporter.Log($"[SettingsHandler.MinimiseWhileGameRuns] {(on ? "On" : "Off")}");
            };
            Grid.SetColumn(combo, 1);
            row.Children.Add(combo);

            if (launchCol != null)
            {
                launchCol.Children.Insert(0, new TextBlock { Text = L("RHI's window"), Style = FindStyle("SettingsHeadStyle") });
                launchCol.Children.Insert(1, row);
            }
            else column!.Children.Insert(column.Children.IndexOf(startRow!) + 1, row);
            _minimiseForGameCombo = combo;
        }
        catch (Exception ex)
        {
            _minimiseForGameRowFailed = true;
            CrashReporter.Log($"[SettingsHandler.EnsureMinimiseForGameSetting] Failed — {ex.Message}");
        }
    }
}
