using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public class DriverUpdateBannerRefreshTests
{
    private sealed class FakeDriverUpdateService(bool updateAvailable, NvidiaDriverInfo? latest) : INvidiaDriverUpdateService
    {
        public string InstalledVersion => "621.35";
        public NvidiaDriverInfo? Latest => latest;
        public bool UpdateAvailable => updateAvailable;
        public bool IsApplicable => true;
        public bool IsLaptop => false;
        public string LastError => "";
        public event Action? Changed { add { } remove { } }
        public Task<NvidiaDriverInfo?> CheckAsync(bool force, CancellationToken ct) => Task.FromResult(latest);
        public Task<string?> DownloadAsync(NvidiaDriverInfo info, IProgress<(long Done, long Total)> progress, CancellationToken ct) => Task.FromResult<string?>(null);
        public Task<DriverPrepareResult> PrepareComponentInstallAsync(string installerExe, string version, IReadOnlyCollection<string> components, CancellationToken ct)
            => Task.FromResult(new DriverPrepareResult(false, null, null, "", false));
        public bool LaunchInstaller(string exePath, string? workDir, bool clean, out string error, out bool cancelled)
        { error = ""; cancelled = false; return false; }
        public bool IsNvidiaInstallerRunning() => false;
        public DriverInstallPending? ReadPending() => null;
        public void WritePending(DriverInstallPending pending) { }
        public void DeletePending() { }
        public void ClearDevVersion() { }
        public void CleanDownloads(bool all) { }
    }

    [Fact]
    public void SnapshotDriverUpdateState_HandlesNullNoUpdateAndUpdateAvailable()
    {
        Assert.Equal((false, null, null), DetailPanelBuilder.SnapshotDriverUpdateState(null));

        var none = new FakeDriverUpdateService(false, null);
        Assert.Equal((false, null, null), DetailPanelBuilder.SnapshotDriverUpdateState(none));

        var info = new NvidiaDriverInfo("621.47", null, "https://example.com/dl", "https://example.com/notes", 0, false, true);
        var available = new FakeDriverUpdateService(true, info);
        Assert.Equal((true, "621.47", "https://example.com/notes"), DetailPanelBuilder.SnapshotDriverUpdateState(available));
    }

    [Fact]
    public void ShouldRefreshDriverUpdate_SkipsDuplicateStateAndDetectsAllTransitions()
    {
        var empty = (false, (string?)null, (string?)null);
        var v1 = (true, (string?)"621.47", (string?)"https://example.com/notes-1");
        var v1Same = (true, (string?)"621.47", (string?)"https://example.com/notes-1");
        var v1NewUrl = (true, (string?)"621.47", (string?)"https://example.com/notes-2");
        var v2 = (true, (string?)"622.00", (string?)"https://example.com/notes-1");

        Assert.True(DetailPanelBuilder.ShouldRefreshDriverUpdate(null, empty));
        Assert.False(DetailPanelBuilder.ShouldRefreshDriverUpdate(empty, empty));
        Assert.True(DetailPanelBuilder.ShouldRefreshDriverUpdate(empty, v1));
        Assert.False(DetailPanelBuilder.ShouldRefreshDriverUpdate(v1, v1Same));
        Assert.True(DetailPanelBuilder.ShouldRefreshDriverUpdate(v1, v1NewUrl));
        Assert.True(DetailPanelBuilder.ShouldRefreshDriverUpdate(v1, v2));
        Assert.True(DetailPanelBuilder.ShouldRefreshDriverUpdate(v1, empty));
    }
}
