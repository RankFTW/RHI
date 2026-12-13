using System.Globalization;

namespace RenoDXCommander.Services;

/// <summary>Where a section is dropped, next to another section (the anchor).</summary>
public enum SpotlightDrop
{
    /// <summary>A row of its own above / below the anchor's row.</summary>
    RowBefore, RowAfter,
    /// <summary>Beside the anchor: a new column in its row, left / right of the anchor's column.</summary>
    ColumnBefore, ColumnAfter,
    /// <summary>In the anchor's own column, above / below it.</summary>
    Above, Below,
    /// <summary>Beside the page, at the end of its last column there (the anchor isn't used).</summary>
    Side,
}

/// <summary>
/// What goes where on Spotlight's game page: rows of columns of sections (the banner, What's installed, Tune this
/// game, the cards), and the columns beside the page. Hidden sections keep their place, so they come back where
/// they were. Whether a card is shown is saved separately (SpotlightCards); this only hides the tile sections.
/// Saved as "page=Hero;Screenshots:60,TimeToBeat+Achievements:40;Installed;Tune|side=…|height=Achievements:420|hidden=Tune"
/// (rows ';', columns ',', sections in a column '+'; side: columns ';', sections ','). Drawn by DetailLayoutHost.PageLayout.cs, edited in LayoutEditor.
/// </summary>
public sealed class SpotlightPageLayout
{
    public const string Hero = "Hero", Installed = "Installed", Tune = "Tune";
    public const string TimeToBeat = "TimeToBeat", Screenshots = "Screenshots", Achievements = "Achievements";
    public const string Activity = "PlayActivity", News = "GameNews", Notes = "GameNotes", Changes = "RecentChanges", About = "AboutGame";
    /// <summary>Every section. A new one is added here, and is put at its default place in saved layouts.</summary>
    public static readonly string[] Keys = { Hero, Installed, Tune, TimeToBeat, Activity, Screenshots, News, Notes, Changes, About, Achievements };
    private static readonly string[] DefaultPage = { Hero, Installed, Tune };
    /// <summary>The sections whose content scrolls, so they can have a height of their own.</summary>
    public static readonly string[] Scrolling = { Activity, Screenshots, News, Notes, Changes, About, Achievements };
    /// <summary>Those that can be very long: without a height of their own they're only as tall as what's beside them.</summary>
    public static readonly string[] Long = { Achievements, News, Changes, Notes };
    public const int MaxColumns = 4;
    public const double MinHeight = 140, MaxHeight = 1600;
    /// <summary>The page's own width when it's set by dragging (its padding included).</summary>
    public const double MinPageWidth = 700, MaxPageWidth = 5000;

    public sealed class Column
    {
        public List<string> Keys { get; } = new();
        /// <summary>Its share of the row's width, against the other columns' shares.</summary>
        public double Share { get; set; } = 100;
    }

    /// <summary>The page, top to bottom; each row's columns are left to right.</summary>
    public List<List<Column>> Rows { get; } = new();
    /// <summary>The columns beside the page, left to right. They have a height of their own and don't scroll with it.</summary>
    public List<Column> Side { get; } = new();
    /// <summary>The space between the columns beside the page.</summary>
    public const double SideGap = 16;
    public Dictionary<string, double> Heights { get; } = new(StringComparer.Ordinal);
    /// <summary>Tile sections turned off. Never the banner: it has the Launch button.</summary>
    public HashSet<string> Hidden { get; } = new(StringComparer.Ordinal);

    public static bool IsCard(string key) => !DefaultPage.Contains(key);
    public bool IsInSide(string key) => Side.Any(c => c.Keys.Contains(key));

    public static SpotlightPageLayout Default() => Parse(null);

