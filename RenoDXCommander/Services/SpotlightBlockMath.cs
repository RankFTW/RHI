using Windows.Foundation;

namespace RenoDXCommander.Services;

/// <summary>The sums behind Spotlight's movable sections: column widths, and what a dragged section lands on.</summary>
public static class SpotlightBlockMath
{
    public sealed record Block(string Key, Rect Bounds);
    /// <summary>A shown row (<c>Scale</c> = the size it's drawn at): its columns' sections with their place on screen. <c>Side</c> = the column beside the page (one column, any number of sections).</summary>
    public sealed record Row(Rect Bounds, IReadOnlyList<IReadOnlyList<Block>> Columns, bool Side = false, double Scale = 1)
    {
        public IEnumerable<Block> Blocks => Columns.SelectMany(c => c);
    }
    /// <summary>A place to drop a section, and the line that shows it.</summary>
    public sealed record Target(SpotlightDrop Drop, string? Anchor, Rect Line);

    /// <summary>The narrowest a section is usable at.</summary>
    public static double MinColumnWidth(string key) => key == SpotlightPageLayout.Hero ? 520 : 280;

    /// <summary>
    /// The row's column widths: each its share, none narrower than its minimum (the others then share what's left).
    /// Null when they don't fit beside each other; they're then shown under each other.
    /// </summary>
    public static double[]? ColumnWidths(double width, double gap, IReadOnlyList<(double Share, double Min)> columns)
    {
        double room = width - gap * (columns.Count - 1);
        if (columns.Count == 1) return new[] { Math.Max(0, width) };
        if (columns.Sum(c => c.Min) > room + 0.5) return null;
        var widths = new double[columns.Count];
        var open = Enumerable.Range(0, columns.Count).ToList();
        while (true)
        {
            double shares = open.Sum(i => Math.Max(0.01, columns[i].Share));
            var narrow = open.Where(i => room * Math.Max(0.01, columns[i].Share) / shares < columns[i].Min).ToList();
            if (narrow.Count == 0 || narrow.Count == open.Count)
            {
                foreach (var i in open) widths[i] = narrow.Count == 0 ? room * Math.Max(0.01, columns[i].Share) / shares : columns[i].Min;
                return widths;
            }
            foreach (var i in narrow) { widths[i] = columns[i].Min; room -= widths[i]; open.Remove(i); }
        }
    }

    private const double LineSize = 4;
    private static Rect Across(double x, double width, double y) => new(x, y - LineSize / 2, Math.Max(0, width), LineSize);
    private static Rect Down(double x, double y, double height) => new(x - LineSize / 2, y, LineSize, Math.Max(0, height));

