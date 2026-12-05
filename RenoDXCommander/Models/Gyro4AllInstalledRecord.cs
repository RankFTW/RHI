namespace RenoDXCommander.Models;

/// <summary>A Gyro4All install RHI placed in a game's exe folder (winmm.dll or version.dll + the Gyro4All folder).</summary>
public class Gyro4AllInstalledRecord
{
    public string GameName { get; set; } = "";
    public string InstallPath { get; set; } = "";
    /// <summary>Store/platform where this game is installed (Steam, Xbox, Epic, etc.).</summary>
    public string Store { get; set; } = "";
    /// <summary>The proxy DLL's name in the game folder (winmm.dll, or version.dll when winmm is taken).</summary>
    public string DllName { get; set; } = "winmm.dll";
    public string InstalledVersion { get; set; } = "";
    public bool Is32Bit { get; set; }
    public DateTime InstalledAt { get; set; }
}
