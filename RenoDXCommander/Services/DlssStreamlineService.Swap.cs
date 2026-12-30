using System.IO.Compression;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

public partial class DlssStreamlineService
{
    /// <summary>
    /// Sanitizes a version string for use as a directory name by replacing characters
    /// that Windows treats as path separators or invalid in directory names.
    /// e.g. "310.8.2 (20/30/40/50)" → "310.8.2 (20-30-40-50)"
    /// </summary>
    private static string SanitizeVersionForPath(string version)
        => version.Replace('/', '-').Replace('\\', '-');

    // ── Entry lookup helpers (searches regular + dev lists) ───────────────────

    private DlssManifestEntry? FindDlssEntry(string version) =>
        FindEntry(_manifest?.Dlss, _manifest?.DlssDev, version);
    private DlssManifestEntry? FindDlssdEntry(string version) =>
        FindEntry(_manifest?.Dlssd, _manifest?.DlssdDev, version);
    private DlssManifestEntry? FindDlssgEntry(string version) =>
        FindEntry(_manifest?.Dlssg, _manifest?.DlssgDev, version);
    private DlssManifestEntry? FindDlssnrEntry(string version) =>
        FindEntry(_manifest?.Dlssnr, _manifest?.DlssnrDev, version);
    private DlssManifestEntry? FindStreamlineEntry(string version) =>
        FindEntry(_manifest?.Streamline, _manifest?.StreamlineDev, version);

    internal static DlssManifestEntry? FindEntry(
        List<DlssManifestEntry>? regular,
        List<DlssManifestEntry>? dev,
        string version)
    {
        bool Match(DlssManifestEntry e, string target) =>
            FormatVersion(e.Version) == target || e.Version == target;
        var found = regular?.FirstOrDefault(e => Match(e, version)) ?? dev?.FirstOrDefault(e => Match(e, version));
        if (found != null) return found;
        // Fallback when a saved version had a suffix that was later dropped in the manifest (e.g. "2.14.16.0-v2" → "2.14.16.0")
        var dash = version.IndexOf('-');
        if (dash > 0)
        {
            var baseVer = version[..dash];
            return regular?.FirstOrDefault(e => Match(e, baseVer)) ?? dev?.FirstOrDefault(e => Match(e, baseVer));
        }
        return null;
    }

    // ── Swap operations ───────────────────────────────────────────────────────

    public async Task<bool> SwapDlssAsync(string dllPath, string version)
    {
        var entry = FindDlssEntry(version);
        if (entry == null)
        {
            CrashReporter.Log($"[DlssStreamlineService.SwapDlssAsync] Version '{version}' not found in manifest");
            return false;
        }

        // The version comes from the remote DLSS manifest: keep it inside the cache folder
        var cachedDir = FileHelper.SafeCombine(DlssCacheDir, version);
        if (cachedDir == null)
        {
            CrashReporter.Log($"[DlssStreamlineService.SwapDlssAsync] Unsafe version '{version}' — skipped");
            return false;
        }
        var cachedDll = Path.Combine(cachedDir, DlssDllName);

        if (!File.Exists(cachedDll))
            await DownloadAndCacheAsync(entry.Url, cachedDir, DlssDllName).ConfigureAwait(false);

        if (!File.Exists(cachedDll))
        {
            CrashReporter.Log($"[DlssStreamlineService.SwapDlssAsync] Failed to cache DLSS {version}");
            return false;
        }

        BackupAndReplace(dllPath, cachedDll);
        CrashReporter.Log($"[DlssStreamlineService.SwapDlssAsync] Swapped '{dllPath}' to {version}");
        return true;
    }

    public async Task<bool> SwapDlssdAsync(string dllPath, string version)
    {
        var entry = FindDlssdEntry(version);
        if (entry == null)
        {
            CrashReporter.Log($"[DlssStreamlineService.SwapDlssdAsync] Version '{version}' not found in manifest");
            return false;
        }

        // The version comes from the remote DLSS manifest: keep it inside the cache folder
        var cachedDir = FileHelper.SafeCombine(DlssdCacheDir, version);
        if (cachedDir == null)
        {
            CrashReporter.Log($"[DlssStreamlineService.SwapDlssdAsync] Unsafe version '{version}' — skipped");
            return false;
        }
        var cachedDll = Path.Combine(cachedDir, DlssdDllName);

        if (!File.Exists(cachedDll))
            await DownloadAndCacheAsync(entry.Url, cachedDir, DlssdDllName).ConfigureAwait(false);

        if (!File.Exists(cachedDll))
        {
            CrashReporter.Log($"[DlssStreamlineService.SwapDlssdAsync] Failed to cache DLSS-D {version}");
            return false;
        }

        BackupAndReplace(dllPath, cachedDll);
        CrashReporter.Log($"[DlssStreamlineService.SwapDlssdAsync] Swapped '{dllPath}' to {version}");
        return true;
    }

    public async Task<bool> SwapDlssgAsync(string dllPath, string version)
    {
        var entry = FindDlssgEntry(version);
        if (entry == null)
        {
            CrashReporter.Log($"[DlssStreamlineService.SwapDlssgAsync] Version '{version}' not found in manifest");
            return false;
        }

        // The version comes from the remote DLSS manifest: keep it inside the cache folder
        var cachedDir = FileHelper.SafeCombine(DlssgCacheDir, version);
        if (cachedDir == null)
        {
            CrashReporter.Log($"[DlssStreamlineService.SwapDlssgAsync] Unsafe version '{version}' — skipped");
            return false;
        }
        var cachedDll = Path.Combine(cachedDir, DlssgDllName);

        if (!File.Exists(cachedDll))
            await DownloadAndCacheAsync(entry.Url, cachedDir, DlssgDllName).ConfigureAwait(false);

        if (!File.Exists(cachedDll))
        {
            CrashReporter.Log($"[DlssStreamlineService.SwapDlssgAsync] Failed to cache DLSS-G {version}");
            return false;
        }

        BackupAndReplace(dllPath, cachedDll);
        CrashReporter.Log($"[DlssStreamlineService.SwapDlssgAsync] Swapped '{dllPath}' to {version}");
        return true;
    }

