// InstallRecordCheck.cs -- Shift + Refresh (full refresh of one game): is what an install record stands for still in the
// game's folder? Card building only checks RenoDX, ReShade, Display Commander and OptiScaler records, so a game whose
// files were removed outside RHI (a store's "verify files", a manual clean-up) could show DXVK, Luma, RE Framework or
// Gyro4All as installed for good. Careful on purpose: anything that can't be read counts as still there.

using RenoDXCommander.Models;

namespace RenoDXCommander.Services;

public enum InstallRecordState
{
    /// <summary>The files are in the record's folder, or RHI can't tell.</summary>
    Present,
    /// <summary>They're in the game's current folder instead.</summary>
    Moved,
    Gone,
}

public static class InstallRecordCheck
{
    private static readonly byte[][] s_dxvkSignatures = { "dxvk"u8.ToArray(), "DXVK_"u8.ToArray() };

    /// <param name="presentIn">True when the component's files are in the folder it's given.</param>
    public static InstallRecordState Check(string recordDir, string? gameDir, Func<string, bool> presentIn)
    {
        if (string.IsNullOrEmpty(recordDir) || XboxPaths.IsWindowsApps(recordDir)) return InstallRecordState.Present;
        try
        {
            if (presentIn(recordDir)) return InstallRecordState.Present;
            if (!string.IsNullOrEmpty(gameDir) && !SameDir(recordDir, gameDir) && presentIn(gameDir)) return InstallRecordState.Moved;
            // An unplugged drive says nothing about the files
            var root = Path.GetPathRoot(recordDir);
            return string.IsNullOrEmpty(root) || Directory.Exists(root) ? InstallRecordState.Gone : InstallRecordState.Present;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            CrashReporter.Log($"[InstallRecordCheck.Check] '{recordDir}' — {ex.Message}");
            return InstallRecordState.Present;
        }
    }

    /// <summary>Any of the record's DXVK DLLs, and still DXVK's (verifying files puts the game's own DLL back).</summary>
    public static bool HasDxvk(DxvkInstalledRecord record, string dir)
    {
        if (record.InstalledDlls.Count == 0 && record.PluginFolderDlls.Count == 0) return true; // nothing to go by
        return record.InstalledDlls.Any(d => FileHelper.SafeCombine(dir, d) is { } path && File.Exists(path)
                && FileHelper.FileContainsAnySequence(path, s_dxvkSignatures))
            || record.PluginFolderDlls.Any(d => DxvkService.FindPluginCopy(dir, d) != null);
    }

    /// <summary>Luma's add-on, or Luma itself (standalone). The DLLs shipped beside the add-on can be ReShade or dgVoodoo, so they don't count.</summary>
    public static bool HasLuma(LumaInstalledRecord record, string dir)
    {
        bool Exists(string file) => FileHelper.SafeCombine(dir, file) is { } path && File.Exists(path);
        if (record.Standalone) return Exists("dxgi.dll");
        var addons = record.InstalledFiles.Where(f => Path.GetExtension(f).StartsWith(".addon", StringComparison.OrdinalIgnoreCase)).ToList();
        if (addons.Count > 0) return addons.Any(Exists);
        return record.InstalledFiles.Any(Exists);
    }

    public static bool HasREFramework(string dir) => File.Exists(Path.Combine(dir, REFrameworkService.DllFileName));

    public static bool HasGyro4All(Gyro4AllInstalledRecord record, string dir)
        => FileHelper.SafeCombine(dir, record.DllName) is { } path && File.Exists(path);

    /// <summary>
    /// False only when the file is there and clearly isn't ReShade (the game's own DLL is back under that name).
    /// A missing file is handled when the card is built; a ReShade build the user supplied isn't judged.
    /// </summary>
    public static bool ReShadeFileIsReShade(AuxInstalledRecord record)
    {
        if (string.Equals(record.Channel, "Custom", StringComparison.OrdinalIgnoreCase)) return true;
        if (FileHelper.SafeCombine(record.InstallPath, record.InstalledAs) is not { } path || !File.Exists(path)) return true;
        try
        {
            using (File.OpenRead(path)) { } // unreadable = can't tell
            return AuxInstallService.IsReShadeFile(path)
                || System.Diagnostics.FileVersionInfo.GetVersionInfo(path).ProductName?.Contains("ReShade", StringComparison.OrdinalIgnoreCase) == true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[InstallRecordCheck.ReShadeFileIsReShade] '{path}' — {ex.Message}");
            return true;
        }
    }

    private static bool SameDir(string a, string b)
        => a.Replace('/', '\\').TrimEnd('\\').Equals(b.Replace('/', '\\').TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
}
