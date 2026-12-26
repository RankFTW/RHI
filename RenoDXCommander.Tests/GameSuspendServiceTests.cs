using System.Diagnostics;
using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public class GameSuspendServiceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _stateFile;

    public GameSuspendServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"rhi_suspend_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _stateFile = Path.Combine(_tempDir, "suspended_games.json");
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true); }
        catch (IOException) { }
    }

    [Theory]
    [InlineData("RHI", true)]
    [InlineData("RTSS.exe", true)]
    [InlineData("LosslessScaling", true)]
    [InlineData("steam", true)]
    [InlineData("MSIAfterburner", true)]
    [InlineData("Cyberpunk2077", false)]
    [InlineData("eldenring.exe", false)]
    [InlineData("", true)]
    public void IsProtectedProcessName_ProtectsOverlaysAndLaunchers(string name, bool expected)
    {
        Assert.Equal(expected, GameSuspendService.IsProtectedProcessName(name));
    }

    [Fact]
    public void IsSameProcess_MatchesCurrentProcessStartTime()
    {
        using var me = Process.GetCurrentProcess();
        long ticks = me.StartTime.ToUniversalTime().Ticks;
        Assert.True(GameSuspendService.IsSameProcess(me.Id, ticks));
        Assert.False(GameSuspendService.IsSameProcess(me.Id, ticks + 12345));
        Assert.False(GameSuspendService.IsSameProcess(-1, ticks));
    }

    [Fact]
    public void StateFile_RoundTripsAndClearsOnExit()
    {
        var svc = new GameSuspendService(_stateFile);
        var entry = new SuspendedGameEntry(
            "Cyberpunk 2077|Steam",
            "Cyberpunk 2077",
            "Steam",
            DateTime.UtcNow,
            new List<SuspendedProcessInfo> { new(999999, 639000000000000000L) },
            new List<long> { 0x12345 });

        svc.SaveEntriesForTest(new[] { entry });
        Assert.True(svc.IsSuspended("Cyberpunk 2077|Steam"));
        Assert.True(File.Exists(_stateFile));

        var loaded = svc.LoadStateFromDisk();
        Assert.Single(loaded);
        Assert.Equal("Cyberpunk 2077", loaded[0].GameName);
        Assert.Equal(999999, loaded[0].Processes[0].Pid);

        svc.ClearIfExited("Cyberpunk 2077|Steam");
        Assert.False(svc.IsSuspended("Cyberpunk 2077|Steam"));
        Assert.False(File.Exists(_stateFile));
    }

    [Fact]
    public void Suspend_EnforcesTwoSuspendedGamesLimit()
    {
        var svc = new GameSuspendService(_stateFile);
        var e1 = new SuspendedGameEntry(
            "Avowed|Steam", "Avowed", "Steam", DateTime.UtcNow,
            new List<SuspendedProcessInfo> { new(999997, 639000000000000000L) }, new List<long>());
        var e2 = new SuspendedGameEntry(
            "Borderlands 4|Steam", "Borderlands 4", "Steam", DateTime.UtcNow,
            new List<SuspendedProcessInfo> { new(999998, 639000000000000000L) }, new List<long>());

        svc.SaveEntriesForTest(new[] { e1, e2 });

        var res = svc.Suspend("Vahrin|Steam", "Vahrin", "Steam", new[] { 999999 }, null);
        Assert.False(res.Success);
        Assert.Contains("Up to 2 games", res.Error ?? "");
    }

    [Fact]
    public void DeriveDefaultQuickSwitchHotkey_AddsCtrlToOverlayHotkey()
    {
        // Default overlay hotkey: Alt + ` ("192,0,0,1") → Ctrl + Alt + ` ("192,0,1,1" in vk,shift,ctrl,alt)
        var derived = RenoDXCommander.ViewModels.SettingsViewModel.DeriveDefaultQuickSwitchHotkey(
            RenoDXCommander.ViewModels.SettingsViewModel.DefaultRhiOverlayHotkey);
        var (vk, shift, ctrl, alt) = HotkeyManager.ParseHotkeyString(derived);
        Assert.Equal(192, vk);
        Assert.True(ctrl);
        Assert.True(alt);
        Assert.False(shift);

        // If overlay already uses Ctrl (e.g. Ctrl + `), adds Shift so it never collides
        var ctrlOverlay = HotkeyManager.BuildHotkeyString(192, shift: false, ctrl: true, alt: false);
        var derived2 = RenoDXCommander.ViewModels.SettingsViewModel.DeriveDefaultQuickSwitchHotkey(ctrlOverlay);
        var (_, shift2, ctrl2, _) = HotkeyManager.ParseHotkeyString(derived2);
        Assert.True(ctrl2);
        Assert.True(shift2);
    }
}
