using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>Store platform suffixes stripped for name lookups (artwork, PCGamingWiki data).</summary>
public class StoreNameSuffixTests
{
    [Theory]
    [InlineData("Banishers: Ghosts of New Eden - Windows", "Banishers: Ghosts of New Eden")]
    [InlineData("Some Game (Windows)", "Some Game")]
    [InlineData("Some Game (Windows 10)", "Some Game")]
    [InlineData("Some Game (Win10)", "Some Game")]
    [InlineData("Some Game (PC)", "Some Game")]
    [InlineData("Some Game [PC]", "Some Game")]
    [InlineData("Goat Simulator 3 PC", "Goat Simulator 3")]
    [InlineData("Some Game for Windows", "Some Game")]
    [InlineData("Some Game for Windows 10", "Some Game")]
    [InlineData("Some Game – PC", "Some Game")]
    [InlineData("Some Game Windows 10", "Some Game")]
    [InlineData("Some Game (Microsoft Store Edition)", "Some Game")]
    [InlineData("NBA 2K27 (Windows PC)", "NBA 2K27")]
    [InlineData("Dead by Daylight Windows", "Dead by Daylight")]
    [InlineData("SUPERHOT WINDOWS 10", "SUPERHOT")]
    [InlineData("Some Game Windows PC", "Some Game")]
    public void StripPlatform_RemovesTrailingPlatform(string name, string expected) =>
        Assert.Equal(expected, StoreNameSuffix.StripPlatform(name));

    [Theory]
    [InlineData("Banishers: Ghosts of New Eden")]
    [InlineData("Windows")]                         // nothing left: keep
    [InlineData("Microsoft Flight Simulator 2024")]
    [InlineData("Half-Life 2")]
    [InlineData("Windows 98 Simulator")]            // platform word not at the end
    [InlineData("PC Building Simulator")]
    [InlineData("Arc Pc")]                          // bare "PC" only in capitals
    [InlineData("")]
    [InlineData(null)]
    public void StripPlatform_LeavesOtherNames(string? name) =>
        Assert.Null(StoreNameSuffix.StripPlatform(name));

    [Theory]
    [InlineData("Hela: Of Mice & Magic Demo", "Hela: Of Mice & Magic")]
    [InlineData("Some Game (Demo)", "Some Game")]
    [InlineData("Some Game - Demo (PC)", "Some Game")]
    [InlineData("Some Game Playtest", "Some Game")]
    public void StripTrial_RemovesDemoAndPlaytest(string name, string expected) =>
        Assert.Equal(expected, StoreNameSuffix.StripTrial(name));

    [Theory]
    [InlineData("Demonologist")]
    [InlineData("Some Game")]
    public void StripTrial_LeavesOtherNames(string name) =>
        Assert.Null(StoreNameSuffix.StripTrial(name));

    [Theory]
    [InlineData("Dishonored Definitive Edition", "Dishonored")]
    [InlineData("NBA 2K26 Standard Edition", "NBA 2K26")]
    [InlineData("Some Game - Game of the Year Edition", "Some Game")]
    [InlineData("Some Game: Deluxe Edition", "Some Game")]
    public void StripEdition_RemovesEditionName(string name, string expected) =>
        Assert.Equal(expected, StoreNameSuffix.StripEdition(name));

    [Theory]
    [InlineData("Some Game")]
    [InlineData("Definitive Edition")]   // nothing left: keep
    [InlineData("Special Edition Racer")]
    public void StripEdition_LeavesOtherNames(string name) =>
        Assert.Null(StoreNameSuffix.StripEdition(name));

    [Fact]
    public void PcgwLookup_FindsMicrosoftStoreNames()
    {
        var data = new PcgwCentralData();
        foreach (var t in new[] { "Dishonored", "Mafia: Definitive Edition", "NBA 2K26", "Resident Evil 3 (2020)",
                                  "Resident Evil 3: Nemesis", "Prey (2006)", "Prey (2017)", "Dead by Daylight" })
            data.Games[t] = new PcgwCentralEntry();

        Assert.Equal("Dishonored", data.TryLookup("Dishonored® Definitive Edition (PC)", null).PageTitle);
        Assert.Equal("Mafia: Definitive Edition", data.TryLookup("Mafia: Definitive Edition (Windows PC)", null).PageTitle);
        Assert.Equal("NBA 2K26", data.TryLookup("NBA 2K26 Standard Edition (Windows PC)", null).PageTitle);
        Assert.Equal("Resident Evil 3 (2020)", data.TryLookup("RESIDENT EVIL 3 for Windows", null).PageTitle);
        Assert.Equal("Dead by Daylight", data.TryLookup("Dead by Daylight Windows", null).PageTitle);
        Assert.Null(data.TryLookup("Prey (Windows)", null).PageTitle); // two years: no guess
    }

    [Fact]
    public void PcgwLookup_SteamAppIdPicksTheRemakeOverTheSameNamedOriginal()
    {
        var data = new PcgwCentralData();
        void Add(string title, int appId)
        {
            data.Games[title] = new PcgwCentralEntry { SteamAppId = appId };
            if (appId > 0) data.AppIdIndex[appId] = title;
        }
        Add("Dead Space", 17470);
        Add("Dead Space (2023)", 1693980);
        Add("Resident Evil 4", 0); // the original's page has no AppID
        Add("Resident Evil 4 (2023)", 2050650);

        Assert.Equal("Dead Space (2023)", data.TryLookup("Dead Space", 1693980).PageTitle);
        Assert.Equal("Dead Space", data.TryLookup("Dead Space", 17470).PageTitle);
        Assert.Equal("Dead Space", data.TryLookup("Dead Space", null).PageTitle);
        Assert.Equal("Dead Space", data.TryLookup("Dead Space", 999).PageTitle); // AppID not on PCGamingWiki: by name
        Assert.Equal("Resident Evil 4 (2023)", data.TryLookup("Resident Evil 4", 2050650).PageTitle);
    }

    [Fact]
    public void PcgwLookup_IgnoresPunctuationWhenUnambiguous()
    {
        var data = new PcgwCentralData();
        foreach (var t in new[] { "Assassin’s Creed: Black Flag Resynced", "Black Smith", "Blacksmith" })
            data.Games[t] = new PcgwCentralEntry();

        Assert.Equal("Assassin’s Creed: Black Flag Resynced",
            data.TryLookup("Assassin's Creed Black Flag Resynced", null).PageTitle);
        Assert.Null(data.TryLookup("Black-Smith", null).PageTitle); // two titles share the key: no guess
    }
}
