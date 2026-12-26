// AntiCheatDetector.cs — finds Easy Anti-Cheat and BattlEye by the files they ship in a game's folder.
// Looks only in a few places (no search through the whole game): the folder with the exe, the folders above it up to the
// store's folder, and that folder's own sub-folders, each with its EasyAntiCheat / BattlEye folder.

using System.Collections.Concurrent;

namespace RenoDXCommander.Services;

public static class AntiCheatDetector
{
    public const string EasyAntiCheat = "Easy Anti-Cheat";
    public const string BattlEye = "BattlEye";

    private const int MaxSubFolders = 100;
    private static readonly ConcurrentDictionary<string, IReadOnlyList<string>> _found = new(StringComparer.OrdinalIgnoreCase);

    // The store folder is part of the key: a look without it sees fewer folders, and its "nothing" must not count for the other
    private static string Key(string installPath, string? storeFolder) => $"{installPath}|{storeFolder}";

    /// <summary>What an earlier <see cref="Find"/> with the same folders found, or null when it hasn't been looked at.</summary>
    public static IReadOnlyList<string>? Known(string? installPath, string? storeFolder) =>
        !string.IsNullOrEmpty(installPath) && _found.TryGetValue(Key(installPath, storeFolder), out var known) ? known : null;

    public static void Forget(string installPath)
    {
        foreach (var key in _found.Keys)
            if (key.StartsWith(installPath + "|", StringComparison.OrdinalIgnoreCase)) _found.TryRemove(key, out _);
    }

    /// <summary>
    /// The anti-cheats in the game's files, remembered until RHI closes or the game is fully refreshed. Reads the disk: not
    /// for the UI thread. A game can ship one without using it (offline games, a leftover folder), so it's only a warning.
    /// <paramref name="lookAgain"/> reads the disk even when the answer is known (before a game is frozen: an update may
    /// have added anti-cheat since).
    /// </summary>
    public static IReadOnlyList<string> Find(string? installPath, string? storeFolder, bool lookAgain = false)
    {
        if (string.IsNullOrEmpty(installPath)) return [];
        var key = Key(installPath, storeFolder);
        if (!lookAgain && _found.TryGetValue(key, out var known)) return known;
        try
        {
            if (!Directory.Exists(installPath)) return []; // not remembered: the drive may be away
            var found = Scan(installPath, storeFolder);
            _found[key] = found;
            if (found.Count > 0) CrashReporter.Log($"[AntiCheatDetector.Find] {string.Join(", ", found)} in '{installPath}'");
            return found;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            CrashReporter.Log($"[AntiCheatDetector.Find] '{installPath}' — {ex.Message}");
            return [];
        }
    }

    internal static List<string> Scan(string installPath, string? storeFolder)
    {
        bool eac = false, battlEye = false;
        foreach (var folder in Folders(installPath, storeFolder))
        {
            foreach (var place in new[] { folder, Path.Combine(folder, "EasyAntiCheat"), Path.Combine(folder, "BattlEye") })
            {
                if (!Directory.Exists(place)) continue;
                try
                {
                    foreach (var file in Directory.EnumerateFiles(place))
                    {
                        var name = Path.GetFileName(file);
                        eac |= IsEasyAntiCheatFile(name);
                        battlEye |= IsBattlEyeFile(name);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    CrashReporter.Log($"[AntiCheatDetector.Scan] '{place}' — {ex.Message}");
                }
            }
            if (eac && battlEye) break;
        }
        var found = new List<string>();
        if (eac) found.Add(EasyAntiCheat);
        if (battlEye) found.Add(BattlEye);
        return found;
    }

    internal static bool IsEasyAntiCheatFile(string name) =>
        name.Equals("start_protected_game.exe", StringComparison.OrdinalIgnoreCase)
        || (name.StartsWith("EasyAntiCheat", StringComparison.OrdinalIgnoreCase) && IsProgram(name));

    internal static bool IsBattlEyeFile(string name) =>
        IsProgram(name)
        && (name.StartsWith("BEService", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("BEClient", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith("_BE.exe", StringComparison.OrdinalIgnoreCase));

    private static bool IsProgram(string name) =>
        name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<string> Folders(string installPath, string? storeFolder)
    {
        var folder = Path.TrimEndingDirectorySeparator(installPath.Replace('/', '\\'));
        var root = UnrealRootAbove(string.IsNullOrEmpty(storeFolder) ? folder : Path.TrimEndingDirectorySeparator(storeFolder.Replace('/', '\\')));
        yield return folder;
        if (!folder.Equals(root, StringComparison.OrdinalIgnoreCase))
        {
            // Not inside the store's folder (picked by hand): the folders above it may be anything
            if (folder.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase))
                for (var up = Path.GetDirectoryName(folder); up != null && up.Length > root.Length; up = Path.GetDirectoryName(up))
                    yield return up;
            yield return root;
        }
        if (!Directory.Exists(root)) yield break;
        var options = new EnumerationOptions { IgnoreInaccessible = true };
        foreach (var sub in Directory.EnumerateDirectories(root, "*", options).Take(MaxSubFolders)) yield return sub;
    }

    /// <summary>
    /// The game's own folder when only its exe folder is known (a game added by hand, a running process):
    /// &lt;game&gt;\&lt;project&gt;\Binaries\Win64 gives &lt;game&gt;, where Unreal games keep EasyAntiCheat and their launcher. Only with
    /// Unreal's Engine folder there; without it &lt;project&gt; is the game's folder, and the one above may hold other games.
    /// </summary>
    private static string UnrealRootAbove(string folder)
    {
        static bool IsBinaries(string? path) => Path.GetFileName(path)?.Equals("Binaries", StringComparison.OrdinalIgnoreCase) == true;
        var binaries = IsBinaries(folder) ? folder : Path.GetDirectoryName(folder) is { } up && IsBinaries(up) ? up : null;
        if (Path.GetDirectoryName(binaries) is not { } project || Path.GetDirectoryName(project) is not { } game) return folder;
        return Path.GetDirectoryName(game) != null && Directory.Exists(Path.Combine(game, "Engine")) ? game : project;
    }
}
