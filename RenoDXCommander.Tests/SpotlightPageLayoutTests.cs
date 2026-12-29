using FsCheck;
using FsCheck.Xunit;
using RenoDXCommander.Services;
using Windows.Foundation;
using Xunit;

namespace RenoDXCommander.Tests;

public class SpotlightPageLayoutTests
{
    private const string DefaultText = "blocks=Hero:0+68;Installed:0+68;Tune:0+68;TimeToBeat:68+28;PlayActivity:68+28;Screenshots:68+28;Clips:68+28;GameNews:68+28;GameNotes:68+28;RecentChanges:68+28;AboutGame:68+28;Achievements:68+28;Console:68+28";
    private static readonly string[] Page = { "Hero", "Installed", "Tune" };
    private static Func<string, bool> With(params string[] cards) => k => Page.Contains(k) || cards.Contains(k);
    private const double Gap = 18, Width = 2000;
    private static int Least(string key) => (int)Math.Ceiling((SpotlightBlockMath.MinColumnWidth(key) + Gap) * 96 / (Width + Gap));
    private static int Narrow(string key) => (int)Math.Ceiling((SpotlightBlockMath.MinColumnWidth(key) + Gap) * 96 / (700 + Gap));

    /// <summary>The shown sections with their places, as "Hero:0+68;…".</summary>
    private static string Text(SpotlightPageLayout l, Func<string, bool> shown) =>
        string.Join(";", l.Shown(shown).Blocks.Select(b => $"{b.Key}:{b.X}+{b.W}"));

    /// <summary>The sections as they'd be drawn, every one as tall as given (else 200).</summary>
    private static List<SpotlightBlockMath.Block> Draw(SpotlightPageLayout l, Func<string, bool> shown, params (string Key, double Height)[] heights)
    {
        var blocks = l.Shown(shown).Blocks;
        var places = SpotlightBlockMath.Stack(blocks.Select(b => new SpotlightBlockMath.Stacked(b.X, b.W,
            heights.FirstOrDefault(h => h.Key == b.Key) is { Key: not null } h ? h.Height : 200)).ToList(), Gap, 0);
        double step = (Width + Gap) / 96;
        return blocks.Zip(places).Select(x => new SpotlightBlockMath.Block(x.First.Key, new Rect(x.First.X * step, x.Second.Top, x.First.W * step - Gap, x.Second.Height), x.First.X, x.First.W)).ToList();
    }

    private static void Settle(SpotlightPageLayout l, Func<string, bool> shown, List<SpotlightBlockMath.Block> drawn) =>
        l.Settle(k => drawn.FirstOrDefault(b => b.Key == k)?.Bounds.Top, shown);

    // ── Saved text ────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("nonsense|=|blocks|height=")]
    [InlineData("blocks=;;,+:;What:0+9;Hero:a+b")]
    public void NothingUsable_GivesTheDefault(string? saved) => Assert.Equal(DefaultText, SpotlightPageLayout.Parse(saved).ToString());

    [Fact]
    public void SavedLayout_ComesBackTheSame()
    {
        var saved = DefaultText.Replace("Tune:0+68", "Tune:10+40") + "|height=Screenshots:420|hidden=Tune";
        Assert.Equal(saved, SpotlightPageLayout.Parse(saved).ToString());
    }

    [Fact]
    public void BadPlaces_AreMadeUsable()
    {
        var l = SpotlightPageLayout.Parse("blocks=Hero:90+50;Tune:-5+500;Tune:1+1|height=Achievements:9999,Hero:300|hidden=Hero,Screenshots");
        Assert.Equal((90, 6), (l.Find("Hero").X, l.Find("Hero").W));
        Assert.Equal((0, 96), (l.Find("Tune").X, l.Find("Tune").W));
        Assert.Equal(0, l.Find("Screenshots").W); // no place yet
        Assert.Equal(1600, l.Heights["Achievements"]);
        Assert.Single(l.Heights);
        Assert.Empty(l.Hidden);
    }

