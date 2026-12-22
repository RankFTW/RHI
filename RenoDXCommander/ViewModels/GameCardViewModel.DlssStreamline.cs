using CommunityToolkit.Mvvm.ComponentModel;
using RenoDXCommander.Services;

namespace RenoDXCommander.ViewModels;

// DLSS & Streamline detection state stored per-game card
public partial class GameCardViewModel
{
    // ── DLSS/Streamline detection result (set during scan) ────────────────────

    /// <summary>Full detection result from the last scan. Null if not yet scanned.</summary>
    public DlssDetectionResult? DlssDetection { get; set; }

    // ── Installed versions (display) ──────────────────────────────────────────

    [ObservableProperty] private string? _dlssInstalledVersion;
    [ObservableProperty] private string? _dlssdInstalledVersion;
    [ObservableProperty] private string? _dlssgInstalledVersion;
    [ObservableProperty] private string? _dlssnrInstalledVersion;
    [ObservableProperty] private string? _streamlineInstalledVersion;

    // ── Whether each component is present in the game ─────────────────────────

    public bool HasDlss => DlssDetection?.DlssPath != null;
    public bool HasDlssd => DlssDetection?.DlssdPath != null;
    public bool HasDlssg => DlssDetection?.DlssgPath != null;
    public bool HasDlssnr => DlssDetection?.DlssnrPath != null;
    /// <summary>DLSS Super Resolution or Ray Reconstruction (the game supplies DLSS motion vectors). Not the NR DLL, which RHI deploys itself.</summary>
    public bool HasDlssUpscaler => DlssDetection?.DlssPath != null || DlssDetection?.DlssdPath != null;
    public bool HasStreamline => DlssDetection?.StreamlineInterposerPath != null;
    public bool HasAnyDlssStreamline => DlssDetection?.HasAny ?? false;

    // ── Whether backups exist (indicates a swap was done) ─────────────────────

    // Cached backup state fields (populated by RefreshBackupState, called from background threads)
    private bool _dlssHasBackup;
    private bool _dlssdHasBackup;
    private bool _dlssgHasBackup;
    private bool _dlssnrHasBackup;
    private bool _streamlineHasBackup;
    private bool _dlssnrIsCustom;
    private bool _streamlineIsCustom;

    public bool DlssHasBackup => _dlssHasBackup;
    public bool DlssdHasBackup => _dlssdHasBackup;
    public bool DlssgHasBackup => _dlssgHasBackup;
    public bool DlssnrHasBackup => _dlssnrHasBackup;
    public bool StreamlineHasBackup => _streamlineHasBackup;
    /// <summary>True when a custom NR DLL marker exists alongside nvngx_dlssnr.dll.</summary>
    public bool DlssnrIsCustom => _dlssnrIsCustom;
    /// <summary>True when the custom Streamline marker file exists in the Streamline folder.</summary>
    public bool StreamlineIsCustom => _streamlineIsCustom;

    public bool HasAnyDlssBackup => DlssHasBackup || DlssdHasBackup || DlssgHasBackup || DlssnrHasBackup || StreamlineHasBackup;

    // ── Refresh detection state ───────────────────────────────────────────────

    /// <summary>
    /// Snapshot of global INI existence flags and Vulkan layer version shared across all cards during cache load.
    /// </summary>
    public readonly record struct GlobalBackupState(
        bool RsIniExists,
        bool DcIniExists,
        bool UlIniExists,
        bool OsIniExists,
        string? VulkanLayerVersion);

