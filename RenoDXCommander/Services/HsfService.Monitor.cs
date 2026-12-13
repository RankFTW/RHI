// HsfService.Monitor.cs: HSF Monitor (HSF_streamline\hsf-monitor.exe, from HSF 0.12), the pop-out stats window. One running
// window serves every game and stays open after the game when the player started it, so its exe can be locked while the
// game is closed. Monitor and add-on of different releases work together (HSF's installers.md, section 8): an open
// monitor never holds back an install or update; RHI replaces it at a later check. Its settings and the player's
// recordings (%LOCALAPPDATA%\HSF, Documents\HSF) are shared by every game and are never touched.

namespace RenoDXCommander.Services;

public partial class HsfService
{
    public const string MonitorExe = "hsf-monitor.exe";
    private static readonly string MonitorRel = Path.Combine(StreamlineFolder, MonitorExe);

    private static bool IsMonitor(string rel) => rel.Equals(MonitorRel, StringComparison.OrdinalIgnoreCase);

    /// <summary>This game's copy of HSF Monitor is running, so its file can't be replaced or deleted.</summary>
    public static bool IsMonitorOpen(string installPath)
    {
        var path = Path.Combine(AddonDir(installPath), MonitorRel);
        if (!File.Exists(path)) return false;
        try
        {
            using var _ = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
            return false;
        }
        catch (IOException) { return true; }
        catch (UnauthorizedAccessException) { return false; } // read-only or no rights: not a running monitor
    }

    /// <summary>The game's HSF Monitor isn't the staged release's (it was open when RHI updated HSF).</summary>
    public static bool IsMonitorOutdated(string installPath)
    {
        var staged = new FileInfo(Path.Combine(StagingDir, MonitorRel));
        var current = new FileInfo(Path.Combine(AddonDir(installPath), MonitorRel));
        return staged.Exists && current.Exists
            && (staged.Length != current.Length || staged.LastWriteTimeUtc != current.LastWriteTimeUtc);
    }
}
