// Program.cs — entry point. Wraps the XAML-generated Main (DISABLE_XAML_GENERATED_MAIN in the csproj)
// so that if WinUI can't start (Windows App Runtime missing or broken), the user gets a plain Windows
// message box with a download link instead of RHI silently not opening. The installer no longer
// installs the runtime itself.

using System.Diagnostics;
using System.Runtime.InteropServices;

namespace RenoDXCommander;

public static class Program
{
    internal const string RuntimeDownloadUrl = "https://aka.ms/windowsappsdk/2.5/latest/windowsappruntimeinstall-x64.exe";

    /// <summary>Set once App's constructor runs: from then on WinUI itself started, so later failures aren't the runtime.</summary>
    internal static volatile bool XamlStarted;

    [STAThread]
    private static void Main(string[] args)
    {
        // Resolve RHI's data directory (%LocalAppData%\RHI or <installDir>\Data) before WinUI,
        // CrashReporter, or any service initializes.
        Services.RhiPaths.Initialize();
        if (Services.RhiPaths.IsLocalMode && !Services.RhiPaths.CanWriteLocalFolder(out var writeErr))
        {
            // When RHI is installed in a protected folder (e.g. C:\Program Files\RHI) with self-contained
            // Data mode AND Admin Mode enabled, the unelevated launcher can't write to Data\ yet.
            // Elevate via the "RHI Admin Mode" scheduled task (or hand off to an already-running elevated
            // instance) BEFORE failing on the write check.
            if (!App.IsRunningAsAdmin() && TryRelaunchViaAdminTaskEarly(args))
            {
                Environment.Exit(0);
                return;
            }
            ShowStartupError(new UnauthorizedAccessException(
                writeErr ?? $"Cannot write to '{Services.RhiPaths.LocalDataDir}'."));
            Environment.Exit(1);
            return;
        }
        try
        {
            XamlGeneratedProgram.XamlGeneratedMain();
        }
        catch (Exception ex) when (!XamlStarted)
        {
            try { Services.CrashReporter.Log($"[Program.Main] WinUI failed to start — {ex.GetType().Name}: {ex.Message}"); }
            catch (Exception logEx) { Debug.WriteLine($"[Program.Main] Log failed — {logEx.Message}"); }
            ShowRuntimeMissing(ex);
        }
    }

