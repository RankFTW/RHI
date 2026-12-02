// SeparatedWrapPanel.cs -- lays out text parts left to right with a separator between them, moving a whole part
// to the next line when it doesn't fit. A separator is drawn only between two parts on the same line, so a
// wrapped line never starts (or ends) with "·" (issue #195: "310.9.16 · NVIDIA recommended preset" / "· 75% scale").
using Windows.Foundation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace RenoDXCommander.Overlay;

/// <summary>Children alternate part, separator, part, separator, part (odd indexes are separators).</summary>
internal sealed class SeparatedWrapPanel : Panel
{
    public double LineSpacing { get; set; } = 2;

    private readonly List<(int Index, Rect Rect)> _placed = new();

    protected override Size MeasureOverride(Size available)
    {
        foreach (var child in Children) child.Measure(new Size(available.Width, double.PositiveInfinity));
        var size = Layout(available.Width);
        return size;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Layout(finalSize.Width);
        var shown = new HashSet<int>();
        foreach (var (index, rect) in _placed) { Children[index].Arrange(rect); shown.Add(index); }
        for (int i = 0; i < Children.Count; i++)
            if (!shown.Contains(i)) Children[i].Arrange(new Rect(0, 0, 0, 0)); // separator at a line break
        return finalSize;
    }

    /// <summary>Works out where every part and separator goes for this width.</summary>
    private Size Layout(double width)
    {
        _placed.Clear();
        double x = 0, y = 0, lineHeight = 0, widest = 0;
        for (int i = 0; i < Children.Count; i += 2)
        {
            var part = Children[i].DesiredSize;
            if (i > 0)
            {
                var sep = Children[i - 1].DesiredSize;
                if (x + sep.Width + part.Width <= width || double.IsInfinity(width))
                {
                    _placed.Add((i - 1, new Rect(x, y, sep.Width, sep.Height)));
                    x += sep.Width;
                }
                else
                {
                    y += lineHeight + LineSpacing;
                    x = 0;
                    lineHeight = 0;
                }
            }
            // A part wider than the line gets the whole line (its TextBlock wraps inside it)
            double w = Math.Min(part.Width, double.IsInfinity(width) ? part.Width : Math.Max(width - x, 0));
            _placed.Add((i, new Rect(x, y, w, part.Height)));
            x += w;
            lineHeight = Math.Max(lineHeight, part.Height);
            widest = Math.Max(widest, x);
        }
        return new Size(double.IsInfinity(width) ? widest : Math.Min(widest, width), y + lineHeight);
    }
}
