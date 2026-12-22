// HsfService.Latewarp.cs — NVIDIA's nvngx_latewarp.dll for HSF's Reflex 2 (Frame Warp, BETA, HSF 0.13+).
// HSF doesn't ship it. Its installer guide (docs/installers.md › Reflex 2): the player brings it, or an installer
// fetches it. A player puts it in HSF_streamline\ and HSF copies it at the next launch to the folder NGX reads it
// from; an installer puts it straight into that folder, which saves the restart. RHI is an installer: it puts the
// hash-checked Latewarp it already downloads for Reflex2Warp (310.7.0: HSF drives the warp with the camera matrix
// buffer, which 310.2.0 lacks) next to the game's DLSS only, never in HSF_streamline\ (user decision 21 Dec 2026;
// copies earlier builds left there are removed by RemoveHomeLatewarp).
//
// The folder (HSF's reflex2.cpp DllFolder): the game's Streamline folder when it also holds DLSS files, else the
// folder of the game's own DLSS (not the NVIDIA App's copy in the driver store), else the exe folder. Only DirectX 12
// games with DLSS can use it, so RHI places it only there.
//
// Tracked with the 0-byte .original sentinel beside each copy RHI made (a game's own copy is never touched) and
// HSF_streamline\rhi-hsf-latewarp.txt listing those folders. Removing HSF also removes the copy HSF made itself
// (HSF.log names the folder), unless Reflex2Warp, which uses the same file, is still in the game.

namespace RenoDXCommander.Services;

public partial class HsfService
{
    public const string LatewarpDll = "nvngx_latewarp.dll";
    private const string LatewarpListName = "rhi-hsf-latewarp.txt"; // in HSF_streamline\, the folders RHI put it in
    private const string LatewarpLogLine = "nvngx_latewarp.dll copied from HSF_streamline to where NGX looks for it:";

    private static readonly string[] DlssFiles = { "nvngx_dlss.dll", "nvngx_dlssg.dll", "nvngx_dlssd.dll" };

    /// <summary>
    /// Where NGX reads nvngx_latewarp.dll for this game, as HSF works it out: the game's Streamline folder when it also
    /// holds DLSS files, else the folder of the game's DLSS (Super Resolution, Ray Reconstruction, then Frame
    /// Generation), skipping NVIDIA's own store. Null when the game has no DLSS (Reflex 2 can't run there).
    /// <paramref name="exists"/> checks a file (File.Exists; replaced in tests).
    /// </summary>
    public static string? LatewarpFolder(string? streamlineInterposerPath, string? dlssPath, string? dlssdPath,
        string? dlssgPath, Func<string, bool>? exists = null)
    {
        exists ??= File.Exists;
        static string? FolderOf(string? path) =>
            string.IsNullOrEmpty(path) ? null : Path.GetDirectoryName(path.Replace('/', '\\'))?.TrimEnd('\\');
        static bool IsHsfs(string folder) =>
            folder.EndsWith("\\" + StreamlineFolder, StringComparison.OrdinalIgnoreCase)
            || folder.Contains("\\" + StreamlineFolder + "\\", StringComparison.OrdinalIgnoreCase);
        static bool IsNvidiaStore(string folder) =>
            folder.Contains("\\NVIDIA\\NGX\\", StringComparison.OrdinalIgnoreCase)
            || folder.Contains("\\DriverStore\\", StringComparison.OrdinalIgnoreCase);

        if (FolderOf(streamlineInterposerPath) is { } sl && !IsHsfs(sl)
            && DlssFiles.Any(f => exists(Path.Combine(sl, f))))
            return sl;
        foreach (var path in new[] { dlssPath, dlssdPath, dlssgPath })
            if (FolderOf(path) is { } dir && !IsHsfs(dir) && !IsNvidiaStore(dir))
                return dir;
        return null;
    }

    /// <summary>
    /// Puts the staged Latewarp in <paramref name="ngxFolder"/> (next to the game's DLSS) when it has none yet: a copy
    /// that's there, the game's own included, is never replaced. Returns what happened, for the log.
    /// Throws IOException / UnauthorizedAccessException on write failures.
    /// </summary>
    public string PlaceLatewarp(string installPath, string ngxFolder)
    {
        var staged = Reflex2WarpService.LatewarpStaged;
        if (!File.Exists(staged)) return "not downloaded";
        var home = Path.Combine(AddonDir(installPath), StreamlineFolder);
        if (!Directory.Exists(home)) return "HSF isn't in this game";
        if (!Directory.Exists(ngxFolder)) return $"the game's DLSS folder '{ngxFolder}' doesn't exist";
        var dest = Path.Combine(ngxFolder, LatewarpDll);
        if (File.Exists(dest)) return $"already there: '{dest}'"; // RHI's, HSF's, Reflex2Warp's or the game's own
        AuxInstallService.SentinelBackup(dest); // nothing there: a 0-byte .original marks the copy as RHI's
        File.Copy(staged, dest);
        var list = ReadLatewarpList(installPath);
        if (!list.Contains(ngxFolder, StringComparer.OrdinalIgnoreCase))
            File.WriteAllLines(Path.Combine(home, LatewarpListName), list.Append(ngxFolder));
        _crashReporter.Log($"[HsfService.PlaceLatewarp] → '{dest}'");
        return $"placed: '{dest}'";
    }