    [Fact]
    public void LayoutFromBeta4_IsConverted()
    {
        const string old = "page=Achievements:70,Hero:130;Installed;Tune;Screenshots|side=AboutGame,PlayActivity,TimeToBeat,GameNews,GameNotes,RecentChanges|height=PlayActivity:198,Screenshots:252";
        Assert.True(SpotlightPageLayout.IsOld(old));
        Assert.False(SpotlightPageLayout.IsOld(DefaultText));
        var l = SpotlightPageLayout.FromOld(old, 1328, 648, sideLeft: false);
        Assert.Equal("Achievements:0+23;Hero:23+42;Installed:0+65;Tune:0+65;Screenshots:0+65;AboutGame:65+31;TimeToBeat:65+31",
            Text(l, With("Achievements", "Screenshots", "AboutGame", "TimeToBeat")));
        Assert.Equal(252, l.Heights["Screenshots"]);
        // The columns were on the left when the page was on the right
        Assert.Equal("Hero:28+68;Installed:28+68;Tune:28+68;TimeToBeat:0+28", Text(SpotlightPageLayout.FromOld("side=TimeToBeat", 0, 0, sideLeft: true), With("TimeToBeat")));
    }

    // ── Hidden sections ───────────────────────────────────────────────────────

    [Fact]
    public void HiddenSections_LeaveTheirSpaceToTheOnesBeside()
    {
        var l = SpotlightPageLayout.Default();
        Assert.Equal("Hero:0+96;Installed:0+96;Tune:0+96", Text(l, With()));
        Assert.Equal("Hero:0+68;Installed:0+68;Tune:0+68;GameNews:68+28", Text(l, With("GameNews")));
        // Beside the banner only: the banner gets it, the rows below stay
        l = SpotlightPageLayout.Parse("blocks=Achievements:0+30;Hero:30+66;Installed:0+96;Tune:0+96");
        Assert.Equal("Hero:0+96;Installed:0+96;Tune:0+96", Text(l, With()));
        // Something else in its column: that moves up, nothing gets wider
        l = SpotlightPageLayout.Parse("blocks=Achievements:0+30;Hero:30+66;GameNews:0+30;Installed:30+66;Tune:30+66");
        Assert.Equal("Hero:30+66;GameNews:0+30;Installed:30+66;Tune:30+66", Text(l, With("GameNews")));
    }

    [Fact]
    public void AfterAChange_AHiddenSection_GetsANewPlace()
    {
        var shown = With();
        var l = SpotlightPageLayout.Default();
        Settle(l, shown, Draw(l, shown));
        Assert.Equal(96, l.Find("Hero").W);
        Assert.Equal(0, l.Find("GameNews").W);
        l.Show("GameNews", shown);
        Assert.Equal("GameNews:68+28;Hero:0+68;Installed:0+68;Tune:0+68", Text(l, With("GameNews")));
        l.Show("Achievements", With("GameNews"));
        Assert.Equal("GameNews:68+28;Achievements:68+28;Hero:0+68;Installed:0+68;Tune:0+68", Text(l, With("GameNews", "Achievements")));
    }

    // ── Moving ────────────────────────────────────────────────────────────────

    [Fact]
    public void ColumnOnTheLeft_CentresThePage_AndCanBeTall()
    {
        // The user's page: cards on the right, the achievements moved to the left of everything
        var shown = With("AboutGame", "GameNews", "Achievements");
        var l = SpotlightPageLayout.Default();
        Settle(l, shown, Draw(l, shown));
        Assert.True(l.Move("Achievements", SpotlightDrop.ColumnLeft, "Hero", shown, Least));
        Assert.Equal((0, 28), (l.Find("Achievements").X, l.Find("Achievements").W));
        Assert.Equal((28, 48), (l.Find("Hero").X, l.Find("Hero").W));
        Assert.Equal((28, 48), (l.Find("Installed").X, l.Find("Installed").W));
        Assert.Equal((76, 20), (l.Find("GameNews").X, l.Find("GameNews").W));
        // As tall as you like: nothing on the page moves down
        var drawn = Draw(l, shown, ("Achievements", 1400));
        Assert.Equal(218, drawn.First(b => b.Key == "Installed").Bounds.Top);
        Assert.Equal(436, drawn.First(b => b.Key == "Tune").Bounds.Top);
    }

