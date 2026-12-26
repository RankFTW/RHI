// NvAppOverrideLimitService.cs -- removes the NVIDIA App's per-game "no DLSS override" flags so
// the App stops resetting DLSS presets/versions set by RHI (or Profile Inspector) on games NVIDIA
// hasn't approved. Same edits as JPersson77's nVAppAppApp.ps1: flip the Disable_*_Override flags in
// ApplicationStorage.json and every fingerprint.db, lock fingerprint.db read-only, then restart the
// two NVIDIA container services so they reload the files.

using System.Text;
using System.Text.RegularExpressions;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

public static class NvAppOverrideLimitService
{
    public sealed record Result(bool Success, string Message);

    private const string OriginalBackupFolderName = "original";

    private static readonly string NvBackendDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NVIDIA Corporation", "NVIDIA app", "NvBackend");

    private static readonly string BackupRoot = RhiPaths.Combine("NvAppBackup");

    private static readonly string[] ServiceNames = { "NVDisplay.ContainerLocalSystem", "NvContainerLocalSystem" };

    // "Disable_SR_Override":true  →  false   (whitespace tolerant)
    private static readonly Regex JsonFlag = new(
        @"(""Disable_(?:FG|RR|SR|RR_Model|SR_Model)_Override""\s*:\s*)true\b", RegexOptions.Compiled);

