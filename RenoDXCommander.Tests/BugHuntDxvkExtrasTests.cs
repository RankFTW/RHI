using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>
/// DXVK, dgVoodoo2, ASI Loader and frame-generation extras sharing DLL names: one component's install, update or
/// removal must not replace or delete another's file. Real file moves in a temp folder.
/// </summary>
public class BugHuntDxvkExtrasTests : IDisposable
{
    private sealed class NullReporter : ICrashReporter
    {
        public void Log(string message) { }
        public void WriteCrashReport(string source, Exception? ex, bool isTerminating = false, string? note = null) { }
        public bool VerboseLogging { get; set; }
    }

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rhi-dxvkextras-" + Guid.NewGuid().ToString("N"));
    private readonly string _game;
    private readonly string _name = "Game " + Guid.NewGuid().ToString("N");

    public BugHuntDxvkExtrasTests()
    {
        _game = Path.Combine(_root, "game");
        Directory.CreateDirectory(_game);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* temp folder; ignore */ }
    }

    private static readonly byte[] Rs = { 0x5E, 0x5E };
    private static readonly byte[] Dxvk = { 0xD1 };
    private static readonly byte[] Foreign = { 0x9A, 0x9A, 0x9A };
    private static bool IsRs(string p) => File.Exists(p) && File.ReadAllBytes(p).SequenceEqual(Rs);

    private string G(string name) => Path.Combine(_game, name);
    private void Put(string name, byte[] bytes) => File.WriteAllBytes(G(name), bytes);
    private byte[] Read(string name) => File.ReadAllBytes(G(name));

    private GameCardViewModel Card(GraphicsApiType api, params string[] dxvkDlls) => new()
    {
        GameName = _name,
        InstallPath = _game,
        GraphicsApi = api,
        DxvkRecord = dxvkDlls.Length == 0 ? null
            : new DxvkInstalledRecord { GameName = _name, InstallPath = _game, InstalledDlls = dxvkDlls.ToList() },
    };

    // ── DXVK: names another component uses ────────────────────────────────────

    [Fact]
    public void Dxvk_NameUsedByAnExtra_IsHeld()
    {
        var owners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["DXGI.dll"] = "RTX Encore" };
        var card = Card(GraphicsApiType.DirectX11);
        Assert.Null(DxvkService.FindHeldName(card, null, owners)); // no file: a leftover record doesn't block

        Put("dxgi.dll", Foreign);
        var held = DxvkService.FindHeldName(card, null, owners);
        Assert.Equal("dxgi.dll", held?.Name, ignoreCase: true);
        Assert.Equal("RTX Encore", held?.Owner);
        // DX9 doesn't write dxgi.dll
        Assert.Null(DxvkService.FindHeldName(Card(GraphicsApiType.DirectX9), null, owners));
        // A reinstall over DXVK's own file goes ahead
        var installed = Card(GraphicsApiType.DirectX11, "d3d11.dll", "dxgi.dll");
        Assert.Null(DxvkService.FindHeldName(installed, installed.DxvkRecord, owners));
    }

    [Theory]
    [InlineData("ReShade")]
    [InlineData("OptiScaler")]
    [InlineData("DXVK")]
    public void Dxvk_NamesItWorksWith_AreNotHeld(string owner)
    {
        Put("dxgi.dll", Foreign);
        var owners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["dxgi.dll"] = owner };
        Assert.Null(DxvkService.FindHeldName(Card(GraphicsApiType.DirectX11), null, owners));
    }

    [Fact]
    public void Dxvk_ReinstallInDx9Game_UsesDx9()
    {
        // After a DX9 install the card says Vulkan
        var card = Card(GraphicsApiType.Vulkan, "d3d9.dll");
        Assert.Equal(GraphicsApiType.DirectX9, DxvkService.InstallApi(card.GraphicsApi, card.DxvkRecord));
        Assert.Equal(GraphicsApiType.DirectX11, DxvkService.InstallApi(GraphicsApiType.DirectX11, Card(GraphicsApiType.DirectX11, "d3d11.dll", "dxgi.dll").DxvkRecord));
        Assert.Equal(GraphicsApiType.Vulkan, DxvkService.InstallApi(GraphicsApiType.Vulkan, null));
    }

    [Fact]
    public void Dxvk_TrackBackup_OnlyForItsOwnNamesWithARealBackup()
    {
        var http = new HttpClient();
        var service = new DxvkService(http, null!, null!, TestEnvironment.NewReleaseClient(http));
        service.SaveRecord(Card(GraphicsApiType.DirectX11, "d3d11.dll", "dxgi.dll").DxvkRecord!);

        Put("dxgi.dll.original", Array.Empty<byte>());
        Assert.False(service.TrackBackup(_name, _game, "dxgi.dll"));   // a sentinel, not a file
        Put("version.dll.original", Foreign);
        Assert.False(service.TrackBackup(_name, _game, "version.dll")); // not DXVK's name
        Put("dxgi.dll.original", Foreign);
        Assert.True(service.TrackBackup(_name, _game, "dxgi.dll"));
        Assert.Equal(new[] { "dxgi.dll" }, service.FindRecord(_name, _game)!.BackedUpFiles);
        service.RemoveRecord(_name, _game);
    }

    // ── ASI Loader under a name DXVK took over ────────────────────────────────

    private (UltimateAsiLoaderService Ual, AuxInstallService Aux) AsiLoader(bool adopted)
    {
        var http = new HttpClient();
        var aux = new AuxInstallService(http, null!);
        aux.SaveAuxRecord(new AuxInstalledRecord
        {
            GameName = _name, InstallPath = _game, AddonType = UltimateAsiLoaderService.AddonType,
            InstalledAs = "d3d11.dll", AdoptedFromMod = adopted,
        });
        return (new UltimateAsiLoaderService(http, new NullReporter(), aux, TestEnvironment.NewReleaseClient(http)), aux);
    }

    [Fact]
    public void AsiLoaderRemoved_KeepsDxvkDll_AndGameFileBecomesItsBackup()
    {
        var (ual, aux) = AsiLoader(adopted: false);
        Put("d3d11.dll", Dxvk);
        Put("d3d11Hooked.dll", Foreign); // the game's own file, chained by ASI Loader

        Assert.True(ual.Uninstall(Card(GraphicsApiType.DirectX11, "d3d11.dll", "dxgi.dll")));
        Assert.Equal(Dxvk, Read("d3d11.dll"));
        Assert.Equal(Foreign, Read("d3d11.dll.original"));
        Assert.False(File.Exists(G("d3d11Hooked.dll")));
        Assert.Null(aux.FindRecord(_name, _game, UltimateAsiLoaderService.AddonType));
    }

    [Fact]
    public void AdoptedAsiLoaderRemoved_KeepsDxvkDll_AndTheModsCopy()
    {
        var (ual, _) = AsiLoader(adopted: true);
        Put("d3d11.dll", Dxvk);
        Put("d3d11.dll.original", Foreign); // the mod's own ASI Loader

        Assert.True(ual.Uninstall(Card(GraphicsApiType.DirectX11, "d3d11.dll", "dxgi.dll")));
        Assert.Equal(Dxvk, Read("d3d11.dll"));
        Assert.Equal(Foreign, Read("d3d11.dll.original"));
    }

    [Fact]
    public void AsiLoaderRemoved_NameStillItsOwn_IsDeleted()
    {
        var (ual, _) = AsiLoader(adopted: false);
        Put("d3d11.dll", Rs);
        Put("d3d11Hooked.dll", Foreign);

        Assert.True(ual.Uninstall(Card(GraphicsApiType.DirectX11)));
        Assert.Equal(Foreign, Read("d3d11.dll"));
    }

    // ── ReShade beside dgVoodoo2 ──────────────────────────────────────────────

    [Fact]
    public void DgVoodooInstall_ReShadeAtRiskOnlyWhenTheBackupSlotHoldsAnotherFile()
    {
        Put("d3d9.dll", Rs);
        Assert.False(DgVoodooReShade.WouldBeLost(G("d3d9.dll"), IsRs)); // becomes d3d9.dll.original
        Put("d3d9.dll.original", Foreign);
        Assert.True(DgVoodooReShade.WouldBeLost(G("d3d9.dll"), IsRs));
        Put("d3d9.dll.original", Array.Empty<byte>());
        Assert.True(DgVoodooReShade.WouldBeLost(G("d3d9.dll"), IsRs));
        Put("d3d9.dll.original", Rs);
        Assert.False(DgVoodooReShade.WouldBeLost(G("d3d9.dll"), IsRs));
    }

    [Fact]
    public void DgVoodooRemoved_ReShadeInstalledAfterIt_MovesToD3d9_AndRealDxgiBackupComesBack()
    {
        Put("dxgi.dll", Rs);
        Put("dxgi.dll.original", Foreign);

        Assert.Equal("d3d9.dll", DgVoodooReShade.ReturnToNativeName(_game, "d3d9.dll", IsRs));
        Assert.Equal(Rs, Read("d3d9.dll"));
        Assert.Equal(Foreign, Read("dxgi.dll"));
        Assert.False(File.Exists(G("dxgi.dll.original")));
    }

    [Fact]
    public void DgVoodooRemoved_ReShadeRestoredAsD3d9_DropsTheCopyAndSentinel()
    {
        Put("d3d9.dll", Rs);
        Put("dxgi.dll", Rs);
        Put("dxgi.dll.original", Array.Empty<byte>());

        Assert.Equal("d3d9.dll", DgVoodooReShade.ReturnToNativeName(_game, "d3d9.dll", IsRs));
        Assert.Equal(Rs, Read("d3d9.dll"));
        Assert.False(File.Exists(G("dxgi.dll")));
        Assert.False(File.Exists(G("dxgi.dll.original")));
    }

    [Theory]
    [InlineData(true, "d3d9.dll")]   // the game's own d3d9.dll came back
    [InlineData(false, "dxgi.dll")]  // the user chose dxgi.dll for ReShade
    public void DgVoodooRemoved_ReShadeStaysDxgi(bool gameD3d9, string nativeName)
    {
        if (gameD3d9) Put("d3d9.dll", Foreign);
        Put("dxgi.dll", Rs);

        Assert.Null(DgVoodooReShade.ReturnToNativeName(_game, nativeName, IsRs));
        Assert.Equal(Rs, Read("dxgi.dll"));
        Assert.Equal(gameD3d9, File.Exists(G("d3d9.dll")));
    }

    // ── Frame generation extras ───────────────────────────────────────────────

    private Rtx40MfgService Umfg()
    {
        var staging = Path.Combine(_root, "rtx40mfg");
        Directory.CreateDirectory(Path.Combine(staging, "xess"));
        Directory.CreateDirectory(Path.Combine(_root, "dxc"));
        File.WriteAllBytes(Path.Combine(staging, Rtx40MfgService.StagedDllName), new byte[] { 1, 2, 3 });
        File.WriteAllText(Path.Combine(staging, "staging_format.txt"), "3");
        // Staged so nothing downloads in the background
        File.WriteAllBytes(Path.Combine(staging, "xess", "libxess_fg.dll"), new byte[] { 7 });
        File.WriteAllBytes(Path.Combine(staging, "xess", "libxell.dll"), new byte[] { 8 });
        return new Rtx40MfgService(new HttpClient(), new NullReporter(), TestEnvironment.NewReleaseClient(), staging);
    }

    [Fact]
    public void UmfgUpdate_AnotherModsDllInItsPlace_IsLeftAlone()
    {
        var system = Path.Combine(Environment.SystemDirectory, "version.dll"); // a DLL with another product name
        if (!File.Exists(system)) return;
        File.Copy(system, G("winmm.dll"));
        Put("winmm.dll.original", Array.Empty<byte>()); // sentinel from the first install: no backup would be made

        Assert.Equal(0, Umfg().UpdateInstalledGames(new[] { (_game, "winmm.dll") }));
        Assert.Equal(File.ReadAllBytes(system), Read("winmm.dll"));
    }

    [Fact]
    public void UmfgUninstall_GameRunning_ChangesNothingAndSaysSo()
    {
        var svc = Umfg();
        Put("winmm.dll", Foreign);
        Put("winmm.dll.original", Array.Empty<byte>());
        using (new FileStream(G("winmm.dll"), FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.False(svc.Uninstall(_game, "winmm.dll"));
        Assert.True(File.Exists(G("winmm.dll")));
        Assert.True(svc.Uninstall(_game, "winmm.dll"));
        Assert.False(File.Exists(G("winmm.dll")));
    }

    [Fact]
    public void Dlssg2030Uninstall_GameRunning_ChangesNothingAndSaysSo()
    {
        var svc = new Dlssg20_30Service(new HttpClient(), new NullReporter(), TestEnvironment.NewReleaseClient());
        Put("version.dll", Foreign);
        Put("version.dll.original", Array.Empty<byte>());
        Directory.CreateDirectory(G(Dlssg20_30Service.ModFolderName));
        File.WriteAllText(Path.Combine(G(Dlssg20_30Service.ModFolderName), "rhi_proxy.sha256"),
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Foreign)));
        Put(Dlssg20_30Service.IniFileName, Foreign);
        using (new FileStream(G("version.dll"), FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.False(svc.Uninstall(_game, "version.dll"));
        Assert.True(File.Exists(G(Dlssg20_30Service.IniFileName)));
        Assert.True(svc.Uninstall(_game, "version.dll"));
        Assert.False(File.Exists(G("version.dll")));
        Assert.False(File.Exists(G(Dlssg20_30Service.IniFileName)));
    }

    [Fact]
    public void Dlssg2030_ReplacedProxy_IsNotRhis()
    {
        var staged = Path.Combine(_root, "staged.dll");
        File.WriteAllBytes(staged, new byte[] { 2 });
        Put("version.dll", new byte[] { 1 });
        Assert.False(Dlssg20_30Service.IsOwnProxy(_game, G("version.dll"), staged)); // no hash and different bytes

        var modDir = G(Dlssg20_30Service.ModFolderName);
        Directory.CreateDirectory(modDir);
        File.WriteAllText(Path.Combine(modDir, "rhi_proxy.sha256"),
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(new byte[] { 1 })));
        Assert.True(Dlssg20_30Service.IsOwnProxy(_game, G("version.dll"), staged));  // RHI's older build
        Put("version.dll", new byte[] { 2 });
        Assert.True(Dlssg20_30Service.IsOwnProxy(_game, G("version.dll"), staged));  // the staged build
        Put("version.dll", Foreign);
        Assert.False(Dlssg20_30Service.IsOwnProxy(_game, G("version.dll"), staged)); // the user's own file
    }

    // ── ShortFuse revert ──────────────────────────────────────────────────────

    [Fact]
    public void ShortFuseRevert_OnlyAFreeNameOrReShade()
    {
        Assert.True(MainViewModel.IsReShadeRevertTargetUsable(G("dxgi.dll")));
        Put("dxgi.dll", System.Text.Encoding.ASCII.GetBytes("ReShade https://reshade.me"));
        Assert.True(MainViewModel.IsReShadeRevertTargetUsable(G("dxgi.dll")));
        Put("dxgi.dll", Foreign);
        Assert.False(MainViewModel.IsReShadeRevertTargetUsable(G("dxgi.dll")));
    }

    [Theory]
    [InlineData("winmm.dll", false, true)]
    [InlineData(null, false, false)] // nothing would load the .asi: RHI may still move ReShade to a DLL name later
    [InlineData("", false, false)]
    [InlineData("winmm.dll", true, false)]
    public void ShortFuseRevert_NameTaken_KeepsTheAsiOnlyWhenSomethingLoadsIt(string? asiLoader, bool is32Bit, bool expected)
        => Assert.Equal(expected, MainViewModel.KeepReShadeAsAsi(asiLoader, is32Bit));

    // ── Remove game ───────────────────────────────────────────────────────────

    [Fact]
    public void DxvkWithAnUpdateWaiting_CountsAsInstalled()
        => Assert.True(new GameCardViewModel { DxvkStatus = GameStatus.UpdateAvailable }.IsDxvkInstalled);
}
