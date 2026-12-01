// SettingsHandler.ThemeSaved.cs -- Saved themes in the Appearance card (Custom): named copies of the custom colours.
// Save theme... names the current colours; Import theme... adds the imported code here too. Saved themes are listed
// in the Theme combo after the built-in ones (picking one loads its colours as Custom) and in the Saved themes list
// below the buttons, where each can be used, renamed or deleted. Storage: SavedThemes.cs (settings "SavedThemes").

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public partial class SettingsHandler
{
    private StackPanel? _savedThemesList;
    /// <summary>The saved theme last picked or saved, preferred in the Theme list when two saved themes have the same colours.</summary>
    private string? _shownSavedTheme;

    private List<SavedTheme> SavedThemeList => ViewModel.Settings.SavedThemes;

    /// <summary>Built-in themes, then saved themes, then Custom.</summary>
    private void RebuildThemeComboItems()
    {
        if (_themeCombo == null) return;
        bool was = _themeSelecting;
        _themeSelecting = true;
        try
        {
            _themeCombo.Items.Clear();
            foreach (var p in ThemePresets.All) _themeCombo.Items.Add(p.Label);
            foreach (var t in SavedThemeList) _themeCombo.Items.Add(t.Name);
            _themeCombo.Items.Add(L("Custom"));
        }
        finally { _themeSelecting = was; }
    }

    /// <summary>Index in <see cref="SavedThemeList"/> of the saved theme with exactly these colours, or -1.</summary>
    private int FindShownSavedTheme(string? customColours)
    {
        var list = SavedThemeList;
        if (_shownSavedTheme != null)
        {
            int preferred = list.FindIndex(t => string.Equals(t.Name, _shownSavedTheme, StringComparison.OrdinalIgnoreCase));
            if (preferred >= 0 && SavedThemes.Matches(list[preferred], customColours)) return preferred;
        }
        return list.FindIndex(t => SavedThemes.Matches(t, customColours));
    }

    private StackPanel BuildSavedThemesSection()
    {
        var section = new StackPanel { Spacing = 8, Margin = new Thickness(0, 6, 0, 0) };
        section.Children.Add(new TextBlock { Text = L("Saved themes"), Style = FindStyle("SettingsHeadStyle") });
        _savedThemesList = new StackPanel { Spacing = 6 };
        section.Children.Add(_savedThemesList);
        RebuildSavedThemesList();
        return section;
    }

    private void RebuildSavedThemesList()
    {
        if (_savedThemesList == null) return;
        _savedThemesList.Children.Clear();
        if (SavedThemeList.Count == 0)
        {
            _savedThemesList.Children.Add(new TextBlock
            {
                Text = L("No saved themes yet. Use Save theme to keep these colours under a name; imported theme codes are saved here too."),
                Style = FindStyle("SettingsNoteStyle"),
                TextWrapping = TextWrapping.Wrap,
            });
            return;
        }
        foreach (var t in SavedThemeList) _savedThemesList.Children.Add(MakeSavedThemeRow(t));
    }

    /// <summary>"[colour strip] Name | Use | Rename | Delete".</summary>
    private Grid MakeSavedThemeRow(SavedTheme theme)
    {
        var row = new Grid { ColumnSpacing = 10 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // The theme's own colours (plain brushes, not themed), so themes can be told apart at a glance
        var palette = SavedThemes.PaletteOf(theme);
        var strip = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var stripBorder = new Border
        {
            CornerRadius = new CornerRadius(4),
            BorderThickness = new Thickness(1),
            BorderBrush = UIFactory.Brush(ResourceKeys.BorderStrongBrush),
            Child = strip,
            VerticalAlignment = VerticalAlignment.Center,
        };
        foreach (var key in new[] { "Background", "Panel", "Text", "Accent", "Buttons", "Installed", "Update", "Warning", "Error" })
            strip.Children.Add(new Border { Width = 12, Height = 16, Background = new SolidColorBrush(palette.Get(key)) });
        row.Children.Add(stripBorder);

        var name = new TextBlock
        {
            Text = theme.Name,
            Style = FindStyle("SettingsLabelStyle"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
        ToolTipService.SetToolTip(name, theme.Name);
        Grid.SetColumn(name, 1);
        row.Children.Add(name);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        buttons.Children.Add(MakeThemeButton(L("Use"), L("Switches RHI to this theme's colours."), _ => UseSavedTheme(theme)));
        buttons.Children.Add(MakeThemeButton(L("Rename"), L("Gives this saved theme a new name."), btn => ShowRenameThemeFlyout(btn, theme)));
        buttons.Children.Add(MakeThemeButton(L("Delete"), L("Removes this saved theme. The colours RHI shows now stay as they are."),
            btn => ShowDeleteThemeFlyout(btn, theme)));
        Grid.SetColumn(buttons, 2);
        row.Children.Add(buttons);
        return row;
    }

    private void UseSavedTheme(SavedTheme theme)
    {
        _shownSavedTheme = theme.Name;
        SetCustom(SavedThemes.PaletteOf(theme), save: true);
        CrashReporter.Log($"[SettingsHandler.UseSavedTheme] '{theme.Name}'");
    }

    /// <summary>Saves the list and refreshes the Theme combo and the Saved themes list.</summary>
    private void SavedThemesChanged()
    {
        ViewModel.SaveSettingsPublic();
        RebuildThemeComboItems();
        RebuildSavedThemesList();
        SelectSavedTheme();
    }

    /// <summary>Adds the imported colours to the saved themes (a taken name gets a number on the end). Returns the name used.</summary>
    private string SaveImportedTheme(string? typedName, ThemePalette palette)
    {
        var name = SavedThemes.UniqueName(SavedThemeList, SavedThemes.CleanName(typedName) is { Length: > 0 } n ? n : L("Imported theme"));
        SavedThemes.AddOrReplace(SavedThemeList, name, palette);
        _shownSavedTheme = name;
        SavedThemesChanged();
        CrashReporter.Log($"[SettingsHandler.SaveImportedTheme] Saved '{name}'");
        return name;
    }

    // ── Flyouts ──────────────────────────────────────────────────────────────

    /// <summary>A name box, a note line and a button, shared by Save theme and Rename.</summary>
    private (Flyout Flyout, TextBox Box, TextBlock Note, Button Ok) MakeNameFlyout(string intro, string initial, string okText)
    {
        var panel = new StackPanel { Spacing = 8, Width = 320 };
        panel.Children.Add(new TextBlock { Text = intro, TextWrapping = TextWrapping.Wrap, FontSize = 12 });
        var box = new TextBox { Text = initial, MaxLength = SavedThemes.MaxNameLength, PlaceholderText = L("Theme name") };
        panel.Children.Add(box);
        var note = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Visibility = Visibility.Collapsed };
        panel.Children.Add(note);
        var ok = new Button { Content = okText, Style = FindStyle("SettingsPrimaryButtonStyle") };
        panel.Children.Add(ok);
        var flyout = new Flyout { Content = panel };
        flyout.Opened += (_, _) => { box.Focus(FocusState.Programmatic); box.SelectAll(); };
        return (flyout, box, note, ok);
    }

    private static void ShowNote(TextBlock note, string text, bool error)
    {
        note.Text = text;
        note.Foreground = UIFactory.Brush(error ? ResourceKeys.AccentRedBrush : ResourceKeys.AccentAmberBrush);
        note.Visibility = Visibility.Visible;
    }

    /// <summary>Runs <paramref name="action"/> from the button and from Enter in the box, logging UI failures.</summary>
    private static void WireNameFlyout(TextBox box, Button ok, string logName, Action action)
    {
        void Run()
        {
            try { action(); }
            catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or ArgumentException)
            {
                CrashReporter.Log($"[SettingsHandler.{logName}] {ex.Message}");
            }
        }
        ok.Click += (_, _) => Run();
        box.KeyDown += (_, e) =>
        {
            if (e.Key != Windows.System.VirtualKey.Enter) return;
            e.Handled = true;
            Run();
        };
    }

    private void ShowSaveThemeFlyout(Button anchor)
    {
        var list = SavedThemeList;
        var current = ViewModel.Settings.CustomThemeColors;
        int shown = FindShownSavedTheme(_pendingCustom?.ToCustomString() ?? current);
        string initial = shown >= 0 ? list[shown].Name : SavedThemes.UniqueName(list, L("My theme"));
        var (flyout, box, note, ok) = MakeNameFlyout(L("Save your custom colours under a name. You can pick it from the Theme list later."), initial, L("Save"));

        void UpdateNote()
        {
            if (SavedThemes.Find(list, SavedThemes.CleanName(box.Text)) is { } existing)
                ShowNote(note, L("Replaces the colours saved as \"{0}\".", existing.Name), error: false);
            else
                note.Visibility = Visibility.Collapsed;
        }
        box.TextChanged += (_, _) => UpdateNote();
        UpdateNote();

        WireNameFlyout(box, ok, "SaveTheme", () =>
        {
            var name = SavedThemes.CleanName(box.Text);
            if (name.Length == 0) { ShowNote(note, L("Type a name for the theme."), error: true); return; }
            SaveCustomNow(); // a picker drag still waiting to be saved
            var saved = SavedThemes.AddOrReplace(list, name, CurrentCustom());
            _shownSavedTheme = saved.Name;
            SavedThemesChanged();
            CrashReporter.Log($"[SettingsHandler.SaveTheme] Saved '{saved.Name}' {saved.Colors}");
            flyout.Hide();
        });
        flyout.ShowAt(anchor);
    }

    private void ShowRenameThemeFlyout(Button anchor, SavedTheme theme)
    {
        var (flyout, box, note, ok) = MakeNameFlyout(L("New name for \"{0}\".", theme.Name), theme.Name, L("Rename"));
        box.TextChanged += (_, _) => note.Visibility = Visibility.Collapsed;
        WireNameFlyout(box, ok, "RenameTheme", () =>
        {
            var old = theme.Name;
            var name = SavedThemes.CleanName(box.Text);
            if (name.Length == 0) { ShowNote(note, L("Type a name for the theme."), error: true); return; }
            if (!SavedThemes.TryRename(SavedThemeList, theme, name))
            {
                ShowNote(note, L("You already have a saved theme called \"{0}\".", name), error: true);
                return;
            }
            if (string.Equals(_shownSavedTheme, old, StringComparison.OrdinalIgnoreCase)) _shownSavedTheme = theme.Name;
            SavedThemesChanged();
            CrashReporter.Log($"[SettingsHandler.RenameTheme] '{old}' -> '{theme.Name}'");
            flyout.Hide();
        });
        flyout.ShowAt(anchor);
    }

    private void ShowDeleteThemeFlyout(Button anchor, SavedTheme theme)
    {
        var panel = new StackPanel { Spacing = 8, Width = 320 };
        panel.Children.Add(new TextBlock
        {
            Text = L("Delete the saved theme \"{0}\"? The colours RHI shows now stay as they are.", theme.Name),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
        });
        var del = new Button { Content = L("Delete"), Style = FindStyle("SettingsPrimaryButtonStyle") };
        panel.Children.Add(del);
        var flyout = new Flyout { Content = panel };
        del.Click += (_, _) =>
        {
            try
            {
                SavedThemeList.Remove(theme);
                if (string.Equals(_shownSavedTheme, theme.Name, StringComparison.OrdinalIgnoreCase)) _shownSavedTheme = null;
                SavedThemesChanged();
                CrashReporter.Log($"[SettingsHandler.DeleteTheme] Deleted '{theme.Name}'");
                flyout.Hide();
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or ArgumentException)
            {
                CrashReporter.Log($"[SettingsHandler.DeleteTheme] {ex.Message}");
            }
        };
        flyout.ShowAt(anchor);
    }
}
