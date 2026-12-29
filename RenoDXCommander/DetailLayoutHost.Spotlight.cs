// DetailLayoutHost.Spotlight.cs -- the Spotlight layout (mockup D, docs/layouts-plan-2.9.0.md step 4).
// Built on the Tabs pieces: the Tabs game header sits in a hero banner over the game's Steam
// artwork, followed by "What's installed" tiles (copied from the hidden Components rows, like the
// Overview cards) and "Tune this game" tiles (the At a glance tiles). A tile opens its section in
// a panel that slides in from the right (or left: Settings.SpotlightPanelLeft): the section's container is moved into the panel while it
// is open and put back when it closes, so the shared section builders keep working unchanged.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using RenoDXCommander.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

internal sealed partial class DetailLayoutHost
{
    // Hero
    private Border? _hero;
    // The artwork is an ImageBrush on a Border, not an Image: an Image that crops (UniformToFill) keeps its
    // left side when the banner is tall, while the brush can be centred (AlignmentX).
    private Border? _heroImage;
    private Border? _heroBottomFade;
    private Border? _heroSideFade;
    private ImageBrush? _heroBrush;
    private Border? _heroContent;
    private string? _heroGame;
    private const double HeroMinHeight = 340;
    // The banner keeps roughly the shape of Steam hero art (3840x1240) as it widens, so wide windows
    // (ultrawide, low interface scaling) don't crop the art to a thin zoomed-in strip.
    private const double HeroArtAspect = 3840.0 / 1240.0;
    private const double HeroMaxHeight = 500;
    // Range for a height set by dragging the banner's bottom edge (it never gets shorter than its text and buttons)
    private const double HeroDragMin = 200, HeroDragMax = 900;
    private Action<double>? _setHeroHeight; // 0 = automatic

    // Page body
    private AutoFitGrid? _statusGrid;
    private Border? _inlineComponentsHost;
    private Button? _inlineCompactBtn;
    private AutoFitGrid? _tuneGrid;
    /// <summary>Second row of Tune tiles: Neural Rendering, Experimental, Management.</summary>
    private AutoFitGrid? _tuneGrid2;

    /// <summary>Tiles in the first Tune row; the rest go in the second.</summary>
    private const int TuneFirstRow = 3;

    /// <summary>Every Tune tile, both rows, in order.</summary>
    private IEnumerable<UIElement> TuneTiles =>
        (_tuneGrid?.Children ?? Enumerable.Empty<UIElement>()).Concat(_tuneGrid2?.Children ?? Enumerable.Empty<UIElement>());
    private readonly List<StatusTile> _statusTiles = new();

    // Slide-in panel
    private Grid? _panelOverlay;
    private Border? _panelSheet;
    private ScaleBox? _panelScaleBox; // the panel's own size (Ctrl + mouse wheel over it)
    private ResizeGrip? _panelGrip;
    private TextBlock? _panelTitle;
    private CheckBox? _panelInlineCheck;
    private Button? _panelPrev, _panelNext; // previous / next section arrows in the panel header
    private StackPanel? _panelHost;
    private ScrollViewer? _panelScroll;
    private string? _panelKey;

    private bool IsInPanel(string key) => string.Equals(_panelKey, key, StringComparison.Ordinal);

    // ── Hero mode ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Spotlight: the header goes into the hero, followed by the page body, and the tab strip is
    /// dropped. Tabs: header and tab strip as before.
    /// </summary>
    private void ApplyHeroMode(bool spotlight, bool refresh = true)
    {
        if (_tabChrome == null || _header == null || _hTitle == null) return;
        if (spotlight)
        {
            EnsureSpotlightParts();
            if (_overview == null) BuildOverview();
        }

        bool inHero = _heroContent != null && ReferenceEquals(_heroContent.Child, _header);
        if (inHero != spotlight)
        {
            _tabChrome.Children.Clear();
            if (_heroContent != null) _heroContent.Child = null;
            if (spotlight)
            {
                _heroContent!.Child = _header;
                _tabChrome.Children.Add(_pagePanel!); // the banner and the rest, where the user put them
            }
            else
            {
                _tabChrome.Children.Add(_header);
                if (_tabStrip != null) _tabChrome.Children.Add(_tabStrip);
            }
            // Mockup D: a bigger, heavier title over the artwork
            _hTitle.FontSize = spotlight ? 44 : 32;
            _hTitle.LineHeight = spotlight ? 48 : 35;
            _hTitle.FontWeight = spotlight ? Microsoft.UI.Text.FontWeights.ExtraBold : Microsoft.UI.Text.FontWeights.Bold;
            if (!spotlight) SetEditing(false);
            _window.UpdateDetailPanelWidth(); // places the sections
        }
        if (spotlight)
        {
            ApplyInlineComponentsMode();
            if (refresh) RefreshSpotlight();
        }
        else
        {
            ApplyInlineComponentsMode();
            RefreshAchievements(); // hides the strip outside Spotlight
        }
    }

