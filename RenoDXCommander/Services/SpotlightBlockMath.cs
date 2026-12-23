using Windows.Foundation;

namespace RenoDXCommander.Services;

/// <summary>The sums behind Spotlight's movable sections: column widths, and what a dragged section lands on.</summary>
public static class SpotlightBlockMath
{
    /// <summary>A shown section with its place on screen, and in the layout's steps.</summary>
    public sealed record Block(string Key, Rect Bounds, int X, int W)
    {
        public int End => X + W;
    }
    /// <summary>A place to drop a section, and the line or area that shows it. <c>X</c> and <c>W</c>: free space, in steps.</summary>
    public sealed record Target(SpotlightDrop Drop, string Anchor, Rect Line, int X = 0, int W = 0);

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

    // ── Heights ───────────────────────────────────────────────────────────────

    /// <summary>
    /// A section to stack. <c>Height</c> = set, or its content's. <c>Most</c> above it = a long list that can grow to that.
    /// <c>Grows</c> = which of those goes first (0 = it doesn't). <c>Stretch</c> = reaches down to the section below it.
    /// </summary>
    public readonly record struct Stacked(int X, int W, double Height, double Most = 0, int Grows = 0, bool Stretch = false)
    {
        public bool Crosses(Stacked other) => X < other.X + other.W && other.X < X + W;
    }

    /// <summary>
    /// Where each section goes, top to bottom: right under the ones before it that are above it. Long lists then use the
    /// height that's left down to <paramref name="viewport"/> (or the page's end), without pushing down anything but their own column.
    /// </summary>
    public static (double Top, double Height)[] Stack(IReadOnlyList<Stacked> items, double gap, double viewport)
    {
        int n = items.Count;
        var top = new double[n];
        var height = items.Select(i => i.Height).ToArray();
        double Bottom(int i) => top[i] + height[i];
        void Place()
        {
            for (int i = 0; i < n; i++)
            {
                top[i] = 0;
                for (int j = 0; j < i; j++)
                    if (items[i].Crosses(items[j])) top[i] = Math.Max(top[i], Bottom(j) + gap);
            }
        }
        Place();
        double end = n == 0 ? 0 : Math.Max(viewport, Enumerable.Range(0, n).Max(Bottom));

        foreach (int i in Enumerable.Range(0, n).Where(i => items[i].Grows > 0).OrderBy(i => items[i].Grows))
        {
            // Everything under it, all the way down: when that's only its own column, that moves down with it
            var under = new List<int>();
            for (int j = i + 1; j < n; j++)
                if (items[i].Crosses(items[j]) || under.Any(u => items[u].Crosses(items[j]))) under.Add(j);
            double room = under.Count == 0 ? end - Bottom(i)
                : under.All(j => items[j].X >= items[i].X && items[j].X + items[j].W <= items[i].X + items[i].W) ? end - under.Max(Bottom)
                : under.Where(j => items[i].Crosses(items[j])).Min(j => top[j]) - gap - Bottom(i);
            if (room <= 0) continue;
            height[i] = Math.Max(height[i], Math.Min(items[i].Most, height[i] + room));
            Place();
        }

        // Cards end where the next section starts, or level with the card beside them at the end of the page
        bool Last(int i) => !Enumerable.Range(i + 1, n - i - 1).Any(j => items[i].Crosses(items[j]));
        var level = new double[n];
        for (int i = 0; i < n; i++)
        {
            if (!items[i].Stretch) continue;
            var below = Enumerable.Range(i + 1, n - i - 1).Where(j => items[i].Crosses(items[j])).ToList();
            level[i] = below.Count > 0 ? below.Min(j => top[j]) - gap
                : Enumerable.Range(0, n).Where(j => items[j].Stretch && Last(j) && Math.Abs(top[j] - top[i]) < 1).Max(Bottom);
        }
        for (int i = 0; i < n; i++) height[i] = Math.Max(height[i], level[i] - top[i]);
        return top.Zip(height).ToArray();
    }

    /// <summary>
    /// The height for a section whose bottom edge is dragged to <paramref name="height"/>: within <paramref name="near"/> of it, the one
    /// where the section, or what's stacked right under it, ends level with another section or with what's visible at once.
    /// </summary>
    public static double SnapHeight(IReadOnlyList<Block> shown, string key, double height, double gap, double viewport, double near)
    {
        if (shown.FirstOrDefault(b => b.Key == key) is not { } own) return height;
        var moves = new List<Block> { own }; // and what goes down with it
        for (int i = 0; i < moves.Count; i++)
            moves.AddRange(shown.Where(b => !moves.Contains(b) && b.X < moves[i].End && moves[i].X < b.End && Math.Abs(b.Bounds.Top - moves[i].Bounds.Bottom - gap) < 1).ToList());
        double under = moves.Max(b => b.Bounds.Bottom) - own.Bounds.Bottom;
        var ends = shown.Where(b => !moves.Contains(b)).Select(b => b.Bounds.Bottom).ToList();
        double full = viewport - under - own.Bounds.Top; // first: level with something just past it would add a scroll bar
        if (full > 0 && Math.Abs(full - height) <= near) return full;
        var heights = ends.Select(y => y - under - own.Bounds.Top).Concat(ends.Select(y => y - own.Bounds.Top))
            .Where(h => h > 0 && Math.Abs(h - height) <= near).ToList();
        return heights.Count == 0 ? height : heights.MinBy(h => Math.Abs(h - height));
    }

