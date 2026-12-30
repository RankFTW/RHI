using RenoDXCommander.Models;
using RenoDXCommander.Services;
using Xunit;
using Bridge = RenoDXCommander.Services.NrNexusBridgeInstall;
using Nexus = RenoDXCommander.Services.NrNexusService;
using API = RenoDXCommander.Models.GraphicsApiType;

namespace RenoDXCommander.Tests;

public sealed partial class NrNexusBridgePackageTests
{
    private string GameRoot => Directory.CreateDirectory(Path.Combine(_root, "game")).FullName;
    private string FileInGame(string name) => Path.Combine(GameRoot, name);
    private string AddGame(string name, bool x64 = false)
    {
        var exe = FileInGame(name);
        File.WriteAllBytes(exe, Pe(name, !x64));
        return exe;
    }

    private NrNexusBridgePackage.Verified Staged()
    {
        var zip = Make();
        return Resolver.StageLocal(zip.Bridge, zip.Full, zip.Index, Target);
    }

    private static void Log(string message) { }

    private sealed class BridgeReporter : ICrashReporter
    {
        public bool VerboseLogging { get; set; }
        public void Log(string message) { }
        public void WriteCrashReport(string source, Exception? ex, bool isTerminating = false, string? note = null) { }
    }

    [Fact]
    public void V3Config_AutoFullscreenUsesSource_FgAndSceneUseCarrier()
    {
        var exe = AddGame("game.exe");
        var target = Bridge.Select(GameRoot, exe, API.DirectX10, true, null);
        var assets = Make(schema2: true, version: "3.0.0");
        var kit = Resolver.StageLocal(assets.Bridge, assets.Full, assets.Index, Target);
        Bridge.Install(GameRoot, target, kit, null, kit.Version, null, Log);
        Assert.Equal("3.0.0", Nexus.InstalledConfigVersion(GameRoot));
        var edits = new Dictionary<string, string?> {
            [NrNexusFg.Fullscreen] = "2", [NrNexusFg.Input] = "5",
            [NrNexusFg.SceneFeed] = "0", [NrNexusFg.Model] = "3",
            [NrNexusFg.Backend] = "3", [NrNexusFg.FrayxelHud] = "1" };
        Assert.True(Nexus.WriteIniValues(GameRoot, NrNexusFg.Complete(Nexus.ReadIniSection(GameRoot), edits, Nexus.InstalledConfigVersion(GameRoot))));
        foreach (var (k, v) in edits) Assert.Equal(v, Nexus.ReadIniSection(GameRoot)[k]);
        Assert.Contains("NRFullscreenMode=2", File.ReadAllText(FileInGame("ReShade.ini")));
        var carrier = File.ReadAllText(FileInGame(Bridge.Carrier + "/ReShade.ini"));
        Assert.DoesNotContain("NRFullscreenMode=", carrier);
        Assert.Contains("NRFrameGenerationInput=5", carrier);
        Assert.Contains("NRSceneFeed=0", carrier);
        Assert.DoesNotContain("NRSceneFeed=", File.ReadAllText(FileInGame("ReShade.ini")));
        var known = MainWindow.NexusConfigKeys(GameRoot);
        Assert.Contains(NrNexusFg.SceneFeed, known);
        Assert.Contains(NrNexusFg.FrayxelQuality, known);
        Assert.DoesNotContain(NrNexusFg.OpticalFlow, known);
    }

    [Fact]
    public async Task PrivateSrSelectionUsesTheInstalledCarrierPath()
    {
        var exe = AddGame("game.exe");
        var target = Bridge.Select(GameRoot, exe, API.DirectX10, true, null);
        var zip = Make(withSr: true);
        var kit = Resolver.StageLocal(zip.Bridge, zip.Full, zip.Index, Target);
        var native = FileInGame(Nexus.SrDllName);
        File.WriteAllText(native, "game SR");
        Bridge.Install(GameRoot, target, kit, null, Version, null, Log);
        var path = Nexus.SrDllPath(GameRoot);
        var alternate = File.ReadAllBytes(path);
        alternate[0x50] ^= 0xf;
        var cache = Directory.CreateDirectory(Path.Combine(TestEnvironment.DataDir, "DLSS", "94.7.8.0"));
        File.WriteAllBytes(Path.Combine(cache.FullName, Nexus.SrDllName), alternate);
        var service = new Nexus(_offline, new BridgeReporter(), null!);
        await service.ReplaceSrDllAsync(GameRoot, "94.7.8", new DlssStreamlineService(_offline));
        Assert.Equal(alternate, File.ReadAllBytes(path));
        Assert.Equal("game SR", File.ReadAllText(native));
        Assert.Equal((Version, Version), Nexus.ReadMarker(GameRoot));
        Bridge.Uninstall(GameRoot, Log);
        Assert.False(File.Exists(path));
        Assert.Equal("game SR", File.ReadAllText(native));
    }