    /// <summary>
    /// Updates the card's DLSS/Streamline properties from a fresh detection result.
    /// When <paramref name="refreshBackupState"/> is false (cache prefetch path), callers must apply
    /// prefetched backup state via <see cref="ApplyPrefetchedBackupState"/> so no disk I/O runs on the UI thread.
    /// </summary>
    public void ApplyDlssDetection(DlssDetectionResult detection, bool refreshBackupState = true, bool? prefetchedStreamlineIsCustom = null)
    {
        DlssDetection = detection;

        DlssInstalledVersion = detection.DlssVersion != null
            ? DlssStreamlineService.FormatVersion(detection.DlssVersion) : null;
        DlssdInstalledVersion = detection.DlssdVersion != null
            ? DlssStreamlineService.FormatVersion(detection.DlssdVersion) : null;
        DlssgInstalledVersion = detection.DlssgVersion != null
            ? DlssStreamlineService.FormatVersion(detection.DlssgVersion) : null;
        DlssnrInstalledVersion = detection.DlssnrVersion != null
            ? DlssStreamlineService.FormatVersion(detection.DlssnrVersion) : null;

        // Streamline: when custom marker is active, prefer sl.common.dll version
        // (custom folder may only update sl.common.dll, leaving sl.interposer.dll at old version)
        bool isCustomSl = prefetchedStreamlineIsCustom
            ?? (detection.StreamlineVersion != null && detection.StreamlineFolder != null
                && DlssStreamlineService.IsCustomStreamlineActive(detection.StreamlineFolder));
        bool alreadyUsingCommon = detection.StreamlineInterposerPath != null
            && detection.StreamlineInterposerPath.EndsWith("sl.common.dll", StringComparison.OrdinalIgnoreCase);

        if (detection.StreamlineVersion != null && detection.StreamlineFolder != null
            && isCustomSl && !alreadyUsingCommon)
        {
            var commonPath = Path.Combine(detection.StreamlineFolder, "sl.common.dll");
            if (File.Exists(commonPath))
            {
                var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(commonPath);
                var commonVer = DlssStreamlineService.FormatVersion(
                    $"{info.FileMajorPart}.{info.FileMinorPart}.{info.FileBuildPart}.{info.FilePrivatePart}");
                StreamlineInstalledVersion = commonVer;
                detection.StreamlineInterposerPath = commonPath; // update for future reads
            }
            else
                StreamlineInstalledVersion = DlssStreamlineService.FormatVersion(detection.StreamlineVersion);
        }
        else
        {
            StreamlineInstalledVersion = detection.StreamlineVersion != null
                ? DlssStreamlineService.FormatVersion(detection.StreamlineVersion) : null;
        }

        // Refresh backup state from disk (safe to call here since ApplyDlssDetection runs on background threads)
        if (refreshBackupState)
            RefreshBackupState();

        NotifyDlssStreamlineDependents();
    }

    /// <summary>
    /// Applies prefetched backup, custom-marker, INI, and Vulkan layer flags without performing UI-thread disk I/O.
    /// </summary>
    public void ApplyPrefetchedBackupState(
        bool dlssHasBackup,
        bool dlssdHasBackup,
        bool dlssgHasBackup,
        bool dlssnrHasBackup,
        bool streamlineHasBackup,
        bool dlssnrIsCustom,
        bool streamlineIsCustom,
        bool vulkanRsIniExists,
        in GlobalBackupState global)
    {
        _dlssHasBackup = dlssHasBackup;
        _dlssdHasBackup = dlssdHasBackup;
        _dlssgHasBackup = dlssgHasBackup;
        _dlssnrHasBackup = dlssnrHasBackup;
        _streamlineHasBackup = streamlineHasBackup;
        _dlssnrIsCustom = dlssnrIsCustom;
        _streamlineIsCustom = streamlineIsCustom;
        _rsIniExists = global.RsIniExists;
        _dcIniExists = global.DcIniExists;
        _ulIniExists = global.UlIniExists;
        _osIniExists = global.OsIniExists;
        _vulkanRsIniExists = vulkanRsIniExists;
        _vulkanLayerInstalledVersion = global.VulkanLayerVersion;
    }