    public async Task<bool> SwapDlssnrAsync(string dllPath, string version)
    {
        var entry = FindDlssnrEntry(version);
        if (entry == null)
        {
            CrashReporter.Log($"[DlssStreamlineService.SwapDlssnrAsync] Version '{version}' not found in manifest");
            return false;
        }

        // The version comes from the remote DLSS manifest: keep it inside the cache folder
        var cachedDir = FileHelper.SafeCombine(DlssnrCacheDir, SanitizeVersionForPath(version));
        if (cachedDir == null)
        {
            CrashReporter.Log($"[DlssStreamlineService.SwapDlssnrAsync] Unsafe version '{version}' — skipped");
            return false;
        }
        var cachedDll = Path.Combine(cachedDir, DlssnrDllName);

        if (!File.Exists(cachedDll))
            await DownloadAndCacheAsync(entry.Url, cachedDir, DlssnrDllName).ConfigureAwait(false);

        if (!File.Exists(cachedDll))
        {
            CrashReporter.Log($"[DlssStreamlineService.SwapDlssnrAsync] Failed to cache DLSS-NR {version}");
            return false;
        }

        ReplaceNrDll(dllPath, cachedDll);
        CrashReporter.Log($"[DlssStreamlineService.SwapDlssnrAsync] Swapped '{dllPath}' to {version}");
        return true;
    }

    public async Task<bool> SwapStreamlineAsync(string gameFolder, string version)
    {
        var entry = FindStreamlineEntry(version);
        if (entry == null)
        {
            CrashReporter.Log($"[DlssStreamlineService.SwapStreamlineAsync] Version '{version}' not found in manifest");
            return false;
        }

        // The version comes from the remote DLSS manifest: keep it inside the cache folder
        var cachedDir = FileHelper.SafeCombine(StreamlineCacheDir, version);
        if (cachedDir == null)
        {
            CrashReporter.Log($"[DlssStreamlineService.SwapStreamlineAsync] Unsafe version '{version}' — skipped");
            return false;
        }

        // Check if staging is ready (sl.interposer.dll exists)
        if (!File.Exists(Path.Combine(cachedDir, StreamlineIndicator)))
            await DownloadAndCacheStreamlineAsync(entry.Url, cachedDir).ConfigureAwait(false);

        if (!File.Exists(Path.Combine(cachedDir, StreamlineIndicator)) &&
            !File.Exists(Path.Combine(cachedDir, "sl.common.dll")))
        {
            CrashReporter.Log($"[DlssStreamlineService.SwapStreamlineAsync] Failed to cache Streamline {version}");
            return false;
        }

        if (!Directory.Exists(gameFolder))
            throw DlssSwapException.From(gameFolder, new DirectoryNotFoundException($"Folder not found: '{gameFolder}'"));

        // Before replacing, ensure game-original files are backed up to appdata
        // This gives us a fallback if the in-game .original backups are lost.
        // No backup = no overwrite (plain overwrite below has no other backup).
        if (!BackupStreamlineToAppData(gameFolder, out var skippedAccessDenied, out var covered))
            throw DlssSwapException.From(gameFolder, new InvalidOperationException(
                N("RHI couldn't back up this game's Streamline files, so they were left unchanged.")));

        // Only replace files that already exist in the game folder
        int replaced = 0;
        int skippedBlocked = 0;
        foreach (var slDll in KnownStreamlineDlls)
        {
            var gameDllPath = Path.Combine(gameFolder, slDll);
            var cachedDllPath = Path.Combine(cachedDir, slDll);

            if (covered.Contains(slDll) && File.Exists(gameDllPath) && File.Exists(cachedDllPath))
            {
                // Preserve ACL-blocked optional Streamline plugins (e.g. sl.deepdvc.dll blocked by ZeroHook):
                // never overwrite a file that wasn't backed up or is intentionally blocked from being read.
                if (!IsCoreStreamlineDll(slDll)
                    && (skippedAccessDenied.Contains(slDll) || IsAclBlockedForRead(gameDllPath)))
                {
                    skippedBlocked++;
                    CrashReporter.Log($"[DlssStreamlineService.SwapStreamlineAsync] Skipped ACL-blocked optional DLL '{slDll}' in '{gameFolder}'");
                    continue;
                }

                // Plain overwrite — no .original backups. Streamline in OptiScaler\Streamline\ is
                // always RHI-managed, never a game original. AppData zip backup covers restore.
                try
                {
                    File.Copy(cachedDllPath, gameDllPath, overwrite: true);
                }
                catch (UnauthorizedAccessException ex) when (!IsCoreStreamlineDll(slDll))
                {
                    skippedBlocked++;
                    CrashReporter.Log($"[DlssStreamlineService.SwapStreamlineAsync] Skipped inaccessible optional DLL '{slDll}' in '{gameFolder}' — {ex.Message}");
                    continue;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    CrashReporter.Log($"[DlssStreamlineService.SwapStreamlineAsync] Failed to write '{gameDllPath}' after {replaced} file(s) — {ex.GetType().Name}: {ex.Message}");
                    throw DlssSwapException.From(gameDllPath, ex);
                }
                replaced++;
            }
        }

        CrashReporter.Log($"[DlssStreamlineService.SwapStreamlineAsync] Replaced {replaced} Streamline DLLs in '{gameFolder}' with {version}"
            + (skippedBlocked > 0 ? $" (skipped {skippedBlocked} ACL-blocked optional DLL(s))" : ""));

        // Remove custom marker since a versioned Streamline is now active
        if (replaced > 0) RemoveCustomStreamlineMarker(gameFolder);
        return replaced > 0;
    }

