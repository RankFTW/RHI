using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using RenoDXCommander.Models;
using RenoDXCommander.ViewModels;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

/// <summary>
/// Manages Ultimate ASI Loader — staging, download, install, uninstall, and update detection.
/// Supports both 32-bit (Ultimate-ASI-Loader.zip) and 64-bit (Ultimate-ASI-Loader_x64.zip).
/// GitHub: https://github.com/ThirteenAG/Ultimate-ASI-Loader/releases
/// </summary>
public partial class UltimateAsiLoaderService
{
    public const string AddonType       = "UltimateAsiLoader";
    public const string DefaultDllName  = "dinput8.dll";
    private const string NexusBridgeOwner = "NR Nexus Bridge";
    public const string GitHubApiUrl    = "https://api.github.com/repos/ThirteenAG/Ultimate-ASI-Loader/releases/latest";

    // Asset filenames inside each zip
    private const string InnerDllName   = "dinput8.dll";
    private const string Zip32Asset     = "Ultimate-ASI-Loader.zip";
    private const string Zip64Asset     = "Ultimate-ASI-Loader_x64.zip";

    // DLL names supported by UAL (bitness-filtered at call sites)
    public static readonly IReadOnlyList<string> Win32Names = new[]
    {
        "d3d8.dll", "d3d9.dll", "d3d10.dll", "d3d11.dll", "d3d12.dll", "dxgi.dll",
        "ddraw.dll", "dinput.dll", "dinput8.dll", "dsound.dll",
        "msacm32.dll", "msvfw32.dll",
        "version.dll", "wininet.dll", "winmm.dll", "winhttp.dll",
        "xlive.dll", "binkw32.dll", "bink2w32.dll", "vorbisFile.dll",
        "xinput1_1.dll", "xinput1_2.dll", "xinput1_3.dll", "xinput1_4.dll",
        "xinput9_1_0.dll", "xinputuap.dll",
    };

    public static readonly IReadOnlyList<string> Win64Names = new[]
    {
        "d3d9.dll", "d3d10.dll", "d3d11.dll", "d3d12.dll", "dxgi.dll",
        "dinput8.dll", "dsound.dll",
        "version.dll", "wininet.dll", "winmm.dll", "winhttp.dll",
        "binkw64.dll", "bink2w64.dll",
        "xinput1_1.dll", "xinput1_2.dll", "xinput1_3.dll", "xinput1_4.dll",
        "xinput9_1_0.dll", "xinputuap.dll",
    };

    /// <summary>Names flagged as Recommended for most games.</summary>
    public static readonly IReadOnlyList<string> RecommendedNames = new[]
        { "version.dll", "winmm.dll", "winhttp.dll" };

    /// <summary>Names that may conflict with RHI-managed files (ReShade / OptiScaler).</summary>
    public static readonly IReadOnlyList<string> RhiConflictNames = new[]
        { "dxgi.dll", "d3d11.dll", "d3d12.dll", "d3d9.dll" };

    private readonly HttpClient      _http;
    private readonly IGitHubReleaseClient _releases;
    private readonly ICrashReporter  _crashReporter;
    private readonly IAuxInstallService _auxInstaller;

    private readonly string _stagingDir32;
    private readonly string _stagingDir64;
    private readonly string _versionFile32;
    private readonly string _versionFile64;

    public UltimateAsiLoaderService(HttpClient http, ICrashReporter crashReporter, IAuxInstallService auxInstaller, IGitHubReleaseClient releases)
    {
        _http          = http;
        _releases = releases;
        _crashReporter = crashReporter;
        _auxInstaller  = auxInstaller;

        _stagingDir32  = RhiPaths.Combine("ual");
        _stagingDir64  = RhiPaths.Combine("ual64");
        _versionFile32 = Path.Combine(_stagingDir32, "version.txt");
        _versionFile64 = Path.Combine(_stagingDir64, "version.txt");
    }

    // ── State ─────────────────────────────────────────────────────────────────

    public string? StagedVersion32 => File.Exists(_versionFile32) ? File.ReadAllText(_versionFile32).Trim() : null;
    public string? StagedVersion64 => File.Exists(_versionFile64) ? File.ReadAllText(_versionFile64).Trim() : null;

