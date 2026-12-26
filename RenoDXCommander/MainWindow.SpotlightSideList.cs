// MainWindow.SpotlightSideList.cs -- Spotlight: the games list as a panel on the left or right of the game page.
// The covers are a grid that scrolls up and down; dragging the panel's edge adds or removes whole columns and
// never changes the covers' size (that's "Cover size" in the list's cog). The sums are in SpotlightListLayout.
// Above / below the page is ArrangeStrip in MainWindow.SpotlightChrome.cs.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using RenoDXCommander.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    private const double TileMargin = 8;       // item margin 4,0,4,0
    private const double GridTileExtra = 42;   // the name under the cover, and the gap to the next row

    private ResizeGrip? _sideListGrip;
    private Border? _pageGamesBox;             // SpotlightListPosition.Page: card frame hosting _sidebar inside BlockPanel
    private bool _shelfIsGrid;                 // the shape _shelf was built in
    private bool _shelfEventsHooked;
    private int _sideColumns;                  // the columns shown now (fewer than saved in a narrow window)

    /// <summary>Spotlight with the games list on the left or right of the page.</summary>
    private bool SideList => _spotlightOn && ViewModel.Settings.SpotlightListAtSide;
    private bool SideListRight => ViewModel.Settings.SpotlightListPosition == SpotlightListPosition.Right;
    /// <summary>Spotlight with the games list as a movable, resizable box inside the game page.</summary>
    private bool PageList => _spotlightOn && ViewModel.Settings.SpotlightListInPage;
    /// <summary>Spotlight with the games list rendered as a vertical cover grid (side panel or page box).</summary>
    private bool GridList => _spotlightOn && ViewModel.Settings.SpotlightListUsesGrid;
    internal Border? PageGamesBox => _pageGamesBox;
    private double CoverSlot => TileWidth + TileMargin;

    private string ShelfPanelXaml() => _shelfIsGrid
        ? FormattableString.Invariant($"<ItemsWrapGrid Orientation='Horizontal' CacheLength='1' AreStickyGroupHeadersEnabled='False' ItemWidth='{CoverSlot}' ItemHeight='{CoverHeight + GridTileExtra}'/>")
        : "<ItemsStackPanel Orientation='Horizontal'/>";

    /// <summary>Takes the covers out of the window; EnsureShelf builds them again in the other shape.</summary>
    private void DropShelf()
    {
        if (_shelf == null) return;
        var old = _shelf;
        _shelfSyncing = true; // emptying the old list isn't the user deselecting the game
        try
        {
            foreach (var t in _shelfTiles)
            {
                WatchCard(t, null);
                t.Image.ImageSource = null;
            }
            _shelfTiles.Clear();
            if (VisualTreeHelper.GetParent(old) is Panel host) host.Children.Remove(old);
            old.ItemsSource = null;
        }
        finally { _shelfSyncing = false; }
        _shelf = null;
        _shelfGroups = null;
        // All of these belong to the old list's ScrollViewer and items panel
        _shelfWheelHooked = false;
        _shelfDragScroller = null;
        _shelfDragPointer = null;
        _shelfDragging = false;
        _shelfScroller = null;
        _shelfBringHooked = false;
        _savedShelfOffset = null;
    }

    /// <summary>The header rows stacked as in the other layouts: search, switch, collections, then Filters and counts.</summary>
    private void ArrangeStackedHeader()
    {
        if (_searchRow == null || _countsRow == null) return;
        if (_searchRowStack != null)
        {
            _searchRowStack.Orientation = Orientation.Vertical;
            _searchRowStack.Spacing = 12;
            if (_searchRowStack.Children.FirstOrDefault() is FrameworkElement search) search.Width = double.NaN;
            _searchRowStack.HorizontalAlignment = HorizontalAlignment.Stretch;
        }
        if (_segmentHost != null) _segmentHost.Width = double.NaN;
        PlaceFiltersButton(inStrip: false);
        Grid.SetRow(_searchRow, 0);
        if (_chipsRow != null) Grid.SetRow(_chipsRow, 1);
        Grid.SetRow(_countsRow, 2);
        _countsRow.HorizontalAlignment = HorizontalAlignment.Stretch;
        _countsRow.VerticalAlignment = VerticalAlignment.Stretch;
        ShowTabsSidebar(); // the paddings
    }

    /// <summary>Moves <c>_sidebar</c> back out of <c>_pageGamesBox</c> into <c>GameViewPanel</c> when leaving Page mode.</summary>
    private void DetachSidebarFromPageBox()
    {
        if (_sidebar == null) return;
        if (_pageGamesBox != null && ReferenceEquals(_pageGamesBox.Child, _sidebar))
        {
            _pageGamesBox.Child = null;
            if (!GameViewPanel.Children.Contains(_sidebar))
                GameViewPanel.Children.Insert(0, _sidebar);
            _sidebar.ClearValue(FrameworkElement.WidthProperty);
            _sidebar.ClearValue(FrameworkElement.HorizontalAlignmentProperty);
            _sidebar.ClearValue(FrameworkElement.VerticalAlignmentProperty);
        }
    }

    private void ArrangePageList()
    {
        if (_sidebar == null || _contentColumn == null) return;
        if (_pageGamesBox == null)
        {
            _pageGamesBox = new Border
            {
                CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(1),
                Background = TabsTheme.B(TabsTheme.PanelBg),
                BorderBrush = TabsTheme.B(TabsTheme.CardBorder),
            };
        }

        if (GameViewPanel.Children.Contains(_sidebar))
            GameViewPanel.Children.Remove(_sidebar);
        if (!ReferenceEquals(_pageGamesBox.Child, _sidebar))
            _pageGamesBox.Child = _sidebar;

        var gv = GameViewPanel;
        if (gv.RowDefinitions.Count == 2)
        {
            gv.RowDefinitions[0].Height = GridLength.Auto;
            gv.RowDefinitions[1].Height = new GridLength(1, GridUnitType.Star);
        }
        Grid.SetRow(_contentColumn, 0); Grid.SetRowSpan(_contentColumn, 2);
        Grid.SetColumn(_contentColumn, 0); Grid.SetColumnSpan(_contentColumn, 2);

        _sidebar.BorderThickness = new Thickness(0);
        _sidebar.Width = double.NaN;
        _sidebar.HorizontalAlignment = HorizontalAlignment.Stretch;
        _sidebar.VerticalAlignment = VerticalAlignment.Stretch;

        ArrangeStackedHeader();
        PlaceCollectionsHost();
        if (_shelf != null)
        {
            Grid.SetRow(_shelf, 3);
            _shelf.Padding = new Thickness(10, 4, 10, 10);
        }
        if (_coverGrip != null) _coverGrip.Visibility = Visibility.Collapsed;
        if (_sideListGrip != null) _sideListGrip.Visibility = Visibility.Collapsed;
        ApplyGameListWidth();
    }

    private void ArrangeSideList()
    {
        DetachSidebarFromPageBox();
        int listCol = SideListRight ? 1 : 0;
        Grid.SetRow(_sidebar, 0); Grid.SetRowSpan(_sidebar, 2); Grid.SetColumn(_sidebar, listCol); Grid.SetColumnSpan(_sidebar, 1);
        Grid.SetRow(_contentColumn, 0); Grid.SetRowSpan(_contentColumn, 2); Grid.SetColumn(_contentColumn, 1 - listCol); Grid.SetColumnSpan(_contentColumn, 1);
        _sidebar!.BorderThickness = SideListRight ? new Thickness(1, 0, 0, 0) : new Thickness(0, 0, 1, 0);
        ArrangeStackedHeader();
        PlaceCollectionsHost();
        if (_shelf != null) Grid.SetRow(_shelf, 3);
        if (_coverGrip != null) _coverGrip.Visibility = Visibility.Collapsed;
        EnsureSideListGrip();
        ApplySideListWidth();
    }

    private void EnsureSideListGrip()
    {
        if (_sideListGrip == null)
        {
            _sideListGrip = new ResizeGrip(8, horizontal: true) { Reference = () => LayoutRoot };
            ToolTipService.SetToolTip(_sideListGrip, L("Drag to show more or fewer games side by side. Double-click to reset."));
            Grid.SetRowSpan(_sideListGrip, 2);
            double startWidth = 0;
            _sideListGrip.DragStarted += () => startWidth = _sidebar?.ActualWidth ?? 0;
            _sideListGrip.DragDelta += dx =>
            {
                if (startWidth <= 0) return;
                // The edge faces the page: dragging into the page makes the list wider
                int wanted = SpotlightListLayout.ColumnsAt((startWidth + (SideListRight ? -dx : dx)) / ListScale, CoverSlot);
                SetListColumns(ColumnsThatFit(wanted));
            };
            _sideListGrip.DragCompleted += () =>
            {
                ViewModel.SaveSettingsPublic();
                CrashReporter.Log($"[MainWindow.SideList] {_sideColumns} cover(s) side by side");
            };
            _sideListGrip.Reset += () =>
            {
                SetListColumns(SpotlightListLayout.DefaultColumns);
                ViewModel.SaveSettingsPublic();
                CrashReporter.Log("[MainWindow.SideList] Columns reset");
            };
            GameViewPanel.Children.Add(_sideListGrip);
        }
        Grid.SetColumn(_sideListGrip, SideListRight ? 1 : 0);
        _sideListGrip.HorizontalAlignment = SideListRight ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        _sideListGrip.Margin = SideListRight ? new Thickness(-4, 0, 0, 0) : new Thickness(0, 0, -4, 0); // straddles the edge
        _sideListGrip.Visibility = Visibility.Visible;
    }

    private int ColumnsThatFit(int wanted) => SpotlightListLayout.ColumnsFor(wanted, GameViewPanel.ActualWidth / ListScale,
        CoverSlot, SpotlightListLayout.MinPageWidth / ListScale);

    private void SetListColumns(int columns)
    {
        if (columns == ViewModel.Settings.SpotlightListColumns && columns == _sideColumns) return;
        ViewModel.Settings.SpotlightListColumns = columns;
        ApplySideListWidth();
    }

    /// <summary>
    /// Sizes the panel to a whole number of columns (as far as the window has room) and gives the page the rest.
    /// When the number of columns changes, the selected game stays in view if it was; else the game at the top stays there.
    /// </summary>
    private void ApplySideListWidth()
    {
        if (!SideList || GameViewPanel.ColumnDefinitions.Count < 2) return;
        try
        {
            int columns = ColumnsThatFit(ViewModel.Settings.SpotlightListColumns);
            double width = SpotlightListLayout.WidthFor(columns, CoverSlot); // in the list's own units, before its size
            double shown = Math.Ceiling(width * ListScale);
            int listCol = SideListRight ? 1 : 0;
            var listDef = GameViewPanel.ColumnDefinitions[listCol];
            var pageDef = GameViewPanel.ColumnDefinitions[1 - listCol];
            if (!pageDef.Width.IsStar) pageDef.Width = new GridLength(1, GridUnitType.Star);
            if (!listDef.Width.IsAbsolute || Math.Abs(listDef.Width.Value - shown) >= 0.5) listDef.Width = new GridLength(shown);

            if (_shelf == null || !_shelfIsGrid) return;
            // Covers too few to fill the narrowest list: centred in it
            double spare = width - columns * CoverSlot - SpotlightListLayout.PadLeft - SpotlightListLayout.PadRight;
            double left = SpotlightListLayout.PadLeft + Math.Max(0, Math.Floor(spare / 2));
            if (Math.Abs(_shelf.Padding.Left - left) > 0.5) _shelf.Padding = new Thickness(left, 6, 4, 10);
            if (_shelf.ItemsPanelRoot is not ItemsWrapGrid grid) return; // not loaded yet: its Loaded calls this again
            if (grid.ItemWidth != CoverSlot) grid.ItemWidth = CoverSlot;
            if (grid.ItemHeight != CoverHeight + GridTileExtra) grid.ItemHeight = CoverHeight + GridTileExtra;
            if (grid.MaximumRowsOrColumns != columns)
            {
                int first = grid.FirstVisibleIndex, last = grid.LastVisibleIndex, selected = _shelf.SelectedIndex;
                grid.MaximumRowsOrColumns = columns;
                _sideColumns = columns;
                bool keepSelected = first >= 0 && selected >= first && selected <= last;
                int keep = keepSelected ? selected : first;
                if (keep > 0 && keep < ViewModel.DisplayedGames.Count)
                {
                    var game = ViewModel.DisplayedGames[keep];
                    AfterLayout(() =>
                    {
                        if (_shelfIsGrid) _shelf?.ScrollIntoView(game, keepSelected ? ScrollIntoViewAlignment.Default : ScrollIntoViewAlignment.Leading);
                    });
                }
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.ApplySideListWidth] {ex.GetType().Name}: {ex.Message}");
        }
    }

    // ── The cog's menu ────────────────────────────────────────────────────────

    private void AddListPositionItems(IList<MenuFlyoutItemBase> items)
    {
        MenuFlyoutSubItem Choice<T>(string text, (string Label, T Value)[] options, Func<T, bool> isOn, Action<T> pick)
        {
            var sub = new MenuFlyoutSubItem { Text = text };
            foreach (var (label, value) in options)
            {
                var item = new RadioMenuFlyoutItem { Text = label, GroupName = text, IsChecked = isOn(value) };
                item.Click += (s, e) => pick(value);
                sub.Items.Add(item);
            }
            items.Add(sub);
            return sub;
        }
        var settings = ViewModel.Settings;
        Choice(L("Games list"), new[]
        {
            (L("Above the game page"), SpotlightListPosition.Top),
            (L("Below the game page"), SpotlightListPosition.Bottom),
            (L("Left of the game page"), SpotlightListPosition.Left),
            (L("Right of the game page"), SpotlightListPosition.Right),
            (L("On the page (movable)"), SpotlightListPosition.Page),
        }, v => v == settings.SpotlightListPosition, SetListPosition);
        if (SideList)
            Choice(L("Game page"), new[]
            {
                (L("Centred"), SpotlightPageAlign.Center),
                (L("On the left"), SpotlightPageAlign.Left),
                (L("On the right"), SpotlightPageAlign.Right),
            }, v => v == settings.SpotlightPageAlign, SetPageAlign);
        Choice(L("Cover size"), new[]
        {
            (L("Small"), CoverScaleSmall),
            (L("Medium (default)"), 1.0),
            (L("Large"), CoverScaleLarge),
        }, v => Math.Abs(v - CoverScale) < 0.005, SetCoverScale);
        Choice(L("Slide-out panel"), new[]
        {
            (L("From the left"), true),
            (L("From the right"), false),
        }, v => v == settings.SpotlightPanelLeft, left =>
        {
            settings.SpotlightPanelLeft = left;
            ViewModel.SaveSettingsPublic();
            CrashReporter.Log($"[MainWindow.PanelSide] Slide-out panel: {(left ? "left" : "right")}");
            _detailPanelBuilder.Layout.ApplyPanelSide();
        });
        // Cards that stay beside the game page
        var cards = new MenuFlyoutSubItem { Text = L("Cards") };
        foreach (var key in DetailLayoutHost.CardKeys)
        {
            bool available = _detailPanelBuilder.Layout.CardAvailable(key);
            var item = new ToggleMenuFlyoutItem
            {
                Text = available ? DetailLayoutHost.CardTitle(key) : L("{0} (turned off in Settings)", DetailLayoutHost.CardTitle(key)),
                IsChecked = _detailPanelBuilder.Layout.HasCard(key),
                IsEnabled = available,
            };
            item.Click += (s, e) => _detailPanelBuilder.Layout.SetCard(key, item.IsChecked);
            cards.Items.Add(item);
        }
        items.Add(cards);
        // Spotlight window background (Off / Background bleed / Fullscreen background)
        var bgMenu = new MenuFlyoutSubItem { Text = L("Background") };
        void AddBgOption(string label, string modeValue)
        {
            var opt = new ToggleMenuFlyoutItem
            {
                Text = label,
                IsChecked = string.Equals(settings.SpotlightBackdropMode, modeValue, StringComparison.OrdinalIgnoreCase),
            };
            opt.Click += (s, e) =>
            {
                ViewModel.Settings.SpotlightBackdropMode = modeValue;
                ViewModel.SaveSettingsPublic();
                ApplySpotlightBackdrop();
            };
            bgMenu.Items.Add(opt);
        }
        AddBgOption(L("Off"), "Off");
        AddBgOption(L("Background bleed"), "Bleed");
        AddBgOption(L("Fullscreen background"), "Fullscreen");
        var bgCustomMode = new ToggleMenuFlyoutItem
        {
            Text = L("Custom image"),
            IsChecked = string.Equals(settings.SpotlightBackdropMode, "Custom", StringComparison.OrdinalIgnoreCase),
        };
        bgCustomMode.Click += (s, e) =>
        {
            if (string.IsNullOrWhiteSpace(ViewModel.Settings.SpotlightBackdropCustomPath)
                || !File.Exists(ViewModel.Settings.SpotlightBackdropCustomPath))
            {
                _ = PickSpotlightCustomBackgroundAsync();
                return;
            }
            ViewModel.Settings.SpotlightBackdropMode = "Custom";
            ViewModel.SaveSettingsPublic();
            ApplySpotlightBackdrop();
        };
        bgMenu.Items.Add(bgCustomMode);
        bgMenu.Items.Add(new MenuFlyoutSeparator());
        var bgPickFile = new MenuFlyoutItem { Text = L("Choose custom image...") };
        bgPickFile.Click += (s, e) => _ = PickSpotlightCustomBackgroundAsync();
        bgMenu.Items.Add(bgPickFile);
        if (string.Equals(settings.SpotlightBackdropMode, "Custom", StringComparison.OrdinalIgnoreCase))
        {
            var bgHideHero = new ToggleMenuFlyoutItem
            {
                Text = L("Hide hero banner art"),
                IsChecked = settings.SpotlightBackdropCustomHideHero,
            };
            bgHideHero.Click += (s, e) =>
            {
                ViewModel.Settings.SpotlightBackdropCustomHideHero = bgHideHero.IsChecked;
                ViewModel.SaveSettingsPublic();
                ApplySpotlightBackdrop();
            };
            bgMenu.Items.Add(bgHideHero);
        }
        var bgTransparentBars = new ToggleMenuFlyoutItem
        {
            Text = L("Transparent top & bottom bars"),
            IsChecked = settings.SpotlightTransparentBars,
        };
        bgTransparentBars.Click += (s, e) =>
        {
            ViewModel.Settings.SpotlightTransparentBars = bgTransparentBars.IsChecked;
            ViewModel.SaveSettingsPublic();
            ApplySpotlightBackdrop();
        };
        bgMenu.Items.Add(bgTransparentBars);

        var bgTransparentPanels = new ToggleMenuFlyoutItem
        {
            Text = L("Transparent side panels"),
            IsChecked = settings.SpotlightTransparentSidePanels,
        };
        bgTransparentPanels.Click += (s, e) =>
        {
            ViewModel.Settings.SpotlightTransparentSidePanels = bgTransparentPanels.IsChecked;
            ViewModel.SaveSettingsPublic();
            ApplySpotlightBackdrop();
        };
        bgMenu.Items.Add(bgTransparentPanels);

        var bgCustom = new MenuFlyoutItem { Text = L("Brightness & card opacity...") };
        bgCustom.Click += (s, e) => _ = ShowSpotlightBackdropDialogAsync();
        bgMenu.Items.Add(bgCustom);
        items.Add(bgMenu);

        var hideScrollItem = new ToggleMenuFlyoutItem
        {
            Text = L("Hide scrollbars"),
            IsChecked = settings.HideMainScrollbars,
        };
        ToolTipService.SetToolTip(hideScrollItem, L("Hides visible scrollbars in the main view, cards and side panels while keeping mouse-wheel and touch scrolling active."));
        hideScrollItem.Click += (s, e) =>
        {
            ViewModel.Settings.HideMainScrollbars = hideScrollItem.IsChecked;
            ViewModel.SaveSettingsPublic();
            ApplyHideScrollbars();
        };
        items.Add(hideScrollItem);

        if (ViewModel.SelectedGame != null)
        {
            var edit = new MenuFlyoutItem { Text = L("Edit layout") };
            ToolTipService.SetToolTip(edit, L("Move the sections of the game page, change their size, or hide them"));
            edit.Click += (s, e) =>
            {
                bool pad = _padHints?.Visibility == Visibility.Visible;
                _detailPanelBuilder.Layout.SetEditing(true);
                if (pad) AfterLayout(() => AfterLayout(() => _detailPanelBuilder.Layout.FocusCover(null)));
            };
            items.Add(edit);
        }

        // Saved Spotlight layouts: save current, load any saved layout, or delete one
        var savedMenu = new MenuFlyoutSubItem { Text = L("Saved layouts") };
        var saveItem = new MenuFlyoutItem { Text = L("Save current layout...") };
        saveItem.Click += (s, e) => _ = SaveCurrentSpotlightLayoutAsync();
        savedMenu.Items.Add(saveItem);

        var savedList = settings.SavedSpotlightLayouts;
        if (savedList.Count > 0)
        {
            savedMenu.Items.Add(new MenuFlyoutSeparator());
            foreach (var preset in savedList)
            {
                var captured = preset;
                var loadItem = new MenuFlyoutItem { Text = captured.Name };
                loadItem.Click += (s, e) => LoadSavedSpotlightLayout(captured);
                savedMenu.Items.Add(loadItem);
            }

            savedMenu.Items.Add(new MenuFlyoutSeparator());
            var deleteMenu = new MenuFlyoutSubItem { Text = L("Delete layout") };
            foreach (var preset in savedList)
            {
                var capturedName = preset.Name;
                var delItem = new MenuFlyoutItem { Text = capturedName };
                delItem.Click += (s, e) =>
                {
                    if (SavedSpotlightLayouts.Remove(ViewModel.Settings.SavedSpotlightLayouts, capturedName))
                    {
                        ViewModel.SaveSettingsPublic();
                        CrashReporter.Log($"[MainWindow.SavedLayouts] Deleted layout '{capturedName}'");
                    }
                };
                deleteMenu.Items.Add(delItem);
            }
            savedMenu.Items.Add(deleteMenu);
        }
        items.Add(savedMenu);
    }

    private async Task SaveCurrentSpotlightLayoutAsync()
    {
        try
        {
            var nameBox = new TextBox
            {
                PlaceholderText = L("Layout name..."),
                MaxLength = SavedSpotlightLayouts.MaxNameLength,
            };
            var dialog = new ContentDialog
            {
                Title = L("Save Spotlight layout"),
                Content = nameBox,
                PrimaryButtonText = L("Save"),
                CloseButtonText = L("Cancel"),
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = Content.XamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };
            var result = await DialogService.ShowSafeAsync(dialog);
            if (result != ContentDialogResult.Primary) return;

            var name = SavedSpotlightLayouts.CleanName(nameBox.Text);
            if (string.IsNullOrEmpty(name)) return;

            var s = ViewModel.Settings;
            var entry = new SavedSpotlightLayout
            {
                Name = name,
                PageLayout = s.SpotlightPageLayout,
                Cards = s.SpotlightCards,
                ListPosition = s.SpotlightListPosition.ToString(),
                PageAlign = s.SpotlightPageAlign.ToString(),
                ListColumns = s.SpotlightListColumns,
                CoverScale = s.SpotlightCoverScale,
                PageWidth = s.SpotlightPageWidth,
                HeroHeight = s.SpotlightHeroHeight,
                PanelLeft = s.SpotlightPanelLeft,
                ShelfPlain = s.SpotlightShelfPlain,
                FiltersAlwaysVisible = s.SpotlightFiltersAlwaysVisible,
                InlineComponents = s.SpotlightInlineComponents,
            };
            SavedSpotlightLayouts.Save(s.SavedSpotlightLayouts, entry);
            ViewModel.SaveSettingsPublic();
            CrashReporter.Log($"[MainWindow.SavedLayouts] Saved layout '{name}'");
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.SaveCurrentSpotlightLayoutAsync] Failed — {ex.Message}");
        }
    }

    private void LoadSavedSpotlightLayout(SavedSpotlightLayout preset)
    {
        try
        {
            var s = ViewModel.Settings;
            s.SpotlightPageLayout = preset.PageLayout ?? "";
            s.SpotlightCards = preset.Cards ?? "";
            s.SpotlightListPosition = SpotlightListLayout.ParsePosition(preset.ListPosition, oldAtBottom: false);
            if (Enum.TryParse<SpotlightPageAlign>(preset.PageAlign, true, out var align) && Enum.IsDefined(align))
                s.SpotlightPageAlign = align;
            if (preset.ListColumns > 0) s.SpotlightListColumns = preset.ListColumns;
            if (preset.CoverScale > 0) s.SpotlightCoverScale = preset.CoverScale;
            s.SpotlightPageWidth = preset.PageWidth;
            s.SpotlightHeroHeight = preset.HeroHeight;
            s.SpotlightPanelLeft = preset.PanelLeft;
            s.SpotlightShelfPlain = preset.ShelfPlain;
            s.SpotlightFiltersAlwaysVisible = preset.FiltersAlwaysVisible;
            s.SpotlightInlineComponents = preset.InlineComponents;

            ViewModel.SaveSettingsPublic();
            CrashReporter.Log($"[MainWindow.SavedLayouts] Loaded layout '{preset.Name}'");

            ApplySpotlightShelfPosition();
            _detailPanelBuilder.Layout.ApplyLoadedSpotlightLayout();
            RefreshTabsChrome();
            UpdateShelfCentering();
            SyncShelfFromList();
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.LoadSavedSpotlightLayout] Failed — {ex.Message}");
        }
    }

    private void SetListPosition(SpotlightListPosition position)
    {
        if (position == ViewModel.Settings.SpotlightListPosition) return;
        try
        {
            ViewModel.Settings.SpotlightListPosition = position;
            ViewModel.SaveSettingsPublic();
            CrashReporter.Log($"[MainWindow.SetListPosition] Games list: {position}");
            ApplySpotlightShelfPosition();
            UpdateShelfCentering();
            SyncShelfFromList();
            // Keep the cog focused (it moved) so a controller or keyboard user stays on it
            AfterLayout(() =>
            {
                if (_shelf != null && GameList.SelectedItem != null) _shelf.ScrollIntoView(GameList.SelectedItem);
                if (_shelfPositionBtn == null) return;
                if (_padHints?.Visibility == Visibility.Visible) PadFocus(_shelfPositionBtn);
                else _shelfPositionBtn.Focus(FocusState.Programmatic);
            });
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.SetListPosition] Failed — {ex.Message}");
        }
    }

    private void SetPageAlign(SpotlightPageAlign align)
    {
        ViewModel.Settings.SpotlightPageAlign = align;
        ViewModel.SaveSettingsPublic();
        CrashReporter.Log($"[MainWindow.SetPageAlign] Game page: {align}");
        UpdateDetailPanelWidth();
    }

    /// <summary>Where the game page sits: centred, except beside a side list when the user picked a side.</summary>
    private HorizontalAlignment PageAlignment() =>
        !SideList ? HorizontalAlignment.Center
        : ViewModel.Settings.SpotlightPageAlign switch
        {
            SpotlightPageAlign.Left => HorizontalAlignment.Left,
            SpotlightPageAlign.Right => HorizontalAlignment.Right,
            _ => HorizontalAlignment.Center,
        };

    // ── Controller ────────────────────────────────────────────────────────────

    /// <summary>Columns currently shown in the cover grid (works for both docked side list and movable in-page box).</summary>
    private int GridColumns()
    {
        if (SideList && _sideColumns > 0) return _sideColumns;
        if (_shelf != null && CoverSlot > 0)
        {
            double inner = Math.Max(0, _shelf.ActualWidth - _shelf.Padding.Left - _shelf.Padding.Right);
            int cols = (int)Math.Floor(inner / CoverSlot);
            if (cols > 0) return cols;
        }
        return Math.Max(1, _sideColumns);
    }

    /// <summary>
    /// Controller movement with the list at the side: the list (search, filters, covers) and the page are two
    /// columns. Up / Down stay in the column; going past the edge that faces the other one crosses over: from the
    /// list to Launch (or the nearest page section), from the page to the selected cover.
    /// </summary>
    private bool PadSideListMove(FocusNavigationDirection dir, DependencyObject focused, UIElement root)
    {
        var towardsPage = SideListRight ? FocusNavigationDirection.Left : FocusNavigationDirection.Right;
        void ToPage()
        {
            var layout = _detailPanelBuilder.Layout;
            if (layout.LaunchButton is { IsLoaded: true } launch)
            {
                layout.ScrollSectionIntoView(SpotlightPageLayout.Hero);
                PadFocus(launch);
            }
            else if (layout.OrderedSectionKeys().FirstOrDefault() is { } firstKey)
            {
                FocusSpotlightSection(firstKey);
            }
        }

        if (_shelf != null && IsWithin(focused, _shelf))
        {
            int dx = dir == FocusNavigationDirection.Left ? -1 : dir == FocusNavigationDirection.Right ? 1 : 0;
            int dy = dir == FocusNavigationDirection.Up ? -1 : dir == FocusNavigationDirection.Down ? 1 : 0;
            int at = _shelf.SelectedIndex;
            if (SpotlightListLayout.Step(at, ShelfGroupSizes, GridColumns(), dx, dy) is { } next)
                StepGame(next - at, focused);
            else if (dir == towardsPage) ToPage();
            else if (dir == FocusNavigationDirection.Up)
                // The row just above the covers: Filters, the cog
                if (_filtersBtn is { IsLoaded: true } filters) PadFocus(filters);
            return true;
        }
        if (_sidebar != null && IsWithin(focused, _sidebar))
            return PadRowMove(dir, focused, root, includeShelf: true, DetailScrollViewer, skip: new[] { _contentColumn },
                atEdge: d => { if (d == towardsPage) ToPage(); });
        return PadRowMove(dir, focused, root, includeShelf: false, DetailScrollViewer, skip: new[] { _sidebar });
    }

    /// <summary>
    /// Moves focus into a destination Spotlight section from the edge where focus came from,
    /// landing on the selected cover (for Games), Launch (for Hero), or the nearest edge control,
    /// and smoothly scrolling the destination section into view.
    /// </summary>
    private void FocusSectionFromEdge(FrameworkElement next, DependencyObject focused, FocusNavigationDirection dir, UIElement root)
    {
        var layout = _detailPanelBuilder.Layout;
        if (layout.SectionKeyOf(next) is { } nextKey)
            layout.ScrollSectionIntoView(nextKey);

        if (ReferenceEquals(next, _pageGamesBox))
        {
            FocusShelf();
            return;
        }

        var targets = CollectPadTargets(next, includeShelf: false, null);
        if (targets.Count == 0) return;

        var launch = targets.FirstOrDefault(t => ReferenceEquals(t.Element, layout.LaunchButton));
        if (launch != null)
        {
            PadFocus(launch.Element);
            return;
        }

        var from = focused is FrameworkElement fe && BoundsIn(root, fe) is { } f
            ? new Windows.Foundation.Point(f.X + f.Width / 2, f.Y + f.Height / 2)
            : default;
        double Away(PadTarget t)
        {
            if (BoundsIn(root, t.Element) is not { } b) return double.MaxValue;
            double x = Math.Max(0, Math.Max(b.Left - from.X, from.X - b.Right));
            double y = Math.Max(0, Math.Max(b.Top - from.Y, from.Y - b.Bottom));
            return dir is FocusNavigationDirection.Left or FocusNavigationDirection.Right ? y * 4 + x : x + y * 4;
        }
        PadFocus(targets.MinBy(Away)!.Element);
    }

    /// <summary>
    /// Controller with focus in one of the page's bespoke sections: moves inside it (including the cover grid
    /// when Games is placed on the page), and past any edge crosses cleanly into the nearest section in that
    /// direction with zero dead ends.
    /// </summary>
    private bool PadBlockMove(FocusNavigationDirection dir, DependencyObject focused, UIElement root)
    {
        var layout = _detailPanelBuilder.Layout;
        if (layout.SectionOf(focused) is not { } section) return false;

        // Movable Games list box on the page: step covers in the grid, and cross out at any grid edge
        if (ReferenceEquals(section, _pageGamesBox) && _shelf != null && IsWithin(focused, _shelf))
        {
            int dx = dir == FocusNavigationDirection.Left ? -1 : dir == FocusNavigationDirection.Right ? 1 : 0;
            int dy = dir == FocusNavigationDirection.Up ? -1 : dir == FocusNavigationDirection.Down ? 1 : 0;
            int at = _shelf.SelectedIndex;
            if (SpotlightListLayout.Step(at, ShelfGroupSizes, GridColumns(), dx, dy) is { } nextCover)
            {
                StepGame(nextCover - at, focused);
                return true;
            }
            if (dir == FocusNavigationDirection.Up)
            {
                if (_filtersBtn is { IsLoaded: true } filters) { PadFocus(filters); return true; }
            }
            if (layout.SectionBeside(section, dir) is { } nextBlock)
            {
                FocusSectionFromEdge(nextBlock, focused, dir, root);
                return true;
            }
            if (dir is FocusNavigationDirection.Up or FocusNavigationDirection.Down)
                PadRowMove(dir, focused, root, includeShelf: false, DetailScrollViewer,
                    skip: layout.Sections.Where(s => !ReferenceEquals(s, section)).ToList());
            return true;
        }

        bool isGamesBox = ReferenceEquals(section, _pageGamesBox);
        bool moved = PadRowMove(dir, focused, section, includeShelf: isGamesBox, null, atEdge: d =>
        {
            if (layout.SectionBeside(section, d) is { } next)
            {
                FocusSectionFromEdge(next, focused, d, root);
            }
            else if (d is FocusNavigationDirection.Left or FocusNavigationDirection.Right)
            {
                if (SideList && d == (SideListRight ? FocusNavigationDirection.Right : FocusNavigationDirection.Left))
                    FocusShelf();
            }
            else
            {
                PadRowMove(d, focused, root, includeShelf: !SideList && !PageList, DetailScrollViewer,
                    skip: layout.Sections.Where(s => !ReferenceEquals(s, section)).Append(SideList ? _sidebar : null).ToList());
            }
        }, edgeUpDown: true);
        return moved;
    }
}