    private void EnsureSpotlightParts()
    {
        if (_hero != null) return;

        _heroBrush = new ImageBrush { Stretch = Stretch.UniformToFill, AlignmentX = AlignmentX.Center, AlignmentY = AlignmentY.Top };
        _heroImage = new Border
        {
            Background = _heroBrush,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Opacity = 0,
            OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(250) },
        };
        // Dark fades so the title and buttons stay readable on any artwork
        _heroBottomFade = new Border { Background = Fade(vertical: true, ("#260B0F17", 0), ("#990B0F17", 0.45), ("#F20B0F17", 1)) };
        _heroSideFade = new Border { Background = Fade(vertical: false, ("#B30B0F17", 0), ("#400B0F17", 0.65), ("#000B0F17", 1)) };
        _heroContent = new Border { Padding = new Thickness(28), VerticalAlignment = VerticalAlignment.Bottom };
        // The artwork fills the banner and is cropped to it; it never sets the banner's height
        var layers = new Grid { MinHeight = HeroMinHeight };
        var settings = _window.ViewModel.Settings;
        // Height: the user's (dragged) height, else it follows the width (art shape) between the minimum and
        // HeroMaxHeight. Depends on width only, so no layout loop.
        void ApplyHeight(double width)
        {
            double wanted = settings.SpotlightHeroHeight > 0
                ? Math.Clamp(settings.SpotlightHeroHeight, HeroDragMin, HeroDragMax)
                : Math.Clamp(Math.Round(width / HeroArtAspect), HeroMinHeight, HeroMaxHeight);
            if (Math.Abs(layers.MinHeight - wanted) < 1) return;
            layers.MinHeight = wanted;
        }
        _setHeroHeight = height =>
        {
            settings.SpotlightHeroHeight = height > 0 ? Math.Round(Math.Clamp(height, HeroDragMin, HeroDragMax)) : 0;
            ApplyHeight(layers.ActualWidth);
        };
        layers.SizeChanged += (s, e) =>
        {
            if (e.NewSize.Width == e.PreviousSize.Width) return;
            ApplyHeight(e.NewSize.Width);
        };

        // Drag the bottom edge to set the height (saved); double-click goes back to automatic
        var grip = new Controls.ResizeGrip { VerticalAlignment = VerticalAlignment.Bottom, Reference = () => _window.LayoutRoot };
        ToolTipService.SetToolTip(grip, L("Drag to resize the banner. Double-click to reset."));
        double dragStart = 0;
        grip.DragStarted += () => dragStart = layers.ActualHeight;
        grip.DragDelta += dy =>
        {
            _setHeroHeight(dragStart + dy / _window.PageScale);
        };
        grip.DragCompleted += () =>
        {
            _window.ViewModel.SaveSettingsPublic();
            CrashReporter.Log($"[Spotlight.Hero] Banner height set to {settings.SpotlightHeroHeight:0}");
        };
        grip.Reset += () =>
        {
            _setHeroHeight(0);
            _window.ViewModel.SaveSettingsPublic();
            CrashReporter.Log("[Spotlight.Hero] Banner height back to automatic");
        };

        layers.Children.Add(_heroImage);
        layers.Children.Add(_heroBottomFade);
        layers.Children.Add(_heroSideFade);
        layers.Children.Add(_heroContent);
        layers.Children.Add(grip);
        _hero = new Border
        {
            CornerRadius = new CornerRadius(16),
            BorderBrush = TabsTheme.B(TabsTheme.CardBorder),
            BorderThickness = new Thickness(1),
            Background = TabsTheme.B("#10161F"),
            Child = layers,
        };
        // Right-click: the game menu (with Artwork › Set custom banner)
        _hero.RightTapped += (s, e) =>
        {
            if (_window.ViewModel.SelectedGame is not { } game) return;
            _hero.Tag = game;
            _window.CardMoreMenu_Click(_hero, e);
        };

        // What's installed: one tile per component; each opens the component cards
        _statusGrid = new AutoFitGrid { MinColumnWidth = 200, ColumnSpacing = 10, RowSpacing = 10 };
        var rows = _window.ComponentRows;
        var ul = rows.First(r => r.Key == "Ul");
        var dc = rows.First(r => r.Key == "Dc");
        foreach (var row in rows)
        {
            if (row.Key == "Dc") continue;
            var tile = new StatusTile(this, row.Key == "Ul" ? new[] { ul, dc } : new[] { row });
            _statusTiles.Add(tile);
            _statusGrid.Children.Add(tile.Root);
        }

        // Six tiles, three per row (fewer per row when narrow): Extras, DLSS / Streamline, Driver Settings,
        // then Neural Rendering, Experimental, Management (the order of FixedTabOrder)
        _tuneGrid = new AutoFitGrid { MinColumnWidth = 260, MaxColumns = TuneFirstRow, ColumnSpacing = 10, RowSpacing = 10 };
        _tuneGrid2 = new AutoFitGrid { MinColumnWidth = 260, MaxColumns = TuneFirstRow, ColumnSpacing = 10, RowSpacing = 10 };

        // Optional inline full component cards (toggled via "Show buttons on page" in the Components flyout)
        _inlineComponentsHost = new Border { Visibility = Visibility.Collapsed };
        _inlineCompactBtn = new Button
        {
            Content = L("Show buttons"),
            FontSize = 11,
            Padding = new Thickness(8, 3, 8, 3),
            MinHeight = 0,
            MinWidth = 0,
            CornerRadius = new CornerRadius(6),
            Background = TabsTheme.B(TabsTheme.PanelBg),
            BorderBrush = TabsTheme.B(TabsTheme.CardBorder),
            BorderThickness = new Thickness(1),
            Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
            Visibility = Visibility.Visible,
        };
        ToolTipService.SetToolTip(_inlineCompactBtn, L("Show the full component cards with Install, Info and Settings buttons directly on the page instead of the slide-out panel."));
        _inlineCompactBtn.Click += (_, _) => SetInlineComponents(!_window.ViewModel.Settings.SpotlightInlineComponents);