    public bool IsStagingReady32 => File.Exists(Path.Combine(_stagingDir32, DefaultDllName));
    public bool IsStagingReady64 => File.Exists(Path.Combine(_stagingDir64, DefaultDllName));

    // Each bitness is staged and versioned separately. A bitness that has never been staged
    // isn't "outdated" — it downloads on demand the first time a game needs it.
    public bool HasUpdate32 => IsStagingReady32 && IsOutdated(StagedVersion32);
    public bool HasUpdate64 => IsStagingReady64 && IsOutdated(StagedVersion64);
    public bool HasUpdate   => HasUpdate32 || HasUpdate64;

    private bool IsOutdated(string? staged) =>
        LatestVersion != null && !string.Equals(staged, LatestVersion, StringComparison.OrdinalIgnoreCase)
        && !PulledReleases.Holds("Ultimate ASI Loader", NewestStagedVersion(), LatestVersion);

    /// <summary>The newer of the two staged versions: one name for both bitnesses, so a pulled release is one notice.</summary>
    private string? NewestStagedVersion()
    {
        var v32 = IsStagingReady32 ? StagedVersion32 : null;
        var v64 = IsStagingReady64 ? StagedVersion64 : null;
        if (v32 == null) return v64;
        if (v64 == null) return v32;
        return ReleaseVersions.Compare(v32, v64) is > 0 ? v32 : v64;
    }

    public string? LatestVersion  { get; private set; }
    public string? ReleaseNotes   { get; private set; }

    // ── Update check ─────────────────────────────────────────────────────────

    public async Task CheckForUpdateAsync()
    {
        var (version, _, body) = await FetchLatestReleaseInfoAsync().ConfigureAwait(false);
        if (string.IsNullOrEmpty(version))
        {
            _crashReporter.Log("[UltimateAsiLoaderService.CheckForUpdateAsync] Could not resolve latest version");
            return;
        }

        LatestVersion = version;
        ReleaseNotes  = body;

        _crashReporter.Log($"[UltimateAsiLoaderService.CheckForUpdateAsync] 32={StagedVersion32 ?? "(none)"} 64={StagedVersion64 ?? "(none)"} Remote={version} HasUpdate32={HasUpdate32} HasUpdate64={HasUpdate64}");
    }

    // ── Staging ───────────────────────────────────────────────────────────────

    public async Task EnsureStagingAsync(bool is32Bit, IProgress<(string msg, double pct)>? progress = null)
    {
        var stagingDir  = is32Bit ? _stagingDir32  : _stagingDir64;
        var versionFile = is32Bit ? _versionFile32 : _versionFile64;
        var assetName   = is32Bit ? Zip32Asset      : Zip64Asset;
        bool isReady    = is32Bit ? IsStagingReady32 : IsStagingReady64;
        bool hasUpdate  = is32Bit ? HasUpdate32      : HasUpdate64;

        if (isReady && !hasUpdate)
        {
            _crashReporter.Log($"[UltimateAsiLoaderService.EnsureStagingAsync] {(is32Bit ? "32" : "64")}-bit already valid — skipping");
            return;
        }

        Directory.CreateDirectory(stagingDir);
        progress?.Report((L("Downloading ASI Loader..."), 10));

        var (version, assets, body) = await FetchLatestReleaseInfoAsync().ConfigureAwait(false);
        if (string.IsNullOrEmpty(version) || assets == null || !assets.TryGetValue(assetName, out var downloadUrl))
        {
            _crashReporter.Log($"[UltimateAsiLoaderService.EnsureStagingAsync] Could not resolve download URL for {assetName}");
            return;
        }

        progress?.Report((L("Downloading ASI Loader..."), 30));

        try
        {
            var zipBytes = await _http.GetByteArrayAsync(downloadUrl).ConfigureAwait(false);
            progress?.Report((L("Extracting..."), 70));

            // Extract dinput8.dll from the zip
            using var ms  = new MemoryStream(zipBytes);
            using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
            var entry = zip.GetEntry(InnerDllName)
                     ?? zip.Entries.FirstOrDefault(e => e.Name.Equals(InnerDllName, StringComparison.OrdinalIgnoreCase));
            if (entry == null)
            {
                _crashReporter.Log($"[UltimateAsiLoaderService.EnsureStagingAsync] {InnerDllName} not found in archive");
                return;
            }

            // Through a temp file: a failed extraction never leaves a partial DLL that IsStagingReady accepts
            var destPath = Path.Combine(stagingDir, DefaultDllName);
            await FileHelper.WriteStreamAtomicAsync(entry.Open, destPath, entry.Length).ConfigureAwait(false);

            var previousVersion = File.Exists(versionFile) ? File.ReadAllText(versionFile).Trim() : null;
            File.WriteAllText(versionFile, version);
            ReleaseNotes  = body;
            LatestVersion = version;
            _crashReporter.Log($"[UltimateAsiLoaderService.EnsureStagingAsync] Staged v{version} ({(is32Bit ? "32" : "64")}-bit) to {stagingDir}");
            // 32- and 64-bit share one name: the log's dedupe keeps a single entry per version
            UpdateHistory.Record("Component", "Ultimate ASI Loader", previousVersion, version);
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[UltimateAsiLoaderService.EnsureStagingAsync] Failed — {ex.Message}");
        }

        progress?.Report((L("ASI Loader ready"), 100));
    }