    [Fact]
    public void AColumnThatChangesSides_LeavesTheOtherWidthsAlone()
    {
        var shown = With("GameNews", "Achievements");
        var l = SpotlightPageLayout.Parse("blocks=Hero:0+48;Installed:0+48;Tune:0+48;GameNews:48+24;Achievements:72+24");
        Assert.True(l.Move("Achievements", SpotlightDrop.ColumnLeft, "Hero", shown, Least));
        Assert.Equal("Achievements:0+24;Hero:24+48;Installed:24+48;Tune:24+48;GameNews:72+24", Text(l, shown));
        Assert.True(l.Move("Achievements", SpotlightDrop.ColumnLeft, "GameNews", shown, Least));
        Assert.Equal("Achievements:48+24;Hero:0+48;Installed:0+48;Tune:0+48;GameNews:72+24", Text(l, shown));
        Assert.False(l.Move("Achievements", SpotlightDrop.ColumnRight, "Hero", shown, Least));
    }

    [Fact]
    public void TheBanner_GoesAnywhere()
    {
        var shown = With("AboutGame");
        var l = SpotlightPageLayout.Default();
        Settle(l, shown, Draw(l, shown));
        Assert.True(l.Move("Hero", SpotlightDrop.Below, "Tune", shown, Least));
        Assert.Equal(new[] { "Installed", "Tune", "Hero" }, l.Shown(shown).Blocks.Where(b => b.X == 0).Select(b => b.Key));
        Assert.True(l.Move("Hero", SpotlightDrop.ColumnRight, "AboutGame", shown, Least));
        Assert.Equal(96, l.Find("Hero").End);
        Assert.True(l.Find("Hero").W >= Least("Hero"));
    }

    [Fact]
    public void BesideOneSection_OnlyThatOneMakesRoom_AndGetsItBack()
    {
        var shown = With("GameNews");
        var l = SpotlightPageLayout.Parse("blocks=Hero:0+96;Installed:0+96;Tune:0+96;GameNews:0+96");
        Assert.True(l.Move("GameNews", SpotlightDrop.Left, "Hero", shown, Least));
        Assert.Equal("GameNews:0+34;Hero:34+62;Installed:0+96;Tune:0+96", Text(l, shown));
        Assert.True(l.Move("GameNews", SpotlightDrop.Below, "Tune", shown, Least));
        Assert.Equal("Hero:0+96;Installed:0+96;Tune:0+96;GameNews:0+96", Text(l, shown));
    }

    [Fact]
    public void FreeSpace_IsUsedAsItIs()
    {
        var shown = With("GameNews");
        var l = SpotlightPageLayout.Parse("blocks=Hero:20+50;Installed:0+96;Tune:0+96;GameNews:0+96");
        Assert.True(l.Move("GameNews", SpotlightDrop.Free, "Hero", shown, Least, 70, 26));
        Assert.Equal("Hero:20+50;GameNews:70+26;Installed:0+96;Tune:0+96", Text(l, shown));
    }

    [Fact]
    public void Move_NotPossible_ChangesNothing()
    {
        var shown = With("GameNews");
        var l = SpotlightPageLayout.Default();
        Assert.False(l.Move("Tune", SpotlightDrop.Below, "Tune", shown, Least));
        Assert.False(l.Move("Tune", SpotlightDrop.Below, "Installed", shown, Least));    // already there
        Assert.False(l.Move("GameNews", SpotlightDrop.ColumnRight, "Hero", shown, Least)); // the same
        Assert.False(l.Move("Tune", SpotlightDrop.Left, "GameNews", shown, Least));       // no room for two
        Assert.Equal(DefaultText, l.ToString());
    }