    public async Task SwapDlssCustomAsync(string dllPath)
    {
        // Resolve the correct custom DLL based on the target filename
        var targetFileName = Path.GetFileName(dllPath);
        var customDll = Path.Combine(DlssCustomDir, targetFileName);
        if (!File.Exists(customDll))
        {
            CrashReporter.Log($"[DlssStreamlineService.SwapDlssCustomAsync] Custom DLL not found at '{customDll}'");
            return;
        }

        if (targetFileName.Equals(DlssnrDllName, StringComparison.OrdinalIgnoreCase))
            ReplaceNrDll(dllPath, customDll);
        else
            BackupAndReplace(dllPath, customDll);

        // Write a sidecar marker so the UI can show "Custom" instead of the raw file version
        // (nvngx_dlssnr.dll specifically uses this; other DLLs are identified by their version being absent from manifest)
        if (targetFileName.Equals("nvngx_dlssnr.dll", StringComparison.OrdinalIgnoreCase))
        {
            try { File.WriteAllText(dllPath + ".rhi_custom", ""); } catch (Exception ex) { CrashReporter.Log($"[DlssStreamlineService.SwapDlssCustomAsync] Failed to write custom marker for '{dllPath}' — {ex.Message}"); }
        }

        CrashReporter.Log($"[DlssStreamlineService.SwapDlssCustomAsync] Swapped '{dllPath}' with custom DLL");
    }

    public bool HasCustomDll(string dllFileName)
        => !string.IsNullOrEmpty(dllFileName) && File.Exists(Path.Combine(DlssCustomDir, Path.GetFileName(dllFileName)));

    public bool HasCustomStreamline()
        => Directory.Exists(StreamlineCustomDir)
           && KnownStreamlineDlls.Any(f => File.Exists(Path.Combine(StreamlineCustomDir, f)));

    public async Task SwapStreamlineCustomAsync(string gameFolder)
    {
        if (!Directory.Exists(StreamlineCustomDir))
        {
            CrashReporter.Log($"[DlssStreamlineService.SwapStreamlineCustomAsync] Custom Streamline folder not found");
            return;
        }

        if (!Directory.Exists(gameFolder))
            throw DlssSwapException.From(gameFolder, new DirectoryNotFoundException($"Folder not found: '{gameFolder}'"));

        // Back up original files to AppData before replacing (no backup = no overwrite)
        if (!BackupStreamlineToAppData(gameFolder, out var skippedAccessDenied, out var covered))
            throw DlssSwapException.From(gameFolder, new InvalidOperationException(
                N("RHI couldn't back up this game's Streamline files, so they were left unchanged.")));

        int replaced = 0;
        int skippedBlocked = 0;
        foreach (var slDll in KnownStreamlineDlls)
        {
            var gameDllPath = Path.Combine(gameFolder, slDll);
            var customDllPath = Path.Combine(StreamlineCustomDir, slDll);

            if (covered.Contains(slDll) && File.Exists(gameDllPath) && File.Exists(customDllPath))
            {
                if (!IsCoreStreamlineDll(slDll)
                    && (skippedAccessDenied.Contains(slDll) || IsAclBlockedForRead(gameDllPath)))
                {
                    skippedBlocked++;
                    CrashReporter.Log($"[DlssStreamlineService.SwapStreamlineCustomAsync] Skipped ACL-blocked optional DLL '{slDll}' in '{gameFolder}'");
                    continue;
                }

                // Plain overwrite — no .original backups. AppData zip backup covers restore.
                try
                {
                    File.Copy(customDllPath, gameDllPath, overwrite: true);
                }
                catch (UnauthorizedAccessException ex) when (!IsCoreStreamlineDll(slDll))
                {
                    skippedBlocked++;
                    CrashReporter.Log($"[DlssStreamlineService.SwapStreamlineCustomAsync] Skipped inaccessible optional DLL '{slDll}' in '{gameFolder}' — {ex.Message}");
                    continue;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    CrashReporter.Log($"[DlssStreamlineService.SwapStreamlineCustomAsync] Failed to write '{gameDllPath}' after {replaced} file(s) — {ex.GetType().Name}: {ex.Message}");
                    throw DlssSwapException.From(gameDllPath, ex);
                }
                replaced++;
            }
        }

        // Write marker file so the UI knows Custom is active
        if (replaced > 0) WriteCustomStreamlineMarker(gameFolder);

        CrashReporter.Log($"[DlssStreamlineService.SwapStreamlineCustomAsync] Replaced {replaced} Streamline DLLs with custom files"
            + (skippedBlocked > 0 ? $" (skipped {skippedBlocked} ACL-blocked optional DLL(s))" : ""));
    }

    // ── Restore operations ────────────────────────────────────────────────────