    // ── Install / Uninstall ───────────────────────────────────────────────────

    /// <summary>
    /// Installs UAL to a game folder as <paramref name="dllName"/>.
    /// If the target name already exists and is NOT an RHI-managed file,
    /// renames it to &lt;name&gt;Hooked.dll first (Hooked chaining).
    /// Returns (success, hookedOriginal) where hookedOriginal is the original filename if chaining happened.
    /// </summary>
    public async Task<(bool success, string? hookedOriginal)> InstallAsync(
        GameCardViewModel card,
        string dllName,
        IProgress<(string msg, double pct)>? progress = null)
    {
        if (string.IsNullOrEmpty(card.InstallPath)) return (false, null);

        await EnsureStagingAsync(card.Is32Bit, progress).ConfigureAwait(false);

        bool isReady = card.Is32Bit ? IsStagingReady32 : IsStagingReady64;
        if (!isReady)
        {
            _crashReporter.Log("[UltimateAsiLoaderService.InstallAsync] Staging not ready");
            return (false, null);
        }

        var stagingDir = card.Is32Bit ? _stagingDir32 : _stagingDir64;
        var src        = Path.Combine(stagingDir, DefaultDllName);
        var destPath   = Path.Combine(card.InstallPath, dllName);

        var existingRecord = _auxInstaller.FindRecord(card.GameName, card.InstallPath, AddonType);
        bool reinstallSameName = existingRecord != null
            && existingRecord.InstalledAs.Equals(dllName, StringComparison.OrdinalIgnoreCase);
        // A name another RHI component holds (ReShade, OptiScaler, RE Framework, DXVK, ...) is never
        // replaced or chained: that component's uninstall / update would then remove or overwrite ASI Loader.
        // Checked before the old install is removed, so a refusal leaves ASI Loader where it was.
        if (!reinstallSameName && ReservedDllNames.IsReserved(card.GameName, dllName))
        {
            _crashReporter.Log($"[UltimateAsiLoaderService.InstallAsync] Not installing as '{dllName}' — {ReservedDllNames.Explain(card.GameName, dllName)}");
            return (false, null);
        }
        var fixedOwner = FixedRhiDllOwner(card, dllName);
        if (fixedOwner != null) // also for a reinstall: the component took the name after ASI Loader was installed
        {
            _crashReporter.Log($"[UltimateAsiLoaderService.InstallAsync] '{dllName}' is used by {fixedOwner} in '{card.InstallPath}' — not installing over it");
            return (false, null);
        }
        // Same for the "both X.dll and XHooked.dll exist" refusal below
        if (!reinstallSameName && File.Exists(destPath)
            && File.Exists(Path.Combine(card.InstallPath, HookedDllNames.ToHooked(dllName))))
        {
            _crashReporter.Log($"[UltimateAsiLoaderService.InstallAsync] '{dllName}' and '{HookedDllNames.ToHooked(dllName)}' both exist in '{card.InstallPath}' — not installing over them");
            return (false, null);
        }

        // If reinstalling under a different name, clean up the old installation first
        if (existingRecord != null && !existingRecord.InstalledAs.Equals(dllName, StringComparison.OrdinalIgnoreCase))
        {
            var oldPath    = Path.Combine(card.InstallPath, existingRecord.InstalledAs);
            var oldExt     = Path.GetExtension(existingRecord.InstalledAs);
            var oldNoExt   = Path.GetFileNameWithoutExtension(existingRecord.InstalledAs);
            var oldHooked  = Path.Combine(card.InstallPath, $"{oldNoExt}Hooked{oldExt}");

            try
            {
                var oldOwner = FixedRhiDllOwner(card, existingRecord.InstalledAs);
                if (oldOwner != null)
                    ReleaseNameHeldByOther(existingRecord, oldPath, oldOwner, card.Is32Bit);
                else
                {
                    if (File.Exists(oldPath)) File.Delete(oldPath);
                    // Restore hooked backup if present
                    if (File.Exists(oldHooked))
                        File.Move(oldHooked, oldPath, overwrite: false);
                }
                _crashReporter.Log($"[UltimateAsiLoaderService.InstallAsync] Removed old install '{existingRecord.InstalledAs}' for '{card.GameName}'");
                // A mod's loader RHI took over stays as its .original (putting it back would load two ASI Loaders)
                if (existingRecord.AdoptedFromMod && File.Exists(oldPath + ".original"))
                    _crashReporter.Log($"[UltimateAsiLoaderService.InstallAsync] Kept the mod's ASI Loader as '{existingRecord.InstalledAs}.original' (moving to '{dllName}')");
            }
            catch (Exception ex)
            {
                _crashReporter.Log($"[UltimateAsiLoaderService.InstallAsync] Old cleanup failed (non-fatal) — {ex.Message}");
            }
        }

        // A mod's own ASI Loader already at this name: take it over (backup as .original, put back on uninstall)
        // instead of chaining one ASI Loader behind another
        bool adoptBundled = !reinstallSameName && File.Exists(destPath) && IsUltimateAsiLoaderFile(destPath)
            && !File.Exists(destPath + ".original");
        if (adoptBundled)
        {
            try
            {
                File.Copy(destPath, destPath + ".original", overwrite: false);
                _crashReporter.Log($"[UltimateAsiLoaderService.InstallAsync] '{dllName}' is a mod's ASI Loader — kept as '{dllName}.original'");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _crashReporter.Log($"[UltimateAsiLoaderService.InstallAsync] Couldn't back up the mod's ASI Loader — {ex.Message}");
                return (false, null);
            }
        }

        // Hooked chaining — if the target DLL exists and is NOT ours, rename it first
        // (a reinstall under the same name replaces ASI Loader's own file, it isn't chained)
        string? hookedOriginal = null;
        if (File.Exists(destPath) && !reinstallSameName && !adoptBundled)
        {
            var hookedName = HookedDllNames.ToHooked(dllName);     // "versionHooked.dll"
            var hookedPath = Path.Combine(card.InstallPath, hookedName);
            if (File.Exists(hookedPath))
            {
                // Never overwrite a file already chained there (the game's own DLL or an RHI extra)
                _crashReporter.Log($"[UltimateAsiLoaderService.InstallAsync] '{dllName}' and '{hookedName}' both exist in '{card.InstallPath}' — not installing over them");
                return (false, null);
            }

            try
            {
                File.Move(destPath, hookedPath, overwrite: false);
                hookedOriginal = hookedName;
                _crashReporter.Log($"[UltimateAsiLoaderService.InstallAsync] Chained '{dllName}' → '{hookedName}' for '{card.GameName}'");
            }
            catch (Exception ex)
            {
                _crashReporter.Log($"[UltimateAsiLoaderService.InstallAsync] Chain rename failed — {ex.Message}");
                return (false, null);
            }
        }

        progress?.Report((L("Deploying ASI Loader..."), 80));

        try
        {
            File.Copy(src, destPath, overwrite: true);
            _crashReporter.Log($"[UltimateAsiLoaderService.InstallAsync] Installed as '{dllName}' in '{card.InstallPath}'");
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[UltimateAsiLoaderService.InstallAsync] Copy failed — {ex.Message}");
            // Undo hooked rename if the install itself failed
            if (hookedOriginal != null)
            {
                try { File.Move(Path.Combine(card.InstallPath, hookedOriginal), destPath, overwrite: true); } catch (Exception ex2) { CrashReporter.Log($"[UltimateAsiLoaderService.InstallAsync] Failed to undo hooked rename — {ex2.Message}"); }
                hookedOriginal = null;
            }
            if (adoptBundled)
            {
                try { File.Delete(destPath + ".original"); }
                catch (Exception ex2) when (ex2 is IOException or UnauthorizedAccessException) { CrashReporter.Log($"[UltimateAsiLoaderService.InstallAsync] Failed to remove the backup — {ex2.Message}"); }
            }
            return (false, null);
        }

        // Persist tracking record
        var record = new AuxInstalledRecord
        {
            GameName    = card.GameName,
            InstallPath = card.InstallPath,
            Store       = card.Source ?? "",
            AddonType   = AddonType,
            InstalledAs = dllName,
            InstalledAt = DateTime.UtcNow,
            SourceUrl   = GitHubApiUrl,
            // Still the mod's loader behind it: a reinstall under the same name keeps the mark
            AdoptedFromMod = adoptBundled || (reinstallSameName && existingRecord!.AdoptedFromMod),
        };
        _auxInstaller.SaveAuxRecord(record);
        ForgetDeclined(card.InstallPath);

        progress?.Report((L("ASI Loader installed!"), 100));
        return (true, hookedOriginal);
    }

