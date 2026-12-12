using System.Globalization;
using System.Text;
using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public class TimeToBeatTests
{
    private static TimeToBeatService.Data Load(string games) =>
        TimeToBeatService.Data.Parse(new MemoryStream(Encoding.UTF8.GetBytes("{\"version\":1,\"games\":[" + games + "]}")));

    private static readonly TimeToBeatService.Data Sample = Load("""
        ["Control",810,1278,1866,17,[870780,1234],"control"],
        ["Abzu",0,126,216,11,[],"abzu"],
        ["Prey",930,1728,2232,9,[480490],"prey--1"],
        ["Diablo",360,420,480,1,[],"diablo"],
        ["Diablo",600,700,800,5,[],"diablo--1"],
        ["Nothing known",0,0,0,3,[5],"nothing"]
        """);

    [Fact]
    public void Found_by_AppID_even_under_another_name() => Assert.Equal(810, Sample.Find("Control Ultimate Edition", 870780)?.Main);

    [Theory]
    [InlineData("ABZÛ")]
    [InlineData("ABZU™")]
    [InlineData("Abzu - Windows")]
    [InlineData("Abzu Demo")]
    public void Found_by_name(string name) => Assert.Equal(126, Sample.Find(name, null)?.Extras);

    [Fact]
    public void A_same_named_game_with_another_AppID_isnt_used()
    {
        Assert.Null(Sample.Find("Prey", 3970)); // the 2006 one
        Assert.Equal(930, Sample.Find("Prey", null)?.Main);
        Assert.Equal(126, Sample.Find("ABZU", 384190)?.Extras); // IGDB lists no AppID for it
    }

    [Fact]
    public void Of_two_with_one_name_the_one_with_more_players_wins() => Assert.Equal(600, Sample.Find("Diablo", null)?.Main);

    [Fact]
    public void Games_without_any_time_are_left_out()
    {
        Assert.Null(Sample.Find("Nothing known", 5));
        Assert.Equal(5, Sample.Count);
    }

    [Fact]
    public void Only_plain_page_names_become_links()
    {
        Assert.Equal("https://www.igdb.com/games/prey--1", Sample.Find("Prey", 480490)!.Url);
        Assert.Null(new TimeToBeat("x", 1, 1, 1, 1, "../evil?x").Url);
        Assert.Null(new TimeToBeat("x", 1, 1, 1, 1, "").Url);
    }

    [Theory]
    [InlineData(45, "45 min")]
    [InlineData(60, "1 h")]
    [InlineData(275, "4.5 h")]
    [InlineData(599, "10 h")]
    [InlineData(2256, "38 h")]
    [InlineData(46200, "770 h")]
    public void Times_are_shown_roughly(int minutes, string text)
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            Assert.Equal(text, TimeToBeatService.Format(minutes));
        }
        finally { CultureInfo.CurrentCulture = before; }
    }

    [Fact]
    public void The_command_gives_unknown_times_as_null()
    {
        var found = ControlCommands.TimeToBeatJson("ABZU", "Epic", Sample.Find("ABZU", null), 0);
        Assert.Null(found["mainMinutes"]);
        Assert.Equal(126, (int)found["extrasMinutes"]!);
        Assert.Equal(11, (int)found["players"]!);
        var none = ControlCommands.TimeToBeatJson("Nope", "Steam", null, 90);
        Assert.False((bool)none["found"]!);
        Assert.Equal(90, (int)none["playedMinutes"]!);
    }
}
