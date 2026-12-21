// ReShadeIniLibrary.cs -- the user's own ReShade.ini files (inis\reshade-inis, any file name). Picking one for a game
// (ReShade ⚙ › Select ReShade.ini, RHI.Cli reshade-settings --ini) replaces the game's ReShade.ini with it.

namespace RenoDXCommander.Services;

public static class ReShadeIniLibrary
{
    public const string BackupSuffix = ".rhi-backup";
    public static readonly string Folder = RhiPaths.Combine("inis", "reshade-inis");

    /// <summary>
    /// Writes a library file over the game's ReShade.ini; the one it replaces is kept beside it as
    /// ReShade.ini.rhi-backup. A game in a display mode keeps that mode's values. Throws when it can't be done.
    /// </summary>
    public static void Deploy(string fileName, string gameDir) => DeployFrom(Folder, fileName, gameDir);

    internal static void DeployFrom(string folder, string fileName, string gameDir)
    {
        var source = FileHelper.SafeCombine(folder, fileName) ?? throw new IOException($"'{fileName}' isn't in {folder}.");
        var bytes = File.ReadAllBytes(source);
        var target = Path.Combine(gameDir, "ReShade.ini");
        var keepModes = AuxInstallService.KeepDisplayModeValues(gameDir, DisplayModeItemKeys.ReShadeIniItems);
        // The same file again: keep the backup of the one before it
        if (File.Exists(target) && !File.ReadAllBytes(target).AsSpan().SequenceEqual(bytes))
            File.Copy(target, target + BackupSuffix, overwrite: true);
        File.WriteAllBytes(target, bytes);
        keepModes?.Invoke();
        HdrBridgeService.KeepEarlyLoad(gameDir);
        CrashReporter.Log($"[ReShadeIniLibrary.Deploy] '{fileName}' -> '{target}'");
    }
}
