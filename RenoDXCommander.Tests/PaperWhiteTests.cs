using System.Text.Json;
using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public class PaperWhiteTests
{
    private sealed class Display : IWhiteDisplay
    {
        public uint Raw = 2538;
        public int Writes;
        public bool Ignore, FailAfterWrite;
        public GammaEntry Saved = new(new(FollowWindows: false, PaperWhite: 160));

        public uint ReadLevel() => Raw;
        public void WriteLevel(uint expected, uint desired)
        {
            Assert.Equal(expected, Raw);
            Assert.Equal(desired, Saved.White!.Pending);
            Writes++;
            if (!Ignore) Raw = desired;
            if (FailAfterWrite) throw new IOException();
        }

        public (string State, double Nits) Run(bool hdr = true, bool exiting = false, bool resuming = false)
            => PaperWhiteEngine.Update(this, Saved, hdr, exiting, e =>
                Saved = JsonSerializer.Deserialize<GammaEntry>(JsonSerializer.Serialize(e))!, resuming);
    }

    [Theory]
    [InlineData(80, 1000)]
    [InlineData(203, 2538)]
    [InlineData(480, 6000)]
    public void Units(int nits, int level) => Assert.Equal((uint)level, PaperWhiteEngine.ToLevel(nits));

    [Fact]
    public void LegacyPreferencesFollowWindowsWithoutWriting()
    {
        var old = JsonSerializer.Deserialize<GammaOptions>("""{"Enabled":true,"EotfBoost":true}""")!;
        var d = new Display { Saved = new(old) };
        Assert.True(old.FollowWindows);
        Assert.Equal(203, old.PaperWhite);
        Assert.Equal("Windows", d.Run().State);
        Assert.Equal(0, d.Writes);
    }

    [Fact]
    public void IndependentOfIccAndExactRestoreAcrossMultipleEdits()
    {
        var d = new Display();
        Assert.False(d.Saved.Options.AnyEnabled);
        Assert.True(d.Saved.NeedsWork);
        Assert.Equal("HdrOff", d.Run(hdr: false).State);
        Assert.Equal(0, d.Writes);
        Assert.Equal(("Manual", 160d), d.Run());
        d.Run();
        Assert.Equal(1, d.Writes);
        d.Saved = d.Saved with { Options = d.Saved.Options with { PaperWhite = 300 } };
        Assert.Equal(300, d.Run().Nits);
        Assert.Equal(2538u, d.Saved.White!.Original);
        d.Saved = d.Saved with { Options = d.Saved.Options with { FollowWindows = true } };
        Assert.Equal("RestorePending", d.Run(hdr: false).State);
        Assert.Equal("Windows", d.Run().State);
        Assert.Equal(2538u, d.Raw);
        Assert.Null(d.Saved.White);
        Assert.False(d.Saved.NeedsWork);
    }

    [Fact]
    public void WindowsSliderWinsEvenOnExit()
    {
        var d = new Display();
        d.Run();
        d.Raw = 4111;
        Assert.Equal("ExternalChange", d.Run(exiting: true).State);
        Assert.True(d.Saved.Options.FollowWindows);
        Assert.Null(d.Saved.White);
        d.Run();
        Assert.Equal(4111u, d.Raw);
        Assert.Equal(1, d.Writes);
    }

    [Fact]
    public void ExitRestoresAndNextLaunchReapplies()
    {
        var d = new Display();
        d.Run();
        d.Run(exiting: true);
        Assert.Equal(2538u, d.Raw);
        Assert.False(d.Saved.Options.FollowWindows);
        Assert.Null(d.Saved.White);
        Assert.Equal(160, d.Run().Nits);
    }

    [Fact]
    public void NoWriteWithoutJournalAndSilentWindowsFailureIsDetected()
    {
        var d = new Display { Ignore = true };
        Assert.Throws<IOException>(() => PaperWhiteEngine.Update(d, d.Saved, true, false, _ => throw new IOException()));
        Assert.Equal(0, d.Writes);
        Assert.Throws<IOException>(() => d.Run());
        Assert.Equal(2538u, d.Raw);
        Assert.Equal(2000u, d.Saved.White!.Pending);
        d.Run(exiting: true);
        Assert.Null(d.Saved.White);
    }

    [Theory]
    [InlineData(3750, 1)] // Windows restored 300 nits.
    [InlineData(1750, 0)] // The previous 140-nit override is still active.
    public void InterruptedShutdownResumesManualWhite(uint raw, int writes)
    {
        var d = new Display { Raw = 3750, Saved = new(new(FollowWindows: false, PaperWhite: 140)) };
        d.Run();
        var restart = new Display { Raw = raw, Saved = d.Saved };
        Assert.Equal(("Manual", 140d), restart.Run(resuming: true));
        Assert.Equal(writes, restart.Writes);
        Assert.False(restart.Saved.Options.FollowWindows);
        restart.Run(exiting: true);
        Assert.Equal(3750u, restart.Raw);
    }

    [Theory]
    [InlineData(true, 4111)]
    [InlineData(false, 2538)]
    public void UnexpectedStartupLevelOrLiveSliderChangeWins(bool resuming, uint raw)
    {
        var d = new Display();
        d.Run();
        d.Raw = raw;
        Assert.Equal("ExternalChange", d.Run(resuming: resuming).State);
        Assert.True(d.Saved.Options.FollowWindows);
        Assert.Equal(1, d.Writes);
    }

    [Fact]
    public void InterruptedSecondWriteRecoversTheFirstBaseline()
    {
        var d = new Display();
        d.Run();
        d.Saved = d.Saved with { Options = d.Saved.Options with { PaperWhite = 240 } };
        d.FailAfterWrite = true;
        Assert.Throws<IOException>(() => d.Run());
        Assert.Equal(3000u, d.Raw);
        var restart = new Display { Raw = d.Raw, Saved = d.Saved with { Options = d.Saved.Options with { FollowWindows = true } } };
        restart.Run();
        Assert.Equal(2538u, restart.Raw);
        Assert.Null(restart.Saved.White);
    }
}
