using System.IO.Compression;
using System.Net.Http;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Xunit;

namespace RenoDXCommander.Tests;

public sealed class NrNexusBridgeReShadeTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("rhi-bridge-host-").FullName;
    private readonly HttpClient _http = new();

    public void Dispose()
    {
        _http.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private static GameCardViewModel Card(string path, GraphicsApiType api = GraphicsApiType.DirectX11) => new()
    {
        GameName = "Bridge test", Source = "Steam", InstallPath = path, GraphicsApi = api,
        RsStatus = GameStatus.Installed, RsInstalledFile = "dxgi.dll",
        RsRecord = new AuxInstalledRecord
        {
            GameName = "Bridge test", InstallPath = path, InstalledAs = "dxgi.dll",
            AddonType = AuxInstallService.TypeReShade, Channel = AuxInstallService.ChannelCustom,
        },
    };

    private string Folder(string name) => Directory.CreateDirectory(Path.Combine(_root, name)).FullName;

    [Theory]
    [InlineData(32)]
    [InlineData(64)]
    public async Task DirectInstallRenameAndRemovalRefuseAnIncompleteBridge(int bits)
    {
        string frontend = NrNexusBridgeInstall.Frontend(bits);
        File.WriteAllText(Path.Combine(_root, frontend), "frontend");
        var host = Path.Combine(_root, "dxgi.dll");
        var ini = Path.Combine(_root, "ReShade.ini");
        File.WriteAllText(host, "private host");
        File.WriteAllText(ini, "[NR-Nexus-Bridge]\r\nEnabled=1\r\n");
        var service = new AuxInstallService(_http, null!);
        var card = Card(_root);
        Assert.True(MainViewModel.RefuseBridgeReShadeChange(card));
        Assert.Equal(AuxInstallService.BridgeReShadeMessage, card.RsActionMessage);
        Assert.Equal(GameStatus.Installed, card.RsStatus);
        Assert.NotNull(AuxInstallService.ReShadeTargetBlockedReason(card.GameName, _root, "d3d9.dll"));
        await Assert.ThrowsAsync<ReShadeInstallRefusedException>(() =>
            service.InstallReShadeAsync(card.GameName, _root, use32Bit: bits == 32, filenameOverride: "d3d9.dll"));
        var rename = AuxInstallService.RenameReShadeDll(card.GameName, _root, "dxgi.dll", "d3d9.dll");
        Assert.False(rename.Renamed);
        Assert.Equal(AuxInstallService.BridgeReShadeMessage, rename.Error);
        Assert.Throws<ReShadeInstallRefusedException>(() => service.Uninstall(card.RsRecord!));
        Assert.Throws<ReShadeInstallRefusedException>(() => AuxInstallService.CopyRsIni(_root));
        AuxInstallService.MergeRsIni(_root);
        AuxInstallService.MergeRsVulkanIni(_root);
        Assert.Equal("[NR-Nexus-Bridge]\r\nEnabled=1\r\n", File.ReadAllText(ini));
        Assert.Equal("private host", File.ReadAllText(host));
        Assert.False(File.Exists(Path.Combine(_root, "d3d9.dll")));
        Assert.False(File.Exists(host + ".original"));
    }

    [Fact]
    public void ScopeFollowsTheExactInstallationAndTrackedRendererFolder()
    {
        var game = Folder("game");
        var other = Folder("other");
        var carrier = Folder(Path.Combine("game", NrNexusBridgeInstall.Carrier));
        var bin = Folder(Path.Combine("game", "bin"));
        Assert.False(AuxInstallService.HasBridgeReShade(game));
        File.WriteAllText(Path.Combine(carrier, "rhi-bridge-install.json"), "{broken");
        Assert.True(AuxInstallService.HasBridgeReShade(game));
        Assert.True(AuxInstallService.HasBridgeReShade(carrier));
        Assert.False(AuxInstallService.HasBridgeReShade(bin));
        File.WriteAllText(Path.Combine(game, "portal2.exe"), "");
        Assert.False(AuxInstallService.HasBridgeReShade(bin));
        Assert.True(RhiInstallManifest.TrySetComponent(game, NrNexusService.Component,
            [@"bin\d3d9.dll", @"NR-Nexus-Carrier\rhi-bridge-install.json"]));
        Assert.True(AuxInstallService.HasBridgeReShade(bin + Path.DirectorySeparatorChar));
        Assert.False(AuxInstallService.HasBridgeReShade(other));
        Assert.False(AuxInstallService.HasBridgeReShade(null));
        Assert.False(AuxInstallService.HasBridgeReShade(Folder(Path.Combine("game", "sibling"))));
        var card = Card(other);
        card.RsRecord!.InstallPath = game;
        Assert.False(MainViewModel.RefuseBridgeReShadeChange(card));
        Assert.True(MainViewModel.RefuseBridgeReShadeChange(card, removeRecordFiles: true));
    }

    [Fact]
    public async Task BatchAndCustomUpdatesIgnorePrivateHostsBeforeChoosingAnySharedLayer()
    {
        var game = Folder("game");
        var other = Folder("other");
        File.WriteAllText(Path.Combine(game, NrNexusBridgeInstall.Frontend(32)), "frontend");
        var dx = Card(game);
        var vk = Card(game, GraphicsApiType.Vulkan);
        var channels = new Dictionary<string, string> { [vk.GameName] = AuxInstallService.ChannelCustom };
        Assert.False(CustomReShadeHashService.IsOnCustomChannel(dx, channels));
        Assert.False(CustomReShadeHashService.IsOnCustomChannel(vk, channels));
        Assert.True(CustomReShadeHashService.IsOnCustomChannel(Card(other), channels));
        Assert.True(CustomReShadeHashService.IsOnCustomChannel(Card(other, GraphicsApiType.Vulkan), channels));
        var service = new UpdateOrchestrationService(null!, null!, null!, null!, null!, null!, _http);
        await service.UpdateAllReShadeAsync([dx, vk], null!, null!, () => { },
            manifestDllResolver: _ => throw new InvalidOperationException("Unexpected DX update."),
            channelResolver: (_, _) => throw new InvalidOperationException("Unexpected global Vulkan layer selection."));
        Assert.False(dx.RsIsInstalling);
        Assert.False(vk.RsIsInstalling);
        Assert.Equal(GameStatus.Installed, vk.RsStatus);
    }

    [Fact]
    public void StaleAddonTrackerPreservesOnlyTheBridgeFrontend()
    {
        var sub = Folder("addons");
        string frontend = NrNexusBridgeInstall.Frontend(32);
        string[] names = [frontend, "normal.addon32"];
        foreach (var name in names)
        {
            File.WriteAllText(Path.Combine(_root, name), "original");
            File.WriteAllText(Path.Combine(sub, name), "new");
        }
        var tracker = new Dictionary<string, HashSet<string>> { [_root] = new(names) };
        AddonPackService.MoveOutOfGameRoot(tracker, _root, sub, names);
        Assert.Equal("original", File.ReadAllText(Path.Combine(_root, frontend)));
        Assert.False(File.Exists(Path.Combine(_root, names[1])));
        Assert.False(AddonPackService.IsBridgeAddon(_root, NrNexusService.Addon64));
    }

    [Theory]
    [InlineData("dxgi.dll")]
    [InlineData("d3d9.dll")]
    public async Task LumaRefusesHostAndWrapperReplacementBeforeMovingReShade(string proxy)
    {
        var game = Folder("game");
        File.WriteAllText(Path.Combine(game, NrNexusBridgeInstall.Frontend(32)), "frontend");
        string host = Path.Combine(game, proxy);
        File.WriteAllText(host, "private host");
        string archive = Path.Combine(_root, "Luma.zip");
        using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
        {
            if (proxy == "d3d9.dll") zip.CreateEntry("dgVoodoo.conf");
            using var writer = new StreamWriter(zip.CreateEntry(proxy).Open());
            writer.Write("new host");
        }
        var service = new LumaService(_http, InstallFolderMigrationTests.FakeStore.Create<IAuxFileService>(out _),
            TestEnvironment.NewReleaseClient(_http));
        await Assert.ThrowsAsync<LumaInstallRefusedException>(() =>
            service.InstallFromArchiveAsync(archive, game, is32Bit: true,
                beforeExtract: _ => throw new InvalidOperationException("Unexpected ReShade relocation.")));
        Assert.Equal("private host", File.ReadAllText(host));
        Assert.False(File.Exists(host + ".original"));
        Assert.False(File.Exists(Path.Combine(game, "dgVoodoo.conf")));
    }
}
