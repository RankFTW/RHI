// DetailLayoutHost.LayoutEditor.Drag.cs -- moving a section while the layout is being edited: dragging its cover with
// the mouse, or picking it up with A / Enter and choosing a place with the D-pad / arrow keys. A line shows where it
// will go. The places come from Services/SpotlightBlockMath.cs; points are in the area that holds the page and the
// column beside it (MainWindow.ContentColumn).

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
    private const double MoveStart = 6, StripWidth = 96, ScrollZone = 70;

    private string? _moveKey;             // the section being moved
    private bool _moveHeld;               // picked up with a controller or the keyboard, not the mouse
    private SpotlightBlockMath.Target? _moveTarget;
    private Point _moveAt;
    private Border? _moveLine, _moveName;
    private readonly List<Border> _moveStrips = new();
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

    /// <summary>Keyboard on a section: Enter picks it up and puts it down, the arrow keys move, Delete hides.</summary>
    private bool CoverKey(string key, VirtualKey pressed)
    {
        static bool Ctrl() => Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        switch (pressed)
        {
            case VirtualKey.Enter or VirtualKey.Space: EditSelect(key); return true;
            case VirtualKey.Left: EditMove(-1, 0); return true;
            case VirtualKey.Right: EditMove(1, 0); return true;
            case VirtualKey.Up: EditMove(0, -1); return true;
            case VirtualKey.Down: EditMove(0, 1); return true;
            case VirtualKey.Delete: ShowBlock(key, false); return true;
            case VirtualKey.Z when Ctrl(): UndoEdit(); return true;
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
        if (key != SpotlightPageLayout.Hero) AddStrips();
        _moveLine = new Border { Background = TabsTheme.B(TabsTheme.Accent), CornerRadius = new CornerRadius(2), Visibility = Visibility.Collapsed };
        _editCanvas.Children.Add(_moveLine);
        if (held) return;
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
        _moveStrips.Clear();
        _editCanvas?.Children.Clear();
    }

    /// <summary>With nothing beside the page, both its sides are places to drop: that starts the column there.</summary>
    private void AddStrips()
    {
        if (_window.ContentColumn is not { } area || SideWanted) return;
        if (!SpotlightCardsLayout.Arrange(area.ActualWidth, PageMaxWidth, 0, SpotlightPageAlign.Left, SpotlightListLayout.MinPageWidth).Beside) return;
        foreach (bool left in new[] { true, false })
        {
            var strip = new Border
            {
                Width = StripWidth,
                Height = Math.Max(0, area.ActualHeight - CardTop - EditBarRoom - CardBottom),
                Background = TabsTheme.B(TabsTheme.PanelBg),
                BorderBrush = TabsTheme.B(TabsTheme.Accent),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(8),
                Opacity = 0.92,
                Child = new TextBlock
                {
                    Text = L("Beside the page"),
                    FontSize = 13,
                    TextWrapping = TextWrapping.Wrap,
                    TextAlignment = TextAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = TabsTheme.B(TabsTheme.TextSecondary),
                },
            };
            Canvas.SetLeft(strip, left ? 8 : area.ActualWidth - StripWidth - 8);
            Canvas.SetTop(strip, CardTop);
            _moveStrips.Add(strip);
            _editCanvas!.Children.Add(strip);
        }
    }

    /// <summary>The sections as they're on screen now.</summary>
    private List<SpotlightBlockMath.Row> RowsOnScreen()
    {
        var rows = new List<SpotlightBlockMath.Row>();
        if (_window.ContentColumn is not { } area) return rows;
        void Add(BlockPanel? panel, double scale)
        {
            if (panel is not { IsLoaded: true }) return;
            var to = panel.TransformToVisual(area);
            foreach (var (row, bounds, _) in panel.ShownRows)
            {
                var columns = new List<IReadOnlyList<SpotlightBlockMath.Block>>();
                foreach (var column in row.Columns)
                {
                    var blocks = new List<SpotlightBlockMath.Block>();
                    foreach (var item in column.Items)
                        if (panel.PlaceOf(item.Key) is { } place) blocks.Add(new(item.Key, to.TransformBounds(place)));
                    if (blocks.Count > 0) columns.Add(blocks);
                }
                if (columns.Count > 0) rows.Add(new(to.TransformBounds(bounds), columns, row.Side, scale));
            }
        }
        Add(_pagePanel, _window.PageScale);
        if (CardsBeside && _cardsHost != null)
        {
            int at = rows.Count;
            Add(_sidePanel, 1);
            // Also the empty space under the sections, and beside them up to the edge of the window
            if (rows.Count > at)
            {
                var r = BoundsIn(area, _cardsHost);
                double left = CardsLeft ? 0 : r.Left, right = CardsLeft ? r.Right : Math.Max(r.Right, area.ActualWidth);
                rows[at] = rows[at] with { Bounds = new Rect(left, r.Y, right - left, r.Height), Room = SideRoom };
            }
        }
        foreach (var strip in _moveStrips)
            rows.Insert(0, new(new Rect(Canvas.GetLeft(strip), Canvas.GetTop(strip), strip.Width, strip.Height),
                new[] { Array.Empty<SpotlightBlockMath.Block>() }, Side: true));
        return rows;
    }

    /// <summary>How wide the columns beside the page can be together, with the page at its narrowest.</summary>
    private double SideRoom => (_window.ContentColumn?.ActualWidth ?? 0) - SpotlightListLayout.MinPageWidth - SpotlightCardsLayout.Edge;

    private static Rect BoundsIn(UIElement area, FrameworkElement e) =>
        e.TransformToVisual(area).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight));

    private double RowGapOnScreen => (_pagePanel?.RowGap ?? 20) * _window.PageScale;

    private void ShowTarget(SpotlightBlockMath.Target? target)
    {
        _moveTarget = target;
        if (_moveLine == null) return;
        _moveLine.Visibility = target == null ? Visibility.Collapsed : Visibility.Visible;
        if (target == null) return;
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
        ShowTarget(SpotlightBlockMath.TargetAt(RowsOnScreen(), _moveKey, at, RowGapOnScreen));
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
        var before = EditStateNow();
        var widths = before.CardsWidth > 0 ? PageLayout.SideWidths(before.CardsWidth) : null;
        if (!PageLayout.Move(key, target.Drop, target.Anchor)) return;
        if (widths != null) KeepSideWidths(key, widths);
        if (target.Drop == SpotlightDrop.Side && _window.ContentColumn is { } area)
        {
            // A new column at one side: the page goes against the other
            var settings = _window.ViewModel.Settings;
            if (target.Line.X < area.ActualWidth / 2) settings.SpotlightPageAlign = SpotlightPageAlign.Right;
            else if (settings.SpotlightPageAlign == SpotlightPageAlign.Right) settings.SpotlightPageAlign = SpotlightPageAlign.Left;
        }
        PageLayoutChanged();
        EditDone(before, $"{key} {target.Drop} {target.Anchor}");
        if (_covers.TryGetValue(key, out var cover))
            _window.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => cover.StartBringIntoView());
    }

    /// <summary>After a move: the columns beside the page keep the width they had, and a new one gets its own, from the free space there when there's enough.</summary>
    private void KeepSideWidths(string moved, Dictionary<SpotlightPageLayout.Column, double> before)
    {
        var now = PageLayout.Side;
        if (before.Count == 0 || now.Count == 0 || (now.Count == before.Count && now.All(before.ContainsKey))) return;
        // It was a column of its own and only changed places: the same width again
        double? own = before.Where(b => b.Key.Keys.Count == 0).Select(b => (double?)b.Value).FirstOrDefault();
        double usual = before.Values.Average(), free = _cardsPlace.Spare - SpotlightPageLayout.SideGap;
        double added = own ?? Math.Max(SpotlightCardsLayout.MinWidth, Math.Min(usual, free));
        _window.ViewModel.Settings.SpotlightCardsWidth = Math.Round(PageLayout.SetSideWidths(
            now.ToDictionary(c => c, c => before.TryGetValue(c, out var width) ? width : added)));
        CrashReporter.Log($"[DetailLayoutHost.LayoutEditor] {moved}: {now.Count} column(s) beside the page, {_window.ViewModel.Settings.SpotlightCardsWidth:0} wide");
    }

    /// <summary>Dev screenshots: what dragging a section to a point does (MainWindow.DevScreenshot).</summary>
    internal void DevDrag(string key, Point to, bool drop)
    {
        BeginMove(key, held: false);
        DragTo(to);
        CrashReporter.Log($"[DetailLayoutHost.DevDrag] {key} at {to.X:0},{to.Y:0}: {_moveTarget}");
        if (drop) DropMoved();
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
        var places = SpotlightBlockMath.Targets(RowsOnScreen(), key, RowGapOnScreen);
        int next = SpotlightBlockMath.Next(places.Select(p => p.Line).ToList(), _moveTarget?.Line ?? BoundsIn(area, cover), dx, dy);
        if (next < 0) return;
        var place = places[next];
        ShowTarget(place);
        if (place.Drop == SpotlightDrop.Side || (CardsBeside && place.Anchor != null && PageLayout.IsInSide(place.Anchor))) return;
        // Scroll the line into view, then find it again where it is now
        var page = _window.DetailScrollViewer;
        double y = place.Line.Y + Math.Min(place.Line.Height, 80) / 2, bottom = page.ActualHeight - EditBarRoom - ScrollZone;
        double by = y < ScrollZone ? y - ScrollZone : y > bottom ? y - bottom : 0;
        double to = Math.Clamp(page.VerticalOffset + by, 0, page.ScrollableHeight);
        if (Math.Abs(to - page.VerticalOffset) < 1) return;
        page.ChangeView(null, to, null, disableAnimation: true);
        page.UpdateLayout();
        ShowTarget(SpotlightBlockMath.Targets(RowsOnScreen(), key, RowGapOnScreen)
            .FirstOrDefault(t => t.Drop == place.Drop && t.Anchor == place.Anchor));
    }

    private List<Control> BarButtons() =>
        (_editBar?.Child as WrapPanel)?.Children.OfType<StackPanel>().FirstOrDefault()?.Children.OfType<Control>().Where(b => b.IsEnabled).ToList() ?? new();
}