    [Theory]
    [InlineData("player.json")]
    [InlineData("ReShade64.dll")]
    public void ExtraLayerFilesAreRejectedBeforeInstallationAndAtLaunch(string foreignName)
    {
        var exe = AddGame("game.exe");
        var game = Bridge.Select(GameRoot, exe, API.Vulkan, true, null);
        var layer = Directory.CreateDirectory(FileInGame(Bridge.Carrier + "/Vulkan")).FullName;
        var extra = Path.Combine(layer, foreignName);
        File.WriteAllText(extra, "keep");
        var kit = Staged();
        Assert.Throws<InvalidDataException>(() => Bridge.Install(GameRoot, game, kit, null, Version, null, Log));
        Assert.False(Bridge.HasLayout(GameRoot));
        Assert.Equal("keep", File.ReadAllText(extra));
        File.Delete(extra);
        Bridge.Install(GameRoot, game, kit, null, Version, null, Log);
        Assert.True(Bridge.IsInstalled(GameRoot));
        File.WriteAllText(extra, "keep");
        Assert.False(Bridge.IsInstalled(GameRoot));
        Assert.Throws<InvalidDataException>(() => Bridge.LaunchProfile(GameRoot));
        Bridge.Uninstall(GameRoot, Log);
        Assert.Equal("keep", File.ReadAllText(extra));
    }

    [Theory]
    [InlineData(API.DirectX9, 32, "d3d9.dll")]
    [InlineData(API.DirectX10, 64, "dxgi.dll")]
    [InlineData(API.DirectX11, 32, "dxgi.dll")]
    [InlineData(API.DirectX12, 32, "dxgi.dll")]
    [InlineData(API.OpenGL, 32, "opengl32.dll")]
    [InlineData(API.OpenGL, 64, "opengl32.dll")]
    [InlineData(API.Vulkan, 32, null)]
    public void OnlySelectedFrontendAndSeparateCarrierAreInstalled(API api, int bits, string? proxy)
    {
        var exe = AddGame("game.exe", bits == 64);
        Assert.True(Nexus.ShouldUseBridge(api, bits == 32));
        var target = Bridge.Select(GameRoot, exe, api, bits == 32, null);
        Assert.Equal(proxy, target.Proxy);
        var kit = Staged();
        Bridge.Install(GameRoot, target, kit, null, Version, null, Log);
        Assert.True(Nexus.IsInstalledIn(GameRoot));
        Assert.True(Nexus.IsRhiInstalled(GameRoot));
        Assert.True(Nexus.SupportsFullscreenMode(GameRoot));
        Assert.Equal((Version, Version), Nexus.ReadMarker(GameRoot));
        Assert.False(File.Exists(FileInGame(Nexus.Addon64)));
        Assert.False(File.Exists(FileInGame(Bridge.Frontend(96 - bits))));
        Assert.True(File.Exists(FileInGame(Bridge.Frontend(bits))));
        var profile = Assert.IsType<NrNexusLaunchProfile>(Bridge.LaunchProfile(GameRoot));
        Assert.Equal(bits, profile.Bits);
        Assert.Equal(exe, profile.ExePath);
        Assert.False(profile.DpiAware);
        if (proxy == null)
        {
            Assert.NotNull(profile.LayerDirectory);
            Assert.True(File.Exists(Path.Combine(profile.LayerDirectory!, $"ReShade{bits}.json")));
            Assert.False(File.Exists(FileInGame("dxgi.dll")));
        }
        else
        {
            Assert.Null(profile.LayerDirectory);
            Assert.True(File.Exists(FileInGame(proxy)));
        }
        Assert.Empty(Nexus.ShaderFilesFor(GameRoot));
        var settings = new Dictionary<string, string?>
        {
            ["NRFullscreenMode"] = "1", ["NRBridgeDpiAware"] = "1",
            ["NRHdrRhiPeakNits"] = "800", ["NRPasses"] = "3"
        };
        if (api == API.DirectX9) settings.Add("NRBridgeUpgradeD3D9", "1");
        Assert.True(Nexus.WriteIniValues(GameRoot, settings));
        var config = Nexus.ReadIniSection(GameRoot);
        foreach (var (key, expected) in settings) Assert.Equal(expected, config[key]);
        Assert.True(Bridge.LaunchProfile(GameRoot)!.DpiAware);
        string ini = FileInGame("ReShade.ini"), privateIni = FileInGame(Bridge.Carrier + "/ReShade.ini");
        Assert.DoesNotContain("NRPasses=", File.ReadAllText(ini));
        Assert.DoesNotContain("NRFullscreenMode=", File.ReadAllText(privateIni));
        if (api == API.DirectX9) Assert.Contains("[NR-Nexus-Bridge]\r\nUpgradeD3D9=1", File.ReadAllText(ini));
        Assert.False(Nexus.WriteIniValues(GameRoot, new Dictionary<string, string?> { ["NRFullscreenMode"] = "2" }));
        var keep = FileInGame(Bridge.Carrier + "/player.ini");
        File.WriteAllText(keep, "user");
        Bridge.Install(GameRoot, target, kit, null, null, null, Log);
        Assert.Null(Nexus.ReadMarker(GameRoot).Pinned);
        Assert.Equal("3", Nexus.ReadIniSection(GameRoot)["NRPasses"]);
        Bridge.Uninstall(GameRoot, Log);
        Assert.False(Nexus.IsInstalledIn(GameRoot));
        Assert.False(Nexus.IsRhiInstalled(GameRoot));
        Assert.False(Bridge.HasLayout(GameRoot));
        Assert.Equal("user", File.ReadAllText(keep));
        Assert.True(File.Exists(privateIni));
        Assert.True(File.Exists(exe));
        Assert.False(File.Exists(FileInGame(Bridge.Frontend(bits))));
    }

