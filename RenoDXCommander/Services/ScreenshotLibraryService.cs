// ScreenshotLibraryService.cs -- finds a game's ReShade screenshots for the RHI overlay.
// Folder: the game's reshade.ini [SCREENSHOT] SavePath (relative paths are from the game folder), else the
// folder RHI would set (Settings › ReShade › Screenshot folder, per game when that's on), else the game folder.
// ReShade names screenshots "<exe name> <date> <time>", so a folder shared by several games is filtered by
// the game's exe name. A folder the user chose for the game (other screenshot tools) comes first and shows every
// picture in it (top level only: Steam keeps thumbnails in a subfolder).
namespace RenoDXCommander.Services;

internal static class ScreenshotLibraryService
{
    internal static readonly string[] Extensions = { ".png", ".jpg", ".jpeg", ".bmp", ".jxr" };

    /// <summary>
    /// The folder the game's screenshots go to, or null when none exists. <paramref name="customFolder"/> (the folder
    /// the user chose for the game: Steam, NVIDIA App…) wins when it exists; a missing one is skipped.
    /// </summary>
    internal static string? FindFolder(string? installPath, string? rhiFolder, string? customFolder = null)
    {
        var candidates = new List<string?> { customFolder };
        if (!string.IsNullOrEmpty(installPath))
            candidates.Add(ReadIniSavePath(installPath));
        candidates.Add(rhiFolder);
        candidates.Add(installPath);
        foreach (var c in candidates)
        {
            if (string.IsNullOrWhiteSpace(c)) continue;
            try { if (Directory.Exists(c)) return Path.GetFullPath(c); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException) { }
        }
        return null;
    }

    /// <summary>
    /// Finds the game's screenshot folder and lists its pictures, newest first. When the user chose a
    /// <paramref name="customFolder"/> that exists, it is used exclusively. Otherwise merges pictures from
    /// RHI Pictures (<paramref name="rhiPicturesFolder"/>) and ReShade candidates (reshade.ini SavePath,
    /// RHI's configured ReShade folder, the game folder), sorted newest first.
    /// </summary>
    internal static (string? Folder, List<FileInfo> Shots) FindWithShots(
        string? installPath, string? rhiFolder, bool perGame, string? exePath, string? customFolder = null,
        string? rhiPicturesFolder = null, bool rhiPicturesPerGame = true, string? gameName = null, bool preferRhiPictures = false)
    {
        if (FolderExists(customFolder))
        {
            var full = Path.GetFullPath(customFolder!);
            return (full, List(full, null, folderIsGamesOwn: true));
        }

        var merged = new List<FileInfo>();
        var seenFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddShots(List<FileInfo> list)
        {
            foreach (var f in list)
                if (seenFiles.Add(f.FullName))
                    merged.Add(f);
        }

        string? rhiPicFull = null;
        if (rhiPicturesPerGame && !string.IsNullOrWhiteSpace(rhiPicturesFolder) && !string.IsNullOrWhiteSpace(gameName))
        {
            var picRoot = Path.GetDirectoryName(rhiPicturesFolder.TrimEnd('\\', '/'));
            CaptureProtocol.MergeLegacyUnderscoreFolder(picRoot, gameName);
        }
        if (FolderExists(rhiPicturesFolder))
        {
            rhiPicFull = Path.GetFullPath(rhiPicturesFolder!);
            seenDirs.Add(rhiPicFull.TrimEnd('\\'));
            var picShots = rhiPicturesPerGame
                ? List(rhiPicFull, null, folderIsGamesOwn: true)
                : ListByPrefix(rhiPicFull, CaptureProtocol.SanitizeName(gameName));
            AddShots(picShots);
        }

        var candidates = new List<string?>();
        if (!string.IsNullOrEmpty(installPath))
            candidates.Add(ReadIniSavePath(installPath));
        candidates.Add(rhiFolder);
        candidates.Add(installPath);

        string? firstExisting = null;
        string? firstReshadeWithShots = null;
        foreach (var c in candidates)
        {
            if (string.IsNullOrWhiteSpace(c)) continue;
            string full;
            try
            {
                if (!Directory.Exists(c)) continue;
                full = Path.GetFullPath(c);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException)
            {
                continue;
            }
            var norm = full.TrimEnd('\\');
            if (!seenDirs.Add(norm)) continue;
            firstExisting ??= full;

            bool own = (perGame && SameFolder(full, rhiFolder)) || SameFolder(full, installPath);
            var shots = List(full, exePath, own);
            if (shots.Count > 0)
            {
                firstReshadeWithShots ??= full;
                AddShots(shots);
                break; // keep the first ReShade candidate that has shots (same as before)
            }
        }

        merged.Sort((a, b) => b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc));

