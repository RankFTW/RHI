// DetailLayoutHost.Cards.cs -- Spotlight's always-visible cards: things that otherwise open in the slide-out panel,
// kept on show in a rounded card. They start in a column on the page's right, and the user can put them anywhere
// (DetailLayoutHost.PageLayout.cs).
// A new card: its key in CardKeys and SpotlightPageLayout.Keys, when it can be shown in CardAvailable, its content in BuildCardContent, and
// its own refresh. Its title comes from PanelTitleFor and its size from SectionScales.Card(key).

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

internal sealed partial class DetailLayoutHost
{
    /// <summary>Every card there is, in the order they're shown.</summary>
    internal static readonly string[] CardKeys = { TimeToBeatKey, ActivityKey, ScreenshotsKey, ClipsKey, NewsKey, NotesKey, ChangesKey, AboutKey, AchievementsKey, ConsoleKey };

    private readonly Dictionary<string, (Border Root, ScaleBox Box)> _spotCards = new(StringComparer.Ordinal);
    private bool _blocksHadGame;

    /// <summary>The list that scrolls in the card <paramref name="focused"/> is in (controller), if there is one.</summary>
    internal ScrollViewer? CardScroller(DependencyObject focused)
    {
        for (DependencyObject? d = focused; d != null; d = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(d))
            if (CardKeyOf(d) is { } key)
                return (key == ScreenshotsKey ? _shotCardScroll : key == AchievementsKey ? _achCardScroll : key == ConsoleKey ? _consoleCardLines?.Scroll : _cardScrolls.GetValueOrDefault(key))
                    is { ScrollableHeight: > 0 } own ? own : null;
        return null;
    }

    internal static string CardTitle(string key) => PanelTitleFor(key);

    /// <summary>The user keeps this card on show (it may still be hidden: no game, not Spotlight, turned off in Settings).</summary>
    internal bool HasCard(string key) =>
        SpotlightCardsLayout.Parse(_window.ViewModel.Settings.SpotlightCards).Contains(key, StringComparer.OrdinalIgnoreCase);

    internal bool CardAvailable(string key) => key switch
    {
        AchievementsKey => _window.ViewModel.Settings.SteamAchievements || _window.ViewModel.Settings.XboxAchievements,
        _ => CardKeys.Contains(key),
    };

    private bool CardShown(string key) =>
        IsSpotlight && _window.ViewModel.SelectedGame != null && CardAvailable(key) && HasCard(key);

    /// <summary>The card an element is the frame of, if any.</summary>
    internal string? CardKeyOf(DependencyObject element)
    {
        if (element is BlockCover cover) return _spotCards.ContainsKey(cover.Key) ? cover.Key : null;
        foreach (var (key, card) in _spotCards)
            if (ReferenceEquals(card.Root, element)) return key;
        return null;
    }

