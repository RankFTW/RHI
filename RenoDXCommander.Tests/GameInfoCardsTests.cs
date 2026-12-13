// GameInfoCardsTests.cs -- what's behind Spotlight's Play activity, Recent changes, News and About cards.

using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public class GameInfoCardsTests
{
    private static readonly DateTime Noon = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    // ── Play sessions ─────────────────────────────────────────────────────────

    [Fact]
    public void Minutes_JoinOneSession_UntilALongBreak()
    {
        var list = new List<PlaySession>();
        for (int i = 1; i <= 30; i++) PlaySessionStore.Extend(list, Noon.AddMinutes(i), Minute);
        PlaySessionStore.Extend(list, Noon.AddMinutes(40), Minute); // a short break
        Assert.Equal((Noon, Noon.AddMinutes(40), 31 * 60L), (list.Single().Start, list[0].End, list[0].Seconds));
        PlaySessionStore.Extend(list, Noon.AddMinutes(70), Minute);
        Assert.Equal(2, list.Count);
    }

    [Fact]
    public void PerDay_SplitsASessionOverMidnight()
    {
        var sessions = new[]
        {
            new PlaySession { Start = Noon.Date.AddHours(23), End = Noon.Date.AddHours(25), Seconds = 7200 },
            new PlaySession { Start = Noon.AddDays(-40), End = Noon.AddDays(-40), Seconds = 600 }, // before the first day
        };
        var days = PlaySessionStore.PerDay(sessions, new DateOnly(2026, 12, 9), 3, TimeZoneInfo.Utc);
        Assert.Equal(new long[] { 0, 3600, 3600 }, days);
    }

    private static Dictionary<int, SteamPlaytimeService.AppTimes> Apps(int minutes, DateTime last) => new() { [10] = new(minutes, last) };

    [Fact]
    public void Steam_FirstLookOnlyRemembers_ThenGrowthIsASession()
    {
        var data = new PlaySessionStore.Data();
        Assert.Equal(0, PlaySessionStore.SyncSteam(data, Apps(500, Noon), Noon.AddHours(1)));
        Assert.Equal(0, PlaySessionStore.SyncSteam(data, Apps(503, Noon.AddHours(2)), Noon.AddHours(2))); // too little
        Assert.Equal(1, PlaySessionStore.SyncSteam(data, Apps(593, Noon.AddHours(20)), Noon.AddHours(24)));
        var session = PlaySessionStore.Merge(null, data.Steam[10]).Single();
        Assert.Equal((90 * 60L, Noon.AddHours(20), true), (session.Seconds, session.End, session.FromSteam));
    }

    [Fact]
    public void Steam_WhatRhiCountedItself_IsntShownTwice()
    {
        var own = new List<PlaySession> { new() { Start = Noon, End = Noon.AddHours(1), Seconds = 3600 } };
        var data = new PlaySessionStore.Data { SteamCheckedUtc = Noon.AddHours(3), SteamMinutes = { [10] = 500 } };
        // Steam wrote its total hours after the game was closed, and after RHI's last look
        Assert.Equal(1, PlaySessionStore.SyncSteam(data, Apps(562, Noon.AddHours(1)), Noon.AddHours(3.25)));
        Assert.False(Assert.Single(PlaySessionStore.Merge(own, data.Steam[10])).FromSteam);
        Assert.True(Assert.Single(PlaySessionStore.Merge(null, data.Steam[10])).FromSteam);
    }

    [Fact]
    public void Steam_OldGameThatOnlyTurnsUpNow_IsntASession()
    {
        var data = new PlaySessionStore.Data { SteamCheckedUtc = Noon };
        Assert.Equal(0, PlaySessionStore.SyncSteam(data, Apps(9000, Noon.AddDays(-300)), Noon.AddHours(1)));
        var fresh = new PlaySessionStore.Data { SteamCheckedUtc = Noon };
        Assert.Equal(1, PlaySessionStore.SyncSteam(fresh, Apps(40, Noon.AddMinutes(50)), Noon.AddHours(1)));
    }

    [Fact]
    public void SteamTimes_AreReadInEitherOrder()
    {
        const string vdf = """
            "UserLocalConfigStore" { "Software" { "Valve" { "Steam" { "apps" {
              "10" { "LastPlayed" "1700000000" "Playtime" "75" "cloud" { "Playtime" "9" } }
              "20" { "Playtime" "5" "LastPlayed" "1700000100" }
              "30" { "Playtime" "3" }
            } } } } }
            """;
        var apps = SteamPlaytimeService.ParseAllApps(vdf);
        Assert.Equal(75, apps[10].Minutes);
        Assert.Equal((5, DateTimeOffset.FromUnixTimeSeconds(1700000100).UtcDateTime), (apps[20].Minutes, apps[20].LastPlayed!.Value));
        Assert.Null(apps[30].LastPlayed);
        Assert.Equal(new[] { 10, 20 }, SteamPlaytimeService.ParseAllLastPlayed(vdf).Keys.Order());
    }

    // ── Recent changes ────────────────────────────────────────────────────────

    private sealed class Game
    {
        private readonly GameChangeLog.Entry _entry = new();
        private readonly HashSet<string> _missing = new();
        private bool _first = true;

        public List<GameChange> Look(Dictionary<string, string>? managed = null, Dictionary<string, string>? files = null)
        {
            var changes = GameChangeLog.Compare(_entry, new("G|Steam", managed ?? new(), files ?? new()), _first, Noon, _missing.Add, _missing.Remove, out _);
            _first = false;
            return changes;
        }
    }

    [Fact]
    public void Changes_InstalledUpdatedAndRemoved()
    {
        var game = new Game();
        Assert.Empty(game.Look(new() { ["ReShade"] = "6.5" })); // what was there before isn't news
        Assert.Equal(new GameChange(Noon, "OptiScaler", null, "0.9"), game.Look(new() { ["ReShade"] = "6.5", ["OptiScaler"] = "0.9" }).Single());
        Assert.Equal(new GameChange(Noon, "ReShade", "6.5", "6.6"), game.Look(new() { ["ReShade"] = "6.6", ["OptiScaler"] = "0.9" }).Single());
        Assert.Empty(game.Look(new() { ["ReShade"] = "6.6" })); // gone for a moment, or for good?
        Assert.Equal(new GameChange(Noon, "OptiScaler", "0.9", null), game.Look(new() { ["ReShade"] = "6.6" }).Single());
        Assert.Empty(game.Look(new() { ["ReShade"] = "6.6" }));
    }

    [Fact]
    public void Changes_BackAfterAMoment_OrUnknownVersion_IsNoChange()
    {
        var game = new Game();
        game.Look(new() { ["RenoDX"] = "1.0" });
        Assert.Empty(game.Look());
        Assert.Empty(game.Look(new() { ["RenoDX"] = GameChangeLog.Unknown }));
        Assert.Empty(game.Look());
        Assert.Empty(game.Look(new() { ["RenoDX"] = "1.0" }));
    }

    [Fact]
    public void Changes_FilesOnlyCountWhenTheirVersionChanges()
    {
        var game = new Game();
        game.Look();
        Assert.Empty(game.Look(files: new() { [GameChangeLog.Game] = "100", ["Streamline"] = "2.1" })); // found late
        Assert.Empty(game.Look());
        Assert.Empty(game.Look());
        Assert.Equal(new GameChange(Noon, GameChangeLog.Game, "100", "101"), game.Look(files: new() { [GameChangeLog.Game] = "101" }).Single());
    }

    [Theory]
    [InlineData("310.2.1", "310.10.0", true)]
    [InlineData("6.6.0", "6.5.1", false)]
    [InlineData("1.0", "1.0.1", false)]
    [InlineData("nightly", "6.5", false)]
    public void OlderVersions(string version, string than, bool older) => Assert.Equal(older, GameChangeLog.IsOlder(version, than));

    [Fact]
    public void Builds_AreReadFromTheStoresFiles()
    {
        Assert.Equal("123456", GameChangeLog.ParseSteamBuild("\"AppState\"\n{\n\t\"appid\"\t\t\"10\"\n\t\"buildid\"\t\t\"123456\"\n\t\"TargetBuildID\"\t\t\"0\"\n}"));
        Assert.Null(GameChangeLog.ParseSteamBuild("\"buildid\" \"0\""));
        const string epic = """
            {"version":1,"entries":2}
            {"complete":true,"artifactId":"abc","version":"1.0"}
            {"complete":true,"artifactId":"abc","version":"1.1"}
            {"complete":false,"artifactId":"abc","version":"1.2"}
            {"complete":true,"artifactId":"abc
            """;
        Assert.Equal("1.1", GameDetectionService.ParseEpicV2Version(epic, "abc"));
        Assert.Equal("1.2.3.0", GameChangeLog.ParseXboxVersion("<Game configVersion=\"1\"><Identity Name=\"A.B\" Publisher=\"CN=x\" Version=\"1.2.3.0\"/></Game>"));
    }

    // ── Steam ─────────────────────────────────────────────────────────────────

    [Fact]
    public void Search_TakesOnlyTheSameName()
    {
        const string json = """{"total":3,"items":[{"type":"app","name":"Control Soundtrack","id":1},{"type":"sub","name":"Control","id":2},{"type":"app","name":"Control™","id":3}]}""";
        Assert.Equal(3, SteamGameInfoService.MatchSearch(json, "Control"));
        Assert.Equal(0, SteamGameInfoService.MatchSearch(json, "Control 2"));
        Assert.Equal(0, SteamGameInfoService.MatchSearch("not json", "Control"));
    }

    [Fact]
    public void News_IsPlainText_AndOnlyFromSteam()
    {
        const string json = """
            {"appnews":{"appid":10,"newsitems":[
              {"title":"Old","url":"https://steamstore-a.akamaihd.net/news/externalpost/steam_community_announcements/1","contents":"x","date":100},
              {"title":"Patch 1.2","url":"https://steamstore-a.akamaihd.net/news/externalpost/steam_community_announcements/2","date":200,"tags":["patchnotes"],
               "contents":"[img]{STEAM_CLAN_IMAGE}/123/abcdef01.png[/img][h2]Fixes[/h2][list][*]Fixed &amp; improved [b]HDR[/b].[/list]"},
              {"title":"Elsewhere","url":"https://example.com/a","contents":"x","date":300}]}}
            """;
        var news = SteamGameInfoService.ParseNews(json);
        Assert.Equal(new[] { "Patch 1.2", "Old" }, news.Select(n => n.Title));
        Assert.Equal("Fixes Fixed & improved HDR.", news[0].Summary);
        Assert.Equal("https://clan.akamai.steamstatic.com/images/123/abcdef01.png", news[0].Image);
        Assert.True(news[0].Update);
        Assert.Null(news[1].Image);
    }

    [Fact]
    public void Plain_CutsAtAWord()
    {
        Assert.Equal("one two…", SteamGameInfoService.Plain("one  two, three", 9));
        Assert.Equal("short", SteamGameInfoService.Plain("short", 9));
    }

    [Fact]
    public void About_ReadsDetailsAndReviews()
    {
        const string json = """
            {"10":{"success":true,"data":{"short_description":"A &quot;game&quot;.","developers":["Dev"],"publishers":["Pub"],"genres":[{"id":"1","description":"Action"}],
              "metacritic":{"score":84,"url":"https://www.metacritic.com/x"},"release_date":{"coming_soon":false,"date":"27 Aug, 2020"},"website":"javascript:alert(1)"}}}
            """;
        var about = SteamGameInfoService.ParseAbout(json, """{"success":1,"results":{"rollups":[{"recommendations_up":50,"recommendations_down":10},{"recommendations_up":40,"recommendations_down":0}]}}""")!;
        Assert.Equal(("A \"game\".", "27 Aug, 2020", "Dev", "Action", 84, 90, 100),
            (about.Description, about.ReleaseDate, about.Developers.Single(), about.Genres.Single(), about.Metacritic!.Value, about.Positive, about.Reviews));
        Assert.Null(about.Website);
        Assert.Equal(0, SteamGameInfoService.ParseAbout(json, "<!DOCTYPE html>")!.Reviews);
        Assert.Null(SteamGameInfoService.ParseAbout("""{"10":{"success":false}}""", null));
    }

    [Fact]
    public void ActivityResult_HasNoStartForSteamsEntries()
    {
        var sessions = new List<PlaySession>
        {
            new() { Start = Noon.AddDays(-1), End = Noon.AddDays(-1), Seconds = 5400, SteamSince = Noon.AddDays(-2) },
            new() { Start = Noon, End = Noon.AddHours(1), Seconds = 3600 },
        };
        var json = ControlCommands.ActivityJson("G", "Steam", sessions, 600, null, new DateOnly(2026, 12, 10), TimeZoneInfo.Utc);
        Assert.Equal("2026-12-10T13:00:00Z", (string?)json["lastPlayed"]);
        Assert.Equal(150, (long)json["last30DaysMinutes"]!);
        Assert.Equal(("2026-12-10T12:00:00Z", "RHI"), ((string?)json["sessions"]![0]!["start"], (string?)json["sessions"]![0]!["source"]));
        Assert.Null(json["sessions"]![1]!["start"]);
        Assert.Equal(new[] { "2026-12-09", "2026-12-10" }, json["days"]!.AsArray().Select(d => (string?)d!["date"]));
    }
}
