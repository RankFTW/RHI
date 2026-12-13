// DetailLayoutHost.LayoutEditor.Drag.cs -- moving a section while the layout is being edited: dragging its cover with
// the mouse, or picking it up with A / Enter and choosing a place with the D-pad / arrow keys. A line or an area shows
// where it will go. The places come from Services/SpotlightBlockMath.cs; points are in the area that holds the page
// (MainWindow.ContentColumn).

using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using RenoDXCommander.Controls;
using RenoDXCommander.Services;
using Windows.Foundation;
using VirtualKey = Windows.System.VirtualKey;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

internal sealed partial class DetailLayoutHost
{
    private const double MoveStart = 6, ScrollZone = 70;

    private string? _moveKey;             // the section being moved
    private bool _moveHeld;               // picked up with a controller or the keyboard, not the mouse
    private SpotlightBlockMath.Target? _moveTarget;
    private Point _moveAt;
    private Border? _moveLine, _moveName;
    private DispatcherQueueTimer? _moveScrollTimer;
    private string? _lastCover;           // where Up from the edit bar goes back to

    /// <summary>A section is picked up with the controller or keyboard.</summary>
    internal bool IsHolding => _moveKey != null && _moveHeld;
    /// <summary>The section whose cover has focus, if one does.</summary>
    internal string? FocusedBlock => _covers.Values.FirstOrDefault(c => c.FocusState != FocusState.Unfocused)?.Key;

    private void HookCover(BlockCover cover)
    {
        uint? pointer = null;
        Point start = default;
        cover.PointerPressed += (s, e) =>
        {
            var point = e.GetCurrentPoint(_window.ContentColumn);
            if (point.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Mouse && !point.Properties.IsLeftButtonPressed) return;
            CancelMove();
            if (!cover.CapturePointer(e.Pointer)) return;
            pointer = e.Pointer.PointerId;
            start = point.Position;
            e.Handled = true;
        };
        cover.PointerMoved += (s, e) =>
        {
            if (pointer != e.Pointer.PointerId) return;
            var at = e.GetCurrentPoint(_window.ContentColumn).Position;
            if (_moveKey == null)
            {
                if (Math.Abs(at.X - start.X) < MoveStart && Math.Abs(at.Y - start.Y) < MoveStart) return;
                BeginMove(cover.Key, held: false);
            }
            DragTo(at);
            e.Handled = true;
        };
        cover.PointerReleased += (s, e) =>
        {
            if (pointer != e.Pointer.PointerId) return;
            pointer = null; // before the capture goes: losing it cancels
            cover.ReleasePointerCaptures();
            if (_moveKey != null) DropMoved();
            else cover.Focus(FocusState.Pointer);
            e.Handled = true;
        };
        cover.PointerCaptureLost += (s, e) =>
        {
            if (pointer != e.Pointer.PointerId) return;
            pointer = null;
            CancelMove();
        };
        cover.KeyDown += (s, e) => e.Handled = CoverKey(cover.Key, e.Key);
    }

    private static bool IsDown(VirtualKey key) =>
        Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    /// <summary>Keyboard on a section: Enter picks it up and puts it down, the arrow keys move, Delete hides.</summary>
    private bool CoverKey(string key, VirtualKey pressed)
    {
        switch (pressed)
        {
            case VirtualKey.Enter or VirtualKey.Space: EditSelect(key); return true;
            case VirtualKey.Left: EditMove(-1, 0); return true;
            case VirtualKey.Right: EditMove(1, 0); return true;
            case VirtualKey.Up: EditMove(0, -1); return true;
            case VirtualKey.Down: EditMove(0, 1); return true;
            case VirtualKey.Delete: ShowBlock(key, false); return true;
            case VirtualKey.Z when IsDown(VirtualKey.Control): UndoEdit(); return true;
            default: return false;
        }
    }

    // ── Moving ────────────────────────────────────────────────────────────────

