using RenoDXCommander.Models;

namespace RenoDXCommander.Services;

/// <summary>
/// Installs and manages ReShade for each game.
/// </summary>
public interface IAuxInstallService
{
    Task<AuxInstalledRecord> InstallReShadeAsync(
        string gameName,
        string installPath,
        string? shaderModeOverride = null,
        bool use32Bit = false,
        string? filenameOverride = null,
        IEnumerable<string>? selectedPackIds = null,
        IProgress<(string message, double percent)>? progress = null,
        string? screenshotSavePath = null,
        bool useNormalReShade = false,
        string? overlayHotkey = null,
        string? screenshotHotkey = null,
        string? channel = null,
        string? store = null,
        bool mergeIni = true);

    /// <summary>The file name ReShade will be deployed as (DLL override, ASI mode, OptiScaler / DC coexistence).</summary>
    string ResolveReShadeDestName(string gameName, string installPath, string? filenameOverride,
        bool use32Bit, string? store, bool log = false);

    Task<bool> CheckForUpdateAsync(AuxInstalledRecord record);

    void Uninstall(AuxInstalledRecord record);

    List<AuxInstalledRecord> LoadAll();

    AuxInstalledRecord? FindRecord(string gameName, string installPath, string addonType);

    void SaveAuxRecord(AuxInstalledRecord record);

    void RemoveRecord(AuxInstalledRecord record);

    /// <summary>
    /// Path reconciliation: moves <paramref name="record"/> from its current InstallPath to
    /// <paramref name="newPath"/> in one write (the old-path entry is removed, not left behind).
    /// </summary>
    void MoveRecordPath(AuxInstalledRecord record, string newPath);

    /// <summary>
    /// Removes every record of this game + store + add-on type whose InstallPath isn't
    /// <paramref name="keepPath"/> (stale entries left by older path reconciliation). Returns the count.
    /// </summary>
    int RemoveOtherPathRecords(string gameName, string store, string addonType, string keepPath);

    /// <summary>
    /// Install folder migration: points every record of <paramref name="gameName"/> at
    /// <paramref name="oldPath"/> to <paramref name="newPath"/>. A record already at the new path
    /// wins (the old one is dropped). Returns how many records changed.
    /// </summary>
    int RepointRecords(string gameName, string oldPath, string newPath, Func<AuxInstalledRecord, bool>? include = null);

    /// <summary>
    /// Game rename: moves every record of <paramref name="oldName"/> (ReShade, OptiScaler, Display Commander,
    /// ASI Loader...) to <paramref name="newName"/>; with <paramref name="installPath"/> only records at that folder.
    /// </summary>
    int RenameRecords(string oldName, string newName, string? installPath = null);
}
