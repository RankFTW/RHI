using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Xunit;
using API = RenoDXCommander.Models.GraphicsApiType;
using Bridge = RenoDXCommander.Services.NrNexusBridgeInstall;
using Fake = RenoDXCommander.Tests.InstallFolderMigrationTests.FakeStore;

namespace RenoDXCommander.Tests;

public sealed partial class NrNexusBridgePackageTests
{
    [Theory]
    [InlineData(API.DirectX9)]
    [InlineData(API.DirectX10)]
    [InlineData(API.DirectX11)]
    [InlineData(API.DirectX12)]
    public void NexusHonoursTheSelectedDualApiPath(API primary)
    {
        var card = new GameCardViewModel { GraphicsApi = primary, IsDualApiGame = true, DetectedApis = [primary, API.Vulkan] };
        Assert.Equal(primary, DetailPanelBuilder.NexusRenderer(card));
        card.GraphicsApi = API.Vulkan;
        Assert.Equal(primary, DetailPanelBuilder.NexusRenderer(card));
        card.GraphicsApi = primary;
        card.VulkanRenderingPath = "Vulkan";
        Assert.Equal(API.Vulkan, DetailPanelBuilder.NexusRenderer(card));
        card.IsDualApiGame = false;
        Assert.Equal(primary, DetailPanelBuilder.NexusRenderer(card));
    }

    private void AddSourceRenderer(bool x64 = false, bool dxvk = true, string import = "DXVK_D3D9.DLL",
        string folder = "bin", bool? runtime64 = null, string vulkan = "vulkan-1.dll")
    {
        var dir = Directory.CreateDirectory(FileInGame(folder)).FullName;
        File.WriteAllBytes(Path.Combine(dir, "shaderapivk.dll"), Pe("shaderapivk.dll", x86: !x64, import: import));
        File.WriteAllBytes(Path.Combine(dir, "dxvk_d3d9.dll"),
            Pe("dxvk_d3d9.dll", x86: !(runtime64 ?? x64), dxvk: dxvk, import: vulkan));
    }

    [Fact]
    public void OptionalSourceModKeepsBothRenderersUntilInstalled()
    {
        var exe = AddGame("another-game.exe");
        var card = new GameCardViewModel
        {
            GameName = "Another game", InstallPath = GameRoot, Mod = new GameMod { IsGenericSource = true },
            GraphicsApi = API.DirectX9, DetectedApis = [API.DirectX9], VulkanRenderingPath = "Vulkan",
        };
        Assert.Null(GraphicsApiDetector.SourceRoute(exe, API.Vulkan));
        MainViewModel.CorrectSourceRenderer(card, MainViewModel.DetectSourceRenderers(card.InstallPath, card.DetectedGame?.InstallPath));
        Assert.False(card.IsDualApiGame);
        AddSourceRenderer();
        File.WriteAllBytes(FileInGame("bin/shaderapidx9.dll"), Pe("shaderapidx9.dll", x86: true, import: "d3d9.dll"));
        card.InstallPath = FileInGame("bin");
        card.DetectedGame = new DetectedGame { InstallPath = GameRoot };
        Assert.Equal(GameRoot, MainViewModel.NexusFolder(card));
        MainViewModel.CorrectSourceRenderer(card, MainViewModel.DetectSourceRenderers(card.InstallPath, card.DetectedGame?.InstallPath));
        Assert.True(card.IsDualApiGame);
        Assert.True(card.DetectedApis.SetEquals([API.DirectX9, API.Vulkan]));
        Assert.Equal(API.Vulkan, DetailPanelBuilder.NexusRenderer(card));
        card.InstalledRecord = new InstalledModRecord();
        MainViewModel.CorrectSourceRenderer(card);
        Assert.False(card.IsDualApiGame);
        Assert.Equal(API.DirectX9, DetailPanelBuilder.NexusRenderer(card));
    }