    private static readonly Regex JsonAnyFlag = new(
        @"""Disable_(?:FG|RR|SR|RR_Model|SR_Model)_Override""\s*:\s*(?:true|false)\b", RegexOptions.Compiled);

    // <Disable_SR_Override>1</Disable_SR_Override>  →  0
    private static readonly Regex XmlFlag = new(
        @"(<Disable_(FG|RR|SR|RR_Model|SR_Model)_Override>)\s*1\s*(</Disable_\2_Override>)", RegexOptions.Compiled);

    private static readonly Regex XmlAnyFlag = new(
        @"<Disable_(FG|RR|SR|RR_Model|SR_Model)_Override>\s*[01]\s*</Disable_\1_Override>", RegexOptions.Compiled);

    public static bool IsNvidiaAppInstalled => Directory.Exists(NvBackendDir);

    /// <summary>Patches the files and restarts the services. Runs file work only; call off the UI thread.</summary>
    public static Result RemoveLimits()
        => RemoveLimitsCore(NvBackendDir, BackupRoot, RestartServices);

    internal static Result RemoveLimitsCore(string nvBackendDir, string backupRoot, Func<string?> restartServices)
    {
        try
        {
            if (!Directory.Exists(nvBackendDir))
                return new Result(false, L("The NVIDIA App isn't installed for this Windows user, so there's nothing to change."));

            var files = new List<(string Path, bool IsJson)>();
            var json = Path.Combine(nvBackendDir, "ApplicationStorage.json");
            if (File.Exists(json)) files.Add((json, true));
            foreach (var db in EnumerateFingerprintDbs(nvBackendDir))
                files.Add((db, false));
            if (files.Count == 0)
                return new Result(false, L("Couldn't find the NVIDIA App's settings files. Open the NVIDIA App once, then try again."));

            string? backupDir = null;
            var originalDir = Path.Combine(backupRoot, OriginalBackupFolderName);
            bool saveOriginal = !Directory.Exists(originalDir);
            int totalFlagsFound = 0, changedFlags = 0, changedFiles = 0, skipped = 0;
            foreach (var (path, isJson) in files)
            {
                var bytes = File.ReadAllBytes(path);
                if (!TryDecodeTextFile(bytes, out var text, out var encoding))
                {
                    // Not a supported text file (format changed): leave it alone rather than risk corrupting it
                    CrashReporter.Log($"[NvAppOverrideLimitService.RemoveLimits] Skipped non-text file {path}");
                    skipped++;
                    continue;
                }

                int flagsFoundInFile = (isJson ? JsonAnyFlag : XmlAnyFlag).Matches(text).Count;
                totalFlagsFound += flagsFoundInFile;

                int count = 0;
                var updated = isJson
                    ? JsonFlag.Replace(text, m => { count++; return m.Groups[1].Value + "false"; })
                    : XmlFlag.Replace(text, m => { count++; return m.Groups[1].Value + "0" + m.Groups[3].Value; });

                if (count > 0)
                {
                    backupDir ??= CreateBackupDir(backupRoot);
                    BackupFile(nvBackendDir, path, backupDir);
                    if (saveOriginal)
                        BackupFile(nvBackendDir, path, originalDir);
                    var outBytes = EncodeTextFile(updated, encoding);
                    WriteFileAtomic(path, outBytes);
                    changedFlags += count;
                    changedFiles++;
                    CrashReporter.Log($"[NvAppOverrideLimitService.RemoveLimits] {path}: {count} flag(s) cleared");
                }
                // Only lock fingerprint.db when the file actually contains the expected override flags
                if (!isJson && flagsFoundInFile > 0) SetReadOnly(path, true);
            }

            if (changedFlags == 0)
            {
                return totalFlagsFound == 0 || skipped > 0
                    ? new Result(false, L("The NVIDIA App's files are in a format RHI doesn't recognise, so nothing was changed. A newer NVIDIA App may have changed how it stores these settings."))
                    : new Result(true, L("The limits are already removed. Nothing needed changing."));
            }

            PruneBackups(backupRoot, 5);
            var restart = restartServices();
            CrashReporter.Log($"[NvAppOverrideLimitService.RemoveLimits] {changedFlags} flag(s) cleared in {changedFiles} file(s), backup in {backupDir}");
            var msg = L("The NVIDIA App will no longer reset DLSS overrides on games it doesn't support. " +
                      "A backup of its original files is in {0}.", backupDir);
            return restart == null
                ? new Result(true, msg + "\n\n" + L("The NVIDIA services were restarted. Run this again after a driver or NVIDIA App update."))
                : new Result(false, msg + "\n\n" + restart);
        }
        catch (UnauthorizedAccessException ex)
        {
            CrashReporter.Log($"[NvAppOverrideLimitService.RemoveLimits] Access denied: {ex.Message}");
            return new Result(false, L("Windows didn't allow RHI to change the NVIDIA App's files. Close the NVIDIA App and try again."));
        }
        catch (IOException ex)
        {
            CrashReporter.Log($"[NvAppOverrideLimitService.RemoveLimits] IO error: {ex.Message}");
            return new Result(false, L("A file was in use and couldn't be changed. Close the NVIDIA App and try again.") + "\n\n" + ex.Message);
        }
    }

    internal static string BuildRestartServicesScript()
    {
        var names = string.Join("','", ServiceNames);
        return "$ok = $true; foreach ($n in @('" + names + "')) { " +
               "$s = Get-Service -Name $n -ErrorAction SilentlyContinue; " +
               "if ($s -and $s.Status -eq 'Running') { " +
               "try { Restart-Service -Force -Name $n -ErrorAction Stop } catch { $ok = $false } } }; " +
               "if (-not $ok) { exit 1 }";
    }

    /// <summary>Restarts running NVIDIA container services via ElevatedScript. Returns null on success, else a user-facing message.</summary>
    private static string? RestartServices()
    {
        bool ok = ElevatedScript.Run(BuildRestartServicesScript(), "NvAppOverrideLimitService.RestartServices", out bool cancelled, timeoutMs: 60_000);
        if (ok)
        {
            CrashReporter.Log("[NvAppOverrideLimitService.RestartServices] Services restarted");
            return null;
        }
        if (cancelled)
            return L("The NVIDIA services weren't restarted because the Windows admin prompt was cancelled. Restart your PC for the change to take effect.");
        return L("The NVIDIA services couldn't be restarted. Restart your PC for the change to take effect.");
    }

    private static IEnumerable<string> EnumerateFingerprintDbs(string rootDir)
    {
        var queue = new Queue<string>();
        queue.Enqueue(rootDir);
        while (queue.Count > 0)
        {
            var dir = queue.Dequeue();
            string[] files;
            try
            {
                files = Directory.GetFiles(dir, "fingerprint.db");
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                CrashReporter.Log($"[NvAppOverrideLimitService.EnumerateFingerprintDbs] Skipping files in '{dir}': {ex.Message}");
                files = Array.Empty<string>();
            }
            foreach (var f in files)
                yield return f;

            string[] subDirs;
            try
            {
                subDirs = Directory.GetDirectories(dir);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                CrashReporter.Log($"[NvAppOverrideLimitService.EnumerateFingerprintDbs] Skipping subdirectories in '{dir}': {ex.Message}");
                continue;
            }
            foreach (var sub in subDirs)
            {
                try
                {
                    if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0)
                    {
                        CrashReporter.Log($"[NvAppOverrideLimitService.EnumerateFingerprintDbs] Skipping reparse point '{sub}'");
                        continue;
                    }
                    queue.Enqueue(sub);
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
                {
                    CrashReporter.Log($"[NvAppOverrideLimitService.EnumerateFingerprintDbs] Could not inspect '{sub}': {ex.Message}");
                }
            }
        }
    }

    private static bool TryDecodeTextFile(byte[] bytes, out string text, out Encoding encoding)
    {
        text = "";
        encoding = new UTF8Encoding(false, throwOnInvalidBytes: true);
        if (bytes.Length >= 4 && ((bytes[0] == 0xFF && bytes[1] == 0xFE && bytes[2] == 0x00 && bytes[3] == 0x00)
                               || (bytes[0] == 0x00 && bytes[1] == 0x00 && bytes[2] == 0xFE && bytes[3] == 0xFF)))
            return false; // UTF-32 unsupported

        int offset = 0;
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            encoding = new UTF8Encoding(true, throwOnInvalidBytes: true);
            offset = 3;
        }
        else if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            encoding = new UnicodeEncoding(false, true, throwOnInvalidBytes: true);
            offset = 2;
        }
        else if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            encoding = new UnicodeEncoding(true, true, throwOnInvalidBytes: true);
            offset = 2;
        }
        else if (Array.IndexOf(bytes, (byte)0) >= 0)
        {
            return false;
        }

        try
        {
            text = encoding.GetString(bytes, offset, bytes.Length - offset);
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    private static byte[] EncodeTextFile(string text, Encoding encoding)
    {
        var preamble = encoding.GetPreamble();
        var body = encoding.GetBytes(text);
        if (preamble.Length == 0) return body;
        var result = new byte[preamble.Length + body.Length];
        Buffer.BlockCopy(preamble, 0, result, 0, preamble.Length);
        Buffer.BlockCopy(body, 0, result, preamble.Length, body.Length);
        return result;
    }

    private static void WriteFileAtomic(string path, byte[] outBytes)
    {
        var tmpPath = path + ".rhi.tmp";
        try
        {
            using (var fs = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(outBytes, 0, outBytes.Length);
                fs.Flush(flushToDisk: true);
            }
            SetReadOnly(path, false);
            File.Move(tmpPath, path, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tmpPath)) File.Delete(tmpPath); }
            catch (Exception cleanupEx) { CrashReporter.Log($"[NvAppOverrideLimitService.WriteFileAtomic] Cleanup failed for '{tmpPath}': {cleanupEx.Message}"); }
            throw;
        }
    }

    private static string CreateBackupDir(string backupRoot)
    {
        var stamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
        var dir = Path.Combine(backupRoot, stamp);
        int suffix = 1;
        while (Directory.Exists(dir))
        {
            dir = Path.Combine(backupRoot, $"{stamp}_{suffix}");
            suffix++;
        }
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void BackupFile(string nvBackendDir, string path, string backupDir)
    {
        var rel = Path.GetRelativePath(nvBackendDir, path);
        var dest = FileHelper.SafeCombine(backupDir, rel) ?? Path.Combine(backupDir, Path.GetFileName(path));
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        File.Copy(path, dest, overwrite: true);
        // Backups are restored by copying back, so don't keep the read-only flag on them
        SetReadOnly(dest, false);
    }

    private static void SetReadOnly(string path, bool readOnly)
    {
        var attr = File.GetAttributes(path);
        var updated = readOnly ? attr | FileAttributes.ReadOnly : attr & ~FileAttributes.ReadOnly;
        if (updated != attr) File.SetAttributes(path, updated);
    }

    private static void PruneBackups(string backupRoot, int keep)
    {
        try
        {
            var old = new DirectoryInfo(backupRoot).GetDirectories()
                .Where(d => !string.Equals(d.Name, OriginalBackupFolderName, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(d => d.Name, StringComparer.Ordinal).Skip(keep);
            foreach (var d in old) d.Delete(recursive: true);
        }
        catch (IOException ex) { CrashReporter.Log($"[NvAppOverrideLimitService.PruneBackups] {ex.Message}"); }
        catch (UnauthorizedAccessException ex) { CrashReporter.Log($"[NvAppOverrideLimitService.PruneBackups] {ex.Message}"); }
    }
}
