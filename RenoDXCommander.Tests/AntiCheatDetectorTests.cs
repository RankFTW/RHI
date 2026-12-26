using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public sealed class AntiCheatDetectorTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("rhi-ac-").FullName;
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Put(string rel)
    {
        var path = Path.Combine(_root, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "x");
        return path;
    }

    [Theory]
    [InlineData(@"EasyAntiCheat\EasyAntiCheat_EOS_Setup.exe", "Easy Anti-Cheat")]
    [InlineData("start_protected_game.exe", "Easy Anti-Cheat")]
    [InlineData(@"Game\EasyAntiCheat\EasyAntiCheat_x64.dll", "Easy Anti-Cheat")]
    [InlineData(@"BattlEye\BEService_x64.exe", "BattlEye")]
    [InlineData(@"Proj\Binaries\Win64\BattlEye\BEClient_x64.dll", "BattlEye")]
    [InlineData(@"Proj\Binaries\Win64\Game_BE.exe", "BattlEye")]
    [InlineData(@"EasyAntiCheat\readme.txt", null)]
    [InlineData("eacb7b86a5aebf9f.bundle", null)]
    [InlineData("Beta.exe", null)]
    public void FindsItFromTheExesFolder(string file, string? expected)
    {
        var exeFolder = Path.GetDirectoryName(Put(@"Proj\Binaries\Win64\Game.exe"))!;
        Put(file);
        Assert.Equal(expected == null ? [] : new[] { expected }, AntiCheatDetector.Scan(exeFolder, _root));
    }

    [Fact]
    public void FolderOutsideTheStoresFolder_ParentsAreLeftAlone()
    {
        Put(@"other\start_protected_game.exe");
        var picked = Path.GetDirectoryName(Put(@"other\sub\Game.exe"))!;
        var store = Path.GetDirectoryName(Put(@"store\a.txt"))!;
        Assert.Empty(AntiCheatDetector.Scan(picked, store));
    }

    [Fact]
    public void Find_RemembersUntilForgotten()
    {
        Assert.Null(AntiCheatDetector.Known(_root, _root));
        Assert.Empty(AntiCheatDetector.Find(_root, _root));
        Put("start_protected_game.exe");
        Assert.Empty(AntiCheatDetector.Find(_root, _root));
        AntiCheatDetector.Forget(_root);
        Assert.Single(AntiCheatDetector.Find(_root, _root));
        Assert.Empty(AntiCheatDetector.Find(Path.Combine(_root, "gone"), _root));
        Assert.Null(AntiCheatDetector.Known(Path.Combine(_root, "gone"), _root));
    }

    [Fact]
    public void Find_WithoutTheStoreFolder_DoesntAnswerForTheWholeGame()
    {
        // Not an Unreal layout, so the exe's folder alone can't show it
        var exeFolder = Path.GetDirectoryName(Put(@"bin\x64\Game.exe"))!;
        Put(@"EasyAntiCheat\EasyAntiCheat_EOS_Setup.exe");
        Assert.Empty(AntiCheatDetector.Find(exeFolder, null));
        Assert.Null(AntiCheatDetector.Known(exeFolder, _root));
        Assert.Single(AntiCheatDetector.Find(exeFolder, _root));
        Assert.Single(AntiCheatDetector.Known(exeFolder, _root)!);
        AntiCheatDetector.Forget(exeFolder);
        Assert.Null(AntiCheatDetector.Known(exeFolder, _root));
        Assert.Null(AntiCheatDetector.Known(exeFolder, null));
    }

    [Fact]
    public void Find_LooksAgainWhenAsked()
    {
        Assert.Empty(AntiCheatDetector.Find(_root, _root));
        Put("start_protected_game.exe"); // a game update brought it
        Assert.Single(AntiCheatDetector.Find(_root, _root, lookAgain: true));
        Assert.Single(AntiCheatDetector.Known(_root, _root)!);
    }

    [Fact]
    public void UnrealGame_FoundFromTheExesFolderAlone()
    {
        var exeFolder = Path.GetDirectoryName(Put(@"Proj\Binaries\Win64\Game.exe"))!;
        Directory.CreateDirectory(Path.Combine(_root, "Engine"));
        Put(@"EasyAntiCheat\EasyAntiCheat_EOS_Setup.exe");
        Assert.Single(AntiCheatDetector.Scan(exeFolder, null));
        Assert.Single(AntiCheatDetector.Scan(exeFolder, exeFolder)); // added by hand: no store folder but its own
        Assert.True(RenoDXCommander.Overlay.GamePauser.IsBlockedByAntiCheat(false, false, exeFolder, null));
    }

    [Fact]
    public void ExesFolderAlone_DoesntReachOtherGames()
    {
        // <library>\Game\Binaries\Win32 without Unreal's Engine folder above: the folder above Game is a library
        var exeFolder = Path.GetDirectoryName(Put(@"Game\Binaries\Win32\Game.exe"))!;
        Put(@"Other\start_protected_game.exe");
        Assert.Empty(AntiCheatDetector.Scan(exeFolder, null));
        Put(@"Game\BattlEye\BEService.exe");
        Assert.Single(AntiCheatDetector.Scan(exeFolder, null));
    }
}