    public bool Restore(string dllPath, string? installPath = null)
    {
        // "Default" only undoes a version swap. A file another RHI component placed or owns
        // (OptiScaler, DLSS5 Tool, Feeder, ShortFuse, RTX Encore, Luma) is left alone: its
        // .original belongs to that component's uninstall.
        if (File.Exists(dllPath + BackupExtension))
        {
            var blocked = RestoreBlockedReason(dllPath, installPath);
            if (blocked != null)
            {
                CrashReporter.Log($"[DlssStreamlineService.Restore] Kept '{dllPath}' — {blocked}");
                return false;
            }
        }

        else return true; // nothing to restore, leave any marker alone

        // Replace in one move. A locked target keeps both the backup and the custom marker.
        var target = DlssNrCostScalerService.ResolveRealNrDllPath(dllPath);
        try { File.Move(dllPath + BackupExtension, target, overwrite: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[DlssStreamlineService.Restore] Failed for '{target}': {ex.Message}");
            throw DlssSwapException.From(target, ex);
        }
        try { File.Delete(dllPath + ".rhi_custom"); } catch (Exception ex) { CrashReporter.Log($"[DlssStreamlineService.Restore] Failed to delete custom marker for '{dllPath}' — {ex.Message}"); }
        return true;
    }

    /// <summary>
    /// Why "Restore to default" must leave <paramref name="dllPath"/> alone, or null when it may restore.
    /// A 0-byte <c>.original</c> means an RHI component placed the file (a version swap only ever
    /// replaces a file that is already there, so it always leaves a real backup). A shared-file owner
    /// in <c>rhi_install.txt</c> (beside the DLL or in <paramref name="installPath"/>, by file name or
    /// relative path) means a component still needs it. An unreadable <c>rhi_install.txt</c> blocks too.
    /// </summary>
    internal static string? RestoreBlockedReason(string dllPath, string? installPath)
    {
        var backup = dllPath + BackupExtension;
        try
        {
            if (File.Exists(backup) && new FileInfo(backup).Length == 0)
                return "placed by an RHI component (0-byte .original)";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"could not read '{Path.GetFileName(backup)}' ({ex.Message})";
        }

        var fileName = Path.GetFileName(dllPath);
        var dirs = new List<string>();
        var dllDir = Path.GetDirectoryName(dllPath);
        if (!string.IsNullOrEmpty(dllDir)) dirs.Add(dllDir);
        if (!string.IsNullOrEmpty(installPath)
            && !dirs.Any(d => PathsEqual(d, installPath)))
            dirs.Add(installPath);

        foreach (var dir in dirs)
        {
            var manifest = Models.RhiInstallManifest.Read(dir, out var status);
            if (status is Models.RhiInstallManifest.ReadStatus.Unreadable or Models.RhiInstallManifest.ReadStatus.Corrupt)
                return $"rhi_install.txt in '{dir}' is {status}";
            if (manifest == null) continue;

            // A bare file name in a manifest means the file in that manifest's own folder, except
            // for components that deploy over the DLL detection found wherever it lives (ShortFuse,
            // DLSS5 Tool) and record it by bare name. Otherwise OptiScaler's root nvngx_dlss.dll
            // blocked "Default" for the game's own copy in a subfolder (UE Engine\Plugins).
            bool ownFolder = !string.IsNullOrEmpty(dllDir) && PathsEqual(dir, dllDir);
            var rel = Path.GetRelativePath(dir, dllPath).Replace('/', '\\');
            bool relInside = !rel.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(rel);

            foreach (var (key, owners) in manifest.SharedFiles)
            {
                if (owners.Count == 0) continue;
                var k = key.Replace('/', '\\');
                bool match;
                if (k.Contains('\\'))
                    match = relInside && rel.Equals(k, StringComparison.OrdinalIgnoreCase);
                else if (!k.Equals(fileName, StringComparison.OrdinalIgnoreCase))
                    match = false;
                else
                    match = ownFolder || owners.Any(o => DetectedPathOwners.Contains(o));
                if (match)
                    return $"owned by {string.Join(", ", owners)}";
            }
        }
        return null;
    }

    /// <summary>
    /// Components that deploy DLSS DLLs at the path detection found (any subfolder) but record
    /// them in the install folder's rhi_install.txt by bare file name.
    /// </summary>
    private static readonly HashSet<string> DetectedPathOwners =
        new(StringComparer.OrdinalIgnoreCase) { "ShortFuse", "Dlss5Tool" };

    private static bool PathsEqual(string a, string b) =>
        string.Equals(
            a.Replace('/', '\\').TrimEnd('\\'),
            b.Replace('/', '\\').TrimEnd('\\'),
            StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Streamline files a component other than the swap feature placed in <paramref name="gameFolder"/>
    /// (ShortFuse deploys sl.*.dll with the .original sentinel and lists them in rhi_install.txt).
    /// </summary>
    private static HashSet<string> ComponentOwnedStreamlineFiles(string? installPath)
    {
        var owned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(installPath)) return owned;
        foreach (var f in Models.RhiInstallManifest.GetComponentFiles(installPath, "ShortFuse"))
            if (KnownStreamlineDlls.Contains(Path.GetFileName(f), StringComparer.OrdinalIgnoreCase))
                owned.Add(Path.GetFileName(f));
        return owned;
    }

    public int RestoreStreamline(string gameFolder, string? installPath = null)
    {
        var kept = RestoreStreamline(gameFolder, installPath, out var failed);
        if (failed) throw DlssSwapException.From(gameFolder, new IOException());
        return kept;
    }

    public int RestoreStreamline(string gameFolder, string? installPath, out bool failed)
    {
        failed = false;
        int restored = 0;
        var local = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var owned = ComponentOwnedStreamlineFiles(installPath);
        // Files left alone for another component; the AppData zip must not overwrite them either.
        var keptNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var slDll in KnownStreamlineDlls)
        {
            var dllPath = Path.Combine(gameFolder, slDll);
            var backupPath = dllPath + BackupExtension;

            if (owned.Contains(slDll) && (File.Exists(dllPath) || File.Exists(backupPath)))
            {
                keptNames.Add(slDll);
                CrashReporter.Log($"[DlssStreamlineService.RestoreStreamline] Kept '{dllPath}' — deployed by ShortFuse");
                continue;
            }

            if (File.Exists(backupPath))
            {
                // A 0-byte .original is a sentinel (another component placed this file); moving it
                // over the DLL would leave an empty sl.*.dll.
                long backupLen;
                try { backupLen = new FileInfo(backupPath).Length; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    failed = true;
                    CrashReporter.Log($"[DlssStreamlineService.RestoreStreamline] Kept '{dllPath}' — could not read backup ({ex.Message})");
                    keptNames.Add(slDll);
                    continue;
                }
                if (backupLen == 0)
                {
                    keptNames.Add(slDll);
                    CrashReporter.Log($"[DlssStreamlineService.RestoreStreamline] Kept '{dllPath}' — placed by an RHI component (0-byte .original)");
                    continue;
                }
                local.Add(slDll);
            }
        }

        // Choose a source per DLL. Leave local originals in place until ZIP extraction
        // succeeds so an interrupted restore cannot lose their precedence on retry.
        var appDataBackup = GetStreamlineAppDataBackupPath(gameFolder);
        if (appDataBackup != null && File.Exists(appDataBackup))
        {
            try
            {
                using var zip = ZipFile.OpenRead(appDataBackup);
                foreach (var entry in zip.Entries)
                {
                    if (!KnownStreamlineDlls.Contains(entry.Name, StringComparer.OrdinalIgnoreCase)
                        || keptNames.Contains(entry.Name) || local.Contains(entry.Name)) continue;
                    var path = FileHelper.SafeCombine(gameFolder, entry.Name);
                    if (path == null || !File.Exists(path)) continue;
                    var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    try
                    {
                        entry.ExtractToFile(temp);
                        File.Move(temp, path, overwrite: true);
                        restored++;
                    }
                    finally { File.Delete(temp); }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                failed = true;
                CrashReporter.Log($"[DlssStreamlineService.RestoreStreamline] ZIP restore failed: {ex.Message}");
            }
        }

        if (!failed)
        {
            foreach (var name in local)
            {
                var path = Path.Combine(gameFolder, name);
                try
                {
                    var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    try
                    {
                        File.Copy(path + BackupExtension, temp);
                        File.Move(temp, path, overwrite: true);
                    }
                    finally { File.Delete(temp); }
                    restored++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    failed = true;
                    CrashReporter.Log($"[DlssStreamlineService.RestoreStreamline] Failed to restore '{path}': {ex.Message}");
                }
            }
        }

        if (failed)
        {
            // The backups that weren't used are still there, so it can be tried again
            CrashReporter.Log($"[DlssStreamlineService.RestoreStreamline] Streamline in '{gameFolder}' was not fully restored ({restored} file(s) put back)");
            return keptNames.Count;
        }
        CrashReporter.Log($"[DlssStreamlineService.RestoreStreamline] Restored Streamline in '{gameFolder}'");

        // The game's own files are back: drop the AppData copy so the next swap backs up what the game
        // has then (a game update replaces its Streamline files; an old zip would put outdated ones back).
        // Kept while a component still holds some of the files: the zip has the game's own copies of those.
        if (restored > 0 && keptNames.Count == 0)
            DeleteStreamlineAppDataBackup(gameFolder);

        foreach (var name in local)
        {
            try { File.Delete(Path.Combine(gameFolder, name + BackupExtension)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed = true;
                CrashReporter.Log($"[DlssStreamlineService.RestoreStreamline] Could not remove backup for '{name}': {ex.Message}");
            }
        }

        // Remove custom marker since we're reverting to originals
        RemoveCustomStreamlineMarker(gameFolder);
        return keptNames.Count;
    }

    private static bool IsCoreStreamlineDll(string fileName) =>
        fileName.Equals(StreamlineIndicator, StringComparison.OrdinalIgnoreCase)
        || fileName.Equals("sl.interposer.dll", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// True when <paramref name="filePath"/> cannot be opened for reading due to an explicit permission/ACL block
    /// (e.g. ZeroHook denying Everyone ReadAndExecute on sl.deepdvc.dll). Returns false on sharing violations (IOException)
    /// so locked-by-running-game files still surface the normal close-game error.
    /// </summary>
    private static bool IsAclBlockedForRead(string filePath)
    {
        try
        {
            using var _ = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>
    /// Backs up the game's current Streamline DLLs to %LocalAppData%\RHI\StreamlineBackups\{hash}.zip
    /// adding newly present plugins without replacing earlier originals.
    /// Written to a temp file and moved into place, so a failed write never leaves a partial zip that
    /// counts as the backup. Returns false when the backup couldn't be made (the caller must not overwrite).
    /// Individual optional Streamline plugins with an explicit read-access block (e.g. sl.deepdvc.dll blocked
    /// via NTFS Deny ACL by ZeroHook) are skipped and reported in <paramref name="skippedAccessDenied"/> so the
    /// caller leaves them untouched while updating the rest of Streamline.
    /// </summary>
    private static bool BackupStreamlineToAppData(string gameFolder, out HashSet<string> skippedAccessDenied, out HashSet<string> covered)
        => BackupStreamlineToZip(gameFolder, GetStreamlineAppDataBackupPath(gameFolder), out skippedAccessDenied, out covered);

    internal static bool BackupStreamlineToZip(string gameFolder, string? backupZip)
        => BackupStreamlineToZip(gameFolder, backupZip, out _);

    internal static bool BackupStreamlineToZip(string gameFolder, string? backupZip, out HashSet<string> skippedAccessDenied)
        => BackupStreamlineToZip(gameFolder, backupZip, out skippedAccessDenied, out _);

    private static readonly object StreamlineBackupGate = new();

    private static bool BackupStreamlineToZip(string gameFolder, string? backupZip,
        out HashSet<string> skippedAccessDenied, out HashSet<string> covered)
    {
        skippedAccessDenied = new(StringComparer.OrdinalIgnoreCase);
        covered = new(StringComparer.OrdinalIgnoreCase);
        if (backupZip == null) return false;
        var tmp = backupZip + "." + Guid.NewGuid().ToString("N") + ".tmp";
        lock (StreamlineBackupGate)
            return WriteStreamlineBackup(gameFolder, backupZip, tmp, skippedAccessDenied, covered);
    }

    private static bool WriteStreamlineBackup(string gameFolder, string backupZip, string tmp,
        HashSet<string> skippedAccessDenied, HashSet<string> covered)
    {
        try
        {
            if (File.Exists(backupZip))
            {
                try
                {
                    using var existing = ZipFile.OpenRead(backupZip);
                    foreach (var entry in existing.Entries)
                        covered.Add(entry.FullName);
                }
                catch (InvalidDataException ex)
                {
                    covered.Clear();
                    CrashReporter.Log($"[DlssStreamlineService.BackupStreamlineToZip] Rebuilding broken ZIP: {ex.Message}");
                }
            }

            var missing = KnownStreamlineDlls.Where(name =>
                !covered.Contains(name) && File.Exists(Path.Combine(gameFolder, name))).ToList();
            if (missing.Count == 0) return true;

            Directory.CreateDirectory(Path.GetDirectoryName(backupZip)!);
            if (covered.Count > 0) File.Copy(backupZip, tmp);
            int backed = 0;
            using (var zip = ZipFile.Open(tmp, covered.Count > 0 ? ZipArchiveMode.Update : ZipArchiveMode.Create))
            {
                foreach (var slDll in missing)
                {
                    var src = Path.Combine(gameFolder, slDll);
                    if (!File.Exists(src)) continue;

                    FileStream srcStream;
                    try
                    {
                        srcStream = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.Read);
                    }
                    catch (UnauthorizedAccessException ex) when (!IsCoreStreamlineDll(slDll))
                    {
                        skippedAccessDenied.Add(slDll);
                        CrashReporter.Log($"[DlssStreamlineService] Skipped '{slDll}' during AppData backup (access denied, e.g. ACL-blocked) — {ex.Message}");
                        continue;
                    }

                    using (srcStream)
                    {
                        var entry = zip.CreateEntry(slDll, System.IO.Compression.CompressionLevel.Fastest);
                        var stamp = File.GetLastWriteTime(src);
                        if (stamp.Year is >= 1980 and <= 2107) entry.LastWriteTime = stamp;
                        using var entryStream = entry.Open();
                        srcStream.CopyTo(entryStream);
                        covered.Add(slDll);
                        backed++;
                    }
                }
            }

            if (backed == 0)
            {
                File.Delete(tmp); // nothing backed up — remove empty zip
                if (skippedAccessDenied.Count > 0 && covered.Count == 0)
                {
                    CrashReporter.Log($"[DlssStreamlineService] AppData backup failed for '{gameFolder}' — all present Streamline DLLs were inaccessible");
                    return false;
                }
                return true;
            }
            File.Move(tmp, backupZip, overwrite: true);
            CrashReporter.Log($"[DlssStreamlineService] AppData backup created for '{gameFolder}' ({backed} files → {backupZip}"
                + (skippedAccessDenied.Count > 0 ? $", skipped {skippedAccessDenied.Count} ACL-blocked optional DLL(s))" : ")"));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            CrashReporter.Log($"[DlssStreamlineService] AppData backup failed for '{gameFolder}' — {ex.Message}");
            try { if (File.Exists(tmp)) File.Delete(tmp); }
            catch (Exception ex2) when (ex2 is IOException or UnauthorizedAccessException)
            { CrashReporter.Log($"[DlssStreamlineService] Couldn't delete '{tmp}' — {ex2.Message}"); }
            return false;
        }
    }

    private static void DeleteStreamlineAppDataBackup(string gameFolder)
    {
        var zip = GetStreamlineAppDataBackupPath(gameFolder);
        if (zip == null || !File.Exists(zip)) return;
        try
        {
            File.Delete(zip);
            CrashReporter.Log($"[DlssStreamlineService] AppData backup removed after restore for '{gameFolder}'");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[DlssStreamlineService] Couldn't remove AppData backup '{zip}' — {ex.Message}");
        }
    }

    /// <summary>Returns the appdata backup zip path for a game folder, using an 8-char hash of the full path as key.</summary>
    internal static string? GetStreamlineAppDataBackupPath(string gameFolder)
    {
        if (string.IsNullOrEmpty(gameFolder)) return null;
        var normalized = Path.GetFullPath(gameFolder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).ToLowerInvariant();
        var hashBytes = System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(normalized));
        var hash = Convert.ToHexString(hashBytes)[..8];
        return Path.Combine(StreamlineBackupsDir, hash + ".zip");
    }

    /// <summary>True when RHI has the game's own Streamline files saved (a version swap's only backup).</summary>
    internal static bool HasStreamlineAppDataBackup(string? gameFolder)
        => !string.IsNullOrEmpty(gameFolder)
           && GetStreamlineAppDataBackupPath(gameFolder) is { } zip && File.Exists(zip);

    /// <summary>True when <c>RestoreStreamline</c> has something to put back in <paramref name="gameFolder"/>.</summary>
    internal static bool HasStreamlineBackup(string? gameFolder)
        => HasStreamlineAppDataBackup(gameFolder)
           || (!string.IsNullOrEmpty(gameFolder)
               && KnownStreamlineDlls.Any(dll => File.Exists(Path.Combine(gameFolder, dll + BackupExtension))));

    public int RestoreAll(DlssDetectionResult detection, string? installPath = null)
    {
        int kept = 0;
        if (detection.DlssPath != null && !Restore(detection.DlssPath, installPath)) kept++;
        if (detection.DlssdPath != null && !Restore(detection.DlssdPath, installPath)) kept++;
        if (detection.DlssgPath != null && !Restore(detection.DlssgPath, installPath)) kept++;
        if (detection.DlssnrPath != null && !Restore(detection.DlssnrPath, installPath)) kept++;
        if (detection.StreamlineFolder != null) kept += RestoreStreamline(detection.StreamlineFolder, installPath);
        return kept;
    }

    // ── Private helpers ───────────────────────────────────────────────────────

    /// <summary>
    /// Backs up the target file (if no backup exists) and replaces it with the source.
    /// Throws <see cref="DlssSwapException"/> if the game folder can't be written to.
    /// On failure the game's original DLL is put back, so the game is never left without one.
    /// </summary>
    /// <summary>
    /// Replaces an nvngx_dlssnr.dll. When the NR Cost Scaler is installed beside it, the file is the
    /// Cost Scaler's proxy, so the real DLL behind it is replaced instead
    /// (<see cref="DlssNrCostScalerService.ReplaceRealNrDll"/>).
    /// </summary>
    private void ReplaceNrDll(string dllPath, string sourcePath)
    {
        try
        {
            if (DlssNrCostScalerService.ReplaceRealNrDll(dllPath, sourcePath)) return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[DlssStreamlineService.ReplaceNrDll] Failed to write the NR DLL behind the Cost Scaler for '{dllPath}' — {ex.GetType().Name}: {ex.Message}");
            throw DlssSwapException.From(dllPath, ex);
        }
        BackupAndReplace(dllPath, sourcePath);
    }

    private void BackupAndReplace(string targetPath, string sourcePath)
    {
        // The detected path can be stale (game moved/updated — WindowsApps paths change
        // version on every update). Check before touching anything.
        var dir = Path.GetDirectoryName(targetPath);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            throw DlssSwapException.From(targetPath, new DirectoryNotFoundException($"Folder not found: '{dir}'"));

        var backup = targetPath + BackupExtension;
        bool hadBackup = File.Exists(backup);

        // SentinelBackup handles all three cases:
        //   file exists, no .original  → real backup (File.Move)
        //   file exists, .original exists → no-op (preserve existing backup)
        //   file absent → 0-byte sentinel so Restore knows to clean up entirely
        try
        {
            // Throws when the game's own file couldn't be moved aside: the copy must not run then
            AuxInstallService.SentinelBackup(targetPath);
            File.Copy(sourcePath, targetPath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (!hadBackup) UndoBackup(targetPath, backup);
            CrashReporter.Log($"[DlssStreamlineService.BackupAndReplace] Failed to write '{targetPath}' — {ex.GetType().Name}: {ex.Message}");
            throw DlssSwapException.From(targetPath, ex);
        }
    }

    /// <summary>
    /// Reverses a backup made moments ago by <see cref="AuxInstallService.SentinelBackup"/>
    /// after the replacement copy failed: moves the original back, or removes the 0-byte sentinel.
    /// </summary>
    private static void UndoBackup(string targetPath, string backup)
    {
        try
        {
            if (!File.Exists(backup) || File.Exists(targetPath)) return;
            if (new FileInfo(backup).Length > 0)
                File.Move(backup, targetPath);
            else
                File.Delete(backup);
            CrashReporter.Log($"[DlssStreamlineService.UndoBackup] Restored original after failed swap: '{targetPath}'");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[DlssStreamlineService.UndoBackup] Could not restore '{targetPath}' — {ex.Message}");
        }
    }

    /// <summary>
    /// Downloads a zip from the given URL, extracts the single DLL, and places it in the cache dir.
    /// </summary>
    private async Task DownloadAndCacheAsync(string url, string cacheDir, string expectedDllName)
    {
        try
        {
            Directory.CreateDirectory(cacheDir);
            var tempZip = Path.Combine(cacheDir, "download.zip.tmp");

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(120));
            using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                CrashReporter.Log($"[DlssStreamlineService.DownloadAndCacheAsync] Download failed ({response.StatusCode}) for {url}");
                return;
            }

            using (var stream = await response.Content.ReadAsStreamAsync(cts.Token).ConfigureAwait(false))
            using (var file = new FileStream(tempZip, FileMode.Create, FileAccess.Write, FileShare.None, 1024 * 1024, useAsync: true))
            {
                await stream.CopyToAsync(file, cts.Token).ConfigureAwait(false);
            }

            // Extract the DLL from the zip
            using (var zip = ZipFile.OpenRead(tempZip))
            {
                var entry = zip.Entries.FirstOrDefault(e =>
                    string.Equals(Path.GetFileName(e.FullName), expectedDllName, StringComparison.OrdinalIgnoreCase));

                if (entry != null)
                {
                    // Through a temp file: a failed extraction never leaves a partial DLL that File.Exists accepts
                    await FileHelper.WriteStreamAtomicAsync(entry.Open, Path.Combine(cacheDir, expectedDllName), entry.Length).ConfigureAwait(false);
                    CrashReporter.Log($"[DlssStreamlineService.DownloadAndCacheAsync] Cached {expectedDllName} to '{cacheDir}'");
                }
                else
                {
                    CrashReporter.Log($"[DlssStreamlineService.DownloadAndCacheAsync] '{expectedDllName}' not found in zip from {url}");
                }
            }

            // Clean up temp zip
            try { File.Delete(tempZip); } catch (Exception) { /* temp file in %TEMP%; a leftover is harmless */ }
        }
        catch (OperationCanceledException)
        {
            CrashReporter.Log($"[DlssStreamlineService.DownloadAndCacheAsync] Download timed out for {url}");
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssStreamlineService.DownloadAndCacheAsync] Error — {ex.Message}");
        }
    }

    /// <summary>
    /// Downloads a Streamline zip and extracts all sl.*.dll files to the cache dir (flat).
    /// </summary>
    private async Task DownloadAndCacheStreamlineAsync(string url, string cacheDir)
    {
        try
        {
            Directory.CreateDirectory(cacheDir);
            var tempZip = Path.Combine(cacheDir, "download.zip.tmp");

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(120));
            using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                CrashReporter.Log($"[DlssStreamlineService.DownloadAndCacheStreamlineAsync] Download failed ({response.StatusCode}) for {url}");
                return;
            }

            using (var stream = await response.Content.ReadAsStreamAsync(cts.Token).ConfigureAwait(false))
            using (var file = new FileStream(tempZip, FileMode.Create, FileAccess.Write, FileShare.None, 1024 * 1024, useAsync: true))
            {
                await stream.CopyToAsync(file, cts.Token).ConfigureAwait(false);
            }

            // Extract all sl.*.dll files from the zip (flat structure) into a temp folder first, then move them in
            // with the files the cache check looks for (sl.common.dll, sl.interposer.dll) last: a failed extraction
            // never leaves a partial set that File.Exists accepts as cached.
            int extracted = 0;
            var partialDir = Path.Combine(cacheDir, "_partial");
            try
            {
                if (Directory.Exists(partialDir)) Directory.Delete(partialDir, recursive: true);
                Directory.CreateDirectory(partialDir);
                using (var zip = ZipFile.OpenRead(tempZip))
                {
                    foreach (var entry in zip.Entries)
                    {
                        var fileName = Path.GetFileName(entry.FullName);
                        if (KnownStreamlineDlls.Contains(fileName, StringComparer.OrdinalIgnoreCase))
                        {
                            await FileHelper.WriteStreamAtomicAsync(entry.Open, Path.Combine(partialDir, fileName), entry.Length).ConfigureAwait(false);
                            extracted++;
                        }
                    }
                }
                static int CheckOrder(string name) =>
                    name.Equals(StreamlineIndicator, StringComparison.OrdinalIgnoreCase) ? 2
                    : name.Equals("sl.common.dll", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
                foreach (var file in Directory.GetFiles(partialDir).OrderBy(f => CheckOrder(Path.GetFileName(f))))
                    File.Move(file, Path.Combine(cacheDir, Path.GetFileName(file)), overwrite: true);
            }
            finally
            {
                try { if (Directory.Exists(partialDir)) Directory.Delete(partialDir, recursive: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { CrashReporter.Log($"[DlssStreamlineService.DownloadAndCacheStreamlineAsync] Couldn't remove '{partialDir}' — {ex.Message}"); }
            }

            CrashReporter.Log($"[DlssStreamlineService.DownloadAndCacheStreamlineAsync] Cached {extracted} Streamline DLLs to '{cacheDir}'");

            // Clean up temp zip
            try { File.Delete(tempZip); } catch (Exception) { /* temp file in %TEMP%; a leftover is harmless */ }
        }
        catch (OperationCanceledException)
        {
            CrashReporter.Log($"[DlssStreamlineService.DownloadAndCacheStreamlineAsync] Download timed out for {url}");
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssStreamlineService.DownloadAndCacheStreamlineAsync] Error — {ex.Message}");
        }
    }

    // ── Custom Streamline marker ──────────────────────────────────────────────

    private const string CustomStreamlineMarker = "_rhi_custom_streamline";

    /// <summary>Returns true if the custom Streamline marker file exists in the game folder.</summary>
    public static bool IsCustomStreamlineActive(string gameFolder)
        => File.Exists(Path.Combine(gameFolder, CustomStreamlineMarker));

    private static void WriteCustomStreamlineMarker(string gameFolder)
    {
        try { File.WriteAllText(Path.Combine(gameFolder, CustomStreamlineMarker), "Custom Streamline deployed by RHI"); }
        catch (Exception ex) { CrashReporter.Log($"[DlssStreamlineService.WriteCustomStreamlineMarker] Failed to write marker in '{gameFolder}' — {ex.Message}"); }
    }

    private static void RemoveCustomStreamlineMarker(string gameFolder)
    {
        try { var path = Path.Combine(gameFolder, CustomStreamlineMarker); if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) { CrashReporter.Log($"[DlssStreamlineService.RemoveCustomStreamlineMarker] Failed to remove marker in '{gameFolder}' — {ex.Message}"); }
    }
}
