using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Xunit;
using API = RenoDXCommander.Models.GraphicsApiType;
using Bridge = RenoDXCommander.Services.NrNexusBridgeInstall;
using Nexus = RenoDXCommander.Services.NrNexusService;

namespace RenoDXCommander.Tests;

public sealed partial class NrNexusBridgePackageTests
{
    [Theory]
    [InlineData(API.DirectX9, "shaderapidx9.dll", "d3d9.dll")]
    [InlineData(API.DirectX11, "shaderapidx11.dll", "d3d11.dll")]
    [InlineData(API.DirectX11, "rendersystemdx11.dll", "dxgi.dll")]
    public void SourceWin64ResolvesOnlyTheSelectedRendererAndRetainsTheExeRoot(API api, string module, string host)
    {
        var exe = AddGame("client64.exe", x64: true);
        AddGame("client32.exe");
        var bin = Directory.CreateDirectory(FileInGame("bin")).FullName;
        var win64 = Directory.CreateDirectory(Path.Combine(bin, "win64")).FullName;
        var import = api == API.DirectX9 ? "d3d9.dll" : "d3d11.dll";
        _images.Image(Path.Combine(bin, module), [import]);
        _images.Image(Path.Combine(win64, module), host == "dxgi.dll" ? ["dxgi.dll"] : [], [import], x64: true);
        var card = new GameCardViewModel { InstallPath = win64, DetectedGame = new DetectedGame { InstallPath = GameRoot } };
        Assert.Equal(GameRoot, MainViewModel.NexusFolder(card));
        Assert.Equal(exe, GraphicsApiDetector.UniqueSourceExecutable(GameRoot, win64));
        MainViewModel.CorrectSourceRenderer(card, MainViewModel.DetectSourceRenderers(card.InstallPath, card.DetectedGame?.InstallPath));
        Assert.Equal(api, card.GraphicsApi);
        var route = Assert.IsType<GraphicsApiDetector.SourceRenderer>(GraphicsApiDetector.SourceRoute(exe, api));
        Assert.False(route.MatchesFolder(GameRoot, bin));
        if (api == API.DirectX11)
        {
            Assert.False(Nexus.ShouldUseBridge(api, false));
            Assert.Equal(host, DetailPanelBuilder.NativeSourceHost(GameRoot, win64, api, route, true));
            Assert.Null(DetailPanelBuilder.NativeSourceHost(GameRoot, GameRoot, api, route, false));
            Assert.Throws<InvalidOperationException>(() => DetailPanelBuilder.NativeSourceHost(GameRoot, GameRoot, api, route, true));
        }

        // An explicitly selected Bridge still owns only the matching renderer.
        var target = Bridge.Select(GameRoot, exe, api, false, null);
        Assert.Equal("bin/win64/" + host, target.Proxy);
        var kit = StandaloneKit();
        Bridge.Install(GameRoot, target, kit, null, Version, null, Log);
        Assert.Equal(GameRoot, Bridge.InstalledRoot(win64));
        Assert.Equal(exe, Bridge.LaunchProfile(win64)!.ExePath);
        Assert.True(Bridge.IsInstalled(win64));
        Assert.True(AuxInstallService.HasBridgeReShade(win64));
        Assert.False(AuxInstallService.HasBridgeReShade(bin));
        Assert.False(Bridge.IsInstalled(bin));
        Assert.Equal("NR Nexus Bridge", UltimateAsiLoaderService.FixedRhiDllOwner(card, host));
        Assert.Null(UltimateAsiLoaderService.FixedRhiDllOwner(new GameCardViewModel { InstallPath = bin }, host));
        Assert.True(File.Exists(Path.Combine(win64, host)));
        Assert.False(File.Exists(FileInGame(host)));
        Assert.False(File.Exists(Path.Combine(bin, host)));
        Assert.Contains("BasePath=../..", File.ReadAllText(FileInGame("ReShade.ini")));
        Bridge.Install(win64, Bridge.InstalledTarget(win64), kit, null, Version, null, Log);
        Bridge.Uninstall(win64, Log);
        Assert.False(File.Exists(Path.Combine(win64, host)));
        Assert.True(File.Exists(Path.Combine(win64, module)));
        Assert.DoesNotContain("BasePath=", File.ReadAllText(FileInGame("ReShade.ini")));
    }

