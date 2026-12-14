using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public class SpotlightListLayoutTests
{
    private const double Slot = 128; // default cover (120) + margins

    [Fact]
    public void Width_HoldsWholeColumns()
    {
        for (int c = 3; c <= SpotlightListLayout.MaxColumns; c++)
        {
            double w = SpotlightListLayout.WidthFor(c, Slot);
            Assert.True(w >= c * Slot + SpotlightListLayout.PadLeft);
            Assert.True(w < (c + 1) * Slot + SpotlightListLayout.PadLeft);
            Assert.Equal(c, SpotlightListLayout.ColumnsAt(w, Slot));
        }
    }

    [Theory]
    [InlineData(80)]
    [InlineData(98)]
    [InlineData(128)]
    [InlineData(188)]
    [InlineData(248)]
    public void Columns_KeepThePageItsRoom_AtEveryCoverSize(double slot)
    {
        for (double window = 1100; window <= 3840; window += 37)
            for (int wanted = 1; wanted <= SpotlightListLayout.MaxColumns; wanted++)
            {
                int c = SpotlightListLayout.ColumnsFor(wanted, window, slot);
                Assert.InRange(c, 1, SpotlightListLayout.MaxColumns);
                Assert.True(window - SpotlightListLayout.WidthFor(c, slot) >= SpotlightListLayout.MinPageWidth - 1,
                    $"{c} columns of {slot} in {window}");
            }
    }

    [Fact]
    public void Columns_SavedNumberIsUsedWhenItFits()
    {
        Assert.Equal(5, SpotlightListLayout.ColumnsFor(5, 3440, Slot));
        Assert.Equal(3, SpotlightListLayout.ColumnsFor(5, 1200, Slot));
        Assert.Equal(7, SpotlightListLayout.ColumnsFor(7, 0, Slot)); // window not measured yet
    }

    // 11 covers, 4 side by side: 0-3 / 4-7 / 8-10
    [Theory]
    [InlineData(0, 1, 0, 1)]
    [InlineData(3, 1, 0, null)]   // right edge
    [InlineData(4, -1, 0, null)]  // left edge
    [InlineData(10, 1, 0, null)]  // last cover
    [InlineData(1, 0, -1, null)]  // top row
    [InlineData(5, 0, -1, 1)]
    [InlineData(5, 0, 1, 9)]
    [InlineData(7, 0, 1, 10)]     // shorter last row: its last cover
    [InlineData(9, 0, 1, null)]   // bottom row
    [InlineData(-1, 1, 0, 0)]     // nothing selected
    public void Step_MovesInTheGrid(int from, int dx, int dy, int? expected) =>
        Assert.Equal(expected, SpotlightListLayout.Step(from, new[] { 11 }, 4, dx, dy));

    [Fact]
    public void Step_EmptyList_GoesNowhere() => Assert.Null(SpotlightListLayout.Step(0, new[] { 0 }, 4, 1, 0));

    // Headings, 4 side by side: 0-1 | 2 | 3-6 / 7-8 | 9-11
    private static readonly int[] Groups = { 2, 1, 6, 3 };

    [Theory]
    [InlineData(0, 1, 0, 1)]
    [InlineData(1, 1, 0, null)]   // end of a short row
    [InlineData(2, -1, 0, null)]
    [InlineData(2, 1, 0, null)]
    [InlineData(1, 0, 1, 2)]      // no cover straight below: the row's last one
    [InlineData(2, 0, 1, 3)]
    [InlineData(6, 0, 1, 8)]
    [InlineData(4, 0, 1, 8)]
    [InlineData(8, 0, 1, 10)]
    [InlineData(11, 0, 1, null)]  // bottom row
    [InlineData(11, 0, -1, 8)]
    [InlineData(9, 0, -1, 7)]
    [InlineData(7, 0, -1, 3)]
    [InlineData(6, 0, -1, 2)]
    [InlineData(2, 0, -1, 0)]
    [InlineData(1, 0, -1, null)]  // top row
    public void Step_WithHeadings(int from, int dx, int dy, int? expected) =>
        Assert.Equal(expected, SpotlightListLayout.Step(from, Groups, 4, dx, dy));

    [Theory]
    [InlineData(0, 30)]
    [InlineData(1, 30)]
    [InlineData(2, 160)]
    [InlineData(3, 290)]
    [InlineData(7, 390)]
    [InlineData(11, 520)]
    public void RowTop_CountsRowsAndHeadings(int index, double expected) =>
        Assert.Equal(expected, SpotlightListLayout.RowTop(index, Groups, 4, 100, 30));

    [Fact]
    public void RowTop_WithoutHeadings_IsTheRow() => Assert.Equal(200, SpotlightListLayout.RowTop(9, new[] { 11 }, 4, 100, 0));

    [Theory]
    [InlineData(null, false, SpotlightListPosition.Top)]
    [InlineData(null, true, SpotlightListPosition.Bottom)] // settings from before the side positions
    [InlineData("Left", true, SpotlightListPosition.Left)]
    [InlineData("right", false, SpotlightListPosition.Right)]
    [InlineData("9", false, SpotlightListPosition.Top)]
    [InlineData("rubbish", true, SpotlightListPosition.Bottom)]
    public void Position_IsReadFromOldAndNewSettings(string? saved, bool oldBottom, SpotlightListPosition expected) =>
        Assert.Equal(expected, SpotlightListLayout.ParsePosition(saved, oldBottom));

    [Theory]
    [InlineData(null, SpotlightPageAlign.Center)]
    [InlineData("Right", SpotlightPageAlign.Right)]
    [InlineData("x", SpotlightPageAlign.Center)]
    public void Align_IsRead(string? saved, SpotlightPageAlign expected) =>
        Assert.Equal(expected, SpotlightListLayout.ParseAlign(saved));
}
