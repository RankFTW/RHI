using System.IO.Compression;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>Luma and RenoDX mod installs: whose files are replaced, deleted, backed up and recorded.</summary>
public sealed class BugHuntModsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rhi-mods-tests", Guid.NewGuid().ToString("N"));
    private readonly string _game;

    public BugHuntModsTests()
    {
        _game = Path.Combine(_root, "Game");
        Directory.CreateDirectory(_game);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private string InGame(string rel, string content = "x")
    {
        var path = Path.Combine(_game, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private string Zip(params (string Path, string Content)[] files)
    {
        var path = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, content) in files)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write(content);
        }
        return path;
    }

    private static LumaService NewLuma()
    {
        var http = new HttpClient();
        return new LumaService(http, InstallFolderMigrationTests.FakeStore.Create<IAuxFileService>(out _), TestEnvironment.NewReleaseClient(http));
    }

    private static LumaInstalledRecord Record(params string[] files) =>
        new() { GameName = "Game", InstallPath = @"C:\Games\Game", InstalledFiles = files.ToList() };

    private static InstalledModRecord Downloaded(string addon) =>
        new() { AddonFileName = addon, SnapshotUrl = "https://example.com/" + addon, FileHash = "00" };

    // ── RenoDX add-ons ───────────────────────────────────────────────────────

    [Theory]
    [InlineData("renodx-control.addon64", true)]
    [InlineData("RenoDX-ue-extended.addon64", true)]
    [InlineData("renodx-devkit.addon64", false)]
    [InlineData("renodx-dlssfix.addon64", false)]
    [InlineData("renodx-dlss.addon64", false)]
    [InlineData("tw3-darkernights-remastered.addon64", false)]
    public void IsGameMod_TellsModsFromHelpers(string name, bool expected) =>
        Assert.Equal(expected, AddonFileNames.IsGameMod(name));

    [Theory]
    [InlineData("renodx-mfgunlock.addon64")]
    [InlineData("renodx-dlss5.addon64")]
    [InlineData("renodx-dlss (1).addon64")]
    public void ScanForInstalledAddon_HelperIsNotTheHdrMod(string helper)
    {
        InGame(helper);
        InGame(@"mods\deep\" + helper);
        Assert.Null(RenoDXCommander.ViewModels.MainViewModel.ScanForInstalledAddon(_game, null));

        InGame(@"mods\deep\renodx-real.addon64");
        Assert.Equal("renodx-real.addon64", RenoDXCommander.ViewModels.MainViewModel.ScanForInstalledAddon(_game, null));
    }

    [Fact]
    public void DeleteAll_OneFileInUse_DeletesNothing()
    {
        var first = InGame("renodx-a.addon64");
        var second = InGame("renodx-b.addon64");

        using (File.Open(second, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.NotNull(AddonFileNames.DeleteAll(new[] { _game }, "renodx-a.addon64", "renodx-b.addon64"));
        Assert.True(File.Exists(first));
        Assert.True(File.Exists(second));

        Assert.Null(AddonFileNames.DeleteAll(new[] { _game }, "renodx-a.addon64", null, "renodx-b.addon64"));
        Assert.False(File.Exists(first));
        Assert.False(File.Exists(second));
    }

    [Fact]
    public void RemoveReplacedAddon_DeletesTheOldModFromTheAddonFolder()
    {
        InGame("reshade.ini", "[ADDON]\r\nAddonPath=.\\addons\r\n");
        var old = InGame(@"addons\renodx-old.addon64");
        var current = InGame(@"addons\renodx-new.addon64");

        Assert.Null(ModInstallService.RemoveReplacedAddon(_game, Downloaded("renodx-old.addon64"), "renodx-new.addon64", out var kept));
        Assert.Null(kept);
        Assert.False(File.Exists(old));
        Assert.True(File.Exists(current));
    }

    [Theory]
    [InlineData("renodx-devkit.addon64")]
    [InlineData("other-mod.addon64")]
    [InlineData("renodx-new.addon64")]
    public void RemoveReplacedAddon_LeavesOtherAddons(string old)
    {
        var file = InGame(old);
        Assert.Null(ModInstallService.RemoveReplacedAddon(_game, Downloaded(old), "renodx-new.addon64", out _));
        Assert.Null(ModInstallService.RemoveReplacedAddon(_game, new InstalledModRecord { AddonFileName = old }, "renodx-new.addon64", out _));
        Assert.True(File.Exists(file));
    }

    [Fact]
    public void RemoveReplacedAddon_InUse_ReturnsTheName()
    {
        var file = InGame("renodx-old.addon64");
        using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Equal("renodx-old.addon64", ModInstallService.RemoveReplacedAddon(_game, Downloaded("renodx-old.addon64"), "renodx-new.addon64", out _));
        Assert.True(File.Exists(file));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("https://example.com/renodx-old.addon64")] // found on disk: RHI knows a link, but didn't download it
    public void RemoveReplacedAddon_UsersOwnFile_IsKeptUnderAnotherName(string? url)
    {
        InGame("renodx-old.addon64", "mine");
        InGame("renodx-old.addon64.rhi-backup", "earlier");
        InGame("renodx-new.addon64");
        var record = new InstalledModRecord { AddonFileName = "renodx-old.addon64", SnapshotUrl = url };

        Assert.Null(ModInstallService.RemoveReplacedAddon(_game, record, "renodx-new.addon64", out var kept));

        Assert.Equal("renodx-old.addon64.rhi-backup2", kept);
        Assert.Equal("mine", File.ReadAllText(Path.Combine(_game, kept!)));
        Assert.Equal("earlier", File.ReadAllText(Path.Combine(_game, "renodx-old.addon64.rhi-backup")));
        Assert.Equal(new[] { "renodx-new.addon64" }, Directory.GetFiles(_game, "*.addon64").Select(f => Path.GetFileName(f)));
    }

    [Fact]
    public void MoveAside_SameFolderTwice_IsNoError()
    {
        InGame("renodx-old.addon64", "mine");
        Assert.Null(AddonFileNames.MoveAside(new[] { _game, _game + "\\" }, "renodx-old.addon64", out var keptAs));
        Assert.Equal("renodx-old.addon64.rhi-backup", keptAs);
    }

    [Fact]
    public void ReplacedAddonMessage_OnlyWhenThereIsSomethingToSay()
    {
        Assert.Null(MainViewModel.ReplacedAddonMessage(new InstalledModRecord()));
        Assert.Contains("renodx-a.addon64", MainViewModel.ReplacedAddonMessage(new InstalledModRecord { LeftoverAddon = "renodx-a.addon64" }));
        Assert.Contains("renodx-a.addon64.rhi-backup", MainViewModel.ReplacedAddonMessage(new InstalledModRecord { KeptAddon = "renodx-a.addon64.rhi-backup" }));
    }

    // ── Luma ─────────────────────────────────────────────────────────────────

    [Fact]
    public void NeedsBackup_OnlyForFilesThatArentLumas()
    {
        Assert.True(LumaService.NeedsBackup("libxess.dll", null, shadersManaged: false));
        Assert.True(LumaService.NeedsBackup("libxess.dll", Record("other.dll"), shadersManaged: false));
        Assert.False(LumaService.NeedsBackup("sub/libxess.dll", Record(@"sub\LIBXESS.dll"), shadersManaged: false));
        Assert.False(LumaService.NeedsBackup("Luma/Shaders/a.hlsl", null, shadersManaged: false));
        Assert.False(LumaService.NeedsBackup("Luma-Game.addon", null, shadersManaged: false));
        Assert.False(LumaService.NeedsBackup("reshade-shaders/Shaders/a.fx", null, shadersManaged: true));
        Assert.True(LumaService.NeedsBackup("reshade-shaders/Shaders/a.fx", null, shadersManaged: false));
    }

    [Fact]
    public void NeedsFirstSettings_NotForUpdates()
    {
        Assert.True(LumaService.NeedsFirstSettings(null, Record()));
        Assert.False(LumaService.NeedsFirstSettings(Record(), Record()));
        Assert.True(LumaService.NeedsFirstSettings(Record(), new LumaInstalledRecord { Standalone = true }));
    }

    [Fact]
    public void DroppedAddon_KeepsTheInstallsOtherFilesTracked()
    {
        var record = LumaService.RecordForDroppedAddon(Record("Luma-Game.addon", "libxess.dll"), "Game", @"C:\Games\Game", "Steam", "luma-game.addon");
        Assert.Equal(new[] { "Luma-Game.addon", "libxess.dll" }, record.InstalledFiles);

        var fresh = LumaService.RecordForDroppedAddon(null, "Game", @"C:\Games\Game", "Steam", "Luma-Game.addon");
        Assert.Equal(new[] { "Luma-Game.addon" }, fresh.InstalledFiles);
        Assert.Equal("Steam", fresh.Store);
    }

    [Fact]
    public void OnePerFolder_KeepsTheNewestWithAllFiles()
    {
        var older = Record("a.dll", "shared.dll");
        older.GameName = "Wiki name";
        older.InstalledAt = new DateTime(2026, 1, 1);
        var newer = Record("b.dll", "SHARED.dll");
        newer.InstallPath = @"c:\games\game\";
        newer.InstalledAt = new DateTime(2026, 2, 1);
        var other = new LumaInstalledRecord { GameName = "Other", InstallPath = @"C:\Games\Other" };

        var merged = LumaService.OnePerFolder(new List<LumaInstalledRecord> { newer, other, older });

        Assert.Equal(2, merged.Count);
        Assert.Equal("Game", merged[0].GameName);
        Assert.Equal(new[] { "b.dll", "SHARED.dll", "a.dll" }, merged[0].InstalledFiles);
    }

    [Fact]
    public async Task LumaInstall_BacksUpTheGamesFile_AndUninstallPutsItBack()
    {
        var dll = InGame("libxess.dll", "game");
        var luma = NewLuma();
        var zip = Zip(("Luma/Shaders/a.hlsl", "s"), ("Luma-Game.addon", "a"), ("libxess.dll", "luma"));

        await luma.InstallFromArchiveAsync(zip, _game, is32Bit: false, gameName: "Game");
        // A reinstall must not take Luma's own file for the game's
        var record = await luma.InstallFromArchiveAsync(zip, _game, is32Bit: false, gameName: "Game");
        Assert.Equal("luma", File.ReadAllText(dll));
        Assert.Equal("game", File.ReadAllText(dll + ".original"));

        luma.Uninstall(record);
        Assert.Equal("game", File.ReadAllText(dll));
        Assert.False(File.Exists(dll + ".original"));
        Assert.False(File.Exists(Path.Combine(_game, "Luma-Game.addon")));
        Assert.Null(LumaService.GetRecordByPath(_game));
    }

    [Fact]
    public async Task LumaInstall_FailedFirstTry_LeavesNothingARetryTakesForTheGames()
    {
        var locked = InGame("zz_locked.dll", "game's own");
        var game = InGame("game.dll", "the game's");
        var zip = Zip(("libxess.dll", "luma"), ("game.dll", "luma game"), ("zz_locked.dll", "luma locked"));
        var luma = NewLuma();

        using (File.Open(locked, FileMode.Open, FileAccess.Read, FileShare.Read))
            await Assert.ThrowsAnyAsync<IOException>(() => luma.InstallFromArchiveAsync(zip, _game, is32Bit: false, gameName: "Game"));
        Assert.False(File.Exists(Path.Combine(_game, "libxess.dll")));
        Assert.Equal("the game's", File.ReadAllText(game));
        Assert.Empty(Directory.GetFiles(_game, "*.original"));

        luma.Uninstall(await luma.InstallFromArchiveAsync(zip, _game, is32Bit: false, gameName: "Game"));
        Assert.False(File.Exists(Path.Combine(_game, "libxess.dll")));
        Assert.Equal("the game's", File.ReadAllText(game));
        Assert.Equal("game's own", File.ReadAllText(locked));
    }

    [Fact]
    public async Task LumaUpdate_Failed_PutsTheOldVersionBack_RetryLeavesNoOriginal()
    {
        var luma = NewLuma();
        var v1 = await luma.InstallFromArchiveAsync(Zip(("libxess.dll", "luma 1"), ("zz_locked.dll", "locked 1")), _game, is32Bit: false, gameName: "Game");
        var zip2 = Zip(("libxess.dll", "luma 2"), ("zz_locked.dll", "locked 2"));
        var dll = Path.Combine(_game, "libxess.dll");

        using (File.Open(Path.Combine(_game, "zz_locked.dll"), FileMode.Open, FileAccess.Read, FileShare.Read))
            await Assert.ThrowsAnyAsync<IOException>(() => luma.InstallFromArchiveAsync(zip2, _game, is32Bit: false, gameName: "Game"));
        Assert.Equal("luma 1", File.ReadAllText(dll));

        var v2 = await luma.InstallFromArchiveAsync(zip2, _game, is32Bit: false, gameName: "Game");
        Assert.Equal("luma 2", File.ReadAllText(dll));
        Assert.Empty(Directory.GetFiles(_game, "*.original"));
        luma.Uninstall(v2);
        Assert.False(File.Exists(dll));
        Assert.NotNull(v1);
    }

    [Fact]
    public async Task Luma_GamesFileCameBack_UpdateBacksItUp_UninstallKeepsIt()
    {
        var zip = Zip(("libxess.dll", "luma"));
        var luma = NewLuma();
        var record = await luma.InstallFromArchiveAsync(zip, _game, is32Bit: false, gameName: "Game");
        var dll = InGame("libxess.dll", "the game's, from a game update");

        record = await luma.InstallFromArchiveAsync(zip, _game, is32Bit: false, gameName: "Game");
        Assert.Equal("the game's, from a game update", File.ReadAllText(dll + ".original"));

        File.Move(dll + ".original", dll, overwrite: true); // another component put it back
        luma.Uninstall(record);
        Assert.Equal("the game's, from a game update", File.ReadAllText(dll));
    }

    [Fact]
    public async Task LumaUninstall_KeepsReplacementWithSameSizeAndWriteTime()
    {
        var luma = NewLuma();
        var record = await luma.InstallFromArchiveAsync(Zip(("libxess.dll", "luma")), _game,
            is32Bit: false, gameName: "Game");
        var dll = Path.Combine(_game, "libxess.dll");
        var stamp = File.GetLastWriteTimeUtc(dll);
        Assert.True(LumaService.IsLumaCopy(_game, "libxess.dll"));
        File.WriteAllText(dll, "game");
        File.SetLastWriteTimeUtc(dll, stamp);
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(dll));
        Assert.Equal(4L, new FileInfo(dll).Length);
        Assert.False(LumaService.IsLumaCopy(_game, "libxess.dll"));

        luma.Uninstall(record);
        Assert.Equal("game", File.ReadAllText(dll));
        Assert.False(File.Exists(dll + ".original"));
    }

    [Fact]
    public void LumaSettingsWereReset_NotWhenTheUserClearedTheKeys()
    {
        Assert.True(AuxInstallService.LumaSettingsWereReset(_game));
        InGame("reshade.ini", "[GENERAL]\r\nA=1\r\n");
        Assert.True(AuxInstallService.LumaSettingsWereReset(_game));
        InGame("reshade.ini", "[GENERAL]\r\nA=1\r\n[Luma]\r\n");
        Assert.False(AuxInstallService.LumaSettingsWereReset(_game));
    }

    [Fact]
    public async Task LumaInstall_ArchiveWithSeveralGames_InstallsOnlyTheChosenOne()
    {
        var zip = Zip(
            ("Game A/Luma/a.hlsl", "s"), ("Game A/Luma-A.addon", "a"),
            ("Game B/Luma/b.hlsl", "s"), ("Game B/Luma-B.addon", "b"));

        await NewLuma().InstallFromArchiveAsync(zip, _game, is32Bit: false, gameName: "Game",
            folderPicker: _ => Task.FromResult<string?>("Game B"));

        Assert.True(File.Exists(Path.Combine(_game, "Luma-B.addon")));
        Assert.False(File.Exists(Path.Combine(_game, "Luma-A.addon")));
        Assert.False(Directory.Exists(Path.Combine(_game, "Game A")));
    }

    // ── Picking the game ─────────────────────────────────────────────────────

    private static GameCardViewModel Card(string name, string store, string? nexus = null) =>
        new() { GameName = name, Source = store, NexusUrl = nexus };

    [Fact]
    public void Picker_TellsStoreCopiesApart()
    {
        var cards = new[] { Card("Control", "Steam"), Card("Prey", "GOG"), Card("Control", "Epic") };
        Assert.Equal(new[] { "Control (Steam)", "Prey", "Control (Epic)" }, DragDropHandler.PickerNames(cards));
        Assert.Same(cards[2], DragDropHandler.PickedGame(cards, 2));
        Assert.Null(DragDropHandler.PickedGame(cards, -1));
    }

    [Fact]
    public void NxmLink_PrefersTheSelectedCopy()
    {
        const string url = "https://www.nexusmods.com/control/mods/12";
        var steam = Card("Control", "Steam", url);
        var epic = Card("Control", "Epic", url);
        var cards = new[] { Card("Prey", "GOG"), steam, epic };
        var link = new NxmLink("control", 12, 1, "", "", "");

        Assert.Same(epic, MainViewModel.FindNxmCard(cards, epic, link));
        Assert.Same(steam, MainViewModel.FindNxmCard(cards, cards[0], link));
        Assert.Null(MainViewModel.FindNxmCard(cards, epic, link with { ModId = 13 }));
    }
}
