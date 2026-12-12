using Microsoft.Win32;
using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>Game menu › Uninstall game: picking the right uninstaller, and never deleting the wrong folder.</summary>
public class GameUninstallTests
{
    [Theory]
    [InlineData("com.epicgames.launcher://apps/a:b:c?action=uninstall", "EpicGamesLauncher")]
    [InlineData("steam://uninstall/10", "steam")]
    [InlineData("uplay://uninstall/10", "upc")]
    [InlineData("shell:AppsFolder\\x", null)]
    public void StoreProcessFor_KnowsTheStores(string uri, string? expected)
        => Assert.Equal(expected, StoreLinkLauncher.StoreProcessFor(uri));

    private static UninstallEntry Entry(string name, string location, string command)
        => new(new(RegistryHive.LocalMachine, RegistryView.Registry32, name), name, location, command);

    private static string? Problem(string root, params string[] others)
        => GameUninstallService.FolderDeleteProblem(root, GameUninstallService.ProtectedFolders(), others);

    // ── Commands ─────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("\"C:\\A B\\Cleanup.exe\" uninstall_game -autologging", @"C:\A B\Cleanup.exe", "uninstall_game -autologging")]
    [InlineData(@"D:\X4 Foundations\unins007.exe", @"D:\X4 Foundations\unins007.exe", "")]
    [InlineData(@"C:\Program Files\Game\uninstall.exe /S", @"C:\Program Files\Game\uninstall.exe", "/S")]
    [InlineData("MsiExec.exe /I{1234}", "MsiExec.exe", "/I{1234}")]
    public void ParseCommand_QuotedAndUnquoted(string command, string exe, string args)
        => Assert.Equal((exe, args), GameUninstallService.ParseCommand(command));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("\"C:\\x.bat\" y")]
    [InlineData("uplay://uninstall/1")]
    public void ParseCommand_NothingToRun(string? command) => Assert.Null(GameUninstallService.ParseCommand(command));

    [Fact]
    public void StoreLinkIn_FindsTheStoresOwnLink()
    {
        Assert.Equal("uplay://uninstall/4932", GameUninstallService.StoreLinkIn("\"C:\\Ubisoft\\upc.exe\" uplay://uninstall/4932"));
        Assert.Equal("com.epicgames.launcher://apps/a:b:c?action=uninstall",
            GameUninstallService.StoreLinkIn("\"C:\\E\\EpicGamesLauncher.exe\" \"com.epicgames.launcher://apps/a:b:c?action=uninstall\""));
        Assert.Null(GameUninstallService.StoreLinkIn("\"C:\\x.exe\" https://example.com"));
    }

    [Fact]
    public void SteamAppIdOf_ReadsTheFileName()
    {
        Assert.Equal(870780, GameUninstallService.SteamAppIdOf(@"D:\SteamLibrary\steamapps\appmanifest_870780.acf"));
        Assert.Null(GameUninstallService.SteamAppIdOf(@"D:\SteamLibrary\steamapps\appmanifest_x.acf"));
    }

    [Fact]
    public void QuietArgs_OnlyForKnownUninstallers()
    {
        Assert.Equal("/VERYSILENT /SUPPRESSMSGBOXES /NORESTART", GameUninstallService.QuietArgs(@"D:\X4\unins007.exe", "", hasDat: true));
        Assert.Null(GameUninstallService.QuietArgs(@"D:\X4\unins007.exe", "", hasDat: false));
        Assert.Equal("/X{1} /passive /norestart", GameUninstallService.QuietArgs(@"C:\Windows\System32\msiexec.exe", "/X{1}", false));
        Assert.Null(GameUninstallService.QuietArgs(@"C:\EA\Cleanup.exe", "uninstall_game", true));
    }

    [Fact]
    public void SteamDirect_OnlyAGameFolderInTheManifestsOwnLibrary()
    {
        const string acf = @"D:\SteamLibrary\steamapps\appmanifest_1.acf";
        Assert.True(SteamDirectUninstall.IsGameFolderOf(acf, @"D:\SteamLibrary\steamapps\common\Game"));
        Assert.False(SteamDirectUninstall.IsGameFolderOf(acf, @"D:\SteamLibrary\steamapps\common"));
        Assert.False(SteamDirectUninstall.IsGameFolderOf(acf, @"D:\SteamLibrary\steamapps\common\Game\bin"));
        Assert.False(SteamDirectUninstall.IsGameFolderOf(acf, @"E:\SteamLibrary\steamapps\common\Game"));
        Assert.NotNull(SteamDirectUninstall.Problem(new(GameUninstallKind.Uninstaller), @"D:\Game", [], null));
    }

    [Fact]
    public void FindOtherAppManifest_TwoGamesInOneFolder()
    {
        var apps = Directory.CreateTempSubdirectory("rhi-acf-").FullName;
        try
        {
            string Acf(int id, string dir) { var f = Path.Combine(apps, $"appmanifest_{id}.acf"); File.WriteAllText(f, $"\"installdir\"\t\t\"{dir}\""); return f; }
            var own = Acf(70, "Half-Life");
            Acf(400, "Portal");
            Assert.Null(SteamUpdateBlocker.FindOtherAppManifest(Path.Combine(apps, "common", "Half-Life"), own));
            var other = Acf(50, "Half-Life");
            Assert.Equal(other, SteamUpdateBlocker.FindOtherAppManifest(Path.Combine(apps, "common", "Half-Life"), own), ignoreCase: true);
        }
        finally { Directory.Delete(apps, true); }
    }

    // ── Which entry is the game's ────────────────────────────────────────────

    [Fact]
    public void PickEntry_MatchesTheFolderNotTheName()
    {
        var game = Entry("Mass Effect™: Andromeda", @"E:\Mass Effect Andromeda\", "\"C:\\EA\\Cleanup.exe\" uninstall_game");
        var launcher = Entry("EA app", @"C:\Program Files\EA", "\"C:\\EA\\Uninstall.exe\"");
        Assert.Same(game, GameUninstallService.PickEntry([launcher, game], "Mass Effect Andromeda", "E:/Mass Effect Andromeda"));
        Assert.Null(GameUninstallService.PickEntry([launcher], "EA app", @"E:\Mass Effect Andromeda"));
        // The launcher's folder holds the game: not a match
        Assert.Null(GameUninstallService.PickEntry([launcher], "Game", @"C:\Program Files\EA\Game"));
    }

    [Fact]
    public void PickEntry_WithoutALocationUsesTheUninstallersFolder()
    {
        var game = Entry("Game", "", @"D:\Game\unins000.exe");
        Assert.Same(game, GameUninstallService.PickEntry([game, Entry("Other", "", "MsiExec.exe /X{1}")], "Game", @"D:\Game"));
    }

    [Fact]
    public void PickEntry_SeveralInOneFolderNeedTheName()
    {
        var dlc = Entry("Game - DLC", @"D:\Game", @"D:\Game\unins001.exe");
        var game = Entry("Game®", @"D:\Game", @"D:\Game\unins000.exe");
        Assert.Same(game, GameUninstallService.PickEntry([dlc, game], "Game", @"D:\Game"));
        Assert.Null(GameUninstallService.PickEntry([dlc, game], "Something else", @"D:\Game"));
    }

    // ── What may be deleted ──────────────────────────────────────────────────

    [Fact]
    public void StoreRoot_IsTheSteamGamesOwnFolder()
    {
        Assert.Equal(@"D:\SteamLibrary\steamapps\common\Game", GameUninstallService.StoreRoot(@"D:\SteamLibrary\steamapps\common\Game\Proj\Binaries\Win64"));
        Assert.Equal(@"D:\SteamLibrary\steamapps\common\Game", GameUninstallService.StoreRoot(@"D:/SteamLibrary/steamapps/common/Game/"));
        Assert.Equal(@"D:\Game\bin", GameUninstallService.StoreRoot(@"D:\Game\bin"));
        Assert.Equal(@"G:\XBOX\Avowed", GameUninstallService.StoreRoot(@"G:\XBOX\Avowed\Content", "Xbox"));
        Assert.Equal(@"D:\Game\Content", GameUninstallService.StoreRoot(@"D:\Game\Content", "GOG"));
    }

    [Theory]
    [InlineData(@"D:\X4 Foundations")]
    [InlineData(@"D:\SteamLibrary\steamapps\common\Control")]
    [InlineData(@"D:\xbox\Valor Mortis\Content")]
    public void FolderDelete_AGamesOwnFolderIsFine(string root) => Assert.Null(Problem(root, @"D:\SteamLibrary\steamapps\common\Control 2", @"D:\Other"));

    [Theory]
    [InlineData("")]
    [InlineData(@"D:\")]
    [InlineData(@"D:\SteamLibrary\steamapps\common")]
    [InlineData(@"D:\SteamLibrary\steamapps\common\")]
    [InlineData(@"D:\Epic Games")]
    [InlineData(@"D:\XboxGames")]
    [InlineData(@"D:\Stuff\..")]
    [InlineData(@"C:\Program Files\WindowsApps\Game_1.0_x64__abc")]
    public void FolderDelete_NeverSharedOrSystemFolders(string root) => Assert.NotNull(Problem(root));

    [Fact]
    public void FolderDelete_NeverTheUsersOrRhisFolders()
    {
        foreach (var folder in GameUninstallService.ProtectedFolders())
        {
            Assert.NotNull(Problem(folder));
            if (Path.GetDirectoryName(folder) is { } parent) Assert.NotNull(Problem(parent));
        }
        Assert.NotNull(Problem(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Game")));
    }

    [Fact]
    public void FolderDelete_NotWhenAnotherGameIsInItOrAroundIt()
    {
        Assert.NotNull(Problem(@"D:\Trilogy", @"D:\Trilogy\Game 2\Binaries"));
        Assert.NotNull(Problem(@"D:\Trilogy\Game 1", @"D:\Trilogy"));
        Assert.NotNull(Problem(@"D:\Trilogy", @"d:\trilogy\"));
        Assert.Null(Problem(@"D:\Trilogy", @"D:\Trilogy 2"));
    }

    [Fact]
    public void DeleteLeftovers_GoneIsFineAndASharedFolderIsKept()
    {
        var dir = Directory.CreateTempSubdirectory("rhi-uninstall-").FullName;
        try
        {
            Assert.Null(GameUninstallService.DeleteLeftovers(Path.Combine(dir, "Already gone"), []));
            var target = Directory.CreateDirectory(Path.Combine(dir, "Real")).FullName;
            File.WriteAllText(Path.Combine(target, "save.dat"), "x");
            Assert.NotNull(GameUninstallService.DeleteLeftovers(target, [Path.Combine(target, "Other game")]));
            Assert.True(File.Exists(Path.Combine(target, "save.dat")));
        }
        finally { Directory.Delete(dir, true); }
    }
}