        var installedHead = new Grid();
        installedHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        installedHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        installedHead.Children.Add(TabsTheme.SectionHeading(L("What's installed")));
        Grid.SetColumn(_inlineCompactBtn, 1);
        installedHead.Children.Add(_inlineCompactBtn);
        var installedStack = new StackPanel { Spacing = 10 };
        installedStack.Children.Add(installedHead);
        installedStack.Children.Add(_statusGrid);
        installedStack.Children.Add(_inlineComponentsHost);
        _tileBlocks[SpotlightPageLayout.Installed] = new ScaleBox { Child = installedStack };

        BuildTileBlock(SpotlightPageLayout.Tune, L("Tune this game"), _tuneGrid, _tuneGrid2);
        _pagePanel = new BlockPanel();
    }

    private static LinearGradientBrush Fade(bool vertical, params (string Colour, double Offset)[] stops)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0, 0),
            EndPoint = vertical ? new Windows.Foundation.Point(0, 1) : new Windows.Foundation.Point(1, 0),
        };
        foreach (var (c, o) in stops)
            brush.GradientStops.Add(new GradientStop { Color = TabsTheme.B(c).Color, Offset = o });
        return brush;
    }

    /// <summary>Spotlight's version of "which section shows": only the one in the panel.</summary>
    private void ApplySpotlightSelection()
    {
        foreach (var key in SectionKeys)
            if (GetContainer(key) is { } container)
                container.Visibility = IsInPanel(key) ? Visibility.Visible : Visibility.Collapsed;
        RefreshSpotlight();
    }

    private void RefreshSpotlight()
    {
        if (!IsSpotlight || _hero == null) return;
        RefreshSpotStatus();
        RefreshTuneTiles();
        RefreshHeroArt();
        if (IsInPanel(OverviewKey) || _window.ViewModel.Settings.SpotlightInlineComponents) RefreshOverviewCards();
        ArrangeBlocks();
    }

    private void SetInlineComponents(bool on)
    {
        var settings = _window.ViewModel.Settings;
        if (settings.SpotlightInlineComponents == on) return;
        settings.SpotlightInlineComponents = on;
        _window.ViewModel.SaveSettingsPublic();
        CrashReporter.Log($"[Spotlight.Components] Show buttons on page: {(on ? "on" : "off")}");
        if (on && IsInPanel(OverviewKey)) ClosePanel();
        ApplyInlineComponentsMode();
        _window.UpdateDetailPanelWidth();
    }

    private void ApplyInlineComponentsMode()
    {
        if (_statusGrid == null || _inlineComponentsHost == null) return;
        bool inline = IsSpotlight && _window.ViewModel.Settings.SpotlightInlineComponents && !IsInPanel(OverviewKey);
        if (_inlineCompactBtn != null)
        {
            _inlineCompactBtn.Visibility = IsSpotlight && !IsInPanel(OverviewKey) ? Visibility.Visible : Visibility.Collapsed;
            _inlineCompactBtn.Content = inline ? L("Compact view") : L("Show buttons");
            ToolTipService.SetToolTip(_inlineCompactBtn, inline
                ? L("Switch back to compact summary tiles and use the slide-out panel for component buttons.")
                : L("Show the full component cards with Install, Info and Settings buttons directly on the page instead of the slide-out panel."));
        }

        if (inline)
        {
            if (_overview == null) BuildOverview();
            if (_overview != null && !ReferenceEquals(_inlineComponentsHost.Child, _overview))
            {
                if (VisualTreeHelper.GetParent(_overview) is Panel parent) parent.Children.Remove(_overview);
                if (_overviewGlance != null) _overviewGlance.Visibility = Visibility.Collapsed;
                SetOverviewHeadingVisible(false);
                _overview.Visibility = Visibility.Visible;
                _inlineComponentsHost.Child = _overview;
            }
            _statusGrid.Visibility = Visibility.Collapsed;
            _inlineComponentsHost.Visibility = Visibility.Visible;
            RefreshOverviewCards();
        }
        else
        {
            if (_inlineComponentsHost.Child != null)
            {
                _inlineComponentsHost.Child = null;
                if (!IsInPanel(OverviewKey))
                {
                    if (_overviewGlance != null) _overviewGlance.Visibility = Visibility.Visible;
                    SetOverviewHeadingVisible(true);
                }
            }
            _inlineComponentsHost.Visibility = Visibility.Collapsed;
            _statusGrid.Visibility = Visibility.Visible;
        }
        if (_window.ViewModel.Settings.SpotlightBackdropMode is "Bleed" or "Fullscreen" or "Custom")
            _window.ApplySpotlightBackdrop();
    }

    internal void RefreshSpotStatus()
    {
        foreach (var tile in _statusTiles) tile.Update();
    }

    internal void RefreshTuneTiles()
    {
        if (_tuneGrid == null || _tuneGrid2 == null || !IsSpotlight) return;
        _tuneGrid.Children.Clear();
        _tuneGrid2.Children.Clear();
        int n = 0;
        foreach (var key in TabKeys)
        {
            if (key == OverviewKey) continue;
            // a tap opens the panel (SelectTab); Spotlight DLSS tile also offers a Quick Apply chip button
            (n++ < TuneFirstRow ? _tuneGrid : _tuneGrid2).Children.Add(MakeGlanceTile(key, allowQuickActions: true));
        }
        if (_window.ViewModel.Settings.SpotlightBackdropMode is "Bleed" or "Fullscreen" or "Custom")
            _window.ApplySpotlightBackdrop();
    }

    // ── Hero artwork ──────────────────────────────────────────────────────────

    private void RefreshHeroArt()
    {
        if (_heroImage == null) return;
        var card = _window.ViewModel.SelectedGame;
        // Store-qualified key: custom art is per "GameName|Store", so two copies of one game differ
        var name = card == null ? null : MainWindow.ArtKey(card);
        if (string.Equals(name, _heroGame, StringComparison.OrdinalIgnoreCase)) return;
        _heroGame = name;
        _heroImage.Opacity = 0;
        _heroBrush!.ImageSource = null;
        ApplyHeroArtTransform();
        _window.SetSpotlightBackdropArt(null);
        if (card == null) return;

        var source = _window.ArtSourceFor(card, DetailPanelBuilder.ResolveCommunityAppId(card, _window.ViewModel.Manifest));
        var token = _window.LifetimeToken;
        _ = Task.Run(async () =>
        {
            var path = SteamArtworkService.TryResolveNow(source, SteamArtworkService.Kind.Hero);
            if (path == null && (source.AppId != null || source.AutoSteamGridDb))
                path = await SteamArtworkService.ResolveAsync(source, SteamArtworkService.Kind.Hero, token).ConfigureAwait(false);
            if (path == null || token.IsCancellationRequested) return;
            _window.DispatcherQueue.TryEnqueue(() =>
            {
                if (string.Equals(_heroGame, name, StringComparison.OrdinalIgnoreCase)) SetHero(path);
            });
        });
    }

    /// <summary>Re-applies Spotlight layout state after loading a saved layout preset.</summary>
    internal void ApplyLoadedSpotlightLayout()
    {
        if (!IsSpotlight) return;
        ClosePanel();
        SetEditing(false);
        _pageLayout = null;
        _pageLayoutText = null;
        _blocksShown = null;
        var s = _window.ViewModel.Settings;
        _setHeroHeight?.Invoke(s.SpotlightHeroHeight);
        ApplyPanelSide();
        RefreshCards();
        ShowLoadedAchievements();
        ApplyInlineComponentsMode();
        RefreshSpotlight();
        _window.UpdateDetailPanelWidth();
    }

    /// <summary>Loads the selected game's banner again (after its custom art changed).</summary>
    internal void ReloadHeroArt()
    {
        _heroGame = null;
        RefreshHeroArt();
    }

    private void SetHero(string path)
    {
        if (_heroImage == null) return;
        try
        {
            var bmp = new BitmapImage(new Uri(path)) { DecodePixelWidth = 1920 };
            _heroBrush!.ImageSource = bmp;
            ApplyHeroArtTransform();
            _heroImage.Opacity = 1;
            _window.SetSpotlightBackdropArt(bmp);
        }
        catch (UriFormatException ex) { CrashReporter.Log($"[DetailLayoutHost.SetHero] {ex.Message}"); }
    }

    /// <summary>Applies the saved per-game pan/zoom transform to the Spotlight hero banner brush.</summary>
    internal void ApplyHeroArtTransform()
    {
        if (_heroBrush == null) return;
        var (panX, panY, zoom) = _window.ViewModel.Settings.GetSpotlightArtTransform(_heroGame, isCustomBackdrop: false);
        _heroBrush.RelativeTransform = MainWindow.CreateImageBrushTransform(panX, panY, zoom);
    }

    /// <summary>Updates Spotlight hero and card surfaces when Background bleed or Fullscreen background mode is active.</summary>
    internal void ApplySpotlightCardTranslucency(bool bleedActive, bool fullscreenReplace, double cardAlpha, bool transparentSidePanels = false)
    {
        TabsTheme.TileBackdropAlpha = (IsSpotlight && bleedActive) ? cardAlpha : 1.0;
        if (!IsSpotlight) return;

        // In Fullscreen background mode (or Custom with Hide hero banner), hide the duplicate framed hero artwork
        // and its border outline so one continuous image fills the window. In Background bleed mode, keep the hero banner as-is.
        var transparent = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        if (_hero != null)
        {
            _hero.Background = fullscreenReplace ? transparent : TabsTheme.B("#10161F");
            _hero.BorderBrush = fullscreenReplace ? transparent : TabsTheme.B(TabsTheme.CardBorder);
        }
        if (_heroImage != null)
            _heroImage.Visibility = fullscreenReplace ? Visibility.Collapsed : Visibility.Visible;
        if (_heroBottomFade != null)
            _heroBottomFade.Visibility = fullscreenReplace ? Visibility.Collapsed : Visibility.Visible;
        if (_heroSideFade != null)
            _heroSideFade.Visibility = fullscreenReplace ? Visibility.Collapsed : Visibility.Visible;

        Brush cardBrush = bleedActive
            ? MainWindow.MakeTranslucentSurfaceBrush(0x12, 0x18, 0x24, cardAlpha)
            : TabsTheme.B(TabsTheme.Card);

        if (_pagePanel != null)
        {
            foreach (var key in SpotlightPageLayout.Keys)
            {
                if (key == SpotlightPageLayout.Hero || key == SpotlightPageLayout.Games) continue;
                if (BlockRoot(key) is Border b && b.Background != null)
                    b.Background = cardBrush;
                else if (BlockRoot(key) is Panel p)
                {
                    foreach (var child in p.Children)
                        if (child is Border cb && cb.Background != null)
                            cb.Background = cardBrush;
                }
            }
        }
        foreach (var tile in _statusTiles)
            if (tile.Root.Content is Border tb) tb.Background = cardBrush;
        foreach (var tile in TuneTiles)
        {
            if (tile is Border tb) tb.Background = cardBrush;
            else if (tile is Button btn && btn.Content is Border btb) btb.Background = cardBrush;
            else if (tile is Grid g && g.Children.FirstOrDefault() is Button gbtn && gbtn.Content is Border gtb) gtb.Background = cardBrush;
        }
        if (_newsBody != null)
        {
            foreach (var child in _newsBody.Children)
                if (child is Button nb && nb.Content is Border ncard)
                    ncard.Background = cardBrush;
        }
        if (_achSummary?.Child is Border achSumCard)
            achSumCard.Background = TabsTheme.BackdropCardBrush();
        if (_achList != null)
        {
            foreach (var child in _achList.Children)
                if (child is Border achRow)
                    achRow.Background = TabsTheme.BackdropCardBrush(achRow.Tag is bool unlocked && !unlocked ? "#0F141E" : TabsTheme.Card);
        }
        if (_inlineComponentsHost != null)
            _inlineComponentsHost.Background = null;
        bool inlineCardsOnPage = bleedActive && _inlineComponentsHost?.Visibility == Visibility.Visible && !IsInPanel(OverviewKey);
        Brush overviewCardBrush = inlineCardsOnPage ? cardBrush : TabsTheme.B(TabsTheme.Card);
        foreach (var card in _cards)
            card.Root.Background = overviewCardBrush;

        _spotlightSidePanelTranslucent = bleedActive && transparentSidePanels;
        _spotlightSidePanelAlpha = cardAlpha;
        ApplySidePanelTranslucency();
    }

    private Border? _panelScrim;
    private bool _spotlightSidePanelTranslucent;
    private double _spotlightSidePanelAlpha = 0.80;
    private bool _hideScrollbars;

    internal ScrollBarVisibility CardScrollBarVisibility =>
        _hideScrollbars ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Auto;

    /// <summary>Applies the "Hide scrollbars" setting (issue #285) to every card and slide-over panel ScrollViewer.</summary>
    internal void ApplyHideScrollbars(bool hide)
    {
        _hideScrollbars = hide;
        var vis = CardScrollBarVisibility;
        foreach (var sv in _cardScrolls.Values)
            sv.VerticalScrollBarVisibility = vis;
        if (_notesBox != null)
            ScrollViewer.SetVerticalScrollBarVisibility(_notesBox, vis);
        if (_achCardScroll != null)
            _achCardScroll.VerticalScrollBarVisibility = vis;
        if (_shotCardScroll != null)
            _shotCardScroll.VerticalScrollBarVisibility = vis;
        if (_panelScroll != null)
            _panelScroll.VerticalScrollBarVisibility = vis;
        if (_panelCogView != null)
            _panelCogView.VerticalScrollBarVisibility = vis;
    }

    private void ApplySidePanelTranslucency()
    {
        if (_panelSheet != null)
        {
            _panelSheet.Background = _spotlightSidePanelTranslucent
                ? MainWindow.MakeTranslucentSurfaceBrush(0x0E, 0x13, 0x1D, _spotlightSidePanelAlpha)
                : TabsTheme.B(TabsTheme.PanelBg);
        }
        if (_panelScrim != null)
        {
            _panelScrim.Background = TabsTheme.B(_spotlightSidePanelTranslucent ? "#77050810" : "#99050810");
        }
    }

    // ── Slide-in panel ────────────────────────────────────────────────────────

    private void EnsurePanel()
    {
        if (_panelOverlay != null) return;

        var scrim = new Border { Background = TabsTheme.B("#99050810") };
        scrim.Tapped += (s, e) => ClosePanel();
        _panelScrim = scrim;

        _panelTitle = new TextBlock
        {
            FontSize = 20,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = TabsTheme.B(TabsTheme.TextPrimary),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var close = TabsTheme.MakeIconButton(TabsTheme.GlyphClose, TabsTheme.IconButton, 12);
        close.Click += (s, e) => ClosePanel();
        ToolTipService.SetToolTip(close, L("Close"));
        // Previous / next section without leaving the panel (same order as LB / RB: Components, then the Tune tiles)
        _panelPrev = TabsTheme.MakeIconButton(TabsTheme.GlyphChevronLeft, TabsTheme.IconButton, 12);
        _panelPrev.Click += (s, e) => StepPanel(-1);
        _panelNext = TabsTheme.MakeIconButton(TabsTheme.GlyphChevronRight, TabsTheme.IconButton, 12);
        _panelNext.Click += (s, e) => StepPanel(1);

        _panelInlineCheck = new CheckBox
        {
            Content = L("Show buttons on page"),
            FontSize = 12,
            MinWidth = 0,
            MinHeight = 0,
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
            Visibility = Visibility.Collapsed,
        };
        ToolTipService.SetToolTip(_panelInlineCheck, L("Show the full component cards with Install, Info and Settings buttons directly on the page instead of the slide-out panel."));
        _panelInlineCheck.Checked += (_, _) => SetInlineComponents(true);
        _panelInlineCheck.Unchecked += (_, _) => SetInlineComponents(false);

        var headButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        headButtons.Children.Add(_panelInlineCheck);
        headButtons.Children.Add(_panelPrev);
        headButtons.Children.Add(_panelNext);
        headButtons.Children.Add(close);
        var head = new Grid { Padding = new Thickness(24, 20, 20, 12) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(_panelTitle);
        Grid.SetColumn(headButtons, 1);
        head.Children.Add(headButtons);

        _panelHost = new StackPanel { Spacing = 20 };
        _panelScroll = new ScrollViewer
        {
            Content = new Border { Padding = new Thickness(24, 4, 24, 32), Child = _panelHost },
            VerticalScrollBarVisibility = CardScrollBarVisibility,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };

        var sheetGrid = new Grid();
        sheetGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        sheetGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        sheetGrid.Children.Add(head);
        Grid.SetRow(_panelScroll, 1);
        sheetGrid.Children.Add(_panelScroll);

        _panelSheet = new Border
        {
            Background = TabsTheme.B(TabsTheme.PanelBg),
            BorderBrush = TabsTheme.B(TabsTheme.CardBorder),
        };
        ApplySidePanelTranslucency();
        _panelScaleBox = new ScaleBox { Factor = PanelScale, Child = sheetGrid };
        var sheetLayers = new Grid();
        sheetLayers.Children.Add(_panelScaleBox);
        _panelSheet.Child = sheetLayers;

        _panelOverlay = new Grid { Visibility = Visibility.Collapsed };
        _panelOverlay.Children.Add(scrim);
        _panelOverlay.Children.Add(_panelSheet);
        _panelOverlay.SizeChanged += (s, e) => ApplyPanelWidth(e.NewSize.Width);

        // Drag the sheet's edge facing the page to set its width (saved; only the width changes, nothing is scaled);
        // double-click goes back to automatic
        var settings = _window.ViewModel.Settings;
        var grip = new Controls.ResizeGrip(horizontal: true)
        {
            Reference = () => _window.LayoutRoot,
        };
        ToolTipService.SetToolTip(grip, L("Drag to change the panel's width. Double-click to reset."));
        double dragStart = 0;
        grip.DragStarted += () => dragStart = _panelSheet.ActualWidth;
        grip.DragDelta += dx =>
        {
            // Dragging towards the page makes the sheet wider
            settings.SpotlightPanelWidth = Math.Round(Math.Clamp(dragStart + (settings.SpotlightPanelLeft ? dx : -dx), PanelMinWidth, MaxPanelWidth()));
            ApplyPanelWidth(_panelOverlay.ActualWidth);
        };
        grip.DragCompleted += () =>
        {
            _window.ViewModel.SaveSettingsPublic();
            CrashReporter.Log($"[Spotlight.Panel] Width set to {settings.SpotlightPanelWidth:0}");
        };
        grip.Reset += () =>
        {
            settings.SpotlightPanelWidth = 0;
            ApplyPanelWidth(_panelOverlay.ActualWidth);
            _window.ViewModel.SaveSettingsPublic();
            CrashReporter.Log("[Spotlight.Panel] Width back to automatic");
        };
        _panelGrip = grip;
        sheetLayers.Children.Add(grip);
        ApplyPanelSide();
        Grid.SetColumnSpan(_panelOverlay, 2);
        Grid.SetRowSpan(_panelOverlay, 2);
        _window.GameViewPanel.Children.Add(_panelOverlay);
    }

    /// <summary>Puts the panel on the side picked in the list's cog: its edge, border, grip and slide.</summary>
    internal void ApplyPanelSide()
    {
        if (_panelSheet == null || _panelGrip == null) return;
        bool left = _window.ViewModel.Settings.SpotlightPanelLeft;
        _panelSheet.HorizontalAlignment = left ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        _panelSheet.BorderThickness = left ? new Thickness(0, 0, 1, 0) : new Thickness(1, 0, 0, 0);
        _panelSheet.Transitions = new TransitionCollection
        {
            new PaneThemeTransition
            {
                Edge = left ? Microsoft.UI.Xaml.Controls.Primitives.EdgeTransitionLocation.Left
                    : Microsoft.UI.Xaml.Controls.Primitives.EdgeTransitionLocation.Right,
            },
        };
        _panelGrip.HorizontalAlignment = left ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        // Half outside the sheet, so it doesn't cover the content
        _panelGrip.Margin = left ? new Thickness(0, 0, -5, 0) : new Thickness(-5, 0, 0, 0);
    }

    private double PanelScale => _window.ViewModel.Settings.SectionScales.Factor(SectionScales.Panel);

    private const double PanelMinWidth = 420;

    /// <summary>The widest the panel may be: leaves a strip of the page showing so the scrim can close it.</summary>
    private double MaxPanelWidth() => Math.Max(PanelMinWidth, (_panelOverlay?.ActualWidth ?? 0) - 80);

    /// <summary>The user's dragged width (kept inside the page), else automatic: 62% of the page, 560-980.</summary>
    private void ApplyPanelWidth(double pageWidth)
    {
        if (_panelSheet == null || pageWidth <= 0) return;
        double w = _window.ViewModel.Settings.SpotlightPanelWidth;
        _panelSheet.Width = w > 0
            ? Math.Min(pageWidth, Math.Clamp(w, PanelMinWidth, Math.Max(PanelMinWidth, pageWidth - 80)))
            : Math.Min(PanelScale > 1 ? Math.Max(PanelMinWidth, pageWidth - 80) : pageWidth, // drawn larger: wider, but not over the whole page
                Math.Clamp(pageWidth * 0.62, 560 * PanelScale, 980 * PanelScale));
    }

    /// <summary>The section key currently shown in the Spotlight slide-in panel, or null when closed.</summary>
    internal string? ActivePanelKey => _panelOverlay?.Visibility == Visibility.Visible ? _panelKey : null;

    /// <summary>Opens a section (or Overview's component cards) in the slide-in panel.</summary>
    internal void OpenPanel(string key)
    {
        if (!IsSpotlight || (key == AchievementsKey && AchCardOn)) return; // already on show in its card
        SetEditing(false);
        EnsurePanel();
        if (IsInPanel(key) && _panelOverlay!.Visibility == Visibility.Visible) return;
        ReturnPanelContent();

        FrameworkElement? content;
        if (key == AchievementsKey)
            content = BuildAchievementsPanel();
        else if (key == ScreenshotsKey)
            content = BuildScreenshotsPanel();
        else if (key == ArtworkPickerKey)
            content = BuildArtworkPickerPanel();
        else if (key == GameSettingsKey)
            content = BuildGameSettingsPanel();
        else if (key == OverviewKey)
        {
            if (_overview == null) BuildOverview();
            if (_inlineComponentsHost != null && ReferenceEquals(_inlineComponentsHost.Child, _overview))
                _inlineComponentsHost.Child = null;
            if (_overviewGlance != null) _overviewGlance.Visibility = Visibility.Collapsed;
            SetOverviewHeadingVisible(false); // the panel title already says "Components"
            content = _overview;
        }
        else
        {
            EnsureSectionBuilt?.Invoke(key);
            content = GetContainer(key);
            if (content != null) SectionsPanel.Children.Remove(content);
        }
        if (content == null) return;

        _panelHost!.Children.Add(content);
        content.Visibility = Visibility.Visible;
        _panelKey = key;
        _panelTitle!.Text = PanelTitleFor(key);
        if (_panelInlineCheck != null)
        {
            _panelInlineCheck.Visibility = key == OverviewKey ? Visibility.Visible : Visibility.Collapsed;
            _panelInlineCheck.IsChecked = _window.ViewModel.Settings.SpotlightInlineComponents;
        }
        RefreshPanelSteps();
        if (key == OverviewKey)
        {
            RefreshOverviewCards();
            foreach (var card in _cards) card.Root.Background = TabsTheme.B(TabsTheme.Card);
        }

        // Re-adding the sheet replays its slide-in transition
        if (_panelOverlay!.Visibility != Visibility.Visible)
        {
            _panelOverlay.Children.Remove(_panelSheet);
            _panelOverlay.Children.Add(_panelSheet);
            _panelOverlay.Visibility = Visibility.Visible;
        }
        _panelScroll?.ChangeView(null, 0, null, disableAnimation: true);
        if (IsRecordablePanel(key)) _window.OnNavStateChanged();
        else _window.OnTransientNavLayerOpened();
    }

    internal static bool IsRecordablePanel(string? key) =>
        key != null && !string.Equals(key, ArtworkPickerKey, StringComparison.Ordinal);

    private static string PanelTitleFor(string key) =>
        key == TimeToBeatKey ? L("Time to beat") : key == ActivityKey ? L("Play activity") : key == NewsKey ? L("News")
        : key == NotesKey ? L("Notes") : key == ChangesKey ? L("Recent changes") : key == AboutKey ? L("About the game") : key == OverviewKey ? L("Components") : key == AchievementsKey ? L("Achievements")
        : key == ScreenshotsKey ? L("Screenshots") : key == ClipsKey ? L("Clips") : key == ConsoleKey ? L("Console") : key == ArtworkPickerKey ? L("Artwork") : key == GameSettingsKey ? L("Game settings") : GetTitle(key);

    /// <summary>
    /// Shows the previous / next arrows for sections in the step order (not for Achievements, Screenshots, Artwork or
    /// Game settings), with the neighbours' names as tooltips.
    /// </summary>
    private void RefreshPanelSteps()
    {
        if (_panelPrev == null || _panelNext == null) return;
        var keys = PanelStepKeys();
        int index = _panelKey == null ? -1 : keys.IndexOf(_panelKey);
        var show = index >= 0 && keys.Count >= 2 ? Visibility.Visible : Visibility.Collapsed;
        _panelPrev.Visibility = _panelNext.Visibility = show;
        if (show == Visibility.Collapsed) return;
        string Neighbour(int delta) => PanelTitleFor(keys[((index + delta) % keys.Count + keys.Count) % keys.Count]);
        ToolTipService.SetToolTip(_panelPrev, L("Previous: {0}", Neighbour(-1)));
        ToolTipService.SetToolTip(_panelNext, L("Next: {0}", Neighbour(1)));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_panelPrev, L("Previous: {0}", Neighbour(-1)));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_panelNext, L("Next: {0}", Neighbour(1)));
    }

    /// <summary>Closes the panel and puts its section back on the (hidden) page.</summary>
    internal void ClosePanel()
    {
        bool wasOpen = IsPanelOpen;
        bool wasRecordable = IsRecordablePanel(_panelKey);
        ReturnPanelContent();
        if (_panelOverlay != null) _panelOverlay.Visibility = Visibility.Collapsed;
        if (wasOpen && wasRecordable) _window.OnNavStateChanged();
    }

    private void ReturnPanelContent()
    {
        CloseCog(ContentDialogResult.None); // a cog open in the panel goes with it
        if (_panelKey == null || _panelHost == null) return;
        var key = _panelKey;
        _panelKey = null;
        _panelHost.Children.Clear();
        if (key == AchievementsKey)
        {
            ReturnAchievementsPanel();
            return;
        }
        if (key == ScreenshotsKey)
        {
            ReturnScreenshotsPanel();
            return;
        }
        if (key == ArtworkPickerKey)
        {
            ReturnArtworkPickerPanel();
            return;
        }
        if (key == GameSettingsKey) return; // built panel: nothing to put back
        if (key == OverviewKey)
        {
            if (_overviewGlance != null) _overviewGlance.Visibility = Visibility.Visible;
            SetOverviewHeadingVisible(true);
            ApplyInlineComponentsMode();
            return;
        }
        if (GetContainer(key) is { } container)
        {
            container.Visibility = Visibility.Collapsed;
            SectionsPanel.Children.Add(container); // ApplySectionOrder puts it back in order
        }
        // Settings changed in the panel: bring the Tune tiles up to date
        RefreshTuneTiles();
    }

    private void SetOverviewHeadingVisible(bool visible)
    {
        if (_overview?.Children.FirstOrDefault() is StackPanel { Children.Count: > 0 } components
            && components.Children[0] is TextBlock heading)
            heading.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    }

    // ── One "What's installed" tile ───────────────────────────────────────────

    /// <summary>
    /// Mockup D status tile: a coloured dot, the component's name and its status. Copies the hidden
    /// Components row like the Overview cards do. The frame limiter tile covers ReLimiter and
    /// Display Commander: the installed one, or "Choose ReLimiter or Display Commander".
    /// </summary>
    private sealed class StatusTile
    {
        private readonly DetailLayoutHost _host;
        private readonly ComponentRowRef[] _rows;
        private readonly Ellipse _dot;
        private readonly TextBlock _name;
        private readonly TextBlock _status;

        /// <summary>A button around the card, so a controller or the keyboard can select it.</summary>
        internal Button Root { get; }

        internal StatusTile(DetailLayoutHost host, ComponentRowRef[] rows)
        {
            _host = host;
            _rows = rows;
            _dot = new Ellipse { Width = 10, Height = 10, VerticalAlignment = VerticalAlignment.Center };
            _name = new TextBlock
            {
                FontSize = 14,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = TabsTheme.B(TabsTheme.TextPrimary),
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            _status = new TextBlock
            {
                FontSize = 12,
                Foreground = TabsTheme.B(TabsTheme.TextSecondary),
                TextTrimming = TextTrimming.CharacterEllipsis,
                // two lines: the version, then the component's overrides when it has any
                TextWrapping = TextWrapping.Wrap,
                MaxLines = 2,
            };
            var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(_name);
            text.Children.Add(_status);
            var grid = new Grid { ColumnSpacing = 12 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.Children.Add(_dot);
            Grid.SetColumn(text, 1);
            grid.Children.Add(text);

            var card = new Border
            {
                Background = TabsTheme.B(TabsTheme.Card),
                BorderBrush = TabsTheme.B(TabsTheme.CardBorder),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(16, 14, 16, 14),
                Child = grid,
            };
            TabsTheme.UseHandCursor(card);
            TabsTheme.SetHandTip(card, L("Manage components"));
            Root = TabsTheme.WrapTile(card, () => _host.OpenPanel(OverviewKey));
            Root.Visibility = Visibility.Collapsed;
        }

        internal void Update()
        {
            var visible = _rows.Where(r => r.Row.Visibility == Visibility.Visible).ToList();
            if (visible.Count == 0) { Root.Visibility = Visibility.Collapsed; return; }
            Root.Visibility = Visibility.Visible;

            var installed = visible.FirstOrDefault(r => r.Delete.IsHitTestVisible && r.Delete.Opacity > 0.05);
            if (visible.Count > 1 && installed == null)
            {
                _name.Text = L("Frame limiter");
                // Two rows at most (ReLimiter, Display Commander)
                _status.Text = L("Choose {0} or {1}", Name(visible[0]), Name(visible[1]));
                _dot.Fill = TabsTheme.B("#3A4458");
                return;
            }
            var r = installed ?? visible[0];
            _name.Text = Name(r);
            var status = (r.Status.Text ?? "").Replace("\r", "").Replace('\n', ' ').Trim();
            var tone = TabsTheme.ToneOf(r.Status.Foreground);
            bool notInstalled = status.Length == 0 || status == "—"
                || TextIs(status, "Ready", StringComparison.OrdinalIgnoreCase);
            // Values in the Tune tiles' green: the version, then the component's overrides (channel, DLL name,
            // Update All) in brackets after it, as in the other summaries; " · " in the normal text colour between parts
            _status.Inlines.Clear();
            var parts = new List<(string Text, bool Value)>();
            if (notInstalled) parts.Add((L("Not installed"), false));
            else if (tone != TabsTheme.Tone.Purple) parts.Add((status, true));
            else if (StartsWithText(status, "Update", StringComparison.OrdinalIgnoreCase)) parts.Add((L("Update available"), false));
            else { parts.Add((L("Update available"), false)); parts.Add((status, true)); }
            if (!notInstalled && _host._window.ViewModel is { SelectedGame: { } game } vm)
                if (ComponentOverrideNotes.For(vm, game, r.Key, rsModes: true) is { Count: > 0 } notes)
                {
                    var bracketed = $"({string.Join(", ", notes)})";
                    if (parts.Count > 0 && parts[^1].Value) parts[^1] = ($"{parts[^1].Text} {bracketed}", true);
                    else parts.Add((bracketed, true));
                }
            for (int i = 0; i < parts.Count; i++)
            {
                if (i > 0) _status.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = " · " });
                var run = new Microsoft.UI.Xaml.Documents.Run { Text = parts[i].Text };
                if (parts[i].Value && tone is not (TabsTheme.Tone.Amber or TabsTheme.Tone.Red))
                    run.Foreground = TabsTheme.B(TabsTheme.Value);
                _status.Inlines.Add(run);
            }
            _dot.Fill = TabsTheme.B(notInstalled ? "#3A4458" : tone switch
            {
                TabsTheme.Tone.Purple => "#B898E8",
                TabsTheme.Tone.Amber  => "#F0C35A",
                TabsTheme.Tone.Red    => "#FF9AA8",
                _                     => "#5ECB7D",
            });
        }

        private static string Name(ComponentRowRef r) =>
            string.IsNullOrWhiteSpace(r.Label?.Text) ? r.FallbackName : r.Label!.Text;
    }
}
