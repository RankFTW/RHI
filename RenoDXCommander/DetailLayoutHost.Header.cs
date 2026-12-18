// DetailLayoutHost.Header.cs -- the Tabs / Spotlight game header, one thing per line (user's order, Dec 2026):
// title with favourite star and game settings cog; tag chips; Tune game / Screenshots (the chips' size); install path;
// Open game folder / Open config folder; links. On the right a large Launch split button and the HDR / Resolution toggles.
// Hide is in the game menu (right-click) only.
// Like the Overview cards it holds no rules: it copies text, visibility and on/off state from the
// Classic header controls (filled by DetailPanelBuilder.PopulateDetailPanel; those stay in the
// window, hidden) and its buttons call the Classic buttons' handlers with them as sender.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RenoDXCommander.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

internal sealed partial class DetailLayoutHost
{
    private Grid? _header;
    private TextBlock? _hTitle;
    private Button? _hFav;
    private FontIcon? _hFavIcon;
    private Button? _hShots;
    private Button? _hGameSettings;
    private Button? _hTune;       // Tune / Tuned (MainWindow.Tune.cs)
    private bool? _hTuneTuned;
    private WrapPanel? _hActions; // Tune + Screenshots; hidden when the game has neither
    private WrapPanel? _hChips;
    private TextBlock? _hPath;
    private HyperlinkButton? _hConfig;
    private StackPanel? _hLinks;
    private TextBlock? _hLaunchText;    private Button? _hHdr;
    private Button? _hRes;
    private Grid? _hToggles;
    private Border? _hModes;      // Display modes switch (MainWindow.BuildTabsDisplayModeSwitch), under the toggles
    private string? _hModesSig;
    private bool _hFavOn, _hHdrOn, _hResOn;

    /// <summary>Shows the Classic header rows (DetailPanel children 0 and 1) or hides them for Tabs.</summary>
    private void SetClassicHeaderVisible(bool visible)
    {
        var panel = SectionsPanel;
        for (int i = 0; i < Math.Min(FirstSectionIndex, panel.Children.Count); i++)
            panel.Children[i].Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    }

    private Grid BuildHeader()
    {
        var w = _window;

        // ── Left: title row, chips, path, links ──────────────────────────────
        _hTitle = new TextBlock
        {
            FontSize = 32,
            FontWeight = Microsoft.UI.Text.FontWeights.Bold,
            LineHeight = 35,
            TextWrapping = TextWrapping.Wrap,
            Foreground = TabsTheme.B(TabsTheme.TextPrimary),
            VerticalAlignment = VerticalAlignment.Center,
        };
        _hFavIcon = TabsTheme.Icon("", 16); // star outline (filled glyph swapped in when on)
        _hFav = new Button { Width = 36, Padding = new Thickness(0), Content = _hFavIcon };
        TabsTheme.Apply(_hFav, FavLook(false), height: 36);
        _hFav.Click += (s, e) => { w.HeaderFavourite(e); RefreshHeaderSoon(); };

        // Screenshots (Spotlight only): opens the game's screenshots in the side panel
        _hShots = new Button { Content = L("Screenshots"), Padding = new Thickness(10, 0, 10, 0) };
        ApplyActionLook(_hShots, TabsTheme.IconButton with { Fg = TabsTheme.TextControl });
        _hShots.Click += (s, e) => OpenPanel(ScreenshotsKey);

        // Game settings: per-game versions of Settings-page options (Spotlight: the side panel; Tabs: in place)
        _hGameSettings = new Button { Width = 36, Padding = new Thickness(0), Content = TabsTheme.Icon("", 16) }; // cog
        TabsTheme.Apply(_hGameSettings, TabsTheme.IconButton with { Fg = TabsTheme.TextSecondary }, height: 36);
        ToolTipService.SetToolTip(_hGameSettings, L("Game settings"));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_hGameSettings, L("Game settings"));
        _hGameSettings.Click += async (s, e) =>
        {
            try
            {
                if (IsSpotlight) OpenPanel(GameSettingsKey);
                else await ShowGameSettingsCogAsync(_hGameSettings.XamlRoot);
            }
            catch (Exception ex) { CrashReporter.Log($"[DetailLayoutHost.Header] Game settings — {ex.Message}"); }
        };