    [Fact]
    public void SourceWin64RequiresRealImportsAndRetainsThePlayersBasePath()
    {
        var exe = AddGame("player.exe", x64: true);
        var folder = Directory.CreateDirectory(FileInGame("bin/win64")).FullName;
        var module = Path.Combine(folder, "rendersystemdx11.dll");
        _images.Image(module, ["dxgi.dll"], x64: true);
        Assert.Null(GraphicsApiDetector.NativeSourceFolder(GameRoot));
        Assert.Throws<InvalidDataException>(() => GraphicsApiDetector.SourceRoute(exe, API.DirectX11));
        _images.Image(module, ["d3d11.dll"], x64: true);
        Assert.Equal(folder, GraphicsApiDetector.NativeSourceFolder(GameRoot));
        var duplicate = _images.Image(FileInGame("shaderapidx11.dll"), ["d3d11.dll"], x64: true);
        Assert.Null(GraphicsApiDetector.NativeSourceFolder(GameRoot));
        Assert.Throws<InvalidDataException>(() => GraphicsApiDetector.SourceRoute(exe, API.DirectX11));
        File.Delete(duplicate);
        var target = Bridge.Select(GameRoot, exe, API.DirectX11, false, null);
        var ini = FileInGame("ReShade.ini");
        var kit = StandaloneKit();
        File.WriteAllText(ini, "[INSTALL]\nBasePath=..\n");
        Assert.Equal(GameRoot, MainViewModel.SourceCardFolder(GameRoot, GameRoot, [], [], []));
        Assert.Throws<InvalidDataException>(() => Bridge.Install(GameRoot, target, kit, null, Version, null, Log));
        Assert.False(Bridge.HasLayout(GameRoot));
        const string original = "[INSTALL]\nBasePath=..\\..\n";
        File.WriteAllText(ini, original);
        Bridge.Install(GameRoot, target, kit, null, Version, null, Log);
        Bridge.Uninstall(folder, Log);
        Assert.Equal(original, File.ReadAllText(ini));
    }

    [Theory]
    [InlineData("bin")]
    [InlineData("bin/win64")]
    public void SourceNativeSelectionRequiresAUniqueX64GameAndNoConflictingRootHost(string relative)
    {
        var folder = Directory.CreateDirectory(FileInGame(relative)).FullName;
        var module = Path.Combine(folder, "shaderapidx11.dll");
        _images.Image(module, ["d3d11.dll", "dxgi.dll"], x64: true);
        var exe = AddGame("game.exe");
        Assert.Null(GraphicsApiDetector.NativeSourceFolder(GameRoot));
        AddGame("game.exe", x64: true);
        Assert.Equal(folder, GraphicsApiDetector.NativeSourceFolder(GameRoot));
        var route = GraphicsApiDetector.SourceRoute(exe, API.DirectX11);
        Assert.Equal("dxgi.dll", DetailPanelBuilder.NativeSourceHost(GameRoot, folder, API.DirectX11, route, true));
        var second = AddGame("alternate.exe", x64: true);
        Assert.Null(GraphicsApiDetector.NativeSourceFolder(GameRoot));
        File.Delete(second);
        _images.Image(FileInGame("dxgi.dll"), [], x64: true);
        Assert.Equal(GameRoot, MainViewModel.SourceCardFolder(GameRoot, GameRoot, [], [], []));
        Assert.Equal(folder, MainViewModel.SourceCardFolder(GameRoot, folder, [], [], []));
    }

