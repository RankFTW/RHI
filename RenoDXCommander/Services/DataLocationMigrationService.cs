// DataLocationMigrationService.cs — Moves RHI's data between %LocalAppData%\RHI and <installDir>\Data.
// Pure file operations so it can be unit-tested without WinUI.

namespace RenoDXCommander.Services;

public sealed record DataLocationScan(
    int FileCount,
    long TotalBytes,
    bool TargetHasExistingData,
    long TargetFreeBytes);

public sealed record DataLocationCopyResult(
    bool Success,
    int FilesCopied,
    int FilesSkipped,
    string? Error);

public static class DataLocationMigrationService
{
    internal const string DeferredCleanupFile = "rhi_cleanup_old_dir";

    private static readonly HashSet<string> TransientFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "rhi_shutdown_requested",
        "rhi_start_minimized",
        "rhi_pending_launch",
        PendingOpenHandOff.FileName,
        "rhi_restart_open_settings",
        DeferredCleanupFile,
    };

    /// <summary>Scans <paramref name="sourceDir"/> and checks whether <paramref name="targetDir"/> already contains data and enough free space.</summary>
    public static DataLocationScan Scan(string sourceDir, string targetDir)
    {
        int count = 0;
        long bytes = 0;
        if (Directory.Exists(sourceDir))
        {
            foreach (var file in EnumerateCopyableFiles(sourceDir))
            {
                try
                {
                    var fi = new FileInfo(file);
                    count++;
                    bytes += fi.Length;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    CrashReporter.Log($"[DataLocationMigration.Scan] Skipped '{Path.GetFileName(file)}' — {ex.Message}");
                }
            }
        }

        bool targetHasData = Directory.Exists(targetDir) && Directory.EnumerateFileSystemEntries(targetDir).Any();
        long freeBytes = -1;
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(targetDir));
            if (!string.IsNullOrEmpty(root))
                freeBytes = new DriveInfo(root).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            CrashReporter.Log($"[DataLocationMigration.Scan] Couldn't read free space — {ex.Message}");
        }

        return new DataLocationScan(count, bytes, targetHasData, freeBytes);
    }

    /// <summary>
    /// Copies all RHI data from <paramref name="sourceDir"/> to <paramref name="targetDir"/>.
    /// Skips transient signal/temp files and any locked active session log so the copy never fails on an open log handle.
    /// </summary>
    public static DataLocationCopyResult CopyData(
        string sourceDir,
        string targetDir,
        IProgress<(int Done, int Total, string CurrentFile)>? progress = null,
        CancellationToken ct = default)
    {
        if (!Directory.Exists(sourceDir))
        {
            Directory.CreateDirectory(targetDir);
            return new DataLocationCopyResult(true, 0, 0, null);
        }

        var files = EnumerateCopyableFiles(sourceDir).ToList();
        int total = files.Count;
        int copied = 0;
        int skipped = 0;

        try
        {
            Directory.CreateDirectory(targetDir);
            var activeLog = CrashReporter.CurrentSessionLogPath;

            for (int i = 0; i < files.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var src = files[i];
                var rel = Path.GetRelativePath(sourceDir, src);
                var dst = FileHelper.SafeCombine(targetDir, rel);
                if (dst == null) { skipped++; continue; }

                progress?.Report((i, total, rel));

                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                    File.Copy(src, dst, overwrite: true);
                    copied++;
                }
                catch (IOException ex) when (IsActiveLogOrLogFile(src, activeLog))
                {
                    // The active session log can be held open for writing by this process — safe to skip.
                    CrashReporter.Log($"[DataLocationMigration.CopyData] Skipped locked log '{rel}' — {ex.Message}");
                    skipped++;
                }
            }

            // Verify critical settings.json made it across if it existed in source
            var srcSettings = Path.Combine(sourceDir, "settings.json");
            var dstSettings = Path.Combine(targetDir, "settings.json");
            if (File.Exists(srcSettings) && !File.Exists(dstSettings))
                return new DataLocationCopyResult(false, copied, skipped, "Verification failed: settings.json was not copied.");

            progress?.Report((total, total, ""));
            return new DataLocationCopyResult(true, copied, skipped, null);
        }
        catch (OperationCanceledException)
        {
            return new DataLocationCopyResult(false, copied, skipped, "Cancelled.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[DataLocationMigration.CopyData] Failed — {ex.Message}");
            return new DataLocationCopyResult(false, copied, skipped, ex.Message);
        }
    }

    /// <summary>
    /// Best-effort deletion of the old data directory after a verified move.
    /// Any locked files (such as this process's open session log) are left for <see cref="StageDeferredCleanup"/>
    /// to finish on the next startup after this process exits.
    /// </summary>
    public static int TryDeleteDirectoryBestEffort(string dir)
    {
        if (!Directory.Exists(dir)) return 0;
        int remaining = 0;
        foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
        {
            try
            {
                File.SetAttributes(file, FileAttributes.Normal);
                File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                remaining++;
                CrashReporter.Log($"[DataLocationMigration.Delete] Deferred '{Path.GetFileName(file)}' — {ex.Message}");
            }
        }
        foreach (var sub in Directory.EnumerateDirectories(dir, "*", SearchOption.AllDirectories)
                     .OrderByDescending(d => d.Length))
        {
            try
            {
                if (!Directory.EnumerateFileSystemEntries(sub).Any())
                    Directory.Delete(sub, recursive: false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                CrashReporter.Log($"[DataLocationMigration.Delete] Couldn't remove subfolder '{sub}' — {ex.Message}");
            }
        }
        try
        {
            if (!Directory.EnumerateFileSystemEntries(dir).Any())
                Directory.Delete(dir, recursive: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[DataLocationMigration.Delete] Couldn't remove folder '{dir}' — {ex.Message}");
        }
        return remaining;
    }

    /// <summary>Records <paramref name="oldDir"/> in <paramref name="newDataDir"/> so the restarted RHI finishes removing any locked log files.</summary>
    public static void StageDeferredCleanup(string newDataDir, string oldDir)
    {
        try
        {
            Directory.CreateDirectory(newDataDir);
            File.WriteAllText(Path.Combine(newDataDir, DeferredCleanupFile), oldDir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[DataLocationMigration.StageDeferredCleanup] {ex.Message}");
        }
    }

    /// <summary>Called on startup in App.OnLaunched: removes any leftover old data folder staged before the restart.</summary>
    public static void RunDeferredCleanup(string activeDataDir)
    {
        var marker = Path.Combine(activeDataDir, DeferredCleanupFile);
        if (!File.Exists(marker)) return;
        try
        {
            var oldDir = File.ReadAllText(marker).Trim();
            File.Delete(marker);
            if (string.IsNullOrEmpty(oldDir)) return;
            // Safety: never delete the active data dir itself
            var normActive = Path.GetFullPath(activeDataDir).TrimEnd('\\');
            var normOld = Path.GetFullPath(oldDir).TrimEnd('\\');
            if (string.Equals(normActive, normOld, StringComparison.OrdinalIgnoreCase)) return;
            if (!Directory.Exists(oldDir)) return;
            int left = TryDeleteDirectoryBestEffort(oldDir);
            CrashReporter.Log($"[DataLocationMigration.RunDeferredCleanup] Cleaned '{oldDir}' (remaining={left})");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            CrashReporter.Log($"[DataLocationMigration.RunDeferredCleanup] {ex.Message}");
        }
    }

    private static IEnumerable<string> EnumerateCopyableFiles(string root)
    {
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            var name = Path.GetFileName(file);
            if (TransientFileNames.Contains(name)) continue;
            if (name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) continue;
            yield return file;
        }
    }

    private static bool IsActiveLogOrLogFile(string path, string activeLog) =>
        (!string.IsNullOrEmpty(activeLog) && string.Equals(path, activeLog, StringComparison.OrdinalIgnoreCase))
        || path.Contains($"{Path.DirectorySeparatorChar}logs{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase);

    public static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        double kb = bytes / 1024.0;
        if (kb < 1024) return $"{kb:0.#} KB";
        double mb = kb / 1024.0;
        if (mb < 1024) return $"{mb:0.#} MB";
        return $"{mb / 1024.0:0.##} GB";
    }
}
