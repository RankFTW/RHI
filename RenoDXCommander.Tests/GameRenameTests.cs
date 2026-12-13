using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>Renaming a game: only that store's copy changes, and the name survives the next store scan.</summary>
public class GameRenameTests
{
    private const string Root = @"D:\Steam\Game";
    private const string Win64 = @"D:\Steam\Game\Proj\Binaries\Win64";

    [Fact]
    public void OnlyTheRenamedStoresKeysMove()
    {
        var rename = new GameRename("Game", "New", "Steam", OtherCopy: true);
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            { ["game|steam"] = "s", ["Game|Epic"] = "e", ["Game 2|Steam"] = "2" };
        Assert.True(rename.MoveKeys(dict));
        Assert.Equal("s", dict["New|Steam"]);
        Assert.Equal("e", dict["Game|Epic"]);
        Assert.Equal("2", dict["Game 2|Steam"]);
        Assert.Equal(3, dict.Count);
    }

    [Fact]
    public void SharedKeys_AreCopiedOnlyWhileAnotherCopyUsesThem()
    {
        var list = new List<string> { "a" };
        var shared = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase) { ["Game"] = list };
        new GameRename("Game", "New", "Steam", OtherCopy: true).MoveName(shared);
        Assert.Equal(list, shared["New"]);
        Assert.NotSame(shared["Game"], shared["New"]); // each copy has its own

        var legacy = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Game|" };
        new GameRename("Game", "New", "Steam", OtherCopy: true).MoveKeys(legacy);
        Assert.Equal(new[] { "Game|", "New|" }, legacy.Order());

        var alone = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Game" };
        new GameRename("Game", "New", "Steam").MoveName(alone);
        Assert.Equal("New", Assert.Single(alone));
    }

    [Fact]
    public void SameStoreTwice_KeepsTheOtherCopysKey()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Game|Steam" };
        new GameRename("Game", "New", "Steam", OtherCopy: true, SameStoreCopy: true).MoveKeys(set);
        Assert.Equal(new[] { "Game|Steam", "New|Steam" }, set.Order());
    }

    [Fact]
    public void FindCardToRename_PicksTheStoresCopy()
    {
        var steam = new GameCardViewModel { GameName = "Game", Source = "Steam" };
        var epic = new GameCardViewModel { GameName = "Game", Source = "Epic" };
        Assert.Same(epic, GameNameService.FindCardToRename(new[] { steam, epic }, "game", "Epic"));
        Assert.Same(steam, GameNameService.FindCardToRename(new[] { steam, epic }, "Game", null));
        Assert.Null(GameNameService.FindCardToRename(new[] { steam, epic }, "Game", "GOG"));
    }

    private static GameCardViewModel Card(string installPath, string detectedPath) => new()
    {
        GameName = "Game", Source = "Steam", InstallPath = installPath,
        DetectedGame = new DetectedGame { Name = "Game", InstallPath = detectedPath, Source = "Steam" },
    };

    private static string NameAfterStoreScan(GameNameService svc)
    {
        var scanned = new List<DetectedGame> { new() { Name = "Game", InstallPath = Root, Source = "Steam" } };
        svc.ApplyGameRenames(scanned);
        return scanned[0].Name;
    }

    [Fact]
    public void Rename_SurvivesStoreScan_WhenTheExeIsInASubfolder()
    {
        var svc = new GameNameService(null!, null!, null!, null!);
        svc.SaveGameRename(Card(Win64, Root), "Game", "New");
        Assert.Equal("New", NameAfterStoreScan(svc));
        Assert.Equal("Game", svc.GetOriginalStoreName("New"));
    }

    [Theory]
    [InlineData("Game|Steam")]
    [InlineData("Game")] // legacy
    public void Rename_SurvivesStoreScan_WithAPickedFolder(string key)
    {
        var svc = new GameNameService(null!, null!, null!, null!);
        svc.FolderOverrides[key] = $@"E:\Picked|{Root}";
        svc.SaveGameRename(Card(@"E:\Picked", @"E:\Picked"), "Game", "New");
        Assert.Equal("New", NameAfterStoreScan(svc));
    }
}
