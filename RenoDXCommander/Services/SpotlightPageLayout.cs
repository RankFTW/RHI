using System.Globalization;

namespace RenoDXCommander.Services;

/// <summary>Where a section is dropped, next to another section (the anchor).</summary>
public enum SpotlightDrop
{
    /// <summary>Above / below the anchor, as wide as it is.</summary>
    Above, Below,
    /// <summary>The anchor's left / right part: only that section makes room.</summary>
    Left, Right,
    /// <summary>A new column from top to bottom, at the anchor's left / right edge: everything makes room.</summary>
    ColumnLeft, ColumnRight,
    /// <summary>In free space beside the anchor: nothing makes room.</summary>
    Free,
}

/// <summary>
/// What goes where on Spotlight's game page. Every section (the banner, What's installed, Tune this game, the cards)
/// has a left edge and a width of its own, in steps of 1/96 of the page, and sits as high as the sections before it
/// in the list allow (SpotlightBlockMath.Stack). So a section only pushes down what it's really above, and any of
/// them can be anywhere. A hidden one keeps its place; the ones beside it use the space meanwhile.
/// Saved as "blocks=Hero:28+68;Achievements:0+28;…|height=Achievements:420|hidden=Tune" (left edge + width, 0 wide =
/// no place yet). Drawn by DetailLayoutHost.PageLayout.cs, edited in LayoutEditor.
/// </summary>
public sealed class SpotlightPageLayout
{
    public const string Hero = "Hero", Games = "Games", Installed = "Installed", Tune = "Tune";
    public const string TimeToBeat = "TimeToBeat", Screenshots = "Screenshots", Achievements = "Achievements";
    public const string Activity = "PlayActivity", News = "GameNews", Notes = "GameNotes", Changes = "RecentChanges", About = "AboutGame", Console = "Console", Clips = "Clips";
    /// <summary>Every section. A new one is added here, and gets a place by itself in saved layouts.</summary>
    public static readonly string[] Keys = { Hero, Games, Installed, Tune, TimeToBeat, Activity, Screenshots, Clips, News, Notes, Changes, About, Achievements, Console };
    private static readonly string[] DefaultPage = { Hero, Games, Installed, Tune };
    /// <summary>The sections whose content scrolls, so they can have a height of their own.</summary>
    public static readonly string[] Scrolling = { Games, Activity, Screenshots, Clips, News, Notes, Changes, About, Achievements, Console };
    /// <summary>Those that can be very long: without a height of their own they use the space that's left. The first ones come first.</summary>
    public static readonly string[] Long = { Games, Achievements, Console, Clips, News, Changes, Notes };
    public const double MinHeight = 140, MaxHeight = 1600;
    /// <summary>The page's own width when it's set by dragging (its padding included).</summary>
    public const double MinPageWidth = 700, MaxPageWidth = 5000;
    /// <summary>The page's width in steps, and a card's unless the user changes it.</summary>
    public const int Units = 96, CardUnits = 28;

    public sealed class Block
    {
        public required string Key { get; init; }
        /// <summary>Its left edge, in steps.</summary>
        public int X { get; set; }
        /// <summary>Its width, in steps. 0 = hidden, and its place is gone: it gets a new one when it's shown.</summary>
        public int W { get; set; }
        public int End => X + W;
        public bool Crosses(Block other) => X < other.End && other.X < End;
        public Block Copy() => new() { Key = Key, X = X, W = W };
    }

    /// <summary>Every section once. Where two are above each other, the first is the upper one.</summary>
    public List<Block> Blocks { get; private set; } = new();
    public Dictionary<string, double> Heights { get; } = new(StringComparer.Ordinal);
    /// <summary>Tile sections turned off (cards: the setting SpotlightCards). Never the banner: it has the Launch button.</summary>
    public HashSet<string> Hidden { get; } = new(StringComparer.Ordinal);

    public static bool IsCard(string key) => !DefaultPage.Contains(key);
    public Block Find(string key) => Blocks.First(b => b.Key == key);

    public static SpotlightPageLayout Default() => Parse(null);