    /// <summary>
    /// Re-evaluates all backup existence flags by checking the filesystem.
    /// Call from background threads only - this method does synchronous I/O.
    /// </summary>
    public void RefreshBackupState()
    {
        // DLSS backup checks
        _dlssHasBackup = DlssDetection?.DlssPath != null && File.Exists(DlssDetection.DlssPath + ".original");
        _dlssdHasBackup = DlssDetection?.DlssdPath != null && File.Exists(DlssDetection.DlssdPath + ".original");
        _dlssgHasBackup = DlssDetection?.DlssgPath != null && File.Exists(DlssDetection.DlssgPath + ".original");
        _dlssnrHasBackup = DlssDetection?.DlssnrPath != null && File.Exists(DlssDetection.DlssnrPath + ".original");

        // Streamline backup check (a version swap's only backup is the AppData zip)
        _streamlineHasBackup = DlssDetection?.StreamlineFolder != null
            && Directory.Exists(DlssDetection.StreamlineFolder)
            && (Directory.EnumerateFiles(DlssDetection.StreamlineFolder, "*.original").Any()
                || DlssStreamlineService.HasStreamlineAppDataBackup(DlssDetection.StreamlineFolder));

        // Custom marker checks (used by BuildNvidiaProfileBody on UI thread — must be cached)
        _dlssnrIsCustom = DlssDetection?.DlssnrPath != null
            && File.Exists(DlssDetection.DlssnrPath + ".rhi_custom");
        _streamlineIsCustom = DlssDetection?.StreamlineFolder != null
            && DlssStreamlineService.IsCustomStreamlineActive(DlssDetection.StreamlineFolder);

        // INI existence checks (also cached here for efficiency)
        _rsIniExists = File.Exists(Services.AuxInstallService.RsIniPath);
        _dcIniExists = File.Exists(Services.AuxInstallService.DcIniPath);
        _ulIniExists = File.Exists(Services.AuxInstallService.UlIniPath);
        _osIniExists = File.Exists(Path.Combine(Services.AuxInstallService.InisDir, "OptiScaler.ini"));

        // Vulkan-specific checks
        if (!string.IsNullOrEmpty(InstallPath))
        {
            _vulkanRsIniExists = File.Exists(Path.Combine(InstallPath, "reshade.ini"));
        }

        // Vulkan layer version (for detail panel display)
        _vulkanLayerInstalledVersion = VulkanLayerService.InstalledLayerVersionCached();
    }

    /// <summary>
    /// Re-reads versions from disk and updates the card properties.
    /// Call after a swap or restore operation.
    /// </summary>
    public void RefreshDlssVersions(IDlssStreamlineService service)
    {
        if (DlssDetection == null) return;

        if (DlssDetection.DlssPath != null)
            DlssInstalledVersion = DlssStreamlineService.FormatVersion(service.GetFileVersion(DlssDetection.DlssPath));
        if (DlssDetection.DlssdPath != null)
            DlssdInstalledVersion = DlssStreamlineService.FormatVersion(service.GetFileVersion(DlssDetection.DlssdPath));
        if (DlssDetection.DlssgPath != null)
            DlssgInstalledVersion = DlssStreamlineService.FormatVersion(service.GetFileVersion(DlssDetection.DlssgPath));
        if (DlssDetection.DlssnrPath != null)
            DlssnrInstalledVersion = DlssStreamlineService.FormatVersion(service.GetFileVersion(DlssNrCostScalerService.ResolveRealNrDllPath(DlssDetection.DlssnrPath)));
        if (DlssDetection.StreamlineInterposerPath != null || DlssDetection.StreamlineFolder != null)
        {
            var folder = DlssDetection.StreamlineFolder
                ?? System.IO.Path.GetDirectoryName(DlssDetection.StreamlineInterposerPath);

            string? versionFromPath = null;

            if (folder != null && DlssStreamlineService.IsCustomStreamlineActive(folder))
            {
                // Custom swap active — prefer sl.common.dll since it's most reliably updated
                // (custom folder may not include sl.interposer.dll)
                var commonPath = System.IO.Path.Combine(folder, "sl.common.dll");
                if (System.IO.File.Exists(commonPath))
                {
                    versionFromPath = DlssStreamlineService.FormatVersion(service.GetFileVersion(commonPath));
                    DlssDetection.StreamlineInterposerPath = commonPath;
                }
            }

            // Fallback: read from sl.common.dll path (normal versioned installs)
            if (string.IsNullOrEmpty(versionFromPath) || versionFromPath == "Unknown")
            {
                if (DlssDetection.StreamlineInterposerPath != null)
                    versionFromPath = DlssStreamlineService.FormatVersion(service.GetFileVersion(DlssDetection.StreamlineInterposerPath));
            }

            // If sl.common.dll is older than another DLL in the same folder
            // use the highest-versioned DLL.
            if (!string.IsNullOrEmpty(versionFromPath) && versionFromPath != "Unknown" && folder != null)
            {
                foreach (var knownDll in DlssStreamlineService.KnownStreamlineDlls)
                {
                    if (string.Equals(knownDll, "sl.interposer.dll", StringComparison.OrdinalIgnoreCase)) continue;
                    var candidatePath = System.IO.Path.Combine(folder, knownDll);
                    if (!System.IO.File.Exists(candidatePath)) continue;
                    var candidateVersion = DlssStreamlineService.FormatVersion(service.GetFileVersion(candidatePath));
                    if (!string.IsNullOrEmpty(candidateVersion) && candidateVersion != "Unknown"
                        && System.Version.TryParse(candidateVersion, out var cv)
                        && System.Version.TryParse(versionFromPath, out var iv) && cv > iv)
                    {
                        versionFromPath = candidateVersion;
                        DlssDetection.StreamlineInterposerPath = candidatePath;
                    }
                }
            }

            // Last resort: try sl.common.dll even without custom marker
            if ((string.IsNullOrEmpty(versionFromPath) || versionFromPath == "Unknown") && folder != null)
            {
                var commonPath = System.IO.Path.Combine(folder, "sl.common.dll");
                if (System.IO.File.Exists(commonPath))
                {
                    versionFromPath = DlssStreamlineService.FormatVersion(service.GetFileVersion(commonPath));
                    DlssDetection.StreamlineInterposerPath = commonPath;
                }
            }

            StreamlineInstalledVersion = versionFromPath;
        }

        NotifyDlssStreamlineDependents();
    }

