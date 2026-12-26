using RenoDXCommander.Overlay;
using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>Covers Quick Switch VRAM eviction rollback and anti-cheat guards on suspend/pause.</summary>
public class GameSuspendRollbackTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rhi-suspend-rollback-" + Guid.NewGuid().ToString("N"));

    public GameSuspendRollbackTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { /* temp cleanup */ }
    }

    [Fact]
    public void RollbackEvictedPids_TotalFailure_ResumesEveryAttemptedPid()
    {
        var resumed = new List<int>();
        var result = GameSuspendService.RollbackEvictedPids(
            new[] { 101, 202, 101 },
            new HashSet<int>(),
            pid => { resumed.Add(pid); return "OK"; });

        Assert.Equal(new[] { 101, 202 }, resumed);
        Assert.Equal(new[] { 101, 202 }, result);
    }

    [Fact]
    public void RollbackEvictedPids_PartialFailure_ResumesOnlyUnfrozenSiblings()
    {
        var resumed = new List<int>();
        var result = GameSuspendService.RollbackEvictedPids(
            new[] { 101, 202, 303 },
            new HashSet<int> { 101, 303 },
            pid => { resumed.Add(pid); return "OK"; });

        Assert.Equal(new[] { 202 }, resumed);
        Assert.Equal(new[] { 202 }, result);
    }

    [Fact]
    public void RollbackEvictedPids_AllFrozen_DoesNotResumeAnyPid()
    {
        var resumed = new List<int>();
        var result = GameSuspendService.RollbackEvictedPids(
            new[] { 101, 202 },
            new HashSet<int> { 101, 202 },
            pid => { resumed.Add(pid); return "OK"; });

        Assert.Empty(resumed);
        Assert.Empty(result);
    }

    [Fact]
    public void AntiCheatGuards_DetectEacAndBattlEyeAndFlags()
    {
        var eacDir = Path.Combine(_root, "eac-game");
        Directory.CreateDirectory(Path.Combine(eacDir, "EasyAntiCheat"));
        File.WriteAllText(Path.Combine(eacDir, "EasyAntiCheat", "EasyAntiCheat_EOS.exe"), "");

        var beDir = Path.Combine(_root, "be-game");
        Directory.CreateDirectory(Path.Combine(beDir, "BattlEye"));
        File.WriteAllText(Path.Combine(beDir, "BattlEye", "BEService.exe"), "");

        var cleanDir = Path.Combine(_root, "clean-game");
        Directory.CreateDirectory(cleanDir);

        Assert.Equal(AntiCheatDetector.EasyAntiCheat, GameSuspendService.DetectAntiCheatForDirectory(eacDir, null));
        Assert.Equal(AntiCheatDetector.BattlEye, GameSuspendService.DetectAntiCheatForDirectory(beDir, null));
        Assert.Null(GameSuspendService.DetectAntiCheatForDirectory(cleanDir, null));

        Assert.True(GamePauser.IsBlockedByAntiCheat(isVacProtected: true, isDxvkBlacklisted: false, cleanDir, null));
        Assert.True(GamePauser.IsBlockedByAntiCheat(isVacProtected: false, isDxvkBlacklisted: true, cleanDir, null));
        Assert.True(GamePauser.IsBlockedByAntiCheat(isVacProtected: false, isDxvkBlacklisted: false, eacDir, null));
        Assert.True(GamePauser.IsBlockedByAntiCheat(isVacProtected: false, isDxvkBlacklisted: false, beDir, null));
        Assert.False(GamePauser.IsBlockedByAntiCheat(isVacProtected: false, isDxvkBlacklisted: false, cleanDir, null));
    }
}
