// MainWindow.NavHistory.cs — back / forward like a browser (issue #208): mouse buttons 4 / 5 and Alt+Left / Alt+Right.
// A step is a page (Games, Settings, About, Quick Start) plus, on the game page, the selected game. Layout switches,
// tabs, panels, dialogs and menus aren't steps. Back first closes an open ⚙ / Spotlight panel (same as Esc).
// Selections less than NavCoalesce apart replace each other (arrowing through the list, the startup restore).
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Windows.System;
using Windows.UI.Core;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    private sealed record NavEntry(AppPage Page, string? Game);

    private const int NavMaxSteps = 50;
    private static readonly TimeSpan NavCoalesce = TimeSpan.FromMilliseconds(600);

    private readonly List<NavEntry> _navBack = new();
    private readonly List<NavEntry> _navForward = new();
    private NavEntry? _navCurrent;
    private DateTime _navCurrentAt;
    /// <summary>Set while a back / forward step is being applied, so it isn't recorded as a new step.</summary>
    private bool _navApplying;

    /// <summary>Called once from the constructor, after ViewModel is set.</summary>
    private void SetUpNavHistory()
    {
        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MainViewModel.CurrentPage) or nameof(MainViewModel.SelectedGame))
                DispatcherQueue.TryEnqueue(RecordNavStep);
        };
        if (Content is UIElement root)
        {
            root.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(Root_NavPointerPressed), handledEventsToo: true);
            root.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(Root_NavKeyDown), handledEventsToo: true);
        }
    }

    private NavEntry CurrentNavEntry()
    {
        var page = ViewModel.CurrentPage;
        string? game = page == AppPage.GameView && ViewModel.SelectedGame is { } g
            ? GameKey.FromCard(g.GameName, g.Source).ToKey()
            : null;
        return new NavEntry(page, game);
    }

    private void RecordNavStep()
    {
        if (_navApplying) return;
        var entry = CurrentNavEntry();
        if (entry == _navCurrent) return;
        var now = DateTime.UtcNow;

        bool replace = _navCurrent is { Page: AppPage.GameView } cur && entry.Page == AppPage.GameView
                       && (cur.Game == null || now - _navCurrentAt < NavCoalesce);
        if (!replace && _navCurrent != null)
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
        if (props.IsXButton1Pressed) { e.Handled = true; NavigateHistory(back: true); }
        else if (props.IsXButton2Pressed) { e.Handled = true; NavigateHistory(back: false); }
    }

    private void Root_NavKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is not (VirtualKey.Left or VirtualKey.Right)) return;
        static bool Down(VirtualKey k) => InputKeyboardSource.GetKeyStateForCurrentThread(k).HasFlag(CoreVirtualKeyStates.Down);
        if (!Down(VirtualKey.Menu) || Down(VirtualKey.Control) || Down(VirtualKey.Shift)) return;
        e.Handled = true;
        NavigateHistory(back: e.Key == VirtualKey.Left);
    }

    /// <summary>One step back or forward. Back closes an open ⚙ / Spotlight panel first.</summary>
    private void NavigateHistory(bool back)
    {
        try
        {
            // Not during the first load (Settings is locked then), and not over a dialog, drop-down or menu
            if (!ViewModel.HasInitialized) return;
            if (Content?.XamlRoot is not { } xamlRoot || TopPopup(xamlRoot, null) != null) return;
            if (back && CloseInPageLayer()) return;

            RecordNavStep(); // the current place, in case a change is still queued
            var from = back ? _navBack : _navForward;
            var to = back ? _navForward : _navBack;
            while (from.Count > 0)
            {
                var entry = from[^1];
                from.RemoveAt(from.Count - 1);
                if (!CanApplyNavEntry(entry)) continue; // game gone or filtered out: skip it
                if (_navCurrent != null) to.Add(_navCurrent);
                ApplyNavEntry(entry);
                return;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            CrashReporter.Log($"[MainWindow.NavigateHistory] {ex.Message}");
        }
    }

    private bool CanApplyNavEntry(NavEntry entry) =>
        entry.Page != AppPage.GameView || entry.Game == null || FindDisplayedCard(entry.Game) != null;

    private GameCardViewModel? FindDisplayedCard(string key) =>
        ViewModel.DisplayedGames.FirstOrDefault(c =>
            string.Equals(GameKey.FromCard(c.GameName, c.Source).ToKey(), key, StringComparison.OrdinalIgnoreCase));

    private void ApplyNavEntry(NavEntry entry)
    {
        _navApplying = true;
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
            if (entry.Page == AppPage.GameView && entry.Game != null
                && FindDisplayedCard(entry.Game) is { } card && card != ViewModel.SelectedGame)
            {
                GameList.SelectedItem = card;
                GameList.ScrollIntoView(card);
            }
            CrashReporter.Log($"[MainWindow.ApplyNavEntry] {entry.Page}{(entry.Game != null ? $" '{entry.Game}'" : "")}");
        }
        finally
        {
            _navApplying = false;
            _navCurrent = CurrentNavEntry();
            _navCurrentAt = DateTime.MinValue; // a step taken by back / forward is never replaced by the next selection
        }
    }
}
