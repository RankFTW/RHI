using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>HDR Bridge: release picking, the section-less hdrbridge.cfg, and the LoadFromDllMain entry.</summary>
public class HdrBridgeTests
{
    private static GitHubRelease Release(string tag, params string[] assets) =>
        new(tag, null, null, false, false, null, null, assets.Select(a => new GitHubAsset(a, "https://example/" + tag + "/" + a)).ToList());

    [Theory]
    [InlineData("hdrbridge-v0.4", "0.4")]
    [InlineData("HDRBridge-v1.10.2", "1.10.2")]
    [InlineData("dlss-enabler-v1", null)]
    [InlineData("hdrbridge-v", null)]
    public void VersionFromTag_OnlyHdrBridgeTags(string tag, string? version) =>
        Assert.Equal(version, HdrBridgeService.VersionFromTag(tag));

    [Fact]
    public void PickLatest_HighestVersionNotListOrder()
    {
        var pick = HdrBridgeService.PickLatest(new[]
        {
            Release("hdrbridge-v0.9", "hdrbridge.addon64", "LICENSE.txt"),
            Release("DLSS-Enabler-9.9.9", "version.dll"),
            Release("hdrbridge-v0.10", "hdrbridge.addon64"),
            Release("hdrbridge-v0.4", "hdrbridge.addon64"),
        });
        Assert.NotNull(pick);
        Assert.Equal("0.10", pick!.Value.Version);
        Assert.EndsWith("/hdrbridge-v0.10/hdrbridge.addon64", pick.Value.Url);
    }

    [Fact]
    public void PickLatest_SkipsReleasesWithoutTheAddonAndDrafts()
    {
        var draft = Release("hdrbridge-v2.0", "hdrbridge.addon64") with { Draft = true };
        var pick = HdrBridgeService.PickLatest(new[] { draft, Release("hdrbridge-v1.0", "LICENSE.txt"), Release("hdrbridge-v0.4", "hdrbridge.addon64") });
        Assert.Equal("0.4", pick!.Value.Version);
        Assert.Null(HdrBridgeService.PickLatest(new[] { Release("other-v1") }));
    }

    [Fact]
    public void Cfg_ReadsValuesAndIgnoresComments()
    {
        var lines = new[] { "# HDR Bridge", "Enabled=0", "  Preset = Vivid  ", "#Preset=Soft" };
        Assert.Equal("0", HdrBridgeService.ReadCfgValue(lines, "enabled"));
        Assert.Equal("Vivid", HdrBridgeService.ReadCfgValue(lines, "Preset"));
        Assert.Null(HdrBridgeService.ReadCfgValue(lines, "Missing"));
    }

    [Fact]
    public void Cfg_EditsOneLineKeepsCommentsAndAppends()
    {
        var lines = new List<string> { "# comment", "Enabled=1", "Preset=Standard", "Other=5" };
        var changed = HdrBridgeService.WithCfgValue(lines, "Enabled", "0");
        Assert.Equal(new[] { "# comment", "Enabled=0", "Preset=Standard", "Other=5" }, changed);
        var appended = HdrBridgeService.WithCfgValue(lines, "Gain", "2");
        Assert.Equal(new[] { "# comment", "Enabled=1", "Preset=Standard", "Other=5", "Gain=2" }, appended);
    }

    [Fact]
    public void Cfg_FileCreatedWhenMissingAndOtherLinesKept()
    {
        var dir = Path.Combine(Path.GetTempPath(), "rhi-hdrbridge-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var cfg = Path.Combine(dir, "hdrbridge.cfg");
            Assert.Null(HdrBridgeService.GetCfg(cfg, "Enabled"));
            HdrBridgeService.SetCfg(cfg, "Enabled", "0");
            Assert.Equal("0", HdrBridgeService.GetCfg(cfg, "Enabled"));
            File.WriteAllLines(cfg, new[] { "# keep me", "Enabled=0", "Preset=Soft" });
            HdrBridgeService.SetCfg(cfg, "Preset", "Vivid");
            Assert.Equal(new[] { "# keep me", "Enabled=0", "Preset=Vivid" }, File.ReadAllLines(cfg));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void EarlyLoad_AddAndRemoveKeepOtherEntries()
    {
        var dir = Path.Combine(Path.GetTempPath(), "rhi-hdrbridge-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var ini = Path.Combine(dir, "reshade.ini");
            File.WriteAllLines(ini, new[] { "[ADDON]", "DisabledAddons=Generic Depth", "LoadFromDllMain=renodx-dlssfix.addon64", "", "[GENERAL]", "Foo=1" });
            HdrBridgeService.AddEarlyLoad(dir);
            Assert.Equal("renodx-dlssfix.addon64,hdrbridge.addon64", Dlssg20_30Service.ReadIniValue(ini, "ADDON", "LoadFromDllMain"));
            HdrBridgeService.AddEarlyLoad(dir); // no duplicate
            Assert.Equal("renodx-dlssfix.addon64,hdrbridge.addon64", Dlssg20_30Service.ReadIniValue(ini, "ADDON", "LoadFromDllMain"));
            HdrBridgeService.RemoveEarlyLoad(dir);
            Assert.Equal("renodx-dlssfix.addon64", Dlssg20_30Service.ReadIniValue(ini, "ADDON", "LoadFromDllMain"));
            File.WriteAllLines(ini, new[] { "[ADDON]", "LoadFromDllMain=hdrbridge.addon64", "DisabledAddons=x", "[GENERAL]", "Foo=1" });
            HdrBridgeService.RemoveEarlyLoad(dir);
            Assert.Equal(new[] { "[ADDON]", "DisabledAddons=x", "[GENERAL]", "Foo=1" }, File.ReadAllLines(ini));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void EarlyLoad_CreatesIniWhenMissing()
    {
        var dir = Path.Combine(Path.GetTempPath(), "rhi-hdrbridge-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            HdrBridgeService.AddEarlyLoad(dir);
            Assert.Equal("hdrbridge.addon64", Dlssg20_30Service.ReadIniValue(Path.Combine(dir, "reshade.ini"), "ADDON", "LoadFromDllMain"));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Target_ResolvesAndDoesNotCollide()
    {
        Assert.Equal("HdrBridge", ControlTargets.Find("hdr-bridge")?.AppId);
        Assert.Equal("HdrBridge", ControlTargets.Find("HdrBridge")?.AppId);
        Assert.Equal("BfiPresenter", ControlTargets.Find("bfi-presenter")?.AppId);
    }
}
