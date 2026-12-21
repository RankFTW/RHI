// MainWindow.TitleBarMode.cs — "Top bar in the title bar" (issue #246, Settings.TopBarInTitleBar, off by default):
// RHI's top bar takes the place of Windows' title bar, so the window gains a row of height. Windows still draws the
// minimise / maximise / close buttons over the bar's right end (the bar keeps that much room clear, RightInset), the
// bar's empty space drags the window (double-click maximises, right-click opens the system menu) and every button,
// link and grip in it stays clickable through passthrough regions (InputNonClientPointerSource). The regions are in
// physical pixels of the window, recomputed after layout passes that move the bar's controls.

using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using RenoDXCommander.Services;
using Windows.Foundation;
using Windows.Graphics;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    private bool _titleBarMode;
    private bool _titleBarRegionsQueued;
    private string _titleBarRegionsKey = "";
    private double _titleBarInset; // room kept clear for the caption buttons, in layout units at the top bar's size

    /// <summary>Turns the mode on or off from the saved setting (start-up, the Settings row).</summary>
    internal void ApplyTitleBarMode()
    {
        try
        {
            bool on = ViewModel.Settings.TopBarInTitleBar && _xamlTopBar != null;
            if (AppWindow.TitleBar is not { } titleBar) return;
            if (on == _titleBarMode && titleBar.ExtendsContentIntoTitleBar == on) return;
            _titleBarMode = on;
            titleBar.ExtendsContentIntoTitleBar = on;
            if (on)
            {
                titleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
                if (_xamlTopBar != null)
                {
                    _xamlTopBar.LayoutUpdated -= TopBar_LayoutUpdated;
                    _xamlTopBar.LayoutUpdated += TopBar_LayoutUpdated;
                }
            }
            else
            {
                titleBar.PreferredHeightOption = TitleBarHeightOption.Standard;
                if (_xamlTopBar != null) _xamlTopBar.LayoutUpdated -= TopBar_LayoutUpdated;
                _titleBarInset = 0;
                _titleBarRegionsKey = "";
                ClearTitleBarRegions();
            }
            ApplyTitleBarColors();
            ApplyTopBarScale(); // adds or drops the room for the caption buttons
            QueueTitleBarRegions();
            CrashReporter.Log($"[MainWindow.ApplyTitleBarMode] Top bar in the title bar: {(on ? "on" : "off")}");
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException or ArgumentException)
        {
            CrashReporter.Log($"[MainWindow.ApplyTitleBarMode] {ex.Message}");
        }
    }

    /// <summary>The top bar's right padding at its current size: the caption buttons' room when the mode is on.</summary>
    private double TitleBarRightInset => _titleBarMode ? _titleBarInset : 0;

    private void TopBar_LayoutUpdated(object? sender, object e) => QueueTitleBarRegions();

    /// <summary>One region update after the current layout pass (LayoutUpdated fires for every pass in the window).</summary>
    private void QueueTitleBarRegions()
    {
        if (!_titleBarMode || _titleBarRegionsQueued) return;
        _titleBarRegionsQueued = true;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            _titleBarRegionsQueued = false;
            UpdateTitleBarRegions();
        });
    }

    private void UpdateTitleBarRegions()
    {
        if (!_titleBarMode || _xamlTopBar?.XamlRoot is not { } root || _xamlTopBar.ActualWidth <= 0) return;
        try
        {
            double dpi = root.RasterizationScale;
            var bar = BoundsInWindow(_xamlTopBar);
            if (bar.Width <= 0) return;

            // Room for the caption buttons, in the bar's own units (interface size and top bar size included)
            double units = _xamlTopBar.ActualWidth / bar.Width;
            double inset = AppWindow.TitleBar.RightInset / dpi * units;
            if (Math.Abs(inset - _titleBarInset) > 0.5)
            {
                _titleBarInset = inset;
                ApplyTopBarScale();
            }

            var passthrough = new List<RectInt32>();
            foreach (var el in TitleBarInteractiveElements())
            {
                var r = BoundsInWindow(el);
                if (r.Width > 0 && r.Height > 0) passthrough.Add(ToPixels(r, dpi));
            }
            var caption = ToPixels(bar, dpi);
            var key = $"{caption.X},{caption.Y},{caption.Width},{caption.Height}|" + string.Join(";", passthrough.Select(p => $"{p.X},{p.Y},{p.Width},{p.Height}"));
            if (key == _titleBarRegionsKey) return;
            _titleBarRegionsKey = key;

            var source = InputNonClientPointerSource.GetForWindowId(AppWindow.Id);
            source.SetRegionRects(NonClientRegionKind.Caption, new[] { caption });
            source.SetRegionRects(NonClientRegionKind.Passthrough, passthrough.ToArray());
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or ArgumentException or InvalidOperationException)
        {
            CrashReporter.Log($"[MainWindow.UpdateTitleBarRegions] {ex.Message}");
        }
    }

    private void ClearTitleBarRegions()
    {
        try
        {
            var source = InputNonClientPointerSource.GetForWindowId(AppWindow.Id);
            source.ClearRegionRects(NonClientRegionKind.Caption);
            source.ClearRegionRects(NonClientRegionKind.Passthrough);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or ArgumentException)
        {
            CrashReporter.Log($"[MainWindow.ClearTitleBarRegions] {ex.Message}");
        }
    }

    /// <summary>What has to stay clickable in the bar: its buttons and boxes, the brand (back to the games) and the size grip.</summary>
    private IEnumerable<FrameworkElement> TitleBarInteractiveElements()
    {
        if (_topBarBrand is FrameworkElement brand && brand.Visibility == Visibility.Visible) yield return brand;
        if (_topBarGrip is { Visibility: Visibility.Visible } grip) yield return grip;
        if (_xamlTopBar == null) yield break;
        var stack = new Stack<DependencyObject>();
        stack.Push(_xamlTopBar);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (node is UIElement { Visibility: not Visibility.Visible }) continue;
            if (node is ButtonBase or TextBox or ComboBox or AutoSuggestBox or ToggleSwitch or Slider)
            {
                yield return (FrameworkElement)node;
                continue; // its parts are covered by it
            }
            int n = VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < n; i++) stack.Push(VisualTreeHelper.GetChild(node, i));
        }
    }

    private static Rect BoundsInWindow(FrameworkElement el)
    {
        try { return el.TransformToVisual(null).TransformBounds(new Rect(0, 0, el.ActualWidth, el.ActualHeight)); }
        catch (ArgumentException) { return Rect.Empty; } // not in the tree (any more)
    }

    private static RectInt32 ToPixels(Rect r, double dpi) => new(
        (int)Math.Floor(r.X * dpi), (int)Math.Floor(r.Y * dpi),
        (int)Math.Ceiling(r.Width * dpi), (int)Math.Ceiling(r.Height * dpi));
}