    /// <summary>
    /// A Latewarp RHI put in this NGX folder for MFG Unlock's Frame Warp becomes HSF's (it stays when MFG Unlock goes, and
    /// goes with HSF). False when HSF isn't in the game.
    /// </summary>
    public bool TakeOverLatewarp(string installPath, string ngxFolder)
    {
        var home = Path.Combine(AddonDir(installPath), StreamlineFolder);
        if (!Directory.Exists(home) || !File.Exists(Path.Combine(ngxFolder, LatewarpDll))) return false;
        var list = ReadLatewarpList(installPath);
        if (!list.Contains(ngxFolder, StringComparer.OrdinalIgnoreCase))
            File.WriteAllLines(Path.Combine(home, LatewarpListName), list.Append(ngxFolder));
        return true;
    }

    /// <summary>
    /// Removes a Latewarp an earlier RHI build put in HSF_streamline\ (RHI's build only: one the player put there
    /// stays). It doesn't belong there for an installer, and HSF would copy it on to wherever it finds DLSS.
    /// </summary>
    public void RemoveHomeLatewarp(string installPath)
    {
        var inHome = Path.Combine(AddonDir(installPath), StreamlineFolder, LatewarpDll);
        if (!Reflex2WarpService.IsExpectedLatewarp(inHome)) return;
        TryDelete(inHome);
        _crashReporter.Log($"[HsfService.RemoveHomeLatewarp] Removed '{inHome}'");
    }

    /// <summary>The game's NGX folder has a Latewarp (any build).</summary>
    public static bool HasLatewarp(string? ngxFolder) =>
        !string.IsNullOrEmpty(ngxFolder) && File.Exists(Path.Combine(ngxFolder, LatewarpDll));

    private static List<string> ReadLatewarpList(string installPath)
    {
        var path = Path.Combine(AddonDir(installPath), StreamlineFolder, LatewarpListName);
        try
        {
            return File.Exists(path)
                ? File.ReadAllLines(path).Select(l => l.Trim()).Where(l => l.Length > 0).ToList()
                : new List<string>();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[HsfService.ReadLatewarpList] '{path}' — {ex.Message}");
            return new List<string>();
        }
    }

    /// <summary>The folders HSF.log / HSF.previous.log say HSF copied Latewarp to.</summary>
    internal static IEnumerable<string> LatewarpFoldersFromLog(IEnumerable<string> logLines)
    {
        foreach (var line in logLines)
        {
            var at = line.IndexOf(LatewarpLogLine, StringComparison.OrdinalIgnoreCase);
            if (at < 0) continue;
            var folder = line[(at + LatewarpLogLine.Length)..].Trim().TrimEnd('\\');
            if (folder.Length > 0) yield return folder;
        }
    }

    /// <summary>
    /// Takes away the Latewarp copies RHI or HSF put in the game for HSF (before HSF_streamline\ goes). Left alone
    /// while Reflex2Warp is in the game (it uses the same file) and for any copy that isn't the Latewarp RHI ships.
    /// </summary>
    private void RemoveLatewarp(string installPath)
    {
        if (Reflex2WarpService.IsInstalledIn(installPath))
        {
            _crashReporter.Log("[HsfService.RemoveLatewarp] Reflex2Warp is in this game too: Latewarp stays");
            return;
        }
        var addonDir = AddonDir(installPath);
        foreach (var folder in ReadLatewarpList(installPath))
            AuxInstallService.SentinelRestore(Path.Combine(folder, LatewarpDll));

        var logged = new List<string>();
        foreach (var log in new[] { "HSF.log", "HSF.previous.log" })
        {
            var path = Path.Combine(addonDir, log);
            try { if (File.Exists(path)) logged.AddRange(LatewarpFoldersFromLog(File.ReadLines(path))); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { _crashReporter.Log($"[HsfService.RemoveLatewarp] Couldn't read '{path}' — {ex.Message}"); }
        }
        foreach (var folder in logged.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var dll = Path.Combine(folder, LatewarpDll);
            // HSF copies only where there was none, so a copy with no .original beside it that is RHI's build is HSF's
            if (File.Exists(dll + ".original") || !Reflex2WarpService.IsExpectedLatewarp(dll)) continue;
            TryDelete(dll);
            _crashReporter.Log($"[HsfService.RemoveLatewarp] Removed the copy HSF made: '{dll}'");
        }
    }
}
