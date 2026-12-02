// INvidiaDriverUpdateService.cs -- NVIDIA driver update check, download and install (plan: docs/nvidia-driver-updates-plan.md).

namespace RenoDXCommander.Services;

/// <summary>Saved before RHI closes for a driver install (driver_install_pending.json).</summary>
public sealed class DriverInstallPending
{
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    public bool BackupMade { get; set; }
    /// <summary>The user picked Back up and install (even if there was nothing to back up, e.g. no driver).</summary>
    public bool BackupRequested { get; set; }
    public DateTime? BackupUtc { get; set; }
    public DateTime StartedUtc { get; set; }
}

/// <summary>Result of getting the installer ready to run.</summary>
public sealed record DriverPrepareResult(bool Ok, string? ExePath, string? WorkDir, string Error, bool NeedFullInstaller);

public interface INvidiaDriverUpdateService
{
    /// <summary>Installed driver version ("621.14"), the dev override when unlock.txt is present, or "" without NVIDIA / NVAPI.</summary>
    string InstalledVersion { get; }
    /// <summary>The newest driver the last lookup found for this card, or null.</summary>
    NvidiaDriverInfo? Latest { get; }
    /// <summary>Latest is strictly newer than the installed driver.</summary>
    bool UpdateAvailable { get; }
    /// <summary>True once a check found an NVIDIA adapter and a driver version.</summary>
    bool IsApplicable { get; }
    bool IsLaptop { get; }
    event Action? Changed;

    /// <summary>Looks up the newest driver (6 h cache unless force). Waits for NVAPI start-up first. Never throws.</summary>
    Task<NvidiaDriverInfo?> CheckAsync(bool force, CancellationToken ct);

    /// <summary>Downloads the installer to DriverDownloads\&lt;version&gt;\ and checks its signature. Null on failure/cancel (Error says why).</summary>
    Task<string?> DownloadAsync(NvidiaDriverInfo info, IProgress<(long Done, long Total)> progress, CancellationToken ct);
    string LastError { get; }

    /// <summary>Extracts and trims the package for a driver-only / component install.</summary>
    Task<DriverPrepareResult> PrepareComponentInstallAsync(string installerExe, string version, IReadOnlyCollection<string> components, CancellationToken ct);

    /// <summary>Starts the installer (ShellExecute, NVIDIA's UAC prompt). False when it didn't start (Error says why; cancelled = quiet).</summary>
    bool LaunchInstaller(string exePath, string? workDir, bool clean, out string error, out bool cancelled);

    /// <summary>True while an NVIDIA driver installer window is open.</summary>
    bool IsNvidiaInstallerRunning();

    DriverInstallPending? ReadPending();
    void WritePending(DriverInstallPending pending);
    void DeletePending();
    /// <summary>Removes the dev pretend-version file (called once an installer has started).</summary>
    void ClearDevVersion();

    /// <summary>Deletes DriverDownloads folders older than 7 days (or all, after a successful update).</summary>
    void CleanDownloads(bool all);
}
