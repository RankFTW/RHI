using RenoDXCommander.Models;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander.Services;

/// <summary>
/// How a DX10/DX11 game's own ReShade is put back when DXVK leaves it: the game's build, DLL name,
/// screenshot folder and hotkeys, as a normal ReShade install would use them.
/// </summary>
public sealed record DxvkReShadeRestore(string? Channel, bool UseNormalReShade, string? FileName,
    string? ScreenshotSavePath, string? OverlayHotkey, string? ScreenshotHotkey);

/// <summary>A null mode means the installed pair or configuration cannot be edited.</summary>
public sealed record Dx8PipelineSetting(bool? ReduceStutter, string? Error = null, bool Changed = false,
    DxvkInstalledRecord? Record = null);

/// <summary>
/// Manages DXVK lifecycle: download, staging, install, uninstall,
/// update detection, dxvk.conf management, binary signature detection,
/// OptiScaler coexistence, and variant selection.
/// </summary>
public interface IDxvkService
{
    // ── Staging properties ─────────────────────────────────────────────

    /// <summary>Whether a newer release of <paramref name="variant"/> than the staged one is available.</summary>
    bool HasUpdate(DxvkVariant variant);

    /// <summary>
    /// Whether the first-time DXVK warning has been acknowledged this session.
    /// Reset each session so the dialog is shown once per session.
    /// </summary>
    bool FirstTimeWarningAcknowledged { get; set; }

    // ── Staging and update ─────────────────────────────────────────────

    /// <summary>
    /// Downloads and extracts the latest release of <paramref name="variant"/> to its staging folder.
    /// No-op if staging is already valid and up to date. One download runs at a time; the others wait.
    /// </summary>
    Task EnsureStagingAsync(DxvkVariant variant, IProgress<(string message, double percent)>? progress = null);

    /// <summary>
    /// Checks for a newer version of <paramref name="variant"/> than the staged one and sets its
    /// <see cref="HasUpdate"/>. A failed check leaves that as it was.
    /// </summary>
    Task CheckForUpdateAsync(DxvkVariant variant);

    // ── Install / Uninstall / Update ───────────────────────────────────

    /// <summary>
    /// Installs DXVK to the specified game folder.
    /// Handles DLL selection by API/bitness, OptiScaler coexistence routing,
    /// backup of existing files, dxvk.conf deployment, and ReShade mode switching.
    /// Returns false when DXVK wasn't installed (the reason is reported through <paramref name="progress"/>).
    /// <paramref name="liliumPreset"/> is the dxvk.conf preset Lilium HDR uses (0 = Safest).
    /// <paramref name="reShadeRestore"/> is used when a failed install puts the game's local ReShade back.
    /// </summary>
    Task<bool> InstallAsync(
        GameCardViewModel card,
        DxvkVariant variant,
        int liliumPreset,
        IProgress<(string message, double percent)>? progress = null,
        string? screenshotSavePath = null,
        string? overlayHotkey = null,
        string? screenshotHotkey = null,
        DxvkReShadeRestore? reShadeRestore = null);

    /// <summary>
    /// Uninstalls DXVK from the specified game folder.
    /// Removes deployed DLLs, restores backups, deletes dxvk.conf if deployed,
    /// and removes the tracking record. Returns null when done, else why nothing was changed
    /// (a running game holding DXVK's files): the record is then kept.
    /// <paramref name="reShadeRestore"/> says which ReShade a DX10/DX11 game that uses it gets back (null = the default build).
    /// </summary>
    Task<string?> UninstallAsync(GameCardViewModel card, DxvkReShadeRestore? reShadeRestore = null);

    /// <summary>
    /// Updates DXVK in a game folder: re-stages if needed, replaces DLLs,
    /// updates the tracking record version. Returns false when nothing was updated (the reason is
    /// reported through <paramref name="progress"/>).
    /// </summary>
    Task<bool> UpdateAsync(
        GameCardViewModel card,
        DxvkVariant variant,
        int liliumPreset,
        IProgress<(string message, double percent)>? progress = null);

    // ── Configuration ──────────────────────────────────────────────────

    /// <summary>
    /// Writes dxvk.conf to the game folder: the given Lilium preset for a Lilium HDR install,
    /// otherwise the template from the INI presets directory.
    /// Returns null on success, otherwise a short reason it failed.
    /// </summary>
    string? CopyConfToGame(GameCardViewModel card, DxvkVariant variant, int liliumPreset);

    /// <summary>Only changes the DX8 pair's local, RHI-managed dxvk.conf.</summary>
    Dx8PipelineSetting SetDx8Pipeline(string gameName, string store, string folder, bool is32Bit, bool reduceStutter);

    /// <summary>Reapply a DX8 template or Lilium preset, returning the new ownership record.</summary>
    DxvkInstalledRecord DeployDx8Conf(string gameName, string store, string folder, int preset);

    // ── Detection ──────────────────────────────────────────────────────

    /// <summary>
    /// Returns true if the given DLL file contains DXVK binary signatures.
    /// Used by both detection and foreign DLL protection.
    /// </summary>
    bool IsDxvkFile(string filePath);

    /// <summary>
    /// Detects whether DXVK is installed in a game folder by scanning for
    /// DXVK binary signatures in known DLL filenames.
    /// Returns the detected version string, or null if not found.
    /// </summary>
    string? DetectInstallation(string installPath, GraphicsApiType api);

    // ── Tracking records ───────────────────────────────────────────────

    /// <summary>
    /// Loads all persisted <see cref="DxvkInstalledRecord"/> entries from disk.
    /// </summary>
    List<DxvkInstalledRecord> LoadAllRecords();

    /// <summary>Forgets the install record (the files are already gone); nothing on disk is touched.</summary>
    void RemoveRecord(string gameName, string installPath);

    /// <summary>
    /// Finds the DXVK tracking record for a specific game.
    /// </summary>
    DxvkInstalledRecord? FindRecord(string gameName, string installPath);

    /// <summary>
    /// Adds <paramref name="dllName"/> to the record's backups when DXVK holds that name and a real
    /// <c>.original</c> is beside it, so uninstalling DXVK puts that file back. True when the record changed.
    /// </summary>
    bool TrackBackup(string gameName, string installPath, string dllName);

    /// <summary>
    /// Install folder migration: points every record of <paramref name="gameName"/> at
    /// <paramref name="oldPath"/> to <paramref name="newPath"/>. A record already at the new path
    /// wins (the old one is dropped). Returns how many records changed.
    /// </summary>
    int RepointRecords(string gameName, string oldPath, string newPath);

    /// <summary>Game rename: moves the DXVK records of <paramref name="oldName"/> to <paramref name="newName"/> (only at <paramref name="installPath"/> when given).</summary>
    int RenameRecords(string oldName, string newName, string? installPath = null);
}
