using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>Luma's two release formats, Luma.toml edits and the Luma download source (docs/luma-standalone-plan.md).</summary>
public class LumaPackageTests
{
    // ── Format ───────────────────────────────────────────────────────────────

    [Fact]
    public void Detect_AddonFormat_ReShadeDxgiAndAddon()
    {
        // Filoppi latest-840: dxgi.dll = ReShade, Luma-Generic Mod.addon
        Assert.Equal(LumaFormat.ReShadeAddon,
            LumaPackage.Detect(new[] { "dxgi.dll", "Luma-Generic Mod.addon" }, rootDxgiIsReShade: true));
    }

    [Fact]
    public void Detect_Standalone_DxgiNotReShadeNoAddon()
    {
        // Izueh latest-128: dxgi.dll = Luma, no add-on
        Assert.Equal(LumaFormat.Standalone,
            LumaPackage.Detect(new[] { "dxgi.dll", "nvngx_dlss.dll", "libxess.dll" }, rootDxgiIsReShade: false));
    }

    [Fact]
    public void Detect_AddonAtRootWins_EvenWithNonReShadeDxgi()
    {
        Assert.Equal(LumaFormat.ReShadeAddon,
            LumaPackage.Detect(new[] { "dxgi.dll", "Luma-Prey.addon64" }, rootDxgiIsReShade: false));
    }

    [Fact]
    public void Detect_NothingToGoBy_IsAddonFormat()
    {
        Assert.Equal(LumaFormat.ReShadeAddon, LumaPackage.Detect(new[] { "nvngx_dlss.dll" }, rootDxgiIsReShade: false));
        Assert.Equal(LumaFormat.ReShadeAddon, LumaPackage.Detect(Array.Empty<string>(), rootDxgiIsReShade: false));
    }

    [Theory]
    [InlineData("dxgi.dll", true)]
    [InlineData("DXGI.DLL", true)]
    [InlineData("/dxgi.dll", true)]
    [InlineData("Luma/dxgi.dll", false)]
    [InlineData("Luma\\dxgi.dll", false)]
    [InlineData("d3d11.dll", false)]
    public void IsRootFile(string path, bool expected) =>
        Assert.Equal(expected, LumaPackage.IsRootFile(path, "dxgi.dll"));

    // ── Luma.toml ────────────────────────────────────────────────────────────

    private const string Toml =
        "[\"Luma Advanced\"]\n\"Shader#C86DCBDA\" = \"9404048783529327455\"\n\n[Luma]\nDisplayMode = 1\nDLSSRenderPreset = 13\n";

    [Fact]
    public void Toml_GetValue_ReadsKeyInItsTable()
    {
        Assert.Equal("1", LumaToml.GetValue(Toml, "Luma", "DisplayMode"));
        Assert.Equal("13", LumaToml.GetValue(Toml, "Luma", "DLSSRenderPreset"));
        Assert.Null(LumaToml.GetValue(Toml, "Luma", "OverlayKey"));
        Assert.Null(LumaToml.GetValue(Toml, "ReShade", "DisplayMode"));
    }

    [Fact]
    public void Toml_SetValue_ReplacesOnlyThatLine()
    {
        var updated = LumaToml.SetValue(Toml, "Luma", "DisplayMode", "0");
        Assert.Equal(Toml.Replace("DisplayMode = 1", "DisplayMode = 0"), updated);
    }

    [Fact]
    public void Toml_SetValue_AddsKeyAtEndOfItsTable()
    {
        var text = "[Luma]\nDisplayMode = 1\n\n[ReShade]\nLoad = true\n";
        var updated = LumaToml.SetValue(text, "Luma", "OverlayKey", "120");
        Assert.Equal("[Luma]\nDisplayMode = 1\nOverlayKey = 120\n\n[ReShade]\nLoad = true\n", updated);
    }

