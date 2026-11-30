using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>Release ordering and the "never go back on its own" rule for update checks (PulledReleases).</summary>
public class PulledReleasesTests : IDisposable
{
    public PulledReleasesTests() => PulledReleases.ResetForTests();
    public void Dispose() => PulledReleases.ResetForTests();

    // ── ReleaseVersions ──────────────────────────────────────────────────────

    [Theory]
    [InlineData("2.4.0", "2.5.0", -1)]
    [InlineData("v2.5.0", "2.4.0", 1)]
    [InlineData("v2.5.0", "2.5.0", 0)]
    [InlineData("2.5", "2.5.0", 0)]
    [InlineData("0.10.0", "0.9.8", 1)]
    [InlineData("FrameWarp-2.5.0", "FrameWarp-2.4.0", 1)]
    [InlineData("Release 1.2", "v1.10", -1)]
    [InlineData("20260813", "20260901", -1)]
    [InlineData("nightly-20260813", "nightly-20260812", 1)]
    [InlineData("2.5.0-beta1", "2.5.0", -1)]
    [InlineData("2.5.0", "2.5.0-rc1", 1)]
    [InlineData("2.5.0-beta1", "2.5.0-Beta1", 0)]
    [InlineData("2.6.0-beta1", "2.5.0", 1)]
    public void Compare_KnownOrder(string a, string b, int expected) =>
        Assert.Equal(expected, ReleaseVersions.Compare(a, b));

    [Theory]
    [InlineData("a1b2c3d", "2.4.0")]          // commit hash
    [InlineData("latest", "2.4.0")]
    [InlineData("", "2.4.0")]
    [InlineData(null, "2.4.0")]
    [InlineData("2.5.0-beta1", "2.5.0-rc1")]  // two different pre-release suffixes
    [InlineData("#12", "13")]
    public void Compare_Unknown_IsNull(string? a, string b) =>
        Assert.Null(ReleaseVersions.Compare(a, b));

    [Fact]
    public void IsOlder_OnlyWhenKnown()
    {
        Assert.True(ReleaseVersions.IsOlder("2.4.0", "2.5.0"));
        Assert.False(ReleaseVersions.IsOlder("2.5.0", "2.4.0"));
        Assert.False(ReleaseVersions.IsOlder("abc1234", "2.5.0"));
    }

    // ── PulledReleases ───────────────────────────────────────────────────────

    [Fact]
    public void Holds_OlderLatest_StaysAndIsListedOnce()
    {
        int detected = 0;
        void OnDetected(PulledRelease _) => detected++;
        PulledReleases.Detected += OnDetected;
        try
        {
            Assert.True(PulledReleases.Holds("FrameWarp", "2.5.0", "2.4.0"));
            Assert.True(PulledReleases.Holds("FrameWarp", "2.5.0", "2.4.0"));
            var p = Assert.Single(PulledReleases.Active);
            Assert.Equal(("FrameWarp", "2.5.0", "2.4.0"), (p.Component, p.Current, p.Latest));
            Assert.Equal(1, detected);
        }
        finally { PulledReleases.Detected -= OnDetected; }
    }

    [Theory]
    [InlineData("2.4.0", "2.5.0")]   // newer: a normal update
    [InlineData("2.5.0", "2.5.0")]
    [InlineData("abc1234", "def5678")] // can't tell: behaves as before
    [InlineData(null, "2.5.0")]
    public void Holds_NotOlder_DoesNotHold(string? current, string latest)
    {
        Assert.False(PulledReleases.Holds("X", current, latest));
        Assert.Empty(PulledReleases.Active);
    }

    [Fact]
    public void RollBack_LetsTheOlderReleaseThrough_ThenClears()
    {
        PulledRelease? requested = null;
        void OnRollBack(PulledRelease p) => requested = p;
        PulledReleases.RollBackRequested += OnRollBack;
        try
        {
            PulledReleases.Holds("FrameWarp", "2.5.0", "2.4.0");
            PulledReleases.RollBack("FrameWarp");
            Assert.Equal("2.4.0", requested?.Latest);
            Assert.Empty(PulledReleases.Active);
            Assert.False(PulledReleases.Holds("FrameWarp", "2.5.0", "2.4.0"));
            // Once 2.4.0 is staged the decision is finished; a later pull asks again
            Assert.False(PulledReleases.Holds("FrameWarp", "2.4.0", "2.4.0"));
            Assert.True(PulledReleases.Holds("FrameWarp", "2.5.0", "2.4.0"));
        }
        finally { PulledReleases.RollBackRequested -= OnRollBack; }
    }

    [Fact]
    public void Keep_StaysQuietly_UntilTheAuthorsLatestChanges()
    {
        PulledReleases.Holds("FrameWarp", "2.5.0", "2.4.0");
        PulledReleases.Keep("FrameWarp");
        Assert.Empty(PulledReleases.Active);
        Assert.True(PulledReleases.Holds("FrameWarp", "2.5.0", "2.4.0"));
        Assert.Empty(PulledReleases.Active);

        // A different older latest asks again; a newer one is a normal update
        Assert.True(PulledReleases.Holds("FrameWarp", "2.5.0", "2.3.0"));
        Assert.Single(PulledReleases.Active);
        Assert.False(PulledReleases.Holds("FrameWarp", "2.5.0", "2.6.0"));
        Assert.Empty(PulledReleases.Active);
    }

    [Fact]
    public void Decisions_PersistAcrossLoads()
    {
        var path = Path.Combine(Path.GetTempPath(), $"rhi_pulled_{Guid.NewGuid():N}.json");
        try
        {
            PulledReleases.StorePath = path;
            PulledReleases.Holds("URTI", "1.3.0", "1.2.0");
            PulledReleases.Keep("URTI");
            Assert.True(File.Exists(path));

            PulledReleases.ResetForTests();
            PulledReleases.StorePath = path;
            Assert.True(PulledReleases.Holds("URTI", "1.3.0", "1.2.0"));
            Assert.Empty(PulledReleases.Active); // still kept, no notice
        }
        finally
        {
            PulledReleases.ResetForTests();
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