    [Theory]
    [InlineData("bin/win64", null, false)]
    [InlineData("bin/win64", "player.exe", false)]
    [InlineData("bin/win64", "player.exe", true)]
    [InlineData("bin", "player.exe", false)]
    [InlineData("bin", null, false)]
    public void SourceDirectLaunchResolvesTheOriginalExeAndWorkingFolder(string relative, string? manifest, bool store)
    {
        var exe = AddGame("player.exe", x64: true);
        var folder = Directory.CreateDirectory(FileInGame(relative)).FullName;
        _images.Image(Path.Combine(folder, "rendersystemdx11.dll"), ["d3d11.dll"], x64: true);
        AddGame(Path.Combine(relative, "hammer.exe"), x64: true);
        var card = new GameCardViewModel
        {
            DetectedGame = new DetectedGame { InstallPath = GameRoot },
            InstallPath = MainViewModel.SourceCardFolder(GameRoot, GameRoot, [], [], []),
        };
        Assert.Equal(folder, card.InstallPath);
        Assert.Equal(folder, MainViewModel.SourceCardFolder(GameRoot, folder, [], [], []));
        var installed = Bridge.LaunchProfile(card.InstallPath!);
        Assert.Null(installed);
        const string args = "-dx11 +echo \"keep this\"";
        var (start, profile) = NrNexusBridgeLaunch.TargetForCard(card.InstallPath, null, manifest, store, args,
            installed, null, card.DetectedGame.InstallPath);
        Assert.Null(profile);
        Assert.Equal(exe, start!.FileName);
        Assert.Equal(GameRoot, start.WorkingDirectory);
        Assert.Equal(args, start.Arguments);
        Assert.True(start.UseShellExecute);
        Assert.Null(NrNexusBridgeLaunch.TargetForCard(folder, null, null, true, args, null, null, GameRoot).Start);
        var alternate = AddGame("other.exe", x64: true);
        Assert.Null(NrNexusBridgeLaunch.TargetForCard(folder, null, null, false, args, null, null, GameRoot).Start);
        Assert.Equal(exe, NrNexusBridgeLaunch.TargetForCard(folder, null, "player.exe", false, args, null, null, GameRoot).Start!.FileName);
        Assert.Equal(alternate, NrNexusBridgeLaunch.TargetForCard(folder, alternate, "player.exe", true, args, null, null, GameRoot).Start!.FileName);
    }

    [Fact]
    public void SourceDirectLaunchKeepsAnExplicitLocalManifestAndRejectsAnotherArchitecture()
    {
        var exe = AddGame("player.exe");
        var folder = Directory.CreateDirectory(FileInGame("bin/win64")).FullName;
        _images.Image(Path.Combine(folder, "rendersystemdx11.dll"), ["d3d11.dll"], x64: true);
        Assert.Null(NrNexusBridgeLaunch.TargetForCard(folder, null, Path.GetFileName(exe), false, null, null, null, GameRoot).Start);
        var local = AddGame("bin/win64/local.exe", x64: true);
        var start = NrNexusBridgeLaunch.TargetForCard(folder, null, "local.exe", true, null, null, null, GameRoot).Start;
        Assert.True(RecordRename.SamePath(local, start!.FileName));
        Assert.Equal(folder, start.WorkingDirectory);
    }

    [Theory]
    [InlineData("bin/win64/game.exe")]
    [InlineData(@"bin\win64\game.exe")]
    public void SourceRootRelativeManifestBeatsStoreWhenExeIsInRendererFolder(string manifest)
    {
        var folder = Directory.CreateDirectory(FileInGame("bin/win64")).FullName;
        _images.Image(Path.Combine(folder, "rendersystemdx11.dll"), ["d3d11.dll"], x64: true);
        var game = AddGame(Path.Combine("bin", "win64", "game.exe"), x64: true);
        const string args = "-dx11 +echo \"keep this\"";
        var direct = NrNexusBridgeLaunch.TargetForCard(folder, null, manifest, true, args, null, null, GameRoot);
        Assert.NotNull(direct.Start);
        Assert.Equal(game, direct.Start.FileName);
        Assert.Equal(folder, direct.Start.WorkingDirectory);
        Assert.Equal(args, direct.Start.Arguments);
        Assert.Null(direct.Profile);
        Assert.Null(NrNexusBridgeLaunch.TargetForCard(folder, null, null, true, args, null, null, GameRoot).Start);
        Assert.Null(NrNexusBridgeLaunch.TargetForCard(folder, null, "bin/win64/missing.exe", true, args, null, null, GameRoot).Start);
    }

