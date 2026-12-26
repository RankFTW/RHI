using System.Diagnostics;
using System.Text;

namespace RenoDXCommander.Services;

/// <summary>
/// Runs a PowerShell script as administrator (one UAC prompt) and reports how it ended. The script is a
/// <see cref="GuardedTempFile"/>, saved as UTF-8 with a BOM: Windows PowerShell reads a file without one as ANSI,
/// so profile names with ™, ® or ö never matched.
/// </summary>
internal static class ElevatedScript
{
    public const int Ok = 0;
    public const int Error = 1;
    /// <summary>The script found no NVIDIA profile of that name.</summary>
    public const int ProfileNotFound = 2;
    public const int SetFailed = 3;
    public const int SaveFailed = 4;

    /// <summary>The body with every error turned into exit code <see cref="Error"/>.</summary>
    internal static string Wrap(string body) =>
        "$ErrorActionPreference = 'Stop'\r\ntry {\r\n" + body + "\r\n} catch { exit 1 }\r\nexit 0\r\n";

    /// <summary>A PowerShell single-quoted string.</summary>
    internal static string Quote(string value) => "'" + value.Replace("'", "''").Replace("\u2018", "\u2018\u2018")
        .Replace("\u2019", "\u2019\u2019").Replace("\u201A", "\u201A\u201A").Replace("\u201B", "\u201B\u201B") + "'";

    internal static GuardedTempFile Write(string body) =>
        new("script.ps1", [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(Wrap(body))]);

    internal static string ArgumentsFor(string scriptPath) =>
        $"-NoProfile -ExecutionPolicy Bypass -File \"{scriptPath}\"";

    /// <summary>True when the script ran to its end without an error. Blocking: run off the UI thread.</summary>
    public static bool Run(string body, string caller, int timeoutMs = 20_000)
        => Run(body, caller, out _, timeoutMs);

    /// <summary>
    /// True when the script ran to its end without an error. Sets <paramref name="cancelled"/> when the user
    /// declined the UAC prompt (Win32 error 1223). Blocking: run off the UI thread.
    /// </summary>
    public static bool Run(string body, string caller, out bool cancelled, int timeoutMs = 20_000)
    {
        cancelled = false;
        try
        {
            using var script = Write(body);
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = ArgumentsFor(script.Path),
                Verb = "runas",
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Hidden,
            });
            if (process == null)
            {
                CrashReporter.Log($"[{caller}] Elevated helper didn't start");
                return false;
            }
            if (!process.WaitForExit(timeoutMs))
            {
                CrashReporter.Log($"[{caller}] Elevated helper still running after {timeoutMs / 1000} s — counted as failed");
                return false;
            }
            var reason = process.ExitCode switch
            {
                Ok => "ok",
                ProfileNotFound => "NVIDIA profile not found",
                SetFailed => "the driver refused the setting",
                SaveFailed => "the driver couldn't save",
                _ => "script error",
            };
            CrashReporter.Log($"[{caller}] Elevated helper ended with {process.ExitCode} ({reason})");
            return process.ExitCode == Ok;
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            cancelled = true;
            CrashReporter.Log($"[{caller}] Elevated helper cancelled by user — {ex.Message}");
            return false;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException
                                       or UnauthorizedAccessException or InvalidOperationException)
        {
            CrashReporter.Log($"[{caller}] Elevated helper not run — {ex.Message}");
            return false;
        }
    }
}
