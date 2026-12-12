// DetailLayoutHost.Cards.cs -- Spotlight's always-visible cards: things that otherwise open in the slide-out panel,
// kept on show in a rounded card beside the game page (on the side the page isn't aligned to), or under the Tune
// tiles when the window is too narrow. The sums are in Services/SpotlightCardsLayout.cs.
// A new card: its key in CardKeys, when it can be shown in CardAvailable, its content in BuildCardContent, and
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
    internal static readonly string[] CardKeys = { TimeToBeatKey, ScreenshotsKey, AchievementsKey };

    private const double CardTop = 24, CardBottom = 24; // the page's own padding, so the card lines up with the banner
    private const double CardUnderMaxHeight = 560;

    private Grid? _cardsHost;                  // the cards' column: cards, then its two width grips
    private Grid? _cardsGrid;
    private ResizeGrip? _cardsGripLeft, _cardsGripRight;
    private readonly Dictionary<string, (Border Root, ScaleBox Box)> _spotCards = new(StringComparer.Ordinal);
    private bool _cardsUnder, _cardsDragging;
    private SpotlightCardsLayout.Placement _cardsPlace;

    /// <summary>Cards are shown in a column beside the page (not under its tiles).</summary>
    internal bool CardsBeside => _cardsPlace.Beside;
    internal bool CardsLeft => _cardsPlace.CardsLeft;
    internal FrameworkElement? CardsHost => _cardsHost;
    /// <summary>The scrolling part of the card <paramref name="focused"/> is in (controller), else of one that has any.</summary>
    internal ScrollViewer? CardsScroller(DependencyObject focused)
    {
        for (DependencyObject? d = focused; d != null; d = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(d))
            if (CardKeyOf(d) is { } key)
                return key == ScreenshotsKey ? _shotCardScroll : key == AchievementsKey ? _achCardScroll : _achCardScroll ?? _shotCardScroll;
        return _achCardScroll ?? _shotCardScroll;
    }

    internal static string CardTitle(string key) => PanelTitleFor(key);

    /// <summary>The user keeps this card on show (it may still be hidden: no game, not Spotlight, turned off in Settings).</summary>
    internal bool HasCard(string key) =>
        SpotlightCardsLayout.Parse(_window.ViewModel.Settings.SpotlightCards).Contains(key, StringComparer.OrdinalIgnoreCase);

    internal bool CardAvailable(string key) => key switch
    {
        TimeToBeatKey or ScreenshotsKey => true,
        AchievementsKey => _window.ViewModel.Settings.SteamAchievements || _window.ViewModel.Settings.XboxAchievements,
        _ => false,
    };

    private bool CardShown(string key) =>
        IsSpotlight && _window.ViewModel.SelectedGame != null && CardAvailable(key) && HasCard(key);

    /// <summary>The card an element is the frame of, if any.</summary>
    internal string? CardKeyOf(DependencyObject element)
    {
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
        RefreshScreenshotsCard();
    }

    private void ShowWantedCards()
    {
        var wanted = CardKeys.Where(CardShown).ToList();
        if (wanted.Count == 0 && _cardsHost == null) return;
        EnsureCardsHost();
        if (wanted.Count == _spotCards.Count && wanted.All(_spotCards.ContainsKey)) return;
        foreach (var key in _spotCards.Keys.Where(k => !wanted.Contains(k)).ToList())
        {
            _spotCards.Remove(key);
            DropCardContent(key);
        }
        foreach (var key in wanted)
            if (!_spotCards.ContainsKey(key)) _spotCards[key] = MakeCardFrame(key);
        // One row per card, each only as tall as it needs; the one that scrolls gets what the others leave
        var scrolling = wanted.Contains(AchievementsKey) ? AchievementsKey : ScreenshotsKey;
        _shotCardGame = null; // how many it shows depends on the achievements card
        _cardsGrid!.Children.Clear();
        _cardsGrid.RowDefinitions.Clear();
        foreach (var key in wanted)
        {
            _cardsGrid.RowDefinitions.Add(new RowDefinition { Height = key == scrolling ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            Grid.SetRow(_spotCards[key].Root, _cardsGrid.RowDefinitions.Count - 1);
            _cardsGrid.Children.Add(_spotCards[key].Root);
        }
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
            VerticalAlignment = VerticalAlignment.Top,
            Child = box,
        }, box);
    }

    private UIElement? BuildCardContent(string key) => key switch
    {
        AchievementsKey => BuildAchievementsCard(),
        TimeToBeatKey => BuildTimeToBeatCard(),
        ScreenshotsKey => BuildScreenshotsCard(),
        _ => null,
    };

    private void DropCardContent(string key)
    {
        if (key == AchievementsKey) DropAchievementsCard();
        else if (key == TimeToBeatKey) DropTimeToBeatCard();
        else if (key == ScreenshotsKey) DropScreenshotsCard();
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
        _cardsGrid = new Grid { RowSpacing = 16 };
        _cardsHost = new Grid { HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed };
        _cardsHost.Children.Add(_cardsGrid);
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
            most = facesPage ? SpotlightCardsLayout.MaxWidth : startWidth + _cardsPlace.Spare;
            // Centred, half of what the column gains goes to each side: twice as much keeps the edge under the pointer
            speed = !facesPage && settings.SpotlightPageAlign == SpotlightPageAlign.Center ? 2 : 1;
        };
        grip.DragDelta += dx =>
        {
            double width = startWidth + (left ? -dx : dx) * speed;
            settings.SpotlightCardsWidth = Math.Round(Math.Clamp(width, SpotlightCardsLayout.MinWidth,
                Math.Max(SpotlightCardsLayout.MinWidth, Math.Min(most, SpotlightCardsLayout.MaxWidth))));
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

    /// <summary>Gives the page and the cards their places (MainWindow.UpdateDetailPanelWidth, before it sizes the page).</summary>
    internal void ArrangeCards()
    {
        var column = _window.ContentColumn;
        var page = _window.DetailScrollViewer;
        if (_cardsHost == null || column == null) return;
        bool any = _spotCards.Count > 0;
        double available = column.ActualWidth, scale = _window.PageScale;
        if (any && available <= 0) return;
        var settings = _window.ViewModel.Settings;
        _cardsPlace = any
            ? SpotlightCardsLayout.Arrange(available, 1600 * scale, settings.SpotlightCardsWidth, settings.SpotlightPageAlign,
                SpotlightListLayout.MinPageWidth)
            : default;

        PlaceCardsHost(any && !_cardsPlace.Beside, column);
        _cardsHost.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        if (!_cardsPlace.Beside)
        {
            page.Margin = default;
            _cardsHost.Margin = default;
            _cardsHost.Width = double.NaN;
            _cardsHost.HorizontalAlignment = HorizontalAlignment.Stretch;
            _cardsGripLeft!.Visibility = _cardsGripRight!.Visibility = Visibility.Collapsed;
        }
        else
        {
            // The page's scroll area reaches the window's edge on its free side, so the wheel works there too
            page.Margin = CardsLeft
                ? new Thickness(_cardsPlace.PageX, 0, 0, 0)
                : new Thickness(0, 0, Math.Max(0, available - _cardsPlace.CardsX), 0);
            _cardsHost.Margin = new Thickness(_cardsPlace.CardsX, CardTop * scale, 0, CardBottom);
            _cardsHost.Width = _cardsPlace.CardsWidth;
            _cardsHost.HorizontalAlignment = HorizontalAlignment.Left;
            if (!_cardsDragging) // hiding a grip would end its drag
            {
                bool outer = _cardsPlace.PageWidth >= 1600 * scale - 1, inner = _cardsPlace.Spare < 1;
                _cardsGripLeft!.Visibility = (CardsLeft ? outer : inner) ? Visibility.Visible : Visibility.Collapsed;
                _cardsGripRight!.Visibility = (CardsLeft ? inner : outer) ? Visibility.Visible : Visibility.Collapsed;
            }
        }
        ApplyCardScales();
    }

    /// <summary>Beside the page, or the last thing in the page under the Tune tiles.</summary>
    private void PlaceCardsHost(bool under, Grid column)
    {
        if (under == _cardsUnder || _cardsHost == null || _spotBody == null) return;
        _cardsUnder = under;
        if (under)
        {
            column.Children.Remove(_cardsHost);
            _spotBody.Children.Add(_cardsHost);
        }
        else
        {
            _spotBody.Children.Remove(_cardsHost);
            column.Children.Add(_cardsHost);
        }
    }

    private void ApplyCardScales()
    {
        // Under the tiles a card is inside the page, which is already drawn at the page's size
        double outer = _cardsUnder ? _window.PageScale : 1;
        foreach (var (key, card) in _spotCards)
        {
            card.Box.Factor = _window.ViewModel.Settings.SectionScales.Factor(SectionScales.Card(key)) / outer;
            card.Root.MaxHeight = _cardsUnder ? CardUnderMaxHeight : double.PositiveInfinity;
        }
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
