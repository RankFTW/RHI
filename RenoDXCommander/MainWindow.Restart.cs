// MainWindow.Restart.cs -- restarting RHI by itself (a language change applies on the next start).
// The new RHI is started with --restarting, waits for this one to close (App.OnLaunched) instead of handing over
// to it, and opens Settings › General (hand-off file App.RestartToSettingsFile, which also survives the Admin Mode
// relaunch). An elevated RHI starts the new copy elevated too, so Admin Mode isn't asked again.

using RenoDXCommander.Services;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    /// <summary>Command-line flag of a restart started by <see cref="RestartRhi"/>.</summary>
    internal const string RestartArg = "--restarting";

    /// <summary>Starts a new RHI and closes this one. False (logged) when the new one couldn't be started.</summary>
    internal bool RestartRhi(bool openSettings, bool saveSettings = true)
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
        {
            _crashReporter.Log("[MainWindow.RestartRhi] RHI's exe path is unknown — not restarting");
            return false;
        }
        var dir = RhiPaths.DataDir;
        try
        {
            if (openSettings)
            {
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, App.RestartToSettingsFile), DateTime.UtcNow.ToString("O"));
            }
            // Flush settings first: the new RHI reads them as soon as this one lets go
            if (saveSettings) ViewModel.SaveSettingsPublic();
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, RestartArg)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(exe) ?? "",
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            _crashReporter.Log($"[MainWindow.RestartRhi] Couldn't start RHI again — {ex.Message}");
            try { File.Delete(Path.Combine(dir, App.RestartToSettingsFile)); }
            catch (Exception ex2) when (ex2 is IOException or UnauthorizedAccessException) { _crashReporter.Log($"[MainWindow.RestartRhi] Couldn't delete the restart file — {ex2.Message}"); }
            return false;
        }
        _crashReporter.Log("[MainWindow.RestartRhi] New RHI started — closing this one");
        if (!saveSettings) _skipShutdownSaves = true;
        RequestExit();
        return true;
    }
}
