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