    private void BeginMove(string key, bool held)
    {
        CancelMove();
        if (!_editing || _editCanvas == null || BlockRoot(key) is not { } root) return;
        _moveKey = key;
        _moveHeld = held;
        root.Opacity = 0.45;
        _moveLine = new Border { BorderBrush = TabsTheme.B(TabsTheme.Accent), Visibility = Visibility.Collapsed };
        _editCanvas.Children.Add(_moveLine);
        if (held) return;
        DimBar(true);
        _moveName = new Border
        {
            Background = TabsTheme.B(TabsTheme.PanelBg),
            BorderBrush = TabsTheme.B(TabsTheme.Accent),
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 7, 14, 8),
            Child = new TextBlock
            {
                Text = BlockTitle(key),
                FontSize = 14,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = TabsTheme.B(TabsTheme.TextPrimary),
            },
        };
        _editCanvas.Children.Add(_moveName);
    }

    /// <summary>Stops a move; the section stays where it was.</summary>
    private void CancelMove()
    {
        if (_moveKey == null) return;
        if (BlockRoot(_moveKey) is { } root) root.Opacity = 1;
        _moveKey = null;
        _moveTarget = null;
        _moveScrollTimer?.Stop();
        _moveLine = _moveName = null;
        _editCanvas?.Children.Clear();
        DimBar(false);
    }

    /// <summary>The sections as they're on screen now, and the page: down to the end of what's visible.</summary>
    private (List<SpotlightBlockMath.Block> Shown, Rect Page) OnScreen()
    {
        if (_window.ContentColumn is not { } area || _pagePanel is not { IsLoaded: true } panel) return (new(), default);
        var to = panel.TransformToVisual(area);
        var page = to.TransformBounds(new Rect(0, 0, panel.ContentSize.Width, Math.Max(panel.ContentSize.Height, panel.Viewport)));
        return (panel.Shown.Select(b => b with { Bounds = to.TransformBounds(b.Bounds) }).ToList(), page);
    }

    /// <summary>Every place the section can go now.</summary>
    private List<SpotlightBlockMath.Target> Places(string key, List<SpotlightBlockMath.Block> shown, Rect page)
    {
        if (_pagePanel == null || shown.Count == 0) return new();
        var layout = SettledCopy();
        var least = LeastUnits(_pagePanel.ContentSize.Width);
        return SpotlightBlockMath.Targets(shown, key, page, GapOnScreen, PageIsNarrow,
            t => layout.Clone().Move(key, t.Drop, t.Anchor, BlockShown, least, t.X, t.W));
    }

    /// <summary>The layout, made to say what's on screen now (SpotlightPageLayout.Settle): what a change starts from.</summary>
    private SpotlightPageLayout SettledCopy()
    {
        var layout = PageLayout.Clone();
        if (!PageIsNarrow) layout.Settle(k => _pagePanel!.PlaceOf(k)?.Top, BlockShown);
        return layout;
    }

    private static Rect BoundsIn(UIElement area, FrameworkElement e) =>
        e.TransformToVisual(area).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight));

    private double GapOnScreen => BlockPanel.Gap * _window.PageScale;

    private void ShowTarget(SpotlightBlockMath.Target? target)
    {
        _moveTarget = target;
        if (_moveLine == null) return;
        _moveLine.Visibility = target == null ? Visibility.Collapsed : Visibility.Visible;
        if (target == null) return;
        // A thin line between sections, or the area it gets
        bool line = Math.Min(target.Line.Width, target.Line.Height) < 12;
        _moveLine.Background = TabsTheme.B(line ? TabsTheme.Accent : "#407AACDD");
        _moveLine.BorderThickness = new Thickness(line ? 0 : 2);
        _moveLine.CornerRadius = new CornerRadius(line ? 2 : 16);
        _moveLine.Width = target.Line.Width;
        _moveLine.Height = target.Line.Height;
        Canvas.SetLeft(_moveLine, target.Line.X);
        Canvas.SetTop(_moveLine, target.Line.Y);
    }

    /// <summary>The mouse, with a section: shows where it would go.</summary>
    private void DragTo(Point at)
    {
        if (_moveKey == null) return;
        _moveAt = at;
        if (_moveName != null)
        {
            Canvas.SetLeft(_moveName, at.X + 14);
            Canvas.SetTop(_moveName, at.Y + 12);
        }
        var (shown, page) = OnScreen();
        ShowTarget(SpotlightBlockMath.TargetAt(Places(_moveKey, shown, page), shown, _moveKey, at, page, GapOnScreen));
        // Near the top or bottom of the page it scrolls
        if (_moveScrollTimer == null)
        {
            _moveScrollTimer = _window.DispatcherQueue.CreateTimer();
            _moveScrollTimer.Interval = TimeSpan.FromMilliseconds(16);
            _moveScrollTimer.Tick += (_, _) => ScrollWhileMoving();
        }
        if (ScrollSpeed(at) != 0) _moveScrollTimer.Start();
        else _moveScrollTimer.Stop();
    }

    private double ScrollSpeed(Point at)
    {
        double bottom = _window.DetailScrollViewer.ActualHeight - EditBarRoom - ScrollZone / 2;
        return at.Y < ScrollZone ? Math.Max(-18, (at.Y - ScrollZone) / 4) : at.Y > bottom ? Math.Min(18, (at.Y - bottom) / 4) : 0;
    }

    private void ScrollWhileMoving()
    {
        var page = _window.DetailScrollViewer;
        double to = Math.Clamp(page.VerticalOffset + ScrollSpeed(_moveAt), 0, page.ScrollableHeight);
        if (_moveKey == null || _moveHeld || Math.Abs(to - page.VerticalOffset) < 0.5) { _moveScrollTimer?.Stop(); return; }
        page.ChangeView(null, to, null, disableAnimation: true);
        DragTo(_moveAt);
    }

    private void DropMoved()
    {
        if (_moveKey is not { } key) return;
        var target = _moveTarget;
        CancelMove();
        if (target != null) MoveBlock(key, target);
    }

    private void MoveBlock(string key, SpotlightBlockMath.Target target)
    {
        if (_pagePanel == null) return;
        var before = EditStateNow();
        var layout = SettledCopy();
        if (!layout.Move(key, target.Drop, target.Anchor, BlockShown, LeastUnits(_pagePanel.ContentSize.Width), target.X, target.W)) return;
        UseLayout(layout);
        EditDone(before, $"{key} {target.Drop} {target.Anchor}");
        _window.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => { if (_covers.TryGetValue(key, out var cover)) cover.StartBringIntoView(); });
    }

    /// <summary>Dev screenshots: what dragging a section to a point does (MainWindow.DevScreenshot).</summary>
    internal void DevDrag(string key, Point to, bool drop)
    {
        BeginMove(key, held: false);
        DragTo(to);
        CrashReporter.Log($"[DetailLayoutHost.DevDrag] {key} at {to.X:0},{to.Y:0}: {_moveTarget}");
        if (drop) DropMoved();
    }

    /// <summary>Dev screenshots: what dragging a section's left or right edge to a step of the page (0-96) does.</summary>
    internal void DevEdge(string key, bool left, int to)
    {
        if (!_editing || _pagePanel == null) return;
        var before = EditStateNow();
        DragEdge(SettledCopy().ToString(), key, left, to, PlacesNow(_pagePanel));
        EditDone(before, key + " width");
        _window.UpdateDetailPanelWidth();
    }

    /// <summary>Dev screenshots: what dragging a section's bottom edge to this height does, snapping included.</summary>
    internal void DevHeight(string key, double height)
    {
        if (!_editing || _pagePanel == null) return;
        var before = EditStateNow();
        SetBlockHeight(key, SpotlightBlockMath.SnapHeight(_pagePanel.Shown, key, height, BlockPanel.Gap, _pagePanel.Viewport, SnapNear));
        EditDone(before, key + " height");
        _window.UpdateDetailPanelWidth();
        _window.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => CrashReporter.Log(
            $"[DetailLayoutHost.DevHeight] Page ends at {_pagePanel.ContentSize.Height:0.#} of {_pagePanel.Viewport:0.#}, scrolls {_window.DetailScrollViewer.ScrollableHeight:0.#}"));
    }

    /// <summary>Dev screenshots: what a button on the bar does. "undo", "reset", "add" (opens the menu), "add:&lt;section&gt;", "hide:&lt;section&gt;".</summary>
    internal void DevBar(string action)
    {
        if (!_editing) return;
        switch (action.Split(':'))
        {
            case ["undo"]: UndoEdit(); break;
            case ["reset"]: ResetEdit(); break;
            case ["add"] when _editUndoBtn != null: ShowAddMenu(_editUndoBtn); break;
            case ["add", var key]: ShowBlock(key, true); break;
            case ["hide", var key]: ShowBlock(key, false); break;
        }
    }

    // ── Controller and keyboard ───────────────────────────────────────────────

    /// <summary>A / Enter on a section: picks it up, or puts it down at the line.</summary>
    internal void EditSelect(string key)
    {
        if (!IsHolding) { BeginMove(key, held: true); return; }
        var held = _moveKey;
        DropMoved();
        _window.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => FocusCover(held));
    }

    /// <summary>B / Esc: puts a picked-up section back, else leaves editing.</summary>
    internal void EditBack()
    {
        if (_moveKey != null) CancelMove();
        else SetEditing(false);
    }

    internal void EditUndo() => UndoEdit();
    internal void EditHide(string key) => ShowBlock(key, false);

    /// <summary>D-pad / arrow keys: the held section's next place, else the next section or button of the edit bar.</summary>
    internal void EditMove(int dx, int dy)
    {
        if (_window.ContentColumn is not { } area) return;
        if (IsHolding) { MoveHeld(area, dx, dy); return; }

        var bar = BarButtons();
        var focused = FocusManager.GetFocusedElement(area.XamlRoot) as Control;
        int inBar = focused == null ? -1 : bar.IndexOf(focused);
        if (inBar >= 0)
        {
            if (dy < 0) FocusCover(_lastCover);
            else if (dx != 0 && inBar + dx >= 0 && inBar + dx < bar.Count) bar[inBar + dx].Focus(FocusState.Keyboard);
            return;
        }
        if (focused is not BlockCover at) { FocusCover(_lastCover); return; }
        _lastCover = at.Key;
        var covers = _covers.Values.Where(c => !ReferenceEquals(c, at)).ToList();
        int next = SpotlightBlockMath.Next(covers.Select(c => BoundsIn(area, c)).ToList(), BoundsIn(area, at), dx, dy);
        if (next >= 0)
        {
            covers[next].Focus(FocusState.Keyboard);
            covers[next].StartBringIntoView();
        }
        else if (dy > 0 && bar.Count > 0) bar[^1].Focus(FocusState.Keyboard); // Done
    }

    private void MoveHeld(Grid area, int dx, int dy)
    {
        if (_moveKey is not { } key || !_covers.TryGetValue(key, out var cover)) return;
        var (shown, onScreen) = OnScreen();
        var places = Places(key, shown, onScreen);
        int next = SpotlightBlockMath.Next(places.Select(p => p.Line).ToList(), _moveTarget?.Line ?? BoundsIn(area, cover), dx, dy);
        if (next < 0) return;
        var place = places[next];
        ShowTarget(place);
        if (place.Drop is SpotlightDrop.ColumnLeft or SpotlightDrop.ColumnRight) return; // all the way down the page
        // Scroll the line into view, then find it again where it is now
        var page = _window.DetailScrollViewer;
        double y = place.Line.Y + Math.Min(place.Line.Height, 80) / 2, bottom = page.ActualHeight - EditBarRoom - ScrollZone;
        double by = y < ScrollZone ? y - ScrollZone : y > bottom ? y - bottom : 0;
        double to = Math.Clamp(page.VerticalOffset + by, 0, page.ScrollableHeight);
        if (Math.Abs(to - page.VerticalOffset) < 1) return;
        page.ChangeView(null, to, null, disableAnimation: true);
        page.UpdateLayout();
        (shown, onScreen) = OnScreen();
        ShowTarget(Places(key, shown, onScreen).FirstOrDefault(t => t.Drop == place.Drop && t.Anchor == place.Anchor && t.X == place.X));
    }

    private List<Control> BarButtons() =>
        (_editBar?.Child as WrapPanel)?.Children.OfType<StackPanel>().FirstOrDefault()?.Children.OfType<Control>().Where(b => b.IsEnabled).ToList() ?? new();
}