    /// <summary>
    /// ASI Loader leaves a name whose file now belongs to another RHI component (DXVK installed over it): that file
    /// stays. RHI's own loader kept as &lt;name&gt;.original is deleted, or removing the other component would put it
    /// back untracked; a mod's own loader stays there. The game's chained &lt;name&gt;Hooked.dll becomes the .original,
    /// unless it's an RHI extra (it has its own sentinel). Throws when a file can't be moved or deleted.
    /// </summary>
    private void ReleaseNameHeldByOther(AuxInstalledRecord record, string dllPath, string owner, bool is32Bit)
    {
        _crashReporter.Log($"[UltimateAsiLoaderService.ReleaseNameHeldByOther] '{record.InstalledAs}' in '{record.InstallPath}' is {owner}'s file now — left alone");
        // A manual Bridge identifies its host but has no RHI receipt for the
        // player's surrounding files. Drop the stale record without moving those.
        if (owner == NexusBridgeOwner && !NrNexusBridgeInstall.IsPresent(record.InstallPath)) return;
        var backup = dllPath + ".original";
        var staged = Path.Combine(is32Bit ? _stagingDir32 : _stagingDir64, DefaultDllName);
        if (!record.AdoptedFromMod && File.Exists(backup)
            && (IsUltimateAsiLoaderFile(backup) || (File.Exists(staged) && FileHelper.FilesAreEqual(backup, staged))))
        {
            File.Delete(backup);
            _crashReporter.Log($"[UltimateAsiLoaderService.ReleaseNameHeldByOther] Deleted ASI Loader's copy '{record.InstalledAs}.original'");
        }
        var hooked = Path.Combine(record.InstallPath, HookedDllNames.ToHooked(record.InstalledAs));
        if (File.Exists(hooked) && !File.Exists(backup) && !File.Exists(hooked + ".original"))
        {
            File.Move(hooked, backup);
            _crashReporter.Log($"[UltimateAsiLoaderService.ReleaseNameHeldByOther] '{Path.GetFileName(hooked)}' → '{Path.GetFileName(backup)}'");
        }
    }

