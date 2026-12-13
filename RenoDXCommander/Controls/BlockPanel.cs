using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using Windows.Foundation;

namespace RenoDXCommander.Controls;

/// <summary>
/// Places Spotlight's sections in rows of columns (SpotlightPageLayout): the game page, and with a
/// <see cref="Viewport"/> the columns beside it. Moving a section only changes where it's drawn, so it keeps its
/// state. Columns that don't fit beside each other are shown under each other. On top of the sections it can place
/// <see cref="SetExtras"/>: the layout editor's covers and grips (DetailLayoutHost.LayoutEditor.cs).
/// </summary>
public sealed class BlockPanel : Panel
{
    /// <summary>
    /// <c>Height</c> = set by the user, 0 = as tall as its content. <c>Limit</c> = a long list: only as tall as what's beside it.
    /// <c>Fill</c> = gets the height the others in its column leave (beside the page). <c>Stretch</c> = fills its row's height.
    /// </summary>
    public sealed record Item(string Key, FrameworkElement Root, double Height = 0, bool Limit = false, bool Fill = false, bool Stretch = false);
    public sealed record Column(IReadOnlyList<Item> Items, double Share);
    public sealed record Row(IReadOnlyList<Column> Columns, bool Side = false);

    private const double LimitAlone = 560, LimitBeside = 320, FillLeast = 220;

    private IReadOnlyList<Row> _rows = Array.Empty<Row>();
    private IReadOnlyList<(FrameworkElement Element, Func<Rect> Place)> _extras = Array.Empty<(FrameworkElement, Func<Rect>)>();
    private readonly Dictionary<string, Rect> _places = new(StringComparer.Ordinal);
    private readonly List<(Row Row, Rect Bounds, bool Stacked)> _shownRows = new();
    private double _viewport;

    public double RowGap { get; init; } = 20;
    public double ColumnGap { get; init; } = 16;

    /// <summary>The height of the area this scrolls in: one section then fills what the others leave. 0 = no limit (the page).</summary>
    public double Viewport
    {
        get => _viewport;
        set
        {
            if (Math.Abs(value - _viewport) < 0.5) return;
            _viewport = value;
            InvalidateMeasure();
        }
    }

    /// <summary>The size of everything shown (known while the extras are placed, unlike ActualWidth).</summary>
    public Size ContentSize { get; private set; }

    public IReadOnlyList<Row> Rows => _rows;
    /// <summary>Where a section is, in this panel.</summary>
    public Rect? PlaceOf(string key) => _places.TryGetValue(key, out var r) ? r : null;
    /// <summary>The shown rows; <c>Stacked</c> = its columns didn't fit beside each other.</summary>
    public IReadOnlyList<(Row Row, Rect Bounds, bool Stacked)> ShownRows => _shownRows;

    public void Show(IReadOnlyList<Row> rows)
    {
        _rows = rows;
        var wanted = rows.SelectMany(r => r.Columns).SelectMany(c => c.Items).Select(i => i.Root).ToHashSet();
        var extras = _extras.Select(e => e.Element).ToHashSet();
        for (int i = Children.Count - 1; i >= 0; i--)
            if (Children[i] is FrameworkElement e && !wanted.Contains(e) && !extras.Contains(e)) Children.RemoveAt(i);
        foreach (var root in wanted)
        {
            if (Children.Contains(root)) continue;
            if (root.Parent is Panel other) other.Children.Remove(root); // it was in the other area
            Children.Insert(0, root); // under the extras
        }
        InvalidateMeasure();
    }

