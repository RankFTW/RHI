using System.IO.Compression;
using System.Text.Json.Nodes;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using Xunit;
using Bridge = RenoDXCommander.Services.NrNexusBridgeInstall;

namespace RenoDXCommander.Tests;

public sealed partial class NrNexusBridgePackageTests
{
    private string InstallWithAddonPath(string folder, int bits = 32)
    {
        var exe = AddGame("game.exe", bits == 64);
        File.WriteAllText(FileInGame("ReShade.ini"), $"[ADDON]\nAddonPath=.\\{folder}\n");
        var game = Bridge.Select(GameRoot, exe, GraphicsApiType.DirectX10, bits == 32, null);
        Bridge.Install(GameRoot, game, StandaloneKit(), null, Version, null, Log);
        var frontend = Path.Combine(FileInGame(folder), Bridge.Frontend(bits));
        Assert.True(File.Exists(frontend));
        return frontend;
    }

    private LumaService AddonPathLuma() => new(_offline, InstallFolderMigrationTests.FakeStore.Create<IAuxFileService>(out _),
        TestEnvironment.NewReleaseClient(_offline));

    private string AddonArchive(string name)
    {
        var archive = Path.Combine(_root, "addon.zip");
        using var zip = ZipFile.Open(archive, ZipArchiveMode.Create);
        using var writer = new StreamWriter(zip.CreateEntry(name).Open());
        writer.Write("Luma copy");
        return archive;
    }

    [Theory]
    [InlineData(32, false)]
    [InlineData(64, true)]
    public void BridgeAddonOwnershipFollowsTheReceiptEvenAfterAnIniEdit(int bits, bool borrowed)
    {
        var front = InstallWithAddonPath("extras", bits);
        var fileName = Bridge.Frontend(bits);
        var receipt = FileInGame(Bridge.Carrier + "/rhi-bridge-install.json");
        if (borrowed)
        {
            // Simulate the borrowed-host receipt without installing an official binary.
            var record = JsonNode.Parse(File.ReadAllText(receipt))!;
            record["Game"]!["BorrowedHost"] = true;
            Assert.True(record["Files"]!.AsObject().Remove("dxgi.dll"));
            File.WriteAllText(receipt, record.ToJsonString());
        }
        Assert.Equal(borrowed, Bridge.InstalledTarget(GameRoot).BorrowedHost);
        File.WriteAllText(FileInGame("ReShade.ini"), "[ADDON]\nAddonPath=.\\elsewhere\n");
        var other = Path.Combine(ModInstallService.GetAddonDeployPath(GameRoot), fileName);
        File.WriteAllText(other, "unrelated");
        File.WriteAllText(FileInGame(fileName), "old tracked copy");
        Assert.True(AddonPackService.IsBridgeAddon(GameRoot, front.ToUpperInvariant()));
        Assert.True(AddonPackService.IsBridgeAddon(GameRoot, FileInGame(Bridge.Carrier + "/" + NrNexusService.Addon64)));
        Assert.False(AddonPackService.IsBridgeAddon(GameRoot, FileInGame(NrNexusService.Addon64)));
        Assert.False(AddonPackService.IsBridgeAddon(GameRoot, FileInGame("extras/" + Bridge.Frontend(bits == 32 ? 64 : 32))));
        Assert.False(AddonPackService.IsBridgeAddon(GameRoot, other));
        var tracker = new Dictionary<string, HashSet<string>> { [GameRoot] = [fileName] };
        AddonPackService.MoveOutOfGameRoot(tracker, GameRoot, Path.GetDirectoryName(other)!, [fileName]);
        Assert.False(File.Exists(FileInGame(fileName)));
        Assert.True(File.Exists(front));
        File.Delete(front);
        Assert.True(AddonPackService.IsBridgeAddon(GameRoot, front));
        File.WriteAllText(receipt, "{");
        Assert.True(AddonPackService.IsBridgeAddon(GameRoot, front));
        Assert.False(AddonPackService.IsBridgeAddon(GameRoot, other));
    }

    [Fact]
    public async Task AddonPackAndLumaCannotFillAnAbsentButOwnedBridgeSlot()
    {
        string front = InstallWithAddonPath("extras");
        var name = Path.GetFileName(front);
        var staged = Path.Combine(AddonPackService.GetStagingDir(), name);
        var packs = new AddonPackService(_offline);
        using (var writer = new StreamWriter(File.Open(staged, FileMode.CreateNew))) writer.Write("other package");
        try
        {
            var extras = Path.GetDirectoryName(front)!;
            var original = File.ReadAllBytes(front);
            AddonPackService.TrackAddonDeployment(extras, name);
            packs.DeployAddonsForGame("game", GameRoot, true, false, []);
            Assert.Equal(original, File.ReadAllBytes(front));
            File.Delete(front);
            packs.DeployAddonsForGame("game", GameRoot, true, false, [Path.GetFileNameWithoutExtension(name)]);
            Assert.False(File.Exists(front));
            var archive = AddonArchive(name);
            await Assert.ThrowsAsync<LumaInstallRefusedException>(() =>
                AddonPathLuma().InstallFromArchiveAsync(archive, GameRoot, true, mergeIni: false));
            Assert.False(File.Exists(front));
            Assert.False(File.Exists(front + ".original"));
        }
        finally
        {
            AddonPackService.UntrackAddonDeployment(Path.GetDirectoryName(front)!, name);
            File.Delete(staged);
        }
    }

    [Theory]
    [InlineData("extras")]
    [InlineData(@"Luma\plugins")]
    public async Task StaleLumaRowsKeepOnlyTheOwnedBridgePath(string folder)
    {
        var front = InstallWithAddonPath(folder);
        var original = File.ReadAllBytes(front);
        var name = Path.GetFileName(front);
        var luma = AddonPathLuma();
        var stale = new LumaInstalledRecord { GameName = "game", InstallPath = GameRoot, InstalledFiles = [name] };
        File.WriteAllText(FileInGame(name), "old tracked copy");
        luma.SaveLumaRecord(stale);
        try
        {
            await luma.InstallFromArchiveAsync(AddonArchive("Luma-main.addon32"), GameRoot, true, mergeIni: false);
            Assert.False(File.Exists(FileInGame(name)));
            Assert.Equal(original, File.ReadAllBytes(front));
            luma.Uninstall(stale); // relative to the current AddonPath
            Assert.Equal(original, File.ReadAllBytes(front));
            stale.InstalledFiles = [Path.GetRelativePath(GameRoot, front)];
            luma.Uninstall(stale); // relative to the game folder
            Assert.Equal(original, File.ReadAllBytes(front));
        }
        finally { LumaService.RemoveRecordByPath(GameRoot); }
    }
}