    [Property(MaxTest = 200)]
    public void AnyChanges_KeepEverySection_WideEnough_AndApart(int[] picks)
    {
        var cards = new[] { "GameNews", "Achievements", "AboutGame", "Screenshots" };
        var shown = With(cards);
        var all = Page.Concat(cards).ToArray();
        var l = SpotlightPageLayout.Default();
        for (int i = 0; i + 3 < picks.Length; i += 4)
        {
            var drawn = Draw(l, shown);
            Settle(l, shown, drawn);
            Assert.Equal(drawn.OrderBy(b => b.Key).Select(b => (b.Key, b.Bounds.X, b.Bounds.Top)), Draw(l, shown).OrderBy(b => b.Key).Select(b => (b.Key, b.Bounds.X, b.Bounds.Top)));
            if (At(new[] { true, false }, picks[i]))
                l.Move(At(all, picks[i + 1]), At(Enum.GetValues<SpotlightDrop>().Where(d => d != SpotlightDrop.Free).ToArray(), picks[i + 2]), At(all, picks[i + 3]), shown, Least);
            else
                l.MoveEdge(At(all, picks[i + 1]), At(new[] { true, false }, picks[i + 2]), (int)((uint)picks[i + 3] % 97),
                    k => drawn.FirstOrDefault(b => b.Key == k) is { } b ? (b.Bounds.Top, b.Bounds.Bottom) : null, shown, Least);
        }
        Assert.Equal(SpotlightPageLayout.Keys.Order(), l.Blocks.Select(b => b.Key).Order());
        Assert.All(l.Blocks.Where(b => shown(b.Key)), b => Assert.True(b.X >= 0 && b.End <= 96 && b.W >= Least(b.Key) - 1, $"{b.Key} {b.X}+{b.W}"));
        var end = Draw(l, shown);
        foreach (var a in end)
            foreach (var b in end.Where(b => b != a))
                Assert.False(a.Bounds.Left < b.Bounds.Right - 1 && b.Bounds.Left < a.Bounds.Right - 1 && a.Bounds.Top < b.Bounds.Bottom - 1 && b.Bounds.Top < a.Bounds.Bottom - 1);
        Assert.Equal(l.ToString(), SpotlightPageLayout.Parse(l.ToString()).ToString());
        static T At<T>(T[] from, int i) => from[(int)((uint)i % (uint)from.Length)];
    }

    // ── Widths ────────────────────────────────────────────────────────────────

    [Fact]
    public void TheLineBetweenTwoColumns_MovesAsOne()
    {
        var shown = With("GameNews", "AboutGame");
        var l = SpotlightPageLayout.Default();
        var drawn = Draw(l, shown); // rows that end at the same height: still one line
        (double, double)? Place(string k) => drawn.FirstOrDefault(b => b.Key == k) is { } b ? (b.Bounds.Top, b.Bounds.Bottom) : null;
        Assert.True(l.MoveEdge("Hero", left: false, 60, Place, shown, Least));
        Assert.Equal("Hero:0+60;Installed:0+60;Tune:0+60;GameNews:60+36;AboutGame:60+36", Text(l, shown));
        var row = l.Clone();
        Assert.True(row.MoveEdge("Hero", left: false, 66, Place, shown, Least, part: true));
        Assert.Equal("Hero:0+66;Installed:0+60;Tune:0+60;GameNews:66+30;AboutGame:60+36", Text(row, shown));
        Assert.Equal(36, l.Find("Achievements").W); // a hidden one in that column stays in line
        Assert.True(l.MoveEdge("GameNews", left: true, 0, Place, shown, Least));
        Assert.Equal(Least("Hero"), l.Find("Hero").W); // no further than the banner's least width
        Assert.False(l.MoveEdge("GameNews", left: true, 0, Place, shown, Least));
    }

    [Fact]
    public void AFreeEdge_MovesOnlyThatSection()
    {
        var shown = With();
        var l = SpotlightPageLayout.Parse("blocks=Hero:0+96;Installed:0+96;Tune:0+96");
        var drawn = Draw(l, shown);
        (double, double)? Place(string k) => drawn.FirstOrDefault(b => b.Key == k) is { } b ? (b.Bounds.Top, b.Bounds.Bottom) : null;
        Assert.True(l.MoveEdge("Hero", left: true, 20, Place, shown, Least));
        Assert.Equal("Hero:20+76;Installed:0+96;Tune:0+96", Text(l, shown));
    }