    /// <summary>Elements on top of the sections; their place is asked for at every layout.</summary>
    public void SetExtras(IReadOnlyList<(FrameworkElement Element, Func<Rect> Place)> extras)
    {
        foreach (var (element, _) in _extras) Children.Remove(element);
        _extras = extras;
        foreach (var (element, _) in extras) Children.Add(element);
        InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = double.IsFinite(availableSize.Width) ? availableSize.Width : 800;
        _places.Clear();
        _shownRows.Clear();
        // A hidden child that was never measured doesn't tell the panel when it becomes visible
        foreach (var c in Children)
            if (c.Visibility == Visibility.Collapsed) c.Measure(new Size(0, 0));

        double y = 0;
        foreach (var row in _rows)
        {
            var columns = row.Columns
                .Select(c => (Items: c.Items.Where(i => i.Root.Visibility == Visibility.Visible).ToList(), c.Share))
                .Where(c => c.Items.Count > 0).ToList();
            if (columns.Count == 0) continue;
            if (_shownRows.Count > 0) y += RowGap;
            var widths = SpotlightBlockMath.ColumnWidths(width, ColumnGap,
                columns.Select(c => (c.Share, c.Items.Max(i => SpotlightBlockMath.MinColumnWidth(i.Key)))).ToList());
            double top = y;
            if (widths == null || columns.Count == 1)
            {
                for (int c = 0; c < columns.Count; c++)
                    y = PlaceColumn(columns[c].Items, 0, width, y + (c > 0 ? RowGap : 0), LimitAlone);
            }
            else
            {
                // The columns with a long list go last: they're as tall as the others
                double tallest = 0, x = 0;
                var lefts = new double[columns.Count];
                for (int c = 0; c < columns.Count; c++) { lefts[c] = x; x += widths[c] + ColumnGap; }
                foreach (var c in Enumerable.Range(0, columns.Count).OrderBy(c => columns[c].Items.Any(IsLimited)))
                    tallest = Math.Max(tallest, PlaceColumn(columns[c].Items, lefts[c], widths[c], y, Math.Max(LimitBeside, tallest)) - y);
                // Beside the page each column is as tall as what's in it
                for (int c = 0; c < columns.Count && !(row.Side && _viewport > 0); c++) StretchLast(columns[c].Items, y + tallest);
                y += tallest;
            }
            _shownRows.Add((row, new Rect(0, top, width, Math.Max(0, y - top)), widths == null));
        }
        ContentSize = new Size(width, y);
        foreach (var (element, place) in _extras)
        {
            var r = place();
            element.Measure(new Size(r.Width, r.Height));
        }
        return new Size(width, y);
    }

    private static bool IsLimited(Item i) => i.Limit && i.Height <= 0;

    /// <summary>Puts a column's sections under each other; returns where it ends. <paramref name="limit"/> = the height a long list keeps the column within.</summary>
    private double PlaceColumn(List<Item> items, double x, double width, double y, double limit)
    {
        var heights = new double[items.Count];
        double used = RowGap * (items.Count - 1);
        bool Waits(Item i) => _viewport > 0 ? i.Fill : IsLimited(i);
        for (int i = 0; i < items.Count; i++)
            if (!Waits(items[i])) used += heights[i] = MeasureItem(items[i], width, double.PositiveInfinity);
        for (int i = 0; i < items.Count; i++)
            if (Waits(items[i]))
                used += heights[i] = MeasureItem(items[i], width, _viewport > 0
                    ? Math.Max(FillLeast, _viewport - used)
                    : items.Count > 1 && limit == LimitAlone ? limit : Math.Max(LimitBeside, limit - used));
        for (int i = 0; i < items.Count; i++)
        {
            _places[items[i].Key] = new Rect(x, y, width, heights[i]);
            y += heights[i] + RowGap;
        }
        return y - RowGap;
    }

    private static double MeasureItem(Item item, double width, double most)
    {
        if (item.Height > 0 && !item.Fill)
        {
            item.Root.Measure(new Size(width, item.Height));
            return item.Height;
        }
        if (double.IsInfinity(most) && item.Limit) most = LimitAlone;
        item.Root.Measure(new Size(width, most));
        return item.Root.DesiredSize.Height;
    }

    /// <summary>The last card of a column reaches the bottom of the row, so cards side by side end at the same height.</summary>
    private void StretchLast(List<Item> items, double bottom)
    {
        var last = items[^1];
        if (!last.Stretch || last.Height > 0) return;
        var r = _places[last.Key];
        if (bottom > r.Bottom) _places[last.Key] = new Rect(r.X, r.Y, r.Width, bottom - r.Y);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (var item in _rows.SelectMany(r => r.Columns).SelectMany(c => c.Items))
            if (_places.TryGetValue(item.Key, out var r)) item.Root.Arrange(r);
        foreach (var (element, place) in _extras) element.Arrange(place());
        return finalSize;
    }
}