    [Theory]
    [InlineData(true, true, "dxvk_d3d9.dll")]
    [InlineData(false, false, "dxvk_d3d9.dll")]
    [InlineData(false, true, "d3d9.dll")]
    public void GameNameCannotClaimADamagedRenderer(bool x64, bool dxvk, string import)
    {
        var exe = AddGame("portal2.exe");
        AddSourceRenderer(x64, dxvk, import);
        Assert.Throws<InvalidDataException>(() => Bridge.Select(GameRoot, exe, API.Vulkan, true, null));
        Assert.False(Bridge.HasLayout(GameRoot));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void VulkanInstallsAndUpgradesWithoutOwningTheBuiltInRenderer(bool upgrade)
    {
        var exe = AddGame("another-game.exe");
        string ini = FileInGame("ReShade.ini");
        const string settings = "[ADDON]\nAddonPath=plugins\nLoadFromDllMain=keep.dll\n";
        File.WriteAllText(ini, settings);
        var kit = StandaloneKit();
        if (upgrade)
        {
            // Reproduce a pre-fix v2 Vulkan receipt. Its inventory does not
            // include an early loader and must remain valid for an upgrade.
            Bridge.Install(GameRoot, Bridge.Select(GameRoot, exe, API.Vulkan, true, null), kit, null, Version, null, Log);
            var receipt = FileInGame(Bridge.Carrier + "/rhi-bridge-install.json");
            var state = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(receipt))!;
            state["Game"]!.AsObject().Remove("BuiltInDxvk");
            state["Game"]!.AsObject().Remove("SourceModule");
            File.WriteAllText(receipt, state.ToJsonString());
            Assert.True(Bridge.IsInstalled(GameRoot));
            Assert.Null(Bridge.InstalledTarget(GameRoot).Early);
        }
        AddSourceRenderer();
        var target = upgrade ? Bridge.InstalledTarget(GameRoot) : Bridge.Select(GameRoot, exe, API.Vulkan, true, null);
        Bridge.Install(GameRoot, target, kit, null, Version, null, Log);
        Bridge.Install(GameRoot, target, kit, null, Version, null, Log);
        var profile = Assert.IsType<NrNexusLaunchProfile>(Bridge.LaunchProfile(GameRoot));
        Assert.True(profile.BuiltInDxvk);
        Assert.Equal(exe, Bridge.LaunchProfile(FileInGame("bin"))!.ExePath);
        Assert.Equal("bin/shaderapivk.dll", Bridge.InstalledTarget(GameRoot).SourceModule);
        Assert.NotNull(profile.WsiDirectory);
        Assert.True(File.Exists(FileInGame("plugins/nexus-wgl32.dll")));
        Assert.Equal(settings.Replace("keep.dll", "keep.dll,nexus-wgl32.dll"), File.ReadAllText(ini));
        Assert.Empty(Bridge.InstalledTarget(GameRoot).Converters);
        Assert.DoesNotContain(RhiInstallManifest.GetComponentFiles(GameRoot, NrNexusService.Component),
            f => f.Contains("dxvk_d3d9.dll") || f.Contains("shaderapivk.dll"));
        File.WriteAllText(FileInGame("bin/dxvk_d3d9.dll"), "game update");
        Assert.Throws<InvalidDataException>(() => Bridge.LaunchProfile(GameRoot));
        Bridge.Uninstall(GameRoot, Log);
        Assert.Equal(settings, File.ReadAllText(ini));
        Assert.Equal("game update", File.ReadAllText(FileInGame("bin/dxvk_d3d9.dll")));
        Assert.False(File.Exists(FileInGame("plugins/nexus-wgl32.dll")));
    }

    [Fact]
    public void ATitleOrCompilerInBinCannotRedirectAnInstall()
    {
        var exe = AddGame("portal2.exe");
        var bin = Directory.CreateDirectory(FileInGame("bin")).FullName;
        var card = new GameCardViewModel
        {
            GameName = "Portal 2", InstallPath = bin, DetectedGame = new DetectedGame { SteamAppId = 620, InstallPath = GameRoot }
        };
        Assert.Equal(bin, MainViewModel.NexusFolder(card));
        Assert.Equal("d3d9.dll", Bridge.Select(GameRoot, exe, API.DirectX9, true, null).Proxy);
        Assert.Null(Bridge.Select(GameRoot, exe, API.Vulkan, true, null).SourceModule);
        AddSourceRenderer();
        var tool = AddGame("bin/vbsp.exe");
        Assert.Null(GraphicsApiDetector.UniqueSourceExecutable(bin));
        Assert.Throws<InvalidDataException>(() => Bridge.Select(bin, tool, API.Vulkan, true, null));
        Assert.Equal(GameRoot, MainViewModel.NexusFolder(card));
        card.DetectedGame!.InstallPath = _root;
        Assert.Equal(bin, MainViewModel.NexusFolder(card));
    }

