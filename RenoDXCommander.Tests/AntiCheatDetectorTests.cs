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
        Assert.Null(AntiCheatDetector.Known(_root));
        Assert.Empty(AntiCheatDetector.Find(_root, _root));
        Put("start_protected_game.exe");
        Assert.Empty(AntiCheatDetector.Find(_root, _root));
        AntiCheatDetector.Forget(_root);
        Assert.Single(AntiCheatDetector.Find(_root, _root));
        Assert.Empty(AntiCheatDetector.Find(Path.Combine(_root, "gone"), _root));
        Assert.Null(AntiCheatDetector.Known(Path.Combine(_root, "gone")));
    }
}
