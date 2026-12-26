// MainWindow.TabsChrome.cs -- the Tabs layout's window chrome (mockup A): top bar, sidebar and
// footer. Built in C# beside the XAML ones (XAML constraint); the XAML controls stay in the window,
// hidden or restyled, and every new control calls the existing handlers. Classic is untouched:
// switching back hides the Tabs chrome and restores the original looks.
// The top bar and the game list sidebar are used in every layout (Classic too); the footer restyles only in Tabs / Spotlight.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Dispatching;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    private bool _tabsChromeBuilt;
    private bool _tabsChromeOn;

    // Top bar
    private Border? _xamlTopBar;
    private UIElement? _xamlTopBarContent;
    private Grid? _tabsTopBar;
    private Button? _settingsGear;
    private Border? _navModsNew;
    private TextBlock? _checkedText;
    private Grid? _updateAllHost;
    private Border? _layoutSwitchHost;
    private (Brush? Bg, Thickness Pad, Brush? Border)? _topBarClassic;

    // Sidebar
    private Border? _sidebar;
    private Border? _searchRow;
    private Border? _chipsRow;
    private Border? _countsRow;
    private UIElement? _mainFilterChips;
    private StackPanel? _searchRowStack;
    private Border? _segmentHost;
    private Grid? _countsGrid;
    private Button? _filtersBtn;
    private Button? _shelfPositionBtn;
    private bool _filtersOpen;

    // Footer
    private Border? _footer;
    private (Brush? Bg, Brush? Border)? _footerClassic;

    private DispatcherQueueTimer? _checkedTimer;
    private bool _chromeRefreshQueued;

    /// <summary>Switches the window chrome between Classic, Tabs and Spotlight (which builds on Tabs).</summary>
    internal void ApplyTabsChrome()
    {
        ApplyTabsChromeCore();
        ApplySpotlightChrome();
        ApplySectionScales(); // each part's own size
        ApplyHideScrollbars();
        UpdateControllerTimer(); // controller support is Spotlight only
    }

    /// <summary>Applies the "Hide scrollbars" preference (issue #285) to the main game view, shelf, cards, and side panels (keeps Settings scrollbars visible).</summary>
    internal void ApplyHideScrollbars()
    {
        bool hide = ViewModel.Settings.HideMainScrollbars;
        var vis = hide ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Auto;
        if (DetailScrollViewer != null)
            DetailScrollViewer.VerticalScrollBarVisibility = vis;
        if (GameList != null)
            ScrollViewer.SetVerticalScrollBarVisibility(GameList, vis);
        ApplyShelfScrollBarVisibility();
        _detailPanelBuilder?.Layout.ApplyHideScrollbars(hide);
    }

    private void ApplyTabsChromeCore()
    {
        // The top bar and sidebar are the same in every layout; the footer restyles only in Tabs / Spotlight
        bool tabs = _detailPanelBuilder?.Layout.IsTabs == true;
        if (_tabsChromeBuilt && tabs == _tabsChromeOn) return;
        try
        {
            if (!_tabsChromeBuilt)
            {
                BuildTabsChrome();
                if (!_tabsChromeBuilt) return;
                ShowTabsTopBar(true);
                ShowTabsSidebar();
                _checkedTimer ??= CreateCheckedTimer();
                _checkedTimer.Start();
            }
            _tabsChromeOn = tabs;
            ShowTabsFooter(tabs);
            RefreshTabsChrome();
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.ApplyTabsChrome] Failed — {ex.Message}");
        }
    }

    private DispatcherQueueTimer CreateCheckedTimer()
    {
        var t = DispatcherQueue.CreateTimer();
        t.Interval = TimeSpan.FromSeconds(30);
        t.Tick += (_, _) => { if (_tabsChromeBuilt) RefreshTabsChrome(); };
        return t;
    }

    private static T? FindAncestor<T>(DependencyObject? from, Func<T, bool>? match = null) where T : class
    {
        var cur = from;
        while (cur != null)
        {
            if (cur is T t && (match == null || match(t))) return t;
            cur = (cur as FrameworkElement)?.Parent ?? VisualTreeHelper.GetParent(cur);
        }
        return null;
    }

    private void BuildTabsChrome()
    {
        // ── Locate the XAML regions (none have names) ─────────────────────────
        _xamlTopBar = FindAncestor<Border>(SettingsBtn, b => b.BorderThickness.Bottom > 0 && b.Padding.Left >= 10);
        _searchRow = FindAncestor<Border>(SearchBox);
        _chipsRow = FindAncestor<Border>(FilterDetected);
        _countsRow = FindAncestor<Border>(GameCountText);
        _sidebar = FindAncestor<Border>((_searchRow as FrameworkElement)?.Parent, b => b.BorderThickness.Right > 0);
        _footer = FindAncestor<Border>(StatusBarText);
        _mainFilterChips = FilterDetected.Parent as UIElement;
        if (_xamlTopBar == null || _searchRow == null || _chipsRow == null || _countsRow == null || _footer == null)
        {
            CrashReporter.Log("[MainWindow.BuildTabsChrome] Window regions not found — Tabs chrome not added");
            return;
        }

        // ── Top bar: XAML content and the Tabs bar share the Border ───────────
        _xamlTopBarContent = _xamlTopBar.Child;
        _xamlTopBar.Child = null;
        var holder = new Grid();
        if (_xamlTopBarContent != null) holder.Children.Add(_xamlTopBarContent);
        _tabsTopBar = BuildTabsTopBar();
        _tabsTopBar.Visibility = Visibility.Collapsed;
        holder.Children.Add(_tabsTopBar);
        _xamlTopBar.Child = holder;
        _topBarClassic = (_xamlTopBar.Background, _xamlTopBar.Padding, _xamlTopBar.BorderBrush);

        // ── Sidebar: segmented filter under the search box, Filters button by the counts ──
        var searchContent = _searchRow.Child;
        _searchRow.Child = null;
        _searchRowStack = new StackPanel { Spacing = 12 };
        if (searchContent != null) _searchRowStack.Children.Add(searchContent);
        _segmentHost = new Border { Visibility = Visibility.Collapsed };
        _searchRowStack.Children.Add(_segmentHost);
        _searchRow.Child = _searchRowStack;

        var countsContent = _countsRow.Child as FrameworkElement;
        _countsRow.Child = null;
        _countsGrid = new Grid { ColumnSpacing = 8 };
        _countsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _countsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _filtersBtn = new Button { Padding = new Thickness(10, 0, 10, 0), Visibility = Visibility.Collapsed };
        TabsTheme.Apply(_filtersBtn, TabsTheme.IconButton, height: 30, fontSize: 12);
        _filtersBtn.CornerRadius = new CornerRadius(6);
        _filtersBtn.Click += (s, e) => ToggleFilters();
        _countsGrid.Children.Add(_filtersBtn);
        // Spotlight only: cog with the games list's options (where it sits, cover size, no background)
        _countsGrid.ColumnDefinitions.Insert(1, new ColumnDefinition { Width = GridLength.Auto });
        _shelfPositionBtn = TabsTheme.MakeIconButton(TabsTheme.GlyphSettings, TabsTheme.IconButton, 14);
        _shelfPositionBtn.Width = 30;
        _shelfPositionBtn.Height = 30;
        _shelfPositionBtn.Visibility = Visibility.Collapsed;
        _shelfPositionBtn.CornerRadius = new CornerRadius(6);
        ToolTipService.SetToolTip(_shelfPositionBtn, L("Game list options"));
        _shelfPositionBtn.Click += ShelfPositionBtn_Click;
        Grid.SetColumn(_shelfPositionBtn, 1);
        _countsGrid.Children.Add(_shelfPositionBtn);
        if (countsContent != null)
        {
            countsContent.HorizontalAlignment = HorizontalAlignment.Left;
            Grid.SetColumn(countsContent, 2);
            _countsGrid.Children.Add(countsContent);
        }
        _countsRow.Child = _countsGrid;

        _footerClassic = (_footer.Background, _footer.BorderBrush);

        // Only the properties the chrome shows (the update count checks game folders, so not on every change)
        ViewModel.PropertyChanged += (s, e) =>
        {
            if (e.PropertyName is null or nameof(ViewModel.AnyUpdateAvailable) or nameof(ViewModel.CurrentPage)
                or nameof(ViewModel.FilterMode) or nameof(ViewModel.NewWikiModsButtonVisibility)
                or nameof(ViewModel.ActiveCollectionName))
            {
                if (e.PropertyName is null or nameof(ViewModel.AnyUpdateAvailable)) _updateCountDirty = true;
                RefreshTabsChromeSoon();
            }
        };
        EnsureCollectionsRow();
        EnsureGameSortButton();
        SetUpChromeSizing();
        SetUpSectionScales();
        ApplyTitleBarMode(); // Settings.TopBarInTitleBar (MainWindow.TitleBarMode.cs)
        _tabsChromeBuilt = true;
    }

    // ── Top bar ───────────────────────────────────────────────────────────────

    private Grid BuildTabsTopBar()
    {
        // Brand: the app icon (the mockup's placeholder mark) + RHI / Simplified PC Gaming
        var brand = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, MinWidth = 220, VerticalAlignment = VerticalAlignment.Center };
        brand.Children.Add(new Border
        {
            Width = 32, Height = 32, CornerRadius = new CornerRadius(8),
            Background = TabsTheme.B("#16203A"), BorderBrush = TabsTheme.B("#2B3A63"), BorderThickness = new Thickness(1),
            Child = new Image
            {
                Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri("ms-appx:///icon.ico")),
                Width = 24, Height = 24, Stretch = Stretch.Uniform,
            },
        });
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        _topBarRhiText = new TextBlock { Text = "RHI", FontSize = 16, FontWeight = Microsoft.UI.Text.FontWeights.Bold, CharacterSpacing = 20, Foreground = TabsTheme.B(TabsTheme.TextPrimary) };
        _topBarSubtitle = new TextBlock { Text = L("Simplified PC Gaming"), FontSize = 11, Foreground = TabsTheme.B(TabsTheme.TextMuted) };
        names.Children.Add(_topBarRhiText);
        names.Children.Add(_topBarSubtitle);
        brand.Children.Add(names);
        // The brand takes you back to your games (from Settings)
        brand.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        brand.Tapped += (s, e) => ViewModel.NavigateToGameView();
        TabsTheme.UseHandCursor(brand);

        // Nav: Available Mods (New) / Shaders & Addons. Both open over the game page, so there is
        // no Library tab: the brand and the Settings gear lead back to the games.
        var nav = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        _navModsNew = new Border
        {
            Padding = new Thickness(7, 1, 7, 1), CornerRadius = new CornerRadius(6),
            Background = TabsTheme.B("#1C3A2A"), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = L("New"), FontSize = 11, FontWeight = Microsoft.UI.Text.FontWeights.Bold, Foreground = TabsTheme.B("#7FE0A0") },
            Visibility = Visibility.Collapsed,
        };
        var mods = MakeNavItem(L("Available Mods"), _navModsNew, OpenAvailableMods);
        TabsTheme.SetHandTip(mods, ToolTipService.GetToolTip(HdrModsListBtn) as string ?? L("Browse every RenoDX and Luma mod"));
        Button shaders = null!;
        shaders = MakeNavItem(L("Shaders & Addons"), null, e =>
        {
            var menu = new MenuFlyout();
            AddShadersMenuItems(menu.Items);
            menu.ShowAt(shaders, new FlyoutShowOptions { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft });
        });
        _navMods = mods;
        _navShaders = shaders;
        nav.Children.Add(mods);
        nav.Children.Add(shaders);
        // Divider: RHI's own items left of it, third-party tools (ZeroHook, UPM) right of it (FitTopBar shows it with them)
        _navToolsDivider = new Border
        {
            Width = 1, Height = 20, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 4, 0),
            Background = TabsTheme.B("#2A3446"),
        };
        nav.Children.Add(_navToolsDivider);
        // ZeroHook: system-wide third-party tool (MainWindow.ZeroHook.cs); shown per Settings › Tools › ZeroHook
        Button zeroHook = null!;
        zeroHook = MakeNavItem("ZeroHook", null, e => _ = OpenZeroHookFromTopBarAsync(zeroHook));
        TabsTheme.SetHandTip(zeroHook, L("Open ZeroHook by GS, which stops overlays and background bloat hooking into your games."));
        _navZeroHook = zeroHook;
        nav.Children.Add(zeroHook);
        // UPM: Ultra+ Manager, the Ultra+ team's mod manager (MainWindow.Upm.cs): opens it, or downloads and installs it
        Button upm = null!;
        upm = MakeNavItem("Ultra+ Mod Manager", null, e => _ = OpenUpmFromTopBarAsync(upm));
        TabsTheme.SetHandTip(upm, L("Open Ultra+ Manager, the Ultra+ team's mod manager. If it isn't installed, RHI downloads and installs it."));
        _navUpm = upm;
        nav.Children.Add(upm);
        // Starlit Observatory: system-wide PC/drive/VRAM monitor (MainWindow.StarlitObservatory.cs); shown per Settings › Tools › Starlit Observatory
        Button starlit = null!;
        starlit = MakeNavItem("Starlit Observatory", null, e => _ = OpenStarlitObservatoryFromTopBarAsync(starlit));
        TabsTheme.SetHandTip(starlit, L("Open Starlit Observatory by Kronir10, which shows drive writes (Write Trails), per-app VRAM, drive health, and a desktop widget."));
        _navStarlitObservatory = starlit;
        nav.Children.Add(starlit);
        // Shown when the window is too narrow for every item (MainWindow.TopBarFit.cs)
        Button more = null!;
        more = MakeNavItem(L("More"), TabsTheme.Icon("", 11), e => ShowNavOverflowMenu(more));
        more.Visibility = Visibility.Collapsed;
        _navMore = more;
        nav.Children.Add(more);
        _topBarNav = nav;
        _topBarBrand = brand;

        // Right: checked time, refresh, Update All, Help, Settings
        _checkedText = new TextBlock { FontSize = 12, Foreground = TabsTheme.B(TabsTheme.TextMuted), VerticalAlignment = VerticalAlignment.Center };
        var refresh = TabsTheme.MakeIconButton("", TabsTheme.IconButton, 16); // refresh
        refresh.Click += (s, e) => RefreshButton_Click(RefreshBtn, e);
        var refreshTip = ToolTipService.GetToolTip(RefreshBtn) as string ?? L("Check for updates and rescan your games. The selected game gets a full rescan (DLSS files and more).");
        ToolTipService.SetToolTip(refresh, refreshTip + "\n\n" + L("Shift + click: fully refresh only the selected game."));
        _updateAllHost = new Grid();

        var help = new Button { Padding = new Thickness(12, 0, 12, 0) };
        var helpContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        helpContent.Children.Add(new TextBlock { Text = L("Help"), VerticalAlignment = VerticalAlignment.Center });
        helpContent.Children.Add(TabsTheme.Icon("", 11));
        help.Content = helpContent;
        TabsTheme.Apply(help, TabsTheme.IconButton, height: 38, fontSize: 14);
        help.Click += (s, e) => ShowHelpMenu(help);

        // Layout switch: one "Spotlight ▾" button with Classic+ / Tabs / Spotlight in a menu (issue #246: the three
        // segments took 250 px of the bar for a choice that's rarely changed). Filled in RefreshTabsChrome.
        _layoutSwitchHost = new Border { VerticalAlignment = VerticalAlignment.Center };
        ToolTipService.SetToolTip(_layoutSwitchHost, string.Join("\n", TopBarLayouts.Select(x => $"{x.Label}: {L(x.Tip)}")));

        var settings = TabsTheme.MakeIconButton(TabsTheme.GlyphSettings, TabsTheme.IconButton, 16);
        // Opens Settings; on Settings it goes back to the games
        settings.Click += (s, e) =>
        {
            if (ViewModel.CurrentPage == AppPage.Settings) ViewModel.NavigateToGameView();
            else SettingsButton_Click(SettingsBtn, e);
        };
        ToolTipService.SetToolTip(settings, L("Settings"));
        _settingsGear = settings;

        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        right.Children.Add(_checkedText);
        right.Children.Add(refresh);
        right.Children.Add(_updateAllHost);
        right.Children.Add(_layoutSwitchHost);
        right.Children.Add(help);
        right.Children.Add(settings);

        var bar = new Grid { ColumnSpacing = 24 };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.Children.Add(brand);
        Grid.SetColumn(nav, 1); bar.Children.Add(nav);
        Grid.SetColumn(right, 2); bar.Children.Add(right);
        _topBarGrid = bar;
        _topBarRight = right;
        HookTopBarFit();
        RefreshZeroHookNavItem();
        return bar;
    }

    /// <summary>A top bar page link. A see-through Button around the look, so a controller (or Tab) can focus it.</summary>
    private Button MakeNavItem(string text, UIElement? extra, Action<RoutedEventArgs> onClick)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        sp.Children.Add(new TextBlock { Text = text, FontSize = 14, VerticalAlignment = VerticalAlignment.Center });
        if (extra != null) sp.Children.Add(extra);
        // Framed like the Help button (IconButton look) so they read as buttons
        var item = new Border
        {
            Padding = new Thickness(14, 7, 14, 7),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Child = sp,
        };
        SetNavSelected(item, false);
        TabsTheme.UseHandCursor(item);
        item.PointerEntered += (s, e) =>
        {
            if (item.Tag is not true)
            {
                item.Background  = TabsTheme.B(TabsTheme.IconButton.HoverBg);
                item.BorderBrush = TabsTheme.B("#34405A");
            }
        };
        item.PointerExited += (s, e) => { if (item.Tag is not true) SetNavSelected(item, false); };
        var button = new Button
        {
            Content = item,
            Padding = new Thickness(0),
            BorderThickness = new Thickness(0),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            CornerRadius = item.CornerRadius,
        };
        var clear = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        foreach (var key in new[] { "ButtonBackgroundPointerOver", "ButtonBackgroundPressed",
                                    "ButtonBorderBrushPointerOver", "ButtonBorderBrushPressed" })
            TabsTheme.SetResource(button.Resources, key, clear);
        button.Click += (s, e) => onClick(e);
        return button;
    }

    private static void SetNavSelected(Border item, bool selected)
    {
        item.Tag = selected;
        item.Background  = TabsTheme.B(selected ? "#18202E" : TabsTheme.IconButton.Bg);
        item.BorderBrush = TabsTheme.B(selected ? TabsTheme.Accent : TabsTheme.IconButton.Border);
        if (item.Child is StackPanel { Children.Count: > 0 } sp && sp.Children[0] is TextBlock tb)
        {
            tb.Foreground = TabsTheme.B(selected ? TabsTheme.TextPrimary : TabsTheme.TextSecondary);
            tb.FontWeight = selected ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
        }
    }

    private static readonly (MainLayout Layout, string Label, string Tip)[] TopBarLayouts =
    {
        (MainLayout.Classic,   "Classic+",  N("Every section of the game page in one long page")),
        (MainLayout.Tabs,      "Tabs",      N("An Overview, then one tab per section")),
        (MainLayout.Spotlight, "Spotlight", N("Game artwork, your games as covers, sections in a side panel")),
    };

    private MainLayout CurrentMainLayout =>
        Enum.TryParse<MainLayout>(ViewModel.Settings.MainLayout, true, out var l) ? l : MainLayout.Tabs;

    private void RefreshLayoutSwitch()
    {
        if (_layoutSwitchHost == null) return;
        int sel = Math.Max(0, Array.FindIndex(TopBarLayouts, x => x.Layout == CurrentMainLayout));
        if (_layoutSwitchHost.Tag is int shown && shown == sel) return;
        _layoutSwitchHost.Tag = sel;
        // A new button each time (TabsTheme: a button whose look changes is replaced, not restyled)
        var button = new Button { Padding = new Thickness(12, 0, 12, 0) };
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        content.Children.Add(new TextBlock { Text = TopBarLayouts[sel].Label, VerticalAlignment = VerticalAlignment.Center });
        content.Children.Add(TabsTheme.Icon("\uE70D", 11)); // chevron down, as on Help
        button.Content = content;
        TabsTheme.Apply(button, TabsTheme.IconButton, height: 38, fontSize: 14);
        AutomationProperties.SetName(button, L("Layout: {0}", TopBarLayouts[sel].Label));
        button.Click += (s, e) => ShowLayoutMenu(button);
        _layoutSwitchHost.Child = button;
    }

    /// <summary>The layout switch's menu: the three layouts, the current one ticked, each with its one-line description.</summary>
    private void ShowLayoutMenu(FrameworkElement anchor)
    {
        var menu = new MenuFlyout();
        var current = CurrentMainLayout;
        foreach (var (layout, label, tip) in TopBarLayouts)
        {
            var item = new RadioMenuFlyoutItem { Text = label, GroupName = "RhiLayout", IsChecked = layout == current };
            ToolTipService.SetToolTip(item, L(tip));
            var chosen = layout;
            item.Click += (s, e) => SetMainLayout(chosen);
            menu.Items.Add(item);
        }
        menu.ShowAt(anchor, new FlyoutShowOptions { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight });
    }

    /// <summary>Saves and applies a layout (the top bar switch).</summary>
    internal void SetMainLayout(MainLayout layout)
    {
        var chosen = layout.ToString();
        if (string.Equals(ViewModel.Settings.MainLayout, chosen, StringComparison.Ordinal)) return;
        ViewModel.Settings.MainLayout = chosen;
        ViewModel.SaveSettingsPublic();
        ApplyMainLayout();
        RefreshTabsChrome();
    }

    private void ShowHelpMenu(FrameworkElement anchor)
    {
        var menu = new MenuFlyout();
        void Add(string text, RoutedEventHandler h)
        {
            var i = new MenuFlyoutItem { Text = text };
            i.Click += h;
            menu.Items.Add(i);
        }
        Add(L("Quick Start"), (s, e) => FaqButton_Click(FaqBtn, e));
        Add(L("Guide"), (s, e) => SupportGuide_Click(s, e));
        Add("Discord", (s, e) => SupportDiscord_Click(s, e));
        menu.Items.Add(new MenuFlyoutSeparator());
        Add("RenoDX Wiki", (s, e) => LinkRenoDxWiki_Click(s, e));
        Add("Luma Wiki", (s, e) => LinkLumaWiki_Click(s, e));
        Add("RHI GitHub", (s, e) => LinkRhiGithub_Click(s, e));
        Add("ReLimiter GitHub", (s, e) => LinkReLimiterGithub_Click(s, e));
        menu.Items.Add(new MenuFlyoutSeparator());
        Add(L("Patch notes"), (s, e) => PatchNotesLink_Click(s, e));
        Add(L("Message of the day"), (s, e) => MotdButton_Click(s, e));
        Add(L("Update log"), (s, e) => UpdateLogButton_Click(UpdateLogBtn, e));
        Add(L("About"), (s, e) => AboutButton_Click(s, e));
        Add(L("Donate"), (s, e) => DonateButton_Click(DonateBtn, e));
        menu.ShowAt(anchor, new FlyoutShowOptions { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight });
    }

    private void ShowTabsTopBar(bool tabs)
    {
        if (_xamlTopBar == null || _tabsTopBar == null) return;
        if (_xamlTopBarContent != null) _xamlTopBarContent.Visibility = tabs ? Visibility.Collapsed : Visibility.Visible;
        _tabsTopBar.Visibility = tabs ? Visibility.Visible : Visibility.Collapsed;
        if (tabs)
        {
            _xamlTopBar.Background = TabsTheme.B(TabsTheme.PanelBg);
            _xamlTopBar.BorderBrush = TabsTheme.B(TabsTheme.CardBorder);
            SetTopBarPadding(new Thickness(20, 12, 20, 12));
        }
        else if (_topBarClassic is { } c)
        {
            _xamlTopBar.Background = c.Bg;
            SetTopBarPadding(c.Pad);
            _xamlTopBar.BorderBrush = c.Border;
        }
    }

    // ── Sidebar ───────────────────────────────────────────────────────────────

    private static readonly (string Tag, string Label)[] MainFilters =
        { ("Detected", N("All")), ("Installed", N("Installed")), ("Favourites", N("Favourites")), ("Hidden", N("Hidden")) };

    private Button MainFilterButton(string tag) => tag switch
    {
        "Installed"  => FilterInstalled,
        "Favourites" => FilterFavourites,
        "Hidden"     => FilterHidden,
        _            => FilterDetected,
    };

    /// <summary>The Tabs game list (segmented main filter, Filters button by the counts) in every layout.</summary>
    private void ShowTabsSidebar()
    {
        if (_searchRow == null || _chipsRow == null || _countsRow == null) return;
        if (_mainFilterChips != null) _mainFilterChips.Visibility = Visibility.Collapsed;
        WrapEngineModChips();
        if (_segmentHost != null) _segmentHost.Visibility = Visibility.Visible;
        if (_filtersBtn != null) _filtersBtn.Visibility = Visibility.Visible;
        ApplySidebarColours();

        _searchRow.Padding = new Thickness(16, 16, 16, 6);
        _chipsRow.BorderThickness = new Thickness(0);
        _chipsRow.Padding = new Thickness(16, 6, 16, 6);
        _countsRow.Padding = new Thickness(16, 6, 16, 8);
    }

    /// <summary>
    /// The engine / mod chips (Unreal … Luma) are a single XAML row, so on a narrow game list the
    /// last chip was cut off. Moves them into a WrapPanel (once) so they flow onto a second line.
    /// </summary>
    private void WrapEngineModChips()
    {
        if (FilterUnreal.Parent is not StackPanel row || row.Parent is not Panel outer) return;
        int idx = outer.Children.IndexOf(row);
        if (idx < 0) return;
        var chips = row.Children.ToList();
        row.Children.Clear(); // a control can only have one parent
        var wrap = new Controls.WrapPanel { HorizontalSpacing = 4, VerticalSpacing = 4 };
        foreach (var chip in chips) wrap.Children.Add(chip);
        outer.Children.RemoveAt(idx);
        outer.Children.Insert(idx, wrap);
    }

    /// <summary>The game list's Tabs colours, used in every layout.</summary>
    private void ApplySidebarColours()
    {
        // Spotlight with "No background" on: the strip shows the page colour behind it
        bool plain = _spotlightOn && ViewModel.Settings.SpotlightShelfPlain;
        Brush panel = plain ? new SolidColorBrush(Microsoft.UI.Colors.Transparent) : TabsTheme.B(TabsTheme.PanelBg);
        if (_sidebar != null)
        {
            _sidebar.Background = PageList ? new SolidColorBrush(Microsoft.UI.Colors.Transparent) : panel;
            _sidebar.BorderBrush = TabsTheme.B(TabsTheme.CardBorder);
        }
        if (_pageGamesBox != null)
        {
            _pageGamesBox.Background = panel;
            _pageGamesBox.BorderBrush = plain ? new SolidColorBrush(Microsoft.UI.Colors.Transparent) : TabsTheme.B(TabsTheme.CardBorder);
        }
        // Game list rows: mockup selection (#1A2336 with an accent ring) and hover (#151C29).
        // Read by list items when they're created, so rows already shown pick it up as they refresh.
        var r = GameList.Resources;
        TabsTheme.SetResource(r, "ListViewItemBackgroundSelected", TabsTheme.B("#1A2336"));
        TabsTheme.SetResource(r, "ListViewItemBackgroundSelectedPointerOver", TabsTheme.B("#1E2840"));
        TabsTheme.SetResource(r, "ListViewItemBackgroundSelectedPressed", TabsTheme.B("#1A2336"));
        TabsTheme.SetResource(r, "ListViewItemBackgroundPointerOver", TabsTheme.B(TabsTheme.RowHover));
        TabsTheme.SetResource(r, "ListViewItemSelectionIndicatorBrush", TabsTheme.B(TabsTheme.Accent));

        foreach (var row in new[] { _searchRow, _chipsRow, _countsRow })
        {
            if (row == null) continue;
            row.Background = panel;
            if (row.BorderThickness != default) row.BorderBrush = TabsTheme.B(TabsTheme.CardBorder);
        }
    }

    private void RefreshSidebar()
    {
        if (_segmentHost == null || _filtersBtn == null || _chipsRow == null) return;
        var active = ViewModel.ActiveFilters;
        int sel = Array.FindIndex(MainFilters, f => active.Contains(f.Tag));
        if (sel < 0) sel = 0;
        // A collection replaces the main filter: no segment is selected while one is shown
        if (ViewModel.ActiveCollectionName != null) sel = -1;
        var key = string.Join(",", active.OrderBy(x => x)) + "|" + sel;
        if (_segmentHost.Tag as string != key)
        {
            _segmentHost.Tag = key;
            _segmentHost.Child = TabsTheme.MakeSegmented(MainFilters.Select(f => L(f.Label)).ToList(), sel,
                i => Filter_Click(MainFilterButton(MainFilters[i].Tag), new RoutedEventArgs()),
                track: TabsTheme.Card);
        }
        int extra = active.Count(f => !MainFilters.Any(m => m.Tag == f));
        _filtersBtn.Content = MakeFiltersLabel(extra, iconOnly: _spotlightOn);
        ToolTipService.SetToolTip(_filtersBtn, extra > 0
            ? L("Filters ({0} on): engine and mod filters, and your saved searches", extra)
            : L("Filters: engine and mod filters, and your saved searches"));
        // Spotlight shows the chips in a flyout unless "Always show filters" is ticked (MainWindow.SpotlightFilters.cs)
        bool showChips = _spotlightOn ? ViewModel.Settings.SpotlightFiltersAlwaysVisible : _filtersOpen;
        _chipsRow.Visibility = showChips ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Filter icon + "Filters"; Spotlight shows the icon only (and the count when filters are on).</summary>
    private static StackPanel MakeFiltersLabel(int extra, bool iconOnly)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        sp.Children.Add(TabsTheme.Icon("", iconOnly ? 14 : 12)); // filter
        if (!iconOnly || extra > 0)
            sp.Children.Add(new TextBlock
            {
                Text = iconOnly ? extra.ToString() : extra > 0 ? L("Filters ({0})", extra) : L("Filters"),
                VerticalAlignment = VerticalAlignment.Center,
            });
        return sp;
    }

    // ── Footer ────────────────────────────────────────────────────────────────

    private void ShowTabsFooter(bool tabs)
    {
        if (_footer == null) return;
        if (tabs)
        {
            _footer.Background = TabsTheme.B(TabsTheme.PanelBg);
            _footer.BorderBrush = TabsTheme.B(TabsTheme.CardBorder);
        }
        else if (_footerClassic is { } c)
        {
            _footer.Background = c.Bg;
            _footer.BorderBrush = c.Border;
        }
    }

    // ── State ─────────────────────────────────────────────────────────────────

    private void RefreshTabsChromeSoon()
    {
        if (_chromeRefreshQueued) return;
        _chromeRefreshQueued = true;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            _chromeRefreshQueued = false;
            if (_tabsChromeBuilt) RefreshTabsChrome();
        });
    }

    private int _lastUpdateCount = -1;
    private string _lastUpdateList = "";
    private bool _updateCountDirty = true;

    private void RefreshTabsChrome()
    {
        if (!_tabsChromeBuilt) return;
        try
        {
            if (_settingsGear != null)
            {
                // Lit while Settings is open (set directly: hover colours are fixed at template load)
                bool onSettings = ViewModel.CurrentPage == AppPage.Settings;
                _settingsGear.Background  = TabsTheme.B(onSettings ? "#22304A" : TabsTheme.IconButton.Bg);
                _settingsGear.BorderBrush = TabsTheme.B(onSettings ? TabsTheme.Accent : TabsTheme.IconButton.Border);
                _settingsGear.Foreground  = TabsTheme.B(onSettings ? TabsTheme.TextPrimary : TabsTheme.IconButton.Fg);
                ToolTipService.SetToolTip(_settingsGear, onSettings ? L("Back to your games") : L("Settings"));
            }
            if (_navModsNew != null) _navModsNew.Visibility = NewModsBtn.Visibility;
            RefreshZeroHookNavItem();
            RefreshLayoutSwitch();

            if (_checkedText != null)
                _checkedText.Text = DateTime.TryParse(ViewModel.Settings.LastUpdateCheckUtc, null,
                    System.Globalization.DateTimeStyles.RoundtripKind, out var last)
                    ? L("Checked {0}", Ago(DateTime.UtcNow - last.ToUniversalTime()))
                    : "";

            int count = _lastUpdateCount;
            string list = _lastUpdateList;
            if (_updateCountDirty || _lastUpdateCount < 0)
            {
                var items = ViewModel.UpdateAllItems().ToList();
                count = items.Select(i => i.Card).Distinct().Count();
                list = UpdateAllList.Describe(items);
                _updateCountDirty = false;
            }
            if ((count != _lastUpdateCount || list != _lastUpdateList) && _updateAllHost != null)
            {
                _updateAllHost.Children.Clear();
                _updateAllHost.Children.Add(MakeUpdateAllButton(count, list));
                _lastUpdateCount = count; // only once it's shown, so a failure retries next time
                _lastUpdateList = list;
            }
            RefreshSidebar();
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.RefreshTabsChrome] {ex.GetType().Name}: {ex.Message} | {ex.StackTrace}");
        }
    }

    private static string Ago(TimeSpan t)
    {
        if (t.TotalMinutes < 1) return L("just now");
        if (t.TotalMinutes < 60) return L("{0}m ago", (int)t.TotalMinutes);
        if (t.TotalHours < 24) return L("{0}h {1}m ago", (int)t.TotalHours, (int)t.Minutes);
        return L("{0}d ago", (int)t.TotalDays);
    }

    /// <summary>Update All: purple with a count when there's something to update, else "All up to date".</summary>
    private Button MakeUpdateAllButton(int count, string list)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        Button b;
        if (count > 0)
        {
            sp.Children.Add(new TextBlock { Text = L("Update All"), VerticalAlignment = VerticalAlignment.Center });
            sp.Children.Add(new Border
            {
                Padding = new Thickness(8, 1, 8, 1), CornerRadius = new CornerRadius(6),
                Background = TabsTheme.B("#4A3A7A"), VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = count.ToString(), FontSize = 12, Foreground = TabsTheme.B("#F1E9FF") },
            });
            b = new Button { Content = sp, Padding = new Thickness(16, 0, 16, 0) };
            TabsTheme.Apply(b, TabsTheme.PurpleButton, height: 38, fontSize: 14);
            b.Click += (s, e) => UpdateAllButton_Click(UpdateBtn, e);
            ToolTipService.SetToolTip(b, L("Updates for:") + "\n" + list);
        }
        else
        {
            var tick = TabsTheme.Icon("", 13); // checkmark
            tick.Foreground = TabsTheme.B("#5ECB7D");
            sp.Children.Add(tick);
            sp.Children.Add(new TextBlock { Text = L("All up to date"), VerticalAlignment = VerticalAlignment.Center });
            b = new Button { Content = sp, Padding = new Thickness(16, 0, 16, 0), IsEnabled = false };
            TabsTheme.Apply(b, new TabsTheme.Look("#121824", "#263042", TabsTheme.TextMuted, "#121824", true), height: 38, fontSize: 14);
        }
        return b;
    }
}
