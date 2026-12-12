// MainWindow.SectionScales.cs -- Ctrl + mouse wheel sizes the part of the window under the pointer: top bar, games
// list, game page, slide-out panel, cards, bottom bar, Settings. Ctrl + Shift + wheel sizes the whole window
// (Interface size, MainWindow.UiScale.cs). Ctrl + 0 puts the part under the pointer back to 100%, Ctrl + Shift + 0
// the whole window. Each part sits in a ScaleBox; sizes are in Settings.SectionScales, except the top bar's and the
// Classic+ / Tabs game list's, which had settings already.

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
    private const string TopBarPart = "TopBar", SidebarPart = "List"; // the two with their own settings

    private ScaleBox? _pageScaleBox, _footerScaleBox;
    private readonly List<ScaleBox> _settingsScaleBoxes = new();
    private WeakReference<DependencyObject>? _pointerOver;

    private string PagePart => SectionScales.Page(ViewModel.Settings.MainLayout);

    /// <summary>How large the game page is drawn: drags measured in window units are divided by it.</summary>
    internal double PageScale => _pageScaleBox?.Factor ?? 1.0;
    /// <summary>The area the game page (and Spotlight's cards) sit in, beside or under the games list.</summary>
    internal Grid? ContentColumn => _contentColumn ??= DetailScrollViewer.Parent as Grid;
    private double ListScale => _listScaleBox?.Factor ?? 1.0;

    /// <summary>Wraps the game page, bottom bar, Settings, About and FAQ in scale boxes (once, from BuildTabsChrome).</summary>
    private void SetUpSectionScales()
    {
        try
        {
            if (_pageScaleBox == null && ReferenceEquals(DetailScrollViewer.Content, DetailPanel))
            {
                DetailScrollViewer.Content = null;
                _pageScaleBox = new ScaleBox { Child = DetailPanel };
                DetailScrollViewer.Content = _pageScaleBox;
            }
            if (_footerScaleBox == null && _footer?.Child is { } bar)
            {
                _footer.Child = null;
                _footerScaleBox = new ScaleBox { Child = bar };
                _footer.Child = _footerScaleBox;
            }
            if (_settingsScaleBoxes.Count == 0)
                foreach (var page in new FrameworkElement[] { SettingsPanel, AboutPanel, FaqPanel })
                {
                    if (page.Parent is not Grid host) continue;
                    int at = host.Children.IndexOf(page);
                    host.Children.RemoveAt(at);
                    var box = new ScaleBox { Child = page };
                    host.Children.Insert(at, box);
                    _settingsScaleBoxes.Add(box);
                }
            if (Content is UIElement root)
            {
                root.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler((s, e) =>
                {
                    if (e.OriginalSource is DependencyObject d) _pointerOver = new WeakReference<DependencyObject>(d);
                }), handledEventsToo: true);
                root.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(SectionScale_KeyDown), handledEventsToo: true);
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.SetUpSectionScales] {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>Applies every part's saved size (start, layout changes, reset).</summary>
    internal void ApplySectionScales()
    {
        var sizes = ViewModel.Settings.SectionScales;
        if (_footerScaleBox != null) _footerScaleBox.Factor = sizes.Factor(SectionScales.Footer);
        foreach (var box in _settingsScaleBoxes) box.Factor = sizes.Factor(SectionScales.Settings);
        if (_pageScaleBox != null) _pageScaleBox.Factor = sizes.Factor(PagePart);
        _detailPanelBuilder?.Layout.ApplyPartScales();
        ApplyChromeSizes();
        UpdateDetailPanelWidth();
    }

    /// <summary>The part of the window an element belongs to, or null (a dialog, the empty window).</summary>
    private string? PartOf(DependencyObject? from)
    {
        var layout = _detailPanelBuilder?.Layout;
        for (var d = from; d != null; d = VisualTreeHelper.GetParent(d))
        {
            if (ReferenceEquals(d, _xamlTopBar)) return TopBarPart;
            if (ReferenceEquals(d, _footer)) return SectionScales.Footer;
            if (layout?.PanelSheet != null && ReferenceEquals(d, layout.PanelSheet)) return SectionScales.Panel;
            if (layout?.CardKeyOf(d) is { } card) return SectionScales.Card(card);
            if (ReferenceEquals(d, _sidebar)) return _spotlightOn ? SectionScales.SpotlightList : SidebarPart;
            if (ReferenceEquals(d, DetailScrollViewer) || (_contentColumn != null && ReferenceEquals(d, _contentColumn))) return PagePart;
            if (d is ScaleBox box && _settingsScaleBoxes.Contains(box)) return SectionScales.Settings;
        }
        return null;
    }

    private int PartPercent(string part) => part switch
    {
        TopBarPart => ViewModel.Settings.TopBarScale,
        SidebarPart => ViewModel.Settings.GameListScale,
        _ => ViewModel.Settings.SectionScales.Percent(part),
    };

    private string PartName(string part) => part switch
    {
        TopBarPart => L("Top bar"),
        SidebarPart or SectionScales.SpotlightList => L("Games list"),
        SectionScales.Panel => L("Slide-out panel"),
        SectionScales.Footer => L("Bottom bar"),
        SectionScales.Settings => L("Settings"),
        _ when part.StartsWith("Card.", StringComparison.Ordinal) => DetailLayoutHost.CardTitle(part["Card.".Length..]),
        _ => L("Game page"),
    };

    internal void SetPartPercent(string part, int percent)
    {
        var settings = ViewModel.Settings;
        percent = Math.Clamp(percent, SectionScales.Min, SectionScales.Max);
        switch (part)
        {
            case TopBarPart:
                settings.TopBarScale = percent;
                ApplyTopBarScale();
                _settingsHandler.SelectChromeSizes();
                break;
            case SidebarPart:
                settings.GameListScale = percent;
                ApplyGameListScale();
                _settingsHandler.SelectChromeSizes();
                break;
            default:
                settings.SectionScales.Set(part, percent);
                if (part == SectionScales.SpotlightList) ApplySpotlightListScale();
                else ApplySectionScales();
                break;
        }
        ViewModel.SaveSettingsPublic(); // debounced, so a fast scroll writes once
        ShowStatusBarMessage(L("{0} size: {1}%", PartName(part), percent), TimeSpan.FromSeconds(2));
    }

    /// <summary>Ctrl + wheel over the window: one step for the part under the pointer.</summary>
    private void StepPartUnder(PointerRoutedEventArgs e, bool up) =>
        StepPartAt(e.GetCurrentPoint(null).Position, e.OriginalSource as DependencyObject, up);

    private void StepPartAt(Windows.Foundation.Point at, DependencyObject? source, bool up)
    {
        var part = PartOf(source);
        if (part == null && Content is UIElement root)
            // Over something that lies on top (the dimmed area beside the open panel): the part beneath it
            part = VisualTreeHelper.FindElementsInHostCoordinates(at, root)
                .Select(PartOf).FirstOrDefault(p => p != null);
        // Empty space beside the page or the cards
        part ??= ViewModel.CurrentPage == AppPage.GameView ? PagePart : SectionScales.Settings;
        int now = PartPercent(part), next = SectionScales.Next(now, up);
        if (next != now) SetPartPercent(part, next);
    }

    private void SectionScale_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        try
        {
            if (e.Key is not (Windows.System.VirtualKey.Number0 or Windows.System.VirtualKey.NumberPad0)) return;
            static bool Down(Windows.System.VirtualKey key) => Microsoft.UI.Input.InputKeyboardSource
                .GetKeyStateForCurrentThread(key).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
            // AltGr counts as Ctrl + Alt: that's typing, not a shortcut
            if (!Down(Windows.System.VirtualKey.Control) || Down(Windows.System.VirtualKey.Menu)) return;
            if (Down(Windows.System.VirtualKey.Shift)) { SetInterfaceSize(100); e.Handled = true; return; }
            if (_pointerOver?.TryGetTarget(out var over) != true || PartOf(over) is not { } part) return;
            SetPartPercent(part, 100);
            e.Handled = true;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.SectionScale_KeyDown] {ex.Message}");
        }
    }

    /// <summary>Settings › Appearance › Reset sizes: every part and the whole window back to 100%.</summary>
    internal void ResetAllSizes()
    {
        var settings = ViewModel.Settings;
        settings.SectionScales.Clear();
        settings.TopBarScale = settings.GameListScale = 100;
        ApplySectionScales();
        ApplySpotlightListScale();
        SetInterfaceSize(100); // saves
        _settingsHandler.SelectChromeSizes();
        CrashReporter.Log("[MainWindow.ResetAllSizes] Every section back to 100%");
    }

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _listScaleTimer;

    /// <summary>Spotlight's list at a new size; the covers are decoded again once the wheel has stopped.</summary>
    private void ApplySpotlightListScale()
    {
        ApplyGameListScale();
        if (!_spotlightOn) return;
        _listScaleTimer ??= DispatcherQueue.CreateTimer();
        _listScaleTimer.Stop();
        _listScaleTimer.Interval = TimeSpan.FromMilliseconds(400);
        _listScaleTimer.IsRepeating = false;
        _listScaleTimer.Tick -= ListScaleTimer_Tick;
        _listScaleTimer.Tick += ListScaleTimer_Tick;
        _listScaleTimer.Start();
    }

    private void ListScaleTimer_Tick(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args)
    {
        if (_spotlightOn) ApplyCoverSize(redecode: true);
    }
}
