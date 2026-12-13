// DetailLayoutHost.Controller.cs -- what controller support (MainWindow.Controller.cs) needs from the
// Spotlight page: the slide-in panel, the Launch button, the game menu and the tiles to return to.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using RenoDXCommander.Services;

namespace RenoDXCommander;

internal sealed partial class DetailLayoutHost
{
    private Button? _hLaunchBtn;

    internal bool IsPanelOpen => _panelOverlay?.Visibility == Visibility.Visible;
    internal string? PanelKey => _panelKey;
    internal bool CanStepPanel => IsPanelOpen && !IsCogInPanel && _panelKey != null
        && PanelStepKeys() is { Count: >= 2 } keys && keys.Contains(_panelKey);
    internal FrameworkElement? PanelSheet => _panelSheet;
    internal bool IsCogInPanel => _panelCogView?.Visibility == Visibility.Visible;
    /// <summary>A ⚙ is shown in the layout (Tabs in place or the Spotlight panel), not as a dialog.</summary>
    internal bool IsCogOpen => _cog != null;
    /// <summary>The ⚙ a Tabs in-place cog was opened from (focus goes back to it on close).</summary>
    internal Button? InlineCogAnchor => _inlineAnchor;
    internal Button? LaunchButton => _hLaunchBtn;

    /// <summary>Spotlight's sections on show.</summary>
    internal IEnumerable<UIElement> Sections => SpotlightPageLayout.Keys.Where(BlockShown).Select(k => (UIElement)BlockRoot(k)!);

    /// <summary>The section of Spotlight's page an element is in, if any.</summary>
    internal FrameworkElement? SectionOf(DependencyObject element)
    {
        if (!IsSpotlight || _pagePanel == null) return null;
        for (DependencyObject? d = element; d != null; d = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(d))
            if (d is FrameworkElement e && ReferenceEquals(e.Parent, _pagePanel)) return e;
        return null;
    }

    /// <summary>The nearest section in a direction from another one, with something to focus.</summary>
    internal FrameworkElement? SectionBeside(FrameworkElement section, FocusNavigationDirection dir)
    {
        if (_pagePanel == null || SpotlightPageLayout.Keys.FirstOrDefault(k => ReferenceEquals(BlockRoot(k), section)) is not { } key
            || _pagePanel.PlaceOf(key) is not { } from) return null;
        var others = _pagePanel.Shown.Where(b => b.Key != key && BlockRoot(b.Key) is { } e && FocusManager.FindFirstFocusableElement(e) != null).ToList();
        // Up and Down only count what's really above or below, Left and Right what's level with it
        bool across = dir is FocusNavigationDirection.Left or FocusNavigationDirection.Right;
        others = others.Where(b => across ? b.Bounds.Top < from.Bottom && from.Top < b.Bounds.Bottom : b.Bounds.Left < from.Right && from.Left < b.Bounds.Right).ToList();
        int next = SpotlightBlockMath.Next(others.Select(b => b.Bounds).ToList(), from,
            dir == FocusNavigationDirection.Left ? -1 : dir == FocusNavigationDirection.Right ? 1 : 0,
            dir == FocusNavigationDirection.Up ? -1 : dir == FocusNavigationDirection.Down ? 1 : 0);
        return next < 0 ? null : BlockRoot(others[next].Key);
    }

    /// <summary>The first control in the panel: the cog's settings when one is open, else the section.</summary>
    internal DependencyObject? FirstInPanel()
    {
        if (!IsPanelOpen) return null;
        DependencyObject? root = IsCogInPanel ? _panelCogContent : _panelHost;
        return root == null ? null : FocusManager.FindFirstFocusableElement(root);
    }

    /// <summary>Y: the Launch button, as a click would.</summary>
    internal void PadLaunch()
    {
        if (_hLaunchBtn is { IsEnabled: true, IsLoaded: true } b)
            (FrameworkElementAutomationPeer.CreatePeerForElement(b) as ButtonAutomationPeer)?.Invoke();
    }

    /// <summary>
    /// LB / RB in the panel: the previous / next section, in the page's order (Components, then the
    /// Tune tiles), wrapping round. A cog open in the panel is closed first.
    /// </summary>
    internal bool StepPanel(int delta)
    {
        if (!IsPanelOpen) return false;
        var keys = PanelStepKeys();
        if (keys.Count < 2) return false;
        int index = Math.Max(0, keys.IndexOf(_panelKey ?? OverviewKey));
        var next = keys[((index + delta) % keys.Count + keys.Count) % keys.Count];
        if (IsCogInPanel) CloseCog(ContentDialogResult.None);
        OpenPanel(next);
        return true;
    }

    /// <summary>The sections LB / RB and the panel's arrows step through: Components, then the visible Tune tiles.</summary>
    private List<string> PanelStepKeys()
    {
        var keys = new List<string> { OverviewKey };
        foreach (var child in TuneTiles)
            if (child is FrameworkElement { Visibility: Visibility.Visible, Tag: string key }) keys.Add(key);
        return keys;
    }

    /// <summary>X: the game menu (the same one as right-clicking the banner).</summary>
    internal void PadGameMenu()
    {
        if (_hero == null || _window.ViewModel.SelectedGame is not { } game) return;
        _hero.Tag = game;
        _window.CardMoreMenu_Click(_hero, new RoutedEventArgs());
    }

    /// <summary>The page tile that opens <paramref name="key"/>: where B goes back to after closing the panel.</summary>
    internal Control? SpotTileFor(string? key)
    {
        if (key == AchievementsKey && _achStrip is { Visibility: Visibility.Visible } strip && _achSlot?.Visibility == Visibility.Visible)
            return strip;
        if (key == ScreenshotsKey && _hShots is { Visibility: Visibility.Visible } shots) return shots;
        if (key == GameSettingsKey && _hGameSettings is { Visibility: Visibility.Visible } cog) return cog;
        if (key == OverviewKey)
        {
            var status = _statusTiles.FirstOrDefault(t => t.Root.Visibility == Visibility.Visible)?.Root;
            if (status != null) return status;
        }
        foreach (var child in TuneTiles)
            if (child is Control c && Equals(c.Tag, key)) return c;
        return _hLaunchBtn;
    }
}
