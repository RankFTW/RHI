// MainWindow.DisplayModes.cs -- Display modes on the game page: the mode switch (Classic+ header beside HDR / RES;
// Tabs and Spotlight header under the HDR / Resolution toggles, built by DetailLayoutHost.Header), the game menu's
// "Display mode" submenu, the HDR / RES buttons' state when a mode sets them, and the per-game dialog (what the game
// swaps, and its values per mode). Shown only while Settings › Display › Display modes is on.
// Data and file work: MainViewModel.DisplayModes.cs, Services/DisplayMode*.cs.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    private StackPanel? _dmClassicHost;
    private bool _dmSwitching;

    /// <summary>Items written to the NVIDIA profile: the DLSS / Driver sections are rebuilt after a switch that wrote one.</summary>
    private static readonly HashSet<string> DmDriverItems = new(StringComparer.OrdinalIgnoreCase)
    {
        DisplayModeItemKeys.DriverFpsCap, DisplayModeItemKeys.MfgMode, DisplayModeItemKeys.DlssSrPreset,
        DisplayModeItemKeys.DlssSrScale, DisplayModeItemKeys.DlssRrPreset, DisplayModeItemKeys.DlssRrScale,
        DisplayModeItemKeys.RtxHdrPeak,
    };

    // ── HDR / RES header buttons ─────────────────────────────────────────────

    /// <summary>Colours and tooltips of the Classic header's HDR / RES buttons (the Tabs header copies them).</summary>
    internal void RefreshHeaderLaunchToggles(GameCardViewModel card)
    {
        var (hdrOn, hdrSource) = ResolveHdrButton(card);
        // Settings › Display can hide either button; what it's set to still applies at launch
        DetailHdrToggleBtn.Visibility = ViewModel.Settings.ShowHdrLaunchButton ? Visibility.Visible : Visibility.Collapsed;
        DetailHdrToggleBtn.Tag = card;
        DetailHdrToggleText.Text = "HDR";
        StyleClassicToggle(DetailHdrToggleBtn, DetailHdrToggleText, hdrOn);
        ToolTipService.SetToolTip(DetailHdrToggleBtn, DetailPanelBuilder.HdrToggleTooltip(hdrOn, hdrSource));

        if (FeatureFlags.ResolutionControl && ViewModel.Settings.ShowResLaunchButton)
        {
            var (resOn, resSource) = ResolveResButton(card);
            DetailResToggleBtn.Visibility = Visibility.Visible;
            DetailResToggleBtn.Tag = card;
            DetailResToggleText.Text = "RES";
            StyleClassicToggle(DetailResToggleBtn, DetailResToggleText, resOn);
            ToolTipService.SetToolTip(DetailResToggleBtn, DetailPanelBuilder.ResToggleTooltip(resOn, resSource));
        }
        else
        {
            DetailResToggleBtn.Visibility = Visibility.Collapsed;
        }
    }

    /// <summary>Settings › Display showed or hid the HDR / Resolution buttons: update the shown game's header.</summary>
    internal void RefreshLaunchButtonsShown()
    {
        if (ViewModel.SelectedGame is not { } card) return;
        RefreshHeaderLaunchToggles(card);
        _detailPanelBuilder?.Layout.RefreshHeader();
    }

    private static void StyleClassicToggle(Button btn, TextBlock text, bool active)
    {
        btn.Background = UIFactory.Brush(active ? ResourceKeys.AccentPurpleBgBrush : ResourceKeys.SurfaceOverlayBrush);
        btn.BorderBrush = UIFactory.Brush(active ? ResourceKeys.AccentPurpleBorderBrush : ResourceKeys.BorderSubtleBrush);
        text.Foreground = UIFactory.Brush(active ? ResourceKeys.AccentPurpleBrush : ResourceKeys.ChipTextBrush);
    }

    /// <summary>HDR on launch for the game and where that comes from (its display mode, its own setting, or Settings).</summary>
    private (bool On, string Source) ResolveHdrButton(GameCardViewModel card)
    {
        if (ViewModel.DisplayModeOwnsHdr(card) && ViewModel.DisplayModeHdrOn(card) is bool modeOn)
            return (modeOn, L("set by its {0} display mode", ViewModel.ActiveDisplayModeName(card)));
        var ov = _gameNameService.HdrToggleOverrides.TryGetValue(card.GameName, out var v) ? v : null;
        return ov != null
            ? (string.Equals(ov, "On", StringComparison.OrdinalIgnoreCase), L("set for this game"))
            : (ViewModel.Settings.HdrAutoToggle, L("following Settings › Display & HDR"));
    }

    private (bool On, string Source) ResolveResButton(GameCardViewModel card)
    {
        if (ViewModel.DisplayModeOwnsResolution(card) && ViewModel.DisplayModeResolution(card) is { } mv)
        {
            var name = ViewModel.ActiveDisplayModeName(card);
            if (mv.Equals("Off", StringComparison.OrdinalIgnoreCase)) return (false, L("set by its {0} display mode", name));
            if (mv.Equals("On", StringComparison.OrdinalIgnoreCase)) return (true, L("set by its {0} display mode", name));
            var r = ResolutionToggleService.DisplayResolution.Parse(mv);
            return (true, L("set by its {0} display mode: {1}", name, r?.Label ?? mv));
        }
        var ov = _gameNameService.ResToggleOverrides.TryGetValue(card.GameName, out var v) ? v : null;
        return ov != null
            ? (string.Equals(ov, "On", StringComparison.OrdinalIgnoreCase), L("set for this game"))
            : (ViewModel.Settings.ResolutionAutoToggle, L("following Settings › Display & HDR"));
    }

    /// <summary>HDR button click while the game's display mode sets HDR: flips it for the current mode. False = not handled.</summary>
    private bool ToggleHdrForDisplayMode(GameCardViewModel card)
    {
        if (!ViewModel.DisplayModeOwnsHdr(card)) return false;
        bool on = ResolveHdrButton(card).On;
        if (ViewModel.SetDisplayModeLaunchValue(card, DisplayModeItemKeys.Hdr, on ? "Off" : "On") is { } why)
            ShowStatusBarMessage(why, TimeSpan.FromSeconds(10));
        RefreshHeaderLaunchToggles(card);
        return true;
    }

    private bool ToggleResForDisplayMode(GameCardViewModel card)
    {
        if (!ViewModel.DisplayModeOwnsResolution(card)) return false;
        bool on = ResolveResButton(card).On;
        if (ViewModel.SetDisplayModeLaunchValue(card, DisplayModeItemKeys.Resolution, on ? "Off" : "On") is { } why)
            ShowStatusBarMessage(why, TimeSpan.FromSeconds(10));
        RefreshHeaderLaunchToggles(card);
        return true;
    }

    // ── Mode switch ──────────────────────────────────────────────────────────

    /// <summary>
    /// Classic+ header: mode buttons + ⚙ at the end of the second row (after the mod file badge), built in C#
    /// (XAML constraint). Not in the first row: Launch, HDR, RES and the links already fill it, and with Ultra+ /
    /// UW Fix links the extra chips made the links run under the store / engine badges.
    /// </summary>
    internal void RefreshClassicDisplayModeSwitch(GameCardViewModel card)
    {
        try
        {
            if (_dmClassicHost == null)
            {
                if (DetailInstalledFileBadge.Parent is not Panel row) return;
                _dmClassicHost = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
                row.Children.Add(_dmClassicHost);
                // Modes added / renamed / switched (Settings card, game menu, Switch all): redraw the shown game's switch
                ViewModel.DisplayModesChanged += () => DispatcherQueue.TryEnqueue(() => RefreshDisplayModeUi());
            }
            _dmClassicHost.Children.Clear();
            if (!ViewModel.DisplayModesOn)
            {
                _dmClassicHost.Visibility = Visibility.Collapsed;
                return;
            }
            _dmClassicHost.Visibility = Visibility.Visible;
            // Divider between the mod badges and the mode switch
            _dmClassicHost.Children.Add(new Border { Width = 1, Height = 16, Background = UIFactory.Brush(ResourceKeys.BorderSubtleBrush), Margin = new Thickness(0, 0, 4, 0) });

            var modes = ViewModel.DisplayModeStore.ModesFor(MainViewModel.DisplayModeKey(card));
            var active = ViewModel.ActiveDisplayModeId(card);
            if (modes.Count <= 4)
            {
                foreach (var m in modes)
                {
                    bool on = m.Id.Equals(active, StringComparison.OrdinalIgnoreCase);
                    var text = new TextBlock { Text = m.Name, FontSize = 11 };
                    var b = MakeClassicChip(text);
                    StyleClassicToggle(b, text, on);
                    ToolTipService.SetToolTip(b, ModeButtonTooltip(card, m.Name, on));
                    string? id = on ? null : m.Id; // the active mode again = turn it off
                    b.Click += (s, e) => UIFactory.Safe(async () => await SwitchDisplayModeFromUiAsync(card, id));
                    _dmClassicHost.Children.Add(b);
                }
            }
            else
            {
                var text = new TextBlock { Text = active == null ? L("Off") : ViewModel.ActiveDisplayModeName(card), FontSize = 11 };
                var b = MakeClassicChip(text);
                StyleClassicToggle(b, text, active != null);
                ToolTipService.SetToolTip(b, L("Display mode. Click to switch."));
                b.Click += (s, e) => ShowDisplayModeMenu(card, b);
                _dmClassicHost.Children.Add(b);
            }
            var cogText = new TextBlock { Text = "⚙", FontSize = 11 };
            var cog = MakeClassicChip(cogText);
            StyleClassicToggle(cog, cogText, false);
            ToolTipService.SetToolTip(cog, L("Display mode settings for this game: its mode, and a Custom mode just for this game"));
            cog.Click += (s, e) => UIFactory.Safe(async () => await ShowDisplayModeGameDialogAsync(card));
            _dmClassicHost.Children.Add(cog);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or ArgumentException)
        {
            CrashReporter.Log($"[MainWindow.RefreshClassicDisplayModeSwitch] {ex.Message}");
        }
    }

    private static Button MakeClassicChip(TextBlock content) => new()
    {
        Content = content,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(6),
        Padding = new Thickness(6, 4, 6, 4), // compact: the Classic+ header row is already full
        MinWidth = 0,
        MinHeight = 0,
        FontSize = 11,
    };

    /// <summary>Tabs / Spotlight header row: one button per mode (purple = active) and a ⚙. Null when modes are off.</summary>
    internal Grid? BuildTabsDisplayModeSwitch(GameCardViewModel card, Action afterChange)
    {
        if (!ViewModel.DisplayModesOn) return null;
        var modes = ViewModel.DisplayModeStore.ModesFor(MainViewModel.DisplayModeKey(card));
        var active = ViewModel.ActiveDisplayModeId(card);
        var grid = new Grid { ColumnSpacing = 8 };

        void AddButton(Button b, bool star)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = star ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            Grid.SetColumn(b, grid.ColumnDefinitions.Count - 1);
            grid.Children.Add(b);
        }

        if (modes.Count <= 4)
        {
            foreach (var m in modes)
            {
                bool on = m.Id.Equals(active, StringComparison.OrdinalIgnoreCase);
                var b = new Button
                {
                    Content = new TextBlock { Text = m.Name, TextTrimming = TextTrimming.CharacterEllipsis },
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(8, 0, 8, 0),
                };
                TabsTheme.Apply(b, DetailLayoutHost.ToggleLook(on), height: 36, fontSize: 12);
                ToolTipService.SetToolTip(b, ModeButtonTooltip(card, m.Name, on));
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, L("{0} display mode", m.Name));
                string? id = on ? null : m.Id; // the active mode again = turn it off
                b.Click += (s, e) => UIFactory.Safe(async () => { await SwitchDisplayModeFromUiAsync(card, id); afterChange(); });
                AddButton(b, true);
            }
        }
        else
        {
            var b = new Button { Content = L("Display mode: {0}", active == null ? L("Off") : ViewModel.ActiveDisplayModeName(card)), HorizontalAlignment = HorizontalAlignment.Stretch };
            TabsTheme.Apply(b, DetailLayoutHost.ToggleLook(active != null), height: 36, fontSize: 12);
            ToolTipService.SetToolTip(b, L("Display mode. Click to switch."));
            b.Click += (s, e) => ShowDisplayModeMenu(card, b, afterChange);
            AddButton(b, true);
        }

        var cog = new Button { Width = 36, Padding = new Thickness(0), Content = TabsTheme.Icon("", 15) };
        TabsTheme.Apply(cog, TabsTheme.IconButton with { Fg = TabsTheme.TextSecondary }, height: 36);
        ToolTipService.SetToolTip(cog, L("Display mode settings for this game: its mode, and a Custom mode just for this game"));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(cog, L("Display mode settings"));
        cog.Click += (s, e) => UIFactory.Safe(async () => { await ShowDisplayModeGameDialogAsync(card); afterChange(); });
        AddButton(cog, false);
        return grid;
    }

    private string ModeButtonTooltip(GameCardViewModel card, string modeName, bool on)
    {
        var items = ViewModel.DisplayModeStore.ItemsFor(MainViewModel.DisplayModeKey(card))
            .Select(DisplayModeItems.Get).Where(i => i != null).Select(i => L(i!.Label)).ToList();
        var what = items.Count == 0 ? L("nothing yet (set what modes change in Settings › Display › Display modes, or per game with the ⚙)") : string.Join(", ", items);
        return on
            ? L("{0} mode is active for this game.\nSwaps: {1}.\nClick to turn it off: the game goes back to your global settings.", modeName, what)
            : L("Switch this game to {0} mode.\nSwaps: {1}.", modeName, what);
    }

    private void ShowDisplayModeMenu(GameCardViewModel card, FrameworkElement anchor, Action? afterChange = null)
    {
        var menu = new MenuFlyout();
        var active = ViewModel.ActiveDisplayModeId(card);
        var off = new ToggleMenuFlyoutItem { Text = L("Off (global settings)"), IsChecked = active == null };
        off.Click += (s, e) => UIFactory.Safe(async () => { await SwitchDisplayModeFromUiAsync(card, null); afterChange?.Invoke(); });
        menu.Items.Add(off);
        foreach (var m in ViewModel.DisplayModeStore.ModesFor(MainViewModel.DisplayModeKey(card)))
        {
            var item = new ToggleMenuFlyoutItem { Text = m.Name, IsChecked = m.Id.Equals(active, StringComparison.OrdinalIgnoreCase) };
            var id = m.Id;
            item.Click += (s, e) => UIFactory.Safe(async () => { await SwitchDisplayModeFromUiAsync(card, id); afterChange?.Invoke(); });
            menu.Items.Add(item);
        }
        menu.ShowAt(anchor);
    }

    /// <summary>Switches the game (null = turn its mode off) and reports the result (status bar, controller toast). Refreshes the header.</summary>
    internal async Task SwitchDisplayModeFromUiAsync(GameCardViewModel card, string? modeId)
    {
        if (_dmSwitching) return;
        _dmSwitching = true;
        try
        {
            string? refusal = null;
            var result = await ViewModel.SwitchDisplayModeAsync(card, modeId, r => refusal = r);
            var message = refusal ?? result?.Summary;
            if (message != null)
            {
                ShowStatusBarMessage(message, TimeSpan.FromSeconds(10));
                if (_padHints?.Visibility == Visibility.Visible) ShowPadToast(message, 5000);
            }
            if (result == null) return;
            RefreshDisplayModeUi(card);
            if (result.Items.Any(i => i.Written && DmDriverItems.Contains(i.Item.Key))
                && ReferenceEquals(ViewModel.SelectedGame, card))
                _detailPanelBuilder.BuildOverridesPanel(card); // DLSS / Driver sections show the new values
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            CrashReporter.Log($"[MainWindow.SwitchDisplayModeFromUiAsync] '{card.GameName}' — {ex.Message}");
            ShowStatusBarMessage(L("Couldn't switch display mode: {0}", ex.Message), TimeSpan.FromSeconds(8));
        }
        finally
        {
            _dmSwitching = false;
        }
    }

    /// <summary>Redraws the mode switch and HDR / RES buttons for the shown game.</summary>
    internal void RefreshDisplayModeUi(GameCardViewModel? card = null)
    {
        card ??= ViewModel.SelectedGame;
        if (card == null || !ReferenceEquals(ViewModel.SelectedGame, card)) return;
        RefreshHeaderLaunchToggles(card);
        RefreshClassicDisplayModeSwitch(card);
        _detailPanelBuilder.Layout.RefreshHeader();
    }

    /// <summary>The game menu's "Display mode" submenu (null while modes are off).</summary>
    private MenuFlyoutSubItem? BuildDisplayModeMenu(GameCardViewModel card)
    {
        if (!ViewModel.DisplayModesOn) return null;
        var sub = new MenuFlyoutSubItem { Text = L("Display mode") };
        var active = ViewModel.ActiveDisplayModeId(card);
        var off = new ToggleMenuFlyoutItem { Text = L("Off (global settings)"), IsChecked = active == null };
        off.Click += async (s, e) =>
        {
            try { await SwitchDisplayModeFromUiAsync(card, null); }
            catch (Exception ex) when (ex is InvalidOperationException) { CrashReporter.Log($"[MainWindow.DisplayModeMenu] {ex.Message}"); }
        };
        sub.Items.Add(off);
        foreach (var m in ViewModel.DisplayModeStore.ModesFor(MainViewModel.DisplayModeKey(card)))
        {
            var item = new ToggleMenuFlyoutItem { Text = m.Name, IsChecked = m.Id.Equals(active, StringComparison.OrdinalIgnoreCase) };
            var id = m.Id;
            item.Click += async (s, e) =>
            {
                try { await SwitchDisplayModeFromUiAsync(card, id); }
                catch (Exception ex) when (ex is InvalidOperationException) { CrashReporter.Log($"[MainWindow.DisplayModeMenu] {ex.Message}"); }
            };
            sub.Items.Add(item);
        }
        sub.Items.Add(new MenuFlyoutSeparator());
        var settings = new MenuFlyoutItem { Text = L("Display mode settings...") };
        settings.Click += (s, e) => UIFactory.Safe(async () => await ShowDisplayModeGameDialogAsync(card));
        sub.Items.Add(settings);
        return sub;
    }

    // ── Per-game dialog ──────────────────────────────────────────────────────

    /// <summary>The game's mode, and its own Custom mode (made here, shown only for this game).</summary>
    internal async Task ShowDisplayModeGameDialogAsync(GameCardViewModel card)
    {
        try
        {
            var vm = ViewModel;
            var store = vm.DisplayModeStore;
            var key = MainViewModel.DisplayModeKey(card);
            var items = DisplayModeItems.All;

            var ctx = vm.BuildDisplayModeContext(card);
            var reasons = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string?> inGame = new(StringComparer.OrdinalIgnoreCase);
            await Task.Run(() =>
            {
                foreach (var i in items) reasons[i.Key] = DisplayModeService.Unavailable(ctx, i);
                inGame = vm.DisplayModeService.ReadCurrent(ctx, items);
            });

            var cog = new CogDialog(L("Display Mode Settings"), Content.XamlRoot);
            cog.AddIntro(L("Pick the display mode for {0}. Your modes from Settings › Display › Display modes apply to every game. " +
                         "Below you can make a Custom mode just for this game: it shows beside your other modes only here, and changes only " +
                         "what you tick in it. Off = no mode: the game uses your global settings.", card.GameName));
            if (!vm.DisplayModesOn)
                cog.AddWarning(L("Display modes are off. Turn them on in Settings › Display to show the switch on game pages."));
            if (card.IsRunning)
                cog.AddWarning(L("The game is running. Close it before switching modes."));

            // ── Mode ──
            cog.AddSection(L("Mode"));
            var modes = store.ModesFor(key).ToList();
            bool rebuildingCombo = false;
            ComboBox? modeCombo = null;
            var customPanel = new StackPanel { Spacing = 8 };
            List<string> ModeChoices() => new[] { L("Off") }.Concat(modes.Select(m => m.Name)).ToList();
            int ActiveIndex() => modes.FindIndex(m => m.Id.Equals(store.ActiveModeId(key) ?? "", StringComparison.OrdinalIgnoreCase)) + 1;
            modeCombo = cog.AddCombo(L("Current mode"),
                L("Switching writes that mode's values to the game. Pick the current mode again to re-apply them. " +
                "Off writes your global settings back (and what the game had before modes, for settings without a global value)."),
                ModeChoices(), ActiveIndex(), i =>
                {
                    if (rebuildingCombo) return true;
                    if (!vm.DisplayModesOn) { cog.SetError(L("Turn display modes on in Settings › Display first.")); return false; }
                    _ = SwitchFromDialogAsync(i == 0 ? null : modes[i - 1].Id);
                    return true;
                });

            void RefreshModeCombo()
            {
                modes = store.ModesFor(key).ToList();
                if (modeCombo == null) return;
                rebuildingCombo = true;
                modeCombo.ItemsSource = ModeChoices();
                modeCombo.SelectedIndex = ActiveIndex();
                rebuildingCombo = false;
            }

            async Task SwitchFromDialogAsync(string? id)
            {
                string? refusal = null;
                var result = await vm.SwitchDisplayModeAsync(card, id, r => refusal = r);
                RefreshModeCombo();
                if (refusal != null) { cog.SetError(refusal); return; }
                if (result == null) return;
                if (result.Completed) cog.SetSuccess(result.Summary);
                else cog.SetError(result.Summary);
                RefreshDisplayModeUi(card);
                inGame = await Task.Run(() => vm.DisplayModeService.ReadCurrent(ctx, items));
                BuildCustom();
            }

            // ── Custom mode for this game ──
            cog.AddSection(L("Custom mode for {0}", card.GameName));
            cog.AddContent(customPanel);

            void Report(string text, bool error) { if (error) cog.SetError(text); else cog.SetSuccess(text); }

            void BuildCustom()
            {
                customPanel.Children.Clear();
                if (!store.HasCustom(key))
                {
                    customPanel.Children.Add(MutedLine(L("Make a mode just for this game: tick the settings it changes and set their values. " +
                        "It shows as Custom beside your other modes, only for this game, and wins over them while it's picked.")));
                    customPanel.Children.Add(cog.MakeButton(L("Create custom mode"), CogButtonKind.Primary, () =>
                    {
                        vm.CreateCustomDisplayMode(card);
                        RefreshModeCombo();
                        BuildCustom();
                        RefreshDisplayModeUi(card);
                        cog.SetSuccess(L("Custom mode made. Tick what it changes, then pick Custom as the current mode."));
                    }));
                    return;
                }

                bool inCustom = DisplayModeStore.IsCustom(store.ActiveModeId(key));
                customPanel.Children.Add(MutedLine(inCustom
                    ? L("The game is in Custom: changes here are written to it now. Settings you don't tick get the game's normal values.")
                    : L("Tick the settings Custom changes and set their values. Settings you don't tick get the game's normal values while it's in Custom. Pick Custom as the current mode above to use it.")));

                foreach (var group in DisplayModeItems.Groups)
                {
                    var head = TabsTheme.SectionHeading(L(group));
                    head.FontSize = 11;
                    head.Margin = new Thickness(0, 6, 0, 0);
                    customPanel.Children.Add(head);
                    foreach (var item in items.Where(i => i.Group == group))
                        customPanel.Children.Add(CustomRow(item, inCustom));
                }

                var delete = cog.MakeButton(L("Delete custom mode"), CogButtonKind.Danger, async () =>
                {
                    bool deleted = await vm.DeleteCustomDisplayModeAsync(card);
                    RefreshModeCombo();
                    inGame = await Task.Run(() => vm.DisplayModeService.ReadCurrent(ctx, items));
                    BuildCustom();
                    RefreshDisplayModeUi(card);
                    if (!deleted)
                        cog.SetError(L("Couldn't delete the mode. Close any running games and retry after restoring their settings."));
                    else cog.SetSuccess(inCustom ? L("Custom mode deleted. The game's mode is off: it's back on your global settings.") : L("Custom mode deleted."));
                }, L("Removes this game's Custom mode. If the game is in it, its mode is turned off first."));
                delete.Margin = new Thickness(0, 8, 0, 0);
                customPanel.Children.Add(delete);
            }

            // One setting: tick | name | its value (only while ticked)
            FrameworkElement CustomRow(DisplayModeItem item, bool inCustom)
            {
                bool on = store.InCustom(key, item.Key);
                var reason = reasons.TryGetValue(item.Key, out var r) ? r : null;
                var grid = new Grid { ColumnSpacing = CogDialog.ColumnGap };
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(CogDialog.LabelColumnWidth + 60) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var cb = new CheckBox
                {
                    Content = new TextBlock { Text = L(item.Label), FontSize = 12, TextWrapping = TextWrapping.Wrap },
                    IsChecked = on,
                    MinWidth = 0,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                ToolTipService.SetToolTip(cb, reason == null ? L(item.Help) : L("{0}\n\nNot available for this game now: {1}.", L(item.Help), L(reason)));
                cb.Checked += (_, _) => UIFactory.Safe(async () => await TickAsync(item, true));
                cb.Unchecked += (_, _) => UIFactory.Safe(async () => await TickAsync(item, false));
                grid.Children.Add(cb);

                FrameworkElement right;
                if (on)
                {
                    var unset = item.AtLaunch ? L("Not set (the game's own setting)") : L("Not set (normal value)");
                    right = DisplayModeEditor.Build(item, store.CustomValue(key, item.Key), unset,
                        v => vm.SetCustomDisplayModeItemAsync(card, item, true, v), Report);
                    right.HorizontalAlignment = HorizontalAlignment.Stretch;
                }
                else
                {
                    string note = reason != null ? L("Not available now: {0}", L(reason))
                        : item.AtLaunch ? L("Not changed (used when RHI launches the game)")
                        : inGame.TryGetValue(item.Key, out var now) && now != null ? L("Not changed (now {0})", item.Format(now))
                        : L("Not changed");
                    right = new TextBlock
                    {
                        Text = note,
                        FontSize = 12,
                        TextWrapping = TextWrapping.Wrap,
                        VerticalAlignment = VerticalAlignment.Center,
                        Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush),
                    };
                }
                right.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(right, 1);
                grid.Children.Add(right);
                return grid;
            }

            async Task TickAsync(DisplayModeItem item, bool on)
            {
                // A newly ticked setting starts at what the game has now, so ticking alone changes nothing
                var value = store.CustomValue(key, item.Key)
                    ?? (inGame.TryGetValue(item.Key, out var now) ? now : null);
                var problem = await vm.SetCustomDisplayModeItemAsync(card, item, on, value);
                if (problem != null) cog.SetError(L(problem));
                BuildCustom();
                RefreshDisplayModeUi(card);
            }

            BuildCustom();

            await cog.ShowAsync();
            RefreshDisplayModeUi(card);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or ArgumentException)
        {
            CrashReporter.Log($"[MainWindow.ShowDisplayModeGameDialogAsync] '{card.GameName}' — {ex.Message}");
        }
    }

    private static TextBlock MutedLine(string text) => new()
    {
        Text = text,
        FontSize = 12,
        TextWrapping = TextWrapping.Wrap,
        Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
    };
}
