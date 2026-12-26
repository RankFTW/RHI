using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>
/// Proxy DLL names held by RHI components that track the name themselves (RE Framework's dinput8.dll,
/// DXVK, dgVoodoo2's d3d9.dll, ReShade, OptiScaler, Display Commander) must be known as taken, so
/// ASI Loader never replaces or chains them and extras' pickers block them.
/// </summary>
public class ProxyDllOwnerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "rhi-proxyowner-" + Guid.NewGuid().ToString("N"));

    public ProxyDllOwnerTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException) { /* temp folder; ignore */ }
    }

    [Fact]
    public void ReFramework_OwnsDinput8()
    {
        var card = new GameCardViewModel { GameName = "RE Game", InstallPath = _dir };
        Assert.Null(UltimateAsiLoaderService.FixedRhiDllOwner(card, "dinput8.dll"));

        card.RefRecord = new REFrameworkInstalledRecord { GameName = "RE Game", InstallPath = _dir };
        Assert.Equal("RE Framework", UltimateAsiLoaderService.FixedRhiDllOwner(card, "DINPUT8.dll"));
    }

    [Fact]
    public void Dxvk_OwnsItsRootDlls()
    {
        var card = new GameCardViewModel
        {
            GameName = "DX11 Game",
            InstallPath = _dir,
            DxvkRecord = new DxvkInstalledRecord { InstalledDlls = new List<string> { "d3d11.dll", "dxgi.dll" } },
        };
        Assert.Equal("DXVK", UltimateAsiLoaderService.FixedRhiDllOwner(card, "dxgi.dll"));
        Assert.Equal("DXVK", UltimateAsiLoaderService.FixedRhiDllOwner(card, "d3d11.dll"));
        Assert.Null(UltimateAsiLoaderService.FixedRhiDllOwner(card, "version.dll"));
    }

    [Fact]
    public void DgVoodoo_ConfAloneDoesNotClaimD3d9()
    {
        var card = new GameCardViewModel { GameName = "DX9 Game", InstallPath = _dir };
        Assert.Null(UltimateAsiLoaderService.FixedRhiDllOwner(card, "d3d9.dll"));

        File.WriteAllText(Path.Combine(_dir, "dgVoodoo.conf"), "");
        Assert.Null(UltimateAsiLoaderService.FixedRhiDllOwner(card, "d3d9.dll"));
        File.WriteAllText(Path.Combine(_dir, "d3d9.dll"), "unrelated DLL");
        Assert.Null(UltimateAsiLoaderService.FixedRhiDllOwner(card, "d3d9.dll"));
    }

    [Fact]
    public void PendingLegacyInstallProtectsOnlyFilesThatExist()
    {
        var card = new GameCardViewModel { InstallPath = _dir };
        Directory.CreateDirectory(Path.Combine(_dir, ".rhi-legacy-graphics.pending"));
        File.WriteAllText(Path.Combine(_dir, "ddraw.dll"), "pending");
        Assert.NotNull(UltimateAsiLoaderService.FixedRhiDllOwner(card, "DDraw.dll"));
        Assert.Null(UltimateAsiLoaderService.FixedRhiDllOwner(card, "d3d9.dll"));
        Assert.Null(UltimateAsiLoaderService.FixedRhiDllOwner(card, "dxgi.dll"));
    }

    [Fact]
    public void DxvkClaimsBothDx8NamesAheadOfStaleReShadeButNotAnOptiScalerPlugin()
    {
        var card = new GameCardViewModel
        {
            InstallPath = _dir, RsInstalledFile = "d3d9.dll",
            DxvkRecord = new DxvkInstalledRecord
            {
                InstallPath = _dir, InstalledDlls = ["d3d8.dll", "d3d9.dll"], PluginFolderDlls = ["dxgi.dll"]
            }
        };
        Assert.Equal("DXVK", UltimateAsiLoaderService.FixedRhiDllOwner(card, "D3D8.dll"));
        Assert.Equal("DXVK", UltimateAsiLoaderService.FixedRhiDllOwner(card, "d3d9.dll"));
        Assert.Null(UltimateAsiLoaderService.FixedRhiDllOwner(card, "dxgi.dll"));
        card.DxvkRecord.InstallPath = Path.Combine(_dir, "other");
        Assert.Null(UltimateAsiLoaderService.FixedRhiDllOwner(card, "d3d8.dll"));
    }

    [Theory]
    [InlineData("d3d9.dll")]
    [InlineData("dxgi.dll")]
    [InlineData("opengl32.dll")]
    public void NexusClaimsOnlyRecordedLocalProxies(string name)
    {
        var card = new GameCardViewModel { InstallPath = _dir };
        RhiInstallManifest.SetComponent(_dir, NrNexusService.Component, [name, "NR-Nexus/d3d11.dll", "../version.dll"]);
        Assert.Null(UltimateAsiLoaderService.FixedRhiDllOwner(card, name));
        File.WriteAllText(Path.Combine(_dir, name), "managed");
        File.WriteAllText(Path.Combine(_dir, "d3d11.dll"), "different owner");
        Assert.Equal("NR Nexus Bridge", UltimateAsiLoaderService.FixedRhiDllOwner(card, name));
        Assert.Null(UltimateAsiLoaderService.FixedRhiDllOwner(card, "d3d11.dll"));
        Assert.Null(UltimateAsiLoaderService.FixedRhiDllOwner(card, "version.dll"));
    }

    [Fact]
    public void SourceUsesBinProxyWithoutHoldingTheRootName()
    {
        var card = new GameCardViewModel { InstallPath = _dir };
        var bin = Directory.CreateDirectory(Path.Combine(_dir, "bin")).FullName;
        RhiInstallManifest.SetComponent(_dir, NrNexusService.Component, ["bin/d3d9.dll"]);
        File.WriteAllText(Path.Combine(bin, "d3d9.dll"), "managed");
        File.WriteAllText(Path.Combine(_dir, "d3d9.dll"), "unrelated");
        Assert.Equal("NR Nexus Bridge", UltimateAsiLoaderService.FixedRhiDllOwner(card, "bin/d3d9.dll"));
        Assert.Null(UltimateAsiLoaderService.FixedRhiDllOwner(card, "d3d9.dll"));
        card.InstallPath = bin;
        Assert.Equal("NR Nexus Bridge", UltimateAsiLoaderService.FixedRhiDllOwner(card, "D3D9.dll"));
    }
}