    /// <summary>
    /// Handles launching from a protected self-contained folder (e.g. C:\Program Files\RHI\Data) while
    /// unelevated: forwards to an already-running elevated instance, or triggers the "RHI Admin Mode"
    /// scheduled task so the elevated instance starts cleanly with write access.
    /// </summary>
    private static bool TryRelaunchViaAdminTaskEarly(string[] args)
    {
        try
        {
            // If another (elevated) instance is already running, forward the command and exit.
            bool isRestart = args.Contains(MainWindow.RestartArg);
            bool acquired = Services.SingleInstanceService.TryAcquire();
            if (!acquired && isRestart)
            {
                var waitUntil = DateTime.UtcNow.AddSeconds(15);
                while (!acquired && DateTime.UtcNow < waitUntil)
                {
                    Thread.Sleep(250);
                    acquired = Services.SingleInstanceService.TryAcquire();
                }
            }
            if (!acquired)
            {
                var launchIdx = Array.IndexOf(args, "--launch");
                var launchArg = launchIdx >= 0 && launchIdx < args.Length - 1 ? args[launchIdx + 1] : null;
                var openArg = Services.PendingOpenHandOff.FromArgs(args);
                Services.SingleInstanceService.SendToRunningInstance(
                    launchArg != null ? $"--launch:{launchArg}"
                    : openArg == null ? "--activate"
                    : Services.PendingOpenHandOff.IsNxmUrl(openArg) ? $"nxm:{openArg}" : openArg);
                return true;
            }

            // Release the mutex before checking/running the scheduled task so the elevated copy can acquire it.
            Services.SingleInstanceService.Stop();

            var adminTask = App.QueryAdminTaskAsync().GetAwaiter().GetResult();
            bool taskMatchesExe = false;
            try
            {
                taskMatchesExe = adminTask.Command != null && Environment.ProcessPath != null
                    && string.Equals(Path.GetFullPath(adminTask.Command), Path.GetFullPath(Environment.ProcessPath), StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                Debug.WriteLine($"[Program.TryRelaunchViaAdminTaskEarly] Task path unreadable — {ex.Message}");
            }
            if (!adminTask.Registered || !taskMatchesExe)
                return false;

            // Write hand-off files to %LocalAppData%\RHI (always writable while unelevated);
            // App.LaunchInteractiveAsync checks both DataDir and AppDataDir.
            var handoffDir = Services.RhiPaths.AppDataDir;
            var writtenFiles = new List<string>();
            if (args.Contains("--minimized"))
            {
                Directory.CreateDirectory(handoffDir);
                var p = Path.Combine(handoffDir, "rhi_start_minimized");
                File.WriteAllText(p, "");
                writtenFiles.Add(p);
            }
            var lIdx = Array.IndexOf(args, "--launch");
            if (lIdx >= 0 && lIdx < args.Length - 1)
            {
                Directory.CreateDirectory(handoffDir);
                var p = Path.Combine(handoffDir, "rhi_pending_launch");
                File.WriteAllLines(p, new[] { DateTime.UtcNow.ToString("O"), args[lIdx + 1] });
                writtenFiles.Add(p);
            }
            if (Services.PendingOpenHandOff.FromArgs(args) is { } pendingOpen)
                writtenFiles.Add(Services.PendingOpenHandOff.Write(handoffDir, pendingOpen));

            var psi = new ProcessStartInfo("schtasks.exe", "/Run /TN \"RHI Admin Mode\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            Process.Start(psi);

            if (App.WaitForElevatedInstanceAsync(TimeSpan.FromSeconds(8)).GetAwaiter().GetResult())
                return true;

            foreach (var f in writtenFiles)
            {
                try { File.Delete(f); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
            return false;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Program.TryRelaunchViaAdminTaskEarly] Failed — {ex.Message}");
            return false;
        }
    }

    private static void ShowRuntimeMissing(Exception ex)
    {
        const uint MB_YESNO = 0x4, MB_ICONWARNING = 0x30, MB_SETFOREGROUND = 0x10000;
        const int IDYES = 6;
        var text =
            "RHI couldn't start because the Windows App Runtime 2.5 is missing or damaged.\n\n" +
            "Download and install it now? Then open RHI again.\n\n" +
            $"Details: {ex.GetType().Name}: {ex.Message}";
        if (MessageBoxW(IntPtr.Zero, text, "RHI", MB_YESNO | MB_ICONWARNING | MB_SETFOREGROUND) != IDYES) return;
        try
        {
            Process.Start(new ProcessStartInfo(RuntimeDownloadUrl) { UseShellExecute = true });
        }
        catch (Exception openEx) when (openEx is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            MessageBoxW(IntPtr.Zero, $"Couldn't open the browser. Download the runtime from:\n{RuntimeDownloadUrl}", "RHI", MB_ICONWARNING);
        }
    }

    internal static void ShowStartupError(Exception ex)
    {
        const uint MB_OK = 0x0, MB_ICONERROR = 0x10, MB_SETFOREGROUND = 0x10000;
        var text =
            "RHI couldn't start because an error occurred during startup.\n\n" +
            $"Close this message and launch RHI again. If the problem persists, check permissions on {Services.RhiPaths.DataDir}.\n\n" +
            $"Details: {ex.GetType().Name}: {ex.Message}";
        try
        {
            MessageBoxW(IntPtr.Zero, text, "RHI", MB_OK | MB_ICONERROR | MB_SETFOREGROUND);
        }
        catch (Exception boxEx)
        {
            Debug.WriteLine($"[Program.ShowStartupError] MessageBox failed — {boxEx.Message}");
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);
}