    [Theory]
    [InlineData(600)]
    [InlineData(680)] // the achievements end a little below where the screenshots start
    public void AnEdge_GoesIntoTheFreeSpaceUnderAnotherColumn(double achievements)
    {
        // The user's page: the screenshots are the last under the banner, with room left of them under the achievements
        var shown = With("Achievements", "Screenshots", "AboutGame");
        var l = SpotlightPageLayout.Parse("blocks=Achievements:0+34;Hero:34+38;AboutGame:72+24;Installed:34+38;Tune:34+38;Screenshots:34+38");
        var drawn = Draw(l, shown, ("Achievements", achievements), ("AboutGame", 900));
        (double, double)? Place(string k) => drawn.FirstOrDefault(b => b.Key == k) is { } b ? (b.Bounds.Top, b.Bounds.Bottom) : null;
        Settle(l, shown, drawn);
        Assert.True(l.MoveEdge("Screenshots", left: true, 0, Place, shown, Least));
        Assert.Equal((0, 72), (l.Find("Screenshots").X, l.Find("Screenshots").W));
        Assert.Equal((0, 34), (l.Find("Achievements").X, l.Find("Achievements").W));
        foreach (var key in Page) Assert.Equal((34, 38), (l.Find(key).X, l.Find(key).W));
        var after = Draw(l, shown, ("Achievements", 600));
        Assert.True(after.First(b => b.Key == "Screenshots").Bounds.Top > after.First(b => b.Key == "Achievements").Bounds.Bottom);
        // The line between the two columns above it still moves as one, and leaves the screenshots alone
        drawn = after;
        Assert.True(l.MoveEdge("Achievements", left: false, 30, Place, shown, Least));
        foreach (var key in Page) Assert.Equal((30, 42), (l.Find(key).X, l.Find(key).W));
        Assert.Equal((0, 72), (l.Find("Screenshots").X, l.Find("Screenshots").W));
    }

    [Theory]
    [InlineData("A", 395, 400)]   // level with the section beside it: A alone ends at 400
    [InlineData("A", 675, 682)]   // B under it ends where the visible part does: 1000 - 18 - 300
    [InlineData("A", 550, 550)]   // nothing near
    [InlineData("B", 575, 582)]   // the last one, down to the end: 1000 - 418
    [InlineData("C", 712, 718)]   // level with B
    public void ADraggedBottomEdge_SnapsToTheEndAndToOthers(string key, double to, double expected)
    {
        // A over B on the left, C over D on the right
        var shown = new List<SpotlightBlockMath.Block>
        {
            new("A", new(0, 0, 400, 400), 0, 48), new("B", new(0, 418, 400, 300), 0, 48),
            new("C", new(418, 0, 400, 400), 48, 48), new("D", new(418, 900, 400, 60), 48, 48),
        };
        Assert.Equal(expected, SpotlightBlockMath.SnapHeight(shown, key, to, 18, 1000, 10));
    }

    [Fact]
    public void ADraggedBottomEdge_TakesTheEndOfTheWindowBeforeANeighbourPastIt()
    {
        var shown = new List<SpotlightBlockMath.Block> { new("A", new(0, 0, 400, 400), 0, 48), new("B", new(418, 0, 400, 1012), 48, 48) };
        Assert.Equal(1000, SpotlightBlockMath.SnapHeight(shown, "A", 1008, 18, 1000, 10));
    }

    [Fact]
    public void NarrowWindow_PutsTheLastColumnUnderTheOthers()
    {
        var shown = With("GameNews");
        var (blocks, narrow) = SpotlightPageLayout.Default().Shown(shown, Narrow);
        Assert.True(narrow);
        Assert.Equal("Hero:0+96;Installed:0+96;Tune:0+96;GameNews:0+96", string.Join(";", blocks.Select(b => $"{b.Key}:{b.X}+{b.W}")));
        Assert.False(SpotlightPageLayout.Default().Shown(shown, Least).Narrow);
        // The banner stays on top, also with a column on its left
        Assert.Equal(new[] { "Hero", "Installed", "Tune", "GameNews" },
            SpotlightPageLayout.Parse("blocks=GameNews:0+28;Hero:28+68;Installed:28+68;Tune:28+68").Shown(shown, Narrow).Blocks.Select(b => b.Key));
        Assert.Equal(new[] { "Hero", "Installed", "Tune", "AboutGame", "GameNews" },
            SpotlightPageLayout.Parse("blocks=GameNews:0+24;Hero:24+48;AboutGame:72+24;Installed:24+48;Tune:24+48").Shown(With("GameNews", "AboutGame"), Narrow).Blocks.Select(b => b.Key));
    }

    [Fact]
    public void Widths_FollowTheShares_ButNeverGoUnderTheMinimum()
    {
        Assert.Equal(new[] { 600.0, 400 }, SpotlightBlockMath.ColumnWidths(1016, 16, new[] { (60.0, 280.0), (40.0, 280.0) }));
        var w = SpotlightBlockMath.ColumnWidths(1016, 16, new[] { (95.0, 280.0), (5.0, 280.0) })!;
        Assert.Equal(new[] { 720.0, 280 }, w);
        Assert.Null(SpotlightBlockMath.ColumnWidths(500, 16, new[] { (50.0, 280.0), (50.0, 280.0) }));
        Assert.Equal(new[] { 200.0 }, SpotlightBlockMath.ColumnWidths(200, 16, new[] { (50.0, 280.0) }));
    }

