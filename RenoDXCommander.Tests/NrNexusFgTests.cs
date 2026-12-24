using RenoDXCommander.Services;
using Xunit;
using static RenoDXCommander.Services.NrNexusFg;

namespace RenoDXCommander.Tests;

/// <summary>NR Nexus's frame generation settings: routes, the 1.x upgrade, Tensor Core's marker, and the ini edits.</summary>
public class NrNexusFgTests : IDisposable
{
    private readonly string _dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "rhi-nrnexus-" + Guid.NewGuid().ToString("N"))).FullName;
    public void Dispose() => Directory.Delete(_dir, true);

    private static Dictionary<string, string> Vals(params (string Key, string Value)[] vals)
        => vals.ToDictionary(v => v.Key, v => v.Value, StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void EveryOfferedRoute_ReadsBackTheSame()
    {
        foreach (var algorithm in Enum.GetValues<Algorithm>())
            foreach (var output in OutputsFor(algorithm))
                Assert.Equal((algorithm, output), ReadRoute(NrNexusFg.Overlay(Vals(), RouteChanges(algorithm, output))));
    }

    [Fact]
    public void EmptyFile_IsXessFgWithStreamline() => Assert.Equal((Algorithm.XessFg, Output.Streamline), ReadRoute(Vals()));

    [Fact]
    public void OutputTheAlgorithmLacks_BecomesItsFirst()
        => Assert.Equal((Algorithm.DlssG, Output.Streamline), ReadRoute(NrNexusFg.Overlay(Vals(), RouteChanges(Algorithm.DlssG, Output.Nexus))));

    [Theory]
    [InlineData("2.0.0", true)]
    [InlineData("2.1", true)]
    [InlineData("1.9.1", false)]
    [InlineData(null, true)] // a manual install
    public void IsV2_FollowsTheVersion(string? version, bool expected) => Assert.Equal(expected, IsV2(version));

    [Theory]
    [InlineData("1.8.0", false)]
    [InlineData("1.9.1", true)]
    [InlineData("2.0.0", true)]
    [InlineData(null, false)]
    public void HasEffect_FromOnePointNine(string? version, bool expected) => Assert.Equal(expected, NrNexusService.HasEffect(version));

    [Fact]
    public void TensorCoreOff_ComesWithTheMarker_AndThenReadsAsOff()
    {
        var before = Vals((TensorCore, "0"));
        Assert.True(TensorCoreOn(before, v2: true)); // 2.0 turns it on at its first launch
        foreach (var v2 in new[] { true, false })
        {
            var all = Complete(before, new Dictionary<string, string?> { [TensorCore] = "0" }, v2);
            Assert.Equal("1", all[TensorCoreVersion]);
            Assert.False(TensorCoreOn(NrNexusFg.Overlay(before, all), v2: true));
        }
        Assert.False(TensorCoreOn(Vals(), v2: false));
    }

    [Fact]
    public void LegacyStreamlinePacing_IsUpgradedWithTheFirstChange()
    {
        var old = Vals((Backend, "1"), (XefgStreamline, "1"), (XefgFrames, "3"), (SlMultiplier, "2"));
        var after = NrNexusFg.Overlay(old, Complete(old, new Dictionary<string, string?> { [VfgQuality] = "2" }, v2: true));
        Assert.Equal((Algorithm.XessFg, Output.Streamline), ReadRoute(after));
        Assert.Equal("4", after[SlMultiplier]);
        Assert.False(after.ContainsKey(XefgStreamline));
        Assert.Empty(LegacyUpgrade(after));

        // The user's own choice wins over the upgraded value, and 1.x keeps its setting
        Assert.Equal("6", Complete(old, new Dictionary<string, string?> { [SlMultiplier] = "6" }, v2: true)[SlMultiplier]);
        Assert.Equal(new[] { VfgQuality }, Complete(old, new Dictionary<string, string?> { [VfgQuality] = "2" }, v2: false).Keys);
    }

    [Fact]
    public void OnePointX_DoesNotOfferDynamic()
    {
        Assert.DoesNotContain(SlDynamic, KnownKeys(v2: false));
        Assert.Contains(SlDynamic, KnownKeys(v2: true));
        Assert.DoesNotContain(XefgStreamline, KnownKeys(v2: true));
    }

    [Fact]
    public void WriteIniValues_ChangesOnlyItsSection()
    {
        var ini = Path.Combine(_dir, "reshade.ini");
        File.WriteAllText(ini, "[GENERAL]\r\nNRDLSSMFGModel=9\r\n\r\n[RenoDX.DLSS5]\r\nNRDLSSMFGModel=0\r\nGone=1\r\n\r\n[OVERLAY]\r\nA=1\r\n");
        Assert.True(NrNexusService.WriteIniValues(_dir, new Dictionary<string, string?> { [Model] = "2", ["Gone"] = null, [Backend] = "3", ["Absent"] = null }));
        Assert.Equal("[GENERAL]\r\nNRDLSSMFGModel=9\r\n\r\n[RenoDX.DLSS5]\r\nNRDLSSMFGModel=2\r\nNRIndependentFGBackend=3\r\n\r\n[OVERLAY]\r\nA=1\r\n", File.ReadAllText(ini));
    }

    [Fact]
    public void WriteIniValues_CreatesTheFile()
    {
        Assert.True(NrNexusService.WriteIniValues(_dir, new Dictionary<string, string?> { [Enabled] = "1" }));
        Assert.Equal("1", NrNexusService.ReadIniSection(_dir)[Enabled]);
    }

    private string Source(string version, params string[] companionFiles)
    {
        var dir = Path.Combine(_dir, "source-" + version);
        Directory.CreateDirectory(Path.Combine(dir, "NR-Nexus", "sub"));
        File.WriteAllText(Path.Combine(dir, "version.txt"), version);
        File.WriteAllText(Path.Combine(dir, "renodx-dlss5.addon64"), version);
        foreach (var f in companionFiles) File.WriteAllText(Path.Combine(dir, "NR-Nexus", f), version);
        return dir;
    }

    [Fact]
    public void Install_OfAnOlderVersion_RemovesOnlyWhatItNoLongerHas()
    {
        var game = Directory.CreateDirectory(Path.Combine(_dir, "game")).FullName;
        var svc = new NrNexusService(new HttpClient(), new NullReporter(), null!);
        var shared = Path.Combine("sub", "shared.dll");
        svc.Install(game, null, Source("2.0.0", shared, "nvngx_vsr.dll"), pinned: "2.0.0");
        svc.Install(game, null, Source("2.0.0", shared, "nvngx_vsr.dll"), pinned: "2.0.0"); // a reinstall keeps everything
        var companion = Path.Combine(game, "NR-Nexus");
        File.WriteAllText(Path.Combine(companion, "mine.txt"), "x");
        Assert.True(File.Exists(Path.Combine(companion, "nvngx_vsr.dll")));

        svc.Install(game, null, Source("1.8.0", shared), pinned: "1.8.0");
        Assert.False(File.Exists(Path.Combine(companion, "nvngx_vsr.dll")));
        Assert.Equal("1.8.0", File.ReadAllText(Path.Combine(companion, shared)));
        Assert.True(File.Exists(Path.Combine(game, "renodx-dlss5.addon64")));
        Assert.True(File.Exists(Path.Combine(companion, "mine.txt")));
        Assert.Equal("1.8.0", NrNexusService.ReadMarker(game).Installed);
    }

    [Fact]
    public void ShaderFiles_ForRhiInstallsFromOnePointNine_AndNotBesideTheUsersOwnShaders()
    {
        var game = Directory.CreateDirectory(Path.Combine(_dir, "game")).FullName;
        var svc = new NrNexusService(new HttpClient(), new NullReporter(), null!);
        Assert.Empty(NrNexusService.ShaderFilesFor(game));
        svc.Install(game, null, Source("1.8.0", "nvngx_dlssnr.dll"), pinned: "1.8.0");
        Assert.Empty(NrNexusService.ShaderFilesFor(game));

        svc.Install(game, null, Source("2.0.0", "nvngx_dlssnr.dll"), pinned: "2.0.0");
        var file = Assert.Single(NrNexusService.ShaderFilesFor(game));
        Assert.Equal(Path.Combine("Shaders", "NR Nexus.fx"), file.Rel);
        Assert.EndsWith(Path.Combine("2.0.0", "reshade-shaders", "Shaders", "NR Nexus.fx"), file.Source);

        var shaders = Directory.CreateDirectory(Path.Combine(game, "reshade-shaders")).FullName;
        Assert.Empty(NrNexusService.ShaderFilesFor(game));
        File.WriteAllText(Path.Combine(shaders, ShaderPackService.ManagedMarkerFileName), "");
        Assert.Single(NrNexusService.ShaderFilesFor(game));
    }

    private sealed class NullReporter : ICrashReporter
    {
        public void Log(string message) { }
        public bool VerboseLogging { get; set; }
        public void WriteCrashReport(string source, Exception? ex, bool isTerminating = false, string? note = null) { }
    }
}
