using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>OpenXBL replies: achievements v2 list, title history matching and the account's gamertag.</summary>
public class OpenXblTests
{
    private const string Img = "https://images-eds-ssl.xboxlive.com/image?url=abc";

    private static string Ach(string id, string name, bool unlocked = false, string? time = null, bool secret = false,
        double rarity = 50, string score = "10", int current = 0, int target = 0, string img = Img) =>
        "{\"id\":\"" + id + "\",\"name\":\"" + name + "\",\"isSecret\":" + (secret ? "true" : "false")
        + ",\"progressState\":\"" + (unlocked ? "Achieved" : current > 0 ? "InProgress" : "NotStarted") + "\""
        + ",\"description\":\"U-" + id + "\",\"lockedDescription\":\"L-" + id + "\""
        + ",\"progression\":{\"timeUnlocked\":\"" + (time ?? "0001-01-01T00:00:00.0000000Z") + "\""
        + (target > 0 ? ",\"requirements\":[{\"id\":\"x\",\"current\":\"" + current + "\",\"target\":\"" + target + "\"}]" : "") + "}"
        + ",\"mediaAssets\":[{\"name\":\"icon\",\"type\":\"Icon\",\"url\":\"" + img + "\"}]"
        + ",\"rewards\":[{\"type\":\"Gamerscore\",\"value\":\"" + score + "\",\"valueType\":\"Int\"}]"
        + ",\"rarity\":{\"currentCategory\":\"Common\",\"currentPercentage\":" + rarity + "}}";

    [Fact]
    public void ParseAchievements_ReadsV2Contract()
    {
        var json = "{\"achievements\":[" + string.Join(",",
            Ach("1", "One"),
            Ach("2", "Two", unlocked: true, time: "2025-12-10T23:06:44.537Z"),
            Ach("3", "Three", unlocked: true, time: "2026-01-02T10:00:00Z", score: "50", rarity: 3.25),
            Ach("4", "Four", secret: true, current: 9, target: 20)) + "],\"pagingInfo\":{\"continuationToken\":null,\"totalRecords\":4}}";
        var set = OpenXblService.ParseAchievements("1983809908", json, out var shape)!;

        Assert.Equal(AchievementStore.Xbox, set.Store);
        Assert.Equal("1983809908", set.GameId);
        Assert.Equal(new[] { "Three", "Two", "One", "Four" }, set.Items.Select(a => a.Name));
        Assert.Equal(2, set.Unlocked);
        Assert.Equal(50, set.Items[0].Gamerscore);
        Assert.Equal(3.25, set.Items[0].Percent);
        Assert.Equal("U-3", set.Items[0].Description);
        Assert.Equal(new DateTime(2026, 1, 2, 10, 0, 0, DateTimeKind.Utc), set.Items[0].UnlockedUtc);
        Assert.Equal("L-1", set.Items[2].Description);
        Assert.Null(set.Items[2].UnlockedUtc);
        Assert.True(set.Items[3].Hidden);
        Assert.Equal(45, set.Items[3].ProgressPercent);
        Assert.Equal(Img, set.Items[0].Icon);
        Assert.Equal("4 in reply", shape);
    }

    [Fact]
    public void ParseAchievements_ReportsMissingPagesAndUpgradesHttpIcons()
    {
        var json = "{\"achievements\":[" + Ach("1", "One", img: "http://images-eds.xboxlive.com/image?url=x")
            + "],\"pagingInfo\":{\"totalRecords\":39}}";
        var set = OpenXblService.ParseAchievements("123", json, out var shape)!;
        Assert.Equal("https://images-eds.xboxlive.com/image?url=x", set.Items[0].Icon);
        Assert.Equal("1 in reply, 39 in total", shape);
    }

    [Fact]
    public void ParseAchievements_RejectsForeignIconsAndOddReplies()
    {
        var set = OpenXblService.ParseAchievements("123", "{\"achievements\":[" + Ach("1", "One", img: "https://evil.example/x.png") + "]}", out _)!;
        Assert.Null(set.Items[0].Icon);

        Assert.Null(OpenXblService.ParseAchievements("123", "{\"achievements\":[]}", out _));
        Assert.Null(OpenXblService.ParseAchievements("123", "{\"code\":28,\"description\":\"x\"}", out var shape));
        Assert.StartsWith("keys: code,description", shape);
        Assert.Null(OpenXblService.ParseAchievements("123", "not json", out _));
        Assert.Null(OpenXblService.ParseAchievements("../x", "{\"achievements\":[" + Ach("1", "One") + "]}", out _));
    }

    [Fact]
    public void Titles_MatchByPfnThenName()
    {
        var json = "{\"xuid\":\"2533274800000000\",\"titles\":["
            + "{\"titleId\":\"1983809908\",\"pfn\":\"Kwalee.ThePrecinct_bm08s5vda6r86\",\"name\":\"The Precinct\"},"
            + "{\"titleId\":\"219630713\",\"pfn\":null,\"name\":\"Avowed™\"},"
            + "{\"titleId\":12345,\"name\":\"Numeric Id\"},"
            + "{\"titleId\":\"bad\",\"name\":\"Bad\"}]}";
        var titles = OpenXblService.ParseTitles(json);
        Assert.Equal(3, titles.Count);
        Assert.Equal("1983809908", OpenXblService.MatchTitle(titles, "kwalee.theprecinct_bm08s5vda6r86", "Something else"));
        Assert.Equal("219630713", OpenXblService.MatchTitle(titles, null, "Avowed"));
        Assert.Equal("12345", OpenXblService.MatchTitle(titles, "Other_pfn", "Numeric Id"));
        Assert.Null(OpenXblService.MatchTitle(titles, null, "Missing"));
        Assert.Empty(OpenXblService.ParseTitles("{\"oops\":1}"));
    }

    [Fact]
    public void Gamertag_FromAccountReply()
    {
        var json = "{\"profileUsers\":[{\"id\":\"2533274800000000\",\"settings\":["
            + "{\"id\":\"GameDisplayPicRaw\",\"value\":\"x\"},{\"id\":\"Gamertag\",\"value\":\"Old Tag\"},"
            + "{\"id\":\"ModernGamertag\",\"value\":\"New Tag\"}]}]}";
        Assert.Equal("New Tag", OpenXblService.ParseGamertag(json));
        Assert.Equal("Tag", OpenXblService.ParseGamertag("{\"profileUsers\":[{\"settings\":[{\"id\":\"Gamertag\",\"value\":\"Tag\"}]}]}"));
        Assert.Equal("Wrapped", OpenXblService.ParseGamertag("{\"content\":{\"profileUsers\":[{\"settings\":[{\"id\":\"Gamertag\",\"value\":\"Wrapped\"}]}]},\"code\":200}"));
        Assert.Null(OpenXblService.ParseGamertag("{}"));
        Assert.Null(OpenXblService.ParseGamertag(null));
    }
}
