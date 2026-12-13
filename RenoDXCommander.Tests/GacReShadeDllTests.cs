using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>
/// GAC symlink games (Terraria): the ReShade in use is the file the GAC folder links to, not the first
/// ReShade DLL in the game folder. An old dxgi.dll there kept an update flagged that never cleared.
/// </summary>
public class GacReShadeDllTests
{
    private const string Game = @"F:\Steam\common\Terraria";
    private const string Gac  = @"C:\Windows\GAC_32\Xna";

    private static string? Find(Dictionary<string, string> links, params string[] reShadeFiles) =>
        AuxInstallService.FindGacReShadeDll(Game, Gac,
            p => links.GetValueOrDefault(Path.GetFileName(p)),
            p => reShadeFiles.Contains(Path.GetFileName(p)));

    [Fact]
    public void LinkedFileWins_OverOldDxgi() =>
        Assert.Equal("d3d9.dll", Find(new() { ["d3d9.dll"] = Game + @"\d3d9.dll" }, "dxgi.dll", "d3d9.dll"));

    [Fact]
    public void LinkTarget_IgnoresCaseAndSlashes() =>
        Assert.Equal("d3d9.dll", Find(new() { ["d3d9.dll"] = "f:/steam/common/terraria/D3D9.dll" }, "d3d9.dll"));

    [Fact]
    public void NoLink_ReturnsNull() => Assert.Null(Find(new(), "dxgi.dll", "d3d9.dll"));

    [Fact]
    public void LinkToAnotherFolder_ReturnsNull() =>
        Assert.Null(Find(new() { ["d3d9.dll"] = @"D:\Other\d3d9.dll" }, "d3d9.dll"));

    [Fact]
    public void LinkedFileNotReShade_ReturnsNull() =>
        Assert.Null(Find(new() { ["d3d9.dll"] = Game + @"\d3d9.dll" }, "dxgi.dll"));
}