    // ── Saved text ────────────────────────────────────────────────────────────

    private static string? Known(string text) => Keys.FirstOrDefault(k => k.Equals(text.Trim(), StringComparison.OrdinalIgnoreCase));

    private static (string Name, string Value) Pair(string text)
    {
        int at = text.LastIndexOf(':');
        return at < 0 ? (text, "") : (text[..at], text[(at + 1)..]);
    }

    private static double? Number(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : null;

    private static IEnumerable<(string Name, string Value)> Parts(string? saved)
    {
        foreach (var part in (saved ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (part.IndexOf('=') is > 0 and var eq) yield return (part[..eq].Trim().ToLowerInvariant(), part[(eq + 1)..]);
    }

    /// <summary>Reads a saved layout. Unknown or repeated sections are left out and missing ones get a place, so any text gives a usable page.</summary>
    public static SpotlightPageLayout Parse(string? saved)
    {
        var layout = new SpotlightPageLayout();
        foreach (var (name, value) in Parts(saved))
        {
            if (name == "blocks")
                foreach (var one in value.Split(';'))
                {
                    var (text, place) = Pair(one);
                    if (Known(text) is not { } key || layout.Blocks.Any(b => b.Key == key)) continue;
                    if (place.Split('+') is not [var xs, var ws] || !int.TryParse(xs, out int x) || !int.TryParse(ws, out int w)) continue;
                    x = Math.Clamp(x, 0, Units - 1);
                    w = Math.Clamp(w, 0, Units - x);
                    if (w > 0 || key != Hero) layout.Blocks.Add(new Block { Key = key, X = x, W = w });
                }
            else layout.ReadExtras(name, value);
        }
        layout.AddMissing();
        return layout;
    }

    private void ReadExtras(string name, string value)
    {
        foreach (var one in value.Split(','))
            if (name == "height")
            {
                var (text, number) = Pair(one);
                if (Known(text) is { } key && Scrolling.Contains(key) && Number(number) is { } height) Heights[key] = Math.Clamp(height, MinHeight, MaxHeight);
            }
            else if (name == "hidden" && Known(one) is { } key && key != Hero && key != Games && !IsCard(key)) Hidden.Add(key);
    }

    /// <summary>Sections without a place: nothing saved = the default page, else one that's newer than the saved layout.</summary>
    private void AddMissing()
    {
        bool none = Blocks.Count == 0;
        foreach (var key in Keys.Where(k => Blocks.All(b => b.Key != k)).ToList())
            if (none && key == Games) Blocks.Add(new Block { Key = key }); // placed only when Games list is on the page
            else if (none) Blocks.Add(new Block { Key = key, X = IsCard(key) ? Units - CardUnits : 0, W = IsCard(key) ? CardUnits : Units - CardUnits });
            else if (key == Hero) Blocks.Insert(0, new Block { Key = key, X = 0, W = Units });
            else Blocks.Add(new Block { Key = key }); // Show gives it a place
    }

    public override string ToString()
    {
        var parts = new List<string> { "blocks=" + string.Join(";", Blocks.Where(b => b.Key != Games || b.W > 0).Select(b => $"{b.Key}:{b.X}+{b.W}")) };
        if (Heights.Count > 0) parts.Add("height=" + string.Join(",", Heights.OrderBy(h => h.Key, StringComparer.Ordinal).Select(h => h.Key + ":" + h.Value.ToString("0.#", CultureInfo.InvariantCulture))));
        if (Hidden.Count > 0) parts.Add("hidden=" + string.Join(",", Hidden.OrderBy(k => k, StringComparer.Ordinal)));
        return string.Join("|", parts);
    }

    public SpotlightPageLayout Clone() => Parse(ToString());

    private void TakeFrom(SpotlightPageLayout other)
    {
        Blocks = other.Blocks;
        Hidden.Clear();
        Hidden.UnionWith(other.Hidden);
    }

    // ── Layouts from 2.9.6.10 Beta 4 ──────────────────────────────────────────

    /// <summary>Saved by Beta 4: rows of columns on the page ("page="), and columns beside it ("side=").</summary>
    public static bool IsOld(string? saved) => Parts(saved).Any(p => p.Name is "page" or "side");

    /// <summary>The same arrangement from Beta 4's text, with its width of the page and of the columns beside it (0 = automatic).</summary>
    public static SpotlightPageLayout FromOld(string? saved, double pageWidth, double sideWidth, bool sideLeft)
    {
        var layout = new SpotlightPageLayout();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        List<(List<string> Keys, double Share)> Columns(string text, char between, char inside) => text.Split(between).Select(one =>
        {
            var (names, share) = Pair(one);
            return (names.Split(inside).Select(Known).OfType<string>().Where(seen.Add).ToList(), Math.Clamp(Number(share) ?? 100, 5, 1000));
        }).Where(c => c.Item1.Count > 0).ToList();

        var rows = new List<List<(List<string> Keys, double Share)>>();
        var side = new List<(List<string> Keys, double Share)>();
        foreach (var (name, value) in Parts(saved))
            if (name == "page") rows.AddRange(value.Split(';').Select(r => Columns(r, ',', '+')).Where(r => r.Count > 0));
            else if (name == "side") side = Columns(value, ';', ',');
            else layout.ReadExtras(name, value);
        if (!seen.Contains(Hero)) rows.Insert(0, new() { (new() { Hero }, 100) });
        foreach (var key in DefaultPage.Where(k => k != Hero && !seen.Contains(k))) rows.Add(new() { (new() { key }, 100) });
        var left = Keys.Where(k => IsCard(k) && !seen.Contains(k)).ToList();
        if (side.Count > 0) side[^1].Keys.AddRange(left);
        else if (left.Count > 0) side.Add((left, 100));

        int beside = side.Count == 0 ? 0 : Math.Clamp(
            (int)Math.Round(sideWidth > 0 ? Units * sideWidth / (sideWidth + (pageWidth > 0 ? pageWidth : 1600)) : CardUnits + 10 * (side.Count - 1)),
            Math.Min(60, 14 * side.Count), 64);
        int pageLeft = sideLeft ? beside : 0;
        foreach (var row in rows) Place(row, pageLeft, Units - beside);
        if (beside > 0) Place(side, sideLeft ? 0 : Units - beside, beside);
        layout.AddMissing();
        return layout;

        void Place(List<(List<string> Keys, double Share)> columns, int x, int width)
        {
            double all = columns.Sum(c => c.Share), before = 0;
            foreach (var (keys, share) in columns)
            {
                int from = (int)Math.Round(width * before / all), to = (int)Math.Round(width * (before + share) / all);
                before += share;
                foreach (var key in keys) layout.Blocks.Add(new Block { Key = key, X = x + from, W = Math.Max(1, to - from) });
            }
        }
    }

    // ── What's on show ────────────────────────────────────────────────────────

    /// <summary>
    /// The shown sections with their places now: next to a hidden one they use its space. <paramref name="least"/> =
    /// the fewest steps a section is usable at; what doesn't fit beside each other goes under each other, and
    /// <c>Narrow</c> is true.
    /// </summary>
    public (List<Block> Blocks, bool Narrow) Shown(Func<string, bool> shown, Func<string, int>? least = null)
    {
        var list = ShownBlocks(shown, null);
        return least == null ? (list, false) : (list, Narrow(list, least));
    }

    /// <summary><paramref name="gone"/> gets the hidden sections whose space is used by the ones beside them.</summary>
    private List<Block> ShownBlocks(Func<string, bool> shown, List<string>? gone)
    {
        var list = Blocks.Select(b => b.Copy()).ToList();
        foreach (var hidden in list.Where(b => !shown(b.Key) && b.W > 0).ToList())
        {
            var with = list.Where(b => b == hidden || (b.W > 0 && shown(b.Key))).ToList();
            if (GiveAway(with, hidden).Count > 0) gone?.Add(hidden.Key);
        }
        list.RemoveAll(b => b.W <= 0 || !shown(b.Key));
        return list;
    }

    /// <summary>
    /// <paramref name="leaving"/> goes: the sections beside it get its space, when they're all that's there (nothing above or below it
    /// in its own column moves up into it instead). Returns what they were before.
    /// </summary>
    private static List<(Block Block, int X, int W)> GiveAway(List<Block> order, Block leaving)
    {
        int at = order.IndexOf(leaving);
        int from = order.FindLastIndex(Math.Max(0, at - 1), b => b != leaving && b.Crosses(leaving)), to = order.FindIndex(at + 1, b => b.Crosses(leaving));
        if (at == 0) from = -1;
        if (to < 0) to = order.Count;
        foreach (bool left in new[] { true, false })
        {
            var beside = order.Skip(from + 1).Take(to - from - 1).Where(b => b != leaving && (left ? b.End == leaving.X : b.X == leaving.End)).ToList();
            if (beside.Count == 0) continue;
            if (from >= 0 && beside.Any(b => !b.Crosses(order[from]))) continue;
            if (to < order.Count && beside.Any(b => !b.Crosses(order[to]))) continue;
            var before = beside.Select(b => (b, b.X, b.W)).ToList();
            foreach (var b in beside)
            {
                if (!left) b.X = leaving.X;
                b.W += leaving.W;
            }
            return before;
        }
        return new();
    }

    /// <summary>The page is too narrow for this: columns get their least width, else the last one goes under the others, else everything does.</summary>
    private static bool Narrow(List<Block> list, Func<string, int> least)
    {
        bool changed = false, evened = false;
        var after = new List<Block>(); // the columns that went under the rest
        // One step too narrow is only rounding
        bool Fits() => list.All(b => b.W >= Math.Min(Units, least(b.Key)) - 1);
        while (!Fits())
        {
            changed = true;
            var edges = Edges(list);
            if (edges.Count > 2 && !evened)
            {
                evened = true;
                var regions = edges.Zip(edges.Skip(1)).Select(e => ((double)(e.Second - e.First),
                    list.Where(b => b.X >= e.First && b.End <= e.Second).Select(b => Math.Ceiling(least(b.Key) * (double)(e.Second - e.First) / b.W)).DefaultIfEmpty(0).Max())).ToList();
                if (SpotlightBlockMath.ColumnWidths(Units, 0, regions) is { } widths)
                {
                    var to = new List<double> { 0 };
                    foreach (var w in widths) to.Add(to[^1] + w);
                    foreach (var b in list) (b.X, b.W) = Scaled(b, x => Between(x, edges, to));
                    continue;
                }
            }
            if (edges.Count > 2)
            {
                // The last column, or the first when the banner is in the last: that one stays on top
                bool heroLast = list.Any(b => b.Key == Hero && b.X >= edges[^2]);
                int cut = heroLast ? edges[1] : edges[^2];
                var under = list.Where(b => heroLast ? b.End <= cut : b.X >= cut).ToList();
                if (under.Count > 0 && under.Count < list.Count)
                {
                    foreach (var b in list)
                        (b.X, b.W) = Scaled(b, b.X >= cut ? x => (x - cut) * (double)Units / (Units - cut) : x => x * (double)Units / cut);
                    list.RemoveAll(under.Contains);
                    Narrow(under, least);
                    after.AddRange(under);
                    evened = false;
                    continue;
                }
            }
            foreach (var b in list) (b.X, b.W) = (0, Units);
            break; // each in the order it's in
        }
        list.AddRange(after);
        return changed;
    }

    private static (int X, int W) Scaled(Block b, Func<int, double> to)
    {
        int x = Math.Clamp((int)Math.Round(to(b.X)), 0, Units - 1), end = Math.Clamp((int)Math.Round(to(b.End)), x + 1, Units);
        return (x, end - x);
    }

    private static double Between(int x, List<int> from, List<double> to)
    {
        int i = Math.Clamp(from.FindLastIndex(e => e <= x), 0, from.Count - 2);
        return to[i] + (x - from[i]) * (to[i + 1] - to[i]) / (from[i + 1] - from[i]);
    }

    /// <summary>The lines from the page's top to its bottom that no section crosses, its own two edges included.</summary>
    public static List<int> Edges(IReadOnlyCollection<Block> list)
    {
        var edges = new List<int> { 0 };
        edges.AddRange(list.SelectMany(b => new[] { b.X, b.End }).Where(x => x is > 0 and < Units && !list.Any(b => b.X < x && x < b.End)).Distinct().Order());
        edges.Add(Units);
        return edges;
    }

    // ── Changes ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Before a change: the list follows the page from top to bottom (<paramref name="top"/> = where a shown section is), and the places
    /// are the ones on show. Nothing moves on screen.
    /// </summary>
    public void Settle(Func<string, double?> top, Func<string, bool> shown)
    {
        var gone = new List<string>();
        var now = ShownBlocks(shown, gone).ToDictionary(b => b.Key);
        var old = Blocks.Select(b => b.Copy()).ToList();
        var used = old.Where(b => gone.Contains(b.Key)).ToList();
        foreach (var b in Blocks)
            if (now.TryGetValue(b.Key, out var at)) (b.X, b.W) = (at.X, at.W);
            // A hidden one in line with a shown one stays in line with it; where the space is used now, it has no place any more
            else if (b.W > 0 && old.FirstOrDefault(o => o.X == b.X && o.W == b.W && now.ContainsKey(o.Key)) is { } same) (b.X, b.W) = (now[same.Key].X, now[same.Key].W);
            else if (used.Any(b.Crosses)) (b.X, b.W) = (0, 0);
        // Hidden ones stay behind the section they came after
        double last = double.MinValue;
        Blocks = Blocks.Select((b, i) => (Block: b, Top: last = shown(b.Key) && top(b.Key) is { } y ? y : last, i))
            .OrderBy(x => x.Top).ThenBy(x => x.i).Select(x => x.Block).ToList();
    }

    /// <summary>Gives a section a place when it has none: under the last shown card, else in a new column on the right.</summary>
    public void Show(string key, Func<string, bool> shown)
    {
        var block = Find(key);
        if (block.W > 0) return;
        var now = ShownBlocks(shown, null);
        Blocks.Remove(block);
        var under = IsCard(key) ? now.LastOrDefault(b => b.Key != key && IsCard(b.Key) && b.W <= Units / 2) : now.FirstOrDefault(b => b.Key == Hero);
        if (under != null)
        {
            (block.X, block.W) = (under.X, under.W);
            Blocks.Insert(Blocks.FindIndex(b => b.Key == under.Key) + 1, block);
            return;
        }
        // The sections on show make room; a hidden one that had some loses its place
        foreach (var b in Blocks)
            (b.X, b.W) = now.FirstOrDefault(n => n.Key == b.Key) is { } at ? (at.X, at.W) : (0, 0);
        MakeColumn(Units, CardUnits);
        (block.X, block.W) = (Units - CardUnits, CardUnits);
        Blocks.Insert(0, block);
    }

    /// <summary>Everything gets narrower, so there's a free column of <paramref name="width"/> at <paramref name="at"/>.</summary>
    private void MakeColumn(int at, int width)
    {
        double To(int x) => x * (double)(Units - width) / Units;
        int room = (int)Math.Round(To(at));
        foreach (var b in Blocks.Where(b => b.W > 0))
        {
            bool right = b.X >= at;
            int x = (int)Math.Round(To(b.X)), end = Math.Max(x + 1, (int)Math.Round(To(b.End)));
            (b.X, b.W) = (right ? x + width : x, end - x);
        }
        ColumnAt = room;
    }
    private int ColumnAt { get; set; }

    /// <summary>
    /// Moves a section (call <see cref="Settle"/> first). <paramref name="least"/> = the fewest steps a section is usable at.
    /// False, with nothing changed, when it's there already or there's no room.
    /// </summary>
    public bool Move(string key, SpotlightDrop drop, string anchor, Func<string, bool> shown, Func<string, int> least, int x = 0, int w = 0)
    {
        if (key == anchor || !Keys.Contains(key) || !Keys.Contains(anchor)) return false;
        var to = Clone();
        var block = to.Find(key);
        int width = block.W > 0 ? block.W : CardUnits;
        // Its space goes to the sections beside it, unless it's only going to other free space
        var onShow = to.Blocks.Where(b => b == block || (b.W > 0 && shown(b.Key))).ToList();
        bool column = drop is SpotlightDrop.ColumnLeft or SpotlightDrop.ColumnRight;
        // A column that only changes places: everything else keeps its width
        bool swap = column && block.W > 0 && onShow.All(b => b == block || !b.Crosses(block));
        var (oldX, oldW) = (block.X, block.W);
        var same = to.Blocks.Where(b => b != block && b.X == oldX && b.W == oldW).ToList();
        if (swap)
        {
            foreach (var b in to.Blocks.Where(b => b != block && b.W > 0))
                if (b.Crosses(block)) (b.X, b.W) = (0, 0); // hidden: along with this one (below), or a new place later
                else if (b.X >= block.End) b.X -= block.W;
        }
        else if (drop != SpotlightDrop.Free && block.W > 0) to.Follow(GiveAway(onShow, block), shown);
        to.Blocks.Remove(block);
        onShow.Remove(block);
        var next = to.Find(anchor);
        if (next.W <= 0) return false;

        switch (drop)
        {
            case SpotlightDrop.Above or SpotlightDrop.Below:
                (block.X, block.W) = (next.X, next.W);
                break;
            case SpotlightDrop.Left or SpotlightDrop.Right:
                int part = (int)Math.Round(next.W * (key == Hero ? 0.65 : anchor == Hero ? 0.35 : 0.5));
                int most = next.W - least(anchor);
                if (most < least(key)) return false;
                part = Math.Clamp(part, least(key), most);
                var before = new List<(Block, int, int)> { (next, next.X, next.W) };
                block.W = part;
                next.W -= part;
                if (drop == SpotlightDrop.Left) (block.X, next.X) = (next.X, next.X + part);
                else block.X = next.End;
                to.Follow(before, shown);
                break;
            case SpotlightDrop.ColumnLeft or SpotlightDrop.ColumnRight:
                int at = drop == SpotlightDrop.ColumnLeft ? next.X : next.End;
                if (!Edges(onShow).Contains(at)) return false;
                if (swap)
                {
                    foreach (var b in to.Blocks.Where(b => b.W > 0 && b.X >= at)) b.X += oldW;
                    (block.X, block.W) = (at, oldW);
                    foreach (var b in same) (b.X, b.W) = (block.X, block.W);
                    break;
                }
                // As wide as it was, within reason, and as far as the others keep the width they need
                int room = Units - onShow.Max(b => (int)Math.Ceiling(Math.Min(b.W, least(b.Key)) * (double)Units / b.W));
                if (room < least(key)) return false;
                block.W = Math.Clamp(Math.Min(width, key == Hero ? Units * 5 / 8 : Units / 3), least(key), room);
                to.MakeColumn(at, block.W);
                block.X = to.ColumnAt;
                break;
            default:
                if (w <= 0 || x < 0 || x + w > Units) return false;
                (block.X, block.W) = (x, w);
                break;
        }
        to.Blocks.Insert(column ? 0 : to.Blocks.IndexOf(next) + (drop is SpotlightDrop.Above or SpotlightDrop.Left ? 0 : 1), block);
        // What was too narrow already may stay so
        if (block.W < least(key) - 1 || onShow.Any(b => b.W < least(b.Key) - 1 && b.W < Find(b.Key).W)) return false;
        if (to.SamePlaces(this, shown)) return false;
        TakeFrom(to);
        return true;
    }

    /// <summary>Hidden sections with the same place as one that changed stay in line with it.</summary>
    private void Follow(List<(Block Block, int X, int W)> before, Func<string, bool> shown)
    {
        foreach (var hidden in Blocks.Where(b => !shown(b.Key) && b.W > 0))
            foreach (var (block, x, w) in before)
                if (hidden.X == x && hidden.W == w && hidden != block) { (hidden.X, hidden.W) = (block.X, block.W); break; }
    }

    /// <summary>The shown sections have the same places, and the same ones above each other.</summary>
    private bool SamePlaces(SpotlightPageLayout other, Func<string, bool> shown)
    {
        var a = Blocks.Where(b => shown(b.Key) && b.W > 0).ToList();
        var b2 = other.Blocks.Where(b => shown(b.Key) && b.W > 0).ToList();
        if (a.Count != b2.Count || a.Any(b => b2.First(o => o.Key == b.Key) is var o && (o.X != b.X || o.W != b.W))) return false;
        for (int i = 0; i < a.Count; i++)
            for (int j = i + 1; j < a.Count; j++)
                if (a[i].Crosses(a[j]) && b2.FindIndex(b => b.Key == a[i].Key) > b2.FindIndex(b => b.Key == a[j].Key)) return false;
        return true;
    }

    /// <summary>Two sections are beside each other, by more than the odd few pixels.</summary>
    public static bool Level((double Top, double Bottom) a, (double Top, double Bottom) b) =>
        Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top) > 40;

    /// <summary>
    /// Drags the left or right edge of a section to <paramref name="to"/> (call <see cref="Settle"/> first). With nothing beside that edge
    /// only this section changes, so it can go into free space, also under or over another column. Else what touches that edge
    /// beside it goes along, so nothing ends up on top of each other: the whole line when that goes from the page's top to its
    /// bottom (<paramref name="part"/>: not the whole line, only as far as sections are level with each other).
    /// <paramref name="place"/> = where a shown section is now (top and bottom). False when it can't move.
    /// </summary>
    public bool MoveEdge(string key, bool left, int to, Func<string, (double Top, double Bottom)?> place, Func<string, bool> shown, Func<string, int> least, bool part = false)
    {
        var all = Blocks.Where(b => b.W > 0 && shown(b.Key) && place(b.Key) != null).ToList();
        if (all.FirstOrDefault(b => b.Key == key) is not { } start) return false;
        int edge = left ? start.X : start.End;
        bool Beside(Block a, Block b) => place(a.Key)!.Value is var p && place(b.Key)!.Value is var q && p.Top < q.Bottom - 1 && q.Top < p.Bottom - 1;
        var ends = new HashSet<Block>();   // their right edge moves
        var starts = new HashSet<Block>(); // their left edge moves
        (left ? starts : ends).Add(start);
        bool free = !all.Any(b => (left ? b.End : b.X) == edge && Level(place(start.Key)!.Value, place(b.Key)!.Value));
        if (!free && !part && edge is > 0 and < Units && Edges(all).Contains(edge))
        {
            ends.UnionWith(all.Where(b => b.End == edge));
            starts.UnionWith(all.Where(b => b.X == edge));
        }
        for (bool more = !free; more;)
        {
            more = false;
            foreach (var b in all)
            {
                if (b.X == edge && ends.Any(e => Beside(e, b))) more |= starts.Add(b);
                if (b.End == edge && starts.Any(s => Beside(s, b))) more |= ends.Add(b);
            }
        }
        // On its own it may reach over something it's hardly level with: it then goes under or over that
        bool InTheWay(Block o, Block b) => free ? Level(place(o.Key)!.Value, place(b.Key)!.Value) : Beside(o, b);
        int from = 0, most = Units;
        foreach (var b in ends)
        {
            from = Math.Max(from, b.X + Math.Min(b.W, least(b.Key)));
            foreach (var o in all.Where(o => !starts.Contains(o) && o.X >= edge && InTheWay(o, b))) most = Math.Min(most, o.X);
        }
        foreach (var b in starts)
        {
            most = Math.Min(most, b.End - Math.Min(b.W, least(b.Key)));
            foreach (var o in all.Where(o => !ends.Contains(o) && o.End <= edge && InTheWay(o, b))) from = Math.Max(from, o.End);
        }
        if (from > most) return false;
        to = Math.Clamp(to, from, most);
        if (to == edge) return false;
        var before = ends.Concat(starts).Select(b => (b, b.X, b.W)).ToList();
        foreach (var b in ends) b.W = to - b.X;
        foreach (var b in starts) (b.X, b.W) = (to, b.End - to);
        Follow(before, shown);
        return true;
    }
}