    [Fact]
    public void Toml_SetValue_AddsTableWhenMissing_AndCreatesFromEmpty()
    {
        Assert.Equal("[Luma]\nDisplayMode = 1\n", LumaToml.SetValue("", "Luma", "DisplayMode", "1"));
        var withOther = LumaToml.SetValue("[ReShade]\nLoad = true\n", "Luma", "DisplayMode", "1");
        Assert.Equal("[ReShade]\nLoad = true\n\n[Luma]\nDisplayMode = 1\n", withOther);
    }

    [Fact]
    public void Toml_SetValue_KeepsCrlf()
    {
        var updated = LumaToml.SetValue("[Luma]\r\nDisplayMode = 1\r\n", "Luma", "OverlayKey", "45");
        Assert.Equal("[Luma]\r\nDisplayMode = 1\r\nOverlayKey = 45\r\n", updated);
    }

    [Fact]
    public void Toml_SetValue_QuotedTableNameMatches_AndSameKeyInOtherTableUntouched()
    {
        var text = "[ReShade]\nDisplayMode = 5\n[Luma]\nDisplayMode = 1\n";
        var updated = LumaToml.SetValue(text, "Luma", "DisplayMode", "0");
        Assert.Equal("[ReShade]\nDisplayMode = 5\n[Luma]\nDisplayMode = 0\n", updated);
        Assert.Equal("x", LumaToml.GetValue("[\"Luma Advanced\"]\nA = \"x\"\n", "Luma Advanced", "A"));
    }

    [Fact]
    public void Toml_RemoveValue_RemovesOnlyThatKey()
    {
        var updated = LumaToml.RemoveValue(Toml, "Luma", "DisplayMode");
        Assert.Null(LumaToml.GetValue(updated, "Luma", "DisplayMode"));
        Assert.Equal("13", LumaToml.GetValue(updated, "Luma", "DLSSRenderPreset"));
        Assert.Contains("[Luma]", updated);
    }

    // ── Download source ──────────────────────────────────────────────────────

    [Fact]
    public void ResolveDownloadUrl_DefaultRepo_Unchanged()
    {
        const string url = "https://github.com/Filoppi/Luma-Framework/releases/download/latest-840/Luma-Prey.zip";
        Assert.Equal(url, LumaSource.ResolveDownloadUrl(url, LumaSource.DefaultRepo));
    }

    [Fact]
    public void ResolveDownloadUrl_TestRepo_SameAssetFromItsLatestRelease()
    {
        Assert.Equal("https://github.com/Izueh/Luma-Framework/releases/latest/download/Luma-Final_Fantasy_XV.zip",
            LumaSource.ResolveDownloadUrl(
                "https://github.com/Filoppi/Luma-Framework/releases/download/latest-840/Luma-Final_Fantasy_XV.zip",
                "Izueh/Luma-Framework"));
        Assert.Equal("https://github.com/Izueh/Luma-Framework/releases/latest/download/Luma-Unreal_Engine.zip",
            LumaSource.ResolveDownloadUrl(
                "https://github.com/Filoppi/Luma-Framework/releases/latest/download/Luma-Unreal_Engine.zip",
                "Izueh/Luma-Framework"));
    }

    [Fact]
    public void ResolveDownloadUrl_OtherHosts_Unchanged()
    {
        const string url = "https://www.nexusmods.com/prey2017/mods/149";
        Assert.Equal(url, LumaSource.ResolveDownloadUrl(url, "Izueh/Luma-Framework"));
    }

    [Theory]
    [InlineData("Izueh/Luma-Framework", true)]
    [InlineData("Filoppi/Luma-Framework", true)]
    [InlineData("Izueh/Luma.Framework_2", true)]
    [InlineData("Izueh", false)]
    [InlineData("https://github.com/Izueh/Luma-Framework", false)]
    [InlineData("a/b/c", false)]
    [InlineData("a b/c", false)]
    public void IsRepoName(string s, bool expected) => Assert.Equal(expected, LumaSource.IsRepoName(s));
}
