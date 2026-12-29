using System.Security.Cryptography;
using RenoDXCommander.Services;
using Xunit;
using API = RenoDXCommander.Models.GraphicsApiType;

namespace RenoDXCommander.Tests;

public class GraphicsDependencyLinksTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("rhi-dependency-").FullName;
    public void Dispose() => Directory.Delete(folder, recursive: true);
    private static GraphicsDependencyLink Edge(string plugin, bool created, bool pending = false) =>
        new(plugin, "Game.exe", API.DirectDraw, "dgvoodoo-dx11", 32, created, pending);

    [Fact]
    public void PendingAndSharedOwnershipSurviveReopen()
    {
        var first = Edge("NrNexus", true, true);
        GraphicsDependencyLinks.Put(folder, first);
        Assert.True(Assert.Single(GraphicsDependencyLinks.Read(folder)).Pending);
        Assert.True(GraphicsDependencyLinks.MayRemove(folder, first));
        GraphicsDependencyLinks.Put(folder, Edge("fixture", false));
        Assert.False(GraphicsDependencyLinks.MayRemove(folder, first));
        GraphicsDependencyLinks.Forget(folder, "NrNexus");
        Assert.True(Assert.Single(GraphicsDependencyLinks.Read(folder)).Created);
        GraphicsDependencyLinks.Forget(folder, "fixture");
        Assert.Empty(GraphicsDependencyLinks.Read(folder));
    }

    [Fact]
    public void OnlyActualConverterFileOwnershipPreventsRemoval()
    {
        var link = Edge("NrNexus", true) with { Files = new() { ["DDraw.dll"] = new string('a', 64) } };
        GraphicsDependencyLinks.Put(folder, link);
        RenoDXCommander.Models.RhiInstallManifest.SetComponent(folder, "Unrelated", new[]{"unrelated.dll"});
        Assert.True(GraphicsDependencyLinks.MayRemove(folder, link));
        RenoDXCommander.Models.RhiInstallManifest.SetComponent(folder, "OtherWrapper", new[]{"ddraw.dll"});
        Assert.False(GraphicsDependencyLinks.MayRemove(folder, link));
    }

    [Fact]
    public void BorrowedOrChangedConverterIsNotOwned()
    {
        string path = Path.Combine(folder, "DDraw.dll");
        File.WriteAllText(path, "recorded wrapper");
        var edge = Edge("NrNexus", false) with { Files = new() { ["DDraw.dll"] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))) } };
        GraphicsDependencyLinks.Put(folder, edge);
        Assert.True(GraphicsDependencyLinks.Matches(folder, edge));
        Assert.False(GraphicsDependencyLinks.MayRemove(folder, edge));
        File.WriteAllText(path, "player changed wrapper");
        Assert.False(GraphicsDependencyLinks.Matches(folder, edge));
        GraphicsDependencyLinks.Forget(folder, edge.Plugin);
        Assert.Equal("player changed wrapper", File.ReadAllText(path));
    }
}
