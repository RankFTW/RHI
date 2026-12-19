// VramEvictClient.cs -- Named-pipe client for the RHI.QuickSwitch.addon64 / .addon32 ReShade add-on.
// Talks to \\.\pipe\RHI_QuickSwitch_<pid> right before NtSuspendProcess ("EVICT") and right
// after NtResumeProcess ("RESUME"). Zero injection: if the add-on isn't loaded in that game,
// Connect fails immediately (< 1 ms) and Suspend/Resume proceeds normally.
using System.IO.Pipes;
using System.Text;

namespace RenoDXCommander.Services;

internal static class VramEvictClient
{
    internal const string AddonFileName = "RHI.QuickSwitch.addon64";
    internal const string AddonFileName32 = "RHI.QuickSwitch.addon32";
    internal const string LegacyAddonFileName = "RHI.VramEvict.addon64";

    internal static string AddonFileNameFor(bool is32Bit) => is32Bit ? AddonFileName32 : AddonFileName;

    internal static string BundledAddonPath => AppPaths.InExeDir(AddonFileName);
    internal static string BundledAddonPathFor(bool is32Bit) => AppPaths.InExeDir(AddonFileNameFor(is32Bit));

    private static bool TryDeleteFile(string path, string context)
    {
        try
        {
            if (!File.Exists(path)) return false;
            File.Delete(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[VramEvictClient.{context}] Delete failed for '{path}' — {ex.Message}");
            return false;
        }
    }

    private static bool IsUpToDate(string src, string dst)
    {
        try
        {
            if (!File.Exists(dst)) return false;
            var s = new FileInfo(src);
            var d = new FileInfo(dst);
            return s.Length == d.Length && Math.Abs((s.LastWriteTimeUtc - d.LastWriteTimeUtc).TotalSeconds) < 2;
        }
        catch (Exception) { return false; }
    }

    private static void TryRemoveLegacyAddon(string installPath)
        => TryDeleteFile(Path.Combine(installPath, LegacyAddonFileName), nameof(TryRemoveLegacyAddon));

    internal static bool IsAddonInstalled(string? installPath, bool is32Bit = false, bool isVulkan = false)
    {
        var fileName = AddonFileNameFor(is32Bit);
        if (isVulkan)
        {
            try
            {
                if (File.Exists(Path.Combine(VulkanLayerService.LayerDirectory, fileName)))
                    return true;
            }
            catch (Exception) { }
        }
        if (string.IsNullOrWhiteSpace(installPath)) return false;
        try { return File.Exists(Path.Combine(installPath, fileName)); }
        catch (Exception) { return false; }
    }

    internal static bool SyncSingleFolder(string? installPath, bool enable, bool is32Bit = false, bool isVulkan = false)
    {
        if (isVulkan)
            return SyncVulkanLayer(enable, is32Bit);

        if (string.IsNullOrWhiteSpace(installPath) || !Directory.Exists(installPath)) return false;
        if (installPath.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase)) return false;
        TryRemoveLegacyAddon(installPath);
        var dst = Path.Combine(installPath, AddonFileNameFor(is32Bit));
        var otherArchDst = Path.Combine(installPath, AddonFileNameFor(!is32Bit));
        try
        {
            if (enable)
            {
                bool removedWrongArch = TryDeleteFile(otherArchDst, nameof(SyncSingleFolder));
                var src = BundledAddonPathFor(is32Bit);
                if (!File.Exists(src)) return removedWrongArch;
                if (IsUpToDate(src, dst)) return removedWrongArch;
                File.Copy(src, dst, overwrite: true);
                return true;
            }
            bool removedPrimary = TryDeleteFile(dst, nameof(SyncSingleFolder));
            bool removedOther = TryDeleteFile(otherArchDst, nameof(SyncSingleFolder));
            return removedPrimary || removedOther;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[VramEvictClient.SyncSingleFolder] {(enable ? "Copy" : "Delete")} failed for '{dst}' — {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Installs or removes <c>RHI.QuickSwitch.addon64</c> / <c>.addon32</c> in the global Vulkan ReShade
    /// layer folder (<c>C:\ProgramData\ReShade\</c>). Uses <see cref="AuxInstallService.CopyFileWithElevation"/>
    /// when direct access is denied.
    /// </summary>
    internal static bool SyncVulkanLayer(bool enable, bool is32Bit = false)
    {
        var dir = VulkanLayerService.LayerDirectory;
        if (!Directory.Exists(dir)) return false;
        var dst = Path.Combine(dir, AddonFileNameFor(is32Bit));
        try
        {
            if (enable)
            {
                var src = BundledAddonPathFor(is32Bit);
                if (!File.Exists(src)) return false;
                if (IsUpToDate(src, dst)) return false;
                AuxInstallService.CopyFileWithElevation(src, dst);
                return true;
            }
            if (File.Exists(dst))
            {
                File.Delete(dst);
                return true;
            }
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[VramEvictClient.SyncVulkanLayer] {(enable ? "Copy" : "Delete")} failed for '{dst}' — {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Installs or removes the matching 64-bit / 32-bit Quick Switch add-on across the given game targets
    /// (including <c>C:\ProgramData\ReShade\</c> for Vulkan games). Returns (changed, failed).
    /// </summary>
    internal static (int Changed, int Failed) SyncAddonToTargets(
        IEnumerable<(string Folder, bool Is32Bit, bool IsVulkan)> targets, bool enable)
    {
        int changed = 0, failed = 0;
        var seenFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool syncedVulkan64 = false, syncedVulkan32 = false;

        foreach (var (folder, is32Bit, isVulkan) in targets)
        {
            if (isVulkan)
            {
                if (is32Bit)
                {
                    if (syncedVulkan32) continue;
                    syncedVulkan32 = true;
                }
                else
                {
                    if (syncedVulkan64) continue;
                    syncedVulkan64 = true;
                }
                if (SyncVulkanLayer(enable, is32Bit)) changed++;
                continue;
            }

            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) continue;
            if (folder.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase)) continue;
            var key = $"{folder}|{is32Bit}";
            if (!seenFolders.Add(key)) continue;

            TryRemoveLegacyAddon(folder);
            var dst = Path.Combine(folder, AddonFileNameFor(is32Bit));
            var otherArchDst = Path.Combine(folder, AddonFileNameFor(!is32Bit));
            try
            {
                if (enable)
                {
                    bool removedWrongArch = TryDeleteFile(otherArchDst, nameof(SyncAddonToTargets));
                    var src = BundledAddonPathFor(is32Bit);
                    if (!File.Exists(src)) { failed++; continue; }
                    if (!IsUpToDate(src, dst))
                    {
                        File.Copy(src, dst, overwrite: true);
                        changed++;
                    }
                    else if (removedWrongArch)
                    {
                        changed++;
                    }
                }
                else
                {
                    bool r1 = TryDeleteFile(dst, nameof(SyncAddonToTargets));
                    bool r2 = TryDeleteFile(otherArchDst, nameof(SyncAddonToTargets));
                    if (r1 || r2) changed++;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed++;
                CrashReporter.Log($"[VramEvictClient.SyncAddonToTargets] {(enable ? "Copy" : "Delete")} failed for '{dst}' — {ex.Message}");
            }
        }
        CrashReporter.Log($"[VramEvictClient.SyncAddonToTargets] enable={enable}: changed={changed}, failed={failed}");
        return (changed, failed);
    }

    internal static string? TryPing(int pid, int timeoutMs = 500)
        => SendCommand(pid, "PING", timeoutMs);

    internal static string? TryEvict(int pid, int timeoutMs = 4000)
        => SendCommand(pid, "EVICT", timeoutMs);

    internal static string? TryMakeResident(int pid, int timeoutMs = 5000)
        => SendCommand(pid, "RESUME", timeoutMs);

    private static string? SendCommand(int pid, string command, int timeoutMs)
    {
        if (pid <= 0) return null;
        var pipeName = $"RHI_QuickSwitch_{pid}";
        try
        {
            using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            // If the pipe doesn't exist, Connect returns almost immediately with FileNotFoundException / TimeoutException
            pipe.Connect(150);

            using var cts = new CancellationTokenSource(timeoutMs);
            var payload = Encoding.ASCII.GetBytes(command + "\n");
            pipe.WriteAsync(payload, 0, payload.Length, cts.Token).GetAwaiter().GetResult();
            pipe.Flush();

            var buf = new byte[256];
            int read = pipe.ReadAsync(buf, 0, buf.Length, cts.Token).GetAwaiter().GetResult();
            if (read <= 0) return null;
            var reply = Encoding.ASCII.GetString(buf, 0, read).Trim();
            CrashReporter.Log($"[VramEvictClient.{command}] PID {pid} → {reply}");
            return reply;
        }
        catch (TimeoutException)
        {
            return null; // add-on not loaded in this game
        }
        catch (IOException)
        {
            return null; // pipe not present or closed
        }
        catch (OperationCanceledException)
        {
            CrashReporter.Log($"[VramEvictClient.{command}] PID {pid} timed out after {timeoutMs} ms");
            return null;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[VramEvictClient.{command}] PID {pid} error — {ex.Message}");
            return null;
        }
    }
}
