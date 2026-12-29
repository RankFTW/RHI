using RenoDXCommander.Models;
using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public class LegacyGraphicsUiTests
{
    [Theory]
    [InlineData(GraphicsApiType.DirectDraw, MachineType.I386)]
    [InlineData(GraphicsApiType.Glide, MachineType.I386)]
    [InlineData(GraphicsApiType.Glide, MachineType.x64)]
    [InlineData(GraphicsApiType.DirectX9, MachineType.I386)]
    [InlineData(GraphicsApiType.DirectX9, MachineType.x64)]
    public void DgVoodooProvidesBothOutputs(GraphicsApiType api, MachineType machine)
    {
        Assert.Equal(new[] { LegacyGraphicsRoute.DgVoodoo11, LegacyGraphicsRoute.DgVoodoo12 },
            DetailPanelBuilder.LegacyRoutes(api, machine));
    }

    [Fact]
    public void DirectX8AlsoOffersD3D8To9OnX86()
    {
        Assert.Equal(new[] { LegacyGraphicsRoute.DgVoodoo11, LegacyGraphicsRoute.DgVoodoo12, LegacyGraphicsRoute.D3D8To9 },
            DetailPanelBuilder.LegacyRoutes(GraphicsApiType.DirectX8, MachineType.I386));
    }

    [Theory]
    [InlineData(GraphicsApiType.DirectX8, MachineType.x64)]
    [InlineData(GraphicsApiType.DirectDraw, MachineType.x64)]
    [InlineData(GraphicsApiType.DirectX9, MachineType.Native)]
    [InlineData(GraphicsApiType.Glide, MachineType.Itanium)]
    [InlineData(GraphicsApiType.DirectX11, MachineType.I386)]
    [InlineData(GraphicsApiType.Vulkan, MachineType.x64)]
    [InlineData(GraphicsApiType.Unknown, MachineType.I386)]
    public void UnsupportedInputDoesNotSelectADifferentArchitecture(GraphicsApiType api, MachineType machine)
        => Assert.Empty(DetailPanelBuilder.LegacyRoutes(api, machine));
}
