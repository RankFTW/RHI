using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>What Update All covers, and which games' ReShade it may update.</summary>
public class UpdateAllListTests
{
    private static GameCardViewModel Card(string name) => new() { GameName = name, Source = "Steam", InstallPath = @"C:\Games\" + name };

    [Fact]
    public void Describe_OneLinePerGame_SortedWithItsComponents()
    {
        var b = Card("Beta"); b.RsStatus = GameStatus.UpdateAvailable; b.LumaStatus = GameStatus.UpdateAvailable;
        var a = Card("Alpha"); a.UlStatus = GameStatus.UpdateAvailable;
        var items = new[] { b, a }.SelectMany(c => UpdateAllList.For(c, new())).ToList();
        Assert.Equal("Alpha: ReLimiter\nBeta: ReShade, Luma", UpdateAllList.Describe(items));
        Assert.StartsWith("Alpha: ReLimiter\n", UpdateAllList.Describe(items, maxGames: 1));
        Assert.DoesNotContain("Beta", UpdateAllList.Describe(items, maxGames: 1));
    }

    [Fact]
    public void ComponentsLeftOutInSettings_AndPinnedReLimiter_DontCount()
    {
        var c = Card("Game");
        c.RsStatus = c.UlStatus = c.DxvkStatus = GameStatus.UpdateAvailable;
        Assert.Equal(new[] { "ReShade", "ReLimiter", "DXVK" }, UpdateAllList.For(c, new()).Select(i => i.Component));
        Assert.Equal(new[] { "DXVK" }, UpdateAllList.For(c, new(ReShade: true, ReLimiterPinned: _ => true)).Select(i => i.Component));
    }

    [Fact]
    public void UnknownFile_OnlyMattersAtReShadesOwnName()
    {
        var dir = Directory.CreateTempSubdirectory("rhi-updateall-").FullName;
        try
        {
            // dxgi.dll is standalone Luma or the ASI Loader here: not ReShade, and not in its way
            File.WriteAllBytes(Path.Combine(dir, "dxgi.dll"), new byte[4096]);
            foreach (var own in new[] { "ReShade64.dll", "ReShade32.dll", "ReShade64.asi" })
                Assert.False(UpdateOrchestrationService.HasUnknownFileAt("Game", dir, own));
            Assert.True(UpdateOrchestrationService.HasUnknownFileAt("Game", dir, "dxgi.dll"));
        }
        finally { Directory.Delete(dir, true); }
    }
}