    /// <summary>Every place <paramref name="dragged"/> can go, with its line. Places that change nothing are left out.</summary>
    public static List<Target> Targets(IReadOnlyList<Row> rows, string dragged, double gap)
    {
        var list = new List<Target>();
        foreach (var row in rows)
        {
            if (row.Side)
            {
                if (dragged == SpotlightPageLayout.Hero) continue; // it needs the page's width
                if (row.Columns[0].Count > 0) StackTargets(list, row.Columns[0], dragged, gap);
                else list.Add(new(SpotlightDrop.Side, null, Down(row.Bounds.X + row.Bounds.Width / 2, row.Bounds.Y, row.Bounds.Height)));
                continue;
            }
            var anchor = row.Blocks.FirstOrDefault(b => b.Key != dragged);
            var page = rows.Where(r => !r.Side).ToList();
            int index = page.IndexOf(row);
            bool OnlyDragged(int i) => i >= 0 && i < page.Count && page[i].Blocks.All(b => b.Key == dragged);
            if (anchor != null)
            {
                if (!OnlyDragged(index - 1))
                    list.Add(new(SpotlightDrop.RowBefore, anchor.Key, Across(row.Bounds.X, row.Bounds.Width, row.Bounds.Top - gap / 2)));
                for (int c = 0; c < row.Columns.Count; c++)
                {
                    var column = row.Columns[c];
                    if (row.Columns.Count > 1) StackTargets(list, column, dragged, gap);
                    bool Alone(int i) => i >= 0 && i < row.Columns.Count && row.Columns[i].All(b => b.Key == dragged);
                    if (Alone(c)) continue;
                    var key = column.First(b => b.Key != dragged).Key;
                    // Room for one more: the dragged section's own column goes away when it was alone in it
                    int others = row.Columns.Count - Enumerable.Range(0, row.Columns.Count).Count(Alone);
                    if (others >= SpotlightPageLayout.MaxColumns) continue;
                    double needed = MinColumnWidth(dragged) + gap * others
                        + row.Columns.Where((_, i) => !Alone(i)).Sum(x => x.Where(b => b.Key != dragged).Max(b => MinColumnWidth(b.Key)));
                    if (needed * row.Scale > row.Bounds.Width + 0.5) continue;
                    double left = column.Min(b => b.Bounds.Left), right = column.Max(b => b.Bounds.Right);
                    if (c == 0)
                        list.Add(new(SpotlightDrop.ColumnBefore, key, Down(left - gap / 2, row.Bounds.Y, row.Bounds.Height)));
                    if (!Alone(c + 1))
                        list.Add(new(SpotlightDrop.ColumnAfter, key, Down(right + gap / 2, row.Bounds.Y, row.Bounds.Height)));
                }
            }
            if (index == page.Count - 1 && anchor != null)
                list.Add(new(SpotlightDrop.RowAfter, anchor.Key, Across(row.Bounds.X, row.Bounds.Width, row.Bounds.Bottom + gap / 2)));
        }
        return list;
    }

    private static void StackTargets(List<Target> list, IReadOnlyList<Block> column, string dragged, double gap)
    {
        for (int i = 0; i < column.Count; i++)
        {
            if (column[i].Key == dragged) continue;
            var b = column[i].Bounds;
            if (i == 0 || column[i - 1].Key != dragged)
                list.Add(new(SpotlightDrop.Above, column[i].Key, Across(b.X, b.Width, i == 0 ? b.Top + LineSize / 2 : b.Top - gap / 2)));
            if (i == column.Count - 1)
                list.Add(new(SpotlightDrop.Below, column[i].Key, Across(b.X, b.Width, b.Bottom + gap / 2)));
        }
    }

