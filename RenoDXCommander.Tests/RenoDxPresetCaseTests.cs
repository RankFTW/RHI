using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>
/// [renodx-preset*] keys that differ only in case ("ToneMapPeakNits" for UE, "toneMapPeakNits" for Unity) must survive
/// RHI's ini rewrites (user report 30 Nov 2026: installing a Unity RenoDX mod dropped the lower-case lines from a
/// reshade.ini template that had both).
/// </summary>
public class RenoDxPresetCaseTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"rhi_presetcase_{Guid.NewGuid():N}");

    private const string Ini =
        "[GENERAL]\nCurrentPreset=0\n\n" +
        "[renodx-preset1]\nOverrideBlackClip=1\nToneMapGameNits=172\ntoneMapGameNits=172\n" +
        "ToneMapPeakNits=800\ntoneMapPeakNits=800\nToneMapType=1\n";

    public RenoDxPresetCaseTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, recursive: true); } catch (IOException) { } }

    private static string[] Lines(string s) => s.Replace("\r\n", "\n").Split('\n');

    [Fact]
    public void ParseWrite_KeepsBothSpellings_InPresetSections()
    {
        var path = Path.Combine(_dir, "reshade.ini");
        File.WriteAllText(path, Ini);
        AuxInstallService.WriteIni(path, AuxInstallService.ParseIni(File.ReadAllLines(path)));
        var lines = File.ReadAllLines(path);
        Assert.Contains("ToneMapGameNits=172", lines);
        Assert.Contains("toneMapGameNits=172", lines);
        Assert.Contains("ToneMapPeakNits=800", lines);
        Assert.Contains("toneMapPeakNits=800", lines);
    }

    [Fact]
    public void OtherSections_StayCaseInsensitive()
    {
        var ini = AuxInstallService.ParseIni(Lines("[GENERAL]\nCurrentPreset=0\ncurrentpreset=2\n"));
        var general = ini["general"];
        Assert.Single(general);
        Assert.Equal("2", general["CurrentPreset"]);
    }

    [Fact]
    public void UnityPlaceholders_KeepBothSpellings()
    {
        File.WriteAllText(Path.Combine(_dir, "reshade.ini"), Ini);
        AuxInstallService.ApplyRenodxKeyPlaceholders(_dir, "Unity");
        var lines = File.ReadAllLines(Path.Combine(_dir, "reshade.ini"));
        Assert.Contains("toneMapGameNits=172", lines);
        Assert.Contains("toneMapPeakNits=800", lines);
        Assert.Contains("ToneMapPeakNits=800", lines);
        Assert.Contains("[renodx]", lines);
    }

    [Fact]
    public void Copy_KeepsCaseSensitivity()
    {
        var ini = AuxInstallService.ParseIni(Lines(Ini));
        var copy = new AuxInstallService.OrderedDict(ini["renodx-preset1"]);
        Assert.True(copy.ContainsKey("toneMapPeakNits"));
        Assert.True(copy.ContainsKey("ToneMapPeakNits"));
        Assert.False(copy.ContainsKey("TONEMAPPEAKNITS"));
    }
}
