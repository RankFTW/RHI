// MfgUnlockLatewarp.cs — NVIDIA's nvngx_latewarp.dll for MFG Unlock's Frame Warp (Reflex 2; mod 1.13.0+, WIP, off by
// default: [FrameWarp] Enabled in MFGAdaUnlock.ini). The mod doesn't ship it; docs/framewarp.md: it looks at [FrameWarp]
// RuntimePath, beside the add-on, beside the game's exe, then in THE FINALS. It does NOT look beside the game's DLSS
// (unlike HSF and Reflex2Warp, which go through NGX), so RHI puts its hash-checked copy beside the add-on.
//
// Only placed while Frame Warp is on. A copy that's already beside the add-on or the exe is used as it is and never
// claimed. RHI's copy has the 0-byte .original sentinel and a marker beside it; when that folder is also where HSF or
// Reflex2Warp keep theirs, removing MFG Unlock's claim leaves the file to them.

namespace RenoDXCommander.Services;

public static class MfgUnlockLatewarp
{
    public const string IniName    = "MFGAdaUnlock.ini";
    public const string IniSection = "FrameWarp";
    public const string MarkerName = "MFGAdaUnlock.rhi-latewarp.txt";
    private const string Dll = Reflex2WarpService.LatewarpDll;

    /// <summary>Frame Warp is on in the game's MFGAdaUnlock.ini (beside the exe).</summary>
    public static bool IsEnabled(string installPath) =>
        Dlssg20_30Service.ReadIniValue(Path.Combine(installPath, IniName), IniSection, "Enabled")?.Trim() == "1";

    /// <summary>The copy the mod would load: the player's RuntimePath (a file or its folder), beside the add-on, else beside the exe. Null when there's none.</summary>
    public static string? Find(string installPath)
    {
        var runtime = Dlssg20_30Service.ReadIniValue(Path.Combine(installPath, IniName), IniSection, "RuntimePath")?.Trim().Trim('"');
        var places = new[] { ModInstallService.GetAddonDeployPath(installPath), installPath }.Select(d => Path.Combine(d, Dll));
        if (!string.IsNullOrEmpty(runtime)) places = new[] { runtime, Path.Combine(runtime, Dll) }.Concat(places);
        return places.FirstOrDefault(File.Exists);
    }

    /// <summary>
    /// Copies the staged Latewarp beside the add-on when the mod would find none. True when one is there afterwards.
    /// Throws IOException / UnauthorizedAccessException on write failures.
    /// </summary>
    public static bool Place(string installPath, string staged)
    {
        if (Find(installPath) != null) return true;
        if (!File.Exists(staged)) return false;
        var dir = ModInstallService.GetAddonDeployPath(installPath);
        Directory.CreateDirectory(dir);
        var dest = Path.Combine(dir, Dll);
        AuxInstallService.SentinelBackup(dest); // nothing there: a 0-byte .original marks the copy as RHI's
        File.Copy(staged, dest);
        File.WriteAllText(Path.Combine(dir, MarkerName), "RHI put nvngx_latewarp.dll here for MFG Unlock's Frame Warp.\r\n");
        CrashReporter.Log($"[MfgUnlockLatewarp.Place] → '{dest}'");
        return true;
    }

    /// <summary>
    /// Takes RHI's copy away again (Frame Warp off, or MFG Unlock removed). Nothing happens without RHI's marker.
    /// <paramref name="usedByOthers"/>: HSF or Reflex2Warp reads the file from this folder too, so it stays for them.
    /// </summary>
    public static void Remove(string installPath, Func<string, bool> usedByOthers)
    {
        foreach (var dir in new[] { ModInstallService.GetAddonDeployPath(installPath), installPath }.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var marker = Path.Combine(dir, MarkerName);
            if (!File.Exists(marker)) continue;
            bool keep = usedByOthers(dir);
            if (!keep) AuxInstallService.SentinelRestore(Path.Combine(dir, Dll));
            File.Delete(marker);
            CrashReporter.Log($"[MfgUnlockLatewarp.Remove] {(keep ? "Left to HSF / Reflex2Warp" : "Removed")}: '{Path.Combine(dir, Dll)}'");
        }
    }
}