    [Theory]
    [InlineData(API.DirectX9, "shaderapidx9.dll", "d3d9.dll")]
    [InlineData(API.DirectX11, "shaderapidx11.dll", "d3d11.dll")]
    [InlineData(API.DirectX11, "rendersystemdx11.dll", "d3d11.dll")]
    public void RendererFolderAndExistingSettingsSurviveOwnedBasePathRoundtrip(API api, string module, string proxy)
    {
        var exe = AddGame("renamed.exe");
        var bin = Directory.CreateDirectory(FileInGame("bin")).FullName;
        File.WriteAllBytes(Path.Combine(bin, module), Pe(module, x86: true, import: proxy));
        string ini = FileInGame("ReShade.ini");
        File.WriteAllText(ini, "[GENERAL]\r\nKey=kept\r\n[RenoDX.DLSS5]\r\nNRPasses=2\r\nNRFullscreenMode=1\r\n");
        Bridge.Install(GameRoot, Bridge.Select(GameRoot, exe, api, true, null), Staged(), null, null, null, Log);
        Assert.True(File.Exists(Path.Combine(bin, proxy)));
        Assert.False(File.Exists(FileInGame(proxy)));
        Assert.True(Bridge.IsInstalled(bin));
        Assert.True(Nexus.IsRhiInstalled(bin));
        Assert.True(AuxInstallService.HasBridgeReShade(bin));
        Assert.Equal(GameRoot, Bridge.InstalledRoot(bin));
        Assert.Equal(exe, Bridge.LaunchProfile(bin)!.ExePath);
        Assert.Equal(FileInGame(Bridge.Carrier), Nexus.AddonDir(bin));
        Assert.Equal(api, Bridge.ReadApi(bin));
        Assert.Equal(32, Bridge.ReadBits(bin));
        Assert.Contains("BasePath=..", File.ReadAllText(ini));
        Assert.Equal("2", Nexus.ReadIniSection(bin)["NRPasses"]);
        Bridge.WriteConfig(bin, new Dictionary<string, string?> { ["NRFullscreenMode"] = "0" }, Log);
        Assert.Equal("0", Nexus.ReadIniSection(GameRoot)["NRFullscreenMode"]);
        File.AppendAllText(ini, "\r\n[USER]\r\nChange=true\r\n");
        Bridge.Uninstall(bin, Log);
        Assert.False(File.Exists(Path.Combine(bin, proxy)));
        Assert.True(File.Exists(Path.Combine(bin, module)));
        Assert.DoesNotContain("BasePath=", File.ReadAllText(ini));
        Assert.Contains("Change=true", File.ReadAllText(ini));
        Assert.Contains("Key=kept", File.ReadAllText(ini));
    }

