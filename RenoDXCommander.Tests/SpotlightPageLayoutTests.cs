using FsCheck;
using FsCheck.Xunit;
using RenoDXCommander.Services;
using Windows.Foundation;
using Xunit;

namespace RenoDXCommander.Tests;

public class SpotlightPageLayoutTests
{
    private const string DefaultText = "page=Hero;Installed;Tune|side=TimeToBeat,PlayActivity,Screenshots,GameNews,GameNotes,RecentChanges,AboutGame,Achievements";

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("nonsense|=|page|side=")]
    [InlineData("page=;;,+:|side=Hero,What")]
    public void NothingUsable_GivesTheDefault(string? saved) =>
        Assert.Equal(DefaultText, SpotlightPageLayout.Parse(saved).ToString());

    /// <summary>The layout without the cards these tests don't place: those go at the end of the last side column.</summary>
    private static string Text(SpotlightPageLayout l) =>
        new[] { "PlayActivity", "GameNews", "GameNotes", "RecentChanges", "AboutGame" }.Aggregate(l.ToString(), (text, key) => text.Replace("," + key, "").Replace(key + ",", ""));

    [Fact]
    public void SavedLayout_ComesBackTheSame()
    {
        const string saved = "page=Hero;Screenshots:60,TimeToBeat+Installed:40;Tune|side=Achievements|height=Screenshots:420|hidden=Tune";
        Assert.Equal(saved, Text(SpotlightPageLayout.Parse(saved)));
    }

    [Fact]
    public void MissingSections_GoToTheirDefaultPlace_AndRepeatsAreDropped()
    {
        var l = SpotlightPageLayout.Parse("page=Tune,Tune;Screenshots|hidden=Hero,Screenshots|height=Hero:300,Achievements:9999");
        Assert.Equal("page=Hero;Tune;Screenshots;Installed|side=TimeToBeat,Achievements|height=Achievements:1600", Text(l));
    }

    [Fact]
    public void Move_SideBySideUnderTheBanner()
    {
        var l = SpotlightPageLayout.Default();
        Assert.True(l.Move("Screenshots", SpotlightDrop.RowAfter, "Hero"));
        Assert.True(l.Move("TimeToBeat", SpotlightDrop.ColumnAfter, "Screenshots"));
        Assert.Equal("page=Hero;Screenshots:100,TimeToBeat:100;Installed;Tune|side=Achievements", Text(l));
        // Under one of the two, in its column
        Assert.True(l.Move("Installed", SpotlightDrop.Below, "TimeToBeat"));
        Assert.Equal("page=Hero;Screenshots:100,TimeToBeat+Installed:100;Tune|side=Achievements", Text(l));
        // Its neighbour leaves: what's left is a row each again
        Assert.True(l.Move("Screenshots", SpotlightDrop.Side, null));
        Assert.Equal("page=Hero;TimeToBeat;Installed;Tune|side=Achievements,Screenshots", Text(l));
    }

    [Fact]
    public void Move_NotAllowed_ChangesNothing()
    {
        var l = SpotlightPageLayout.Default();
        Assert.False(l.Move("Hero", SpotlightDrop.Side, null));
        Assert.False(l.Move("Hero", SpotlightDrop.Above, "Screenshots"));
        Assert.False(l.Move("Tune", SpotlightDrop.RowAfter, "Tune"));
        Assert.False(l.Move("Tune", SpotlightDrop.RowAfter, "Installed")); // already there
        Assert.False(l.Move("Tune", SpotlightDrop.RowAfter, "Screenshots")); // not on the page
        Assert.Equal(DefaultText, l.ToString());
    }

    [Property(MaxTest = 300)]
    public void AnyMoves_KeepEverySectionOnce_AndTheBannerOnThePage(int[] picks)
    {
        var l = SpotlightPageLayout.Default();
        var drops = Enum.GetValues<SpotlightDrop>();
        for (int i = 0; i + 2 < picks.Length; i += 3)
            l.Move(At(SpotlightPageLayout.Keys, picks[i]), At(drops, picks[i + 1]), At(SpotlightPageLayout.Keys, picks[i + 2]));
        var all = l.Rows.SelectMany(r => r).SelectMany(c => c.Keys).Concat(l.Side.SelectMany(c => c.Keys)).ToList();
        Assert.Equal(SpotlightPageLayout.Keys.Order(), all.Order());
        Assert.NotNull(l.Find("Hero"));
        Assert.All(l.Rows, r => Assert.InRange(r.Count, 1, SpotlightPageLayout.MaxColumns));
        Assert.Equal(l.ToString(), SpotlightPageLayout.Parse(l.ToString()).ToString());
        static T At<T>(T[] from, int i) => from[(int)((uint)i % (uint)from.Length)];
    }

    // ── Beside the page ───────────────────────────────────────────────────────

    [Fact]
    public void BesideThePage_SeveralColumns()
    {
        var l = SpotlightPageLayout.Parse("page=Hero;Installed;Tune|side=Screenshots;TimeToBeat,Achievements");
        Assert.Equal("page=Hero;Installed;Tune|side=Screenshots:100;TimeToBeat,Achievements:100", Text(l));
        Assert.True(l.Move("Achievements", SpotlightDrop.ColumnBefore, "Screenshots"));
        Assert.True(l.Move("Tune", SpotlightDrop.ColumnAfter, "TimeToBeat"));
        Assert.Equal("page=Hero;Installed|side=Achievements:100;Screenshots:100;TimeToBeat:100;Tune:100", Text(l));
        Assert.False(l.Move("Installed", SpotlightDrop.ColumnBefore, "Screenshots")); // four is the most
        Assert.False(l.Move("Installed", SpotlightDrop.RowBefore, "Screenshots"));
        Assert.True(l.Move("Tune", SpotlightDrop.Below, "Screenshots"));
        Assert.Equal("page=Hero;Installed|side=Achievements:100;Screenshots,Tune:100;TimeToBeat:100", Text(l));
    }

    [Fact]
    public void BesideThePage_WidthsAreKept_WhenAColumnIsHidden()
    {
        var l = SpotlightPageLayout.Parse("side=Screenshots:60;TimeToBeat,Achievements:40");
        Assert.Equal(new[] { 600.0, 400 }, l.SideWidths(1016).Values);
        Assert.Equal(1016, l.ShownSideWidth(1016, _ => true), 3);
        Assert.Equal(400, l.ShownSideWidth(1016, k => k != "Screenshots"), 3);
        Assert.Equal(1016, l.SavedSideWidth(400, k => k != "Screenshots"), 3);
        Assert.Equal(0, l.ShownSideWidth(0, _ => true)); // automatic
        Assert.Equal(1216, l.SetSideWidths(new Dictionary<SpotlightPageLayout.Column, double> { [l.Side[0]] = 300, [l.Side[1]] = 900 }), 3);
        Assert.Equal(new[] { 300.0, 900 }, l.SideWidths(1216).Values);
    }

    [Fact]
    public void Drop_InTheFreeSpaceBesideTheSideColumn()
    {
        // Screenshots beside the page, with free space on its far side
        SpotlightBlockMath.Row[] Page(double room) => new[]
        {
            R(new[] { B("Hero", 1500, 0, 1100, 400) }),
            R(new[] { B("Achievements", 1500, 420, 540, 400) }, new[] { B("TimeToBeat", 2060, 420, 540, 400) }),
            new SpotlightBlockMath.Row(new Rect(0, 0, 1440, 1200), new[] { new[] { B("Screenshots", 865, 0, 575, 1100) } }, Side: true, Room: room),
        };
        Assert.Equal((SpotlightDrop.ColumnBefore, "Screenshots"), Drop(Page(1900), "TimeToBeat", 300, 500));
        Assert.Equal((SpotlightDrop.ColumnBefore, "Screenshots"), Drop(Page(1900), "TimeToBeat", 900, 500));
        Assert.Equal((SpotlightDrop.ColumnAfter, "Screenshots"), Drop(Page(1900), "TimeToBeat", 1400, 500));
        Assert.Equal((SpotlightDrop.Above, "Screenshots"), Drop(Page(1900), "TimeToBeat", 1150, 100));
        Assert.Equal((SpotlightDrop.Above, "Screenshots"), Drop(Page(1), "TimeToBeat", 1150, 100));
        Assert.Null(Drop(Page(1900), "Hero", 300, 500));
    }

    // ── Widths ────────────────────────────────────────────────────────────────

    [Fact]
    public void Widths_FollowTheShares_ButNeverGoUnderTheMinimum()
    {
        Assert.Equal(new[] { 600.0, 400 }, SpotlightBlockMath.ColumnWidths(1016, 16, new[] { (60.0, 280.0), (40.0, 280.0) }));
        var w = SpotlightBlockMath.ColumnWidths(1016, 16, new[] { (95.0, 280.0), (5.0, 280.0) })!;
        Assert.Equal(new[] { 720.0, 280 }, w);
        Assert.Null(SpotlightBlockMath.ColumnWidths(500, 16, new[] { (50.0, 280.0), (50.0, 280.0) }));
        Assert.Equal(new[] { 200.0 }, SpotlightBlockMath.ColumnWidths(200, 16, new[] { (50.0, 280.0) }));
    }

    // ── Dropping ──────────────────────────────────────────────────────────────

    private const double Gap = 20;
    private static SpotlightBlockMath.Block B(string key, double x, double y, double w, double h) => new(key, new Rect(x, y, w, h));
    private static SpotlightBlockMath.Row R(params SpotlightBlockMath.Block[][] columns)
    {
        var all = columns.SelectMany(c => c).ToList();
        double x = all.Min(b => b.Bounds.Left), y = all.Min(b => b.Bounds.Top);
        return new(new Rect(x, y, all.Max(b => b.Bounds.Right) - x, all.Max(b => b.Bounds.Bottom) - y), columns);
    }
    private static SpotlightBlockMath.Row[] DefaultPage() => new[]
    {
        R(new[] { B("Hero", 400, 0, 1200, 400) }),
        R(new[] { B("Installed", 400, 420, 1200, 100) }),
        R(new[] { B("Tune", 400, 540, 1200, 200) }),
        new SpotlightBlockMath.Row(new Rect(0, 0, 360, 900), new[] { new[] { B("TimeToBeat", 0, 0, 360, 200), B("Screenshots", 0, 216, 360, 200) } }, Side: true),
    };
    private static (SpotlightDrop, string?)? Drop(SpotlightBlockMath.Row[] rows, string key, double x, double y) =>
        SpotlightBlockMath.TargetAt(rows, key, new Windows.Foundation.Point(x, y), Gap) is { } t ? (t.Drop, t.Anchor) : null;

    [Fact]
    public void Drop_OnTheDefaultPage()
    {
        var page = DefaultPage();
        Assert.Equal((SpotlightDrop.RowBefore, "Installed"), Drop(page, "Screenshots", 1000, 350)); // lower half of the banner
        Assert.Equal((SpotlightDrop.RowBefore, "Installed"), Drop(page, "Screenshots", 1000, 410)); // the gap under it
        Assert.Equal((SpotlightDrop.RowBefore, "Hero"), Drop(page, "Screenshots", 1000, 20));
        Assert.Equal((SpotlightDrop.RowAfter, "Tune"), Drop(page, "Screenshots", 1000, 2000));
        Assert.Equal((SpotlightDrop.ColumnBefore, "Tune"), Drop(page, "Screenshots", 450, 640));
        Assert.Equal((SpotlightDrop.ColumnAfter, "Tune"), Drop(page, "Screenshots", 1550, 640));
        Assert.Equal((SpotlightDrop.Above, "TimeToBeat"), Drop(page, "Tune", 100, 50));
        Assert.Equal((SpotlightDrop.Below, "Screenshots"), Drop(page, "Tune", 100, 800));
        Assert.Null(Drop(page, "Hero", 100, 50)); // the banner stays on the page
        Assert.Null(Drop(page, "Tune", 1000, 640)); // where it is
        Assert.Null(Drop(page, "Screenshots", 100, 300));
    }

    [Fact]
    public void Drop_BesideIsNotOffered_WhenItWouldntFit()
    {
        var narrow = new[] { R(new[] { B("Hero", 0, 0, 700, 400) }), R(new[] { B("Tune", 0, 420, 700, 200) }) };
        Assert.Equal((SpotlightDrop.RowBefore, "Hero"), Drop(narrow, "Screenshots", 10, 50));
        Assert.Equal((SpotlightDrop.ColumnBefore, "Tune"), Drop(narrow, "Screenshots", 10, 500));
    }

    [Fact]
    public void Drop_InARowWithColumns()
    {
        var page = new[]
        {
            R(new[] { B("Hero", 0, 0, 1200, 400) }),
            R(new[] { B("Achievements", 0, 420, 590, 600) }, new[] { B("TimeToBeat", 610, 420, 590, 200) }),
        };
        Assert.Equal((SpotlightDrop.Below, "TimeToBeat"), Drop(page, "Screenshots", 900, 800)); // the empty space under it
        Assert.Equal((SpotlightDrop.Above, "Achievements"), Drop(page, "Screenshots", 300, 500));
        Assert.Equal((SpotlightDrop.RowBefore, "Achievements"), Drop(page, "Screenshots", 300, 425));
        Assert.Equal((SpotlightDrop.ColumnAfter, "Achievements"), Drop(page, "Screenshots", 560, 700));
        // Its own column again: nothing to do
        Assert.DoesNotContain(SpotlightBlockMath.Targets(page, "TimeToBeat", Gap), t => t.Drop == SpotlightDrop.ColumnAfter && t.Anchor == "Achievements");
    }

    [Fact]
    public void EveryOfferedPlace_ChangesTheLayout()
    {
        foreach (var key in SpotlightPageLayout.Keys)
            foreach (var t in SpotlightBlockMath.Targets(DefaultPage(), key, Gap))
            {
                if (key == "Achievements") continue; // not shown in this page
                Assert.True(SpotlightPageLayout.Parse("side=TimeToBeat,Screenshots,Achievements").Move(key, t.Drop, t.Anchor), $"{key} {t.Drop} {t.Anchor}");
            }
    }

    [Fact]
    public void EmptySideStrip_IsAPlaceToDrop()
    {
        var page = new[] { R(new[] { B("Hero", 0, 0, 1200, 400) }), R(new[] { B("Tune", 0, 420, 1200, 200) }),
            new SpotlightBlockMath.Row(new Rect(1200, 0, 100, 900), new[] { Array.Empty<SpotlightBlockMath.Block>() }, Side: true) };
        Assert.Equal((SpotlightDrop.Side, (string?)null), Drop(page, "Tune", 1250, 300));
        Assert.Null(Drop(page, "Hero", 1250, 300));
    }

    [Fact]
    public void Next_PrefersStraightAhead()
    {
        var places = new[] { new Rect(0, 100, 100, 4), new Rect(500, 60, 100, 4), new Rect(0, 300, 100, 4) };
        var from = new Rect(0, 0, 100, 50);
        Assert.Equal(0, SpotlightBlockMath.Next(places, from, 0, 1));
        Assert.Equal(1, SpotlightBlockMath.Next(places, from, 1, 0));
        Assert.Equal(-1, SpotlightBlockMath.Next(places, from, -1, 0));
        Assert.Equal(-1, SpotlightBlockMath.Next(places, from, 0, -1));
    }
}
