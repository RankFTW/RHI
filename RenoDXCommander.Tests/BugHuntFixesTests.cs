// Regression tests for the bugs found in the December 2026 bug hunt (v2.9.7.2).
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Xunit;

namespace RenoDXCommander.Tests;

public class BugHuntFixesTests
{
    /// <summary>Saving edits the saved dictionary, so a setting that was cleared must not come back on the next start.</summary>
    [Fact]
    public void ClearedSettings_StayClearedAfterARestart()
    {
        var vm = new SettingsViewModel
        {
            AddonWatchFolder = @"D:\Mods", ResolutionTarget = "3840x2160",
            HdrTargetDisplays = new() { 4355 }, ResTargetDisplays = new() { 4355 }, RecentLaunches = new() { "TUNIC" },
            DefaultDlssVersion = "310.9.16", DefaultDlssdVersion = "310.9.16", DefaultDlssgVersion = "310.9.16",
            DefaultDlssnrVersion = "310.9.16", DefaultStreamlineVersion = "2.9.0",
            DefaultSrPreset = 13, DefaultRrPreset = 6, DefaultFgPreset = 2, DefaultNrPreset = 1,
            DigitalVibranceSettings = new() { ["1"] = 60 },
        };
        var saved = new Dictionary<string, string>();
        vm.SaveSettingsToDict(saved);

        vm.AddonWatchFolder = vm.ResolutionTarget = "";
        vm.HdrTargetDisplays = new(); vm.ResTargetDisplays = new(); vm.RecentLaunches = new();
        vm.DefaultDlssVersion = vm.DefaultDlssdVersion = vm.DefaultDlssgVersion = vm.DefaultDlssnrVersion = vm.DefaultStreamlineVersion = "";
        vm.DefaultSrPreset = vm.DefaultRrPreset = vm.DefaultFgPreset = vm.DefaultNrPreset = 0;
        vm.DigitalVibranceSettings = new();
        vm.SaveSettingsToDict(saved);

        var restarted = new SettingsViewModel();
        restarted.LoadSettingsFromDict(saved);
        Assert.Equal("", restarted.AddonWatchFolder);
        Assert.Equal("", restarted.ResolutionTarget);
        Assert.Empty(restarted.HdrTargetDisplays);
        Assert.Empty(restarted.ResTargetDisplays);
        Assert.Empty(restarted.RecentLaunches);
        Assert.Empty(restarted.DigitalVibranceSettings);
        Assert.All(new[] { restarted.DefaultDlssVersion, restarted.DefaultDlssdVersion, restarted.DefaultDlssgVersion,
            restarted.DefaultDlssnrVersion, restarted.DefaultStreamlineVersion }, v => Assert.True(string.IsNullOrEmpty(v)));
        Assert.All(new[] { restarted.DefaultSrPreset, restarted.DefaultRrPreset, restarted.DefaultFgPreset, restarted.DefaultNrPreset },
            v => Assert.Equal(0u, v));
    }

    /// <summary>Automatic backups keep the newest 5; backups the user made are never deleted.</summary>
    [Fact]
    public void AutomaticBackups_NeverDeleteTheUsersOwn()
    {
        var dir = Directory.CreateTempSubdirectory("rhi-backups-").FullName;
        try
        {
            void Make(string name, int daysOld)
            {
                var f = Path.Combine(dir, name + BackupArchive.Extension);
                File.WriteAllText(f, "x");
                File.SetLastWriteTimeUtc(f, new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc).AddDays(-daysOld));
            }
            Make("RHI-backup-20260101-1200", 300);
            for (int i = 0; i < 7; i++) Make($"RHI-backup-auto-2026121{i}-1200", 10 - i);
            MainViewModel.PruneOldBackups(dir);
            Assert.True(File.Exists(Path.Combine(dir, "RHI-backup-20260101-1200" + BackupArchive.Extension)));
            Assert.Equal(new[] { 2, 3, 4, 5, 6 }.Select(i => $"RHI-backup-auto-2026121{i}-1200" + BackupArchive.Extension),
                Directory.GetFiles(dir, "RHI-backup-auto-*").Select(f => Path.GetFileName(f)!).Order());
        }
        finally { Directory.Delete(dir, recursive: true); }
    }
}