    /// <summary>
    /// The place the pointer is asking for: near the left or right edge of a section = beside it; in the gap
    /// between rows (or the top and bottom edges of a row with columns) = a row of its own; else above or below the section it's over.
    /// </summary>
    public static Target? TargetAt(IReadOnlyList<Row> rows, string dragged, Point at, double gap)
    {
        var all = Targets(rows, dragged, gap);
        Target? Find(SpotlightDrop drop, Func<string, bool> anchor) => all.FirstOrDefault(t => t.Drop == drop && t.Anchor is { } a && anchor(a));

        // In a narrow window the side column's sections are at the end of the page, so up and down counts too
        var side = rows.FirstOrDefault(r => r.Side && at.X >= r.Bounds.Left - gap / 2 && at.X <= r.Bounds.Right + gap / 2
            && at.Y >= r.Bounds.Top - gap / 2 && at.Y <= r.Bounds.Bottom + gap / 2);
        if (side != null)
        {
            if (side.Columns[0].Count == 0)
                return all.FirstOrDefault(t => t.Drop == SpotlightDrop.Side && t.Line.X >= side.Bounds.Left && t.Line.X <= side.Bounds.Right);
            var over = Nearest(side.Columns[0], at.Y);
            return InStack(side.Columns[0], over, at.Y);
        }
        var page = rows.Where(r => !r.Side).ToList();
        if (page.Count == 0) return null;
        var row = page.FirstOrDefault(r => at.Y < r.Bounds.Bottom + gap / 2) ?? page[^1];
        int index = page.IndexOf(row);

        Target? NewRow(bool below)
        {
            // The line between two rows is the lower row's RowBefore
            int i = below ? index + 1 : index;
            if (i >= page.Count) return Find(SpotlightDrop.RowAfter, a => page[^1].Blocks.Any(b => b.Key == a));
            return Find(SpotlightDrop.RowBefore, a => page[i].Blocks.Any(b => b.Key == a));
        }
        if (at.Y < row.Bounds.Top) return NewRow(below: false);
        if (at.Y > row.Bounds.Bottom) return NewRow(below: true);

        var column = row.Columns.OrderBy(c => Distance(at.X, c.Min(b => b.Bounds.Left), c.Max(b => b.Bounds.Right)))
            .ThenBy(c => Distance(at.Y, c.Min(b => b.Bounds.Top), c.Max(b => b.Bounds.Bottom))).First(); // columns shown under each other
        int col = row.Columns.ToList().IndexOf(column);
        double left = column.Min(b => b.Bounds.Left), right = column.Max(b => b.Bounds.Right);
        double edge = Math.Min((right - left) * 0.25, 220);
        Target? beside = null;
        if (at.X < left + edge)
            beside = Find(SpotlightDrop.ColumnBefore, a => column.Any(b => b.Key == a))
                ?? (col > 0 ? Find(SpotlightDrop.ColumnAfter, a => row.Columns[col - 1].Any(b => b.Key == a)) : null);
        else if (at.X > right - edge)
            beside = Find(SpotlightDrop.ColumnAfter, a => column.Any(b => b.Key == a));
        if (beside != null) return beside;

        bool lower = at.Y > row.Bounds.Y + row.Bounds.Height / 2;
        if (row.Columns.Count == 1) return NewRow(lower);
        double band = Math.Min(24, row.Bounds.Height * 0.12);
        if (at.Y < row.Bounds.Top + band) return NewRow(below: false);
        if (at.Y > row.Bounds.Bottom - band) return NewRow(below: true);
        return InStack(column, Nearest(column, at.Y), at.Y);

        Target? InStack(IReadOnlyList<Block> stack, int i, double y)
        {
            var b = stack[i];
            if (b.Key == dragged) return null;
            if (y < b.Bounds.Y + b.Bounds.Height / 2) return Find(SpotlightDrop.Above, a => a == b.Key);
            return i + 1 < stack.Count ? Find(SpotlightDrop.Above, a => a == stack[i + 1].Key) : Find(SpotlightDrop.Below, a => a == b.Key);
        }
    }

    private static double Distance(double v, double from, double to) => v < from ? from - v : v > to ? v - to : 0;

    private static int Nearest(IReadOnlyList<Block> stack, double y)
    {
        int best = 0;
        for (int i = 1; i < stack.Count; i++)
            if (Distance(y, stack[i].Bounds.Top, stack[i].Bounds.Bottom) < Distance(y, stack[best].Bounds.Top, stack[best].Bounds.Bottom)) best = i;
        return best;
    }

    /// <summary>
    /// Controller / arrow keys: the nearest of <paramref name="places"/> in a direction from <paramref name="from"/>
    /// (straight ahead counts more than off to the side), or -1.
    /// </summary>
    public static int Next(IReadOnlyList<Rect> places, Rect from, int dx, int dy)
    {
        static Point Middle(Rect r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);
        var start = Middle(from);
        int best = -1;
        double bestScore = double.MaxValue;
        for (int i = 0; i < places.Count; i++)
        {
            var p = Middle(places[i]);
            double ahead = dx != 0 ? (p.X - start.X) * dx : (p.Y - start.Y) * dy;
            if (ahead < 2) continue;
            // No sideways distance at all when the two overlap across
            double across = dx != 0
                ? Math.Max(0, Math.Max(places[i].Top - from.Bottom, from.Top - places[i].Bottom))
                : Math.Max(0, Math.Max(places[i].Left - from.Right, from.Left - places[i].Right));
            double drift = dx != 0 ? Math.Abs(p.Y - start.Y) : Math.Abs(p.X - start.X);
            double score = ahead + across * 4 + drift * 0.25;
            if (score < bestScore) { bestScore = score; best = i; }
        }
        return best;
    }
}