    [Theory]
    [InlineData("Runner.exe", false, "")]
    [InlineData("Renamed.exe", true, "")]
    [InlineData("Sample.exe", false, "bin")]
    [InlineData("Game64.exe", true, "bin")]
    public void RendererFollowsArchitectureAndModuleLocation(string name, bool x64, string folder)
    {
        var exe = AddGame(name, x64);
        AddSourceRenderer(x64, folder: folder);
        string expected = folder.Length == 0 ? "shaderapivk.dll" : "bin/shaderapivk.dll";
        Assert.Equal(expected, Bridge.Select(GameRoot, null, API.Vulkan, !x64, null).SourceModule);
        string other = folder.Length == 0 ? "bin" : "";
        AddSourceRenderer(!x64, folder: other);
        Assert.Equal(expected, Bridge.Select(GameRoot, exe, API.Vulkan, !x64, null).SourceModule);
        AddSourceRenderer(x64, folder: other);
        Assert.Throws<InvalidDataException>(() => Bridge.Select(GameRoot, exe, API.Vulkan, !x64, null));
    }

    [Fact]
    public void MultipleExecutablesNeedAChoiceAndMissingModulesRemainUnowned()
    {
        var exe = AddGame("Client.exe");
        AddGame("ClientB.exe");
        AddSourceRenderer();
        Assert.Null(GraphicsApiDetector.UniqueSourceExecutable(GameRoot));
        Assert.Throws<InvalidDataException>(() => Bridge.Select(GameRoot, null, API.Vulkan, true, null));
        Assert.Equal("Client.exe", Bridge.Select(GameRoot, exe, API.Vulkan, true, null).Executable);
        File.Delete(FileInGame("bin/shaderapivk.dll"));
        Assert.Throws<InvalidDataException>(() => Bridge.Select(GameRoot, exe, API.Vulkan, true, null));
        AddSourceRenderer(runtime64: true);
        Assert.Throws<InvalidDataException>(() => Bridge.Select(GameRoot, exe, API.Vulkan, true, null));
        AddSourceRenderer(vulkan: "user32.dll");
        Assert.Throws<InvalidDataException>(() => Bridge.Select(GameRoot, exe, API.Vulkan, true, null));
        File.Delete(FileInGame("bin/dxvk_d3d9.dll"));
        Assert.Throws<InvalidDataException>(() => Bridge.Select(GameRoot, exe, API.Vulkan, true, null));
        File.WriteAllBytes(FileInGame("bin/shaderapivk.dll"), Pe("shaderapivk.dll", x86: true, import: "vulkan-1.dll"));
        var native = Bridge.Select(GameRoot, exe, API.Vulkan, true, null);
        Assert.Equal("bin/shaderapivk.dll", native.SourceModule);
        Assert.False(native.BuiltInDxvk);
        Assert.False(Bridge.HasLayout(GameRoot));
    }

