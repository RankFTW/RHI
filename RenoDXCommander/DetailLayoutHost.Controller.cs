// DetailLayoutHost.Controller.cs -- what controller support (MainWindow.Controller.cs) needs from the
// Spotlight page: the slide-in panel, the Launch button, the game menu and the tiles to return to.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using RenoDXCommander.Services;
using Windows.Foundation;

namespace RenoDXCommander;

internal sealed partial class DetailLayoutHost
{
    private Button? _hLaunchBtn;
    private Border? _activeSectionGlow;
    private string? _activeSectionKey;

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
        for (DependencyObject? d = element; d != null; d = VisualTreeHelper.GetParent(d))
            if (d is FrameworkElement e && ReferenceEquals(e.Parent, _pagePanel)) return e;
        return null;
    }

    /// <summary>The Spotlight section key containing <paramref name="element"/>, if any.</summary>
    internal string? SectionKeyOf(DependencyObject element)
    {
        if (SectionOf(element) is not { } root) return null;
        return SpotlightPageLayout.Keys.FirstOrDefault(k => ReferenceEquals(BlockRoot(k), root));
    }

    internal FrameworkElement? BlockRootFor(string key) => BlockRoot(key);
    internal string SectionTitle(string key) => BlockTitle(key);

    /// <summary>Whether a section in BlockPanel can receive controller focus (Games always can via the cover shelf).</summary>
    private bool IsSectionFocusable(string key)
    {
        if (BlockRoot(key) is not { Visibility: Visibility.Visible } root) return false;
        if (key == SpotlightPageLayout.Games) return true;
        return FocusManager.FindFirstFocusableElement(root) != null;
    }

    /// <summary>Visible, focusable Spotlight sections in visual reading order (top-to-bottom bands, left-to-right) for LB / RB hopping.</summary>
    internal List<string> OrderedSectionKeys()
    {
        if (!IsSpotlight || _pagePanel == null) return new List<string>();
        return SpotlightBlockMath.ReadingOrder(_pagePanel.Shown).Where(IsSectionFocusable).ToList();
    }

    /// <summary>The nearest section in a direction from another one, with something to focus (two-pass so staggered bespoke layouts never dead-end).</summary>
    internal FrameworkElement? SectionBeside(FrameworkElement section, FocusNavigationDirection dir)
    {
        if (_pagePanel == null || SpotlightPageLayout.Keys.FirstOrDefault(k => ReferenceEquals(BlockRoot(k), section)) is not { } key
            || _pagePanel.PlaceOf(key) is not { } from) return null;
        var others = _pagePanel.Shown.Where(b => b.Key != key && IsSectionFocusable(b.Key)).ToList();
        if (others.Count == 0) return null;
        int next = SpotlightBlockMath.NextSection(others.Select(b => b.Bounds).ToList(), from,
            dir == FocusNavigationDirection.Left ? -1 : dir == FocusNavigationDirection.Right ? 1 : 0,
            dir == FocusNavigationDirection.Up ? -1 : dir == FocusNavigationDirection.Down ? 1 : 0);
        return next < 0 ? null : BlockRoot(others[next].Key);
    }

    /// <summary>Highlights the active Spotlight section with a Steam Big Picture accent border glow (zero layout shift).</summary>
    internal void HighlightActiveSection(string? key)
    {
        if (!IsSpotlight || _pagePanel == null || IsEditing || IsPanelOpen) key = null;
        if (key == _activeSectionKey) return;
        _activeSectionKey = key;
        if (key == null)
        {
            _pagePanel?.SetActiveHighlight(null, null);
            return;
        }
        _activeSectionGlow ??= new Border
        {
            CornerRadius = new CornerRadius(18),
            BorderBrush = TabsTheme.B(TabsTheme.Accent),
            BorderThickness = new Thickness(2.5),
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(14, 0x4F, 0x8C, 0xFF)),
            IsHitTestVisible = false,
        };
        if (_pagePanel is not { } panel) return;
        const double pad = 4;
        panel.SetActiveHighlight(_activeSectionGlow, () =>
            _activeSectionKey != null && panel.PlaceOf(_activeSectionKey) is { } r
                ? new Rect(r.X - pad, r.Y - pad, r.Width + pad * 2, r.Height + pad * 2)
                : null);
    }

    internal void ClearActiveSectionHighlight() => HighlightActiveSection(null);

    /// <summary>Smoothly scrolls the Spotlight page so <paramref name="key"/> is comfortably framed in view.</summary>
    internal void ScrollSectionIntoView(string key)
    {
        if (!IsSpotlight || _pagePanel == null || _pagePanel.PlaceOf(key) is not { } r) return;
        var sv = _window.DetailScrollViewer;
        if (sv == null || sv.ScrollableHeight <= 0) return;
        double scale = _window.PageScale;
        double top = (r.Top + PagePadding) * scale;
        double bottom = (r.Bottom + PagePadding) * scale;
        double viewTop = sv.VerticalOffset;
        double viewBottom = viewTop + sv.ViewportHeight;
        // Already comfortably visible: don't jump the scroll
        if (top >= viewTop + 16 && bottom <= viewBottom - 16) return;
        double target = r.Height * scale <= sv.ViewportHeight - 48
            ? top - (sv.ViewportHeight - r.Height * scale) / 2
            : top - 24;
        sv.ChangeView(null, Math.Clamp(target, 0, sv.ScrollableHeight), null, disableAnimation: false);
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

    /// <summary>The sections LB / RB and the panel's arrows step through: Components, the Management button, then the visible Tune tiles.</summary>
    private List<string> PanelStepKeys()
    {
        var keys = new List<string> { OverviewKey };
        if (_managementButton is { Visibility: Visibility.Visible }) keys.Add("Management");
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
        if (key == "Management" && _managementButton != null) return _managementButton;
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
        {
            if (child is Control c && Equals(c.Tag, key)) return c;
            if (child is Grid g && Equals(g.Tag, key) && g.Children.OfType<Control>().FirstOrDefault() is { } inner) return inner;
        }
        return _hLaunchBtn;
    }
}
