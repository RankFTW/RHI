using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Xunit;

namespace RenoDXCommander.Tests;

public class StoreIsolationTests
{
    private static GameCardViewModel Copy(string store) => new()
    {
        GameName = "Control", Source = store, RsStatus = GameStatus.Installed,
        LumaRecord = new() { NexusFileId = 5 }, LumaStatus = GameStatus.Installed,
        DofFixStatus = GameStatus.Installed, UlStatus = GameStatus.Installed
    };

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void UpdateFlagsStayOnTheirCopy(bool reverse, bool cached)
    {
        var steam = Copy("Steam");
        var gog = Copy("GOG");
        steam.DofFixStatus = steam.LumaStatus = steam.UlStatus = GameStatus.UpdateAvailable;
        gog.RsStatus = GameStatus.UpdateAvailable;
        var flags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var card in reverse ? new[] { gog, steam } : new[] { steam, gog })
            MainViewModel.CaptureUpdateFlags(card, flags);
        steam = Copy("steam");
        gog = Copy("gog");
        MainViewModel.RestoreUpdateFlags(steam, flags, _ => true, cached);
        MainViewModel.RestoreUpdateFlags(gog, flags, _ => false, cached);
        Assert.Equal(GameStatus.UpdateAvailable, steam.DofFixStatus);
        Assert.Equal(GameStatus.UpdateAvailable, steam.LumaStatus);
        Assert.Equal(GameStatus.Installed, steam.UlStatus);
        Assert.Equal(GameStatus.Installed, steam.RsStatus);
        Assert.Equal(GameStatus.UpdateAvailable, gog.RsStatus);
        Assert.Equal(GameStatus.Installed, gog.LumaStatus);
        Assert.Equal(GameStatus.Installed, gog.DofFixStatus);
        var excluded = Copy("Steam");
        excluded.ExcludeFromUpdateAllLuma = true;
        excluded.DofFixStatus = GameStatus.NotInstalled;
        MainViewModel.RestoreUpdateFlags(excluded, flags, _ => false, cached);
        Assert.Equal(GameStatus.Installed, excluded.LumaStatus);
        Assert.Equal(GameStatus.NotInstalled, excluded.DofFixStatus);
    }

    [Theory]
    [InlineData("Steam", "GOG")]
    [InlineData("GOG", "Steam")]
    public async Task PresetAwaitsOnlySelectedCopy(string first, string second)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var other = Copy(first);
            var selected = Copy(second);
            other.InstallPath = root.CreateSubdirectory(first).FullName;
            selected.InstallPath = root.CreateSubdirectory(second).FullName;
            string FileFor(GameCardViewModel c) => Path.Combine(c.InstallPath!, "sample.fx");
            File.WriteAllText(FileFor(other), "original");
            var selections = new Dictionary<string, List<string>> { ["Control|" + first] = ["A"], ["Control|" + second] = ["B"] };
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            bool saved = false;
            var pending = MainViewModel.MergeAndDeployPresetAsync(selected, ["C"], selections, () => saved = true, async target =>
            {
                Assert.True(saved);
                await release.Task;
                File.WriteAllText(FileFor(target), "deployed");
            });
            Assert.False(pending.IsCompleted);
            release.SetResult();
            await pending;
            Assert.Equal("original", File.ReadAllText(FileFor(other)));
            Assert.Equal("deployed", File.ReadAllText(FileFor(selected)));
            Assert.Equal(new[] { "A" }, selections["Control|" + first]);
            Assert.Equal(new[] { "B", "C" }, selections["Control|" + second]);
        }
        finally { root.Delete(true); }
    }
}
