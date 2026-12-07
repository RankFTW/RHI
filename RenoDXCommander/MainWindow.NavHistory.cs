// MainWindow.NavHistory.cs — back / forward like a browser (issue #208): mouse buttons 4 / 5 and Alt+Left / Alt+Right,
// plus Left / Right arrow keys to step between open Spotlight section panels.
// A step is a page (Games, Settings, About, Quick Start) plus:
//   - GameView: selected game, active tab (Tabs layout), or open Spotlight panel
//   - Settings: active Settings section (on intentional jump / tab switch, not passive scroll)
// Opening a transient layer (embedded ⚙ or Spotlight artwork picker) clears the forward stack so Forward never
// unexpectedly jumps to an old game after Back closes it.
// Keyboard arrowing through the game list coalesces within NavCoalesce (600 ms); mouse clicks are always recorded.
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Windows.System;
using Windows.UI.Core;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    private sealed record NavEntry(
        AppPage Page,
        string? Game,
        string? Tab,
        string? SpotlightPanel,
        string? SettingsSection);

    private const int NavMaxSteps = 50;
    private static readonly TimeSpan NavCoalesce = TimeSpan.FromMilliseconds(600);

    private readonly List<NavEntry> _navBack = new();
    private readonly List<NavEntry> _navForward = new();
    private NavEntry? _navCurrent;
    private DateTime _navCurrentAt;
    private DateTime _lastKeyNavAt;
    /// <summary>True when the most recent pointer press was Mouse4/Mouse5, so WinUI's DoubleTapped on GameList/_shelf never launches a game.</summary>
    internal bool LastPointerWasXButton { get; private set; }
    /// <summary>Set while a back / forward step is being applied, so it isn't recorded as a new step.</summary>
    private bool _navApplying;
    private string? _pendingNavPanel;
    private string? _pendingNavPanelGame;

    /// <summary>Called once from the constructor, after ViewModel is set.</summary>
    private void SetUpNavHistory()
    {
        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MainViewModel.CurrentPage) or nameof(MainViewModel.SelectedGame))
            {
                if (DispatcherQueue.HasThreadAccess) RecordNavStep();
                else DispatcherQueue.TryEnqueue(RecordNavStep);
            }
        };
        if (Content is UIElement root)
        {
            root.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(Root_NavPointerPressed), handledEventsToo: true);
            root.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(Root_NavKeyDown), handledEventsToo: true);
        }
    }

    /// <summary>Called when a Tabs tab, Spotlight panel, or Settings section changes.</summary>
    internal void OnNavStateChanged()
    {
        if (_navApplying) return;
        if (DispatcherQueue.HasThreadAccess) RecordNavStep();
        else DispatcherQueue.TryEnqueue(RecordNavStep);
    }

    /// <summary>
    /// Called when a transient in-page layer opens (embedded ⚙ settings or Spotlight artwork picker).
    /// Clears the forward stack so pressing Back to close it and then Forward never jumps to an older game.
    /// </summary>
    internal void OnTransientNavLayerOpened()
    {
        if (_navApplying) return;
        _navForward.Clear();
    }

    /// <summary>Opens a Spotlight panel deferred until a Back / Forward game switch finishes populating.</summary>
    internal void ApplyPendingNavPanel(GameCardViewModel card)
    {
        var panel = _pendingNavPanel;
        var expectedGame = _pendingNavPanelGame;
        _pendingNavPanel = null;
        _pendingNavPanelGame = null;
        if (panel == null || !_detailPanelBuilder.Layout.IsSpotlight) return;
        var key = GameKey.FromCard(card.GameName, card.Source).ToKey();
        if (!string.Equals(key, expectedGame, StringComparison.OrdinalIgnoreCase)) return;

        _navApplying = true;
        try
        {
            _detailPanelBuilder.Layout.OpenPanel(panel);
        }
        finally
        {
            _navApplying = false;
            _navCurrent = CurrentNavEntry();
            _navCurrentAt = DateTime.MinValue;
        }
    }

    private NavEntry CurrentNavEntry()
    {
        var page = ViewModel.CurrentPage;
        if (page == AppPage.GameView)
        {
            string? game = ViewModel.SelectedGame is { } g
                ? GameKey.FromCard(g.GameName, g.Source).ToKey()
                : null;
            var layout = _detailPanelBuilder.Layout;
            string? tab = layout.Layout == MainLayout.Tabs ? layout.SelectedTabKey : null;
            string? panel = layout.IsSpotlight && layout.IsPanelOpen && DetailLayoutHost.IsRecordablePanel(layout.PanelKey)
                ? layout.PanelKey
                : null;
            return new NavEntry(page, game, tab, panel, null);
        }
        if (page == AppPage.Settings)
            return new NavEntry(page, null, null, null, _settingsHandler.CurrentSectionKey);
        return new NavEntry(page, null, null, null, null);
    }

    private void RecordNavStep()
    {
        if (_navApplying) return;
        _pendingNavPanel = null;
        _pendingNavPanelGame = null;

        var entry = CurrentNavEntry();
        if (entry == _navCurrent) return;
        var now = DateTime.UtcNow;

        bool isKeyboardCoalesce = _navCurrent is { Page: AppPage.GameView } cur
            && entry.Page == AppPage.GameView
            && cur.Game != entry.Game
            && (cur.Game == null || ((now - _lastKeyNavAt) < NavCoalesce && (now - _navCurrentAt) < NavCoalesce));

        if (!isKeyboardCoalesce && _navCurrent != null)
        {
            _navBack.Add(_navCurrent);
            if (_navBack.Count > NavMaxSteps) _navBack.RemoveAt(0);
            _navForward.Clear();
        }
        _navCurrent = entry;
        _navCurrentAt = now;
    }

    private void Root_NavPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var props = e.GetCurrentPoint(null).Properties;
        if (props.IsXButton1Pressed) { LastPointerWasXButton = true; e.Handled = true; NavigateHistory(back: true); }
        else if (props.IsXButton2Pressed) { LastPointerWasXButton = true; e.Handled = true; NavigateHistory(back: false); }
        else if (props.IsLeftButtonPressed) { LastPointerWasXButton = false; }
    }

    private void Root_NavKeyDown(object sender, KeyRoutedEventArgs e)
    {
        static bool Down(VirtualKey k) => InputKeyboardSource.GetKeyStateForCurrentThread(k).HasFlag(CoreVirtualKeyStates.Down);
        bool alt = Down(VirtualKey.Menu);
        bool ctrl = Down(VirtualKey.Control);
        bool shift = Down(VirtualKey.Shift);

        // Track keyboard list navigation so rapid arrowing through games still coalesces (mouse clicks never do)
        if (!alt && !ctrl && e.Key is VirtualKey.Up or VirtualKey.Down or VirtualKey.Left or VirtualKey.Right
            or VirtualKey.PageUp or VirtualKey.PageDown or VirtualKey.Home or VirtualKey.End)
        {
            _lastKeyNavAt = DateTime.UtcNow;
        }

        if (e.Key is not (VirtualKey.Left or VirtualKey.Right)) return;

        // Alt+Left / Alt+Right: Back / Forward history
        if (alt && !ctrl && !shift)
        {
            e.Handled = true;
            NavigateHistory(back: e.Key == VirtualKey.Left);
            return;
        }

        // Plain Left / Right in Spotlight with a steppable section panel open: flip between sections
        if (!e.Handled && !alt && !ctrl && !shift
            && ViewModel.HasInitialized
            && ViewModel.CurrentPage == AppPage.GameView
            && Content?.XamlRoot is { } xamlRoot
            && TopPopup(xamlRoot, null) == null
            && !IsHorizontalControlFocused(xamlRoot)
            && _detailPanelBuilder.Layout is { IsSpotlight: true, CanStepPanel: true } layout)
        {
            if (layout.StepPanel(e.Key == VirtualKey.Left ? -1 : 1))
                e.Handled = true;
        }
    }

    private static bool IsHorizontalControlFocused(XamlRoot xamlRoot) =>
        FocusManager.GetFocusedElement(xamlRoot) is TextBox or PasswordBox or RichEditBox or NumberBox or Slider or ScrollBar;

    /// <summary>One step back or forward. Back closes a transient ⚙ / artwork picker first, else steps history.</summary>
    private void NavigateHistory(bool back)
    {
        try
        {
            // Not during the first load (Settings is locked then), and not over a dialog, drop-down or menu
            if (!ViewModel.HasInitialized) return;
            if (Content?.XamlRoot is not { } xamlRoot || TopPopup(xamlRoot, null) != null) return;

            var layout = _detailPanelBuilder.Layout;
            // Embedded ⚙ or non-recordable Spotlight panel (artwork picker): Back closes it first
            if (back && (layout.IsCogOpen || (layout.IsPanelOpen && !DetailLayoutHost.IsRecordablePanel(layout.PanelKey))))
            {
                if (CloseInPageLayer()) return;
            }

            RecordNavStep(); // the current place, in case a change is still queued
            var current = _navCurrent;
            var from = back ? _navBack : _navForward;
            var to = back ? _navForward : _navBack;
            while (from.Count > 0)
            {
                var entry = from[^1];
                from.RemoveAt(from.Count - 1);
                if (!CanApplyNavEntry(entry) || IsNoOpNavEntry(entry, current)) continue;
                if (current != null) to.Add(current);
                ApplyNavEntry(entry);
                return;
            }

            // Fallback: if Back history is empty while a Spotlight panel is still open, close it
            if (back && CloseInPageLayer()) return;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            CrashReporter.Log($"[MainWindow.NavigateHistory] {ex.Message}");
        }
    }

    private bool CanApplyNavEntry(NavEntry entry) =>
        entry.Page != AppPage.GameView || entry.Game == null || FindDisplayedCard(entry.Game) != null;

    /// <summary>True when applying <paramref name="entry"/> would leave the current screen unchanged (e.g. after a layout switch).</summary>
    private bool IsNoOpNavEntry(NavEntry entry, NavEntry? current)
    {
        if (current == null || entry.Page != current.Page) return false;
        if (entry.Page == AppPage.Settings)
            return string.Equals(entry.SettingsSection, current.SettingsSection, StringComparison.OrdinalIgnoreCase);
        if (entry.Page != AppPage.GameView) return true;
        if (!string.Equals(entry.Game, current.Game, StringComparison.OrdinalIgnoreCase)) return false;

        var layout = _detailPanelBuilder.Layout;
        if (layout.IsSpotlight)
            return string.Equals(entry.SpotlightPanel, current.SpotlightPanel, StringComparison.Ordinal);
        if (layout.Layout == MainLayout.Tabs)
            return entry.Tab == null || string.Equals(entry.Tab, current.Tab, StringComparison.Ordinal);
        return true;
    }

    private GameCardViewModel? FindDisplayedCard(string key) =>
        ViewModel.DisplayedGames.FirstOrDefault(c =>
            string.Equals(GameKey.FromCard(c.GameName, c.Source).ToKey(), key, StringComparison.OrdinalIgnoreCase));

    private void ApplyNavEntry(NavEntry entry)
    {
        _navApplying = true;
        _pendingNavPanel = null;
        _pendingNavPanelGame = null;
        try
        {
            var args = new RoutedEventArgs();
            if (entry.Page != ViewModel.CurrentPage)
            {
                switch (entry.Page)
                {
                    case AppPage.Settings: _settingsHandler.SettingsButton_Click(SettingsBtn, args); break;
                    case AppPage.About:    AboutButton_Click(this, args); break;
                    case AppPage.Faq:      FaqButton_Click(this, args); break;
                    default:
                        if (ViewModel.CurrentPage == AppPage.Settings) _settingsHandler.SettingsBack_Click(this, args);
                        else ViewModel.NavigateToGameView();
                        break;
                }
            }

            if (entry.Page == AppPage.Settings && entry.SettingsSection != null)
            {
                _settingsHandler.NavigateToSection(entry.SettingsSection);
            }
            else if (entry.Page == AppPage.GameView)
            {
                var layout = _detailPanelBuilder.Layout;
                var targetCard = entry.Game != null ? FindDisplayedCard(entry.Game) : null;
                bool switchingGame = targetCard != null && targetCard != ViewModel.SelectedGame;

                if (layout.Layout == MainLayout.Tabs && entry.Tab != null)
                    layout.SelectTab(entry.Tab);

                if (switchingGame)
                {
                    if (layout.IsSpotlight && layout.IsPanelOpen && entry.SpotlightPanel == null)
                        layout.ClosePanel();
                    if (layout.IsSpotlight && entry.SpotlightPanel != null)
                    {
                        _pendingNavPanel = entry.SpotlightPanel;
                        _pendingNavPanelGame = entry.Game;
                    }
                    GameList.SelectedItem = targetCard;
                    GameList.ScrollIntoView(targetCard);
                }
                else if (layout.IsSpotlight)
                {
                    if (entry.SpotlightPanel != null) layout.OpenPanel(entry.SpotlightPanel);
                    else if (layout.IsPanelOpen) layout.ClosePanel();
                }
            }

            CrashReporter.Log($"[MainWindow.ApplyNavEntry] {entry.Page}{(entry.Game != null ? $" '{entry.Game}'" : "")}{(entry.Tab != null ? $" [{entry.Tab}]" : "")}{(entry.SpotlightPanel != null ? $" ({entry.SpotlightPanel})" : "")}{(entry.SettingsSection != null ? $" #{entry.SettingsSection}" : "")}");
        }
        finally
        {
            _navApplying = false;
            _navCurrent = CurrentNavEntry();
            _navCurrentAt = DateTime.MinValue; // a step taken by back / forward is never replaced by the next selection
        }
    }
}
