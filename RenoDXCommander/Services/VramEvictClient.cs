// VramEvictClient.cs -- Named-pipe client for the RHI.VramEvict.addon64 ReShade add-on.
// Talks to \\.\pipe\RHI_VramEvict_<pid> right before NtSuspendProcess ("EVICT") and right
// after NtResumeProcess ("RESUME"). Zero injection: if the add-on isn't loaded in that game,
// Connect fails immediately (< 1 ms) and Suspend/Resume proceeds normally.
using System.IO.Pipes;
using System.Text;

namespace RenoDXCommander.Services;

internal static class VramEvictClient
{
    internal const string AddonFileName = "RHI.VramEvict.addon64";

    internal static string BundledAddonPath => AppPaths.InExeDir(AddonFileName);

    internal static bool IsAddonInstalled(string? installPath)
    {
        if (string.IsNullOrWhiteSpace(installPath)) return false;
        try { return File.Exists(Path.Combine(installPath, AddonFileName)); }
        catch (Exception) { return false; }
    }

    internal static bool SyncSingleFolder(string? installPath, bool enable)
    {
        if (string.IsNullOrWhiteSpace(installPath) || !Directory.Exists(installPath)) return false;
        if (installPath.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase)) return false;
        var dst = Path.Combine(installPath, AddonFileName);
        try
        {
            if (enable)
            {
                var src = BundledAddonPath;
                if (!File.Exists(src)) return false;
                File.Copy(src, dst, overwrite: true);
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
            CrashReporter.Log($"[VramEvictClient.SyncSingleFolder] {(enable ? "Copy" : "Delete")} failed for '{dst}' — {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Installs or removes <see cref="AddonFileName"/> in the given game folders.
    /// Skips non-existent or WindowsApps folders. Returns (changed, failed).
    /// </summary>
    internal static (int Changed, int Failed) SyncAddonToFolders(IEnumerable<string> folders, bool enable)
    {
        int changed = 0, failed = 0;
        var src = BundledAddonPath;
        if (enable && !File.Exists(src))
        {
            CrashReporter.Log($"[VramEvictClient.SyncAddonToFolders] Bundled add-on missing at '{src}'");
            return (0, 1);
        }

        foreach (var dir in folders.Where(d => !string.IsNullOrWhiteSpace(d)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(dir)) continue;
            if (dir.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase)) continue;
            var dst = Path.Combine(dir, AddonFileName);
            try
            {
                if (enable)
                {
                    File.Copy(src, dst, overwrite: true);
                    changed++;
                }
                else if (File.Exists(dst))
                {
                    File.Delete(dst);
                    changed++;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed++;
                CrashReporter.Log($"[VramEvictClient.SyncAddonToFolders] {(enable ? "Copy" : "Delete")} failed for '{dst}' — {ex.Message}");
            }
        }
        CrashReporter.Log($"[VramEvictClient.SyncAddonToFolders] enable={enable}: changed={changed}, failed={failed}");
        return (changed, failed);
    }

    internal static string? TryEvict(int pid, int timeoutMs = 4000)
        => SendCommand(pid, "EVICT", timeoutMs);

    internal static string? TryMakeResident(int pid, int timeoutMs = 5000)
        => SendCommand(pid, "RESUME", timeoutMs);

    private static string? SendCommand(int pid, string command, int timeoutMs)
    {
        if (pid <= 0) return null;
        var pipeName = $"RHI_VramEvict_{pid}";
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
