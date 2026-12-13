// DetailLayoutHost.Cards.cs -- Spotlight's always-visible cards: things that otherwise open in the slide-out panel,
// kept on show in a rounded card. They start in a column beside the game page (on the side the page isn't aligned
// to; the sums are in Services/SpotlightCardsLayout.cs), and the user can move them onto the page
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
    internal static readonly string[] CardKeys = { TimeToBeatKey, ActivityKey, ScreenshotsKey, NewsKey, NotesKey, ChangesKey, AboutKey, AchievementsKey };

    private const double CardTop = 24, CardBottom = 24; // the page's own padding, so the card lines up with the banner

    private Grid? _cardsHost;                  // the column beside the page: its sections, then its two width grips
    private ScrollViewer? _sideScroll;
    private ResizeGrip? _cardsGripLeft, _cardsGripRight;
    private readonly Dictionary<string, (Border Root, ScaleBox Box)> _spotCards = new(StringComparer.Ordinal);
    private bool _cardsDragging, _blocksHadGame;
    private SpotlightCardsLayout.Placement _cardsPlace;

    /// <summary>There's a column beside the page (it has sections, and the window is wide enough).</summary>
    internal bool CardsBeside => _cardsPlace.Beside;
    internal bool CardsLeft => _cardsPlace.CardsLeft;
    internal FrameworkElement? CardsHost => _cardsHost;
    /// <summary>The scrolling part of the card <paramref name="focused"/> is in (controller), else of one that has any.</summary>
    internal ScrollViewer? CardsScroller(DependencyObject focused)
    {
        for (DependencyObject? d = focused; d != null; d = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(d))
            if (CardKeyOf(d) is { } key)
                return (key == ScreenshotsKey ? _shotCardScroll : key == AchievementsKey ? _achCardScroll : _cardScrolls.GetValueOrDefault(key))
                    is { ScrollableHeight: > 0 } own ? own : _sideScroll;
        return _sideScroll;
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
        RefreshNewsCard();
        RefreshNotesCard();
        RefreshChangesCard();
        RefreshAboutCard();
    }

    private void ShowWantedCards()
    {
        var wanted = CardKeys.Where(CardShown).ToList();
        bool game = _window.ViewModel.SelectedGame != null, gameChanged = game != _blocksHadGame;
        _blocksHadGame = game;
        if (wanted.Count == _spotCards.Count && wanted.All(_spotCards.ContainsKey))
        {
            if (gameChanged) _window.UpdateDetailPanelWidth(); // the column beside the page is only there with a game
            return;
        }
        foreach (var key in _spotCards.Keys.Where(k => !wanted.Contains(k)).ToList())
        {
            _spotCards.Remove(key);
            DropCardContent(key);
        }
        foreach (var key in wanted)
            if (!_spotCards.ContainsKey(key)) _spotCards[key] = MakeCardFrame(key);
        _window.UpdateDetailPanelWidth(); // calls ArrangeCards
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
        NewsKey => BuildNewsCard(),
        NotesKey => BuildNotesCard(),
        ChangesKey => BuildChangesCard(),
        AboutKey => BuildAboutCard(),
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
            case NewsKey: DropNewsCard(); break;
            case NotesKey: DropNotesCard(); break;
            case ChangesKey: DropChangesCard(); break;
            case AboutKey: DropAboutCard(); break;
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

    private void EnsureCardsHost()
    {
        if (_cardsHost != null) return;
        _sidePanel = new BlockPanel { RowGap = 16, ColumnGap = SpotlightPageLayout.SideGap };
        _sideScroll = new ScrollViewer
        {
            Content = _sidePanel,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            IsTabStop = false,
        };
        _cardsHost = new Grid { HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed };
        _cardsHost.SizeChanged += (s, e) => _sidePanel.Viewport = e.NewSize.Height;
        _cardsHost.Children.Add(_sideScroll);
        _cardsGripLeft = MakeCardsGrip(left: true);
        _cardsGripRight = MakeCardsGrip(left: false);
        _cardsHost.Children.Add(_cardsGripLeft);
        _cardsHost.Children.Add(_cardsGripRight);
        _window.ContentColumn?.Children.Add(_cardsHost);
    }

    /// <summary>
    /// Drag an edge of the cards' column to set its width (saved); double-click = automatic. The edge facing the
    /// page takes room from the page, the other one uses the free space beside the two.
    /// </summary>
    private ResizeGrip MakeCardsGrip(bool left)
    {
        var settings = _window.ViewModel.Settings;
        var grip = new ResizeGrip(8, horizontal: true)
        {
            HorizontalAlignment = left ? HorizontalAlignment.Left : HorizontalAlignment.Right,
            Reference = () => _window.LayoutRoot,
        };
        ToolTipService.SetToolTip(grip, L("Drag to change the width of the cards. Double-click to reset."));
        double startWidth = 0, most = 0, speed = 1;
        grip.DragStarted += () =>
        {
            _cardsDragging = true;
            startWidth = _cardsPlace.CardsWidth;
            bool facesPage = left != CardsLeft;
            most = facesPage ? SpotlightCardsLayout.MaxWidth * SideColumnsShown : startWidth + _cardsPlace.Spare;
            // Centred, half of what the column gains goes to each side: twice as much keeps the edge under the pointer
            speed = !facesPage && settings.SpotlightPageAlign == SpotlightPageAlign.Center ? 2 : 1;
        };
        grip.DragDelta += dx =>
        {
            double width = startWidth + (left ? -dx : dx) * speed;
            SetSideWidth(Math.Min(width, most));
            _window.UpdateDetailPanelWidth();
        };
        grip.DragCompleted += () =>
        {
            _cardsDragging = false;
            _window.ViewModel.SaveSettingsPublic();
            CrashReporter.Log($"[DetailLayoutHost.Cards] Width set to {settings.SpotlightCardsWidth:0}");
            _window.UpdateDetailPanelWidth();
        };
        grip.Reset += () =>
        {
            settings.SpotlightCardsWidth = 0;
            _window.ViewModel.SaveSettingsPublic();
            CrashReporter.Log("[DetailLayoutHost.Cards] Width back to automatic");
            _window.UpdateDetailPanelWidth();
        };
        return grip;
    }

    /// <summary>How wide the shown columns beside the page are together, kept in the settings (not written to disk yet).</summary>
    private void SetSideWidth(double width)
    {
        // Never so narrow that its columns end up under each other
        int columns = SideColumnsShown;
        double least = columns > 1 ? columns * SpotlightBlockMath.MinColumnWidth("") + (columns - 1) * SpotlightPageLayout.SideGap : SpotlightCardsLayout.MinWidth;
        _window.ViewModel.Settings.SpotlightCardsWidth =
            PageLayout.SavedSideWidth(Math.Clamp(width, least, SpotlightCardsLayout.MaxWidth * Math.Max(1, columns)), BlockShown);
    }

    /// <summary>
    /// Gives the page and the column beside it their places, and every section its own in them
    /// (MainWindow.UpdateDetailPanelWidth, before it sizes the page).
    /// </summary>
    internal void ArrangeCards()
    {
        var column = _window.ContentColumn;
        var page = _window.DetailScrollViewer;
        if (column == null) return;
        bool any = SideWanted;
        if (any) EnsureCardsHost();
        double available = column.ActualWidth, scale = _window.PageScale;
        if (any && available <= 0) return;
        var settings = _window.ViewModel.Settings;
        _cardsPlace = any
            ? SpotlightCardsLayout.Arrange(available, PageMax * scale, PageLayout.ShownSideWidth(settings.SpotlightCardsWidth, BlockShown),
                settings.SpotlightPageAlign, SpotlightListLayout.MinPageWidth, SideColumnsShown)
            : default;
        if (_cardsHost != null)
        {
            _cardsHost.Visibility = _cardsPlace.Beside ? Visibility.Visible : Visibility.Collapsed;
            if (!_cardsPlace.Beside) page.Margin = default;
            else
            {
                // The page's scroll area reaches the window's edge on its free side, so the wheel works there too
                page.Margin = CardsLeft
                    ? new Thickness(_cardsPlace.PageX, 0, 0, 0)
                    : new Thickness(0, 0, Math.Max(0, available - _cardsPlace.CardsX), 0);
                _cardsHost.Margin = new Thickness(_cardsPlace.CardsX, CardTop * scale, 0, CardBottom + EditBarRoom);
                _cardsHost.Width = _cardsPlace.CardsWidth;
                if (!_cardsDragging) // hiding a grip would end its drag
                {
                    bool outer = _cardsPlace.PageWidth >= PageMax * scale - 1, inner = _cardsPlace.Spare < 1;
                    _cardsGripLeft!.Visibility = (CardsLeft ? outer : inner) ? Visibility.Visible : Visibility.Collapsed;
                    _cardsGripRight!.Visibility = (CardsLeft ? inner : outer) ? Visibility.Visible : Visibility.Collapsed;
                }
            }
        }
        ArrangeBlocks(_cardsPlace.Beside);
    }

    private void ApplyCardScales()
    {
        // On the page a card is inside something already drawn at the page's size; beside it the tiles need that size
        double page = _window.PageScale;
        foreach (var (key, card) in _spotCards)
            card.Box.Factor = _window.ViewModel.Settings.SectionScales.Factor(SectionScales.Card(key)) / (IsOnPage(card.Root) ? page : 1);
        foreach (var tile in _tileBlocks.Values) tile.Factor = IsOnPage(tile) ? 1 : page;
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
