using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>HSF (Capt-Hunter/HSF): release parsing, zip layout, the D3D12 route RHI writes up front, and DLSS detection skipping HSF's own copies.</summary>
public class HsfServiceTests
{
    private sealed class NullReporter : ICrashReporter
    {
        public void Log(string message) { }
        public void WriteCrashReport(string source, Exception? ex, bool isTerminating = false, string? note = null) { }
        public bool VerboseLogging { get; set; }
    }

    [Theory]
    [InlineData(true, false, false, null, HsfService.Route.BringIn)]
    [InlineData(true, false, true, "2.14.0", HsfService.Route.GameStreamline)]
    [InlineData(true, false, true, "1.5.2", HsfService.Route.None)]   // HSF leaves Streamline 1.x alone
    [InlineData(true, false, true, null, HsfService.Route.GameStreamline)]
    [InlineData(true, false, null, null, HsfService.Route.None)]      // DLSS scan not run yet: HSF picks
    [InlineData(true, true, false, null, HsfService.Route.None)]      // D3D12 routes are 64-bit only
    [InlineData(false, false, false, null, HsfService.Route.None)]
    public void PickRoute(bool dx12, bool is32, bool? hasSl, string? slVer, HsfService.Route expected) =>
        Assert.Equal(expected, HsfService.PickRoute(dx12, is32, hasSl, slVer));

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("preview", false)]
    [InlineData("0.10.1", false)]
    [InlineData("0.12", false)]
    [InlineData("0.12.0", false)]
    [InlineData("0.12-hotfix", false)]
    [InlineData("0.12.1", true)]
    [InlineData("0.13", true)]
    [InlineData("0.13-preview", true)]
    [InlineData("1", true)]
    [InlineData("1.0", true)]
    public void ReleaseHasOpenGl_OnlyNewerThan012(string? version, bool expected) =>
        Assert.Equal(expected, HsfService.ReleaseHasOpenGl(version));

    [Fact]
    public void FolderHasOpenGl_AsksTheAddonOfTheGamesBitness()
    {
        var dir = Directory.CreateTempSubdirectory("rhi-hsf-gl").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, HsfService.Addon64), "MZ..glImportMemoryWin32HandleEXT..");
            File.WriteAllText(Path.Combine(dir, HsfService.Addon32), "MZ..FgEngine=xemfg..");
            Assert.True(HsfService.FolderHasOpenGl(dir, is32Bit: false));
            Assert.False(HsfService.FolderHasOpenGl(dir, is32Bit: true));
            // A newer file under the same name is read again
            File.WriteAllText(Path.Combine(dir, HsfService.Addon32), "MZ..a newer build..glImportMemoryWin32HandleEXT..");
            Assert.True(HsfService.FolderHasOpenGl(dir, is32Bit: true));
            Assert.False(HsfService.FolderHasOpenGl(Path.Combine(dir, "missing"), is32Bit: false));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Theory]
    [InlineData("hsf.addon64", "hsf.addon64")]
    [InlineData("HSF-0.9.6/hsf.addon32", "hsf.addon32")]
    [InlineData("HSF.ini", "HSF.ini")]
    [InlineData("reshade-shaders/Shaders/HSF.fx", "HSF.fx")]
    [InlineData("HSF_streamline/sl.interposer.dll", @"HSF_streamline\sl.interposer.dll")]
    [InlineData("HSF-0.9.6/HSF_streamline/hsf-dlssg-helper64.exe", @"HSF_streamline\hsf-dlssg-helper64.exe")]
    [InlineData("HSF_streamline/hsf-monitor.exe", @"HSF_streamline\hsf-monitor.exe")]
    [InlineData("HSF_streamline/hsf_dlssg.log", null)]
    [InlineData("HSF_streamline/", null)]
    [InlineData("licenses/Streamline-license.txt", @"HSF_streamline\licenses\Streamline-license.txt")]
    [InlineData("README.txt", @"HSF_streamline\README.txt")]
    [InlineData("LICENSE.txt", @"HSF_streamline\LICENSE.txt")]
    [InlineData("licenses/", null)]
    public void StagedPathFor_KeepsWhatGamesNeed(string entry, string? expected) =>
        Assert.Equal(expected, HsfService.StagedPathFor(entry));

    // A dropped test build (the XeMFG test zip's layout)
    [Theory]
    [InlineData("hsf.addon64", false, "hsf.addon64")]
    [InlineData("hsf.addon32", false, null)]                 // only the game's bitness
    [InlineData("hsf.addon32", true, "hsf.addon32")]
    [InlineData("HSF.ini", false, null)]                     // merged separately
    [InlineData("reshade-shaders/Shaders/HSF.fx", false, null)]
    [InlineData("libxess_fg.dll", false, "libxess_fg.dll")]  // next to HSF.ini, as the test build asks
    [InlineData("libxell.dll", false, "libxell.dll")]
    [InlineData("README-TEST.txt", false, @"HSF_streamline\README-TEST.txt")]
    [InlineData("HSF_streamline/nvngx_dlssg.dll", false, @"HSF_streamline\nvngx_dlssg.dll")]
    [InlineData("licenses/Intel-XeSS-LICENSE.txt", false, @"HSF_streamline\licenses\Intel-XeSS-LICENSE.txt")]
    [InlineData("tools/other.dll", false, null)]
    public void BetaPathFor_PlacesTestBuildFiles(string entry, bool is32, string? expected) =>
        Assert.Equal(expected, HsfService.BetaPathFor(entry, is32));

    [Theory]
    [InlineData(null, null, "0.9.9", false)]       // a release: updates as usual
    [InlineData("HSF-xmx-test", "0.9.9", "0.9.9", true)]  // no newer release yet
    [InlineData("HSF-xmx-test", "0.9.9", "1.0.0", false)] // the next release replaces it
    [InlineData("HSF-xmx-test", "", null, true)]   // nothing staged: leave it
    [InlineData("HSF-xmx-test", "", "1.0.0", false)]
    public void KeepBeta_UntilANewerRelease(string? label, string? over, string? staged, bool expected) =>
        Assert.Equal(expected, HsfService.KeepBeta(label, over, staged));

    [Fact]
    public void ParseNewestRelease_TakesPreReleasesAndSkipsDrafts()
    {
        const string json = """
        [
          { "tag_name": "v0.9.7", "draft": true, "prerelease": true,
            "assets": [ { "name": "HSF-0.9.7.zip", "url": "https://api.github.com/a/7", "browser_download_url": "https://x/7" } ] },
          { "tag_name": "v0.9.6", "draft": false, "prerelease": true,
            "assets": [ { "name": "notes.txt", "url": "https://api.github.com/a/n" },
                        { "name": "HSF-0.9.6.zip", "url": "https://api.github.com/a/6", "browser_download_url": "https://x/6" } ] }
        ]
        """;
        var rel = HsfService.ParseNewestRelease(json);
        Assert.NotNull(rel);
        Assert.Equal("0.9.6", rel!.Version);
        Assert.Equal("https://api.github.com/a/6", rel.AssetApiUrl);
        Assert.Null(HsfService.ParseNewestRelease("{}"));
    }

    [Fact]
    public void PresetRoute_WritesOnceAndNeverOverHsfsOwnChoice()
    {
        var game = Path.Combine(Path.GetTempPath(), "rhi-hsf-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(game);
            var ini = Path.Combine(game, HsfService.IniName);
            File.WriteAllText(ini, "; HSF settings\r\n[HSF]\r\n");
            var svc = new HsfService(new HttpClient(), new NullReporter(), RenoDXCommander.Tests.TestEnvironment.NewReleaseClient());

            Assert.True(svc.PresetRoute(game, HsfService.Route.BringIn));
            Assert.Equal("2", Dlssg20_30Service.ReadIniValue(ini, "HSF", "SlBringIn"));
            // HSF (or the user) already has a route: left alone
            Assert.False(svc.PresetRoute(game, HsfService.Route.GameStreamline));
            Assert.Null(Dlssg20_30Service.ReadIniValue(ini, "HSF", "InGameDlssg"));
            Assert.False(svc.PresetRoute(game, HsfService.Route.None));

            File.WriteAllText(ini, "[HSF]\r\nInGameDlssg=0\r\n"); // switched off by hand
            Assert.False(svc.PresetRoute(game, HsfService.Route.BringIn));
            Assert.Null(Dlssg20_30Service.ReadIniValue(ini, "HSF", "SlBringIn"));
        }
        finally { Directory.Delete(game, recursive: true); }
    }

    [Theory]
    [InlineData(@"C:\Games\X\HSF_streamline", true)]
    [InlineData(@"C:\Games\X\hsf_streamline\", true)]
    [InlineData(@"C:\Games\X\Streamline", false)]
    public void DlssScan_SkipsHsfStreamlineFolder(string dir, bool skipped) =>
        Assert.Equal(skipped, DlssStreamlineService.IsModOwnedFolder(dir));

    [Fact]
    public void DlssCache_PathInsideHsfStreamline_IsRejected()
    {
        Assert.True(DlssStreamlineService.IsInModOwnedFolder(@"C:\Games\X\HSF_streamline\nvngx_dlssg.dll"));
        Assert.False(DlssStreamlineService.IsInModOwnedFolder(@"C:\Games\X\bin\nvngx_dlssg.dll"));
        Assert.False(DlssStreamlineService.IsInModOwnedFolder(null));
    }

    [Theory]
    [InlineData(@"HSF_streamline\mods\MFGUnlocker.dll", true)]
    [InlineData(@"bin\x64\HSF_streamline\mods\MFGUnlocker.dll", true)]
    [InlineData(@"..\Binaries\hsf_streamline/mods/mfgunlocker.dll", true)]
    [InlineData("version.dll", false)]
    [InlineData(@"OptiScaler\plugins\MFGUnlocker.asi", false)]
    [InlineData(@"NotHSF_streamline\mods\MFGUnlocker.dll", false)]
    [InlineData(null, false)]
    public void MfgUnlocker_HsfModsInstall_IsRecognised(string? installedAs, bool expected) =>
        Assert.Equal(expected, Rtx40MfgService.IsHsfModsInstall(installedAs));

    [Fact]
    public void MfgUnlocker_HsfModsRelPath_IsInsideHsfStreamline()
    {
        var game = Path.Combine(Path.GetTempPath(), "rhi-hsf-mods-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(game);
        try
        {
            var rel = Rtx40MfgService.HsfModsRelPath(game);
            Assert.Equal(Path.Combine(HsfService.StreamlineFolder, "mods", Rtx40MfgService.HsfModsFileName), rel);
            Assert.True(Rtx40MfgService.IsHsfModsInstall(rel));
        }
        finally { Directory.Delete(game, recursive: true); }
    }

    [Fact]
    public void IsMonitorOpen_OnlyWhileItsFileIsInUse()
    {
        var game = Path.Combine(Path.GetTempPath(), "rhi-hsf-monitor-" + Guid.NewGuid().ToString("N"));
        try
        {
            var dir = Path.Combine(game, HsfService.StreamlineFolder);
            Directory.CreateDirectory(dir);
            Assert.False(HsfService.IsMonitorOpen(game)); // HSF older than 0.12: no monitor
            var exe = Path.Combine(dir, HsfService.MonitorExe);
            File.WriteAllText(exe, "x");
            Assert.False(HsfService.IsMonitorOpen(game));
            using (new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                Assert.True(HsfService.IsMonitorOpen(game));
            Assert.False(HsfService.IsMonitorOpen(game));
        }
        finally { Directory.Delete(game, recursive: true); }
    }

    [Fact]
    public void MergeIni_CleanFileWithThePlayersSettings()
    {
        const string clean = "; HSF settings, a clean start. HSF fills this in itself: do not edit it.\r\n[HSF]\r\n";
        const string old = "[HSF]\r\nExtra=1\r\nDlssgFrames=3\r\nFpsCap=120\r\nSlBringIn=2\r\nDx9ExRun=ex\r\nPresenter=1\r\n; a note\r\n"
                         + "[LaunchPadUndo]\r\nSaved=1\r\nQuality=2\r\n";
        var merged = HsfService.MergeIni(clean, old);
        Assert.StartsWith("; HSF settings, a clean start.", merged);
        Assert.Contains("DlssgFrames=3\r\n", merged);
        Assert.Contains("FpsCap=120\r\n", merged);
        Assert.Contains("SlBringIn=2\r\n", merged);   // the D3D12 route stays: no restart after an update
        Assert.DoesNotContain("Dx9ExRun", merged);    // launch-in-progress marker
        Assert.DoesNotContain("Presenter", merged);   // retired key
        Assert.DoesNotContain("a note", merged);
        Assert.Contains("[LaunchPadUndo]\r\nSaved=1\r\nQuality=2\r\n", merged);
        Assert.True(merged.IndexOf("FpsCap", StringComparison.Ordinal) < merged.IndexOf("[LaunchPadUndo]", StringComparison.Ordinal));
        Assert.Equal("; x\r\n[HSF]\r\n", HsfService.MergeIni("; x\n[HSF]\n\n", null));
    }

    [Fact]
    public void SetRoute_OnSetsOneKey_HsfDecidesClearsAndStopsThePreset()
    {
        var game = Path.Combine(Path.GetTempPath(), "rhi-hsf-route-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(game, HsfService.StreamlineFolder));
            var ini = Path.Combine(game, HsfService.IniName);
            File.WriteAllText(ini, "[HSF]\r\nInGameDlssg=0\r\nExtra=1\r\n");
            var svc = new HsfService(new HttpClient(), new NullReporter(), RenoDXCommander.Tests.TestEnvironment.NewReleaseClient());

            Assert.True(svc.SetRoute(game, HsfService.Route.BringIn));
            Assert.Equal("2", Dlssg20_30Service.ReadIniValue(ini, "HSF", "SlBringIn"));
            Assert.Null(Dlssg20_30Service.ReadIniValue(ini, "HSF", "InGameDlssg"));
            Assert.Equal("1", Dlssg20_30Service.ReadIniValue(ini, "HSF", "Extra"));
            Assert.True(HsfService.IsRouteSet(game));

            Assert.True(svc.SetRoute(game, HsfService.Route.None));
            Assert.False(HsfService.IsRouteSet(game));
            Assert.True(HsfService.IsRouteOptedOut(game));
            Assert.False(svc.PresetRoute(game, HsfService.Route.BringIn)); // the player's choice holds

            Assert.True(svc.SetRoute(game, HsfService.Route.GameStreamline));
            Assert.False(HsfService.IsRouteOptedOut(game));
            Assert.Equal("2", Dlssg20_30Service.ReadIniValue(ini, "HSF", "InGameDlssg"));
        }
        finally { Directory.Delete(game, recursive: true); }
    }

    [Fact]
    public void Anr_InstallUpdateRemoveAndManualProtection()
    {
        var root = Path.Combine(Path.GetTempPath(), "rhi-hsf-anr-" + Guid.NewGuid().ToString("N"));
        var game = Path.Combine(root, "game");
        var staging = Path.Combine(root, "anr-staging");
        try
        {
            Directory.CreateDirectory(game);
            var dlssg = Path.Combine(staging, AnrFgService.ProviderName, "dlssg");
            Directory.CreateDirectory(Path.Combine(dlssg, "programs"));
            File.WriteAllText(Path.Combine(dlssg, "programs", "fg.nrx"), "prog");
            File.WriteAllText(Path.Combine(dlssg, "nvngx_dlssg.dll"), "anr-v1");
            File.WriteAllText(Path.Combine(dlssg, "nr_fg.ini"), "default=1");
            File.WriteAllText(Path.Combine(staging, "version.txt"), "FG-V.B20");

            var anr = new AnrFgService(new HttpClient(), RenoDXCommander.Tests.TestEnvironment.NewReleaseClient(), staging);
            var hsf = new HsfService(new HttpClient(), new NullReporter(), RenoDXCommander.Tests.TestEnvironment.NewReleaseClient());

            // SupportsAnr checks FgEngine=anr in the add-on binary or 64-bit helper (for 32-bit games)
            File.WriteAllText(Path.Combine(game, HsfService.Addon64), "header FgEngine=anr footer");
            Assert.True(HsfService.SupportsAnr(game, is32Bit: false));
            File.WriteAllText(Path.Combine(game, HsfService.Addon32), "32-bit bridge only");
            Assert.False(HsfService.SupportsAnr(game, is32Bit: true));
            Directory.CreateDirectory(Path.Combine(game, HsfService.StreamlineFolder));
            File.WriteAllText(Path.Combine(game, HsfService.StreamlineFolder, HsfService.HelperExe), "FgEngine=xemfg FgEngine=anr");
            Assert.True(HsfService.SupportsAnr(game, is32Bit: true));
            Assert.True(HsfService.SupportsXeMfg(game, is32Bit: true));

            // Install into HSF_anr
            Assert.Null(hsf.InstallAnr(game, anr));
            Assert.True(HsfService.HasAnrFiles(game));
            Assert.True(HsfService.IsRhiAnrInstalled(game));
            Assert.Equal("FG-V.B20", HsfService.ReadAnrVersion(game));

            // User customizes nr_fg.ini + an obsolete file sits in HSF_anr
            var userIni = Path.Combine(HsfService.AnrDir(game), AnrFgService.ProviderName, "dlssg", "nr_fg.ini");
            File.WriteAllText(userIni, "custom=42");
            var staleFile = Path.Combine(HsfService.AnrDir(game), "old_leftover.bin");
            File.WriteAllText(staleFile, "stale");

            // Update ANR cleanly removes stale files while preserving nr_fg.ini
            File.WriteAllText(Path.Combine(staging, "version.txt"), "FG-V.B21");
            Assert.Null(hsf.InstallAnr(game, anr));
            Assert.False(File.Exists(staleFile));
            Assert.Equal("custom=42", File.ReadAllText(userIni));
            Assert.Equal("FG-V.B21", HsfService.ReadAnrVersion(game));

            // FgEngine=anr reads cleanly and resets to dlssg on RemoveAnr
            Assert.True(hsf.WriteFgEngine(game, HsfService.EngineAnr));
            Assert.Equal(HsfService.EngineAnr, HsfService.ReadFgEngine(game));
            Assert.Null(hsf.RemoveAnr(game, onlyIfRhiOwned: true));
            Assert.False(HsfService.HasAnrFiles(game));
            Assert.Equal(HsfService.EngineDlssg, HsfService.ReadFgEngine(game));

            // Manual HSF_anr (no rhi-hsf-anr.txt) is left alone on HSF uninstall (onlyIfRhiOwned: true)
            var manualDir = Path.Combine(HsfService.AnrDir(game), "manual", "dlssg");
            Directory.CreateDirectory(Path.Combine(manualDir, "programs"));
            File.WriteAllText(Path.Combine(manualDir, "nvngx_dlssg.dll"), "manual");
            Assert.True(HsfService.HasAnrFiles(game));
            Assert.False(HsfService.IsRhiAnrInstalled(game));
            Assert.Null(hsf.RemoveAnr(game, onlyIfRhiOwned: true));
            Assert.True(HsfService.HasAnrFiles(game));

            // Explicit remove (onlyIfRhiOwned: false) removes manual copy too
            Assert.Null(hsf.RemoveAnr(game, onlyIfRhiOwned: false));
            Assert.False(HsfService.HasAnrFiles(game));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void HsfAnrFolder_ExcludedFromDlssDetection()
    {
        Assert.True(DlssStreamlineService.IsModOwnedFolder(@"D:\Games\Archolos\System\HSF_anr"));
        Assert.True(DlssStreamlineService.IsInModOwnedFolder(@"D:\Games\Archolos\System\HSF_anr\Apex Neural Rendering FG\dlssg\nvngx_dlssg.dll"));
    }
}