    [Fact]
    public void BridgePeakUsesTheCarrierAndKeepsThePlayersPeakAcrossModeChangesAndUpgrades()
    {
        var exe = AddGame("Player.exe");
        var bin = Directory.CreateDirectory(FileInGame("bin")).FullName;
        File.WriteAllBytes(Path.Combine(bin, "shaderapidx9.dll"), Pe("shaderapidx9.dll", x86: true, import: "d3d9.dll"));
        var front = FileInGame("ReShade.ini");
        var back = FileInGame(Bridge.Carrier + "/ReShade.ini");
        File.WriteAllText(front, "[RenoDX.DLSS5]\nNRHdrPeakNits=1200\nNRHdrRhiPeakNits=850\nNRHdrBackend=2\n");
        var kit = StandaloneKit();
        var target = Bridge.Select(GameRoot, exe, API.DirectX9, true, null);
        Bridge.Install(GameRoot, target, kit, null, Version, null, Log);
        Assert.False(File.Exists(Path.Combine(bin, "ReShade.ini")));
        Assert.Equal("850", Nexus.ReadRhiPeakNits(bin));
        File.WriteAllText(back, File.ReadAllText(back).Replace("NRHdrPeakNits=1200", "NRHdrPeakNits=1350")
            .Replace("NRHdrRhiPeakNits=850", "NRHdrRhiPeakNits=950"));
        Bridge.Install(bin, Bridge.InstalledTarget(bin), kit, null, Version, null, Log);
        Assert.Equal("950", Nexus.ReadRhiPeakNits(bin));
        Assert.True(Nexus.WriteRhiPeakNits(bin, 950)); // the Carrier is current but the front end is stale
        Assert.Equal("950", Nexus.ReadLocalSection(GameRoot)[Nexus.RhiPeakNitsKey]);

        bool bound = true;
        bool Owns(DisplayModeContext c) => bound && c.GameName == "Player" && c.InstallPath == bin;
        var ctx = new DisplayModeContext { GameName = "Player", Store = "Steam", InstallPath = bin, OwnsNexusBridge = Owns };
        var store = new DisplayModeStore();
        const string key = DisplayModeItemKeys.NexusPeakNits;
        store.CreateCustom(ctx.Key);
        store.SetInCustom(ctx.Key, key, true);
        store.SetCustomValue(ctx.Key, key, "1100");
        var modes = new DisplayModeService(store)
        {
            GlobalValue = (_, k) => k == key ? Nexus.ResolvePeakNits(true, true, 2000).ToString() : null,
            OwnsNexusBridge = Owns,
        };
        Assert.Equal(1, modes.Switch(ctx, DisplayModeStore.CustomId).WrittenCount);
        Assert.Equal("1100", Nexus.ReadRhiPeakNits(bin));
        Assert.Equal("1100", Nexus.ReadLocalSection(GameRoot)[Nexus.RhiPeakNitsKey]);
        var keep = Assert.IsType<Action>(modes.Keep(bin, DisplayModeItemKeys.ReShadeIniItems));
        Assert.True(Nexus.WriteRhiPeakNits(bin, 1900));
        bound = false; // a stale folder entry no longer owns this Bridge
        keep();
        var item = DisplayModeItems.Get(key)!;
        Assert.NotNull(item.Unavailable(ctx));
        Assert.Null(item.Read(ctx));
        Assert.NotNull(item.Write(ctx, "1000"));
        Assert.Equal("1900", Nexus.ReadRhiPeakNits(bin));
        bound = true;
        keep();
        Assert.Equal("1100", Nexus.ReadRhiPeakNits(bin));
        var frontBeforeRestore = File.ReadAllText(front);
        using (File.Open(back, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var blocked = modes.TurnOff(ctx);
            Assert.True(blocked.RestoreFailed);
            Assert.False(blocked.TurnedOff);
            Assert.Equal("0", store.PendingRestore(ctx.Key)![key]);
            Assert.Equal("1100", Nexus.ReadRhiPeakNits(bin));
            Assert.Equal(frontBeforeRestore, File.ReadAllText(front));
        }
        Assert.Equal(1, modes.TurnOff(ctx).WrittenCount);
        Assert.Null(store.PendingRestore(ctx.Key));
        Assert.Equal("0", Nexus.ReadRhiPeakNits(GameRoot));
        Assert.Equal("0", Nexus.ReadLocalSection(GameRoot)[Nexus.RhiPeakNitsKey]);
        Assert.Equal("1350", Nexus.ReadIniSection(bin)["NRHdrPeakNits"]);
        Assert.Equal("1200", Nexus.ReadLocalSection(GameRoot)["NRHdrPeakNits"]);
        Assert.Equal("2", Nexus.ReadIniSection(bin)["NRHdrBackend"]);
        Assert.False(File.Exists(Path.Combine(bin, "ReShade.ini")));
    }

    [Fact]
    public void BridgePeakRepairsInvalidHintsAndRollsBackWhenTheCarrierIsLocked()
    {
        var exe = AddGame("Player.exe");
        var front = FileInGame("ReShade.ini");
        var back = FileInGame(Bridge.Carrier + "/ReShade.ini");
        File.WriteAllText(front, "[RenoDX.DLSS5]\nNRHdrPeakNits=1500\nNRHdrRhiPeakNits=+950\n");
        Bridge.Install(GameRoot, Bridge.Select(GameRoot, exe, API.DirectX10, true, null), StandaloneKit(), null, Version, null, Log);
        Assert.Null(Nexus.ReadRhiPeakNits(GameRoot));
        Assert.True(Nexus.WriteRhiPeakNits(GameRoot, 0));
        Assert.Equal("0", Nexus.ReadRhiPeakNits(GameRoot));
        Assert.Equal("0", Nexus.ReadLocalSection(GameRoot)[Nexus.RhiPeakNitsKey]);
        Assert.True(Nexus.WriteRhiPeakNits(GameRoot, 950));
        var before = File.ReadAllText(front);
        using (File.Open(back, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.False(Nexus.WriteRhiPeakNits(GameRoot, 1800));
        Assert.Equal(before, File.ReadAllText(front));
        Assert.Equal("950", Nexus.ReadRhiPeakNits(GameRoot));
        File.Delete(back);
        Assert.False(Nexus.WriteRhiPeakNits(GameRoot, 0));
        Assert.Null(Nexus.ReadRhiPeakNits(GameRoot));
        Assert.Equal(before, File.ReadAllText(front));
    }

    [Fact]
    public void RefuseWrongPeChangedProxyAndUntrackedOwnership()
    {
        var exe = AddGame("game.exe");
        Assert.Throws<InvalidDataException>(() => Bridge.Select(GameRoot, exe, API.OpenGL, false, null));
        Assert.Throws<InvalidDataException>(() => Bridge.Select(GameRoot, exe, API.DirectDraw, true, null));
        var target = Bridge.Select(GameRoot, exe, API.OpenGL, true, null);
        var kit = Staged();
        string proxy = FileInGame("opengl32.dll");
        File.WriteAllText(proxy, "existing");
        Assert.Throws<IOException>(() => Bridge.Install(GameRoot, target, kit, null, null, null, Log));
        Assert.Equal("existing", File.ReadAllText(proxy));
        Assert.False(File.Exists(FileInGame("ReShade.ini")));
        File.Delete(proxy);
        Bridge.Install(GameRoot, target, kit, null, null, null, Log);
        var dll = Path.Combine(_root, "override.dll");
        File.WriteAllBytes(dll, Pe("other.dll", x86: true));
        Assert.Throws<InvalidDataException>(() => Bridge.ReplaceRuntime(GameRoot, dll, Nexus.NrDllName, Log));
        File.WriteAllBytes(dll, Pe("other.dll"));
        Bridge.ReplaceRuntime(GameRoot, dll, Nexus.NrDllName, Log);
        Assert.Equal(File.ReadAllBytes(dll), File.ReadAllBytes(Nexus.NrDllPath(GameRoot)));
        File.WriteAllText(proxy, "player");
        Assert.Throws<IOException>(() => Bridge.Uninstall(GameRoot, Log));
        Assert.Throws<IOException>(() => Bridge.Install(GameRoot, target, kit, null, null, null, Log));
        Assert.Equal("player", File.ReadAllText(proxy));
        Assert.True(File.Exists(Nexus.NrDllPath(GameRoot)));
    }

    [Fact]
    public void CorruptionDuringCopyRollsBackAllDestinations()
    {
        var exe = AddGame("game.exe");
        var kit = Staged();
        File.AppendAllText(kit.Files[Front32].FullPath, "changed");
        var target = Bridge.Select(GameRoot, exe, API.DirectX11, true, null);
        Assert.Throws<IOException>(() => Bridge.Install(GameRoot, target, kit, null, null, null, Log));
        Assert.Equal(exe, Assert.Single(Directory.EnumerateFileSystemEntries(GameRoot)));
    }
}
