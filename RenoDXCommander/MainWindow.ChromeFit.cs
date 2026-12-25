// MainWindow.ChromeFit.cs — keeps the top bar and the Spotlight search strip readable when the window is
// narrower than their contents. Both are one grid row whose parts kept their full width, so on a small
// window the right-hand group was drawn over the left (top bar: over Shaders & Addons; strip: the
// collection chips over the All / Installed / Favourites switch).
//
// Top bar, in order as space runs out: the "Checked Xm ago" text hides, the brand drops its subtitle, then
// the nav items move into a "More" menu from the end (UPM, ZeroHook, Shaders & Addons, Available Mods).
// Spotlight strip: the search box narrows (320 → 180), the collection chips wrap, and when even that
// doesn't fit the Filters / chips / counts group moves to its own row under the search.
// Widths are measured while an item is shown and remembered, so the result doesn't depend on what the
// last pass hid (no flicker between two states).

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    // ── Top bar ───────────────────────────────────────────────────────────────

    private Grid? _topBarGrid;
    private StackPanel? _topBarBrand, _topBarNav, _topBarRight;
    private TextBlock? _topBarRhiText, _topBarSubtitle;
    private Button? _navMods, _navShaders, _navMore;
    private readonly Dictionary<FrameworkElement, double> _fitWidths = new();
    private readonly List<Button> _navOverflow = new();
    private const double BrandMinWidth = 220;

    private void HookTopBarFit()
    {
        if (_topBarGrid == null || _topBarNav == null || _topBarRight == null) return;
        _topBarGrid.SizeChanged += (s, e) => FitTopBar();
        _topBarNav.SizeChanged += (s, e) => FitTopBar();
        _topBarRight.SizeChanged += (s, e) => FitTopBar();
    }

    /// <summary>Thin line between RHI's own nav items and the third-party tools (ZeroHook, UPM).</summary>
    private Border? _navToolsDivider;

    /// <summary>Width of an element when shown: measured now if it's shown, else the last measured width.</summary>
    private double FitWidth(FrameworkElement el, double guess)
    {
        if (el.Visibility == Visibility.Visible && el.ActualWidth > 0) _fitWidths[el] = el.ActualWidth;
        return _fitWidths.TryGetValue(el, out var w) ? w : guess;
    }

    /// <summary>Hides top bar parts that don't fit (see the file header). Safe before the bar is laid out.</summary>
    private void FitTopBar()
    {
        if (_topBarGrid == null || _topBarBrand == null || _topBarRight == null || _checkedText == null
            || _topBarSubtitle == null || _topBarRhiText == null || _navMods == null || _navShaders == null
            || _navZeroHook == null || _navUpm == null || _navStarlitObservatory == null || _navMore == null) return;
        try
        {
            var wanted = new List<Button> { _navMods, _navShaders };
            if (ZeroHookNavWanted()) wanted.Add(_navZeroHook);
            if (UpmNavWanted()) wanted.Add(_navUpm);
            if (StarlitObservatoryNavWanted()) wanted.Add(_navStarlitObservatory);

            double avail = _topBarGrid.ActualWidth;
            bool showChecked = true, fullBrand = true;
            int shown = wanted.Count;
            if (avail > 0)
            {
                double gaps = _topBarGrid.ColumnSpacing * 2;
                double checkedW = FitWidth(_checkedText, 100) + _topBarRight.Spacing;
                double rightFixed = _topBarRight.ActualWidth - (_checkedText.Visibility == Visibility.Visible ? checkedW : 0);
                double brandFull = Math.Max(BrandMinWidth, _topBarBrand.Visibility == Visibility.Visible && _topBarSubtitle.Visibility == Visibility.Visible
                    ? FitWidth(_topBarBrand, BrandMinWidth) : _fitWidths.GetValueOrDefault(_topBarBrand, BrandMinWidth));
                double brandCompact = 32 + _topBarBrand.Spacing + FitWidth(_topBarRhiText, 34);
                double navSpacing = _topBarNav?.Spacing ?? 8;
                var widths = wanted.Select(b => FitWidth(b, 130)).ToList();
                double moreW = FitWidth(_navMore, 90);

                // The divider takes room once a third-party tool (index 2 on) is shown
                double dividerW = 1 + 8 + navSpacing;
                double NavWidth(int n)
                {
                    double w = n > 2 ? dividerW : 0;
                    for (int i = 0; i < n; i++) w += widths[i] + (i > 0 ? navSpacing : 0);
                    if (n < widths.Count) w += (n > 0 ? navSpacing : 0) + moreW;
                    return w;
                }
                double Need() => (fullBrand ? brandFull : brandCompact) + gaps + NavWidth(shown)
                                 + rightFixed + (showChecked ? checkedW : 0);

                if (Need() > avail) showChecked = false;
                if (Need() > avail) fullBrand = false;
                while (shown > 0 && Need() > avail) shown--;
            }

            SetVis(_checkedText, showChecked);
            SetVis(_topBarSubtitle, fullBrand);
            _topBarBrand.MinWidth = fullBrand ? BrandMinWidth : 0;
            _navOverflow.Clear();
            for (int i = 0; i < wanted.Count; i++)
            {
                SetVis(wanted[i], i < shown);
                if (i >= shown) _navOverflow.Add(wanted[i]);
            }
            if (!wanted.Contains(_navZeroHook)) SetVis(_navZeroHook, false);
            if (!wanted.Contains(_navUpm)) SetVis(_navUpm, false);
            if (!wanted.Contains(_navStarlitObservatory)) SetVis(_navStarlitObservatory, false);
            if (_navToolsDivider != null)
                SetVis(_navToolsDivider, _navZeroHook.Visibility == Visibility.Visible
                    || _navUpm.Visibility == Visibility.Visible
                    || _navStarlitObservatory.Visibility == Visibility.Visible);
            SetVis(_navMore, _navOverflow.Count > 0);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.FitTopBar] {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static void SetVis(UIElement el, bool visible)
    {
        var v = visible ? Visibility.Visible : Visibility.Collapsed;
        if (el.Visibility != v) el.Visibility = v;
    }

    /// <summary>The top bar's Available Mods item (New Mods list when there are new ones).</summary>
    private void OpenAvailableMods(RoutedEventArgs e)
    {
        if (NewModsBtn.Visibility == Visibility.Visible) NewModsButton_Click(NewModsBtn, e);
        else HdrModsListBtn_Click(HdrModsListBtn, e);
    }

    private void AddShadersMenuItems(IList<MenuFlyoutItemBase> items)
    {
        var a = new MenuFlyoutItem { Text = L("Global Shaders") };
        a.Click += (s, e) => ChooseShadersButton_Click(ChooseShadersItem, e);
        var b = new MenuFlyoutItem { Text = L("Global Addons") };
        b.Click += (s, e) => ReShadeAddonsButton_Click(ReShadeAddonsItem, e);
        items.Add(a);
        items.Add(b);
    }

    /// <summary>"More": the nav items the window had no room for, in the same order.</summary>
    private void ShowNavOverflowMenu(Button anchor)
    {
        try
        {
            var menu = new MenuFlyout();
            foreach (var item in _navOverflow)
            {
                if (ReferenceEquals(item, _navMods))
                {
                    var m = new MenuFlyoutItem { Text = L("Available Mods") };
                    m.Click += (s, e) => OpenAvailableMods(e);
                    menu.Items.Add(m);
                }
                else if (ReferenceEquals(item, _navShaders))
                {
                    var sub = new MenuFlyoutSubItem { Text = L("Shaders & Addons") };
                    AddShadersMenuItems(sub.Items);
                    menu.Items.Add(sub);
                }
                else if (ReferenceEquals(item, _navZeroHook))
                {
                    var z = new MenuFlyoutItem { Text = "ZeroHook" };
                    z.Click += (s, e) => _ = OpenZeroHookFromTopBarAsync(anchor);
                    menu.Items.Add(z);
                }
                else if (ReferenceEquals(item, _navUpm))
                {
                    var u = new MenuFlyoutItem { Text = "Ultra+ Mod Manager" };
                    u.Click += (s, e) => _ = OpenUpmFromTopBarAsync(anchor);
                    menu.Items.Add(u);
                }
                else if (ReferenceEquals(item, _navStarlitObservatory))
                {
                    var st = new MenuFlyoutItem { Text = "Starlit Observatory" };
                    st.Click += (s, e) => _ = OpenStarlitObservatoryFromTopBarAsync(anchor);
                    menu.Items.Add(st);
                }
            }
            if (menu.Items.Count == 0) return;
            menu.ShowAt(anchor, new FlyoutShowOptions { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft });
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.ShowNavOverflowMenu] {ex.GetType().Name}: {ex.Message}");
        }
    }

    // ── Spotlight strip ───────────────────────────────────────────────────────

    private const double StripSearchWidth = 320, StripSearchMinWidth = 180, StripChipsMaxWidth = 640, StripChipsMinWidth = 160;
    private bool _stripFitHooked, _stripStacked;

    private void HookSpotlightStripFit(Grid listGrid)
    {
        if (_stripFitHooked || _countsGrid == null || _searchRowStack == null) return;
        _stripFitHooked = true;
        listGrid.SizeChanged += (s, e) => FitSpotlightStrip();
        _countsGrid.SizeChanged += (s, e) => FitSpotlightStrip();
        _searchRowStack.SizeChanged += (s, e) => FitSpotlightStrip();
    }

    /// <summary>Spotlight: makes the search row and the Filters / chips / counts group share the strip's width.</summary>
    private void FitSpotlightStrip()
    {
        if (!_spotlightOn || GridList || _searchRow == null || _countsRow == null || _countsGrid == null || _searchRowStack == null
            || _searchRow.Parent is not Grid listGrid) return;
        try
        {
            bool bottom = ViewModel.Settings.SpotlightShelfAtBottom;
            var search = _searchRowStack.Children.FirstOrDefault() as FrameworkElement;
            double rowW = listGrid.ActualWidth;
            if (search == null || rowW <= 0 || search.ActualWidth <= 0) return;

            // Everything in the search row except the box, and everything in the counts group except the chips
            double leftBase = _searchRow.Padding.Left + _searchRowStack.ActualWidth - search.ActualWidth;
            double chipsActual = _collectionsHost?.Visibility == Visibility.Visible ? _collectionsHost.ActualWidth : 0;
            double rightBase = _countsGrid.ActualWidth - chipsActual + _countsRow.Padding.Right;
            double chipsNatural = 0;
            if (_collectionsWrap != null && _collectionsWrap.Children.Count > 0)
            {
                foreach (var c in _collectionsWrap.Children) chipsNatural += c.DesiredSize.Width;
                chipsNatural += _collectionsWrap.HorizontalSpacing * (_collectionsWrap.Children.Count - 1);
            }
            chipsNatural = Math.Min(chipsNatural, StripChipsMaxWidth);
            const double gap = 24;

            double searchW = StripSearchWidth, chipsMax = StripChipsMaxWidth;
            bool stacked = false;
            double spare = rowW - leftBase - gap - rightBase - chipsNatural;   // with the full search box
            if (spare < StripSearchWidth)
            {
                // 1. Narrower search box
                searchW = Math.Max(StripSearchMinWidth, spare);
                if (spare < StripSearchMinWidth)
                {
                    // 2. Chips wrap into the space left
                    chipsMax = rowW - leftBase - StripSearchMinWidth - gap - rightBase;
                    if (chipsMax < Math.Min(chipsNatural, StripChipsMinWidth))
                    {
                        // 3. Own row under the search
                        stacked = true;
                        searchW = StripSearchWidth;
                        chipsMax = Math.Max(StripChipsMinWidth, Math.Min(StripChipsMaxWidth, rowW - _searchRow.Padding.Left - rightBase));
                    }
                }
            }

            if (double.IsNaN(search.Width) || Math.Abs(search.Width - searchW) > 0.5) search.Width = searchW;
            if (_collectionsHost != null && Math.Abs(_collectionsHost.MaxWidth - chipsMax) > 0.5) _collectionsHost.MaxWidth = chipsMax;
            int searchRow = Grid.GetRow(_searchRow);
            int countsRow = stacked ? searchRow + 1 : searchRow;
            if (Grid.GetRow(_countsRow) != countsRow) Grid.SetRow(_countsRow, countsRow);
            var pad = stacked ? new Thickness(0, 0, 24, 8)
                    : bottom ? new Thickness(0, 0, 24, 8) : new Thickness(0, 8, 24, 0);
            if (_countsRow.Padding != pad) _countsRow.Padding = pad;
            if (stacked != _stripStacked)
            {
                _stripStacked = stacked;
                CrashReporter.Log($"[MainWindow.FitSpotlightStrip] Filters and counts {(stacked ? "under the search" : "beside the search")} (strip {rowW:0} wide)");
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.FitSpotlightStrip] {ex.GetType().Name}: {ex.Message}");
        }
    }
}