    // ── Dropping ──────────────────────────────────────────────────────────────

    private const double LineSize = 4;
    private static Rect Across(Rect r, double y) => new(r.X, y - LineSize / 2, r.Width, LineSize);
    private static bool Beside(Rect a, Rect b) => a.Top < b.Bottom - 1 && b.Top < a.Bottom - 1;

    /// <summary>
    /// Every place <paramref name="dragged"/> can go. <paramref name="page"/> = the page on screen (its height down to the end of what's
    /// visible); <paramref name="can"/> says whether a place changes anything and leaves every section wide enough.
    /// </summary>
    public static List<Target> Targets(IReadOnlyList<Block> shown, string dragged, Rect page, double gap, bool narrow, Func<Target, bool> can)
    {
        var list = new List<Target>();
        var others = shown.Where(b => b.Key != dragged).ToList();
        if (others.Count == 0) return list;
        double step = (page.Width + gap) / SpotlightPageLayout.Units;
        double Left(int x) => page.X + x * step;
        void Add(Target t) { if (can(t)) list.Add(t); }

        foreach (var b in others)
        {
            Add(new(SpotlightDrop.Above, b.Key, Across(b.Bounds, b.Bounds.Top <= page.Top + 1 ? b.Bounds.Top + LineSize / 2 : b.Bounds.Top - gap / 2)));
            // Not when the next one starts there: that's its Above
            if (!others.Any(o => o.X == b.X && o.W == b.W && Math.Abs(o.Bounds.Top - b.Bounds.Bottom - gap) < 3))
                Add(new(SpotlightDrop.Below, b.Key, Across(b.Bounds, b.Bounds.Bottom + gap / 2)));
            if (narrow) continue; // everything is shown elsewhere than it's saved: only above and below mean something
            double part = b.Bounds.Width * (dragged == SpotlightPageLayout.Hero ? 0.65 : b.Key == SpotlightPageLayout.Hero ? 0.35 : 0.5);
            Add(new(SpotlightDrop.Left, b.Key, new Rect(b.Bounds.X, b.Bounds.Y, part, b.Bounds.Height)));
            Add(new(SpotlightDrop.Right, b.Key, new Rect(b.Bounds.Right - part, b.Bounds.Y, part, b.Bounds.Height)));
            // Free space beside it, up to the next section at that height
            int right = others.Where(o => o.X >= b.End && Beside(o.Bounds, b.Bounds)).Select(o => o.X).DefaultIfEmpty(SpotlightPageLayout.Units).Min();
            int left = others.Where(o => o.End <= b.X && Beside(o.Bounds, b.Bounds)).Select(o => o.End).DefaultIfEmpty(0).Max();
            foreach (var (x, w) in new[] { (left, b.X - left), (b.End, right - b.End) })
            {
                var line = new Rect(Left(x), b.Bounds.Y, Math.Max(0, w * step - gap), b.Bounds.Height);
                if (w > 0 && !list.Any(t => t.Drop == SpotlightDrop.Free && t.X == x && t.W == w && Beside(t.Line, line)))
                    Add(new(SpotlightDrop.Free, b.Key, line, x, w));
            }
        }
        if (narrow) return list;
        foreach (int edge in SpotlightPageLayout.Edges(others.Select(b => new SpotlightPageLayout.Block { Key = b.Key, X = b.X, W = b.W }).ToList()))
        {
            double x = Math.Clamp(Left(edge) - gap / 2, page.X - gap / 2, page.Right + gap / 2);
            var line = new Rect(x - LineSize, page.Y, LineSize * 2, page.Height);
            if (others.FirstOrDefault(b => b.X == edge) is { } after) Add(new(SpotlightDrop.ColumnLeft, after.Key, line));
            else if (others.FirstOrDefault(b => b.End == edge) is { } before) Add(new(SpotlightDrop.ColumnRight, before.Key, line));
        }
        return list;
    }

    private static bool IsColumn(Target t) => t.Drop is SpotlightDrop.ColumnLeft or SpotlightDrop.ColumnRight;

