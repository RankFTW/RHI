using System.Buffers.Binary;
using System.Text.Json;
using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public class GammaTests
{
    private static void Put(byte[] b, int at, int value) => BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(at), value);
    private static int Get(byte[] b, int at) => BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(at));

    // Independent minimal fixture. A non-identity matrix and different channel endpoints
    // make it possible to distinguish compositing from replacing the calibration.
    private static byte[] Fixture()
    {
        byte[] b = new byte[304];
        Put(b, 0, b.Length);
        b[8] = 4;
        "mntrRGB XYZ "u8.CopyTo(b.AsSpan(12));
        "acsp"u8.CopyTo(b.AsSpan(36));
        Put(b, 128, 2);
        "desc"u8.CopyTo(b.AsSpan(132));
        Put(b, 136, 156);
        Put(b, 140, 16);
        "MHC2"u8.CopyTo(b.AsSpan(144));
        Put(b, 148, 172);
        Put(b, 152, 132);
        "MHC2"u8.CopyTo(b.AsSpan(172));
        Put(b, 180, 2);
        Put(b, 184, 33);
        Put(b, 188, 1000 << 16);
        Put(b, 192, 36);
        Put(b, 208, 67000);
        for (int c = 0; c < 3; c++)
        {
            Put(b, 196 + 4 * c, 84 + 16 * c);
            "sf32"u8.CopyTo(b.AsSpan(256 + 16 * c));
            Put(b, 268 + 16 * c, 65536 - c * 1000);
        }
        return b;
    }

    [Theory]
    [InlineData(2.2, 0)]
    [InlineData(2.4, 0.05)]
    public void PqAnchorsAndComposition(double gamma, double floor)
    {
        var options = new GammaOptions(true, gamma, floor);
        Assert.Equal(0.50807842, GammaProfile.Encode(100), 7);
        Assert.Equal(GammaProfile.Encode(floor), GammaProfile.Correct(0, 200, options), 9);
        double gray = GammaProfile.Encode(200 * 0.21404114048223255);
        Assert.Equal(GammaProfile.Encode(floor + (200 - floor) * Math.Pow(0.5, gamma)), GammaProfile.Correct(gray, 200, options), 9);
        Assert.Equal(0.9, GammaProfile.Correct(0.9, 200, options));
        byte[] original = Fixture();
        var b = GammaProfile.Build(original, 200, options);
        Assert.Equal(Fixture(), original);
        Assert.Equal(b.Length, Get(b, 0));
        int start = Get(b, 148);
        Assert.Equal(4096, Get(b, start + 8));
        Assert.Equal(original[184..192], b[(start + 12)..(start + 20)]);
        Assert.Equal(original[208..256], b[(start + 36)..(start + 84)]);
        for (int c = 0; c < 3; c++)
        {
            int p = start + Get(b, start + 24 + c * 4) + 8;
            int previous = -1;
            for (int i = 0; i < 4096; i++)
            {
                int sample = Get(b, p + i * 4);
                Assert.InRange(sample, previous, 65536);
                previous = sample;
            }
            Assert.Equal(65536 - c * 1000, previous);
        }
    }

    [Theory]
    [InlineData(148, -1)]
    [InlineData(152, int.MaxValue)]
    [InlineData(180, 4097)]
    [InlineData(192, 110)]
    [InlineData(196, int.MaxValue)]
    [InlineData(268, -1)]
    public void RefusesMalformedCalibration(int offset, int value)
    {
        var b = Fixture();
        Put(b, offset, value);
        Assert.Throws<InvalidDataException>(() => GammaProfile.Build(b, 200, new()));
    }

    private sealed class Display : IGammaDisplay
    {
        public string Profile = "My calibration.icc";
        public double Nits = 160;
        public int Installs, Removes;
        public bool InstallError, RestoreError;
        public GammaEntry Saved = new(new(true));
        public double White() => Nits;
        public string Current() => Profile;
        public byte[] Read(string name) { Assert.Equal("My calibration.icc", name); return Fixture(); }
        public void Install(GammaLease lease, byte[] bytes)
        {
            Assert.Equal(Saved.Lease, lease);
            Profile = lease.Name;
            Installs++;
            if (InstallError) throw new IOException();
        }
        public void Select(string expected, string next, GammaLease? resume = null)
        {
            Assert.Equal(Profile, expected);
            if (RestoreError) throw new IOException();
            Profile = next;
        }
        public void Remove(GammaLease lease) { Assert.NotEqual(lease.Name, Profile); Removes++; }
        public string Run(bool hdr = true, bool pause = false, bool exit = false, bool game = false)
            => GammaEngine.Update(this, Saved, hdr, pause, exit,
                e => Saved = JsonSerializer.Deserialize<GammaEntry>(JsonSerializer.Serialize(e))!, game).State;
    }

    [Fact]
    public void OlderGammaPreferencesNeverEnableDesktopBoost()
    {
        var old = JsonSerializer.Deserialize<GammaOptions>("""{"Enabled":true,"Gamma":2.4,"RestoreOnExit":false}""")!;
        Assert.True(old.AnyEnabled);
        Assert.False(old.EotfBoost);
        Assert.Equal(50, old.BoostStrength);
        Assert.True(old.BoostRollOff);
        Assert.Equal(0, old.BoostPeak);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BoostPreservesBlackAndPeakAndNeverInvertsTheCurve(bool soft)
    {
        var settings = new GammaOptions(EotfBoost: true, BoostStrength: 100, BoostRollOff: soft);
        Assert.Equal(0, GammaProfile.Boost(0, 1000, settings));
        Assert.Equal(soft ? 562.5 : 750, GammaProfile.Boost(500, 1000, settings));
        Assert.Equal(1000, GammaProfile.Boost(1000, 1000, settings));
        Assert.Equal(2000, GammaProfile.Boost(2000, 1000, settings));
        Assert.Equal(100, GammaProfile.Boost(100, 1000, settings with { BoostStrength = 0 }));
        var source = Fixture();
        var b = GammaProfile.Build(source, 200, settings);
        Assert.Equal(b, GammaProfile.Build(source, 200, settings with { BoostPeak = 1000 }));
        var adjusted = GammaProfile.Build(source, 200, settings with { BoostPeak = 500 });
        int m = Get(b, 148);
        Assert.Equal(1000 << 16, Get(adjusted, m + 16));
        int start = m + Get(b, m + 24) + 8;
        int prev = -1;
        for (int i = 0; i < GammaProfile.Samples; i++)
        {
            int sample = Get(b, start + i * 4);
            Assert.InRange(sample, prev, 65536);
            prev = sample;
        }
        int mid = start + 4 * 2048;
        // With roll-off disabled the two gains only diverge near the lower limiter.
        int highlight = start + 4 * (int)Math.Round(GammaProfile.Encode(450) * 4095);
        Assert.True(Get(b, highlight) > Get(adjusted, highlight));
        if (!soft) Assert.Equal(Get(b, mid), Get(adjusted, mid));
        Assert.True(Get(b, mid) > Get(GammaProfile.Build(source, 200, settings with { Enabled = true, Gamma = 2.4 }), mid));
    }

    [Fact]
    public void OverlayKeepsGameCalibrationUntilFocusLeavesTheGame()
    {
        const int gamePid = 12345;
        var game = new RenoDXCommander.Overlay.ForegroundGame(10, gamePid, null, null);
        bool open = true;
        uint currentOwner = gamePid;
        (IntPtr Window, uint Pid) Focus(int window) => GammaService.ResolveFocus(window,
            h => open && h == 20 ? game : null,
            h => h == 10 ? currentOwner : h == 40 ? 999u : (uint)Environment.ProcessId);

        var d = new Display { Saved = new(new(true, EotfBoost: true)) };
        Assert.Equal("Active", d.Run());
        foreach (int window in new[] { 10, 20, 20, 10 })
        {
            var focus = Focus(window);
            Assert.Equal(((IntPtr)10, (uint)gamePid), focus);
            bool focused = focus.Window == game.Hwnd;
            Assert.Equal("Paused", d.Run(pause: focused, game: focused));
            Assert.Equal("My calibration.icc", d.Profile);
        }
        Assert.Equal(((IntPtr)40, 999u), Focus(40)); // Alt+Tab to another app
        Assert.Equal(default, Focus(30)); // RHI main window
        Assert.Equal("Active", d.Run());
        currentOwner = 0;
        Assert.Equal(default, Focus(20)); // Game exited
        currentOwner = 999;
        Assert.Equal(default, Focus(20)); // Reused HWND
        currentOwner = gamePid;
        open = false;
        Assert.Equal(default, Focus(20));
    }

    [Fact]
    public void DesktopOnlyBoostYieldsToAllGamesEvenWithAlwaysGammaOverride()
    {
        var d = new Display { Saved = new(new(EotfBoost: true, RestoreOnExit: false)) };
        Assert.Equal("Paused", d.Run(game: true));
        Assert.Equal(0, d.Installs);
        Assert.Equal("Active", d.Run());
        var first = d.Profile;
        Assert.True(d.Saved.Lease!.Boost);
        Assert.False(d.Saved.Lease.GammaEnabled);
        Assert.Equal("Paused", d.Run(game: true));
        Assert.Equal("My calibration.icc", d.Profile);
        Assert.Equal("Active", d.Run());
        Assert.Equal(first, d.Profile);
        Assert.Equal(1, d.Installs);
        Assert.Equal("Off", d.Run(exit: true));
        Assert.Equal("My calibration.icc", d.Profile);
    }

    [Fact]
    public void SdrGameKeepsOnlyGammaAndDesktopResumesBoth()
    {
        var d = new Display { Saved = new(new(true, EotfBoost: true)) };
        Assert.Equal("Active", d.Run());
        Assert.True(d.Saved.Lease!.Boost);
        Assert.Equal("GammaOnly", d.Run(game: true));
        Assert.True(d.Saved.Lease!.GammaEnabled);
        Assert.False(d.Saved.Lease.Boost);
        Assert.True(d.Saved.Options.EotfBoost);
        Assert.Equal("Paused", d.Run(pause: true, game: true));
        Assert.Equal("My calibration.icc", d.Profile);
        Assert.Equal("Active", d.Run());
        Assert.True(d.Saved.Lease!.Boost);
        d.Saved = d.Saved with { Options = d.Saved.Options with { BoostStrength = 75 } };
        d.Run();
        Assert.Equal(75, d.Saved.Lease!.Strength);
        d.Saved = d.Saved with { Options = d.Saved.Options with { EotfBoost = false } };
        Assert.Equal("Active", d.Run());
        Assert.False(d.Saved.Lease!.Boost);
        Assert.True(d.Saved.Lease.GammaEnabled);
    }

    [Fact]
    public void FocusBrightnessAndHdrChangesOnlyAffectSelectedDisplay()
    {
        var a = new Display();
        var b = new Display();
        Assert.Equal("HdrOff", a.Run(hdr: false));
        Assert.Equal("Active", a.Run());
        Assert.Equal("Active", b.Run());
        var first = a.Profile;
        Assert.Equal("Paused", a.Run(pause: true));
        Assert.Equal("My calibration.icc", a.Profile);
        Assert.Equal("Active", a.Run());
        Assert.Equal(first, a.Profile);
        Assert.Equal(1, a.Installs);
        a.Nits = 240;
        Assert.Equal("Active", a.Run());
        Assert.NotEqual(first, a.Profile);
        Assert.Equal(2, a.Installs);
        Assert.Equal("HdrOff", a.Run(false));
        Assert.Equal(2, a.Removes);
        Assert.Equal(0, b.Removes);
        Assert.Equal("My calibration.icc", a.Profile);
        Assert.Null(a.Saved.Lease);
    }

    [Fact]
    public void UnwritableRecoveryJournalPreventsInstall()
    {
        var d = new Display();
        Assert.Throws<IOException>(() => GammaEngine.Update(d, d.Saved, true, false, false, _ => throw new IOException()));
        Assert.Equal(0, d.Installs);
    }

    [Theory]
    [InlineData("Other.icc")]
    [InlineData("My calibration.icc")]
    public void ExternalSelectionWinsAcrossRepeatedChecks(string selected)
    {
        var d = new Display();
        d.Run();
        d.Profile = selected;
        Assert.Equal("ProfileChanged", d.Run());
        Assert.Equal("ProfileChanged", d.Run());
        Assert.Equal(selected, d.Profile);
        Assert.Equal(1, d.Installs);
    }

    [Fact]
    public void FailedInstallRollsBackAndRestoreFailureSurvivesRestart()
    {
        var d = new Display { InstallError = true };
        Assert.Throws<IOException>(() => d.Run());
        Assert.Equal("My calibration.icc", d.Profile);
        Assert.Null(d.Saved.Lease);
        d.InstallError = false;
        d.Run();
        d.RestoreError = true;
        Assert.Throws<IOException>(() => d.Run(exit: true));
        Assert.NotNull(d.Saved.Lease);
        var restart = new Display { Saved = d.Saved, Profile = d.Profile };
        Assert.Equal("Off", restart.Run(exit: true));
        Assert.Equal("My calibration.icc", restart.Profile);
        Assert.Null(restart.Saved.Lease);
    }

    [Fact]
    public void ExitOptOutStillHonoursManualDisable()
    {
        var d = new Display { Saved = new(new(true, RestoreOnExit: false)) };
        d.Run();
        Assert.Equal("Unchanged", d.Run(exit: true));
        Assert.NotNull(d.Saved.Lease);
        d.Saved = d.Saved with { Options = new(false) };
        Assert.Equal("Off", d.Run());
        Assert.Equal("My calibration.icc", d.Profile);
    }

    [Theory]
    [InlineData("Auto", true, true, true)]
    [InlineData("Auto", false, true, false)]
    [InlineData("Auto", true, false, false)]
    [InlineData("Always", true, true, false)]
    [InlineData("Never", false, false, true)]
    public void GameOverrides(string mode, bool hdr, bool auto, bool expected)
        => Assert.Equal(expected, GammaEngine.Pause(new(PauseForHdr: auto), mode, hdr));
}