        string? primaryFolder = preferRhiPictures
            ? (rhiPicFull ?? firstReshadeWithShots ?? firstExisting)
            : (firstReshadeWithShots ?? rhiPicFull ?? firstExisting);

        return (primaryFolder, merged);
    }

    /// <summary>Lists screenshots in a shared RHI Pictures folder whose filename starts with <paramref name="prefix"/>.</summary>
    private static List<FileInfo> ListByPrefix(string folder, string prefix)
    {
        var result = new List<FileInfo>();
        try
        {
            foreach (var f in new DirectoryInfo(folder).EnumerateFiles())
            {
                if (!Extensions.Contains(f.Extension, StringComparer.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrEmpty(prefix) && !f.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                result.Add(f);
            }
            result.Sort((a, b) => b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return result;
    }

    private static bool SameFolder(string? a, string? b)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
        try { return Path.GetFullPath(a).TrimEnd('\\').Equals(Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    /// <summary>True when <paramref name="folder"/> is set and exists.</summary>
    internal static bool FolderExists(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return false;
        try { return Directory.Exists(folder); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException)
        {
            CrashReporter.Log($"[ScreenshotLibraryService.FolderExists] {ex.Message}");
            return false;
        }
    }

    /// <summary>[SCREENSHOT] SavePath from the game's reshade.ini, made absolute; null when not set.</summary>
    internal static string? ReadIniSavePath(string gameDir)
    {
        try
        {
            var ini = Path.Combine(gameDir, "reshade.ini");
            if (!File.Exists(ini)) return null;
            var value = ParseSavePath(File.ReadAllLines(ini));
            if (string.IsNullOrWhiteSpace(value)) return null;
            value = value.Trim().Trim('"');
            return Path.IsPathRooted(value) ? value : Path.GetFullPath(Path.Combine(gameDir, value));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            CrashReporter.Log($"[ScreenshotLibraryService.ReadIniSavePath] {ex.Message}");
            return null;
        }
    }

    /// <summary>SavePath in the [SCREENSHOT] section of reshade.ini lines, or null.</summary>
    internal static string? ParseSavePath(IEnumerable<string> lines)
    {
        bool inSection = false;
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.StartsWith('[')) { inSection = line.Equals("[SCREENSHOT]", StringComparison.OrdinalIgnoreCase); continue; }
            if (!inSection) continue;
            int eq = line.IndexOf('=');
            if (eq > 0 && line.Substring(0, eq).Trim().Equals("SavePath", StringComparison.OrdinalIgnoreCase))
                return line.Substring(eq + 1).Trim();
        }
        return null;
    }

    /// <summary>
    /// The game's screenshots in <paramref name="folder"/>, newest first. Files starting with the exe name when
    /// there are any (ReShade's naming); otherwise every screenshot, but only in a folder that's the game's own.
    /// </summary>
    internal static List<FileInfo> List(string folder, string? exePath, bool folderIsGamesOwn)
    {
        var files = new List<FileInfo>();
        try
        {
            foreach (var f in new DirectoryInfo(folder).EnumerateFiles())
                if (Extensions.Contains(f.Extension, StringComparer.OrdinalIgnoreCase)) files.Add(f);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            CrashReporter.Log($"[ScreenshotLibraryService.List] {ex.Message}");
            return files;
        }
        return Filter(files, exePath, folderIsGamesOwn).OrderByDescending(f => f.LastWriteTimeUtc).ToList();
    }

    internal static IEnumerable<FileInfo> Filter(List<FileInfo> files, string? exePath, bool folderIsGamesOwn)
    {
        var exeName = string.IsNullOrEmpty(exePath) ? null : Path.GetFileNameWithoutExtension(exePath);
        if (!string.IsNullOrEmpty(exeName))
        {
            var mine = files.Where(f => MatchesExe(f.Name, exeName)).ToList();
            if (mine.Count > 0) return mine;
        }
        return folderIsGamesOwn ? files : Enumerable.Empty<FileInfo>();
    }

    /// <summary>"Game 2026-11-08 21-30-00.png" belongs to Game.exe (name, then a space or the end).</summary>
    internal static bool MatchesExe(string fileName, string exeName) =>
        fileName.StartsWith(exeName, StringComparison.OrdinalIgnoreCase)
        && (fileName.Length == exeName.Length || fileName[exeName.Length] is ' ' or '_' or '.' or '-');
}
