// SettingsHandler.UiScale.cs — Settings › General › Appearance (right column): Interface size, Top bar size and
// Game list size. Falls back to under Start with Windows if the Appearance card couldn't be built.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public partial class SettingsHandler
{
    private ComboBox? _uiScaleCombo;
    private ComboBox? _topBarScaleCombo;
    private ComboBox? _gameListScaleCombo;
    private ComboBox? _hideScrollbarsCombo;
    private bool _uiScaleSelecting;

    /// <summary>Adds the size rows to the Appearance card (once) and selects the saved values.</summary>
    private void EnsureUiScaleRow()
    {
        try
        {
            if (_uiScaleCombo == null)
            {
                // The Appearance card's sizes column (built here if Settings hasn't built it yet)
                EnsureColorThemeCard();
                Panel list;
                int insertAt;
                if (_appearanceSizes != null)
                {
                    list = _appearanceSizes;
                    insertAt = list.Children.Count;
                }
                else if (FindRowOf(_window.SettingsCardsPanel, _window.StartWithWindowsCombo) is { } found)
                {
                    list = found.Item1;
                    insertAt = list.Children.IndexOf(found.Item2) + 1;
                }
                else
                {
                    CrashReporter.Log("[SettingsHandler.EnsureUiScaleRow] Appearance card and Start with Windows row not found");
                    return;
                }

                var row = new Grid { ColumnSpacing = 10 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = 210 });
                var label = new TextBlock { Text = L("Interface size") };
                if (Application.Current.Resources.TryGetValue("SettingsLabelStyle", out var ls) && ls is Style labelStyle)
                    label.Style = labelStyle;
                row.Children.Add(label);

                var combo = new ComboBox();
                if (Application.Current.Resources.TryGetValue("SettingsComboStyle", out var cs) && cs is Style comboStyle)
                    combo.Style = comboStyle;
                foreach (var p in MainWindow.UiScaleOptions) combo.Items.Add(p == 100 ? L("100% (normal)") : $"{p}%");
                ToolTipService.SetToolTip(combo,
                    L("Makes RHI's window smaller or larger without changing Windows' scaling. " +
                    "Useful on TVs and high-DPI screens set to 200% or more. " +
                    "You can also hold Ctrl + Shift and turn the mouse wheel. " +
                    "Pop-ups, dropdown lists and tooltips keep the Windows size."));
                Grid.SetColumn(combo, 1);
                row.Children.Add(combo);
                list.Children.Insert(Math.Min(insertAt, list.Children.Count), row);
                _uiScaleCombo = combo;
                combo.SelectionChanged += UiScaleCombo_SelectionChanged;

                // Top bar and game list sizes, on top of the interface size
                _topBarScaleCombo = AddSizeRow(list, list.Children.IndexOf(row) + 1, L("Top bar size"),
                    L("Makes the top bar smaller or larger, on top of the interface size, in every layout. " +
                    "You can also drag the top bar's bottom edge. Double-click the edge to reset it."),
                    pct => { ViewModel.Settings.TopBarScale = pct; _window.ApplyTopBarScale(); });
                AddTitleBarModeRow(list, list.Children.IndexOf(row) + 2);
                _gameListScaleCombo = AddSizeRow(list, list.Children.IndexOf(row) + 3, L("Game list size"),
                    L("Makes the game list smaller or larger, on top of the interface size (Classic+ and Tabs; " +
                    "in Spotlight, hold Ctrl and turn the mouse wheel over the covers). " +
                    "You can also drag the list's right edge. Double-click the edge to reset it."),
                    pct => { ViewModel.Settings.GameListScale = pct; _window.ApplyGameListScale(); });
                AddSectionSizesHelp(list, list.Children.IndexOf(row) + 4);
                AddHideScrollbarsRow(list, list.Children.IndexOf(row) + 5);
            }
            SelectUiScale();
            SelectChromeSizes();
            SelectHideScrollbars();
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[SettingsHandler.EnsureUiScaleRow] {ex.Message}");
        }
    }

    /// <summary>Selects the saved size in the combo (also called after Ctrl + mouse wheel changes it).</summary>
    internal void SelectUiScale()
    {
        if (_uiScaleCombo == null) return;
        _uiScaleSelecting = true;
        // A size saved by an older version that isn't in the list (67%) shows as the nearest one
        var opts = MainWindow.UiScaleOptions;
        int saved = ViewModel.Settings.UiScale;
        int idx = Array.IndexOf(opts, opts.OrderBy(p => Math.Abs(p - saved)).First());
        _uiScaleCombo.SelectedIndex = idx;
        _uiScaleSelecting = false;
    }

    private void UiScaleCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_uiScaleSelecting || _uiScaleCombo == null) return;
        try
        {
            int idx = _uiScaleCombo.SelectedIndex;
            if (idx < 0 || idx >= MainWindow.UiScaleOptions.Length) return;
            int percent = MainWindow.UiScaleOptions[idx];
            if (percent == ViewModel.Settings.UiScale) return;
            ViewModel.Settings.UiScale = percent;
            ViewModel.SaveSettingsPublic();
            _window.ApplyUiScale(percent);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[SettingsHandler.UiScaleCombo_SelectionChanged] {ex.Message}");
        }
    }

    /// <summary>"Top bar in title bar": Off / On (issue #246; MainWindow.TitleBarMode.cs). Applies at once.</summary>
    private void AddTitleBarModeRow(Panel list, int index)
    {
        var row = new Grid { ColumnSpacing = 10 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = 210 });
        var label = new TextBlock { Text = L("Top bar in title bar") };
        if (Application.Current.Resources.TryGetValue("SettingsLabelStyle", out var ls) && ls is Style labelStyle)
            label.Style = labelStyle;
        row.Children.Add(label);

        var combo = new ComboBox();
        if (Application.Current.Resources.TryGetValue("SettingsComboStyle", out var cs) && cs is Style comboStyle)
            combo.Style = comboStyle;
        combo.Items.Add(L("Off"));
        combo.Items.Add(L("On"));
        combo.SelectedIndex = ViewModel.Settings.TopBarInTitleBar ? 1 : 0;
        ToolTipService.SetToolTip(combo,
            L("Puts RHI's top bar in place of the Windows title bar, so the window gains a row of height. " +
            "Windows' minimise, maximise and close buttons stay at the top right, and dragging the bar's empty space moves the window."));
        combo.SelectionChanged += (s, e) =>
        {
            bool on = combo.SelectedIndex == 1;
            if (on == ViewModel.Settings.TopBarInTitleBar) return;
            ViewModel.Settings.TopBarInTitleBar = on;
            ViewModel.SaveSettingsPublic();
            _window.ApplyTitleBarMode();
        };
        Grid.SetColumn(combo, 1);
        row.Children.Add(combo);
        list.Children.Insert(Math.Min(index, list.Children.Count), row);
    }

    /// <summary>What Ctrl + mouse wheel does, and the button that puts every size back.</summary>
    private void AddSectionSizesHelp(Panel list, int index)
    {
        var help = new TextBlock
        {
            Text = L("Hold Ctrl and turn the mouse wheel over any part of RHI (games list, game page, slide-out panel, cards, " +
                "top bar, bottom bar, Settings) to size just that part. Ctrl + 0 puts the part under the mouse back to 100%. " +
                "Ctrl + Shift + wheel sizes everything."),
            TextWrapping = TextWrapping.Wrap,
        };
        if (Application.Current.Resources.TryGetValue("SettingsHelpStyle", out var hs) && hs is Style helpStyle) help.Style = helpStyle;
        var reset = new Button { Content = L("Reset all sizes"), HorizontalAlignment = HorizontalAlignment.Left };
        if (Application.Current.Resources.TryGetValue("SettingsButtonStyle", out var bs) && bs is Style buttonStyle) reset.Style = buttonStyle;
        ToolTipService.SetToolTip(reset, L("Puts the interface size and the size of every part of RHI back to 100%."));
        reset.Click += (s, e) => _window.ResetAllSizes();
        list.Children.Insert(Math.Min(index, list.Children.Count), help);
        list.Children.Insert(Math.Min(index + 1, list.Children.Count), reset);
    }

    /// <summary>A "label | percent combo" row (50-200%) inserted at <paramref name="index"/>; <paramref name="apply"/> gets the new percent.</summary>
    private ComboBox AddSizeRow(Panel list, int index, string labelText, string tooltip, Action<int> apply)
    {
        var row = new Grid { ColumnSpacing = 10 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = 210 });
        var label = new TextBlock { Text = labelText };
        if (Application.Current.Resources.TryGetValue("SettingsLabelStyle", out var ls) && ls is Style labelStyle)
            label.Style = labelStyle;
        row.Children.Add(label);

        var combo = new ComboBox();
        if (Application.Current.Resources.TryGetValue("SettingsComboStyle", out var cs) && cs is Style comboStyle)
            combo.Style = comboStyle;
        foreach (var p in MainWindow.UiScaleOptions) combo.Items.Add(p == 100 ? L("100% (normal)") : $"{p}%");
        ToolTipService.SetToolTip(combo, tooltip);
        Grid.SetColumn(combo, 1);
        row.Children.Add(combo);
        list.Children.Insert(Math.Min(index, list.Children.Count), row);

        combo.SelectionChanged += (s, e) =>
        {
            if (_uiScaleSelecting) return;
            try
            {
                int idx = combo.SelectedIndex;
                if (idx < 0 || idx >= MainWindow.UiScaleOptions.Length) return;
                apply(MainWindow.UiScaleOptions[idx]);
                ViewModel.SaveSettingsPublic();
                CrashReporter.Log($"[SettingsHandler.SizeRow] {labelText} {MainWindow.UiScaleOptions[idx]}%");
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[SettingsHandler.SizeRow] {labelText}: {ex.Message}");
            }
        };
        return combo;
    }

    /// <summary>Selects the saved top bar / game list sizes (also called after dragging the top bar's edge).</summary>
    internal void SelectChromeSizes()
    {
        _uiScaleSelecting = true;
        try
        {
            SelectNearest(_topBarScaleCombo, ViewModel.Settings.TopBarScale);
            SelectNearest(_gameListScaleCombo, ViewModel.Settings.GameListScale);
        }
        finally { _uiScaleSelecting = false; }
    }

    private static void SelectNearest(ComboBox? combo, int percent)
    {
        if (combo == null) return;
        var opts = MainWindow.UiScaleOptions;
        combo.SelectedIndex = Array.IndexOf(opts, opts.OrderBy(p => Math.Abs(p - percent)).First());
    }

    /// <summary>"Hide scrollbars": Off / On (issue #285). Hides scrollbars in the main view, cards and side panels while keeping Settings scrollbars visible.</summary>
    private void AddHideScrollbarsRow(Panel list, int index)
    {
        var row = new Grid { ColumnSpacing = 10 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = 210 });
        var label = new TextBlock { Text = L("Hide scrollbars") };
        if (Application.Current.Resources.TryGetValue("SettingsLabelStyle", out var ls) && ls is Style labelStyle)
            label.Style = labelStyle;
        row.Children.Add(label);

        var combo = new ComboBox();
        if (Application.Current.Resources.TryGetValue("SettingsComboStyle", out var cs) && cs is Style comboStyle)
            combo.Style = comboStyle;
        combo.Items.Add(L("Off"));
        combo.Items.Add(L("On"));
        ToolTipService.SetToolTip(combo,
            L("Hides visible scrollbars in the main game view, cards and slide-over panels while keeping mouse-wheel and touch scrolling active. Settings keeps its scrollbar visible."));
        Grid.SetColumn(combo, 1);
        row.Children.Add(combo);
        list.Children.Insert(Math.Min(index, list.Children.Count), row);
        _hideScrollbarsCombo = combo;

        combo.SelectionChanged += (_, _) =>
        {
            if (_uiScaleSelecting) return;
            bool hide = combo.SelectedIndex == 1;
            if (hide == ViewModel.Settings.HideMainScrollbars) return;
            ViewModel.Settings.HideMainScrollbars = hide;
            ViewModel.SaveSettingsPublic();
            _window.ApplyHideScrollbars();
            CrashReporter.Log($"[SettingsHandler.HideScrollbars] {(hide ? "On" : "Off")}");
        };
    }

    internal void SelectHideScrollbars()
    {
        if (_hideScrollbarsCombo == null) return;
        _uiScaleSelecting = true;
        try { _hideScrollbarsCombo.SelectedIndex = ViewModel.Settings.HideMainScrollbars ? 1 : 0; }
        finally { _uiScaleSelecting = false; }
    }
}