    // ── Heights ───────────────────────────────────────────────────────────────

    [Fact]
    public void ALongList_UsesTheHeightThatsLeft()
    {
        SpotlightBlockMath.Stacked S(int x, int w, double h, double most = 0, int grows = 0, bool stretch = false) => new(x, w, h, most, grows, stretch);
        // Banner and tiles, beside them a list and a card under it in the same column: the card goes down with it
        var at = SpotlightBlockMath.Stack(new[] { S(0, 68, 400), S(0, 68, 100), S(68, 28, 320, 1500, 1), S(68, 28, 100) }, 20, 1000);
        Assert.Equal(new[] { (0.0, 400.0), (420, 100), (0, 880), (900, 100) }, at);
        // Over something wider it only goes down to that
        at = SpotlightBlockMath.Stack(new[] { S(0, 60, 500), S(60, 36, 320, 1500, 1), S(0, 96, 100) }, 20, 1000);
        Assert.Equal(new[] { (0.0, 500.0), (0, 500), (520, 100) }, at);
        // No more than it has in it
        Assert.Equal(350, SpotlightBlockMath.Stack(new[] { S(0, 96, 320, 350, 1) }, 20, 1000)[0].Height);
        // Cards side by side end level
        at = SpotlightBlockMath.Stack(new[] { S(0, 96, 400), S(0, 48, 100, stretch: true), S(48, 48, 250, stretch: true) }, 20, 0);
        Assert.Equal(new[] { (0.0, 400.0), (420, 250), (420, 250) }, at);
    }

    // ── Dropping ──────────────────────────────────────────────────────────────

    private static (SpotlightDrop, string)? Drop(string layout, Func<string, bool> shown, string key, double x, double y)
    {
        var l = SpotlightPageLayout.Parse(layout);
        var drawn = Draw(l, shown);
        Settle(l, shown, drawn);
        var page = new Rect(0, 0, Width, 900);
        var all = SpotlightBlockMath.Targets(drawn, key, page, Gap, false, t => l.Clone().Move(key, t.Drop, t.Anchor, shown, Least, t.X, t.W));
        return SpotlightBlockMath.TargetAt(all, drawn, key, new Windows.Foundation.Point(x, y), page, Gap) is { } t ? (t.Drop, t.Anchor) : null;
    }

    [Fact]
    public void Drop_OnTheDefaultPage()
    {
        var shown = With("GameNews", "Achievements"); // 0-1411 and 1429-2000; rows at 0, 218 and 436
        (SpotlightDrop, string)? At(string key, double x, double y) => Drop(DefaultText, shown, key, x, y);
        Assert.Equal((SpotlightDrop.ColumnLeft, "Hero"), At("Achievements", 5, 300));
        Assert.Equal((SpotlightDrop.ColumnLeft, "Hero"), At("Achievements", -20, 300)); // beside the page
        Assert.Equal((SpotlightDrop.Left, "Hero"), At("Achievements", 100, 100));
        Assert.Equal((SpotlightDrop.Above, "Hero"), At("Achievements", 700, 50));
        Assert.Equal((SpotlightDrop.Above, "Installed"), At("Achievements", 700, 190)); // = below the banner
        Assert.Equal((SpotlightDrop.Below, "Tune"), At("Achievements", 700, 800));
        Assert.Equal((SpotlightDrop.ColumnRight, "GameNews"), At("Hero", 1995, 100));
        Assert.Equal((SpotlightDrop.Below, "Tune"), At("Hero", 700, 600));
        Assert.Null(At("Hero", 700, 100)); // where it is
        Assert.Equal((SpotlightDrop.Above, "Achievements"), At("Hero", 1700, 150)); // just wide enough for the banner
    }

