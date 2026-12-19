using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>Reflex2Warp install helpers: release files, where Latewarp goes, the ReShade version it needs, manifest overrides.</summary>
public class Reflex2WarpTests
{
    [Theory]
    [InlineData("reflex2warp.addon64", Reflex2WarpService.Addon64)]
    [InlineData("reflex2warp_input.exe", Reflex2WarpService.HelperExe)]
    [InlineData("LICENSE", Reflex2WarpService.LicenseName)]
    [InlineData("reflex2warp-v0.7.4/THIRD_PARTY_NOTICES.md", Reflex2WarpService.NoticesName)]
    [InlineData("README.md", null)]
    [InlineData("README.zh-CN.md", null)]
    [InlineData("a/b/reflex2warp.addon64", null)]
    [InlineData("LICENSE/", null)]
    public void StagedName(string entry, string? expected) => Assert.Equal(expected, Reflex2WarpService.StagedNameFor(entry));

    [Theory]
    [InlineData("6.9.0", true)]
    [InlineData("6.8", true)]
    [InlineData("6.8.0.2100", true)]
    [InlineData("6.7.3", false)]
    [InlineData("6.3.3 (No Addons)", false)]
    [InlineData("v5.9.2", false)]
    [InlineData("Nightly", true)] // unknown: not blocked
    [InlineData("", true)]
    [InlineData(null, true)]
    public void ReShadeVersion(string? version, bool ok) => Assert.Equal(ok, Reflex2WarpService.ReShadeNewEnough(version));

    [Fact]
    public void DlssFolders_DlssThenRayReconstruction_PlusTheInstallFoldersOwnCopy()
    {
        var root = Path.Combine(Path.GetTempPath(), "rhi-r2w-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var bin = Path.Combine(root, "Game", "Binaries", "Win64");
            Directory.CreateDirectory(bin);
            const string plugin = @"X:\Game\Engine\Plugins\DLSS\Win64";
            var sr = Path.Combine(plugin, "nvngx_dlss.dll");
            var rr = @"X:\Game\RR\nvngx_dlssd.dll";

            Assert.Equal(new[] { plugin }, Reflex2WarpService.DlssFolders(bin, sr, rr));
            Assert.Equal(new[] { @"X:\Game\RR" }, Reflex2WarpService.DlssFolders(bin, null, rr));
            Assert.Empty(Reflex2WarpService.DlssFolders(bin, null, null));

            File.WriteAllText(Path.Combine(bin, "nvngx_dlss.dll"), "");
            Assert.Equal(new[] { plugin, bin }, Reflex2WarpService.DlssFolders(bin, sr, rr));
            Assert.Equal(new[] { bin }, Reflex2WarpService.DlssFolders(bin + "\\", Path.Combine(bin, "nvngx_dlss.dll"), null)); // once
        }
        finally { try { Directory.Delete(root, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public void HasLatewarp_OnlyTheExpectedBuild()
    {
        var dir = Path.Combine(Path.GetTempPath(), "rhi-r2w-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            var dll = Path.Combine(dir, Reflex2WarpService.LatewarpDll);
            Assert.False(Reflex2WarpService.HasLatewarp(new[] { dir }));
            File.WriteAllText(dll, "another build");
            Assert.False(Reflex2WarpService.HasLatewarp(new[] { dir }));
            Reflex2WarpService.ApplyManifestUrls(new Dictionary<string, string>
            {
                ["reflex2Latewarp"] = "https://example.com/lw.dll",
                ["reflex2LatewarpSha256"] = FrameWarpService.Sha256Of(dll).ToLowerInvariant(),
            });
            Assert.True(Reflex2WarpService.HasLatewarp(new[] { dir }));
            Assert.False(Reflex2WarpService.HasLatewarp(Array.Empty<string>()));
        }
        finally
        {
            Reflex2WarpService.ApplyManifestUrls(null);
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public void ManifestOverride_NeedsHttpsAndAFullHash_AndLeavesFrameWarpAlone()
    {
        try
        {
            Reflex2WarpService.ApplyManifestUrls(new Dictionary<string, string> { ["reflex2Latewarp"] = "http://example.com/lw.dll", ["reflex2LatewarpSha256"] = new string('a', 64) });
            Assert.Equal(Reflex2WarpService.DefaultLatewarpUrl, Reflex2WarpService.LatewarpUrl);
            Reflex2WarpService.ApplyManifestUrls(new Dictionary<string, string> { ["reflex2Latewarp"] = "https://example.com/lw.dll" });
            Assert.Equal(Reflex2WarpService.DefaultLatewarpSha256, Reflex2WarpService.LatewarpSha256);
            // FrameWarp's build has no matrix buffer input: the two must never be the same file
            Assert.NotEqual(FrameWarpService.DefaultLatewarpSha256, Reflex2WarpService.DefaultLatewarpSha256);
        }
        finally { Reflex2WarpService.ApplyManifestUrls(null); }
    }
}
