using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>Game list sort button: Steam LastPlayed parsing and the three orders (FilterViewModel.SortGames).</summary>
public class GameSortTests
{
    private const string LocalConfig =
        "\"UserLocalConfigStore\"\n{\n\t\"Software\"\n\t{\n\t\t\"Valve\"\n\t\t{\n\t\t\t\"Steam\"\n\t\t\t{\n" +
        "\t\t\t\t\"apps\"\n\t\t\t\t{\n" +
        "\t\t\t\t\t\"440\"\n\t\t\t\t\t{\n\t\t\t\t\t\t\"LastPlayed\"\t\t\"1700000000\"\n\t\t\t\t\t\t\"Playtime\"\t\t\"120\"\n" +
        "\t\t\t\t\t\t\"cloud\"\n\t\t\t\t\t\t{\n\t\t\t\t\t\t\t\"LastPlayed\"\t\t\"5\"\n\t\t\t\t\t\t}\n\t\t\t\t\t}\n" +
        "\t\t\t\t\t\"570\"\n\t\t\t\t\t{\n\t\t\t\t\t\t\"Playtime\"\t\t\"3\"\n\t\t\t\t\t}\n" +
        "\t\t\t\t\t\"730\"\n\t\t\t\t\t{\n\t\t\t\t\t\t\"LastPlayed\"\t\t\"1710000000\"\n\t\t\t\t\t}\n" +
        "\t\t\t\t}\n\t\t\t\t\"LastPlayed\"\t\t\"999\"\n\t\t\t}\n\t\t}\n\t}\n}\n";

    [Fact]
    public void ParseAllLastPlayed_ReadsOnlyEachAppsOwnValue()
    {
        var map = SteamPlaytimeService.ParseAllLastPlayed(LocalConfig);
        Assert.Equal(2, map.Count);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1700000000).UtcDateTime, map[440]); // not the nested "cloud" one
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1710000000).UtcDateTime, map[730]);
        Assert.False(map.ContainsKey(570));
    }

    [Fact]
    public void ParseAllLastPlayed_NoAppsBlock_Empty()
        => Assert.Empty(SteamPlaytimeService.ParseAllLastPlayed("\"UserLocalConfigStore\" { }"));

    private static List<GameCardViewModel> Cards() => new()
    {
        new GameCardViewModel { GameName = "Alpha", Source = "Steam" },
        new GameCardViewModel { GameName = "Bravo", Source = "Epic" },
        new GameCardViewModel { GameName = "Charlie", Source = "" },
        new GameCardViewModel { GameName = "Delta", Source = "Epic" },
    };

    [Fact]
    public void SortGames_Name_KeepsAToZ()
        => Assert.Equal(new[] { "Alpha", "Bravo", "Charlie", "Delta" },
            FilterViewModel.SortGames(Cards(), "Name", _ => null).Select(c => c.GameName));

    [Fact]
    public void SortGames_LastPlayed_NewestFirst_NeverPlayedAfterAToZ()
    {
        var times = new Dictionary<string, DateTime>
        {
            ["Delta"] = new DateTime(2026, 12, 1),
            ["Bravo"] = new DateTime(2026, 12, 4),
        };
        var order = FilterViewModel.SortGames(Cards(), "LastPlayed",
            c => times.TryGetValue(c.GameName, out var t) ? t : null).Select(c => c.GameName);
        Assert.Equal(new[] { "Bravo", "Delta", "Alpha", "Charlie" }, order);
    }

    [Fact]
    public void SortGames_Platform_StoreAToZ_NoStoreLast()
        => Assert.Equal(new[] { "Bravo", "Delta", "Alpha", "Charlie" },
            FilterViewModel.SortGames(Cards(), "Platform", _ => null).Select(c => c.GameName));
}
