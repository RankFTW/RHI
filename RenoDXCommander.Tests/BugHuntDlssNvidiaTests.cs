// Fixes from the DLSS / NVIDIA bug hunt (Dec 2026): Streamline backups, NR DLL replacement behind the Cost Scaler,
// Feeder's shared DLSS DLL, locked DLL removal, NR Nexus updates, DLDSR captures and failed DLSS auto-updates.

using RenoDXCommander.Models;
using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public class BugHuntDlssNvidiaTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "rhi-bughunt-dlss-" + Guid.NewGuid().ToString("N"));

    private static readonly byte[] New = { 1, 2, 3 };
    private static readonly byte[] Game = { 9, 9 };
    private static readonly byte[] Proxy = { 7 };

    public BugHuntDlssNvidiaTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException) { /* temp folder; ignore */ }
    }

    private string At(string name) => Path.Combine(_dir, name);

    private string Put(string name, byte[] content)
    {
        File.WriteAllBytes(At(name), content);
        return At(name);
    }

    // ── DLDSR captures ────────────────────────────────────────────────────────

    [Fact]
    public void DldsrApply_KeepsOnlyTheScalingValues()
    {
        var capture = new DldsrCapture("4K", DateTime.Now, "621.02", new List<DldsrMonitorCapture>
        {
            new("MON1", new()
            {
                ["SmoothScalingData"] = "01,02",
                ["SmoothScalingMultiplierData"] = "03,04",
                ["SaturationRegistryKey"] = "65",
                ["MonitorAudioData"] = "2",
            }),
            new("MON2", new() { ["SaturationRegistryKey"] = "50" }),
        });

        var result = DldsrService.DldsrValuesOnly(capture);

        var monitor = Assert.Single(result.Monitors);
        Assert.Equal("MON1", monitor.MonitorId);
        Assert.Equal(2, monitor.Values.Count);
        Assert.Equal("01,02", monitor.Values["SmoothScalingData"]);
        Assert.Equal("03,04", monitor.Values["SmoothScalingMultiplierData"]);
        Assert.Equal(4, capture.Monitors[0].Values.Count); // the saved capture isn't changed
    }

    // ── Streamline backups ────────────────────────────────────────────────────

    [Fact]
    public void StreamlineBackup_NoneInAFolderThatWasNeverSwapped()
    {
        Put("sl.interposer.dll", Game);
        Put("nvngx_dlss.dll.original", Game); // another DLL's backup doesn't count
        Assert.False(DlssStreamlineService.HasStreamlineBackup(_dir));
        Assert.False(DlssStreamlineService.HasStreamlineBackup(null));
        Assert.False(DlssStreamlineService.HasStreamlineAppDataBackup(""));
    }

    [Fact]
    public void StreamlineBackup_FoundFromOriginalFile()
    {
        Put("sl.interposer.dll", New);
        Put("sl.interposer.dll.original", Game);
        Assert.True(DlssStreamlineService.HasStreamlineBackup(_dir));
        Assert.False(DlssStreamlineService.HasStreamlineAppDataBackup(_dir));
    }

    // ── NR DLL version change ─────────────────────────────────────────────────

    [Fact]
    public void ReplaceNrDll_WithCostScaler_KeepsTheProxy()
    {
        var src = Put("new.dll", New);
        var dll = Put("nvngx_dlssnr.dll", Proxy);
        var real = Put("nvngx_dlssnr_real.dll", Game);
        Put("nvngx_dlssnr.dll.original", Array.Empty<byte>());

        DetailPanelBuilder.ReplaceInstalledNrDll(src, dll);

        Assert.Equal(Proxy, File.ReadAllBytes(dll));
        Assert.Equal(New, File.ReadAllBytes(real));
    }

    [Fact]
    public void ReplaceNrDll_BacksUpTheGamesOwnDll()
    {
        var src = Put("new.dll", New);
        var dll = Put("nvngx_dlssnr.dll", Game);

        DetailPanelBuilder.ReplaceInstalledNrDll(src, dll);

        Assert.Equal(New, File.ReadAllBytes(dll));
        Assert.Equal(Game, File.ReadAllBytes(dll + ".original"));
    }

    [Fact]
    public void ReplaceNrDll_FailedCopy_PutsTheDllBack()
    {
        var dll = Put("nvngx_dlssnr.dll", Game);

        Assert.ThrowsAny<IOException>(() => DetailPanelBuilder.ReplaceInstalledNrDll(At("missing.dll"), dll));

        Assert.Equal(Game, File.ReadAllBytes(dll));
        Assert.False(File.Exists(dll + ".original"));
    }

    // ── Feeder's nvngx_dlss.dll ───────────────────────────────────────────────

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // Feeder installed before it was registered as an owner
    public void FeederRemoval_KeepsDlssDllOptiScalerUses(bool feederRegistered)
    {
        var dll = Put("nvngx_dlss.dll", New);
        Put("nvngx_dlss.dll.original", Array.Empty<byte>());
        RhiInstallManifest.AddSharedFileOwner(_dir, "nvngx_dlss.dll", "OptiScaler");
        if (feederRegistered) RhiInstallManifest.AddSharedFileOwner(_dir, "nvngx_dlss.dll", "Feeder");

        DetailPanelBuilder.ReleaseFeederDlssDll(_dir);

        Assert.True(File.Exists(dll));
        Assert.True(File.Exists(dll + ".original"));
        Assert.Equal(new[] { "OptiScaler" }, RhiInstallManifest.GetSharedFileOwners(_dir, "nvngx_dlss.dll"));
    }

    [Fact]
    public void FeederRemoval_LastOwner_RemovesOrRestoresTheDll()
    {
        var dll = Put("nvngx_dlss.dll", New);
        Put("nvngx_dlss.dll.original", Array.Empty<byte>());
        RhiInstallManifest.AddSharedFileOwner(_dir, "nvngx_dlss.dll", "Feeder");
        DetailPanelBuilder.ReleaseFeederDlssDll(_dir);
        Assert.False(File.Exists(dll));
        Assert.False(File.Exists(dll + ".original"));

        Put("nvngx_dlss.dll", New);
        Put("nvngx_dlss.dll.original", Game);
        DetailPanelBuilder.ReleaseFeederDlssDll(_dir); // nothing tracked
        Assert.Equal(Game, File.ReadAllBytes(dll));
        Assert.False(File.Exists(dll + ".original"));
    }

    // ── DLSS5 Tool removal while the game runs ────────────────────────────────

    [Fact]
    public void RestoreWithSentinel_LockedDll_KeepsTheSentinel()
    {
        var dll = Put("nvngx_dlssg.dll", New);
        Put("nvngx_dlssg.dll.original", Array.Empty<byte>());

        using (new FileStream(dll, FileMode.Open, FileAccess.Read, FileShare.Read))
            DetailPanelBuilder.RestoreWithSentinel(dll, "Test");
        Assert.True(File.Exists(dll));
        Assert.True(File.Exists(dll + ".original"));

        DetailPanelBuilder.RestoreWithSentinel(dll, "Test"); // game closed: removed now
        Assert.False(File.Exists(dll));
        Assert.False(File.Exists(dll + ".original"));
    }

    // ── Automatic DLSS / Streamline updates ───────────────────────────────────

    [Theory]
    [InlineData("310.8.0", "310.9.0", "310.8.0", null, true)]       // on the previous newest
    [InlineData("310.7.0", "310.9.0", "310.8.0", null, false)]      // the user's own older version
    [InlineData("310.7.0", "310.9.0", "310.8.0", "310.7.0", true)]  // an earlier update failed
    [InlineData("310.7.0", "310.9.0", null, "310.7.0", true)]       // nothing new since, still tried again
    [InlineData("310.8.0", "310.9.0", null, null, false)]           // nothing new
    [InlineData("310.6.0", "310.9.0", null, "310.7.0", false)]      // changed by the user since it failed
    [InlineData("310.9.0", "310.9.0", null, "310.9.0", false)]      // already there
    [InlineData("1.0.1", "310.9.0", "1.0.1", null, false)]          // v1.x is never updated
    [InlineData("Unknown", "310.9.0", "Unknown", null, false)]
    [InlineData("2.14.16", "2.14.16.0-v2", "2.14.16", null, true)]   // repackaged: swapped once
    [InlineData("2.14.16", "2.14.16.0-v2", null, null, false)]       // and not again at the next start
    [InlineData("2.14.16", "2.15.0", "2.14.16.0-v2", null, true)]    // on the repackaged one, next release
    [InlineData("2.14.15", "2.15.0", "2.14.16.0-v2", null, false)]
    [InlineData(null, "310.9.0", null, null, false)]
    public void AutoUpdate_IsDue(string? installed, string newest, string? previousNewest, string? pendingFrom, bool due)
        => Assert.Equal(due, DlssPendingUpdates.IsDue(installed, newest, previousNewest, pendingFrom));

    [Fact]
    public void AutoUpdate_KeysTellStoresAndSlotsApart()
    {
        var steam = DlssPendingUpdates.Key("Control", "Steam", DlssPendingUpdates.Sr);
        Assert.NotEqual(steam, DlssPendingUpdates.Key("Control", "Epic", DlssPendingUpdates.Sr));
        Assert.False(DlssPendingUpdates.IsStreamline(steam));
        Assert.True(DlssPendingUpdates.IsStreamline(DlssPendingUpdates.Key("Control", "Steam", DlssPendingUpdates.Streamline)));
    }

    [Fact]
    public void AutoUpdate_ParseSurvivesBadJson()
    {
        Assert.Empty(DlssPendingUpdates.Parse(null));
        Assert.Empty(DlssPendingUpdates.Parse("not json"));
        Assert.Equal("310.8.0", DlssPendingUpdates.Parse("{\"Control|Steam|SR\":\"310.8.0\"}")["control|steam|sr"]);
    }

    [Fact]
    public void AutoUpdate_RetryFollowsARename()
    {
        var steam = DlssPendingUpdates.Key("Old", "Steam", DlssPendingUpdates.Sr);
        var epic = DlssPendingUpdates.Key("Old", "Epic", DlssPendingUpdates.Streamline);
        var saved = new Dictionary<string, string> { [steam] = "310.8.0", [epic] = "2.14.0" };

        var result = DlssPendingUpdates.Renamed(saved, new GameRename("Old", "New", "Steam", OtherCopy: true));

        Assert.Equal(2, result.Count);
        Assert.Equal("310.8.0", result[DlssPendingUpdates.Key("New", "Steam", DlssPendingUpdates.Sr)]);
        Assert.Equal("2.14.0", result[epic]);
        Assert.True(saved.ContainsKey(steam)); // the saved list isn't changed in place
    }

    [Fact]
    public void AutoUpdate_RetryOfAGoneGameIsDropped()
    {
        var kept = DlssPendingUpdates.Key("Control", "Steam", DlssPendingUpdates.Sr);
        var pending = new Dictionary<string, string>
        {
            [kept] = "310.8.0",
            [DlssPendingUpdates.Key("Control", "Epic", DlssPendingUpdates.Sr)] = "310.8.0",
            [DlssPendingUpdates.Key("Gone", "Steam", DlssPendingUpdates.Streamline)] = "2.14.0",
        };
        DlssPendingUpdates.RemoveGone(pending, Array.Empty<GameKey>()); // library not loaded
        Assert.Equal(3, pending.Count);

        DlssPendingUpdates.RemoveGone(pending, new[] { GameKey.From("control", "Steam") });

        Assert.Equal(new[] { kept }, pending.Keys);
    }

    // ── NR Nexus updates with a saved NR DLL version ──────────────────────────

    [Theory]
    [InlineData("310.8.2 (20/30/40/50)", true)]
    [InlineData("310.8.0", false)]        // renamed to "310.8.0 (50xx)"
    [InlineData("310.8.SF-v2", false)]    // renamed
    [InlineData("310.9.16.0-v2", true)]   // only the suffix was dropped
    public void NrVersion_StillOffered(string saved, bool offered)
    {
        var versions = new[] { "310.9.16", "310.8.2 (20/30/40/50)", "310.8.0 (50xx)" };
        Assert.Equal(offered, NrNexusService.IsNrVersionStillOffered(saved, versions));
        Assert.True(NrNexusService.IsNrVersionStillOffered(saved, Array.Empty<string>())); // no list loaded: wait
    }

    // ── Streamline restore while the game runs ────────────────────────────────

    [Fact]
    public void RestoreStreamline_LockedDll_ReportsFailure()
    {
        var dll = Put("sl.interposer.dll", New);
        Put("sl.interposer.dll.original", Game);
        using var http = new HttpClient();
        var svc = new DlssStreamlineService(http);

        using (new FileStream(dll, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.Equal(0, svc.RestoreStreamline(_dir, _dir, out bool failed));
            Assert.True(failed);
        }
        Assert.True(File.Exists(dll + ".original"));

        Assert.Equal(0, svc.RestoreStreamline(_dir, _dir, out bool failedAgain)); // game closed
        Assert.False(failedAgain);
        Assert.Equal(Game, File.ReadAllBytes(dll));
    }

    // ── Custom render scale ───────────────────────────────────────────────────

    [Theory]
    [InlineData("70", 70u)]
    [InlineData("33", 33u)]
    [InlineData("100", 100u)]
    [InlineData("32", null)]
    [InlineData("101", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    [InlineData("abc", null)]
    public void ParseCustomRenderScale(string? text, uint? expected)
        => Assert.Equal(expected, DetailPanelBuilder.ParseCustomRenderScale(text));
}
