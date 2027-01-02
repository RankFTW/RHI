using RenoDXCommander.Models;
using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public class CrcgiTests
{
    [Fact]
    public void TechniqueToken_ReadsTheFirstTechnique()
    {
        const string fx = "#include \"ReShade.fxh\"\nuniform float x;\n\ntechnique CRCGI_v2 <\n  ui_label = \"CRCGI v2\";\n> { pass {} }\n";
        Assert.Equal("CRCGI_v2@CRCGI_v2.fx", CrcgiService.TechniqueToken(fx, "CRCGI_v2.fx"));
    }

    [Fact]
    public void TechniqueToken_FallsBackToTheFileName()
    {
        Assert.Equal("CRCGI_v3@CRCGI_v3.fx", CrcgiService.TechniqueToken("// no technique here", "CRCGI_v3.fx"));
    }

    [Theory]
    [InlineData("v2", "2")]
    [InlineData("v1.2", "1.2")]
    [InlineData("3", "3")]
    public void VersionFromTag(string tag, string expected) => Assert.Equal(expected, CrcgiService.VersionFromTag(tag));

    private const string Preset =
        "Techniques=CRCGI_v2@CRCGI_v2.fx,SMAA@SMAA.fx\r\nTechniqueSorting=CRCGI_v2@CRCGI_v2.fx,SMAA@SMAA.fx\r\n\r\n"
        + "[CRCGI_v2.fx]\r\nIntensity=1.000000\r\nMultibounce=1\r\n\r\n[SMAA.fx]\r\nEdgeDetectionThreshold=0.100000\r\n";

    [Fact]
    public void SetValue_ChangesOnlyTheEffectsKey()
    {
        var t = CrcgiPreset.SetValue(Preset, "CRCGI_v2.fx", "Intensity", "2.000000");
        Assert.Equal("2.000000", CrcgiPreset.GetValue(t, "CRCGI_v2.fx", "Intensity"));
        Assert.Equal("0.100000", CrcgiPreset.GetValue(t, "SMAA.fx", "EdgeDetectionThreshold"));
        Assert.Contains("SMAA@SMAA.fx", t);
    }

    [Fact]
    public void Defines_AreSetKeptAndRemoved()
    {
        var t = CrcgiPreset.SetDefine(Preset, "CRCGI_v2.fx", "CRCGI_RESOLUTION_DIVISOR", "2");
        t = CrcgiPreset.SetDefine(t, "CRCGI_v2.fx", "CRCGI_CASCADES", "6");
        Assert.Equal("CRCGI_RESOLUTION_DIVISOR=2,CRCGI_CASCADES=6", CrcgiPreset.GetValue(t, "CRCGI_v2.fx", "PreprocessorDefinitions"));
        t = CrcgiPreset.SetDefine(t, "CRCGI_v2.fx", "CRCGI_RESOLUTION_DIVISOR", "3");
        Assert.Equal("3", CrcgiPreset.GetDefine(t, "CRCGI_v2.fx", "CRCGI_RESOLUTION_DIVISOR"));
        t = CrcgiPreset.SetDefine(t, "CRCGI_v2.fx", "CRCGI_RESOLUTION_DIVISOR", null);
        Assert.Null(CrcgiPreset.GetDefine(t, "CRCGI_v2.fx", "CRCGI_RESOLUTION_DIVISOR"));
        Assert.Equal("6", CrcgiPreset.GetDefine(t, "CRCGI_v2.fx", "CRCGI_CASCADES"));
    }

    [Fact]
    public void RemoveKeys_ResetsOnlyThoseKeys()
    {
        var t = CrcgiPreset.RemoveKeys(Preset, "CRCGI_v2.fx", new[] { "Intensity" });
        Assert.Null(CrcgiPreset.GetValue(t, "CRCGI_v2.fx", "Intensity"));
        Assert.Equal("1", CrcgiPreset.GetValue(t, "CRCGI_v2.fx", "Multibounce"));
    }

    [Fact]
    public void ReplaceSection_SwapsTheEffectsValuesAndKeepsOtherEffects()
    {
        var author = "Techniques=CRCGI_v2@CRCGI_v2.fx\r\n\r\n[CRCGI_v2.fx]\r\nIntensity=1.400000\r\nShadowAmount=0.600000\r\n";
        var body = CrcgiPreset.GetSection(author, "CRCGI_v2.fx")!;
        var t = CrcgiPreset.ReplaceSection(Preset, "CRCGI_v2.fx", body);
        Assert.Equal("1.400000", CrcgiPreset.GetValue(t, "CRCGI_v2.fx", "Intensity"));
        Assert.Equal("0.600000", CrcgiPreset.GetValue(t, "CRCGI_v2.fx", "ShadowAmount"));
        Assert.Null(CrcgiPreset.GetValue(t, "CRCGI_v2.fx", "Multibounce")); // the author's section is taken whole
        Assert.Equal("0.100000", CrcgiPreset.GetValue(t, "SMAA.fx", "EdgeDetectionThreshold"));
        Assert.Contains("SMAA@SMAA.fx", t);

        var added = CrcgiPreset.ReplaceSection("Techniques=SMAA@SMAA.fx\r\n", "CRCGI_v2.fx", body);
        Assert.Equal("1.400000", CrcgiPreset.GetValue(added, "CRCGI_v2.fx", "Intensity"));
    }

    [Theory]
    [InlineData("Compute Shader/CRCGI_v3_Compute.addon64", "Compute", "CRCGI_v3_Compute.addon64")]
    [InlineData("Compute Shader/reshade-shaders/Shaders/CRCGI_v3.fx", "Compute", "CRCGI_v3.fx")]
    [InlineData("Compute Shader/ComputeOffload/CRCGI_v3.hlsl", "Compute", "CRCGI_v3.hlsl")]
    [InlineData("Compute Shader/ComputeOffload/CRCGI_v3.compute.ini", "Compute", "CRCGI_v3.compute.ini")]
    [InlineData("Pixel Shaders (Use one at a time)/CRCGI_v3_PixelShader.fx", "Pixel", "CRCGI_v3_PixelShader.fx")]
    [InlineData("Pixel Shaders (Use one at a time)/CRCGI_Tonemapper.fx", null, null)]
    [InlineData("Pixel Shaders (Use one at a time)/CTAO.fx", null, null)]
    [InlineData("Pixel Shaders/Effects/CRCGI_v4_0_01_Setup.fxh", "Pixel", "CRCGI_v4_0_01_Setup.fxh")]
    [InlineData("Pixel Shaders/Optional Add-on/CRCGI_v4_0_Pixel.addon32", "Pixel", "CRCGI_v4_0_Pixel.addon32")]
    [InlineData("Standalone Shaders/CRCGI_Tonemapper.fx", null, null)]
    [InlineData("DONATIONS.txt", null, null)]
    [InlineData("Compute Shader/", null, null)]
    public void StagingTarget_SortsTheReleaseZip(string entry, string? build, string? name)
    {
        var t = CrcgiService.StagingTarget(entry);
        Assert.Equal(build, t?.Build);
        Assert.Equal(name, t?.Name);
    }

    [Theory]
    [InlineData("CRCGI_v3_PixelShader.fx", "CRCGI_v3.fx", "CRCGI_v3.fx")]
    [InlineData("CRCGI_v3_PixelShader.fx", null, "CRCGI_v3.fx")]
    [InlineData("CRCGI_v4.fx", null, "CRCGI_v4.fx")]
    public void SharedEffectName_IsTheReadmesName(string pixel, string? compute, string expected)
        => Assert.Equal(expected, CrcgiService.SharedEffectName(pixel, compute));

    [Theory]
    [InlineData("CRCGI_Compute.fx")]
    [InlineData("CRCGI_Pixel.fx")]
    public void V5Preset_BothBuildsUseTheReleasedSettingsAndResetOnlyEditedKeys(string effect)
    {
        var settings = DetailPanelBuilder.CrcgiSettingsFor(effect).ToDictionary(s => s.Key);
        Assert.All(settings.Values, s =>
        {
            Assert.Equal(s.Values.Length, s.Displays.Length);
            Assert.Contains(s.Default, s.Values);
        });
        Assert.Equal("1.000000", settings["Intensity"].Default);
        Assert.Equal("16.000000", settings["TemporalFrames"].Default);
        Assert.Equal("6", settings["CRCGI_CASCADES"].Default);
        Assert.Equal("100", settings["CRCGI_PROBE_DENSITY"].Default);
        Assert.Equal(new[] { "4", "5", "6", "7", "8" }, settings["CRCGI_CASCADES"].Values);
        Assert.Equal(new[] { "100", "125", "150", "200" }, settings["CRCGI_PROBE_DENSITY"].Values);
        Assert.Equal(new[] { "1", "2", "4" }, settings["CRCGI_RESOLUTION_DIVISOR"].Values);

        var text = Preset + $"[{effect}]\r\nFieldOfView=76.000000\r\nPreprocessorDefinitions=CRCGI_EXPERT_MODE=1\r\n";
        text = CrcgiPreset.SetValue(text, effect, "Intensity", "2.000000");
        text = CrcgiPreset.SetDefine(text, effect, "CRCGI_CASCADES", "8");
        text = CrcgiPreset.SetDefine(text, effect, "CRCGI_PROBE_DENSITY", "150");
        Assert.Equal("150", CrcgiPreset.GetDefine(text, effect, "CRCGI_PROBE_DENSITY"));
        text = CrcgiPreset.Reset(text, effect, settings.Values.Where(s => !s.IsDefine).Select(s => s.Key),
            settings.Values.Where(s => s.IsDefine).Select(s => s.Key));
        Assert.Null(CrcgiPreset.GetValue(text, effect, "Intensity"));
        Assert.Equal("76.000000", CrcgiPreset.GetValue(text, effect, "FieldOfView"));
        Assert.Equal("CRCGI_EXPERT_MODE=1", CrcgiPreset.GetValue(text, effect, "PreprocessorDefinitions"));
        Assert.StartsWith(Preset, text);
    }

    [Fact]
    public void V4Preset_RetainsPreviousControlsAndDefaultsAfterV5IsAvailable()
    {
        var settings = DetailPanelBuilder.CrcgiSettingsFor("CRCGI_v4_0_PixelShader.fx").ToDictionary(s => s.Key);
        Assert.Equal("1.200000", settings["Intensity"].Default);
        Assert.Equal("12.000000", settings["TemporalFrames"].Default);
        Assert.Equal("5", settings["CRCGI_CASCADES"].Default);
        Assert.Equal(new[] { "4", "5", "6" }, settings["CRCGI_CASCADES"].Values);
        Assert.DoesNotContain("CRCGI_PROBE_DENSITY", settings.Keys);
    }

    [Theory]
    [InlineData("CRCGI_Addon.addon32", "CRCGI_Compute.fx")]
    [InlineData("CRCGI_Pixel_Addon.addon64", "CRCGI_Pixel.fx")]
    [InlineData("CRCGI_v4_0_Pixel.addon32", "CRCGI_v4_0_PixelShader.fx")]
    public void EffectSection_ManualBuildUsesOwnNameAndAnExplicitMarkerWins(string addon, string effect)
    {
        var dir = Directory.CreateTempSubdirectory("rhi-crcgi-");
        try
        {
            File.WriteAllText(Path.Combine(dir.FullName, addon), "x");
            Assert.Equal(effect, CrcgiService.EffectSection(dir.FullName));
            File.WriteAllText(Path.Combine(dir.FullName, CrcgiService.MarkerName), "effect=CRCGI_v3.fx\r\n");
            Assert.Equal("CRCGI_v3.fx", CrcgiService.EffectSection(dir.FullName));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void ShaderFiles_OnlyWhereRhiInstalledIt()
    {
        var dir = Path.Combine(Path.GetTempPath(), "rhi-crcgi-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            Assert.Empty(CrcgiService.ShaderFilesFor(dir));
            Assert.False(CrcgiService.IsInstalledIn(dir));

            // A manual install is recognised by its add-on (v2's Injector here)
            File.WriteAllText(Path.Combine(dir, CrcgiService.LegacyAddon64), "x");
            Assert.True(CrcgiService.IsInstalledIn(dir));
            Assert.Empty(CrcgiService.ShaderFilesFor(dir));

            // An RHI install from before v3: the record, the add-on and the marker naming the effect (no build)
            RhiInstallManifest.SetComponent(dir, CrcgiService.Component, new[] { CrcgiService.LegacyAddon64, CrcgiService.MarkerName });
            File.WriteAllText(Path.Combine(dir, CrcgiService.MarkerName), "version=2\r\neffect=CRCGI_v2.fx\r\ntechnique=CRCGI_v2@CRCGI_v2.fx\r\n");
            Assert.True(CrcgiService.IsInstalledIn(dir));
            Assert.Equal("2", CrcgiService.InstalledVersion(dir));
            Assert.Null(CrcgiService.InstalledBuild(dir));
            Assert.Equal(CrcgiService.ChoiceAuto, CrcgiService.InstalledChoice(dir));
            // Its effect is kept (the source isn't staged, so the sync keeps the game's copy) until it's updated
            var file = Assert.Single(CrcgiService.ShaderFilesFor(dir));
            Assert.Equal(@"Shaders\CRCGI_v2.fx", file.Rel);
            Assert.False(File.Exists(file.Source));
        }
        finally { Directory.Delete(dir, true); }
    }
}