    /// <summary>
    /// Uninstalls UAL from a game folder. Restores Hooked backup if present.
    /// </summary>
    public bool Uninstall(GameCardViewModel card)
    {
        var record = _auxInstaller.FindRecord(card.GameName, card.InstallPath ?? "", AddonType);
        if (record == null)
        {
            _crashReporter.Log($"[UltimateAsiLoaderService.Uninstall] No record for '{card.GameName}'");
            return false;
        }

        var dllPath = Path.Combine(record.InstallPath, record.InstalledAs);
        try
        {
            // Another component's file has the name since: only ASI Loader's own traces go
            var fixedOwner = FixedRhiDllOwner(card, record.InstalledAs);
            if (fixedOwner != null)
            {
                ReleaseNameHeldByOther(record, dllPath, fixedOwner, card.Is32Bit);
                _auxInstaller.RemoveRecord(record);
                return true;
            }

            // Taken over from a mod: put the mod's own copy back, keep its ini
            if (record.AdoptedFromMod && TryRestoreAdopted(record, dllPath))
            {
                _auxInstaller.RemoveRecord(record);
                return true;
            }

            if (File.Exists(dllPath))
                File.Delete(dllPath);

            // Remove the UAL INI file (same name as the DLL, e.g. winmm.dll → winmm.ini)
            var ext       = Path.GetExtension(record.InstalledAs);
            var nameNoExt = Path.GetFileNameWithoutExtension(record.InstalledAs);
            var iniPath   = Path.Combine(record.InstallPath, $"{nameNoExt}.ini");
            var hookedPath = Path.Combine(record.InstallPath, $"{nameNoExt}Hooked{ext}");
            // A chained mod (restored below) often keeps its own settings in <name>.ini (Special K as
            // dxgi.dll → dxgi.ini): keep the ini when there's a Hooked file to put back
            if (File.Exists(iniPath) && File.Exists(hookedPath))
                _crashReporter.Log($"[UltimateAsiLoaderService.Uninstall] Kept '{nameNoExt}.ini' — it may belong to the chained '{nameNoExt}Hooked{ext}'");
            else if (File.Exists(iniPath))
            {
                try
                {
                    File.Delete(iniPath);
                    _crashReporter.Log($"[UltimateAsiLoaderService.Uninstall] Deleted INI '{nameNoExt}.ini' for '{card.GameName}'");
                }
                catch (Exception iniEx)
                {
                    _crashReporter.Log($"[UltimateAsiLoaderService.Uninstall] Failed to delete INI '{nameNoExt}.ini' — {iniEx.Message}");
                }
            }

            // Restore Hooked backup if it exists
            if (File.Exists(hookedPath))
            {
                File.Move(hookedPath, dllPath, overwrite: true);
                _crashReporter.Log($"[UltimateAsiLoaderService.Uninstall] Restored '{nameNoExt}Hooked{ext}' → '{record.InstalledAs}' for '{card.GameName}'");
            }

            _auxInstaller.RemoveRecord(record);
            _crashReporter.Log($"[UltimateAsiLoaderService.Uninstall] Removed from '{record.InstallPath}'");
            return true;
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[UltimateAsiLoaderService.Uninstall] Failed — {ex.Message}");
            return false;
        }
    }

