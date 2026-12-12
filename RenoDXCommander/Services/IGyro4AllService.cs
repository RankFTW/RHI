using RenoDXCommander.Models;

namespace RenoDXCommander.Services;

/// <summary>Installs and manages Gyro4All (native gyro aiming mod, gfgerard/Gyro4All) per game.</summary>
public interface IGyro4AllService
{
    /// <summary>
    /// Downloads (or reuses the staged) verified zip and extracts it into the game's exe folder,
    /// overwriting an earlier install. <paramref name="dllName"/> is the name winmm.dll is written under.
    /// Throws <see cref="InvalidOperationException"/> / IOException with a user-readable message on failure.
    /// </summary>
    Task<Gyro4AllInstalledRecord> InstallAsync(string gameName, string installPath, string dllName, bool is32Bit,
        IProgress<(string message, double percent)>? progress = null, string? store = null);

    /// <summary>Deletes the proxy DLL and the Gyro4All folder (as upstream says) and removes the record.</summary>
    void Uninstall(string gameName, string installPath);

    /// <summary>Latest release version without the leading "v" (one ETag-cached API call, reused 5 minutes), or null.</summary>
    Task<string?> GetLatestVersionAsync();

    bool IsUpdateAvailable(string installedVersion, string latestVersion);

    /// <summary>The game's app-local MSVCP140 DLLs older than 14.40 (GyroLib crashes with them) and whether Windows' own copies are new enough.</summary>
    Gyro4AllRuntimeStatus CheckGameRuntimes(string installPath, bool is32Bit);

    /// <summary>Renames the old runtime DLLs to *.gyro4all-original (restored on uninstall). Returns how many; throws InvalidOperationException with a user-readable message.</summary>
    int RenameOldRuntimes(string installPath, bool is32Bit);

    /// <summary>Gyro4All's games list (GAMES.md, cached a day). Never throws; empty when unavailable.</summary>
    Task<IReadOnlyList<Gyro4AllGameEntry>> GetGamesListAsync();

    /// <summary>A Gyro4All copy in the folder found by its version info (any of the install names), or null.</summary>
    Gyro4AllManualInstall? FindManualInstall(string installPath);

    /// <summary>Records a hand-installed copy as RHI's (no files change), so RHI updates and uninstalls it.</summary>
    Gyro4AllInstalledRecord AdoptManualInstall(string gameName, string installPath, bool is32Bit, string? store);

    /// <summary>Where Gyro4All.log is and when the mod last wrote it.</summary>
    Gyro4AllLogStatus ReadLogStatus(string installPath);

    /// <summary>Moves RHI's copy to another install name (winmm.dll / version.dll / gyro4all.asi).</summary>
    Gyro4AllInstalledRecord SwitchDllName(string gameName, string installPath, string newName);

    List<Gyro4AllInstalledRecord> GetRecords();

    /// <summary>Forgets the install record (the files are already gone); nothing on disk is touched.</summary>
    void RemoveRecord(string gameName, string installPath);

    int RepointRecords(string gameName, string oldPath, string newPath);
    int RenameRecords(string oldName, string newName, string? installPath = null);
}

/// <summary>Result of <see cref="IGyro4AllService.CheckGameRuntimes"/>.</summary>
public sealed record Gyro4AllRuntimeStatus(IReadOnlyList<(string Name, string Version)> Old, bool SystemOk, string? SystemVersion);
