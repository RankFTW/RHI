using RenoDXCommander.Models;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander.Services;

/// <summary>
/// Manages DLSS and Streamline DLL detection, version swapping, backup/restore,
/// and on-demand downloading from the dlss_manifest.json hosted on GitHub.
/// </summary>
public interface IDlssStreamlineService
{
    // ── Manifest ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Fetches and caches the dlss_manifest.json. Called during init.
    /// </summary>
    Task FetchManifestAsync();

    /// <summary>Available DLSS SR versions from the manifest (newest first).</summary>
    IReadOnlyList<string> DlssVersions { get; }

    /// <summary>Newest stable DLSS SR version, independent of the developer-version list.</summary>
    string? LatestStableDlssVersion { get; }

    /// <summary>Available DLSS RR versions from the manifest (newest first).</summary>
    IReadOnlyList<string> DlssdVersions { get; }

    /// <summary>Available DLSS FG versions from the manifest (newest first).</summary>
    IReadOnlyList<string> DlssgVersions { get; }

    /// <summary>Available DLSS NR versions from the manifest (newest first).</summary>
    IReadOnlyList<string> DlssnrVersions { get; }

    /// <summary>Available Streamline versions from the manifest (newest first).</summary>
    IReadOnlyList<string> StreamlineVersions { get; }

    // ── Detection ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Scans a game's install path for DLSS/Streamline DLLs.
    /// Returns a detection result with paths and versions for each found component.
    /// </summary>
    DlssDetectionResult Detect(string installPath);

    /// <summary>
    /// Reads DLSS/Streamline DLL versions directly from a known exact folder — no recursive scan.
    /// Used with <c>dlssPathOverrides</c> manifest entries.
    /// </summary>
    DlssDetectionResult DetectFromExactPath(string exactFolderPath, string? streamlineFolderPath = null);

    // ── Swap ──────────────────────────────────────────────────────────────────

    /// <summary>
    /// Swaps the DLSS SR DLL to the specified version. Downloads on-demand if not cached.
    /// Backs up the original with .original extension if no backup exists.
    /// </summary>
    Task<bool> SwapDlssAsync(string dllPath, string version);

    /// <summary>
    /// Swaps the DLSS RR DLL to the specified version.
    /// </summary>
    Task<bool> SwapDlssdAsync(string dllPath, string version);

    /// <summary>
    /// Swaps the DLSS FG DLL to the specified version.
    /// </summary>
    Task<bool> SwapDlssgAsync(string dllPath, string version);

    /// <summary>
    /// Swaps the DLSS NR DLL to the specified version.
    /// </summary>
    Task<bool> SwapDlssnrAsync(string dllPath, string version);

    /// <summary>
    /// Swaps Streamline DLLs to the specified version. False when nothing was replaced (e.g. the download failed).
    /// Only replaces files that already exist in the game folder.
    /// </summary>
    Task<bool> SwapStreamlineAsync(string gameFolder, string version);

    /// <summary>
    /// Swaps the DLSS SR DLL using the custom file from the custom folder.
    /// </summary>
    Task SwapDlssCustomAsync(string dllPath);

    /// <summary>
    /// Swaps Streamline DLLs using custom files from the custom folder.
    /// Only replaces files that already exist in the game folder.
    /// </summary>
    Task SwapStreamlineCustomAsync(string gameFolder);

    /// <summary>True when the custom folder has a file named like <paramref name="dllFileName"/> (nvngx_dlss.dll etc.).</summary>
    bool HasCustomDll(string dllFileName);

    /// <summary>True when the custom Streamline folder has at least one sl.*.dll.</summary>
    bool HasCustomStreamline();

    // ── Restore ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Restores a single DLL from its .original backup (undoes a version swap). Leaves the file alone
    /// and returns false when another RHI component placed or owns it; <paramref name="installPath"/>
    /// is the game folder holding rhi_install.txt.
    /// </summary>
    /// <exception cref="DlssSwapException">The original could not be put back.</exception>
    bool Restore(string dllPath, string? installPath = null);

    /// <summary>
    /// Restores all Streamline .original backups in the given folder. Returns how many
    /// sl.*.dll files were left alone because another RHI component placed or owns them.
    /// </summary>
    int RestoreStreamline(string gameFolder, string? installPath = null);