    /// <summary>Reads a saved layout. Unknown or repeated sections are left out and missing ones put at their default place, so any text gives a usable page.</summary>
    public static SpotlightPageLayout Parse(string? saved)
    {
        var layout = new SpotlightPageLayout();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        string? Known(string text) => Keys.FirstOrDefault(k => k.Equals(text.Trim(), StringComparison.OrdinalIgnoreCase));
        static (string Name, double? Value) Pair(string text)
        {
            int at = text.LastIndexOf(':');
            if (at < 0) return (text, null);
            return (text[..at], double.TryParse(text[(at + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : null);
        }
        foreach (var part in (saved ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int eq = part.IndexOf('=');
            if (eq <= 0) continue;
            var value = part[(eq + 1)..];
            switch (part[..eq].Trim().ToLowerInvariant())
            {
                case "page":
                    foreach (var rowText in value.Split(';'))
                    {
                        var row = new List<Column>();
                        foreach (var columnText in rowText.Split(','))
                        {
                            var (names, share) = Pair(columnText);
                            var column = new Column { Share = Math.Clamp(share ?? 100, 5, 1000) };
                            foreach (var name in names.Split('+'))
                                if (Known(name) is { } key && seen.Add(key)) column.Keys.Add(key);
                            if (column.Keys.Count > 0) row.Add(column);
                        }
                        if (row.Count > 0) layout.Rows.Add(row);
                    }
                    break;
                case "side":
                    foreach (var columnText in value.Split(';'))
                    {
                        var (names, share) = Pair(columnText);
                        var column = new Column { Share = Math.Clamp(share ?? 100, 5, 1000) };
                        foreach (var name in names.Split(','))
                            if (Known(name) is { } key && key != Hero && seen.Add(key)) column.Keys.Add(key);
                        if (column.Keys.Count > 0) layout.Side.Add(column);
                    }
                    break;
                case "height":
                    foreach (var one in value.Split(','))
                        if (Pair(one) is (var name, { } height) && Known(name) is { } key && Scrolling.Contains(key))
                            layout.Heights[key] = Math.Clamp(height, MinHeight, MaxHeight);
                    break;
                case "hidden":
                    foreach (var name in value.Split(','))
                        if (Known(name) is { } key && key != Hero && !IsCard(key)) layout.Hidden.Add(key);
                    break;
            }
        }
        // Missing sections (nothing saved, or one that's newer than the saved layout)
        if (!seen.Contains(Hero)) layout.Rows.Insert(0, OneColumn(Hero));
        foreach (var key in Keys.Where(k => k != Hero && !seen.Contains(k)))
            if (IsCard(key)) layout.AddToSide(key);
            else layout.Rows.Add(OneColumn(key));
        layout.Tidy();
        return layout;
    }

    private void AddToSide(string key)
    {
        if (Side.Count == 0) Side.Add(new Column());
        Side[^1].Keys.Add(key);
    }

    private static List<Column> OneColumn(string key)
    {
        var column = new Column();
        column.Keys.Add(key);
        return new List<Column> { column };
    }

    public override string ToString()
    {
        static string N(double v) => v.ToString("0.#", CultureInfo.InvariantCulture);
        var page = string.Join(";", Rows.Select(r => string.Join(",", r.Select(c => string.Join("+", c.Keys) + (r.Count > 1 ? ":" + N(c.Share) : "")))));
        var parts = new List<string> { "page=" + page };
        if (Side.Count > 0) parts.Add("side=" + string.Join(";", Side.Select(c => string.Join(",", c.Keys) + (Side.Count > 1 ? ":" + N(c.Share) : ""))));
        if (Heights.Count > 0) parts.Add("height=" + string.Join(",", Heights.OrderBy(h => h.Key, StringComparer.Ordinal).Select(h => h.Key + ":" + N(h.Value))));
        if (Hidden.Count > 0) parts.Add("hidden=" + string.Join(",", Hidden.OrderBy(k => k, StringComparer.Ordinal)));
        return string.Join("|", parts);
    }

    /// <summary>No empty columns or rows; a row with one column is one row per section.</summary>
    private void Tidy()
    {
        Side.RemoveAll(c => c.Keys.Count == 0);
        for (int r = Rows.Count - 1; r >= 0; r--)
        {
            Rows[r].RemoveAll(c => c.Keys.Count == 0);
            if (Rows[r].Count == 0) { Rows.RemoveAt(r); continue; }
            if (Rows[r].Count > 1 || Rows[r][0].Keys.Count < 2) continue;
            var split = Rows[r][0].Keys.Select(OneColumn).ToList();
            Rows.RemoveAt(r);
            Rows.InsertRange(r, split);
        }
    }

    /// <summary>The row, column and place of a section on the page, or null (it's beside it).</summary>
    public (int Row, int Column, int Index)? Find(string key)
    {
        for (int r = 0; r < Rows.Count; r++)
            for (int c = 0; c < Rows[r].Count; c++)
                if (Rows[r][c].Keys.IndexOf(key) is >= 0 and var i) return (r, c, i);
        return null;
    }

    /// <summary>The columns a section is in one of (a row of the page, or the ones beside it), and which one.</summary>
    public (List<Column> Columns, int Index)? ColumnsOf(string key)
    {
        foreach (var columns in Rows.Append(Side))
            if (columns.FindIndex(c => c.Keys.Contains(key)) is >= 0 and var i) return (columns, i);
        return null;
    }

    // ── The width beside the page ─────────────────────────────────────────────
    // Saved as one number for all the columns there. With a column's sections all hidden, the others keep their width.

    /// <summary>Each column beside the page with its width, for all of them together being <paramref name="total"/> wide.</summary>
    public Dictionary<Column, double> SideWidths(double total)
    {
        double room = Math.Max(0, total - SideGap * (Side.Count - 1)), shares = Side.Sum(c => c.Share);
        return Side.ToDictionary(c => c, c => room * c.Share / shares);
    }

    /// <summary>Gives the columns these widths; returns how wide they are together.</summary>
    public double SetSideWidths(IReadOnlyDictionary<Column, double> widths)
    {
        double sum = widths.Values.Sum();
        if (sum <= 0) return 0;
        foreach (var (column, width) in widths) column.Share = Math.Max(5, Math.Round(width / sum * 1000, 1));
        return sum + SideGap * (widths.Count - 1);
    }

    /// <summary>The width of the columns that have something to show, out of the saved width (0 = automatic, stays 0).</summary>
    public double ShownSideWidth(double saved, Func<string, bool> shown)
    {
        var (part, gone) = SideShown(shown);
        return saved <= 0 || part <= 0 ? 0 : (saved - SideGap * (Side.Count - 1)) * part + SideGap * (Side.Count - gone - 1);
    }

    /// <summary>The other way round: what to save for the shown columns to be <paramref name="width"/> wide.</summary>
    public double SavedSideWidth(double width, Func<string, bool> shown)
    {
        var (part, gone) = SideShown(shown);
        return width <= 0 || part <= 0 ? 0 : Math.Round((width - SideGap * (Side.Count - gone - 1)) / part + SideGap * (Side.Count - 1));
    }

    private (double Part, int Gone) SideShown(Func<string, bool> shown)
    {
        var there = Side.Where(c => c.Keys.Any(shown)).ToList();
        return Side.Count == 0 ? (0, 0) : (there.Sum(c => c.Share) / Side.Sum(c => c.Share), Side.Count - there.Count);
    }

    /// <summary>Moves a section next to another one. False when nothing changed (dropped where it was, or not allowed).</summary>
    public bool Move(string key, SpotlightDrop drop, string? anchor)
    {
        if (!Keys.Contains(key) || key == anchor) return false;
        bool toSide = drop == SpotlightDrop.Side || (anchor != null && IsInSide(anchor));
        if (toSide && drop is SpotlightDrop.RowBefore or SpotlightDrop.RowAfter && IsInSide(anchor!)) return false;
        if (toSide && key == Hero) return false;
        if (drop != SpotlightDrop.Side && (anchor == null || (!toSide && Find(anchor) == null))) return false;
        if (drop is SpotlightDrop.ColumnBefore or SpotlightDrop.ColumnAfter)
        {
            var row = ColumnsOf(anchor!)!.Value.Columns;
            bool alone = row.Any(c => c.Keys.Count == 1 && c.Keys[0] == key);
            if (row.Count - (alone ? 1 : 0) >= MaxColumns) return false;
        }

        var before = ToString();
        foreach (var column in Rows.SelectMany(r => r).Concat(Side)) column.Keys.Remove(key);
        Side.RemoveAll(c => c.Keys.Count == 0);
        foreach (var row in Rows) row.RemoveAll(c => c.Keys.Count == 0);
        Rows.RemoveAll(r => r.Count == 0);

        if (drop == SpotlightDrop.Side) AddToSide(key);
        else if (toSide)
        {
            int at = ColumnsOf(anchor!)!.Value.Index;
            var keys = Side[at].Keys;
            if (drop is SpotlightDrop.Above or SpotlightDrop.Below) keys.Insert(keys.IndexOf(anchor!) + (drop == SpotlightDrop.Below ? 1 : 0), key);
            else
            {
                var column = OneColumn(key)[0];
                column.Share = Side.Average(x => x.Share);
                Side.Insert(at + (drop == SpotlightDrop.ColumnAfter ? 1 : 0), column);
            }
        }
        else
        {
            var (r, c, i) = Find(anchor!)!.Value;
            switch (drop)
            {
                case SpotlightDrop.RowBefore: Rows.Insert(r, OneColumn(key)); break;
                case SpotlightDrop.RowAfter: Rows.Insert(r + 1, OneColumn(key)); break;
                case SpotlightDrop.Above: Rows[r][c].Keys.Insert(i, key); break;
                case SpotlightDrop.Below: Rows[r][c].Keys.Insert(i + 1, key); break;
                default:
                    var column = OneColumn(key)[0];
                    // The banner needs more room than a card; otherwise a new column gets an equal share
                    bool one = Rows[r].Count == 1;
                    if (one) Rows[r][0].Share = 100;
                    column.Share = Rows[r].Average(x => x.Share);
                    if (one && Rows[r][0].Keys.Contains(Hero)) (Rows[r][0].Share, column.Share) = (130, 70);
                    else if (one && key == Hero) (Rows[r][0].Share, column.Share) = (70, 130);
                    Rows[r].Insert(c + (drop == SpotlightDrop.ColumnAfter ? 1 : 0), column);
                    break;
            }
        }
        Tidy();
        return ToString() != before;
    }
}