        var titleRow = new WrapPanel { HorizontalSpacing = 12, VerticalSpacing = 8 };
        titleRow.Children.Add(_hTitle);
        titleRow.Children.Add(_hFav);
        titleRow.Children.Add(_hGameSettings);

        // Tune: one-click preset for this game (MainWindow.Tune.cs decides what it shows and does)
        _hTune = new Button { Content = L("Tune game"), Padding = new Thickness(10, 0, 10, 0), Visibility = Visibility.Collapsed };
        ApplyActionLook(_hTune, MainWindow.TuneLook);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_hTune, L("Tune game"));
        _hTune.Click += async (s, e) =>
        {
            try { if (_hTune.Tag is ViewModels.GameCardViewModel c) await w.TuneButtonClickAsync(_hTune, c); }
            catch (Exception ex) { CrashReporter.Log($"[DetailLayoutHost.Header] Tune — {ex.GetType().Name}: {ex.Message}"); }
        };
        _hActions = new WrapPanel { HorizontalSpacing = 6, VerticalSpacing = 6 };
        _hActions.Children.Add(_hTune);
        _hActions.Children.Add(_hShots);

        _hChips = new WrapPanel { HorizontalSpacing = 6, VerticalSpacing = 6 };

        _hPath = new TextBlock
        {
            FontFamily = new FontFamily("Cascadia Mono, Consolas"),
            FontSize = 12,
            Foreground = TabsTheme.B(TabsTheme.TextMuted),
            TextWrapping = TextWrapping.WrapWholeWords,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var openFolder = MakeLink(L("Open game folder"), e => w.HeaderOpenFolder(e), folderIcon: true);
        _hConfig = MakeLink(L("Open config folder"), e => w.HeaderOpenConfig(e), folderIcon: true);
        var folderRow = new WrapPanel { HorizontalSpacing = 16, VerticalSpacing = 4 };
        folderRow.Children.Add(openFolder);
        folderRow.Children.Add(_hConfig);

        _hLinks = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 };

        var left = new StackPanel { Spacing = 10, VerticalAlignment = VerticalAlignment.Top };
        left.Children.Add(titleRow);
        left.Children.Add(_hChips);
        left.Children.Add(_hActions);
        left.Children.Add(_hPath);
        left.Children.Add(folderRow);
        left.Children.Add(_hLinks);

        // ── Right: Launch split button, HDR / Resolution toggles ─────────────
        _hLaunchText = new TextBlock { Text = L("Launch"), FontSize = 16, FontWeight = Microsoft.UI.Text.FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
        var launchContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center };
        launchContent.Children.Add(TabsTheme.Icon("", 15)); // play
        launchContent.Children.Add(_hLaunchText);
        var launch = new Button { Content = launchContent, HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(28, 0, 28, 0) };
        TabsTheme.Apply(launch, new TabsTheme.Look("#1D5C36", "#2F7A4A", "#EFFFF4", "#236B40", true), height: 48, fontSize: 16);
        // Square halves inside one rounded frame (below): a one-sided CornerRadius on the button
        // drew its background see-through at some interface sizes
        launch.CornerRadius = new CornerRadius(0);
        launch.BorderThickness = new Thickness(0, 0, 1, 0); // divider before the chevron
        launch.Click += (s, e) => { w.HeaderLaunch(e); RefreshHeaderSoon(); };
        _hLaunchBtn = launch;
        ToolTipService.SetToolTip(launch, L("Launch the game"));

        var more = new Button { Width = 44, Padding = new Thickness(0), Content = TabsTheme.Icon("", 13) }; // chevron down
        TabsTheme.Apply(more, new TabsTheme.Look("#1A5231", "#2F7A4A", "#CFF5DC", "#205E3A", false), height: 48);
        more.CornerRadius = new CornerRadius(0);
        more.BorderThickness = new Thickness(0);
        ToolTipService.SetToolTip(more, L("Launch options"));
        more.Click += (s, e) => ShowLaunchMenu(more);

        var split = new Grid();
        split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        split.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        split.Children.Add(launch);
        Grid.SetColumn(more, 1);
        split.Children.Add(more);
        var splitFrame = new Border
        {
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            BorderBrush = TabsTheme.B("#2F7A4A"),
            Background = TabsTheme.B("#1D5C36"),
            Child = split,
        };
        launch.Height = more.Height = 46; // 48 with the frame's border

        _hToggles = new Grid { ColumnSpacing = 8 };
        _hToggles.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _hToggles.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _hHdr = MakeToggle(L("HDR on launch"), false, e => w.HeaderToggleHdr(e));
        _hRes = MakeToggle(L("Resolution switch"), false, e => w.HeaderToggleRes(e));
        _hToggles.Children.Add(_hHdr);
        Grid.SetColumn(_hRes, 1);
        _hToggles.Children.Add(_hRes);

        var right = new StackPanel { Spacing = 10, MinWidth = 260, VerticalAlignment = VerticalAlignment.Top };
        right.Children.Add(splitFrame);
        right.Children.Add(_hToggles);
        _hModes = new Border { Visibility = Visibility.Collapsed };
        right.Children.Add(_hModes);
        right.Children.Add(MakeAchievementsSlot(_hToggles)); // Spotlight + Settings › Achievements only

        var grid = new Grid { ColumnSpacing = 20 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(left);
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);
        return grid;
    }

    /// <summary>Tune game / Screenshots: buttons in the size and shape of the tag chips above them.</summary>
    private static void ApplyActionLook(Button button, TabsTheme.Look look)
    {
        TabsTheme.Apply(button, look with { Bold = false }, height: 26, fontSize: 12);
        button.CornerRadius = new CornerRadius(6);
    }

    private static TabsTheme.Look FavLook(bool on) => on
        ? new TabsTheme.Look("#221C10", "#4F4123", "#F0C35A", "#2A2214", false)
        : new TabsTheme.Look("#141A26", "#263042", TabsTheme.TextMuted, "#1E2738", false);

    internal static TabsTheme.Look ToggleLook(bool on) => on
        ? new TabsTheme.Look("#221A40", "#4A3A7A", "#D9C8FF", "#2A2050", true)
        : new TabsTheme.Look("#141A26", "#263042", TabsTheme.TextSecondary, "#1E2738", false);

    private Button MakeToggle(string label, bool on, Action<RoutedEventArgs> click)
    {
        var b = new Button { Content = label, HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(8, 0, 8, 0) };
        TabsTheme.Apply(b, ToggleLook(on), height: 36, fontSize: 12);
        b.Click += (s, e) => { click(e); RefreshHeaderSoon(); };
        return b;
    }

    private static HyperlinkButton MakeLink(string text, Action<RoutedEventArgs> click, double fontSize = 13, bool folderIcon = false)
    {
        object content = text;
        if (folderIcon)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            sp.Children.Add(TabsTheme.Icon("", 13)); // folder
            sp.Children.Add(new TextBlock { Text = text, FontSize = fontSize, VerticalAlignment = VerticalAlignment.Center });
            content = sp;
        }
        var link = new HyperlinkButton
        {
            Content = content,
            FontSize = fontSize,
            Padding = new Thickness(0),
            Foreground = TabsTheme.B(TabsTheme.Link),
            VerticalAlignment = VerticalAlignment.Center,
        };
        TabsTheme.SetResource(link.Resources, "HyperlinkButtonForegroundPointerOver", TabsTheme.B("#B7D2FF"));
        TabsTheme.SetResource(link.Resources, "HyperlinkButtonBackgroundPointerOver", new SolidColorBrush(Microsoft.UI.Colors.Transparent));
        TabsTheme.SetResource(link.Resources, "HyperlinkButtonBackgroundPressed", new SolidColorBrush(Microsoft.UI.Colors.Transparent));
        link.Click += (s, e) => click(e);
        TabsTheme.UseHandCursor(link);
        return link;
    }

    private void ShowLaunchMenu(FrameworkElement anchor)
    {
        var card = _window.ViewModel.SelectedGame;
        if (card == null) return;
        var menu = new MenuFlyout();
        string? exe = null;
        try
        {
            var names = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions
                .GetRequiredService<Services.IGameNameService>(App.Services);
            if (names.LaunchExeOverrides.TryGetValue(card.GameName, out var saved) && !string.IsNullOrEmpty(saved)) exe = saved;
        }
        catch (InvalidOperationException ex) { Services.CrashReporter.Log($"[DetailLayoutHost.LaunchMenu] {ex.Message}"); }
        if (exe == null && _window.ViewModel.Manifest?.LaunchExeOverrides?.TryGetValue(card.GameName, out var m) == true) exe = m;
        var exeItem = new MenuFlyoutItem
        {
            Text = L("Executable: {0}", string.IsNullOrWhiteSpace(exe) ? L("auto-detect") : System.IO.Path.GetFileName(exe)),
        };
        // Both are in the game's settings (⚙ beside its name): a side panel in Spotlight, a dialog otherwise
        async Task OpenLaunchSettingsAsync()
        {
            if (IsSpotlight) OpenPanel(GameSettingsKey);
            else await ShowGameSettingsCogAsync(anchor.XamlRoot);
        }
        exeItem.Click += (s, e) => Services.AsyncExtensions.SafeFireAndForget(OpenLaunchSettingsAsync(), "DetailLayoutHost.LaunchMenu");
        var argsItem = new MenuFlyoutItem { Text = L("Launch arguments...") };
        argsItem.Click += (s, e) => Services.AsyncExtensions.SafeFireAndForget(OpenLaunchSettingsAsync(), "DetailLayoutHost.LaunchMenu");
        var shortcutItem = new MenuFlyoutItem { Text = L("Create desktop shortcut") };
        shortcutItem.Click += async (s, e) =>
        {
            try { await _window.HeaderCreateShortcutAsync(card); }
            catch (Exception ex) { Services.CrashReporter.Log($"[DetailLayoutHost.LaunchMenu] Shortcut failed — {ex.Message}"); }
        };
        menu.Items.Add(_window.BuildSuspendMenuItem(card));
        menu.Items.Add(_window.BuildSafeModeItem(card));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(exeItem);
        menu.Items.Add(argsItem);
        menu.Items.Add(shortcutItem);
        menu.ShowAt(anchor, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions
        {
            Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight,
        });
    }

    private bool _headerRefreshQueued;

    /// <summary>Refreshes the header after a click has updated the Classic controls.</summary>
    private void RefreshHeaderSoon()
    {
        if (_headerRefreshQueued) return;
        _headerRefreshQueued = true;
        _window.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            _headerRefreshQueued = false;
            RefreshHeader();
        });
    }

    /// <summary>Copies the Classic header's current state into the Tabs header.</summary>
    internal void RefreshHeader()
    {
        if (_header == null || !IsTabs) return;
        var w = _window;
        var card = w.ViewModel.SelectedGame;

        _hTitle!.Text = w.HeaderGameName.Text;
        _hShots!.Visibility = IsSpotlight ? Visibility.Visible : Visibility.Collapsed; // the side panel is Spotlight's
        _hGameSettings!.Visibility = Visibility.Visible; // every layout with this header (Tabs, Spotlight)

        // Favourite star (amber, filled) / outline
        bool fav = card?.IsFavourite == true;
        if (fav != _hFavOn || _hFav!.Tag == null)
        {
            _hFavOn = fav;
            _hFav!.Tag = true;
            _hFavIcon!.Glyph = fav ? "" : "";
            TabsTheme.Apply(_hFav, FavLook(fav), height: 36);
        }
        ToolTipService.SetToolTip(_hFav, fav ? L("Favourite. Click to remove it from Favourites.") : L("Add this game to Favourites"));

        // Chips: store, engine, graphics APIs, bitness, then mod authors (blue)
        _hChips!.Children.Clear();
        if (w.HeaderSourceBadge.Visibility == Visibility.Visible && !string.IsNullOrWhiteSpace(w.HeaderSourceText.Text))
        {
            var chip = MakeChip(w.HeaderSourceText.Text, accent: false);
            if (w.HeaderSourceBadge.Tag is int appId)
            {
                TabsTheme.SetHandTip(chip, L("Open the Steam Community page"));
                MakeClickable(chip, () => _ = Windows.System.Launcher.LaunchUriAsync(new Uri($"https://steamcommunity.com/app/{appId}")));
            }
            _hChips.Children.Add(chip);
        }
        if (w.HeaderEngineBadge.Visibility == Visibility.Visible && !string.IsNullOrWhiteSpace(w.HeaderEngineText.Text))
        {
            var chip = MakeChip(w.HeaderEngineText.Text, accent: false);
            if (ToolTipService.GetToolTip(w.HeaderEngineBadge) is string et) ToolTipService.SetToolTip(chip, et);
            _hChips.Children.Add(chip);
        }
        if (w.HeaderApiBadges.Visibility == Visibility.Visible)
            foreach (var badge in w.HeaderApiBadges.Children)
                if (FirstText(badge) is { } api)
                {
                    // API tags, an API override and the Launch args tag: their tooltips come along
                    var chip = MakeChip(api, accent: false);
                    if (TooltipText(badge) is { } tip) ToolTipService.SetToolTip(chip, tip);
                    _hChips.Children.Add(chip);
                }
        if (card != null) _hChips.Children.Add(MakeChip(card.Is32Bit ? L("32-bit") : L("64-bit"), accent: false));
        if (card?.Gyro4AllRecord is { } gyroRec)
        {
            var gyroChip = MakeGlyphChip("");
            ToolTipService.SetToolTip(gyroChip, L("Gyro4All installed (v{0})", gyroRec.InstalledVersion));
            _hChips.Children.Add(gyroChip);
        }
        if (w.HeaderAuthorBadges.Visibility == Visibility.Visible)
            foreach (var badge in w.HeaderAuthorBadges.Children)
                if (FirstText(badge) is { } author)
                {
                    // "RenoDX: Marat" reads "RenoDX by Marat" in the mockup
                    var by = author.IndexOf(": ", StringComparison.Ordinal);
                    var text = by >= 0 ? L("{0} by {1}", author[..by], author[(by + 2)..]) : author;
                    var chip = MakeChip(text, accent: true);
                    // Same donation link as the Classic author badge
                    if (ViewModels.GameCardViewModel.GetAuthorDonationUrl(author) is { } url)
                    {
                        TabsTheme.SetHandTip(chip, TooltipText(badge));
                        MakeClickable(chip, () => _ = Windows.System.Launcher.LaunchUriAsync(new Uri(url)));
                    }
                    else if (TooltipText(badge) is { } tip) ToolTipService.SetToolTip(chip, tip);
                    _hChips.Children.Add(chip);
                }

        if (card?.IsSuspended == true)
        {
            var suspLabel = card.SuspendedVramBytes > 0
                ? L("Suspended · {0:0.0} GB VRAM", card.SuspendedVramBytes / (1024.0 * 1024.0 * 1024.0))
                : L("Suspended");
            var suspChip = MakeChip(suspLabel, accent: true);
            ToolTipService.SetToolTip(suspChip, L("This game is suspended (0% CPU/GPU, RAM flushed to pagefile). Click Resume to jump back in."));
            MakeClickable(suspChip, () => _window.ResumeGameAsync(card).SafeFireAndForget("DetailLayoutHost.ResumeChip"));
            _hChips.Children.Add(suspChip);
        }
        RefreshPath(card);
        _hConfig!.Visibility = w.HeaderConfigButton.Visibility;

        // Links: the same ones the Classic header shows for this game
        _hLinks!.Children.Clear();
        void Link(Button src, string label, Action<RoutedEventArgs> click)
        {
            if (src.Visibility != Visibility.Visible) return;
            var l = MakeLink(label, click);
            TabsTheme.SetHandTip(l, ToolTipService.GetToolTip(src) as string);
            _hLinks.Children.Add(l);
        }
        Link(w.HeaderNexusButton, "Nexus Mods", e => w.HeaderNexus(e));
        Link(w.HeaderPcgwButton, "PCGamingWiki", e => w.HeaderPcgw(e));
        Link(w.HeaderUwButton, L("Ultrawide fix"), e => w.HeaderUwFix(e));
        Link(w.HeaderUltraPlusButton, "Ultra+", e => w.HeaderUltraPlus(e));
        _hLinks.Visibility = _hLinks.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        _hLaunchText!.Text = card?.IsSuspended == true ? L("Resume") : card?.IsRunning == true ? L("Running") : L("Launch");

        // HDR / Resolution: on when the Classic toggle shows its purple "on" colour
        bool hdrOn = TabsTheme.ToneOf(w.HeaderHdrText.Foreground) == TabsTheme.Tone.Purple;
        bool resOn = TabsTheme.ToneOf(w.HeaderResText.Foreground) == TabsTheme.Tone.Purple;
        if (hdrOn != _hHdrOn || _hHdr!.Tag == null) { _hHdrOn = hdrOn; _hHdr = ReplaceToggle(_hHdr!, 0, L("HDR on launch"), hdrOn, e => w.HeaderToggleHdr(e)); }
        if (resOn != _hResOn || _hRes!.Tag == null) { _hResOn = resOn; _hRes = ReplaceToggle(_hRes!, 1, L("Resolution switch"), resOn, e => w.HeaderToggleRes(e)); }
        ToolTipService.SetToolTip(_hHdr, ToolTipService.GetToolTip(w.HeaderHdrButton) as string);
        ToolTipService.SetToolTip(_hRes, ToolTipService.GetToolTip(w.HeaderResButton) as string);
        // Either can be hidden in Settings › Display: the other takes the whole row, neither = no row
        bool hdrShown = w.HeaderHdrButton.Visibility == Visibility.Visible;
        bool resShown = w.HeaderResButton.Visibility == Visibility.Visible;
        _hHdr.Visibility = hdrShown ? Visibility.Visible : Visibility.Collapsed;
        _hRes.Visibility = resShown ? Visibility.Visible : Visibility.Collapsed;
        Grid.SetColumnSpan(_hHdr, resShown ? 1 : 2);
        Grid.SetColumn(_hRes, hdrShown ? 1 : 0);
        Grid.SetColumnSpan(_hRes, hdrShown ? 1 : 2);
        _hToggles!.Visibility = hdrShown || resShown ? Visibility.Visible : Visibility.Collapsed;

        RefreshHeaderDisplayModes(card);
        RefreshHeaderTune(card);

        if (IsSpotlight) RefreshHeroArt();
        RefreshAchievements();
    }

    /// <summary>Shows the Tune / Tuned button for the game (state from MainWindow.TuneButtonState).</summary>
    internal void RefreshHeaderTune(ViewModels.GameCardViewModel? card)
    {
        if (_hTune == null || !IsTabs) return;
        var (visible, text, tip, tuned, busy) = _window.TuneButtonState(card);
        _hTune.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        _hActions!.Visibility = visible || IsSpotlight ? Visibility.Visible : Visibility.Collapsed; // Screenshots is Spotlight's
        if (!visible) return;
        _hTune.Tag = card;
        _hTune.Content = tuned || busy ? text : L("Tune game");
        _hTune.IsEnabled = !busy;
        if (_hTuneTuned != tuned)
        {
            _hTuneTuned = tuned;
            ApplyActionLook(_hTune, tuned ? MainWindow.TunedLook : MainWindow.TuneLook);
        }
        ToolTipService.SetToolTip(_hTune, tip);
    }

    /// <summary>Rebuilds the display mode row only when what it shows changed (keeps controller focus otherwise).</summary>
    private void RefreshHeaderDisplayModes(ViewModels.GameCardViewModel? card)
    {
        if (_hModes == null) return;
        var vm = _window.ViewModel;
        string sig = "";
        if (card != null && vm.DisplayModesOn)
        {
            var key = ViewModels.MainViewModel.DisplayModeKey(card);
            sig = key + "|" + vm.ActiveDisplayModeId(card) + "|" + string.Join(",", vm.DisplayModeStore.ModesFor(key).Select(m => m.Id + "=" + m.Name))
                + "|" + string.Join(",", vm.DisplayModeStore.ItemsFor(key));
        }
        if (sig == _hModesSig && (_hModes.Child != null) == (sig.Length > 0)) return;
        _hModesSig = sig;

        // Keep keyboard / controller focus on the same button across the rebuild
        int focused = -1;
        FocusState focusState = FocusState.Unfocused;
        if (_hModes.Child is Grid old)
            for (int i = 0; i < old.Children.Count; i++)
                if (old.Children[i] is Button ob && ob.FocusState != FocusState.Unfocused) { focused = i; focusState = ob.FocusState; break; }

        var grid = card == null ? null : _window.BuildTabsDisplayModeSwitch(card, RefreshHeaderSoon);
        _hModes.Child = grid;
        _hModes.Visibility = grid == null ? Visibility.Collapsed : Visibility.Visible;
        if (grid != null && focused >= 0 && focused < grid.Children.Count && grid.Children[focused] is Button nb)
        {
            void OnLoaded(object s, RoutedEventArgs e) { nb.Loaded -= OnLoaded; nb.Focus(focusState); }
            nb.Loaded += OnLoaded;
        }
    }

    /// <summary>Hover colours are read when a button loads, so a toggle that changes look is replaced.</summary>
    private Button ReplaceToggle(Button old, int column, string label, bool on, Action<RoutedEventArgs> click)
    {
        var b = MakeToggle(label, on, click);
        b.Tag = true;
        Grid.SetColumn(b, column);
        // Pressed with the controller / keyboard: the old button had focus. Removing it would send
        // focus to the next control, so hand it to the replacement (same focus look) once it's loaded.
        var focus = old.FocusState;
        if (focus != FocusState.Unfocused)
        {
            b.FocusVisualPrimaryBrush = old.FocusVisualPrimaryBrush;
            b.FocusVisualPrimaryThickness = old.FocusVisualPrimaryThickness;
            b.FocusVisualSecondaryBrush = old.FocusVisualSecondaryBrush;
            b.FocusVisualSecondaryThickness = old.FocusVisualSecondaryThickness;
            void OnLoaded(object s, RoutedEventArgs e) { b.Loaded -= OnLoaded; b.Focus(focus); }
            b.Loaded += OnLoaded;
        }
        int idx = _hToggles!.Children.IndexOf(old);
        if (idx >= 0) _hToggles.Children[idx] = b; else _hToggles.Children.Add(b);
        return b;
    }

    private static Border MakeChip(string text, bool accent) => new()
    {
        Padding = new Thickness(10, 3, 10, 3),
        CornerRadius = new CornerRadius(6),
        Background = TabsTheme.B(accent ? "#141F33" : "#151C29"),
        BorderBrush = TabsTheme.B(accent ? "#2A3D63" : "#263042"),
        BorderThickness = new Thickness(1),
        Child = new TextBlock
        {
            Text = text,
            FontSize = 12,
            Foreground = TabsTheme.B(accent ? "#A9C6FF" : TabsTheme.TextControl),
        },
    };

    /// <summary>A non-accent chip holding one Segoe Fluent Icons glyph.</summary>
    private static Border MakeGlyphChip(string glyph) => new()
    {
        Padding = new Thickness(10, 3, 10, 3),
        CornerRadius = new CornerRadius(6),
        Background = TabsTheme.B("#151C29"),
        BorderBrush = TabsTheme.B("#263042"),
        BorderThickness = new Thickness(1),
        Child = new FontIcon
        {
            Glyph = glyph,
            FontSize = 13,
            Foreground = TabsTheme.B(TabsTheme.TextControl),
        },
    };

    private static void MakeClickable(Border el, Action onClick)
    {
        TabsTheme.UseHandCursor(el);
        el.Tapped += (s, e) => onClick();
    }
}
