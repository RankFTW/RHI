// DisplayModeCommand.cs -- `RHI.exe --display-mode "<mode>" [--game "<name>"] [--minimized] [--quiet]` for scripts (user
// request, Nov 2026: switching between a monitor and a TV). Sends the switch to the running RHI and exits with a code a
// script can check (--quiet: no result line in the console, so it doesn't clutter a script's own output); when RHI isn't running it starts it first (--minimized keeps it in the tray) and waits for it. The running
// RHI's side is MainWindow.DisplayModeCommand.cs. RHI is a Windows app, so PowerShell needs
// `Start-Process RHI.exe -ArgumentList ... -Wait -PassThru` (or cmd's `start /wait`) to wait for the exit code.

using System.Runtime.InteropServices;
using RenoDXCommander.Services;

namespace RenoDXCommander;

internal static class DisplayModeCommand
{
    // Exit codes (also the first field of the reply)
    public const int Ok          = 0;
    public const int Usage       = 1; // no mode name
    public const int ModesOff    = 2; // display modes are turned off in Settings
    public const int NoSuchMode  = 3;
    public const int NoSuchGame  = 4;
    public const int SomeRunning = 5; // running games were skipped (RHI won't switch a running game)
    public const int Failed      = 6;
    public const int NoAnswer    = 7; // RHI couldn't be reached or didn't answer

    public const string RequestName = "display-mode";

    /// <summary>True when the command line has --display-mode.</summary>
    public static bool IsRequested(string[] args) => args.Any(a => a.Equals("--display-mode", StringComparison.OrdinalIgnoreCase));

    /// <summary>Runs the command and returns the exit code. Call before this process takes over as RHI.</summary>
    public static async Task<int> RunAsync(string[] args, bool minimized)
    {
        var mode = ValueAfter(args, "--display-mode");
        var game = ValueAfter(args, "--game");
        _quiet = args.Any(a => a.Equals("--quiet", StringComparison.OrdinalIgnoreCase));
        if (string.IsNullOrWhiteSpace(mode))
            return Report(Usage, "Usage: RHI.exe --display-mode \"<mode name>\" [--game \"<game name>\"] [--minimized] [--quiet]. \"Off\" turns display modes off.");

        // Not running: start RHI and wait for it to listen. The game list takes a while on a cold start.
        var connectWait = TimeSpan.FromSeconds(10);
        if (SingleInstanceService.TryAcquire())
        {
            SingleInstanceService.Stop(); // the RHI started below must be able to take the single-instance lock
            try
            {
                var exe = Environment.ProcessPath ?? throw new InvalidOperationException("RHI's own path is unknown");
                // Started through Explorer, not as this process's child: PowerShell's Start-Process -Wait waits for
                // the whole process tree, so a child RHI kept the script waiting until RHI closed. Explorer can't pass
                // arguments, so --minimized goes through the same hand-off file the Admin Mode relaunch uses.
                if (minimized)
                {
                    var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RHI");
                    Directory.CreateDirectory(dir);
                    File.WriteAllText(Path.Combine(dir, "rhi_start_minimized"), "");
                }
                using (System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{exe}\"")
                {
                    UseShellExecute = false,
                })) { }
                CrashReporter.Log("[DisplayModeCommand] RHI wasn't running — started it");
                connectWait = TimeSpan.FromMinutes(2);
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException)
            {
                return Report(Failed, $"Couldn't start RHI: {ex.Message}");
            }
        }

        var request = $"{RequestName}\t{Clean(mode)}\t{Clean(game ?? "")}";
        // ConfigureAwait(false): this process has no window, and resuming on its UI thread never happened (the command hung)
        var reply = await SingleInstanceService.RequestAsync(request, connectWait, TimeSpan.FromMinutes(5)).ConfigureAwait(false);
        if (reply == null) return Report(NoAnswer, "RHI didn't answer. Check that it's open and finished loading, then try again.");

        var tab = reply.IndexOf('\t');
        if (tab < 0 || !int.TryParse(reply.AsSpan(0, tab), out var code))
            return Report(Failed, $"RHI sent an answer this command doesn't understand: {reply}");
        return Report(code, reply[(tab + 1)..]);
    }

    /// <summary>The argument after <paramref name="flag"/>, or null (also when the next argument is another --flag).</summary>
    private static string? ValueAfter(string[] args, string flag)
    {
        var i = Array.FindIndex(args, a => a.Equals(flag, StringComparison.OrdinalIgnoreCase));
        if (i < 0 || i + 1 >= args.Length) return null;
        var v = args[i + 1];
        return v.StartsWith("--", StringComparison.Ordinal) ? null : v;
    }

    private static string Clean(string s) => s.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();

    private static bool _quiet;

    /// <summary>Logs the result and prints it to the console the command was run from, if any (not with --quiet).</summary>
    private static int Report(int code, string message)
    {
        CrashReporter.Log($"[DisplayModeCommand] Exit {code}: {message}");
        if (_quiet) return code;
        try
        {
            if (AttachConsole(AttachParentProcess))
            {
                using var stream = new FileStream(@"\\.\CONOUT$", FileMode.Open, FileAccess.Write);
                using var writer = new StreamWriter(stream);
                writer.WriteLine();
                writer.WriteLine($"RHI: {message}");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            CrashReporter.Log($"[DisplayModeCommand] Couldn't write to the console — {ex.Message}");
        }
        return code;
    }

    private const uint AttachParentProcess = 0xFFFFFFFF;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(uint processId);
}