    /// <summary>Same; <paramref name="failed"/> is true when a file couldn't be put back (e.g. the game is running).</summary>
    int RestoreStreamline(string gameFolder, string? installPath, out bool failed);

    /// <summary>
    /// Restores all DLSS and Streamline .original backups for a game. Returns how many files were
    /// left alone because another RHI component placed or owns them (0 = everything restored).
    /// </summary>
    /// <exception cref="DlssSwapException">One or more DLLs could not be restored.</exception>
    int RestoreAll(DlssDetectionResult detection, string? installPath = null);

    // ── Helpers ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Defers disk flushes for the DLSS scan skip cache and trusted path cache until <see cref="EndScanBatch"/>,
    /// avoiding hundreds of atomic JSON rewrites during a parallel card build.
    /// </summary>
    void BeginScanBatch() { }

    /// <summary>Flushes any dirty DLSS scan caches accumulated since <see cref="BeginScanBatch"/>.</summary>
    void EndScanBatch() { }

    /// <summary>
    /// Returns the file version string for a DLL, or null if the file doesn't exist.
    /// </summary>
    string? GetFileVersion(string dllPath);

    /// <summary>
    /// Returns true if a .original backup exists for the given DLL path.
    /// </summary>
    bool HasBackup(string dllPath);

    /// <summary>
    /// Resolves a DLL's original/default version: non-empty <c>.original</c> backup version when present
    /// (null if unreadable), or <paramref name="currentVersion"/> when absent or a 0-byte component sentinel.
    /// </summary>
    string? ResolveOriginalDllVersion(string? dllPath, string? currentVersion);

    /// <summary>
    /// Resolves Streamline's original/default version following <c>RestoreStreamline</c> precedence:
    /// non-empty non-ShortFuse in-game <c>.original</c> files first, then the AppData backup zip, else <paramref name="currentVersion"/>.
    /// </summary>
    string? ResolveOriginalStreamlineVersion(string? streamlineFolder, string? interposerPath, string? currentVersion, string? installPath = null);

    /// <summary>
    /// Returns true if this game has been scanned 3+ times with no DLSS found.
    /// </summary>
    bool ShouldSkipScan(string gameName);

    /// <summary>
    /// Re-scans skip-listed games on standard refresh. Removes any that now have DLSS.
    /// </summary>
    void RecheckSkipList(IReadOnlyList<DetectedGame> games);

    /// <summary>
    /// Records that a scan found no DLSS for this game.
    /// </summary>
    void RecordNoDlssFound(string gameName);

    /// <summary>
    /// Records that DLSS was found — removes the game from the skip cache.
    /// </summary>
    void RecordDlssFound(string gameName);

    /// <summary>
    /// Clears both the scan skip cache and trusted path cache.
    /// Called on Full Refresh to force fresh detection.
    /// </summary>
    void ClearScanCaches();

    /// <summary>
    /// Attempts fast detection using trusted cached paths. Returns null if full scan needed.
    /// <paramref name="anyConfirmCount"/>: also use saved paths not yet confirmed enough times to be trusted
    /// (every file is still checked).
    /// </summary>
    DlssDetectionResult? TryFastDetect(string gameName, string installPath, bool anyConfirmCount = false);

    /// <summary>
    /// Records a successful detection for trusted path confirmation.
    /// </summary>
    void RecordTrustedPath(string gameName, DlssDetectionResult detection);

    /// <summary>Forgets one game's skip-cache entry and trusted paths so the next card build scans it from scratch.</summary>
    void ForgetGame(string gameName);

    /// <summary>
    /// Returns the cached path for the newest DLSS SR DLL, downloading if needed.
    /// Used by OptiScaler to source its DLSS DLL.
    /// </summary>
    Task<string?> EnsureNewestDlssCachedAsync();

    /// <summary>
    /// Returns the cached path for the newest DLSS RR DLL, downloading if needed.
    /// </summary>
    Task<string?> EnsureNewestDlssdCachedAsync();

    /// <summary>
    /// Returns the cached path for the newest DLSS FG DLL, downloading if needed.
    /// </summary>
    Task<string?> EnsureNewestDlssgCachedAsync();

