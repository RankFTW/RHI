using System.IO.Compression;
using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>Unity Upscaler Bridge: download, install, updates and OptiScaler version changes.</summary>
public sealed class UnityBridgeTests : IDisposable
{
    private sealed class NoLog : ICrashReporter
    {
        public void Log(string message) { }
        public void WriteCrashReport(string source, Exception? ex, bool isTerminating = false, string? note = null) { }
        public bool VerboseLogging { get; set; }
    }

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rhi-ub-" + Guid.NewGuid().ToString("N"));
    private readonly string _keptBefore = UnityBridgeService.KeptRoot;
    private readonly string _game;
    private readonly UnityBridgeService _svc;

    public UnityBridgeTests()
    {
        _game = Path.Combine(_root, "game");
        Directory.CreateDirectory(_game);
        UnityBridgeService.KeptRoot = Path.Combine(_root, "kept");
        _svc = new UnityBridgeService(new HttpClient(), new NoLog(), null!) { StagingDir = Path.Combine(_root, "staging") };
    }

    public void Dispose()
    {
        UnityBridgeService.KeptRoot = _keptBefore;
        Directory.Delete(_root, recursive: true);
    }

    private static byte[] Asi(byte fill) { var b = Enumerable.Repeat(fill, 200).ToArray(); b[0] = (byte)'M'; b[1] = (byte)'Z'; return b; }

    private static byte[] Zip(params (string Name, byte[] Data)[] files)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, data) in files)
            {
                using var s = zip.CreateEntry(name).Open();
                s.Write(data);
            }
        return ms.ToArray();
    }

    private void Stage(byte fill = 1, string version = "0.5.1") => Assert.True(_svc.StageFromZip(
        Zip((UnityBridgeService.AsiName, Asi(fill)), (UnityBridgeService.IniName, "ForceTaa=auto"u8.ToArray()), ("LICENSE", "GPL"u8.ToArray())), version));

    private string Plugins(bool os10) => os10 ? Path.Combine(_game, "OptiScaler", "plugins") : Path.Combine(_game, "plugins");

    [Fact]
    public void PickAsset_TakesThePluginZip()
    {
        var release = new GitHubRelease("v0.5.1", null, null, false, false, null, null, new[]
        {
            new GitHubAsset("source.zip", "u1"), new GitHubAsset("UnityUpscalerBridge-0.5.1.map", "u2"),
            new GitHubAsset("UnityUpscalerBridge-0.5.1-1f815d0.zip", "u3"),
        });
        Assert.Equal("u3", UnityBridgeService.PickAsset(release)?.Url);
        Assert.Equal("0.5.1", UnityBridgeService.VersionFromTag(release.Tag));
    }

    [Fact]
    public void StageFromZip_KeepsTheStagedCopyWhenTheDownloadIsBad()
    {
        Stage();
        Assert.False(_svc.StageFromZip("not a zip"u8.ToArray(), "9.9"));
        Assert.False(_svc.StageFromZip(Zip((UnityBridgeService.AsiName, Asi(2))), "9.9"));                                    // no ini
        Assert.False(_svc.StageFromZip(Zip((UnityBridgeService.AsiName, new byte[200]), (UnityBridgeService.IniName, new byte[5])), "9.9")); // not a DLL
        Assert.Equal("0.5.1", _svc.StagedVersion);
        Assert.Equal(Asi(1), File.ReadAllBytes(_svc.StagedAsiPath));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Install_Update_Uninstall_KeepsSettingsAndOtherPlugins(bool os10)
    {
        if (os10) Directory.CreateDirectory(Path.Combine(_game, "OptiScaler"));
        Stage();
        Assert.True(_svc.Install(_game));
        Assert.True(UnityBridgeService.IsInstalledIn(_game));
        Assert.True(File.Exists(Path.Combine(Plugins(os10), UnityBridgeService.AsiName)));
        Assert.False(_svc.NeedsUpdate(_game));

        var ini = UnityBridgeService.IniPathOf(_game);
        File.WriteAllText(ini, "ForceTaa=true");
        Stage(fill: 2, version: "0.6.0");
        Assert.True(_svc.NeedsUpdate(_game));
        Assert.True(_svc.Install(_game));
        Assert.False(_svc.NeedsUpdate(_game));
        Assert.Equal("ForceTaa=true", File.ReadAllText(ini));

        var other = Path.Combine(Plugins(os10), "OptiPatcher.asi");
        File.WriteAllText(other, "x");
        File.WriteAllText(UnityBridgeService.LogPathOf(_game), "log");
        Assert.True(UnityBridgeService.Uninstall(_game));
        Assert.Equal(new[] { other }, Directory.GetFiles(Plugins(os10)));
    }

    [Fact]
    public void OptiScalerVersionChange_MovesThePluginAndItsSettings()
    {
        Stage();
        Assert.True(_svc.Install(_game)); // OptiScaler 0.9: <game>\plugins
        File.WriteAllText(UnityBridgeService.IniPathOf(_game), "ForceTaa=true");

        UnityBridgeService.TakeOut(_game);
        Assert.False(Directory.Exists(Plugins(false)));

        Directory.CreateDirectory(Path.Combine(_game, "OptiScaler")); // OptiScaler 10
        UnityBridgeService.PutBack(_game);
        Assert.True(File.Exists(Path.Combine(Plugins(true), UnityBridgeService.AsiName)));
        Assert.Equal("ForceTaa=true", File.ReadAllText(UnityBridgeService.IniPathOf(_game)));

        Assert.True(UnityBridgeService.Uninstall(_game));
        UnityBridgeService.PutBack(_game); // already used: must not come back
        Assert.False(UnityBridgeService.IsInstalledIn(_game));
    }

    [Fact]
    public void RemovingOptiScaler_DropsWhatWasSetAside()
    {
        Stage();
        _svc.Install(_game);
        UnityBridgeService.TakeOut(_game);
        UnityBridgeService.ForgetKept(_game);
        UnityBridgeService.PutBack(_game);
        Assert.False(UnityBridgeService.IsInstalledIn(_game));
    }

    [Theory]
    [InlineData("0.5.2", "0.5.1", true)]
    [InlineData("0.5.1", "0.5.1", false)]
    [InlineData("0.5.1", "0.10.0", false)]
    [InlineData(null, "0.5.1", false)]
    public void IsNewer_KeepsANewerTestBuild(string? installed, string staged, bool newer) =>
        Assert.Equal(newer, UnityBridgeService.IsNewer(installed, staged));

    [Fact]
    public void ControlTarget_AndTuneOrder()
    {
        Assert.Equal(TuneExtraIds.UnityBridge, ControlTargets.Find("unity-upscaler-bridge")?.AppId);
        Assert.Equal("unity-upscaler-bridge", ControlTargets.NameOf(TuneExtraIds.UnityBridge));
        Assert.Equal(TuneExtraIds.All.Order(), TuneComponentIds.ExtraOrder.Order());
    }
}
