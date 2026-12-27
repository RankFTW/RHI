using RenoDXCommander.Services;
using Xunit;
using API = RenoDXCommander.Models.GraphicsApiType;

namespace RenoDXCommander.Tests;

public class GraphicsDependencyPlannerTests
{
    [Theory]
    [InlineData(API.DirectDraw, 32, API.DirectX11, "dgvoodoo-dx11")]
    [InlineData(API.Glide, 64, API.DirectX11, "dgvoodoo-glide-dx11")]
    [InlineData(API.DirectX8, 32, API.DirectX11, "dgvoodoo-dx11")]
    [InlineData(API.DirectX8, 64, API.Vulkan, "dxvk-dx8")]
    [InlineData(API.DirectX9, 32, API.DirectX9, "native")]
    [InlineData(API.DirectX10, 64, API.DirectX10, "native")]
    [InlineData(API.OpenGL, 64, API.OpenGL, "native")]
    [InlineData(API.DirectX11, 64, API.DirectX11, "native")]
    [InlineData(API.DirectX12, 64, API.DirectX12, "native")]
    [InlineData(API.Vulkan, 64, API.Vulkan, "native")]
    [InlineData(API.DirectX11, 32, API.DirectX11, "native")]
    public void Defaults(API original, int bits, API effective, string route)
    {
        var plan = GraphicsDependencyPlanner.Plan(GraphicsDependencyPlanner.Nexus, "game.exe", original, bits);
        Assert.Equal(effective, plan.Effective);
        Assert.Equal(route, plan.Route);
        Assert.Equal(route != "native" || bits == 32 || original is API.DirectX9 or API.DirectX10 or API.OpenGL, plan.Bridge);
    }

    [Fact]
    public async Task IndependentPluginActuallyDrivesTheSameDependencyExecutor()
    {
        var plugin = new GraphicsPluginCapability("fixture", new HashSet<API>(), new HashSet<API>{API.DirectX9},
            new HashSet<int>{32}, new[]{"d3d8to9"}, new HashSet<int>());
        var plan = GraphicsDependencyPlanner.Plan(plugin, "fixture.exe", API.DirectX8, 32);
        Assert.Equal("fixture", plan.Plugin);
        Assert.Equal("d3d8to9", plan.Route);
        string? executed = null;
        await GraphicsDependencyPlanner.ExecuteAsync(plan, route => { executed = route.Id; return Task.CompletedTask; });
        Assert.Equal("d3d8to9", executed);
        Assert.Throws<InvalidOperationException>(() => GraphicsDependencyPlanner.Plan(plugin, "fixture.exe", API.DirectX8, 64));
    }

    [Theory]
    [InlineData(32)]
    [InlineData(64)]
    public async Task DirectPluginUsesItsOwnBitnessAfterConversion(int bits)
    {
        var plugin = new GraphicsPluginCapability("direct-fixture", new HashSet<API>{API.DirectX11},
            new HashSet<API>(), new HashSet<int>(), new[]{"dgvoodoo-glide-dx11"}, new HashSet<int>{32,64});
        var plan = GraphicsDependencyPlanner.Plan(plugin, "fixture.exe", API.Glide, bits);
        Assert.False(plan.Bridge);
        Assert.Equal(API.DirectX11, plan.Effective);
        string? executed = null;
        await GraphicsDependencyPlanner.ExecuteAsync(plan, route => { executed = route.Id; return Task.CompletedTask; });
        Assert.Equal("dgvoodoo-glide-dx11", executed);
        Assert.False(GraphicsDependencyPlanner.Plan(plugin, "fixture.exe", API.Glide, bits, plan.Converter).Bridge);
        Assert.False(GraphicsDependencyPlanner.Plan(plugin, "fixture.exe", API.DirectX11, bits).Bridge);
    }

    [Fact]
    public async Task ExistingRouteWinsAndDoesNotExecute()
    {
        var route = GraphicsDependencyPlanner.FindLegacy(API.DirectX8, LegacyGraphicsRoute.D3D8To9, 32)!;
        var plan = GraphicsDependencyPlanner.Plan(GraphicsDependencyPlanner.Nexus, "game.exe", API.DirectX8, 32, route);
        Assert.Equal(GraphicsDependencyAction.Reuse, plan.Action);
        Assert.Equal(API.DirectX9, plan.Effective);
        await GraphicsDependencyPlanner.ExecuteAsync(plan, _ => throw new Exception("Must not install an existing route"));
        Assert.Throws<InvalidOperationException>(() => GraphicsDependencyPlanner.Plan(GraphicsDependencyPlanner.Nexus, "game.exe", API.DirectX8, 32, route, "dgvoodoo-dx11"));
    }

    [Theory]
    [InlineData(API.Unknown, 32)]
    [InlineData(API.DirectDraw, 64)]
    [InlineData(API.DirectX8, 16)]
    public void UnknownOrUnsupportedDoesNotGuess(API original, int bits) =>
        Assert.Throws<InvalidOperationException>(() => GraphicsDependencyPlanner.Plan(GraphicsDependencyPlanner.Nexus, "game.exe", original, bits));
}
