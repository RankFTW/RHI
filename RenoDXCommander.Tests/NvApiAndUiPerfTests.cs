using RenoDXCommander.Collections;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Xunit;

namespace RenoDXCommander.Tests;

public class NvApiAndUiPerfTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"rhi_pr4_tests_{Guid.NewGuid():N}");

    public NvApiAndUiPerfTests()
    {
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Fact]
    public void SafeJsonFile_SkipsWriteWhenByteIdentical_AndWritesWhenChanged()
    {
        var path = Path.Combine(_tempDir, "settings.json");
        var initial = new Dictionary<string, string> { ["a"] = "1", ["b"] = "2" };
        Assert.True(SafeJsonFile.Write(path, initial, "test"));
        Assert.True(SafeJsonFile.Write(path, initial, "test")); // ensures .bak exists
        Assert.True(File.Exists(path + ".bak"));
        var stamp = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(path, stamp);

        // Identical content skips write + fsync completely once .bak exists.
        Assert.True(SafeJsonFile.Write(path, initial, "test"));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(path));

        // Changed content updates disk and creates .bak.
        var changed = new Dictionary<string, string> { ["a"] = "1", ["b"] = "3" };
        Assert.True(SafeJsonFile.Write(path, changed, "test"));
        Assert.NotEqual(stamp, File.GetLastWriteTimeUtc(path));
        Assert.True(File.Exists(path + ".bak"));
        Assert.Contains("\"2\"", File.ReadAllText(path + ".bak"));
        Assert.Contains("\"3\"", File.ReadAllText(path));
    }

    [Fact]
    public void FilterViewModel_UpdateCounts_ComputesAllCountsInOnePassWithoutDuplicateNotifications()
    {
        var filter = new FilterViewModel();
        var cards = new List<GameCardViewModel>
        {
            new() { GameName = "A", RsStatus = GameStatus.Installed, IsFavourite = true },
            new() { GameName = "B", RsStatus = GameStatus.UpdateAvailable, IsHidden = true },
            new() { GameName = "C", RsStatus = GameStatus.NotInstalled, IsFavourite = true, IsHidden = true },
            new() { GameName = "D", RsStatus = GameStatus.NotInstalled },
        };
        var displayed = new BatchObservableCollection<GameCardViewModel>();
        displayed.ReplaceAll(cards);
        filter.SetAllCards(cards);
        filter.Initialize(displayed);

        var events = new List<string>();
        filter.PropertyChanged += (_, e) => { if (e.PropertyName != null) events.Add(e.PropertyName); };

        filter.UpdateCounts();

        Assert.Equal(2, filter.InstalledCount);
        Assert.Equal(2, filter.HiddenCount);
        Assert.Equal(2, filter.FavouriteCount);
        Assert.Equal(4, filter.TotalGames);
        Assert.Equal(events.Distinct().Count(), events.Count);
    }

    [Fact]
    public void UpdateLogService_ReusesSingleDebounceTimer_AndDisposesCleanly()
    {
        using var svc = new UpdateLogService();
        svc.Record(new UpdateLogEntry { Timestamp = DateTime.UtcNow, Category = "Test", ComponentName = "Comp1", OldVersion = "1", NewVersion = "2" });
        svc.Record(new UpdateLogEntry { Timestamp = DateTime.UtcNow, Category = "Test", ComponentName = "Comp2", OldVersion = "1", NewVersion = "2" });
        svc.Record(new UpdateLogEntry { Timestamp = DateTime.UtcNow, Category = "Test", ComponentName = "Comp3", OldVersion = "1", NewVersion = "2" });
        Assert.Equal(1, svc.DebounceTimerCreateCountForTests);
        svc.Dispose();
        // Safe after dispose
        svc.Record(new UpdateLogEntry { Timestamp = DateTime.UtcNow, Category = "Test", ComponentName = "Comp4", OldVersion = "1", NewVersion = "2" });
        Assert.Equal(1, svc.DebounceTimerCreateCountForTests);
    }

    [Fact]
    public void GpuInfoService_EmptyAdapterCache_Uses60SecondTtl()
    {
        var now = DateTime.UtcNow;
        Assert.False(GpuInfoService.ShouldReuseEmptyAdapterCache(0, now.Ticks));
        Assert.True(GpuInfoService.ShouldReuseEmptyAdapterCache(now.AddSeconds(-30).Ticks, now.Ticks));
        Assert.False(GpuInfoService.ShouldReuseEmptyAdapterCache(now.AddSeconds(-60).Ticks, now.Ticks));
        Assert.False(GpuInfoService.ShouldReuseEmptyAdapterCache(now.AddSeconds(-120).Ticks, now.Ticks));
    }

    [Theory]
    [InlineData(".addon64", true)]
    [InlineData(".ADDON32", true)]
    [InlineData(".zip", true)]
    [InlineData(".7z", true)]
    [InlineData(".rar", true)]
    [InlineData(".tmp", false)]
    [InlineData(".crdownload", false)]
    [InlineData(".png", false)]
    [InlineData("", false)]
    public void AddonFileWatcher_IsWatchedExtension_FastRejectsUnrelatedFiles(string ext, bool expected)
    {
        Assert.Equal(expected, AddonFileWatcher.IsWatchedExtension(ext));
    }

    [Fact]
    public void DlssPresetService_GlobalSettingsCache_InvalidatesCleanly()
    {
        using var svc = new DlssPresetService();
        Assert.False(svc.HasCachedGlobalSettingsForTests);
        svc.SeedGlobalSettingsCacheForTests(new DlssPresetService.GlobalSettingsCache(
            VSyncMode: 1, PowerMode: 5, ReBarSizeLimit: 0x40000000UL, ReBarEnableMode: 2,
            FpsLimit: 120, BackgroundFpsLimit: 30, VulkanPresentMethod: 1,
            LodBias: -4, AnisoLevel: 16, TextureQuality: 0));
        Assert.True(svc.HasCachedGlobalSettingsForTests);
        svc.InvalidateGlobalSettingsCache();
        Assert.False(svc.HasCachedGlobalSettingsForTests);
    }

    [Fact]
    public void DriverUpdateSlot_SnapshotState_DetectsChanges()
    {
        var initial = DetailPanelBuilder.SnapshotDriverUpdateState(null);
        Assert.Equal((false, (string?)null, (string?)null), initial);
        Assert.False(DetailPanelBuilder.ShouldRefreshDriverUpdate(initial, initial));
        Assert.True(DetailPanelBuilder.ShouldRefreshDriverUpdate(initial, (true, "621.47", "https://example.invalid")));
    }
}
