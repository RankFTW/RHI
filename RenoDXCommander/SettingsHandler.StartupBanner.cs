// SettingsHandler.StartupBanner.cs -- the "Startup banner" row in Settings › ReShade › Keys and screenshots, under
// ReShade menu position. Built in C# (XAML constraint), added the first time Settings opens.
// Saved on change; applied on the next reshade.ini write and by "Write these to all games" (ReShadeStartupBanner.cs).

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public partial class SettingsHandler
{
    private ComboBox? _startupBannerCombo;
    private bool _startupBannerRowFailed;

    /// <summary>Call after EnsureOverlaySideSetting (the row goes under it).</summary>
    private void EnsureStartupBannerSetting()
    {
        if (_startupBannerCombo != null)
        {
            _startupBannerCombo.SelectedIndex = ViewModel.Settings.RsHideStartupBanner ? 1 : 0;
            return;
        }
        if (_startupBannerRowFailed) return;
        try
        {
            var anchor = (FrameworkElement?)_overlaySideCombo ?? (FrameworkElement?)_shippedAddonsCombo ?? _window.RsVariableListUseTabsCombo;
            if (FindRowWith(_window.SettingsCardsPanel, anchor, null) is not (Grid anchorRow, StackPanel column))
            {
                _startupBannerRowFailed = true;
                CrashReporter.Log("[SettingsHandler.EnsureStartupBannerSetting] Row to add it under not found — setting not added");
                return;
            }

            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = 210 });
            row.Children.Add(new TextBlock
            {
                Text = L("Startup banner"),
                Style = FindStyle("SettingsLabelStyle"),
                VerticalAlignment = VerticalAlignment.Center,
            });

            var combo = new ComboBox { Style = FindStyle("SettingsComboStyle") };
            combo.Items.Add(new ComboBoxItem { Content = L("Shown") });
            combo.Items.Add(new ComboBoxItem { Content = L("Hidden") });
            combo.SelectedIndex = ViewModel.Settings.RsHideStartupBanner ? 1 : 0;
            ToolTipService.SetToolTip(combo,
                L("The ReShade text at the top of the screen when a game starts.\n"
              + "Hidden: needs ReShade 6.9 or newer; older versions still show it. A small spinner can still appear while effects load.\n"
              + "Applies the next time RHI writes a game's reshade.ini, or straight away with Write these to all games. Close the game first: ReShade saves its own settings when it exits."));
            combo.SelectionChanged += (s, e) =>
            {
                if (combo.SelectedIndex < 0) return;
                bool hide = combo.SelectedIndex == 1;
                if (hide == ViewModel.Settings.RsHideStartupBanner) return;
                ViewModel.Settings.RsHideStartupBanner = hide;
                ViewModel.SaveSettingsPublic();
                CrashReporter.Log($"[SettingsHandler.StartupBanner] {(hide ? "Hidden" : "Shown")}");
            };
            Grid.SetColumn(combo, 1);
            row.Children.Add(combo);

            column.Children.Insert(column.Children.IndexOf(anchorRow) + 1, row);
            _startupBannerCombo = combo;
        }
        catch (Exception ex)
        {
            _startupBannerRowFailed = true;
            CrashReporter.Log($"[SettingsHandler.EnsureStartupBannerSetting] Failed — {ex.Message}");
        }
    }
}
