// SettingsHandler.Language.cs -- the Language row at the top of Settings › General › "Language and appearance"
// (docs/localization-plan.md; its own card at the top of General if the Appearance card couldn't be made).
// Built in C# (XAML constraint) the first time Settings opens, and only when there's a language besides English
// (or the dev pseudo-language with unlock.txt). Picking a language saves it; it applies after a restart, offered
// here with a "Restart now" button (MainWindow.RestartRhi reopens on Settings › General).

using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public partial class SettingsHandler
{
    private ComboBox? _languageCombo;
    private StackPanel? _languageRestartPanel;
    private bool _languageCardDone;
    private Task _languageFetch = Task.CompletedTask; // newest text of the picked language

    private void EnsureLanguageCard()
    {
        if (_languageCardDone) return;
        _languageCardDone = true;
        try
        {
            var languages = Available();
            if (languages.Count < 2) return; // English only: nothing to choose yet

            StackPanel? section = null;
            foreach (var child in _window.SettingsCardsPanel.Children)
                if (child is StackPanel sp && sp.Tag is string t && t == "Section:General") { section = sp; break; }
            if (section == null)
            {
                CrashReporter.Log("[SettingsHandler.EnsureLanguageCard] General section not found — card not added");
                return;
            }

            // In the Appearance card's left column (above Colours) when it's there, else a card of its own
            var inAppearance = _appearanceColours;
            var card = new Border { Style = FindStyle("SettingsCardStyle") };
            var body = new StackPanel { Spacing = inAppearance != null ? 9 : 10 };
            var languageNote = L("The language of RHI's own text. Game and mod names, the FAQ and notes from RHI's online data stay in English.");
            if (inAppearance == null)
            {
                card.Child = body;
                var head = new StackPanel { Spacing = 3 };
                head.Children.Add(new TextBlock { Text = L("Language"), Style = FindStyle("SettingsCardTitleStyle") });
                head.Children.Add(new TextBlock
                {
                    Text = languageNote,
                    Style = FindStyle("SettingsCardDescStyle"),
                    TextWrapping = TextWrapping.Wrap,
                });
                body.Children.Add(head);
            }
            else
                body.Children.Add(new TextBlock { Text = L("Language"), Style = FindStyle("SettingsHeadStyle") });

            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = 210 });
            row.Children.Add(new TextBlock { Text = L("Language"), Style = FindStyle("SettingsLabelStyle"), VerticalAlignment = VerticalAlignment.Center });
            var combo = new ComboBox { Style = FindStyle("SettingsComboStyle") };
            foreach (var lang in languages)
                combo.Items.Add(new ComboBoxItem { Content = LanguageLabel(lang), Tag = lang.Code });
            combo.SelectedIndex = Math.Max(0, languages.ToList().FindIndex(l => l.Code.Equals(Current, StringComparison.OrdinalIgnoreCase)));
            ToolTipService.SetToolTip(combo, languageNote + "\n\n"
                + L("Partly translated languages show the rest in English. Translations are made by RHI's users: see docs/translating.md on RHI's GitHub to help."));
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(combo, L("Language"));
            combo.SelectionChanged += (_, _) =>
            {
                if (combo.SelectedItem is not ComboBoxItem { Tag: string code }) return;
                if (!code.Equals(ViewModel.Settings.UiLanguage, StringComparison.OrdinalIgnoreCase))
                {
                    ViewModel.Settings.UiLanguage = code;
                    ViewModel.SaveSettingsPublic();
                    CrashReporter.Log($"[SettingsHandler.Language] Language set to '{code}' (restart to apply)");
                    _languageFetch = LanguageUpdateService.FetchPickedAsync(App.Services.GetRequiredService<HttpClient>(), code, ViewModel.Manifest?.Languages);
                }
                if (_languageRestartPanel != null)
                    _languageRestartPanel.Visibility = code.Equals(Current, StringComparison.OrdinalIgnoreCase) ? Visibility.Collapsed : Visibility.Visible;
            };
            Grid.SetColumn(combo, 1);
            row.Children.Add(combo);
            body.Children.Add(row);
            _languageCombo = combo;

            // Shown after a change: the new language needs a restart
            _languageRestartPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Visibility = Visibility.Collapsed };
            if (inAppearance != null) _languageRestartPanel.Orientation = Orientation.Vertical; // half-width column
            _languageRestartPanel.Children.Add(new TextBlock
            {
                Text = L("RHI shows the new language after a restart."),
                Style = FindStyle("SettingsNoteStyle"),
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
            });
            var restart = new Button { Content = L("Restart now"), Style = FindStyle("SettingsPrimaryButtonStyle") };
            if (Application.Current.Resources.TryGetValue("SettingsButtonBlueBrush", out var v) && v is Brush blue)
            {
                restart.Foreground = blue;
                restart.Resources["ButtonForegroundPointerOver"] = blue;
                restart.Resources["ButtonForegroundPressed"] = blue;
            }
            restart.Click += async (_, _) =>
            {
                try
                {
                    restart.IsEnabled = false;
                    await Task.WhenAny(_languageFetch, Task.Delay(TimeSpan.FromSeconds(5)));
                    if (!_window.RestartRhi(openSettings: true))
                        _window.ShowStatusBarMessage(L("RHI couldn't restart by itself. Close and open it to use the new language."), TimeSpan.FromSeconds(10));
                }
                catch (Exception ex) { CrashReporter.Log($"[SettingsHandler.Language.Restart] {ex.GetType().Name}: {ex.Message}"); }
                finally { restart.IsEnabled = true; }
            };
            _languageRestartPanel.Children.Add(restart);
            body.Children.Add(_languageRestartPanel);

            if (inAppearance != null)
            {
                inAppearance.Children.Insert(0, body);
                body.Margin = new Thickness(0, 0, 0, 6);
                if (_appearanceTitle != null) _appearanceTitle.Text = L("Language and appearance");
                if (_appearanceDesc != null)
                    _appearanceDesc.Text = L("RHI's language, colours and sizes. Pick a theme, or Custom to choose your own colours. Colours and sizes change straight away.");
                return;
            }

            // First card of the section, under its heading
            int at = 0;
            while (at < section.Children.Count && section.Children[at] is not Border) at++;
            section.Children.Insert(at, card);
        }
        catch (Exception ex)
        {
            _languageCombo = null;
            CrashReporter.Log($"[SettingsHandler.EnsureLanguageCard] Failed — {ex.Message}");
        }
    }

    /// <summary>"Français (64%)"; English and complete languages without the %.</summary>
    internal static string LanguageLabel(LanguageInfo lang) =>
        lang.Percent is >= 0 and < 100 ? $"{lang.Name} ({lang.Percent}%)" : lang.Name;
}
