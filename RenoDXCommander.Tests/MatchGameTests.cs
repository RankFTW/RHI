using RenoDXCommander.Models;
using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public class MatchGameTests
{
    private static readonly GameDetectionService Svc = new();

    private static readonly List<GameMod> SampleMods =
    [
        new() { Name = "Code Vein" },
        new() { Name = "Journey" },
        new() { Name = "KIN" },
        new() { Name = "Control (DX12)" },
        new() { Name = "Red Dead Redemption 2 (Vulkan)" },
        new() { Name = "Dishonored" },
        new() { Name = "God of War" },
        new() { Name = "Doom" },
    ];

    [Theory]
    [InlineData("Code Vein GOTY", "Code Vein")]
    [InlineData("Code Vein: Deluxe Edition", "Code Vein")]
    [InlineData("Code Vein II", null)]                        // sequel must NOT match original
    [InlineData("Code Vein 2", null)]                         // numeric sequel must NOT match original
    [InlineData("Kingdom Come: Deliverance II", null)]        // "KIN" must NOT match mid-word "Kingdom"
    [InlineData("Lost Journey", null)]                        // "Journey" must NOT match non-prefix substring
    [InlineData("Journey", "Journey")]                        // exact match still works
    [InlineData("Control", "Control (DX12)")]                 // DX12 is NOT a Roman numeral sequel
    [InlineData("Red Dead Redemption 2", "Red Dead Redemption 2 (Vulkan)")]
    [InlineData("Dishonored Definitive Edition", "Dishonored")]
    [InlineData("God of War II", null)]                       // sequel must NOT match original
    [InlineData("Doom", "Doom")]
    public void MatchGame_HandlesStrictMatching(string detectedName, string? expectedModName)
    {
        var game = new DetectedGame { Name = detectedName, InstallPath = @"C:\Games\Test", Source = "Steam" };
        var matched = Svc.MatchGame(game, SampleMods);
        Assert.Equal(expectedModName, matched?.Name);
    }

    [Fact]
    public void MatchGame_FoldsRomanNumerals()
    {
        var mods = new[]
        {
            new GameMod { Name = "Hades 2" },
            new GameMod { Name = "Devil May Cry V" },
            new GameMod { Name = "Final Fantasy 7 : Rebirth" },
            new GameMod { Name = "Total War: Warhammer 3" },
        };
        Assert.Equal("Hades 2", Svc.MatchGame(new DetectedGame { Name = "Hades II", InstallPath = @"C:\G", Source = "Steam" }, mods)?.Name);
        Assert.Equal("Devil May Cry V", Svc.MatchGame(new DetectedGame { Name = "Devil May Cry 5", InstallPath = @"C:\G", Source = "Steam" }, mods)?.Name);
        Assert.Equal("Final Fantasy 7 : Rebirth", Svc.MatchGame(new DetectedGame { Name = "FINAL FANTASY VII REBIRTH", InstallPath = @"C:\G", Source = "Steam" }, mods)?.Name);
        Assert.Equal("Total War: Warhammer 3", Svc.MatchGame(new DetectedGame { Name = "Total War: WARHAMMER III", InstallPath = @"C:\G", Source = "Steam" }, mods)?.Name);
        Assert.Equal("I Am Alive", GameDetectionService.FoldRomanNumerals("I Am Alive"));
    }

    [Fact]
    public void LookupOptiScalerCompat_NormalizesPunctuationRomanAndRemakeYear()
    {
        var dict = new Dictionary<string, OptiScalerCompatEntry>(StringComparer.OrdinalIgnoreCase)
        {
            ["STALKER 2: Heart of Chornobyl"] = new() { GameName = "STALKER 2: Heart of Chornobyl" },
            ["Dragon's Dogma II"] = new() { GameName = "Dragon's Dogma II" },
            ["Grand Theft Auto III – Definitive Edition"] = new() { GameName = "Grand Theft Auto III – Definitive Edition" },
            ["Dead Space (2023)"] = new() { GameName = "Dead Space (2023)" },
            ["Dying Light 2"] = new() { GameName = "Dying Light 2" },
        };
        Assert.Equal("STALKER 2: Heart of Chornobyl", AddonInfoResolver.LookupOptiScalerCompat(dict, "S.T.A.L.K.E.R. 2: Heart of Chornobyl")?.GameName);
        Assert.Equal("Dragon's Dogma II", AddonInfoResolver.LookupOptiScalerCompat(dict, "Dragon's Dogma 2")?.GameName);
        Assert.Equal("Grand Theft Auto III – Definitive Edition", AddonInfoResolver.LookupOptiScalerCompat(dict, "Grand Theft Auto III – The Definitive Edition")?.GameName);
        Assert.Equal("Dead Space (2023)", AddonInfoResolver.LookupOptiScalerCompat(dict, "Dead Space")?.GameName);
        Assert.Equal("Dying Light 2", AddonInfoResolver.LookupOptiScalerCompat(dict, "Dying Light 2: Reloaded Edition")?.GameName);
    }

    private sealed class StubReleaseClient(IReadOnlyList<GitHubRelease>? releases) : IGitHubReleaseClient
    {
        public bool IsRateLimited => false;
        public Task<GitHubRelease?> GetReleaseAsync(string apiUrl, bool forceRefresh = false) => Task.FromResult<GitHubRelease?>(null);
        public Task<IReadOnlyList<GitHubRelease>?> GetReleasesAsync(string apiUrl, bool forceRefresh = false) => Task.FromResult(releases);
        public Task<string?> GetJsonAsync(string apiUrl, bool forceRefresh = false) => Task.FromResult<string?>(null);
        public void Invalidate(string apiUrl) { }
    }

    [Fact]
    public async Task DgVoodooService_ResolveVersionAsync_UsesGitHubReleasesAndFallback()
    {
        var releases = new List<GitHubRelease>
        {
            new("v2.87.6", "2.87.6", null, false, false, null, null, new[] { new GitHubAsset("dgVoodoo2_87_6.zip", "https://example/2.87.6.zip") }),
            new("v2.86.5", "2.86.5", null, false, false, null, null, new[] { new GitHubAsset("dgVoodoo2_86_5.zip", "https://example/2.86.5.zip") }),
        };
        var svc = new DgVoodooService(new HttpClient(), new StubReleaseClient(releases));

        var latest = await svc.ResolveVersionAsync(null, null);
        Assert.Equal(("2.87.6", "https://example/2.87.6.zip"), latest);

        var preferred = await svc.ResolveVersionAsync("2.86.5", null);
        Assert.Equal(("2.86.5", "https://example/2.86.5.zip"), preferred);

        var offline = new DgVoodooService(new HttpClient(), new StubReleaseClient(null));
        var fallback = await offline.ResolveVersionAsync(null, new Dictionary<string, string> { ["2.85"] = "https://fallback/2.85.zip" });
        Assert.Equal(("2.85", "https://fallback/2.85.zip"), fallback);
    }

    [Theory]
    [InlineData("dx10", false)]
    [InlineData("dx11", false)]
    [InlineData("dx12", false)]
    [InlineData("vulkan", false)]
    [InlineData("2", true)]
    [InlineData("ii", true)]
    [InlineData("iii", true)]
    [InlineData("iv", true)]
    [InlineData("2stayhuman", true)]
    public void IsSequelSuffix_DistinguishesGraphicsApiFromSequels(string suffix, bool expected)
    {
        Assert.Equal(expected, GameDetectionService.IsSequelSuffix(suffix));
    }
}