    [Theory]
    [InlineData("Luma")]
    [InlineData("ReShade")]
    [InlineData(UltimateAsiLoaderService.AddonType)]
    [InlineData("DXVK")]
    public void SourceDirectKeepsAnExistingRootComponentAndLaunchesFromItsCard(string component)
    {
        var exe = AddGame("player.exe", x64: true);
        var folder = Directory.CreateDirectory(FileInGame("bin/win64")).FullName;
        _images.Image(Path.Combine(folder, "rendersystemdx11.dll"), ["d3d11.dll"], x64: true);
        var renderer = Assert.IsType<string>(GraphicsApiDetector.NativeSourceFolder(GameRoot));
        var installed = GameRoot.ToUpperInvariant().Replace('\\', '/') + "/";
        string CardPath(string detected) => MainViewModel.SourceCardFolder(GameRoot, detected,
            component is "Luma" or "DXVK" ? [] : [new AuxInstalledRecord { AddonType = component, InstallPath = installed }],
            component == "Luma" ? [new LumaInstalledRecord { InstallPath = installed }] : [],
            component == "DXVK" ? [installed] : []);
        var cardPath = CardPath(GameRoot);
        Assert.Equal(GameRoot, cardPath);
        Assert.Equal(GameRoot, CardPath(renderer));
        // The previous renderer recommendation can be cached when another component
        // subsequently claims the root. Exercise its real files as well as its record.
        if (component == "ReShade")
            File.WriteAllText(FileInGame("ReShade.ini"), "[GENERAL]\nPlayerSetting=1\n");
        else if (component == UltimateAsiLoaderService.AddonType)
        {
            _images.Image(FileInGame("version.dll"), [], x64: true);
            RhiInstallManifest.SetComponent(GameRoot, component, ["version.dll"]);
        }
        else
            _images.Image(FileInGame("dxgi.dll"), ["d3d11.dll"], x64: true);
        Assert.Equal(GameRoot, CardPath(GameRoot));
        Assert.Equal(GameRoot, CardPath(renderer));
        var start = NrNexusBridgeLaunch.TargetForCard(cardPath, null, null, false, null, null, null, GameRoot).Start;
        Assert.Equal(exe, start!.FileName);
        Assert.Equal(GameRoot, start.WorkingDirectory);
    }

    [Fact]
    public void SourceWin64VulkanUsesTheGameRootWithoutInventingAProxy()
    {
        var exe = AddGame("player.exe", x64: true);
        var x86 = AddGame("other.exe");
        AddSourceRenderer(x64: true, folder: "bin/win64");
        Assert.Null(GraphicsApiDetector.SourceRoute(x86, API.Vulkan));
        var win64 = Directory.GetParent(FileInGame("bin/win64/shaderapivk.dll"))!.FullName;
        var target = Bridge.Select(GameRoot, exe, API.Vulkan, false, null);
        Assert.Null(target.Proxy);
        Bridge.Install(GameRoot, target, StandaloneKit(), null, Version, null, Log);
        Assert.Equal(GameRoot, Bridge.InstalledRoot(win64));
        Assert.True(Bridge.LaunchProfile(win64)!.BuiltInDxvk);
        Assert.True(File.Exists(FileInGame("nexus-wgl64.dll")));
        Assert.DoesNotContain("BasePath=", File.ReadAllText(FileInGame("ReShade.ini")));
        Bridge.Uninstall(win64, Log);
        Assert.True(File.Exists(FileInGame("bin/win64/dxvk_d3d9.dll")));
    }

    [Theory]
    [InlineData("SourceBorderless=1", null, "1")]
    [InlineData("SourceBorderless=1", "0", "0")]
    [InlineData("SourceBorderless=0", "1", "1")]
    [InlineData("SourceBorderless=0", null, null)]
    [InlineData("SourceWindowed=1", null, null)]
    [InlineData("SourceWindowed=1\nSourceBorderless=0", null, null)]
    public void SourceDisplayMigrationKeepsWindowedAndExplicitPreferences(string legacy, string? current, string? expected)
    {
        var target = SourceDx9Target(32, nested: true);
        var ini = FileInGame("ReShade.ini");
        const string key = "NRFullscreenMode";
        var input = "[NR-Nexus-Bridge]\n" + legacy + "\n[RenoDX.DLSS5]\n" + (current == null ? "" : key + "=" + current + "\n");
        File.WriteAllText(ini, input);
        var kit = StandaloneKit();
        Bridge.Install(GameRoot, target, kit, null, Version, null, Log);
        Assert.Equal(expected, Nexus.ReadLocalSection(GameRoot).GetValueOrDefault(key));
        Assert.Equal(expected, Nexus.ReadIniSection(GameRoot).GetValueOrDefault(key));
        if (expected == "1" && current == null)
        {
            // An older installation still reads correctly before its first update.
            File.WriteAllText(ini, File.ReadAllText(ini).Replace(key + "=1", ""));
            Assert.Equal("1", Nexus.ReadIniSection(GameRoot)[key]);
        }
        Bridge.Install(GameRoot, Bridge.InstalledTarget(GameRoot), kit, null, Version, null, Log);
        Assert.Equal(expected, Nexus.ReadLocalSection(GameRoot).GetValueOrDefault(key));
        Assert.False(Nexus.ReadLocalSection(FileInGame(Bridge.Carrier)).ContainsKey(key));
        Bridge.Uninstall(GameRoot, Log);
        Assert.Contains(legacy, File.ReadAllText(ini));
    }
}