    public sealed class SourceGameFactAttribute : FactAttribute
    {
        public SourceGameFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("RHI_NEXUS_SOURCE_TEST_EXE")))
                Skip = "Set RHI_NEXUS_SOURCE_TEST_EXE to a Source game with DX9 and built-in DXVK in bin (read only).";
        }
    }

    [SourceGameFact]
    public void ActualSourceDualRendererModulesReadOnly()
    {
        var exe = Environment.GetEnvironmentVariable("RHI_NEXUS_SOURCE_TEST_EXE")!;
        Assert.True(Path.IsPathFullyQualified(exe) && File.Exists(exe));
        var dx9 = Assert.IsType<GraphicsApiDetector.SourceRenderer>(GraphicsApiDetector.SourceRoute(exe, API.DirectX9));
        Assert.Equal("bin/d3d9.dll", dx9.Proxy);
        var vk = Assert.IsType<GraphicsApiDetector.SourceRenderer>(GraphicsApiDetector.SourceRoute(exe, API.Vulkan));
        Assert.Equal("bin/shaderapivk.dll", vk.Module);
        Assert.True(vk.BuiltInDxvk);
        Assert.Null(vk.Proxy);
    }

    [Fact]
    public void LocalGameInBinUsesItsOwnRendererAndNeverLaunchesATool()
    {
        var bin = Directory.CreateDirectory(FileInGame("bin")).FullName;
        var card = new GameCardViewModel { InstallPath = bin, DetectedGame = new DetectedGame { InstallPath = GameRoot } };
        var exe = AddGame(Path.Combine("bin", "Player.exe"));
        var compiler = AddGame(Path.Combine("bin", "vrad.exe"));
        var tool = AddGame(Path.Combine("bin", "hammer.exe"));
        File.WriteAllBytes(Path.Combine(bin, "shaderapidx9.dll"), Pe("shaderapidx9.dll", x86: true, import: "d3d9.dll"));
        var single = GraphicsApiDetector.UniqueSourceExecutable(MainViewModel.NexusFolder(card), bin);
        Assert.Equal(exe, single);
        Assert.Equal(bin, MainViewModel.NexusFolder(card, single));
        MainViewModel.CorrectSourceRenderer(card, MainViewModel.DetectSourceRenderers(card.InstallPath, card.DetectedGame?.InstallPath));
        Assert.Equal(API.DirectX9, card.GraphicsApi);
        var rootGame = AddGame("RootGame.exe");
        Assert.Null(GraphicsApiDetector.UniqueSourceExecutable(GameRoot, bin));
        Assert.Equal(GameRoot, MainViewModel.NexusFolder(card, rootGame));
        var target = Bridge.Select(bin, exe, API.DirectX9, true, null);
        Assert.Equal("d3d9.dll", target.Proxy);
        Bridge.Install(bin, target, StandaloneKit(), null, Version, null, Log);
        var profile = Assert.IsType<NrNexusLaunchProfile>(Bridge.LaunchProfile(bin));
        Assert.True(profile.SourceRenderer);
        Assert.False(Bridge.HasLayout(GameRoot));
        Assert.Equal(bin, MainViewModel.NexusFolder(card));
        Assert.Equal(exe, NrNexusBridgeLaunch.DirectTarget(bin, null, null, false, null, profile.ExePath)!.FileName);
        Assert.Null(NrNexusBridgeLaunch.DirectTarget(bin, null, null, true, null, profile.ExePath));
        Assert.Throws<InvalidOperationException>(() => NrNexusBridgeLaunch.DirectTarget(bin, compiler, null, false, null, profile.ExePath));
        Assert.Throws<InvalidOperationException>(() => NrNexusBridgeLaunch.DirectTarget(bin, null, Path.GetFileName(tool), false, null, profile.ExePath));
        Bridge.Uninstall(bin, Log);
        Assert.True(File.Exists(tool) && File.Exists(compiler) && File.Exists(exe));
    }

    [Fact]
    public void NativeVulkanRemainsAvailableAlongsideDirectXWithoutLoadingTheDxvkShim()
    {
        var exe = AddGame("Player.exe");
        var bin = Directory.CreateDirectory(FileInGame("bin")).FullName;
        var card = new GameCardViewModel { InstallPath = bin, DetectedGame = new DetectedGame { InstallPath = GameRoot } };
        File.WriteAllBytes(Path.Combine(bin, "shaderapidx9.dll"), Pe("shaderapidx9.dll", x86: true, import: "d3d9.dll"));
        File.WriteAllBytes(Path.Combine(bin, "shaderapivk.dll"), Pe("shaderapivk.dll", x86: true, import: "vulkan-1.dll"));
        MainViewModel.CorrectSourceRenderer(card, MainViewModel.DetectSourceRenderers(card.InstallPath, card.DetectedGame?.InstallPath));
        Assert.True(card.DetectedApis.SetEquals([API.DirectX9, API.Vulkan]));
        Assert.True(card.IsDualApiGame);
        var target = Bridge.Select(GameRoot, exe, API.Vulkan, true, null);
        Bridge.Install(GameRoot, target, StandaloneKit(), null, Version, null, Log);
        Assert.Null(Bridge.InstalledTarget(bin).Early);
        Assert.False(Bridge.LaunchProfile(bin)!.BuiltInDxvk);
        Assert.False(File.Exists(FileInGame("nexus-wgl32.dll")));
        AddSourceRenderer();
        Assert.Throws<InvalidDataException>(() => Bridge.LaunchProfile(bin));
        Bridge.Uninstall(bin, Log);
        AddSourceRenderer(runtime64: true);
        MainViewModel.CorrectSourceRenderer(card, MainViewModel.DetectSourceRenderers(card.InstallPath, card.DetectedGame?.InstallPath));
        Assert.True(card.DetectedApis.SetEquals([API.DirectX9]));
        Assert.False(card.IsDualApiGame);
    }

    [Fact]
    public void SharedFolderRequiresTheUniqueBoundGameAndIgnoresParentLaunchers()
    {
        var a = AddGame("Alpha.exe");
        var b = AddGame("Beta.exe", x64: true);
        Assert.Null(MainViewModel.LocalNexusExe(GameRoot, Path.Combine(_root, "StartGame.exe")));
        Assert.Null(MainViewModel.LocalNexusExe(GameRoot, "launcher.exe"));
        Assert.Null(MainViewModel.LocalNexusExe(GameRoot, "../Beta.exe"));
        Assert.Equal(a, MainViewModel.LocalNexusExe(GameRoot, "./Alpha.exe"));
        Assert.True(MainViewModel.MatchesNexusBinding(a, a.ToUpperInvariant(), [b]));
        Assert.False(MainViewModel.MatchesNexusBinding(a, b, [a]));
        Assert.False(MainViewModel.MatchesNexusBinding(a, null, [b]));
        Assert.False(MainViewModel.MatchesNexusBinding(a, a, [a]));
        Assert.True(MainViewModel.MatchesNexusBinding(a, null, []));
    }

    [Fact]
    public void DifferentRendererAndIncompleteDx8RouteRequireExplicitRepair()
    {
        var imports = new HashSet<API> { API.OpenGL };
        Assert.True(DetailPanelBuilder.NexusApiConflict(API.DirectX9, imports));
        Assert.False(DetailPanelBuilder.NexusApiConflict(API.OpenGL, imports));
        Assert.False(DetailPanelBuilder.NexusApiConflict(API.DirectX9, new HashSet<API>()));
        var card = new GameCardViewModel { GraphicsApi = API.Vulkan, InstallPath = GameRoot };
        var record = new DxvkInstalledRecord { InstalledDlls = ["d3d9.dll"] };
        DetailPanelBuilder.CheckNexusDx8Pair(card, GameRoot, record);
        card.DetectedApis.Add(API.DirectX8);
        Assert.Throws<InvalidOperationException>(() => DetailPanelBuilder.CheckNexusDx8Pair(card, GameRoot, record));
    }

    [Theory]
    [InlineData(API.DirectX9)]
    [InlineData(API.OpenGL)]
    public void CardConfigReadsSourceAndCarrierAndLimitsD3D9Ex(API api)
    {
        var exe = AddGame("Alpha.exe");
        var target = Bridge.Select(GameRoot, exe, api, true, null);
        Bridge.Install(GameRoot, target, Staged(), null, Version, null, Log);
        var settings = new Dictionary<string, string?> { ["NRFullscreenMode"] = "1", ["NRBridgeDpiAware"] = "1", ["NRPasses"] = "3" };
        if (api == API.DirectX9) settings["NRBridgeUpgradeD3D9"] = "1";
        Assert.True(NrNexusService.WriteIniValues(GameRoot, settings));
        var keys = MainWindow.NexusConfigKeys(GameRoot);
        Assert.Contains("NRFullscreenMode", keys);
        Assert.Contains("NRBridgeDpiAware", keys);
        Assert.Equal(api == API.DirectX9, keys.Contains("NRBridgeUpgradeD3D9"));
        var values = MainWindow.ReadNexusEntries(GameRoot).ToDictionary(v => v.Key, v => v.Value, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in settings) Assert.Equal(value, values[key]);
        Assert.Equal(api == API.DirectX9, values.ContainsKey("NRBridgeUpgradeD3D9"));
    }

    [Theory]
    [InlineData(true, "Bridge")]
    [InlineData(false, "Bridge")]
    [InlineData(true, "Wrapper")]
    [InlineData(false, "Wrapper")]
    [InlineData(true, "DXVK")]
    [InlineData(false, "DXVK")]
    public void ManagedGraphicsStopsEitherEndOfMigrationButKeepsSafeModeInventory(bool source, string kind)
    {
        string old = GameRoot, next = Directory.CreateDirectory(Path.Combine(_root, "new")).FullName;
        string folder = source ? old : next;
        File.WriteAllText(FileInGame("dlss5-feed.addon64"), "sample");
        RhiInstallManifest.SetComponent(old, "Feeder", ["dlss5-feed.addon64"]);
        var records = new List<DxvkInstalledRecord>();
        if (kind == "Bridge") File.WriteAllText(Path.Combine(folder, Bridge.Frontend(32)), "partial");
        if (kind == "Wrapper") File.WriteAllText(Path.Combine(folder, ".rhi-legacy-graphics.json"), "{}");
        if (kind == "DXVK") records.Add(new DxvkInstalledRecord
            { GameName = "Second card", InstallPath = folder, InstalledDlls = ["d3d8.dll", "d3d9.dll"] });
        var dxvk = Fake.Create<IDxvkService>(out var store);
        store.Handlers[nameof(IDxvkService.LoadAllRecords)] = _ => records;
        var service = new InstallFolderMigrationService(Fake.Create<IAuxInstallService>(out _),
            Fake.Create<IModInstallService>(out _), Fake.Create<ILumaService>(out _), Fake.Create<IREFrameworkService>(out _), dxvk);
        var request = new FolderMigrationRequest { GameName = "First card", OldDir = old, NewDir = next };
        Assert.False(service.BuildPlan(request).IsEmpty);
        var result = service.Migrate(request);
        Assert.False(result.Success);
        Assert.Contains("NR Nexus Bridge", result.Reason);
        Assert.Equal("sample", File.ReadAllText(FileInGame("dlss5-feed.addon64")));
        Assert.False(File.Exists(Path.Combine(next, "dlss5-feed.addon64")));
    }
}
