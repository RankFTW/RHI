using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>What the per-game Shaders / Addons modes load, "Global + Select" included.</summary>
public class ReShadeModesTests
{
    private const string Custom = ShaderPackService.CustomShaderSentinel;
    private static readonly string[] Global = { "A", "B" };

    [Theory]
    [InlineData(null, "A,B")]
    [InlineData("Global", "A,B")]
    [InlineData("Select", "b,C")]
    [InlineData("GlobalSelect", "A,B,C")]
    [InlineData("Custom", Custom)]
    [InlineData("Off", null)]
    public void Shaders_ByMode(string? mode, string? expected)
        => Assert.Equal(expected?.Split(','), ReShadeModes.ResolveShaders(mode, new[] { "b", "C" }, false, false, Global));

    [Fact]
    public void Shaders_GlobalSelect_FollowsTheGlobalSetting()
    {
        string[] own = { "C" };
        Assert.Equal(new[] { "C" }, ReShadeModes.ResolveShaders("GlobalSelect", own, globalOff: true, useCustom: false, Global));
        Assert.Equal(new[] { Custom, "C" }, ReShadeModes.ResolveShaders("GlobalSelect", own, false, useCustom: true, Global));
        Assert.Null(ReShadeModes.ResolveShaders("GlobalSelect", Array.Empty<string>(), true, false, Global));
        Assert.Equal(Global, ReShadeModes.ResolveShaders("GlobalSelect", null, false, false, Global));
    }

    [Fact]
    public void Shaders_SelectWithoutASelection_FollowsGlobal()
    {
        Assert.Equal(Global, ReShadeModes.ResolveShaders("Select", null, false, false, Global));
        Assert.Empty(ReShadeModes.ResolveShaders("Select", Array.Empty<string>(), false, false, Global)!);
    }

    [Theory]
    [InlineData("Global", "A,B")]
    [InlineData("Select", "b,C")]
    [InlineData("GlobalSelect", "A,B,C")]
    [InlineData("Off", "")] // the startup sync once treated Off as Global
    public void Addons_ByMode(string mode, string expected)
        => Assert.Equal(expected.Split(',', StringSplitOptions.RemoveEmptyEntries), ReShadeModes.ResolveAddons(mode, new[] { "b", "C" }, Global));

    [Fact]
    public void Addons_TheGamesDlss5ToolWinsOverTheGlobalOne()
    {
        string[] global = { "A", "DLSS5 Tool" }, own = { "DLSS Tool (ShortFuse)" };
        Assert.Equal(new[] { "A", "DLSS Tool (ShortFuse)" }, ReShadeModes.ResolveAddons("GlobalSelect", own, global));
        Assert.Equal(new[] { "A" }, ReShadeModes.GlobalAddonsBeside(own, global));
        Assert.Equal(global, ReShadeModes.ResolveAddons("GlobalSelect", new[] { "DLSS5 Tool" }, global));
    }

    [Fact]
    public void Extras_LeavesOutTheGlobalOnes()
        => Assert.Equal(new[] { "C" }, ReShadeModes.Extras(new[] { "a", "C", "c" }, Global));

    [Fact]
    public void Labels_GoBackAndForth()
    {
        foreach (var label in DetailPanelBuilder.ShaderModeItems)
            Assert.Equal(label, ReShadeModes.Label(ReShadeModes.FromLabel(label)));
        Assert.Equal("GlobalSelect", ReShadeModes.FromLabel("Global + Select"));
    }

    [Theory]
    [InlineData("global+A,B", true, "A,B")]
    [InlineData("Global + A", true, "A")]
    [InlineData("global+select", true, "")]
    [InlineData("A,B", false, "")]
    [InlineData("global", false, "")]
    public void GlobalPlus_Parses(string text, bool ok, string extras)
    {
        Assert.Equal(ok, ReShadeModes.TrySplitGlobalPlus(text, out var found));
        Assert.Equal(extras, found);
    }

    [Theory]
    [InlineData("global", "Global")]
    [InlineData("Global + Select", "GlobalSelect")]
    [InlineData("global+select", "GlobalSelect")]
    [InlineData("GlobalSelect", "GlobalSelect")]
    [InlineData("OFF", "Off")]
    [InlineData("both", null)]
    public void AddonMode_Parses(string text, string? expected) => Assert.Equal(expected, ReShadeModes.ParseAddonMode(text));
}
