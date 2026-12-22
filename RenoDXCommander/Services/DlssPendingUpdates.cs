// DlssPendingUpdates.cs — which games an automatic DLSS / Streamline update is due for, and the list of games whose
// update failed (game running, download failed). Without the list such a game no longer matched the "previous newest"
// version after RHI moved that on, so it was never updated again.

using System.Text.Json;
using RenoDXCommander.Models;

namespace RenoDXCommander.Services;

internal static class DlssPendingUpdates
{
    public const string Sr = "SR", Rr = "RR", Fg = "FG", Nr = "NR", Streamline = "Streamline";

    /// <summary>"Game|Store|Slot".</summary>
    public static string Key(string gameName, string? source, string slot) =>
        GameKey.FromCard(gameName, source).ToKey() + "|" + slot;

    public static bool IsStreamline(string key) => key.EndsWith("|" + Streamline, StringComparison.OrdinalIgnoreCase);

    public static bool IsKnown(string? version) => !string.IsNullOrEmpty(version) && version != "Unknown";

    /// <summary>
    /// True when the file should go to <paramref name="newest"/>: it's still on the version that was newest before
    /// (<paramref name="previousNewest"/>, null when nothing newer came out) or on the version a failed update left it
    /// on (<paramref name="pendingFrom"/>). Versions the user picked, and v1.x, are left alone.
    /// </summary>
    public static bool IsDue(string? installed, string? newest, string? previousNewest, string? pendingFrom)
    {
        if (!IsKnown(installed) || string.IsNullOrEmpty(newest) || installed!.StartsWith("1.", StringComparison.Ordinal))
            return false;
        if (Same(installed, newest)) return false;
        return IsOn(installed, previousNewest) || Same(installed, pendingFrom);
    }

    /// <summary>A repackaged manifest entry ("2.14.16.0-v2") holds a DLL that still reports "2.14.16".</summary>
    private static bool IsOn(string installed, string? entryVersion)
    {
        if (Same(installed, entryVersion)) return true;
        var dash = entryVersion?.IndexOf('-') ?? -1;
        return dash > 0 && Same(installed, DlssStreamlineService.FormatVersion(entryVersion![..dash]));
    }

    /// <summary>The list after a game's rename: a new one, as the saved list is never changed in place.</summary>
    public static Dictionary<string, string> Renamed(IReadOnlyDictionary<string, string> pending, GameRename rename)
    {
        var result = new Dictionary<string, string>(pending, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, version) in pending)
        {
            var slotAt = key.LastIndexOf('|');
            if (slotAt < 0 || !rename.TryMap(key[..slotAt], out var newGame, out bool keepOld)) continue;
            if (!keepOld) result.Remove(key);
            result[newGame + key[slotAt..]] = version;
        }
        return result;
    }

    /// <summary>Drops the entries of games that are no longer in the library.</summary>
    public static void RemoveGone(Dictionary<string, string> pending, IEnumerable<GameKey> games)
    {
        var known = games.Select(g => g.ToKey()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (known.Count == 0) return; // no library loaded
        foreach (var key in pending.Keys.ToList())
        {
            var slotAt = key.LastIndexOf('|');
            if (slotAt < 0 || !known.Contains(key[..slotAt])) pending.Remove(key);
        }
    }

    private static bool Same(string? a, string? b) =>
        !string.IsNullOrEmpty(a) && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>The saved list; empty when it's missing or unreadable.</summary>
    public static Dictionary<string, string> Parse(string? json)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(json)) return result;
        try
        {
            foreach (var (key, version) in JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? new())
                if (!string.IsNullOrEmpty(version)) result[key] = version;
        }
        catch (JsonException ex) { CrashReporter.Log($"[DlssPendingUpdates.Parse] {ex.Message}"); }
        return result;
    }
}