    [Fact]
    public void Drop_InFreeSpace()
    {
        const string text = "blocks=Hero:30+66;Installed:30+66;Tune:30+66;GameNews:30+66";
        Assert.Equal(SpotlightDrop.Free, Drop(text, With("GameNews"), "GameNews", 200, 100)?.Item1);
        Assert.Equal(SpotlightDrop.Free, Drop(text, With("GameNews"), "GameNews", 200, 880)?.Item1);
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

    [Fact]
    public void Games_CannotBeHiddenViaSavedText_AndRoundTripsWhenPlaced()
    {
        var layout = SpotlightPageLayout.Parse("blocks=Hero:0+96;Games:0+24;Installed:24+72;Tune:24+72|hidden=Games,Hero,Tune");
        Assert.DoesNotContain(SpotlightPageLayout.Games, layout.Hidden);
        Assert.DoesNotContain(SpotlightPageLayout.Hero, layout.Hidden);
        Assert.Contains(SpotlightPageLayout.Tune, layout.Hidden);

        var reparsed = SpotlightPageLayout.Parse(layout.ToString());
        Assert.Equal((0, 24), (reparsed.Find(SpotlightPageLayout.Games).X, reparsed.Find(SpotlightPageLayout.Games).W));
    }

    [Fact]
    public void SavedSpotlightLayouts_RoundTripsSaveOverwriteAndRemove()
    {
        var list = new List<SavedSpotlightLayout>();
        Assert.True(SavedSpotlightLayouts.Save(list, new SavedSpotlightLayout
        {
            Name = "  Full   Banner  ",
            PageLayout = "blocks=Hero:0+96;Games:0+24;Installed:24+72;Tune:24+72",
            ListPosition = nameof(SpotlightListPosition.Page),
            InlineComponents = true,
            FiltersAlwaysVisible = true,
        }));
        Assert.Single(list);
        Assert.Equal("Full Banner", list[0].Name);

        // Overwrite case-insensitively without duplicating
        Assert.True(SavedSpotlightLayouts.Save(list, new SavedSpotlightLayout
        {
            Name = "full banner",
            PageLayout = "blocks=Hero:0+96;Games:72+24;Installed:0+72;Tune:0+72",
            ListPosition = nameof(SpotlightListPosition.Page),
        }));
        Assert.Single(list);

        var reloaded = SavedSpotlightLayouts.Parse(SavedSpotlightLayouts.Serialize(list));
        Assert.Single(reloaded);
        Assert.Equal("blocks=Hero:0+96;Games:72+24;Installed:0+72;Tune:0+72", reloaded[0].PageLayout);
        Assert.True(SavedSpotlightLayouts.Remove(reloaded, "FULL BANNER"));
        Assert.Empty(reloaded);
    }

    [Fact]
    public void NextSection_PrefersAlignedNeighbour_AndFallsBackToStaggeredBespokeBlock()
    {
        // Column 1 has top block (0..200). Column 2 only has a staggered block lower down (260..460).
        var from = new Windows.Foundation.Rect(0, 0, 300, 200);
        var staggeredRight = new Windows.Foundation.Rect(320, 260, 300, 200);
        var alignedRight = new Windows.Foundation.Rect(640, 40, 300, 200);

        // When only a staggered block exists to the right, pass 2 still reaches it (no dead end)
        Assert.Equal(0, SpotlightBlockMath.NextSection(new[] { staggeredRight }, from, dx: 1, dy: 0));

        // When an aligned block also exists to the right, pass 1 prefers the aligned one
        Assert.Equal(1, SpotlightBlockMath.NextSection(new[] { staggeredRight, alignedRight }, from, dx: 1, dy: 0));
    }

    [Fact]
    public void ReadingOrder_OrdersTopToBottomBands_LeftToRight()
    {
        var shown = new List<SpotlightBlockMath.Block>
        {
            new("News", new Windows.Foundation.Rect(700, 20, 300, 300), 68, 28),
            new("Tune", new Windows.Foundation.Rect(0, 420, 680, 200), 0, 68),
            new("Hero", new Windows.Foundation.Rect(0, 0, 680, 220), 0, 68),
            new("Installed", new Windows.Foundation.Rect(0, 240, 680, 160), 0, 68),
            new("Notes", new Windows.Foundation.Rect(700, 340, 300, 260), 68, 28),
        };

        var order = SpotlightBlockMath.ReadingOrder(shown);
        Assert.Equal(new[] { "Hero", "News", "Installed", "Notes", "Tune" }, order);
    }
}
