using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public class LastPlayedGroupsTests
{
    private static readonly DateTime Now = new(2026, 12, 14, 9, 30, 0, DateTimeKind.Local);

    private static LastPlayedGroup At(DateTime local) => LastPlayedGroups.For(local.ToUniversalTime(), Now);

    [Fact]
    public void For_UsesTheCalendarDayAndTheLast7And30Days()
    {
        Assert.Equal(LastPlayedGroup.Today, At(Now));
        Assert.Equal(LastPlayedGroup.Today, At(Now.Date));
        Assert.Equal(LastPlayedGroup.Week, At(Now.Date.AddMinutes(-1)));  // yesterday, though under 10 hours ago
        Assert.Equal(LastPlayedGroup.Week, At(Now.Date.AddDays(-6)));
        Assert.Equal(LastPlayedGroup.Month, At(Now.Date.AddDays(-7)));
        Assert.Equal(LastPlayedGroup.Month, At(Now.Date.AddDays(-29)));
        Assert.Equal(LastPlayedGroup.Earlier, At(Now.Date.AddDays(-30)));
        Assert.Equal(LastPlayedGroup.Never, LastPlayedGroups.For(null, Now));
    }

    [Fact]
    public void For_AClockThatIsAhead_CountsAsToday() => Assert.Equal(LastPlayedGroup.Today, At(Now.AddDays(2)));

    [Fact]
    public void Split_LeavesOutEmptyGroups_AndKeepsTheOrder()
    {
        var times = new Dictionary<string, DateTime?>
        {
            ["b"] = Now.ToUniversalTime(), ["a"] = Now.ToUniversalTime().AddMinutes(-5),
            ["old"] = Now.ToUniversalTime().AddYears(-1), ["x"] = null, ["c"] = null,
        };
        var groups = LastPlayedGroups.Split(times.Keys, k => times[k], Now);
        Assert.Equal(new[] { LastPlayedGroup.Today, LastPlayedGroup.Earlier, LastPlayedGroup.Never }, groups.Select(g => g.Group));
        Assert.Equal(new[] { "b", "a" }, groups[0].Items);
        Assert.Equal(new[] { "x", "c" }, groups[2].Items);
        Assert.Empty(LastPlayedGroups.Split(Array.Empty<string>(), _ => null, Now));
    }
}
