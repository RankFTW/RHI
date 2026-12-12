using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public class SectionScalesTests
{
    [Fact]
    public void Sizes_survive_saving_and_100_percent_isnt_saved()
    {
        var s = new SectionScales();
        s.Set(SectionScales.Page("Spotlight"), 120);
        s.Set(SectionScales.SpotlightList, 70);
        s.Set(SectionScales.Panel, 100);
        Assert.Equal("List.Spotlight=70;Page.Spotlight=120", s.ToString());
        var back = SectionScales.Parse(s.ToString());
        Assert.Equal(120, back.Percent("Page.Spotlight"));
        Assert.Equal(0.7, back.Factor(SectionScales.SpotlightList), 6);
        Assert.Equal(100, back.Percent(SectionScales.Panel));
        Assert.Equal(100, back.Percent(SectionScales.Page("Tabs")));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(";;=;x;y=abc;=50")]
    public void Unreadable_parts_are_ignored(string? saved) => Assert.False(SectionScales.Parse(saved).Any);

    [Fact]
    public void Sizes_stay_within_the_limits()
    {
        var s = SectionScales.Parse("Footer=5;Panel=900");
        Assert.Equal(SectionScales.Min, s.Percent(SectionScales.Footer));
        Assert.Equal(SectionScales.Max, s.Percent(SectionScales.Panel));
    }

    [Theory]
    [InlineData(100, true, 105)]
    [InlineData(100, false, 95)]
    [InlineData(103, true, 105)]
    [InlineData(103, false, 100)]
    [InlineData(200, true, 200)]
    [InlineData(50, false, 50)]
    public void The_wheel_goes_in_steps_of_5(int now, bool up, int next) => Assert.Equal(next, SectionScales.Next(now, up));
}

public class SpotlightCardsLayoutTests
{
    private const double Page = 1600, MinPage = 720;

    private static SpotlightCardsLayout.Placement Arrange(double available, SpotlightPageAlign align, double width = 0) =>
        SpotlightCardsLayout.Arrange(available, Page, width, align, MinPage);

    [Fact]
    public void Page_on_the_left_has_the_cards_on_its_right()
    {
        var p = Arrange(3000, SpotlightPageAlign.Left);
        Assert.True(p is { Beside: true, CardsLeft: false, PageX: 0, PageWidth: Page, CardsX: Page });
        Assert.Equal(SpotlightCardsLayout.AutoMax, p.CardsWidth);
    }

    [Fact]
    public void Page_on_the_right_has_the_cards_on_its_left()
    {
        var p = Arrange(3000, SpotlightPageAlign.Right);
        Assert.True(p is { Beside: true, CardsLeft: true });
        Assert.Equal(3000, p.PageX + p.PageWidth);
        Assert.Equal(p.PageX, p.CardsX + p.CardsWidth);
    }

    [Fact]
    public void Centred_puts_the_two_in_the_middle_together()
    {
        var p = Arrange(3000, SpotlightPageAlign.Center);
        Assert.False(p.CardsLeft);
        double left = p.PageX, right = 3000 - (p.CardsX + p.CardsWidth + SpotlightCardsLayout.Edge);
        Assert.Equal(left, right, 0);
    }

    [Theory]
    [InlineData(1051, false)]
    [InlineData(1052, true)] // 720 + 300 + 32
    public void A_narrow_window_has_them_under_the_tiles(double available, bool beside) =>
        Assert.Equal(beside, Arrange(available, SpotlightPageAlign.Center, 500).Beside);

    [Theory]
    [InlineData(1100)]
    [InlineData(1500)]
    [InlineData(2200)]
    [InlineData(5000)]
    public void Nothing_overlaps_or_leaves_the_window(double available)
    {
        foreach (var align in Enum.GetValues<SpotlightPageAlign>())
            foreach (var width in new double[] { 0, 300, 700, 1400 })
            {
                var p = Arrange(available, align, width);
                Assert.True(p.PageWidth is >= MinPage and <= Page);
                Assert.True(p.CardsWidth >= SpotlightCardsLayout.MinWidth);
                Assert.True(p.PageX >= 0 && p.CardsX >= 0);
                if (p.CardsLeft) Assert.True(p.CardsX + p.CardsWidth <= p.PageX);
                else Assert.True(p.PageX + p.PageWidth <= p.CardsX);
                Assert.True(Math.Max(p.PageX + p.PageWidth, p.CardsX + p.CardsWidth) <= available);
            }
    }

    [Fact]
    public void Saved_cards_are_read_back_without_repeats() =>
        Assert.Equal(new[] { "Achievements", "Other" }, SpotlightCardsLayout.Parse(" Achievements,,Other,achievements"));
}
