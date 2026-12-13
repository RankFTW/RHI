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
    [Fact]
    public void Saved_cards_are_read_back_without_repeats() =>
        Assert.Equal(new[] { "Achievements", "Other" }, SpotlightCardsLayout.Parse(" Achievements,,Other,achievements"));
}