    /// <summary>
    /// The place the pointer is asking for: at the very edge of a column (or past the page's edge) = a new column from top to bottom; further in, near a
    /// section's left or right edge = beside just that one; else above or below it; in free space = that space.
    /// </summary>
    public static Target? TargetAt(IReadOnlyList<Target> all, IReadOnlyList<Block> shown, string dragged, Point at, Rect page, double gap)
    {
        Target? Find(SpotlightDrop drop, string key) => all.FirstOrDefault(t => t.Drop == drop && t.Anchor == key);
        Target? Column(double x, double within) => all.Where(t => IsColumn(t) && Math.Abs(t.Line.X + t.Line.Width / 2 - x) <= within)
            .OrderBy(t => Math.Abs(t.Line.X + t.Line.Width / 2 - x)).FirstOrDefault();

        if (at.X < page.X || at.X > page.Right) return Column(at.X < page.X ? page.X : page.Right, gap);
        bool Over(Block b) => at.X >= b.Bounds.Left - gap / 2 && at.X <= b.Bounds.Right + gap / 2 && at.Y >= b.Bounds.Top - gap / 2 && at.Y <= b.Bounds.Bottom + gap / 2;
        var over = shown.FirstOrDefault(Over);
        if (over?.Key == dragged) return null;
        if (over != null)
        {
            var r = over.Bounds;
            bool left = at.X < r.X + r.Width / 2;
            double edge = left ? r.Left : r.Right, from = Math.Abs(at.X - edge);
            bool outside = at.X < r.Left || at.X > r.Right;
            if ((outside || from <= Math.Min(36, r.Width * 0.1)) && Column(left ? r.Left - gap / 2 : r.Right + gap / 2, gap) is { } column) return column;
            if ((outside || from <= Math.Min(180, r.Width * 0.27)) && Find(left ? SpotlightDrop.Left : SpotlightDrop.Right, over.Key) is { } beside) return beside;
            if (at.Y < r.Y + r.Height / 2) return Find(SpotlightDrop.Above, over.Key);
            return Find(SpotlightDrop.Below, over.Key) ?? shown.Where(b => b.X == over.X && b.W == over.W && b.Key != dragged && Math.Abs(b.Bounds.Top - r.Bottom - gap) < 3)
                .Select(b => Find(SpotlightDrop.Above, b.Key)).FirstOrDefault();
        }
        if (all.FirstOrDefault(t => t.Drop == SpotlightDrop.Free && at.X >= t.Line.Left && at.X <= t.Line.Right && at.Y >= t.Line.Top && at.Y <= t.Line.Bottom) is { } free) return free;
        // Empty space under a section: below it. Over it: the first one there
        var column2 = shown.Where(b => b.Key != dragged && at.X >= b.Bounds.Left - gap && at.X <= b.Bounds.Right + gap).ToList();
        if (column2.Where(b => b.Bounds.Bottom <= at.Y).MaxBy(b => b.Bounds.Bottom) is { } upper) return Find(SpotlightDrop.Below, upper.Key);
        if (column2.MinBy(b => b.Bounds.Top) is { } lower) return Find(SpotlightDrop.Above, lower.Key);
        // An empty column: the free space beside whatever is level with the pointer, or the nearest to it
        return all.Where(t => t.Drop == SpotlightDrop.Free && at.X >= t.Line.Left && at.X <= t.Line.Right)
            .MinBy(t => Distance(at.Y, t.Line.Top, t.Line.Bottom));
    }

    private static double Distance(double v, double from, double to) => v < from ? from - v : v > to ? v - to : 0;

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

    /// <summary>
    /// Steam Big Picture-style two-pass section jump for bespoke Spotlight layouts:
    /// pass 1 prefers sections that overlap on the perpendicular axis (clean aligned move);
    /// pass 2 falls back to any section ahead in that direction so staggered bespoke blocks never dead-end.
    /// </summary>
    public static int NextSection(IReadOnlyList<Rect> places, Rect from, int dx, int dy)
    {
        bool across = dx != 0;
        var aligned = new List<int>();
        for (int i = 0; i < places.Count; i++)
        {
            var r = places[i];
            bool overlaps = across
                ? r.Top < from.Bottom - 1 && from.Top < r.Bottom - 1
                : r.Left < from.Right - 1 && from.Left < r.Right - 1;
            if (overlaps) aligned.Add(i);
        }
        if (aligned.Count > 0)
        {
            int hit = Next(aligned.Select(i => places[i]).ToList(), from, dx, dy);
            if (hit >= 0) return aligned[hit];
        }
        // Fallback: any section ahead in the requested direction (handles staggered columns/rows)
        return Next(places, from, dx, dy);
    }

    /// <summary>
    /// Visual reading order (top-to-bottom bands, left-to-right within each band) for LB / RB section hopping.
    /// </summary>
    public static List<string> ReadingOrder(IReadOnlyList<Block> shown, double bandHeight = 120)
    {
        if (shown.Count == 0) return new List<string>();
        var ordered = shown.OrderBy(b => b.Bounds.Top).ThenBy(b => b.Bounds.Left).ToList();
        var bands = new List<List<Block>>();
        double bandTop = 0;
        foreach (var b in ordered)
        {
            if (bands.Count > 0 && b.Bounds.Top - bandTop <= bandHeight)
                bands[^1].Add(b);
            else
            {
                bands.Add(new List<Block> { b });
                bandTop = b.Bounds.Top;
            }
        }
        var result = new List<string>(shown.Count);
        foreach (var band in bands)
        {
            band.Sort((a, b) => a.Bounds.Left.CompareTo(b.Bounds.Left));
            foreach (var b in band) result.Add(b.Key);
        }
        return result;
    }
}