    // ── Auto-update (redeploy to already-installed games) ─────────────────────

    /// <summary>
    /// Brings every game with UAL installed up to the staged copy for its bitness.
    /// Compares each game's file with staging (size + modified time; File.Copy keeps the
    /// source's time) instead of relying on an "updated this session" flag, so a game that
    /// was running during an update is caught up on the next launch.
    /// </summary>
    public Task AutoUpdateInstalledGamesAsync(IReadOnlyList<GameCardViewModel> cards)
    {
        var records = _auxInstaller.LoadAll()
            .Where(r => r.AddonType.Equals(AddonType, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (records.Count == 0) return Task.CompletedTask;

        foreach (var card in cards.ToList())
        {
            if (string.IsNullOrEmpty(card.InstallPath)) continue;
            if (card.IsHidden) continue; // hidden games are left alone
            var record = records.FirstOrDefault(r =>
                r.GameName.Equals(card.GameName, StringComparison.OrdinalIgnoreCase)
                && r.InstallPath.Equals(card.InstallPath, StringComparison.OrdinalIgnoreCase));
            if (record == null || string.IsNullOrEmpty(record.InstalledAs)) continue;

            var stagingDir = card.Is32Bit ? _stagingDir32 : _stagingDir64;
            var src        = Path.Combine(stagingDir, DefaultDllName);
            var dest       = FileHelper.SafeCombine(record.InstallPath, record.InstalledAs);

            if (dest == null || !File.Exists(src)) continue;
            // Never re-create a file the user removed.
            if (!File.Exists(dest)) continue;
            // Another RHI component took this name since (e.g. RE Framework as dinput8.dll): its file, not ours
            var fixedOwner = FixedRhiDllOwner(card, record.InstalledAs);
            if (fixedOwner != null)
            {
                _crashReporter.Log($"[UltimateAsiLoaderService.AutoUpdate] Skipping '{card.GameName}': '{record.InstalledAs}' is used by {fixedOwner}");
                continue;
            }

            var srcInfo  = new FileInfo(src);
            var destInfo = new FileInfo(dest);
            if (srcInfo.Length == destInfo.Length && srcInfo.LastWriteTimeUtc == destInfo.LastWriteTimeUtc)
                continue;

            try
            {
                File.Copy(src, dest, overwrite: true);
                _crashReporter.Log($"[UltimateAsiLoaderService.AutoUpdate] Updated '{card.GameName}' ({record.InstalledAs})");
            }
            catch (Exception ex)
            {
                _crashReporter.Log($"[UltimateAsiLoaderService.AutoUpdate] Failed for '{card.GameName}' — {ex.Message}");
            }
        }
        return Task.CompletedTask;
    }

    // ── Detection ─────────────────────────────────────────────────────────────

    public bool IsInstalledIn(string gameName, string? installPath)
        => !string.IsNullOrEmpty(installPath)
           && _auxInstaller.FindRecord(gameName, installPath, AddonType) != null;

    // ── Helpers ───────────────────────────────────────────────────────────────

    /// <summary>
    /// DLL names held by RHI components that track the name themselves and can't be chained as
    /// &lt;name&gt;Hooked.dll: ReShade, OptiScaler, Display Commander, RE Framework (dinput8.dll),
    /// DXVK (its game-root DLLs), managed graphics wrappers, NR Nexus Bridge and custom DLLs.
    /// ASI Loader must never replace or chain these, and a component must not take one of them.
    /// </summary>
    public static Dictionary<string, string> FixedRhiDllOwners(GameCardViewModel card)
    {
        var owners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void Add(string? name, string owner)
        {
            if (!string.IsNullOrEmpty(name) && !owners.ContainsKey(name)) owners[name] = owner;
        }
        // Standalone Luma is dxgi.dll itself (ahead of ReShade: a stale ReShade record may still name dxgi.dll)
        if (LumaService.HasStandaloneLuma(card.InstallPath)) Add(LumaPackage.StandaloneDll, "Luma");
        var dir = card.InstallPath;
        if (!string.IsNullOrWhiteSpace(dir))
        {
            // A game may have an older local ReShade entry after switching to a wrapper.
            // Keep proxy ownership with the component that will update or restore the file.
            foreach (var (name, owner) in CustomDllService.OwnersInFolder(dir)) Add(name, owner);
            foreach (var proxy in NexusProxies(dir)) Add(proxy, NexusBridgeOwner);
            if (DgVoodooService.HasLegacyInstall(dir))
            {
                try
                {
                    if (DgVoodooService.GetLegacyInstall(dir) is { } installed)
                    {
                        var owner = installed.Route == LegacyGraphicsRoute.D3D8To9 ? "d3d8to9" : "dgVoodoo2";
                        foreach (var name in installed.Files)
                            if (name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                                && File.Exists(FileHelper.SafeCombine(dir, name))) Add(name, owner);
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
                {
                    // An interrupted or damaged receipt is not proof that a particular wrapper
                    // is installed. Protect its actual proxy files until recovery.
                    CrashReporter.Log($"[UltimateAsiLoaderService] Unresolved graphics wrapper in '{dir}': {ex.Message}");
                    foreach (var name in new[] { "d3d8.dll", "d3d9.dll", "ddraw.dll", "d3dimm.dll", "glide.dll", "glide2x.dll", "glide3x.dll" })
                        if (File.Exists(Path.Combine(dir, name))) Add(name, "dgVoodoo2 / d3d8to9");
                }
            }
            else if (File.Exists(Path.Combine(dir, DgVoodooService.D3D9Dll)) && DgVoodooService.OwnsD3D9(dir))
                Add(DgVoodooService.D3D9Dll, "dgVoodoo2");
        }
        if (card.DxvkRecord is { } dxvk &&
            (string.IsNullOrEmpty(dxvk.InstallPath) || RecordRename.SamePath(dir, dxvk.InstallPath)))
        {
            foreach (var dll in dxvk.InstalledDlls)
                if (DxvkService.StagedDllNames.Contains(dll, StringComparer.OrdinalIgnoreCase)) Add(dll, "DXVK");
        }
        Add(card.RsRecord?.InstalledAs ?? card.RsInstalledFile, "ReShade");
        Add(card.OsInstalledFile, "OptiScaler");
        Add(card.DcInstalledFile, "Display Commander");
        if (card.RefRecord != null || card.IsRefInstalled) Add(REFrameworkService.DllFileName, "RE Framework");
        if (card.AntiDeadzoneDll != null) Add(card.AntiDeadzoneDll, AntiDeadzoneService.Name);
        if (card.Gyro4AllRecord != null) Add(card.Gyro4AllRecord.DllName, Gyro4AllService.ComponentName);
        return owners;
    }

    private static IEnumerable<string> NexusProxies(string dir)
    {
        static IEnumerable<string> Files(string folder)
        {
            var manifest = RhiInstallManifest.Read(folder);
            IEnumerable<string> tracked = manifest?.Components?.TryGetValue(NrNexusService.Component, out var component) == true
                && component?.Files != null ? component.Files : [];
            return tracked.Concat(NrNexusBridgeInstall.ManualSourceProxies(folder));
        }

        // Only reserve the host in its actual renderer folder, never a namesake
        // in the Carrier's runtime or in a sibling renderer directory.
        foreach (var entry in Files(dir))
        {
            var name = entry?.Replace('/', '\\');
            if (name == null || !(GraphicsApiDetector.SourceProxyPath(name)
                || name.Equals("opengl32.dll", StringComparison.OrdinalIgnoreCase))) continue;
            if (File.Exists(FileHelper.SafeCombine(dir, name))) yield return name;
        }
        if (GraphicsApiDetector.SourceParent(dir) is not { Length: > 0 } parent) yield break;
        var subfolder = Path.GetRelativePath(parent, Path.TrimEndingDirectorySeparator(dir));
        foreach (var entry in Files(parent))
        {
            var name = entry?.Replace('/', '\\');
            if (name != null && GraphicsApiDetector.SourceProxyPath(name)
                && subfolder.Equals(Path.GetDirectoryName(name), StringComparison.OrdinalIgnoreCase)
                && File.Exists(FileHelper.SafeCombine(parent, name)))
                yield return Path.GetFileName(name);
        }
    }

    /// <summary>The RHI component (see <see cref="FixedRhiDllOwners"/>) holding <paramref name="dllName"/>, or null.</summary>
    public static string? FixedRhiDllOwner(GameCardViewModel card, string dllName)
        => FixedRhiDllOwners(card).TryGetValue(dllName.Replace('/', '\\'), out var owner) ? owner : null;

    private async Task<(string? version, Dictionary<string, string>? assets, string? body)> FetchLatestReleaseInfoAsync()
    {
        try
        {
            var release = await _releases.GetReleaseAsync(GitHubApiUrl).ConfigureAwait(false);
            if (release == null)
            {
                _crashReporter.Log($"[UltimateAsiLoaderService] GitHub API request failed");
                return (null, null, null);
            }

            var body    = release.Body;
            var version = release.Tag.TrimStart('v');  // "v9.7.4" → "9.7.4"

            if (string.IsNullOrEmpty(version)) return (null, null, null);

            // Build asset URL map
            var assets = release.AssetUrlsByName();

            _crashReporter.Log($"[UltimateAsiLoaderService.FetchLatestReleaseInfoAsync] Latest = {version}");
            return (version, assets, body);
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[UltimateAsiLoaderService.FetchLatestReleaseInfoAsync] Failed — {ex.Message}");
            return (null, null, null);
        }
    }
}