    /// <summary>
    /// Takes over another card's DLSS / Streamline state without touching the disk: the detection result,
    /// the displayed versions and everything <see cref="RefreshBackupState"/> caches. For the UI thread
    /// (the background scan's merge), with <paramref name="fresh"/> already refreshed on a background thread.
    /// </summary>
    public void CopyDlssStateFrom(GameCardViewModel fresh)
    {
        DlssDetection = fresh.DlssDetection;

        DlssInstalledVersion       = fresh.DlssInstalledVersion;
        DlssdInstalledVersion      = fresh.DlssdInstalledVersion;
        DlssgInstalledVersion      = fresh.DlssgInstalledVersion;
        DlssnrInstalledVersion     = fresh.DlssnrInstalledVersion;
        StreamlineInstalledVersion = fresh.StreamlineInstalledVersion;

        _dlssHasBackup       = fresh._dlssHasBackup;
        _dlssdHasBackup      = fresh._dlssdHasBackup;
        _dlssgHasBackup      = fresh._dlssgHasBackup;
        _dlssnrHasBackup     = fresh._dlssnrHasBackup;
        _streamlineHasBackup = fresh._streamlineHasBackup;
        _dlssnrIsCustom      = fresh._dlssnrIsCustom;
        _streamlineIsCustom  = fresh._streamlineIsCustom;

        _rsIniExists       = fresh._rsIniExists;
        _dcIniExists       = fresh._dcIniExists;
        _ulIniExists       = fresh._ulIniExists;
        _osIniExists       = fresh._osIniExists;
        _vulkanRsIniExists = fresh._vulkanRsIniExists;
        _vulkanLayerInstalledVersion = fresh._vulkanLayerInstalledVersion;

        NotifyDlssStreamlineDependents();
    }

    private void NotifyDlssStreamlineDependents()
    {
        OnPropertyChanged(nameof(HasDlss));
        OnPropertyChanged(nameof(HasDlssd));
        OnPropertyChanged(nameof(HasDlssg));
        OnPropertyChanged(nameof(HasDlssnr));
        OnPropertyChanged(nameof(HasStreamline));
        OnPropertyChanged(nameof(HasAnyDlssStreamline));
        OnPropertyChanged(nameof(DlssHasBackup));
        OnPropertyChanged(nameof(DlssdHasBackup));
        OnPropertyChanged(nameof(DlssgHasBackup));
        OnPropertyChanged(nameof(DlssnrHasBackup));
        OnPropertyChanged(nameof(StreamlineHasBackup));
        OnPropertyChanged(nameof(HasAnyDlssBackup));
    }
}