    /// <summary>
    /// Returns the cached path for the newest DLSS NR DLL, downloading if needed.
    /// </summary>
    Task<string?> EnsureNewestDlssnrCachedAsync();

    /// <summary>
    /// Returns the cached path for a specific DLSS NR DLL version (e.g. "310.8.2"), downloading if needed.
    /// Returns null if the version is not in the manifest or download fails.
    /// </summary>
    Task<string?> EnsureSpecificDlssnrCachedAsync(string version);

    /// <summary>
    /// Returns the cached directory path for the newest Streamline version, downloading if needed.
    /// </summary>
    Task<string?> EnsureNewestStreamlineCachedAsync();

    /// <summary>Cached path of an exact DLSS SR version from the manifest (e.g. "310.9.16"), downloading if needed; null if absent or failed.</summary>
    Task<string?> EnsureSpecificDlssCachedAsync(string version);

    /// <summary>Cached path of an exact DLSS FG version from the manifest, downloading if needed; null if absent or failed.</summary>
    Task<string?> EnsureSpecificDlssgCachedAsync(string version);

    /// <summary>Cached folder of an exact Streamline version from the manifest (e.g. "2.14.16.0"), downloading if needed; null if absent or failed.</summary>
    Task<string?> EnsureSpecificStreamlineCachedAsync(string version);
}

/// <summary>
/// Result of scanning a game folder for DLSS/Streamline DLLs.
/// </summary>
public class DlssDetectionResult
{
    /// <summary>Full path to nvngx_dlss.dll, or null if not found.</summary>
    public string? DlssPath { get; set; }

    /// <summary>Full path to nvngx_dlssd.dll, or null if not found.</summary>
    public string? DlssdPath { get; set; }

    /// <summary>Full path to nvngx_dlssg.dll, or null if not found.</summary>
    public string? DlssgPath { get; set; }

    /// <summary>Full path to nvngx_dlssnr.dll, or null if not found.</summary>
    public string? DlssnrPath { get; set; }

    /// <summary>Full path to sl.common.dll (primary version source), or null if not found.</summary>
    public string? StreamlineInterposerPath { get; set; }

    /// <summary>The folder containing Streamline DLLs (derived from sl.interposer.dll location).</summary>
    public string? StreamlineFolder { get; set; }

    /// <summary>List of sl.*.dll filenames actually present in the game folder.</summary>
    public List<string> StreamlineFiles { get; set; } = new();

    /// <summary>Installed DLSS SR version, or null.</summary>
    public string? DlssVersion { get; set; }

    /// <summary>Installed DLSS RR version, or null.</summary>
    public string? DlssdVersion { get; set; }

    /// <summary>Installed DLSS FG version, or null.</summary>
    public string? DlssgVersion { get; set; }

    /// <summary>Installed DLSS NR version, or null.</summary>
    public string? DlssnrVersion { get; set; }

    /// <summary>Installed Streamline version (from sl.interposer.dll), or null.</summary>
    public string? StreamlineVersion { get; set; }

    /// <summary>Original/default DLSS SR version (from .original backup if exists, else current). Cached for UI display.</summary>
    public string? OriginalDlssVersion { get; set; }

    /// <summary>Original/default DLSS RR version. Cached for UI display.</summary>
    public string? OriginalDlssdVersion { get; set; }

    /// <summary>Original/default DLSS FG version. Cached for UI display.</summary>
    public string? OriginalDlssgVersion { get; set; }

    /// <summary>Original/default DLSS NR version. Cached for UI display.</summary>
    public string? OriginalDlssnrVersion { get; set; }

    /// <summary>Original/default Streamline version. Cached for UI display.</summary>
    public string? OriginalStreamlineVersion { get; set; }

    /// <summary>True if any DLSS or Streamline DLL was found.</summary>
    public bool HasAny => DlssPath != null || DlssdPath != null || DlssgPath != null || DlssnrPath != null || StreamlineInterposerPath != null;

    // ── Internal fallbacks (OptiScaler directory copies, used only if no deeper game copy found) ──
    internal string? _optiScalerDlssPath;
    internal string? _optiScalerDlssdPath;
    internal string? _optiScalerDlssgPath;
    internal string? _optiScalerDlssnrPath;
}
