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

    [Theory]
    [InlineData("1.9.1", false, false, 1, 4)]
    [InlineData("2.0.0", false, false, 1, 4)]
    [InlineData("2.2.0", false, true, 1, 4)]
    [InlineData("2.3.0", false, true, 1, 4)]
    [InlineData("3.0.0", true, true, 2, 5)]
    [InlineData("4.0.0", false, false, 1, 4)]
    public void InstalledVersion_SelectsActualChoices(string version, bool v3, bool frayxel, int fullscreen, int input)
    {
        Assert.Equal(v3, IsV3(version));
        Assert.Equal(frayxel, HasFrayxel(version));
        Assert.Equal(fullscreen, FullscreenMaximum(version));
        Assert.Equal(input, InputMaximum(version));
        Assert.Equal(v3, KnownKeys(version).Contains(SceneFeed));
        Assert.Equal(frayxel, KnownKeys(version).Contains(FrayxelQuality));
        Assert.Equal(!v3 && KnownVersion(version), KnownKeys(version).Contains(OpticalFlow));
    }

    [Fact]
    public void NativeV3ProductRecord_DrivesCogAndCliKeys()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "NR-Nexus"));
        File.WriteAllText(Path.Combine(_dir, NrNexusService.Addon64), "fixture");
        File.WriteAllText(Path.Combine(_dir, "NR-Nexus", "VERSION.txt"),
            "Version: 3.0.0\nTag: v3.0.0\nSource: fixture\n");
        Assert.Equal("3.0.0", NrNexusService.InstalledConfigVersion(_dir));
        Assert.Contains(SceneFeed, MainWindow.NexusConfigKeys(_dir));
        Assert.Contains(Fullscreen, MainWindow.NexusConfigKeys(_dir));
        Assert.True(NrNexusService.WriteIniValues(_dir, Complete(Vals(), new Dictionary<string, string?> {
            [Fullscreen] = "2", [Input] = "5", [Model] = "3", [SceneFeed] = "1" }, NrNexusService.InstalledConfigVersion(_dir))));
        Assert.Equal("2", NrNexusService.ReadIniSection(_dir)[Fullscreen]);
        Assert.Equal("5", NrNexusService.ReadIniSection(_dir)[Input]);
        Assert.Equal((Algorithm.Frayxel, Output.Streamline), ReadRoute(NrNexusService.ReadIniSection(_dir), "3.0.0")!.Value);
    }

    [Fact]
    public void V3AutoAndLegacyEnabled_PreserveExplicitAndUnknownValues()
    {
        var vals = Vals((Fullscreen, "2"), (Input, "5"), (Enabled, "2"), (SceneFeed, "0"),
            (OpticalFlow, "1"), (Backend, "3"), (Model, "3"), (FrayxelHud, "1"));
        Assert.Equal(2, Selection(vals, Fullscreen, 0, FullscreenMaximum("3.0.0"), 2));
        Assert.Equal(5, Selection(vals, Input, 0, InputMaximum("3.0.0"), 5));
        Assert.Equal(1, EnabledSelection(vals, "3.0.0"));
        Assert.Equal(2, EnabledSelection(vals, "2.3.0"));
        Assert.Equal(2, Selection(Vals(), Fullscreen, 0, 2, 2));
        Assert.Equal(-1, Selection(Vals((Fullscreen, "")), Fullscreen, 0, 2, 2));
        Assert.Equal(-1, Selection(Vals((Input, "9")), Input, 0, 5, 5));
        Assert.Equal(new[] { SceneFeed }, Complete(vals, new Dictionary<string, string?> { [SceneFeed] = "1" }, "3.0.0").Keys);
        Assert.Equal("2", vals[Enabled]);
        Assert.Null(ReadRoute(Vals((Backend, "3"), (Model, "7")), "3.0.0"));
        Assert.Null(ReadRoute(vals, "4.0.0"));
        Assert.Equal(new[] { SceneFeed }, Complete(vals, new Dictionary<string, string?> { [SceneFeed] = "1" }, "4.0.0").Keys);
    }

    [Fact]
    public void V3Dynamic_DistinguishesImplicitAutoAndHistoricalFixedRate()
    {
        Assert.True(StreamlineDynamic(Vals(), "3.0.0"));
        Assert.False(StreamlineDynamic(Vals((SlMultiplier, "4")), "3.0.0"));
        Assert.False(StreamlineDynamic(Vals((SlDynamic, "")), "3.0.0"));
        Assert.False(StreamlineDynamic(Vals((Backend, "1"), (XefgFrames, "2")), "3.0.0"));
        Assert.True(StreamlineDynamic(Vals((SlDynamic, "1"), (SlMultiplier, "4")), "3.0.0"));
        Assert.False(StreamlineDynamic(Vals(), "2.3.0"));
        var legacy = Vals((Backend, "1"), (XefgStreamline, "1"), (XefgPacing, "3"));
        Assert.Equal(new[] { SceneFeed }, Complete(legacy, new Dictionary<string, string?> { [SceneFeed] = "0" }, "3.0.0").Keys);
        Assert.Null(Complete(legacy, RouteChanges(Algorithm.XessFg, Output.IntelSdk), "3.0.0")[XefgStreamline]);
    }

    [Fact]
    public void Frayxel_RouteUpdatesOnlyItsRequiredKeys()
    {
        var vals = Vals((Backend, "3"), (Model, "3"), (FrayxelQuality, "2"), (FrayxelHud, "1"),
            (Input, "5"), (SlMultiplier, "4"), (SlDynamic, "1"));
        Assert.Equal((Algorithm.Frayxel, Output.Streamline), ReadRoute(vals, "3.0.0")!.Value);
        Assert.Equal((Algorithm.Frayxel, Output.Streamline), ReadRoute(vals, "2.3.0")!.Value);
        Assert.Null(ReadRoute(vals, "2.0.0"));
        Assert.Equal(new[] { Output.Streamline }, OutputsFor(Algorithm.Frayxel));
        var next = NrNexusFg.Overlay(vals, Complete(vals, RouteChanges(Algorithm.Frayxel, Output.Nexus), "3.0.0"));
        Assert.Equal((Algorithm.Frayxel, Output.Streamline), ReadRoute(next, "3.0.0")!.Value);
        Assert.Equal(vals.OrderBy(x => x.Key), next.OrderBy(x => x.Key));
        next = NrNexusFg.Overlay(vals, Complete(vals, RouteChanges(Algorithm.XessFg, Output.IntelSdk), "3.0.0"));
        Assert.Equal((Algorithm.XessFg, Output.IntelSdk), ReadRoute(next, "3.0.0")!.Value);
        Assert.Equal("3", next[Model]); // inactive model and algorithm settings are retained
        Assert.Equal("2", next[FrayxelQuality]); Assert.Equal("5", next[Input]);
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
        var payload = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
            .Where(p => !Path.GetFileName(p).Equals("version.txt", StringComparison.OrdinalIgnoreCase) &&
                !Path.GetFileName(p).Equals("rhi-payload.json", StringComparison.OrdinalIgnoreCase))
            .Select(p => new NrNexusPackage.PayloadFile(Path.GetRelativePath(dir, p).Replace('\\', '/'),
                new FileInfo(p).Length, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(p)))))
            .ToArray();
        File.WriteAllText(Path.Combine(dir, "rhi-payload.json"), System.Text.Json.JsonSerializer.Serialize(
            new NrNexusPackage.PayloadReceipt(version, payload), new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)));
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

    [Fact]
    public void Install_ManifestWriteFails_RestoresPreviousPayloadAndExplicitNr()
    {
        var game = Directory.CreateDirectory(Path.Combine(_dir, "game")).FullName;
        var svc = new NrNexusService(new HttpClient(), new NullReporter(), null!);
        var custom = Path.Combine(_dir, "custom-nr.dll");
        File.WriteAllText(custom, "custom");
        var nr = NrNexusService.NrDllName;
        var companion = Path.Combine(game, NrNexusService.CompanionFolder);
        svc.Install(game, custom, Source("2.0.0", nr, "obsolete.dll"), "2.0.0");
        RenoDXCommander.Models.RhiInstallManifest.SetComponent(game, "Other", ["other.dll"]);
        File.WriteAllText(Path.Combine(game, "other.dll"), "untouched");
        File.WriteAllText(Path.Combine(companion, "mine.ini"), "player config");
        var manifestPath = Path.Combine(game, RenoDXCommander.Models.RhiInstallManifest.FileName);
        var manifestBefore = File.ReadAllBytes(manifestPath);
        var markerBefore = NrNexusService.ReadMarker(game);

        // The existing manifest itself remains readable; block only the write's
        // temporary file, so this failure happens after all payload mutation.
        var lockPath = manifestPath + ".tmp";
        using (var blocker = File.Open(lockPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.ThrowsAny<IOException>(() =>
                svc.Install(game, null, Source("2.1.0", nr, "new.dll"), pinned: "2.1.0"));
        }

        Assert.Equal("2.0.0", File.ReadAllText(Path.Combine(game, NrNexusService.Addon64)));
        Assert.Equal("custom", File.ReadAllText(Path.Combine(companion, nr)));
        Assert.Equal("2.0.0", File.ReadAllText(Path.Combine(companion, "obsolete.dll")));
        Assert.False(File.Exists(Path.Combine(companion, "new.dll")));
        Assert.Equal("player config", File.ReadAllText(Path.Combine(companion, "mine.ini")));
        Assert.Equal("untouched", File.ReadAllText(Path.Combine(game, "other.dll")));
        Assert.Equal(markerBefore, NrNexusService.ReadMarker(game));
        Assert.Equal(manifestBefore, File.ReadAllBytes(manifestPath));
        Assert.Empty(Directory.EnumerateFiles(game, "*.rhi-nexus-*", SearchOption.AllDirectories));
    }

    [Fact]
    public void Install_LockedRuntime_RollsBackEarlierChanges()
    {
        var game = Directory.CreateDirectory(Path.Combine(_dir, "game")).FullName;
        var svc = new NrNexusService(new HttpClient(), new NullReporter(), null!);
        svc.Install(game, null, Source("2.0.0", "locked.dll"), null);
        using (var locked = File.Open(Path.Combine(game, "NR-Nexus", "locked.dll"),
                   FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.ThrowsAny<IOException>(() =>
                svc.Install(game, null, Source("2.1.0", "locked.dll"), null));
        Assert.Equal("2.0.0", File.ReadAllText(Path.Combine(game, NrNexusService.Addon64)));
        Assert.Equal("2.0.0", File.ReadAllText(Path.Combine(game, "NR-Nexus", "locked.dll")));
        Assert.Equal("2.0.0", NrNexusService.ReadMarker(game).Installed);
        Assert.Empty(Directory.EnumerateFiles(game, "*.rhi-nexus-*", SearchOption.AllDirectories));
    }

    [Fact]
    public void Install_MissingExplicitNr_LeavesOldInstallIntact()
    {
        var game = Directory.CreateDirectory(Path.Combine(_dir, "game")).FullName;
        var svc = new NrNexusService(new HttpClient(), new NullReporter(), null!);
        var nr = NrNexusService.NrDllName;
        svc.Install(game, null, Source("2.0.0", nr), null);
        Assert.Throws<FileNotFoundException>(() => svc.Install(game, Path.Combine(_dir, "missing.dll"),
            Source("2.1.0", nr), "2.1.0"));
        Assert.Equal("2.0.0", File.ReadAllText(NrNexusService.NrDllPath(game)));
        Assert.Equal("2.0.0", NrNexusService.ReadMarker(game).Installed);
    }

    [Fact]
    public async Task PrivateSrSwap_RejectsUntrackedAndManualInstalls_AndUninstallUsesSelectionLock()
    {
        var svc = new NrNexusService(new HttpClient(), new NullReporter(), null!);
        var dlss = new DlssStreamlineService(new HttpClient());
        var manual = Directory.CreateDirectory(Path.Combine(_dir, "manual")).FullName;
        Directory.CreateDirectory(Path.Combine(manual, NrNexusService.CompanionFolder));
        File.WriteAllText(Path.Combine(manual, NrNexusService.Addon64), "manual addon");
        File.WriteAllText(NrNexusService.SrDllPath(manual), "original private SR");
        await Assert.ThrowsAsync<IOException>(() => svc.ReplaceSrDllAsync(manual, "Latest", dlss));
        Assert.Equal("original private SR", File.ReadAllText(NrNexusService.SrDllPath(manual)));

        var old = Directory.CreateDirectory(Path.Combine(_dir, "old")).FullName;
        svc.Install(old, null, Source("2.0.0", NrNexusService.NrDllName), "2.0.0");
        await Assert.ThrowsAsync<IOException>(() => svc.ReplaceSrDllAsync(old, "Latest", dlss));
        Assert.False(File.Exists(NrNexusService.SrDllPath(old)));

        await svc.SelectionLock.WaitAsync();
        Task removal;
        try
        {
            removal = svc.UninstallAsync(old);
            Assert.False(removal.IsCompleted);
            Assert.True(NrNexusService.IsInstalledIn(old));
        }
        finally { svc.SelectionLock.Release(); }
        await removal;
        Assert.False(NrNexusService.IsInstalledIn(old));
    }

    private sealed class NullReporter : ICrashReporter
    {
        public void Log(string message) { }
        public bool VerboseLogging { get; set; }
        public void WriteCrashReport(string source, Exception? ex, bool isTerminating = false, string? note = null) { }
    }
}
