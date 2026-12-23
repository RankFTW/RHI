using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using Windows.Foundation;

namespace RenoDXCommander.Controls;

/// <summary>
/// Draws Spotlight's game page: every section at its own left edge and width (SpotlightPageLayout), as high as the
/// ones before it allow (SpotlightBlockMath.Stack). Moving a section only changes where it's drawn, so it keeps its
/// state. On top of the sections it can place <see cref="SetExtras"/>: the layout editor's covers and grips
/// (DetailLayoutHost.LayoutEditor.cs).
/// </summary>
public sealed class BlockPanel : Panel
{
    /// <summary>
    /// <c>Height</c> = set by the user, 0 = as tall as its content. <c>Grows</c> = a long list that uses the height that's left; the lowest
    /// number first, 0 = it doesn't. <c>Stretch</c> = reaches down to the section below it.
    /// </summary>
    public sealed record Item(string Key, FrameworkElement Root, double Height = 0, int Grows = 0, bool Stretch = false);

    /// <summary>A long list is at least this tall (when it has that much in it).</summary>
    private const double GrowLeast = 320;

    private IReadOnlyList<Item> _items = Array.Empty<Item>();
    private Func<double, IReadOnlyList<SpotlightPageLayout.Block>> _places = _ => Array.Empty<SpotlightPageLayout.Block>();
    private IReadOnlyList<(FrameworkElement Element, Func<Rect> Place)> _extras = Array.Empty<(FrameworkElement, Func<Rect>)>();
    private (FrameworkElement Element, Func<Rect?> Place)? _highlight;
    private readonly List<SpotlightBlockMath.Block> _shown = new();
    private double _viewport;

    public const double Gap = 18;

    /// <summary>The height that's visible at once: long lists go down to there when nothing is in the way.</summary>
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

    /// <summary>Room under the sections, only when they don't fit the <see cref="Viewport"/> anyway: so the last one scrolls clear of the edit bar.</summary>
    public double EndRoom
    {
        get => _endRoom;
        set
        {
            if (_endRoom == value) return;
            _endRoom = value;
            InvalidateMeasure();
        }
    }
    private double _endRoom;

    /// <summary>The size of everything shown (known while the extras are placed, unlike ActualWidth).</summary>
    public Size ContentSize { get; private set; }

    /// <summary>The sections as they're drawn now, upper ones first where two are above each other.</summary>
    public IReadOnlyList<SpotlightBlockMath.Block> Shown => _shown;
    /// <summary>Where a section is, in this panel.</summary>
    public Rect? PlaceOf(string key) => _shown.FirstOrDefault(b => b.Key == key)?.Bounds;

    /// <summary><paramref name="places"/> = the sections' places at a width of the page.</summary>
    public void Show(IReadOnlyList<Item> items, Func<double, IReadOnlyList<SpotlightPageLayout.Block>> places)
    {
        _items = items;
        _places = places;
        var wanted = items.Select(i => i.Root).ToHashSet();
        var extras = _extras.Select(e => e.Element).ToHashSet();
        if (_highlight is { } hl) extras.Add(hl.Element);
        for (int i = Children.Count - 1; i >= 0; i--)
            if (Children[i] is FrameworkElement e && !wanted.Contains(e) && !extras.Contains(e)) Children.RemoveAt(i);
        foreach (var root in wanted)
            if (!Children.Contains(root)) Children.Insert(0, root); // under the extras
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

    /// <summary>
    /// Controller active-section highlight overlay drawn above sections (and below layout-editor extras)
    /// without shifting any section's layout.
    /// </summary>
    public void SetActiveHighlight(FrameworkElement? element, Func<Rect?>? place)
    {
        if (_highlight is { } old && !ReferenceEquals(old.Element, element))
            Children.Remove(old.Element);
        if (element == null || place == null)
        {
            _highlight = null;
            InvalidateArrange();
            return;
        }
        _highlight = (element, place);
        if (!Children.Contains(element))
        {
            int insertAt = Math.Max(0, Children.Count - _extras.Count);
            Children.Insert(insertAt, element);
        }
        InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = double.IsFinite(availableSize.Width) ? availableSize.Width : 800;
        _shown.Clear();
        // A hidden child that was never measured doesn't tell the panel when it becomes visible
        foreach (var c in Children)
            if (c.Visibility == Visibility.Collapsed) c.Measure(new Size(0, 0));

        double step = (width + Gap) / SpotlightPageLayout.Units;
        var blocks = _places(width).Select(b => (Block: b, Item: _items.FirstOrDefault(i => i.Key == b.Key)!))
            .Where(x => x.Item is { Root.Visibility: Visibility.Visible }).ToList();
        double WidthOf(SpotlightPageLayout.Block b) => Math.Max(0, b.W * step - Gap);
        var stacked = blocks.Select(x =>
        {
            var (block, item) = x;
            if (item.Height > 0) return new SpotlightBlockMath.Stacked(block.X, block.W, item.Height);
            item.Root.Measure(new Size(WidthOf(block), item.Grows > 0 ? SpotlightPageLayout.MaxHeight : double.PositiveInfinity));
            double natural = item.Root.DesiredSize.Height;
            return item.Grows > 0
                ? new SpotlightBlockMath.Stacked(block.X, block.W, Math.Min(natural, GrowLeast), natural, item.Grows, item.Stretch)
                : new SpotlightBlockMath.Stacked(block.X, block.W, natural, Stretch: item.Stretch);
        }).ToList();
        var places = SpotlightBlockMath.Stack(stacked, Gap, _viewport);
        for (int i = 0; i < blocks.Count; i++)
        {
            var (block, item) = blocks[i];
            var size = new Size(WidthOf(block), places[i].Height);
            // Only a set height, or a list that got less than it has in it: measured at a fixed height, a section whose content
            // grows later doesn't tell the panel
            if (item.Height > 0 || size.Height < stacked[i].Most - 0.5) item.Root.Measure(size);
            _shown.Add(new(item.Key, new Rect(block.X * step, places[i].Top, size.Width, size.Height), block.X, block.W));
        }
        ContentSize = new Size(width, _shown.Select(b => b.Bounds.Bottom).DefaultIfEmpty(0).Max());
        foreach (var (element, place) in _extras)
        {
            var r = place();
            element.Measure(new Size(r.Width, r.Height));
        }
        if (_highlight is { } hl)
        {
            if (hl.Place() is { } hr)
            {
                hl.Element.Visibility = Visibility.Visible;
                hl.Element.Measure(new Size(Math.Max(0, hr.Width), Math.Max(0, hr.Height)));
            }
            else
            {
                hl.Element.Visibility = Visibility.Collapsed;
                hl.Element.Measure(new Size(0, 0));
            }
        }
        return new Size(width, ContentSize.Height + (ContentSize.Height > _viewport + 1 ? _endRoom : 0));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (var item in _items)
            if (PlaceOf(item.Key) is { } r) item.Root.Arrange(r);
        if (_highlight is { } hl && hl.Place() is { } hr)
            hl.Element.Arrange(hr);
        foreach (var (element, place) in _extras) element.Arrange(place());
        return finalSize;
    }
}
