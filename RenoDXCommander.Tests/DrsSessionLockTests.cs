using RenoDXCommander.Models;
using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>Smoke-tests concurrent access and verifies _sessionLock is never leaked or re-entered.</summary>
public class DrsSessionLockTests
{
    [Fact]
    public async Task ConcurrentEntrypoints_NeverLeakSessionLockOrDeadlock()
    {
        var svc = new DlssPresetService();
        Assert.Equal(1, DlssPresetService.SessionLockCurrentCount);

        var tasks = Enumerable.Range(0, 8).Select(i => Task.Run(async () =>
        {
            for (int j = 0; j < 20; j++)
            {
                svc.ApplyManifestProfileConfig(new RemoteManifest());
                svc.ForgetProfileName($"NonExistent_{i}_{j}");
                _ = svc.GetGlobalVSyncMode();
                _ = svc.GetGlobalPowerMode();
                _ = svc.GetShaderCacheSize();
                _ = svc.GetShaderPrecompile();
                _ = svc.GetGSyncMode();
                _ = svc.GetGlobalGSyncEnabled();
                _ = svc.GetGlobalFpsLimit();
                _ = svc.GetGlobalBackgroundFpsLimit();
                _ = svc.GetGlobalDmfgFrameCount();
                _ = svc.GetGlobalDmfgTargetFps();
                _ = svc.GetGSyncIndicator();
                _ = svc.GetPreferredRefreshRate();
                _ = svc.GetGlobalReBarEnableMode();
                _ = svc.GetGlobalReBarSizeLimit();
                _ = svc.GetGlobalVulkanPresentMethod();
                _ = svc.GetGlobalVulkanPresentMethodFlags();
                _ = svc.GetPowerManagementMode("Test", "");
                _ = svc.GetReBarEnableMode("Test", "");
                _ = svc.GetReBarSizeLimit("Test", "");
                _ = svc.EnsureProfileExists("Test", "");
                svc.PrimeProfileCache("Test", "");
                _ = svc.RestoreProfileDefaults("Test", "");
                svc.ResetGlobalProfile();
                _ = svc.ResetAllProfiles(Array.Empty<(string, string)>());
                _ = await svc.FetchNvApiSettingsAsync(timeoutMs: 2_000);
            }
        })).ToArray();

        await Task.WhenAll(tasks);
        Assert.Equal(1, DlssPresetService.SessionLockCurrentCount);
    }

    [Fact]
    public void SessionLock_IsInitializedAndFreeAfterExportImport()
    {
        var svc = new DlssPresetService();
        Assert.Empty(svc.ExportProfiles(Array.Empty<(string, string)>()));
        Assert.Equal(0, svc.ImportProfiles(new Dictionary<string, object>()));
        Assert.Equal(1, DlssPresetService.SessionLockCurrentCount);
    }
}
