using System.Text;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Xunit;

namespace RenoDXCommander.Tests;

public class BuildCardsAndSyncShadersPerfTests : IDisposable
{
    private readonly string _tempDir;

    public BuildCardsAndSyncShadersPerfTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"rhi_pr2_tests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, true); } catch { }
    }

    [Fact]
    public void PcgwCentralData_Utf8ParserAndLooseKey_MatchUniqueAndRejectCollisions()
    {
        const string json = """
        {
          "name_overrides": { "Alt Name": "Assassin's Creed: Black Flag" },
          "games": {
            "Assassin's Creed: Black Flag": { "steam_appid": 242050, "dx11": true, "engine": "AnvilNext" },
            "Foo: Bar": { "steam_appid": 1, "dx12": true },
            "Foo Bar": { "steam_appid": 2, "dx12": true }
          }
        }
        """;

        var data = PcgwService.ParseCentralDataUtf8(Encoding.UTF8.GetBytes(json));
        Assert.NotNull(data);
        Assert.Equal(3, data!.Games.Count);
        Assert.Equal("Assassin's Creed: Black Flag", data.AppIdIndex[242050]);

        // UTF-8 BOM-prefixed cache files parse identically.
        var withBom = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(json)).ToArray();
        var bomData = PcgwService.ParseCentralDataUtf8(withBom);
        Assert.NotNull(bomData);
        Assert.Equal(3, bomData!.Games.Count);

        // Step 9 unique loose-key match succeeds without building a 56k dict.
        var (uniqueTitle, uniqueEntry) = data.TryLookup("Assassins Creed Black Flag", null);
        Assert.Equal("Assassin's Creed: Black Flag", uniqueTitle);
        Assert.NotNull(uniqueEntry);
        Assert.True(uniqueEntry!.Dx11);

        // Step 9 ambiguous collision ("Foo: Bar" and "Foo Bar") returns (null, null).
        var (ambigTitle, ambigEntry) = data.TryLookup("Foo-Bar", null);
        Assert.Null(ambigTitle);
        Assert.Null(ambigEntry);
    }

    [Fact]
    public void NexusModsService_BuildDictionaryFromUtf8_MatchesFirstWinsNormalization()
    {
        using var http = new HttpClient();
        var detect = new GameDetectionService();
        var svc = new NexusModsService(http, detect);
        const string json = """
        [
          { "name": "Test: Game™", "nexusmods_url": "https://nexusmods.com/first", "domain_name": "first", "id": 1 },
          { "name": "Test Game", "nexusmods_url": "https://nexusmods.com/second", "domain_name": "second", "id": 2 }
        ]
        """;
        var dict = svc.BuildDictionaryFromUtf8(Encoding.UTF8.GetBytes(json));
        Assert.Single(dict);
        Assert.Equal("https://nexusmods.com/first", dict.Values.First());
    }

    [Fact]
    public void MatchesGameSetSnapshot_MatchesExactStrippedAndNormalized()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Lost Soul Aside", "Half-Life 2" };
        Assert.True(MainViewModel.MatchesGameSetSnapshotForTests("Lost Soul Aside™", set));
        Assert.True(MainViewModel.MatchesGameSetSnapshotForTests("Half Life 2", set));
        Assert.False(MainViewModel.MatchesGameSetSnapshotForTests("Completely Different Game", set));
    }

    [Fact]
    public void DetectUeVersion_MemoizesAndClearsWithClearEngineCache()
    {
        var detect = new GameDetectionService();
        detect.ClearEngineCache();

        var root = Path.Combine(_tempDir, "ue_game");
        var binDir = Path.Combine(root, "Game", "Binaries", "Win64");
        Directory.CreateDirectory(binDir);
        Assert.Null(GameDetectionService.DetectUeVersion(binDir));

        // Create Engine\Binaries\Win64 + Engine\Build\Build.version AFTER first miss —
        // memoization returns cached null until ClearEngineCache().
        Directory.CreateDirectory(Path.Combine(root, "Engine", "Binaries", "Win64"));
        var buildDir = Path.Combine(root, "Engine", "Build");
        Directory.CreateDirectory(buildDir);
        File.WriteAllText(Path.Combine(buildDir, "Build.version"), """{"MajorVersion":5,"MinorVersion":4,"PatchVersion":2}""");
        Assert.Null(GameDetectionService.DetectUeVersion(binDir));

        detect.ClearEngineCache();
        Assert.Equal("5.4.2", GameDetectionService.DetectUeVersion(binDir));
    }
}
