// SettingsHandler.DisplayLayouts.cs -- "Display layout" in Settings › Launch & presets › When a game starts (right
// column; built in C#, XAML constraint): the default layout RHI switches to when it launches a game (put back when
// the game closes), and saved layouts (any arrangement the user sets up in Windows, saved with Save current layout).
// Added the first time Settings opens (its own card in Displays if Launch & presets couldn't be made); re-read each
// time Settings opens.
// Windows calls: Services/DisplayLayoutService.cs; saved layouts: Services/DisplayLayoutStore.cs.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public partial class SettingsHandler
{
    private StackPanel? _dlBody;
    private TextBlock? _dlStatus;
    private bool _dlCardFailed;
    private int _dlLoadId;
    private string? _dlConfirmDelete;

    private void EnsureDisplayLayoutsCard()
    {
        if (_dlBody != null) { _ = LoadDisplayLayoutsCardAsync(); return; }
        if (_dlCardFailed) return;
        try
        {
            var head = MakeCardHead(L("Display layout"),
                L("Which displays are on while the game runs."),
                L("Which displays are on when RHI launches a game: extend, duplicate, one display only, or a layout you saved. "
                + "Your layout from before is put back when the game closes. Windows can't turn HDR on while displays are duplicated, "
                + "so switching to one display first lets HDR on launch work. Each game can have its own choice in its ⚙ (Launching)."),
                titleStyle: "SettingsHeadStyle");
            _dlBody = new StackPanel { Spacing = 9 };
            _dlStatus = new TextBlock { Style = FindStyle("SettingsNoteStyle"), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };

            EnsureLaunchSection();
            if (_launchRightCol is { } col)
            {
                head.Margin = new Thickness(0, 6, 0, 0);
                col.Children.Add(head);
                col.Children.Add(_dlBody);
                col.Children.Add(_dlStatus);
            }
            else
            {
                // Fallback: its own card in the Displays section, after the Colour card
                StackPanel? section = null;
                foreach (var child in _window.SettingsCardsPanel.Children)
                    if (child is StackPanel sp && sp.Tag is string t && t == "Section:Display") { section = sp; break; }
                if (section == null)
                {
                    _dlCardFailed = true;
                    _dlBody = null;
                    CrashReporter.Log("[SettingsHandler.EnsureDisplayLayoutsCard] Display section not found — card not added");
                    return;
                }
                var card = new Border { Style = FindStyle("SettingsCardStyle") };
                var outer = new StackPanel { Spacing = 10 };
                card.Child = outer;
                outer.Children.Add(head);
                outer.Children.Add(_dlBody);
                outer.Children.Add(_dlStatus);
                int idx = section.Children.IndexOf(_window.ResolutionControlCard);
                if (idx >= 0) section.Children.Insert(idx + 1, card);
                else section.Children.Add(card);
            }
            _ = LoadDisplayLayoutsCardAsync();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or ArgumentException)
        {
            _dlCardFailed = true;
            _dlBody = null;
            CrashReporter.Log($"[SettingsHandler.EnsureDisplayLayoutsCard] Failed — {ex.Message}");
        }
    }

    /// <summary>Redraws the card after a layout changed outside it (control pipe). Does nothing before Settings was opened.</summary>
    internal void ReloadDisplayLayoutsCard() => _ = LoadDisplayLayoutsCardAsync();

    private async Task LoadDisplayLayoutsCardAsync()
    {
        if (_dlBody == null) return;
        int id = ++_dlLoadId;
        List<DisplayLayoutMonitor> monitors;
        string? current;
        try
        {
            (monitors, current) = await Task.Run(() => (DisplayLayoutService.GetMonitors(), DisplayLayoutService.Capture()?.Summary));
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.ExternalException)
        {
            CrashReporter.Log($"[SettingsHandler.LoadDisplayLayoutsCardAsync] Failed — {ex.Message}");
            (monitors, current) = (new(), null);
        }
        if (id != _dlLoadId || _dlBody == null) return;
        BuildDisplayLayoutsBody(monitors, current);
    }

    private void BuildDisplayLayoutsBody(List<DisplayLayoutMonitor> monitors, string? current)
    {
        if (_dlBody == null) return;
        _dlBody.Children.Clear();
        var saved = DisplayLayoutStore.Default.GetAll();

        // ── Default for all games ──
        var choices = new List<(string Label, string Value)> { (L("Don't change"), DisplayLayoutService.Off) };
        choices.AddRange(DisplayLayoutService.Choices(monitors, saved));
        var value = ViewModel.Settings.DisplayLayoutDefault;
        if (DisplayLayoutService.IsActive(value) && !choices.Any(c => c.Value.Equals(value, StringComparison.OrdinalIgnoreCase)))
            choices.Add((DisplayLayoutService.Label(value, monitors, saved), value)); // a display that isn't connected now
        var combo = new ComboBox { Style = FindStyle("SettingsComboStyle") };
        foreach (var c in choices) combo.Items.Add(c.Label);
        combo.SelectedIndex = Math.Max(0, choices.FindIndex(c => c.Value.Equals(value, StringComparison.OrdinalIgnoreCase)));
        ToolTipService.SetToolTip(combo, L("The layout RHI switches to when it launches a game, unless the game has its own choice in its ⚙ "
            + "or its display mode sets one. Only used when the game is launched from RHI."));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(combo, L("Default display layout on launch"));
        combo.SelectionChanged += (s, e) =>
        {
            if (combo.SelectedIndex < 0 || combo.SelectedIndex >= choices.Count) return;
            ViewModel.SetDisplayLayoutDefault(choices[combo.SelectedIndex].Value);
        };
        _dlBody.Children.Add(SettingRow(L("Default for all games"), combo));
        _dlBody.Children.Add(new TextBlock
        {
            Text = current != null ? L("Now: {0}", current) : L("Couldn't read the current layout from Windows."),
            Style = FindStyle("SettingsHelpStyle"),
            TextWrapping = TextWrapping.Wrap,
        });

        // ── Saved layouts ──
        var savedHead = MakeCardHead(L("Saved layouts"),
            L("Set Windows up the way you want, then save it to pick it above."),
            L("For any other arrangement: set Windows up the way you want it (Win+P or Windows display settings), "
            + "then save it here. RHI keeps which displays are on, which are duplicated, their positions and resolutions."),
            titleStyle: "SettingsHeadStyle");
        savedHead.Margin = new Thickness(0, 6, 0, 0);
        _dlBody.Children.Add(savedHead);

        var nameBox = new TextBox
        {
            Style = FindStyle("SettingsTextBoxStyle"),
            PlaceholderText = L("Name, e.g. TV only"),
            MaxLength = 40,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(nameBox, L("Name for the saved layout"));
        var saveBtn = DlButton(L("Save current layout"), primary: true,
            L("Saves the layout Windows is using now under this name."), () => SaveCurrentLayoutAsync(nameBox.Text));
        nameBox.KeyDown += (s, e) =>
        {
            if (e.Key != Windows.System.VirtualKey.Enter) return;
            e.Handled = true;
            _ = SaveCurrentLayoutAsync(nameBox.Text);
        };
        var saveRow = new Grid { ColumnSpacing = 8 };
        saveRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = 300 });
        saveRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        saveRow.Children.Add(nameBox);
        Grid.SetColumn(saveBtn, 1);
        saveRow.Children.Add(saveBtn);
        _dlBody.Children.Add(saveRow);

        if (saved.Count == 0)
        {
            _dlBody.Children.Add(new TextBlock { Text = L("No saved layouts yet."), Style = FindStyle("SettingsNoteStyle") });
            return;
        }
        foreach (var layout in saved)
            _dlBody.Children.Add(MakeSavedLayoutRow(layout));
    }

    private UIElement MakeSavedLayoutRow(SavedDisplayLayout layout)
    {
        var row = new Grid { ColumnSpacing = 10 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = layout.Name, Style = FindStyle("SettingsLabelStyle"), TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(new TextBlock { Text = layout.Layout.Summary, Style = FindStyle("SettingsHelpStyle"), TextWrapping = TextWrapping.Wrap });
        row.Children.Add(text);

        bool confirming = _dlConfirmDelete == layout.Id;
        var del = DlButton(confirming ? L("Click again to delete") : L("Delete"), primary: false,
            L("Deletes this saved layout. Games set to it go back to following Settings."), async () =>
            {
                if (_dlConfirmDelete != layout.Id)
                {
                    _dlConfirmDelete = layout.Id;
                    await LoadDisplayLayoutsCardAsync();
                    return;
                }
                _dlConfirmDelete = null;
                DisplayLayoutStore.Default.Delete(layout.Id);
                ViewModel.ForgetSavedDisplayLayout(layout.Id);
                DisplayModeItems.ResetDisplayLayoutChoices();
                CrashReporter.Log($"[SettingsHandler.DisplayLayouts] Deleted saved layout '{layout.Name}'");
                SetDlStatus(L("Deleted '{0}'.", layout.Name), false);
                await LoadDisplayLayoutsCardAsync();
            }, danger: true);
        Grid.SetColumn(del, 1);
        row.Children.Add(del);
        return row;
    }

    private async Task SaveCurrentLayoutAsync(string name)
    {
        name = name.Trim();
        if (name.Length == 0) { SetDlStatus(L("Type a name for the layout first."), true); return; }
        if (DisplayLayoutStore.Default.GetAll().Any(l => l.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            SetDlStatus(L("There's already a layout called '{0}'.", name), true);
            return;
        }
        var snap = await Task.Run(DisplayLayoutService.Capture);
        if (snap == null) { SetDlStatus(L("Couldn't read the current layout from Windows."), true); return; }
        DisplayLayoutStore.Default.Add(name, snap);
        DisplayModeItems.ResetDisplayLayoutChoices();
        CrashReporter.Log($"[SettingsHandler.DisplayLayouts] Saved layout '{name}': {snap.Summary}");
        SetDlStatus(L("Saved '{0}' ({1}).", name, snap.Summary), false);
        await LoadDisplayLayoutsCardAsync();
    }

    private void SetDlStatus(string text, bool error)
    {
        if (_dlStatus == null) return;
        _dlStatus.Text = text;
        _dlStatus.Foreground = UIFactory.Brush(error ? ResourceKeys.AccentRedBrush : ResourceKeys.SettingsLabelBrush);
        _dlStatus.Visibility = Visibility.Visible;
    }

    private Button DlButton(string text, bool primary, string tooltip, Func<Task> onClick, bool danger = false)
    {
        var style = danger ? "SettingsDangerButtonStyle" : primary ? "SettingsPrimaryButtonStyle" : "SettingsButtonStyle";
        var btn = new Button { Content = text, Style = FindStyle(style), VerticalAlignment = VerticalAlignment.Center };
        var key = danger ? ResourceKeys.AccentRedBrush : primary ? "SettingsButtonBlueBrush" : ResourceKeys.SettingsLabelBrush;
        if (Application.Current.Resources.TryGetValue(key, out var v) && v is Brush brush)
        {
            btn.Foreground = brush;
            // Keep the text colour on hover / press (WinUI hover colour sticks otherwise)
            btn.Resources["ButtonForegroundPointerOver"] = brush;
            btn.Resources["ButtonForegroundPressed"] = brush;
        }
        ToolTipService.SetToolTip(btn, tooltip);
        btn.Click += async (s, e) =>
        {
            try { await onClick(); }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
            {
                CrashReporter.Log($"[SettingsHandler.DisplayLayouts] '{text}' failed — {ex.Message}");
                SetDlStatus(L("{0} failed: {1}", text, ex.Message), true);
            }
        };
        return btn;
    }
}