    /// <summary>Puts a card on show, or back where it came from (the list's cog, the banner, the card's own button).</summary>
    internal void SetCard(string key, bool on)
    {
        if (on == HasCard(key)) return;
        try
        {
            var settings = _window.ViewModel.Settings;
            var shown = SpotlightCardsLayout.Parse(settings.SpotlightCards);
            if (on) shown.Add(key);
            else shown.RemoveAll(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
            settings.SpotlightCards = string.Join(",", shown);
            _window.ViewModel.SaveSettingsPublic();
            CrashReporter.Log($"[DetailLayoutHost.SetCard] {key}: {(on ? "shown" : "hidden")}");
            if (on && IsInPanel(key)) ClosePanel();
            RefreshCards();
            if (key == AchievementsKey) ShowLoadedAchievements();
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DetailLayoutHost.SetCard] {key}: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>Shows the cards that should be on show now and places them (game, layout or settings changed).</summary>
    private void RefreshCards()
    {
        ShowWantedCards();
        RefreshTimeToBeatCard();
        RefreshActivityCard();
        RefreshScreenshotsCard();
        RefreshClipsCard();
        RefreshNewsCard();
        RefreshNotesCard();
        RefreshChangesCard();
        RefreshAboutCard();
        RefreshConsoleCard();
    }

    private void ShowWantedCards()
    {
        var wanted = CardKeys.Where(CardShown).ToList();
        bool game = _window.ViewModel.SelectedGame != null, gameChanged = game != _blocksHadGame;
        _blocksHadGame = game;
        if (wanted.Count == _spotCards.Count && wanted.All(_spotCards.ContainsKey))
        {
            if (gameChanged) _window.UpdateDetailPanelWidth(); // the page's width depends on it
            return;
        }
        foreach (var key in _spotCards.Keys.Where(k => !wanted.Contains(k)).ToList())
        {
            _spotCards.Remove(key);
            DropCardContent(key);
        }
        foreach (var key in wanted)
            if (!_spotCards.ContainsKey(key)) _spotCards[key] = MakeCardFrame(key);
        _window.UpdateDetailPanelWidth(); // calls ArrangeBlocks
    }

    private (Border, ScaleBox) MakeCardFrame(string key)
    {
        var box = new ScaleBox { Child = BuildCardContent(key) };
        return (new Border
        {
            CornerRadius = new CornerRadius(16), // as the banner
            BorderBrush = TabsTheme.B(TabsTheme.CardBorder),
            BorderThickness = new Thickness(1),
            Background = TabsTheme.B(TabsTheme.PanelBg),
            Child = box,
        }, box);
    }

    private UIElement? BuildCardContent(string key) => key switch
    {
        AchievementsKey => BuildAchievementsCard(),
        TimeToBeatKey => BuildTimeToBeatCard(),
        ActivityKey => BuildActivityCard(),
        ScreenshotsKey => BuildScreenshotsCard(),
        ClipsKey => BuildClipsCard(),
        NewsKey => BuildNewsCard(),
        NotesKey => BuildNotesCard(),
        ChangesKey => BuildChangesCard(),
        AboutKey => BuildAboutCard(),
        ConsoleKey => BuildConsoleCard(),
        _ => null,
    };

    private void DropCardContent(string key)
    {
        _cardScrolls.Remove(key);
        switch (key)
        {
            case AchievementsKey: DropAchievementsCard(); break;
            case TimeToBeatKey: DropTimeToBeatCard(); break;
            case ActivityKey: DropActivityCard(); break;
            case ScreenshotsKey: DropScreenshotsCard(); break;
            case ClipsKey: DropClipsCard(); break;
            case NewsKey: DropNewsCard(); break;
            case NotesKey: DropNotesCard(); break;
            case ChangesKey: DropChangesCard(); break;
            case AboutKey: DropAboutCard(); break;
            case ConsoleKey: DropConsoleCard(); break;
        }
    }

    /// <summary>A card's title, what goes beside it (<paramref name="note"/>), at the right (<paramref name="action"/>), and its hide button.</summary>
    private Grid MakeCardHead(string key, FrameworkElement? note = null, FrameworkElement? action = null)
    {
        var head = new Grid { Margin = new Thickness(20, 16, 14, 12), ColumnSpacing = 10 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var hide = TabsTheme.MakeIconButton(TabsTheme.GlyphClose, TabsTheme.IconButton, 10);
        hide.Width = hide.Height = hide.MinHeight = 28;
        var tip = L("Hide this card. The cog by the game counts brings it back.");
        ToolTipService.SetToolTip(hide, tip);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(hide, tip);
        hide.Click += (s, e) =>
        {
            bool keyboard = hide.FocusState == FocusState.Keyboard;
            SetCard(key, false);
            if (keyboard) _hLaunchBtn?.Focus(FocusState.Keyboard);
        };
        FrameworkElement?[] parts = { CardHeading(CardTitle(key)), note, action, hide };
        for (int i = 0; i < parts.Length; i++)
        {
            if (parts[i] is not { } part) continue;
            Grid.SetColumn(part, i);
            head.Children.Add(part);
        }
        return head;
    }

    private void ApplyCardScales()
    {
        // A card has a size of its own, inside a page that's already drawn at the page's size
        foreach (var (key, card) in _spotCards)
            card.Box.Factor = _window.ViewModel.Settings.SectionScales.Factor(SectionScales.Card(key)) / _window.PageScale;
    }

    /// <summary>The slide-out panel's and the cards' own sizes (MainWindow.ApplySectionScales).</summary>
    internal void ApplyPartScales()
    {
        if (_panelScaleBox != null)
        {
            _panelScaleBox.Factor = PanelScale;
            ApplyPanelWidth(_panelOverlay?.ActualWidth ?? 0);
        }
        ApplyCardScales();
    }
}
