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

    List<Gyro4AllInstalledRecord> GetRecords();
    int RepointRecords(string gameName, string oldPath, string newPath);
    int RenameRecords(string oldName, string newName, string? installPath = null);
}
