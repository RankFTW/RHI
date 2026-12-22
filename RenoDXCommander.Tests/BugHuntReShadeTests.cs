// Regression tests for the ReShade findings of the December 2026 bug hunt.
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Xunit;

namespace RenoDXCommander.Tests;

public class BugHuntReShadeTests : IDisposable
{
    private const string ReShade = "ReShade https://reshade.me by crosire";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "rhi-bughunt-rs-" + Guid.NewGuid().ToString("N"));

    public BugHuntReShadeTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException) { /* temp folder; ignore */ }
    }

    private string At(string name) => Path.Combine(_dir, name);

    private string Write(string name, string content)
    {
        File.WriteAllText(At(name), content);
        return At(name);
    }

    private GameCardViewModel Card(string installedAs) => new()
    {
        GameName = "BugHunt ReShade Game", Source = "Steam", InstallPath = _dir, RsInstalledFile = installedAs,
        RsRecord = new AuxInstalledRecord
        {
            GameName = "BugHunt ReShade Game", InstallPath = _dir, InstalledAs = installedAs, AddonType = AuxInstallService.TypeReShade,
        },
    };

    private static DllOverrideService NewService()
    {
        var aux = InstallFolderMigrationTests.FakeStore.Create<IAuxInstallService>(out var store);
        store.Handlers[nameof(IAuxInstallService.ResolveReShadeDestName)] = args => args![2]; // no OptiScaler, ASI or Luma
        return new DllOverrideService(aux);
    }

    [Fact]
    public void NewDllName_KeepsTheGamesFileAsBackup()
    {
        Write("dxgi.dll", ReShade);
        Write("bink2w64.dll", "the game's bink");
        var card = Card("dxgi.dll");
        var service = NewService();

        Assert.Null(service.EnableDllOverride(card, "bink2w64.dll", ""));

        Assert.Equal(ReShade, File.ReadAllText(At("bink2w64.dll")));
        Assert.Equal("the game's bink", File.ReadAllText(At("bink2w64.dll.original")));
        Assert.Equal("bink2w64.dll", card.RsRecord!.InstalledAs);
        Assert.Equal("bink2w64.dll", card.RsInstalledFile);
        Assert.Equal("bink2w64.dll", service.GetDllOverride(card.GameName)?.ReShadeFileName);
    }

    [Fact]
    public void NewDllName_WithBackupSlotTaken_ChangesAndSavesNothing()
    {
        Write("dxgi.dll", ReShade);
        Write("version.dll", "another mod");
        Write("version.dll.original", "the game's own");
        var card = Card("dxgi.dll");
        var service = NewService();

        Assert.NotNull(service.EnableDllOverride(card, "version.dll", ""));

        Assert.Equal(ReShade, File.ReadAllText(At("dxgi.dll")));
        Assert.Equal("another mod", File.ReadAllText(At("version.dll")));
        Assert.Equal("the game's own", File.ReadAllText(At("version.dll.original")));
        Assert.Equal("dxgi.dll", card.RsRecord!.InstalledAs);
        Assert.False(service.HasDllOverride(card.GameName));
    }

    [Fact]
    public void NewDllName_HeldByOptiScaler_IsRefused()
    {
        Write("dxgi.dll", ReShade);
        Write("winmm.dll", "optiscaler");
        var card = Card("dxgi.dll");
        card.OsInstalledFile = "winmm.dll";

        Assert.Contains("OptiScaler", NewService().EnableDllOverride(card, "winmm.dll", ""));
        Assert.Equal("optiscaler", File.ReadAllText(At("winmm.dll")));
        Assert.False(File.Exists(At("winmm.dll.original")));
    }

    [Fact]
    public void LeavingAName_PutsTheGamesFileBack_AndDefaultTakesItAgain()
    {
        Write("d3d9.dll", ReShade);
        Write("d3d9.dll.original", "the game's wrapper");
        var card = Card("d3d9.dll");
        var service = NewService();

        Assert.Null(service.EnableDllOverride(card, "version.dll", ""));
        Assert.Equal("the game's wrapper", File.ReadAllText(At("d3d9.dll")));
        Assert.False(File.Exists(At("d3d9.dll.original")));

        // Changing an existing override restores too, and a wrapper at the default name is backed up again
        Assert.Null(service.UpdateDllOverrideNames(card, "winmm.dll", ""));
        Assert.False(File.Exists(At("version.dll")));
        Assert.Null(service.RevertReShadeName(card, "d3d9.dll"));
        Assert.Equal(ReShade, File.ReadAllText(At("d3d9.dll")));
        Assert.Equal("the game's wrapper", File.ReadAllText(At("d3d9.dll.original")));
        Assert.Equal("d3d9.dll", card.RsRecord!.InstalledAs);
    }

    [Fact]
    public void Reset_UsesTheGivenDefaultName()
    {
        Write("version.dll", ReShade);
        var card = Card("version.dll");
        var service = NewService();
        service.SetDllOverride(card.GameName, "version.dll", "");

        Assert.True(service.DisableDllOverride(card, "opengl32.dll").RsReverted);
        Assert.True(File.Exists(At("opengl32.dll")));
        Assert.Equal("opengl32.dll", card.RsInstalledFile);
        Assert.False(service.HasDllOverride(card.GameName));
    }

    [Fact]
    public void LockedReShade_LeavesTheGamesFileWhereItWas()
    {
        var src = Write("dxgi.dll", ReShade);
        Write("version.dll", "another mod");
        using (new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.Read)) // no delete / rename while the game runs
        {
            var (renamed, error) = AuxInstallService.RenameReShadeDll("G", _dir, "dxgi.dll", "version.dll");
            Assert.False(renamed);
            Assert.NotNull(error);
        }
        Assert.Equal("another mod", File.ReadAllText(At("version.dll")));
        Assert.False(File.Exists(At("version.dll.original")));
    }

    [Fact]
    public void DefaultName_FollowsManifestApiAndDgVoodoo()
    {
        static HashSet<GraphicsApiType> Apis(params GraphicsApiType[] apis) => new(apis);
        Assert.Equal("d3d9.dll", MainViewModel.DefaultRsDllName(null, Apis(GraphicsApiType.DirectX9), false, false));
        Assert.Equal("opengl32.dll", MainViewModel.DefaultRsDllName("", Apis(GraphicsApiType.OpenGL), false, false));
        Assert.Equal("dxgi.dll", MainViewModel.DefaultRsDllName(null, Apis(GraphicsApiType.DirectX12), false, false));
        Assert.Equal("dxgi.dll", MainViewModel.DefaultRsDllName(null, Apis(), false, false));
        Assert.Equal("d3d11.dll", MainViewModel.DefaultRsDllName("d3d11.dll", Apis(GraphicsApiType.DirectX9), false, false));
        Assert.Equal("dxgi.dll", MainViewModel.DefaultRsDllName(null, Apis(GraphicsApiType.DirectX9), false, true));
        Assert.Equal("d3d9.dll", MainViewModel.DefaultRsDllName(null, Apis(), true, false));
    }

    [Fact]
    public void SameSizeBuilds_AreToldApartByContents()
    {
        var installed = Write("installed.dll", "build A");
        var staged = Write("staged.dll", "build B");
        File.SetLastWriteTimeUtc(installed, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));
        File.SetLastWriteTimeUtc(staged, new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc));
        Assert.False(AuxInstallService.IsSameReShadeBuild(staged, installed));

        File.WriteAllText(staged, "build A");
        Assert.True(AuxInstallService.IsSameReShadeBuild(staged, installed));
        Assert.False(AuxInstallService.IsSameReShadeBuild(At("missing.dll"), installed));
    }

    [Fact]
    public void LockedIni_IsLeftAlone_ButAMissingOneIsWritten()
    {
        var previous = AuxInstallService.RsIniLockedResolver;
        try
        {
            AuxInstallService.RsIniLockedResolver = (game, store) => (game == "BugHunt Locked Game" && store == "GOG") || previous?.Invoke(game, store) == true;
            Assert.False(AuxInstallService.IsRsIniMergeLocked("BugHunt Locked Game", "GOG", _dir));
            Write("reshade.ini", "[GENERAL]");
            Assert.True(AuxInstallService.IsRsIniMergeLocked("BugHunt Locked Game", "GOG", _dir));
            Assert.False(AuxInstallService.IsRsIniMergeLocked("BugHunt Locked Game", "Steam", _dir));
        }
        finally { AuxInstallService.RsIniLockedResolver = previous; }
    }

    [Fact]
    public void CustomDll_32Bit_NeverReplacesTheLayer()
    {
        static byte[] Pe(ushort machine)
        {
            var b = new byte[512];
            b[0] = (byte)'M'; b[1] = (byte)'Z'; b[0x3C] = 0x80;
            b[0x80] = (byte)'P'; b[0x81] = (byte)'E';
            BitConverter.GetBytes(machine).CopyTo(b, 0x84);
            return b;
        }
        var layer = Write("layer.dll", "64-bit build");
        File.WriteAllBytes(At("ReShade32.dll"), Pe(0x014C));
        File.WriteAllBytes(At("ReShade64.dll"), Pe(0x8664));

        Assert.True(VulkanLayerService.Is32BitDll(At("ReShade32.dll")));
        Assert.False(VulkanLayerService.CopyCustomToLayer(At("ReShade32.dll"), layer));
        Assert.Equal("64-bit build", File.ReadAllText(layer));
        Assert.True(VulkanLayerService.CopyCustomToLayer(At("ReShade64.dll"), layer));
    }

    [Fact]
    public void CustomDll_ReachesAnInstalledLayerOnly()
    {
        var custom = Write("custom.dll", "custom build");
        Assert.False(VulkanLayerService.CopyCustomToLayer(custom, At("layer.dll")));
        Assert.False(File.Exists(At("layer.dll")));

        var layer = Write("layer.dll", "stable build");
        Assert.False(VulkanLayerService.CopyCustomToLayer(At("missing.dll"), layer));
        Assert.Equal("stable build", File.ReadAllText(layer));
        Assert.True(VulkanLayerService.CopyCustomToLayer(custom, layer));
        Assert.Equal("custom build", File.ReadAllText(layer));
        Assert.False(VulkanLayerService.CopyCustomToLayer(custom, layer)); // already there: no prompt, no copy
    }

    [Fact]
    public void ChangedCustomDll_NeverAsksForAdminRightsByItself()
    {
        Assert.False(CustomReShadeHashService.MayReplaceLayer(isAdmin: false, userStarted: false, vulkanGameRunning: false));
        Assert.True(CustomReShadeHashService.MayReplaceLayer(isAdmin: false, userStarted: true, vulkanGameRunning: false));
        Assert.True(CustomReShadeHashService.MayReplaceLayer(isAdmin: true, userStarted: false, vulkanGameRunning: false));
        Assert.False(CustomReShadeHashService.MayReplaceLayer(isAdmin: true, userStarted: true, vulkanGameRunning: true));
    }

    [Fact]
    public void AutomaticLayerUpdate_AsksOncePerBuild()
    {
        var file = At("tried.json");
        Assert.True(VulkanLayerService.ClaimAutomaticAttempt(new[] { "off-switch", "ReShade64.dll|A" }, file));
        Assert.False(VulkanLayerService.ClaimAutomaticAttempt(new[] { "off-switch", "ReShade64.dll|A" }, file)); // next start
        Assert.False(VulkanLayerService.ClaimAutomaticAttempt(new[] { "ReShade64.dll|A" }, file)); // the other part worked
        Assert.True(VulkanLayerService.ClaimAutomaticAttempt(new[] { "ReShade64.dll|B" }, file)); // a new build
        Assert.False(VulkanLayerService.ClaimAutomaticAttempt(new[] { "ReShade64.dll|B" }, file));
    }

    [Fact]
    public void VulkanGame_IsOnCustomByItsSavedChannel()
    {
        var card = new GameCardViewModel { GameName = "Vk", Source = "Steam", InstallPath = _dir, GraphicsApi = GraphicsApiType.Vulkan };
        Assert.True(card.RequiresVulkanInstall);
        var overrides = new Dictionary<string, string>();
        Assert.False(CustomReShadeHashService.IsOnCustomChannel(card, overrides));
        overrides[GameKey.FromCard("Vk", "Steam").ToKey()] = "Custom";
        Assert.True(CustomReShadeHashService.IsOnCustomChannel(card, overrides));

        // A DirectX game still goes by what is installed
        var dx = Card("dxgi.dll");
        overrides[GameKey.FromCard(dx.GameName, dx.Source).ToKey()] = "Custom";
        Assert.False(CustomReShadeHashService.IsOnCustomChannel(dx, overrides));
        dx.RsRecord!.Channel = "Custom";
        Assert.True(CustomReShadeHashService.IsOnCustomChannel(dx, overrides));
    }
}
