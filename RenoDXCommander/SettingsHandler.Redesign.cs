// SettingsHandler.Redesign.cs -- Redesigned Settings shell: grouped left sidebar, 16 focused
// single-category pages, Quick Settings home page, collapsible card headers, narrow-window
// category picker, and live search with breadcrumbs + auto-expand.
// Built 100% in C# (XAML constraint: no new x:Name / controls in MainWindow.xaml). Every existing
// XAML and C# card is moved intact into its new page so all handlers and rich controls stay live.

using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public partial class SettingsHandler
{
    private const double RedesignedNavWidth = 248;
    private const double RedesignedContentMaxWidth = 1040;
    private const double RedesignedNarrowBreakpoint = 840;
    private const string HomePageKey = "Home";

    private sealed record SettingsPageDef(string Key, string Group, string Title, string Subtitle);

    private sealed class CollapsibleCardState
    {
        public Border Card { get; }
        public Panel Body { get; }
        public TextBlock Chevron { get; }
        public bool IsCollapsed { get; set; }
        public CollapsibleCardState(Border card, Panel body, TextBlock chevron)
        {
            Card = card;
            Body = body;
            Chevron = chevron;
        }
    }

    private readonly Dictionary<string, Border> _navAccentBars = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<Border, CollapsibleCardState> _collapsibleCards = new();
    private ComboBox? _narrowPagePicker;
    private bool _syncingNarrowPicker;
    private bool _quickSettingsSyncing;

    // Quick Settings home page combos (kept in sync with the full pages)
    private ComboBox? _qsOverlayCombo;
    private ComboBox? _qsCaptureCombo;
    private ComboBox? _qsReplayCombo;
    private ComboBox? _qsHdrCombo;
    private ComboBox? _qsAutoUpdateCombo;
    private ComboBox? _qsBetaCombo;
    private ComboBox? _qsControllerCombo;
    private ComboBox? _qsMinimiseCombo;

    private static SettingsPageDef[] GetRedesignedPageDefs() => new[]
    {
        new SettingsPageDef(HomePageKey, "",
            L("Quick Settings"),
            L("Most-used toggles and quick jumps across RHI.")),

        // APP
        new SettingsPageDef("General", L("APP"),
            L("General & Startup"),
            L("Windows startup, Admin Mode, language, controller support and update schedule.")),
        new SettingsPageDef("Appearance", L("APP"),
            L("Appearance & Theme"),
            L("Colour themes, saved presets, interface scaling and title bar mode.")),
        new SettingsPageDef("Library", L("APP"),
            L("Library & Folders"),
            L("Custom game folders, store scanning and removed games.")),

        // GAMING
        new SettingsPageDef("Launch", L("GAMING"),
            L("Launch & Display Modes"),
            L("What RHI does when a game starts, Display Modes and Display Layouts.")),
        new SettingsPageDef("Overlay", L("GAMING"),
            L("Overlay & Quick Switch"),
            L("In-game RHI Overlay, hotkeys, pause-on-open and Quick Switch.")),
        new SettingsPageDef("Capture", L("GAMING"),
            L("Capture & Replay"),
            L("Zero-copy GPU gameplay recording, Instant Replay, HDR snipping and hotkeys.")),
        new SettingsPageDef("Achievements", L("GAMING"),
            L("Achievements"),
            L("Steam, Xbox and OpenXBL achievement tracking on Spotlight and the overlay.")),

        // DISPLAY & GPU
        new SettingsPageDef("Displays", L("DISPLAY & GPU"),
            L("Monitors & Display"),
            L("Monitors, ICC profiles, SDR gamma, Desktop EOTF boost, colour depth, DLDSR and RTX Video.")),
        new SettingsPageDef("Driver", L("DISPLAY & GPU"),
            L("NVIDIA Driver"),
            L("Driver update checks, global NVIDIA profile defaults and profile import/export.")),
        new SettingsPageDef("Dlss", L("DISPLAY & GPU"),
            L("DLSS & Streamline"),
            L("Default DLSS and Streamline versions, automatic updates and the on-screen indicator.")),

        // MODS
        new SettingsPageDef("ReShade", L("MODS"),
            L("ReShade & Luma"),
            L("Default ReShade channel, hotkeys, screenshots, shader packs, add-ons and Luma.")),
        new SettingsPageDef("Components", L("MODS"),
            L("ReLimiter & OptiScaler"),
            L("Global ReLimiter template and pacing, OptiScaler defaults, custom builds and HSF / Uplift keys.")),
        new SettingsPageDef("TunePresets", L("MODS"),
            L("Tune Presets"),
            L("One-click game setup presets combining components, DLSS, NVIDIA settings and Extras.")),
        new SettingsPageDef("Misc", L("MODS"),
            L("Miscellaneous"),
            L("Default Anti-Deadzone stick settings and other per-game mod defaults.")),

        // SYSTEM
        new SettingsPageDef("Accounts", L("SYSTEM"),
            L("Accounts & Artwork"),
            L("GitHub token, Nexus Mods API key, RenoDX database source and SteamGridDB artwork.")),
        new SettingsPageDef("Companions", L("SYSTEM"),
            L("Companion Apps"),
            L("ZeroHook and Starlit Observatory integration and updates.")),
        new SettingsPageDef("Tools", L("SYSTEM"),
            L("Backup, Data & Tools"),
            L("Backup and restore, data folder location, caches, logs, RHI.Cli and troubleshooting.")),
    };

    /// <summary>Maps legacy saved SettingsLastSection keys to the redesigned page keys.</summary>
    internal static string MapLegacySettingsPageKey(string? saved)
    {
        if (string.IsNullOrWhiteSpace(saved)) return HomePageKey;
        return saved.Trim() switch
        {
            "RhiOverlay" => "Overlay",
            "Display" => "Displays",
            "Tune" => "TunePresets",
            _ => saved.Trim(),
        };
    }

    /// <summary>
    /// Rebuilds SettingsCardsPanel into 16 focused single-category pages with a grouped left sidebar,
    /// Quick Settings home page, collapsible card headers, and live search.
    /// </summary>
    private void BuildRedesignedSettingsShell()
    {
        var cardsPanel = _window.SettingsCardsPanel;
        var host = _window.SettingsPanel;
        var sv = host.Children.OfType<ScrollViewer>()
            .FirstOrDefault(s => ReferenceEquals(s.Content, cardsPanel));
        if (sv == null)
        {
            CrashReporter.Log("[SettingsHandler.BuildRedesignedSettingsShell] Unexpected Settings layout — redesign skipped");
            return;
        }

        // 1. Collect all existing cards from the original Section:* panels (preserving every control intact)
        var oldSections = new List<(string SectionKey, StackPanel Panel)>();
        var looseItems = new List<UIElement>();
        foreach (var child in cardsPanel.Children.ToList())
        {
            if (child is StackPanel sp && sp.Tag is string tag && tag.StartsWith(SectionTagPrefix, StringComparison.Ordinal))
                oldSections.Add((tag.Substring(SectionTagPrefix.Length), sp));
            else if (!ReferenceEquals(child, _searchResultsPanel))
                looseItems.Add(child);
        }

        var defs = GetRedesignedPageDefs();
        var pageCards = new Dictionary<string, List<UIElement>>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in defs) pageCards[d.Key] = new List<UIElement>();

        foreach (var (secKey, secPanel) in oldSections)
        {
            // Children[0] is the old section header StackPanel; Children[1..] are the actual cards/grids.
            // Extract cards carefully, removing each from secPanel before reparenting (WinUI single-parent rule).
            var children = secPanel.Children.ToList();
            for (int i = 0; i < children.Count; i++)
            {
                var item = children[i];
                if (i == 0 && IsOldSectionHeader(item)) continue;
                secPanel.Children.Remove(item);
                var targetPage = ClassifyCardToPageKey(secKey, item);
                if (!pageCards.TryGetValue(targetPage, out var bucket))
                    bucket = pageCards["Tools"];
                bucket.Add(item);
            }
            cardsPanel.Children.Remove(secPanel);
        }

        foreach (var loose in looseItems)
        {
            cardsPanel.Children.Remove(loose);
            pageCards["Tools"].Add(loose);
        }

        // 2. Build each redesigned page StackPanel and its sidebar nav button
        _sections.Clear();
        _navAccentBars.Clear();
        _collapsibleCards.Clear();

        var navItemsPanel = new StackPanel { Spacing = 2 };
        string lastGroup = "";

        foreach (var def in defs)
        {
            var pagePanel = new StackPanel
            {
                Tag = SectionTagPrefix + def.Key,
                Spacing = 14,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Visibility = Visibility.Collapsed,
            };

            pagePanel.Children.Add(BuildPageHeader(def.Title, def.Subtitle));

            if (def.Key == HomePageKey)
            {
                BuildQuickSettingsHomeContent(pagePanel);
            }
            else if (def.Key == "Misc")
            {
                BuildMiscSettingsContent(pagePanel);
            }
            else
            {
                var items = pageCards[def.Key];
                // Make cards collapsible on multi-card pages so each page stays compact and scannable
                bool allowCollapse = items.Count > 1;
                foreach (var item in items)
                {
                    if (item is Border card)
                    {
                        PolishCardContainer(card);
                        if (allowCollapse) TryMakeCardCollapsible(card);
                    }
                    pagePanel.Children.Add(item);
                }
            }

            cardsPanel.Children.Add(pagePanel);

            if (!string.IsNullOrEmpty(def.Group) && !string.Equals(def.Group, lastGroup, StringComparison.Ordinal))
            {
                lastGroup = def.Group;
                navItemsPanel.Children.Add(new TextBlock
                {
                    Text = def.Group,
                    FontSize = 10.5,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    CharacterSpacing = 70,
                    Margin = new Thickness(12, 14, 8, 4),
                    Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush),
                });
            }

            var btn = CreateRedesignedNavButton(def.Title, def.Key);
            navItemsPanel.Children.Add(btn);
            _sections.Add(new SettingsSection(def.Key, pagePanel, def.Title, btn));
        }

        // 3. Search box (pinned at top of sidebar, moves to top bar in narrow mode)
        _settingsSearchBox = new TextBox
        {
            PlaceholderText = L("Find a setting (Ctrl+F)"),
            FontSize = 13,
            MinHeight = 34,
            CornerRadius = new CornerRadius(8),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Background = UIFactory.Brush(ResourceKeys.SurfaceInputBrush),
            BorderBrush = UIFactory.Brush(ResourceKeys.BorderDefaultBrush),
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_settingsSearchBox, L("Find a setting"));
        ToolTipService.SetToolTip(_settingsSearchBox,
            L("Searches setting names, descriptions and tooltips across every page. Enter searches straight away, Esc clears."));
        _settingsSearchBox.TextChanged += SettingsSearchBox_TextChanged;
        _settingsSearchBox.KeyDown += SettingsSearchBox_KeyDown;

        _searchPanel = new StackPanel { Spacing = 0, Margin = new Thickness(0, 0, 0, 10) };
        _searchPanel.Children.Add(_settingsSearchBox);

        // 4. Grouped left sidebar
        _navList = new StackPanel { Spacing = 2, Padding = new Thickness(16, 20, 14, 24) };
        _navList.Children.Add(_searchPanel);
        _navList.Children.Add(navItemsPanel);

        _navBorder = new Border
        {
            Width = RedesignedNavWidth,
            HorizontalAlignment = HorizontalAlignment.Right,
            Background = s_transparentBrush,
            BorderBrush = UIFactory.Brush(ResourceKeys.BorderSubtleBrush),
            BorderThickness = new Thickness(0, 0, 1, 0),
            Child = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = _navList,
            },
        };
        Grid.SetColumn(_navBorder, 0);
        Grid.SetRow(_navBorder, 0);
        Grid.SetRowSpan(_navBorder, 2);

        // 5. Narrow-window top bar (category picker + search slot)
        _searchSlot = new Border();
        _narrowPagePicker = new ComboBox
        {
            Style = FindStyle("SettingsComboStyle"),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinHeight = 34,
        };
        foreach (var s in _sections)
            _narrowPagePicker.Items.Add(new ComboBoxItem { Content = s.Title, Tag = s.Key });
        _narrowPagePicker.SelectionChanged += (_, _) =>
        {
            if (_syncingNarrowPicker || _narrowPagePicker.SelectedItem is not ComboBoxItem item || item.Tag is not string k) return;
            SelectSettingsPage(k, saveAsLast: true);
        };

        var narrowGrid = new Grid { ColumnSpacing = 10 };
        narrowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });
        narrowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        narrowGrid.Children.Add(_narrowPagePicker);
        Grid.SetColumn(_searchSlot, 1);
        narrowGrid.Children.Add(_searchSlot);

        _narrowSearchHost = new Border
        {
            Padding = new Thickness(24, 14, 24, 10),
            BorderBrush = UIFactory.Brush(ResourceKeys.BorderSubtleBrush),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Visibility = Visibility.Collapsed,
            Child = narrowGrid,
        };
        Grid.SetColumn(_narrowSearchHost, 1);
        Grid.SetRow(_narrowSearchHost, 0);

        // 6. Search results panel (inserted at index 0 of SettingsCardsPanel)
        _searchResultsPanel = new StackPanel { Spacing = 10, Visibility = Visibility.Collapsed };
        cardsPanel.Children.Insert(0, _searchResultsPanel);

        // 7. Timers
        var dq = _window.DispatcherQueue;
        _searchDebounceTimer = dq.CreateTimer();
        _searchDebounceTimer.Interval = TimeSpan.FromMilliseconds(160);
        _searchDebounceTimer.IsRepeating = false;
        _searchDebounceTimer.Tick += (_, _) => ApplySettingsSearch(_settingsSearchBox?.Text ?? "");
        _cardFlashTimer = dq.CreateTimer();
        _cardFlashTimer.Interval = TimeSpan.FromMilliseconds(1600);
        _cardFlashTimer.IsRepeating = false;
        _cardFlashTimer.Tick += (_, _) => EndCardFlash();

        // 8. Re-parent ScrollViewer into [Sidebar | Content] Grid
        var root = new Grid { Background = s_transparentBrush };
        _navColumn = new ColumnDefinition { Width = new GridLength(RedesignedNavWidth) };
        root.ColumnDefinitions.Add(_navColumn);
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(root, Grid.GetRow(sv));

        int svIndex = host.Children.IndexOf(sv);
        host.Children.RemoveAt(svIndex);
        Grid.SetColumn(sv, 1);
        Grid.SetRow(sv, 1);
        root.Children.Add(_navBorder);
        root.Children.Add(_narrowSearchHost);
        root.Children.Add(sv);
        host.Children.Insert(svIndex, root);
        _settingsScroll = sv;
        sv.Background ??= s_transparentBrush;

        cardsPanel.HorizontalAlignment = HorizontalAlignment.Left;
        cardsPanel.MaxWidth = RedesignedContentMaxWidth;
        cardsPanel.Padding = new Thickness(32, 24, 32, 44);

        // Wheel forwarding & responsive narrow mode & Ctrl+F / Ctrl+K shortcut
        root.AddHandler(UIElement.PointerWheelChangedEvent,
            new PointerEventHandler(SettingsRoot_PointerWheelChanged), handledEventsToo: true);
        root.SizeChanged += (_, e) => UpdateRedesignedNarrowLayout(e.NewSize.Width);
        root.KeyDown += (_, e) =>
        {
            var ctrl = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control)
                .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
            if (ctrl && (e.Key == Windows.System.VirtualKey.F || e.Key == Windows.System.VirtualKey.K))
            {
                _settingsSearchBox?.Focus(FocusState.Programmatic);
                _settingsSearchBox?.SelectAll();
                e.Handled = true;
            }
        };

        CrashReporter.Log($"[SettingsHandler.BuildRedesignedSettingsShell] Built redesigned Settings ({_sections.Count} pages, {_collapsibleCards.Count} collapsible cards)");
    }

    // ── Card classification ───────────────────────────────────────────────────

    private static bool IsOldSectionHeader(UIElement el)
    {
        if (el is not StackPanel sp || sp.Children.Count == 0 || sp.Children.Count > 3) return false;
        return sp.Children[0] is TextBlock tb && tb.FontSize >= 17 && tb.FontWeight.Weight >= 600;
    }

    private string ClassifyCardToPageKey(string origSectionKey, UIElement item)
    {
        // Direct reference checks first (100% locale-proof)
        if (ReferenceEquals(item, _window.RenoDxDbSourceCard) || ReferenceEquals(item, _window.NexusModsCard))
            return "Accounts";
        if (ReferenceEquals(item, _window.ResolutionControlCard) || ReferenceEquals(item, _window.DldsrControlCard))
            return "Displays";
        if (_appearanceTitle != null && ContainsElement(item, _appearanceTitle))
            return "Appearance";

        var title = ExtractCardTitle(item);

        switch (origSectionKey)
        {
            case "General":
                if (IsTitleMatch(title, "Appearance")) return "Appearance";
                return "General";

            case "RhiOverlay":
                if (IsTitleMatch(title, "Capture & Instant Replay (experimental)")) return "Capture";
                if (IsTitleMatch(title, "Achievements")) return "Achievements";
                return "Overlay";

            case "Tools":
                if (IsTitleMatch(title, "Game library")) return "Library";
                if (IsTitleMatch(title, "ZeroHook") || IsTitleMatch(title, "Starlit Observatory")) return "Companions";
                return "Tools";

            case "Launch":
                if (IsTitleMatch(title, "Tune presets")) return "TunePresets";
                return "Launch";

            case "Display": return "Displays";
            case "Driver": return "Driver";
            case "Dlss": return "Dlss";
            case "ReShade": return "ReShade";
            case "Components": return "Components";
            case "Accounts": return "Accounts";
            case "Achievements": return "Achievements";
            default: return "Tools";
        }
    }

    private static bool IsTitleMatch(string? actual, string englishKey)
    {
        if (string.IsNullOrWhiteSpace(actual)) return false;
        return string.Equals(actual, englishKey, StringComparison.OrdinalIgnoreCase)
            || string.Equals(actual, L(englishKey), StringComparison.OrdinalIgnoreCase);
    }

    private static bool ContainsElement(DependencyObject root, DependencyObject target)
    {
        if (ReferenceEquals(root, target)) return true;
        switch (root)
        {
            case Panel p:
                foreach (var c in p.Children)
                    if (ContainsElement(c, target)) return true;
                return false;
            case Border { Child: { } child }:
                return ContainsElement(child, target);
            case ContentControl { Content: DependencyObject content }:
                return ContainsElement(content, target);
            default:
                return false;
        }
    }

    private static string? ExtractCardTitle(UIElement item)
    {
        if (item is Border { Child: Panel p } && p.Children.Count > 0)
            return FindFirstTitleText(p.Children[0]);
        return FindFirstTitleText(item);
    }

    private static string? FindFirstTitleText(DependencyObject node)
    {
        switch (node)
        {
            case TextBlock tb when !string.IsNullOrWhiteSpace(tb.Text):
                return tb.Text.Trim();
            case Panel p:
                foreach (var c in p.Children)
                    if (FindFirstTitleText(c) is { } t) return t;
                return null;
            case Border { Child: { } child }:
                return FindFirstTitleText(child);
            default:
                return null;
        }
    }

    // ── Page header & card polish / collapsibility ────────────────────────────

    private StackPanel BuildPageHeader(string title, string subtitle)
    {
        var head = new StackPanel { Spacing = 4, Margin = new Thickness(0, 0, 0, 4) };
        head.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 22,
            FontWeight = Microsoft.UI.Text.FontWeights.Bold,
            Foreground = UIFactory.Brush(ResourceKeys.TextPrimaryBrush),
        });
        head.Children.Add(new TextBlock
        {
            Text = subtitle,
            FontSize = 12.5,
            LineHeight = 18,
            TextWrapping = TextWrapping.Wrap,
            Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
        });
        head.Children.Add(new Border
        {
            Height = 1,
            Margin = new Thickness(0, 10, 0, 0),
            Background = UIFactory.Brush(ResourceKeys.BorderSubtleBrush),
        });
        return head;
    }

    private static void PolishCardContainer(Border card)
    {
        card.CornerRadius = new CornerRadius(10);
        card.HorizontalAlignment = HorizontalAlignment.Stretch;
        if (card.Padding == default)
            card.Padding = new Thickness(20, 16, 20, 16);
    }

    private void TryMakeCardCollapsible(Border card)
    {
        if (_collapsibleCards.ContainsKey(card)) return;
        if (card.Child is not StackPanel body || body.Children.Count < 2) return;

        var originalHeader = body.Children[0];
        // Skip if the first child isn't a header (TextBlock, StackPanel, or Grid holding a title)
        if (originalHeader is not (TextBlock or StackPanel or Grid)) return;

        body.Children.RemoveAt(0);

        var chevron = new TextBlock
        {
            Text = "▾",
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(12, 2, 0, 0),
            Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush),
        };

        var headerGrid = new Grid { Background = s_transparentBrush };
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headerGrid.Children.Add(originalHeader);
        Grid.SetColumn(chevron, 1);
        headerGrid.Children.Add(chevron);

        var state = new CollapsibleCardState(card, body, chevron);
        _collapsibleCards[card] = state;

        headerGrid.Tapped += (_, e) =>
        {
            // Ignore taps on interactive buttons inside the header (e.g. info / reset buttons)
            for (var o = e.OriginalSource as DependencyObject; o != null && !ReferenceEquals(o, headerGrid); o = VisualTreeHelper.GetParent(o))
                if (o is Microsoft.UI.Xaml.Controls.Primitives.ButtonBase or ComboBox or TextBox) return;
            SetCardCollapsed(state, !state.IsCollapsed);
        };
        ToolTipService.SetToolTip(chevron, L("Click header to expand or collapse"));

        body.Children.Insert(0, headerGrid);
    }

    private static void SetCardCollapsed(CollapsibleCardState state, bool collapsed)
    {
        if (state.IsCollapsed == collapsed) return;
        state.IsCollapsed = collapsed;
        state.Chevron.Text = collapsed ? "▸" : "▾";
        for (int i = 1; i < state.Body.Children.Count; i++)
            state.Body.Children[i].Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ExpandCardIfCollapsed(Border? card)
    {
        if (card != null && _collapsibleCards.TryGetValue(card, out var state) && state.IsCollapsed)
            SetCardCollapsed(state, collapsed: false);
    }

    // ── Sidebar buttons & active page switching ───────────────────────────────

    private Button CreateRedesignedNavButton(string title, string key)
    {
        var accentBar = new Border
        {
            Width = 3,
            Height = 16,
            CornerRadius = new CornerRadius(2),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0),
            Background = UIFactory.Brush(ResourceKeys.AccentBlueBrush),
            Opacity = 0,
        };
        _navAccentBars[key] = accentBar;

        var label = new TextBlock
        {
            Text = title,
            FontSize = 13.5,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };

        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.Children.Add(accentBar);
        Grid.SetColumn(label, 1);
        row.Children.Add(label);

        var btn = new Button
        {
            Content = row,
            Tag = key,
            MinHeight = 34,
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(8, 6, 10, 6),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        ApplyRedesignedNavButtonStyle(btn, key, active: false);
        btn.Click += (_, _) =>
        {
            try { SelectSettingsPage(key, saveAsLast: true); }
            catch (Exception ex) { CrashReporter.Log($"[SettingsHandler.NavButton_Click] '{key}' failed — {ex.Message}"); }
        };
        return btn;
    }

    private void ApplyRedesignedNavButtonStyle(Button btn, string key, bool active)
    {
        btn.Background = active ? UIFactory.Brush(ResourceKeys.AccentBlueBgBrush) : s_transparentBrush;
        btn.BorderBrush = active ? UIFactory.Brush(ResourceKeys.AccentBlueBorderBrush) : s_transparentBrush;
        btn.Foreground = UIFactory.Brush(active ? ResourceKeys.TextPrimaryBrush : ResourceKeys.TextSecondaryBrush);
        btn.FontWeight = active ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
        if (_navAccentBars.TryGetValue(key, out var bar))
            bar.Opacity = active ? 1 : 0;
    }

    private void SelectSettingsPage(string? key, bool saveAsLast)
    {
        if (_sections.Count == 0) return;
        var resolved = MapLegacySettingsPageKey(key);
        var target = _sections.FirstOrDefault(s => string.Equals(s.Key, resolved, StringComparison.OrdinalIgnoreCase))
            ?? _sections[0];

        if (IsSettingsSearchActive)
            ExitSettingsSearch(clearBox: true, restoreScroll: false);

        foreach (var s in _sections)
            s.Panel.Visibility = ReferenceEquals(s, target) ? Visibility.Visible : Visibility.Collapsed;

        _highlightedSectionKey = target.Key;
        foreach (var s in _sections)
            ApplyRedesignedNavButtonStyle(s.Button, s.Key, ReferenceEquals(s, target));

        if (_narrowPagePicker != null)
        {
            _syncingNarrowPicker = true;
            for (int i = 0; i < _narrowPagePicker.Items.Count; i++)
            {
                if (_narrowPagePicker.Items[i] is ComboBoxItem ci && ci.Tag is string k
                    && string.Equals(k, target.Key, StringComparison.OrdinalIgnoreCase))
                {
                    _narrowPagePicker.SelectedIndex = i;
                    break;
                }
            }
            _syncingNarrowPicker = false;
        }

        if (target.Key == HomePageKey)
            RefreshQuickSettingsHome();
        else if (target.Key == "Misc")
            RefreshMiscSettingsCard();

        if (saveAsLast)
        {
            if (!string.Equals(ViewModel.Settings.SettingsLastSection, target.Key, StringComparison.OrdinalIgnoreCase))
            {
                ViewModel.Settings.SettingsLastSection = target.Key;
                ViewModel.SaveSettingsPublic();
            }
            _window.OnNavStateChanged();
        }

        _settingsScroll?.ChangeView(null, 0, null, disableAnimation: true);
    }

    private void UpdateRedesignedNarrowLayout(double width)
    {
        if (width <= 0 || _navColumn == null || _navBorder == null || _narrowSearchHost == null
            || _searchPanel == null || _navList == null || _searchSlot == null) return;

        bool narrow = width < RedesignedNarrowBreakpoint;
        if (narrow)
        {
            _isNarrowLayout = true;
            _navColumn.Width = new GridLength(0);
            _navBorder.Visibility = Visibility.Collapsed;
            _window.SettingsCardsPanel.HorizontalAlignment = HorizontalAlignment.Stretch;
            _window.SettingsCardsPanel.Width = double.NaN;
            if (_navList.Children.Contains(_searchPanel))
            {
                _navList.Children.Remove(_searchPanel);
                _searchPanel.Margin = new Thickness(0);
                _searchSlot.Child = _searchPanel;
            }
            _narrowSearchHost.Visibility = Visibility.Visible;
        }
        else
        {
            _isNarrowLayout = false;
            _narrowSearchHost.Visibility = Visibility.Collapsed;
            if (ReferenceEquals(_searchSlot.Child, _searchPanel))
            {
                _searchSlot.Child = null;
                _searchPanel.Margin = new Thickness(0, 0, 0, 10);
                _navList.Children.Insert(0, _searchPanel);
            }
            _navBorder.Visibility = Visibility.Visible;
            _window.SettingsCardsPanel.HorizontalAlignment = HorizontalAlignment.Left;
            // Keep sidebar + content centered together as one cohesive block with a consistent width across all pages
            double contentWidth = Math.Min(RedesignedContentMaxWidth, Math.Max(400, width - RedesignedNavWidth));
            _window.SettingsCardsPanel.Width = contentWidth;
            double blockWidth = RedesignedNavWidth + contentWidth;
            double leftGutter = Math.Max(0, (width - blockWidth) / 2.0);
            _navColumn.Width = new GridLength(RedesignedNavWidth + leftGutter);
        }
    }

    // ── Quick Settings Home Page ──────────────────────────────────────────────

    private void BuildQuickSettingsHomeContent(StackPanel homePanel)
    {
        // 1. Quick Toggles card
        var togglesCard = new Border { Style = FindStyle("SettingsCardStyle") };
        PolishCardContainer(togglesCard);
        var body = new StackPanel { Spacing = 12 };
        togglesCard.Child = body;

        body.Children.Add(MakeCardHead(L("Common toggles"),
            L("Changes here update the full setting immediately.")));

        var cols = MakeTwoColumns(out var left, out var right);
        body.Children.Add(cols);

        _qsOverlayCombo = AddQuickToggle(left, L("RHI overlay"),
            () => ViewModel.Settings.RhiOverlayEnabled,
            on =>
            {
                ViewModel.Settings.RhiOverlayEnabled = on;
                ViewModel.SaveSettingsPublic();
                if (_rhiOverlayCombo != null) _rhiOverlayCombo.SelectedIndex = on ? 1 : 0;
                _window.ApplyRhiOverlaySetting();
            });

        _qsCaptureCombo = AddQuickToggle(left, L("Gameplay capture"),
            () => ViewModel.Settings.CaptureEnabled,
            on =>
            {
                ViewModel.Settings.CaptureEnabled = on;
                ViewModel.SaveSettingsPublic();
                RefreshCaptureCard();
                _window.ApplyCaptureSettings();
            });

        _qsReplayCombo = AddQuickToggle(left, L("Instant Replay"),
            () => ViewModel.Settings.CaptureReplayEnabled,
            on =>
            {
                ViewModel.Settings.CaptureReplayEnabled = on;
                if (on && !ViewModel.Settings.CaptureEnabled)
                {
                    ViewModel.Settings.CaptureEnabled = true;
                    _quickSettingsSyncing = true;
                    if (_qsCaptureCombo != null) _qsCaptureCombo.SelectedIndex = 1;
                    _quickSettingsSyncing = false;
                }
                ViewModel.SaveSettingsPublic();
                RefreshCaptureCard();
                _window.ApplyCaptureSettings();
            });

        _qsHdrCombo = AddQuickToggle(left, L("HDR auto-toggle"),
            () => ViewModel.Settings.HdrAutoToggle,
            on =>
            {
                ViewModel.Settings.HdrAutoToggle = on;
                ViewModel.SaveSettingsPublic();
                _window.HdrAutoToggleCombo.SelectedIndex = on ? 1 : 0;
            });

        _qsAutoUpdateCombo = AddQuickToggle(right, L("Auto-update components"),
            () => ViewModel.Settings.AutoUpdateComponents,
            on =>
            {
                ViewModel.Settings.AutoUpdateComponents = on;
                ViewModel.SaveSettingsPublic();
                _window.AutoUpdateComponentsCombo.SelectedIndex = on ? 1 : 0;
            });

        _qsBetaCombo = AddQuickToggle(right, L("Get beta updates"),
            () => ViewModel.BetaOptIn,
            on =>
            {
                ViewModel.BetaOptIn = on;
                ViewModel.SaveSettingsPublic();
                if (_betaUpdatesCombo != null) _betaUpdatesCombo.SelectedIndex = on ? 1 : 0;
                if (on) _ = _window.CheckForAppUpdateNowAsync();
            });

        _qsControllerCombo = AddQuickToggle(right, L("Controller support"),
            () => ViewModel.Settings.ControllerSupport,
            on =>
            {
                ViewModel.Settings.ControllerSupport = on;
                ViewModel.SaveSettingsPublic();
                if (_controllerCombo != null) _controllerCombo.SelectedIndex = on ? 1 : 0;
                _window.UpdateControllerTimer();
            });

        _qsMinimiseCombo = AddQuickToggle(right, L("Minimise while a game runs"),
            () => ViewModel.Settings.MinimiseWhileGameRuns,
            on =>
            {
                ViewModel.Settings.MinimiseWhileGameRuns = on;
                ViewModel.SaveSettingsPublic();
                if (_minimiseForGameCombo != null) _minimiseForGameCombo.SelectedIndex = on ? 1 : 0;
            });

        homePanel.Children.Add(togglesCard);

        // 2. Browse categories grid
        var browseHead = new TextBlock
        {
            Text = L("Browse settings"),
            FontSize = 15,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Margin = new Thickness(2, 6, 0, 0),
            Foreground = UIFactory.Brush(ResourceKeys.TextPrimaryBrush),
        };
        homePanel.Children.Add(browseHead);

        var grid = new Controls.AutoFitGrid
        {
            MinColumnWidth = 250,
            ColumnSpacing = 12,
            RowSpacing = 12,
        };

        var tiles = new (string Key, string Title, string Desc)[]
        {
            ("Capture", L("Capture & Replay"), L("Gameplay recording, Instant Replay, HDR snipping & hotkeys")),
            ("Appearance", L("Appearance & Theme"), L("Colour themes, interface scaling & title bar mode")),
            ("Overlay", L("Overlay & Quick Switch"), L("In-game RHI overlay, Quick Switch & hotkeys")),
            ("Displays", L("Monitors & Display"), L("ICC profiles, SDR gamma, EOTF boost, DLDSR & RTX Video")),
            ("Launch", L("Launch & Display Modes"), L("Launch actions, Display Modes & Display Layouts")),
            ("Driver", L("NVIDIA Driver"), L("Driver updates, global FPS cap, Low Latency & profiles")),
            ("Dlss", L("DLSS & Streamline"), L("Default DLSS / Streamline versions & indicator")),
            ("ReShade", L("ReShade & Luma"), L("Default channel, shaders, add-ons, hotkeys & Luma")),
            ("Components", L("ReLimiter & OptiScaler"), L("Frame limiter template, pacing, OptiScaler & HSF keys")),
            ("TunePresets", L("Tune Presets"), L("One-click game setup presets")),
            ("Misc", L("Miscellaneous"), L("Default Anti-Deadzone stick settings & mod defaults")),
            ("Accounts", L("Accounts & Artwork"), L("GitHub, Nexus Mods & SteamGridDB API keys")),
            ("Tools", L("Backup, Data & Tools"), L("Backups, data folder, caches, RHI.Cli & diagnostics")),
        };

        foreach (var (k, title, desc) in tiles)
        {
            var tileContent = new StackPanel { Spacing = 4 };
            tileContent.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 14,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = UIFactory.Brush(ResourceKeys.TextPrimaryBrush),
            });
            tileContent.Children.Add(new TextBlock
            {
                Text = desc,
                FontSize = 12,
                LineHeight = 16,
                TextWrapping = TextWrapping.Wrap,
                Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
            });

            var capturedKey = k;
            var btn = new Button
            {
                Content = tileContent,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                VerticalContentAlignment = VerticalAlignment.Top,
                Padding = new Thickness(16, 14, 16, 14),
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Background = UIFactory.Brush(ResourceKeys.SurfaceRaisedBrush),
                BorderBrush = UIFactory.Brush(ResourceKeys.BorderSubtleBrush),
            };
            btn.Click += (_, _) => SelectSettingsPage(capturedKey, saveAsLast: true);
            grid.Children.Add(btn);
        }

        homePanel.Children.Add(grid);
    }

    private ComboBox AddQuickToggle(StackPanel column, string label, Func<bool> getter, Action<bool> setter)
    {
        var row = MakeSettingRow(label, out var cell);
        var combo = new ComboBox { Style = FindStyle("SettingsComboStyle") };
        combo.Items.Add(new ComboBoxItem { Content = L("Off") });
        combo.Items.Add(new ComboBoxItem { Content = L("On") });
        combo.SelectedIndex = getter() ? 1 : 0;
        combo.SelectionChanged += (_, _) =>
        {
            if (_quickSettingsSyncing || combo.SelectedIndex < 0) return;
            bool on = combo.SelectedIndex == 1;
            if (on == getter()) return;
            try { setter(on); }
            catch (Exception ex) { CrashReporter.Log($"[SettingsHandler.QuickToggle] '{label}' failed — {ex.Message}"); }
        };
        cell.Child = combo;
        column.Children.Add(row);
        return combo;
    }

    private void RefreshQuickSettingsHome()
    {
        if (_qsOverlayCombo == null) return;
        _quickSettingsSyncing = true;
        try
        {
            _qsOverlayCombo.SelectedIndex = ViewModel.Settings.RhiOverlayEnabled ? 1 : 0;
            if (_qsCaptureCombo != null) _qsCaptureCombo.SelectedIndex = ViewModel.Settings.CaptureEnabled ? 1 : 0;
            if (_qsReplayCombo != null) _qsReplayCombo.SelectedIndex = ViewModel.Settings.CaptureReplayEnabled ? 1 : 0;
            if (_qsHdrCombo != null) _qsHdrCombo.SelectedIndex = ViewModel.Settings.HdrAutoToggle ? 1 : 0;
            if (_qsAutoUpdateCombo != null) _qsAutoUpdateCombo.SelectedIndex = ViewModel.Settings.AutoUpdateComponents ? 1 : 0;
            if (_qsBetaCombo != null) _qsBetaCombo.SelectedIndex = ViewModel.BetaOptIn ? 1 : 0;
            if (_qsControllerCombo != null) _qsControllerCombo.SelectedIndex = ViewModel.Settings.ControllerSupport ? 1 : 0;
            if (_qsMinimiseCombo != null) _qsMinimiseCombo.SelectedIndex = ViewModel.Settings.MinimiseWhileGameRuns ? 1 : 0;
        }
        finally
        {
            _quickSettingsSyncing = false;
        }
    }
}
