// SteamPlaytimeService.cs -- a Steam game's total playtime, read from Steam's own localconfig.vdf
// (userdata\<account>\config\localconfig.vdf: ... "apps" { "<appid>" { "Playtime" "<minutes>" } }).
// Steam updates it when a game closes, so it doesn't include the session that's running now.
// Used by the RHI overlay's Home panel. File reads: call off the UI thread.
// ReadAllLastPlayed: every app's "LastPlayed" (unix seconds) for the game list's Last played sort (GameLastPlayed).
namespace RenoDXCommander.Services;

internal static class SteamPlaytimeService
{
    /// <summary>Total minutes Steam has recorded for <paramref name="appId"/>, or null when unknown.</summary>
    internal static int? GetMinutes(int appId)
    {
        try
        {
            var steam = SteamAchievementService.SteamPath();
            if (steam == null) return null;
            var account = SteamAchievementService.AccountId(steam);
            if (account == null) return null;
            var path = Path.Combine(steam, "userdata", account.Value.ToString(), "config", "localconfig.vdf");
            if (!File.Exists(path)) return null;
            return ParseMinutes(File.ReadAllText(path), appId);
        }
        catch (IOException ex) { CrashReporter.Log($"[SteamPlaytimeService.GetMinutes] {ex.Message}"); }
        catch (UnauthorizedAccessException ex) { CrashReporter.Log($"[SteamPlaytimeService.GetMinutes] {ex.Message}"); }
        return null;
    }

    /// <summary>Every app's LastPlayed time (UTC) from this account's localconfig.vdf. Empty when Steam or the file isn't there.</summary>
    internal static Dictionary<int, DateTime> ReadAllLastPlayed()
    {
        try
        {
            var path = LocalConfigPath();
            if (path == null || !File.Exists(path)) return new();
            return ParseAllLastPlayed(File.ReadAllText(path));
        }
        catch (IOException ex) { CrashReporter.Log($"[SteamPlaytimeService.ReadAllLastPlayed] {ex.Message}"); }
        catch (UnauthorizedAccessException ex) { CrashReporter.Log($"[SteamPlaytimeService.ReadAllLastPlayed] {ex.Message}"); }
        return new();
    }

    /// <summary>An app's total minutes, and when it was last played (UTC).</summary>
    internal sealed record AppTimes(int Minutes, DateTime? LastPlayed);

    /// <summary>Every app's times from this account's localconfig.vdf. Empty when Steam or the file isn't there.</summary>
    internal static Dictionary<int, AppTimes> ReadAllApps()
    {
        try
        {
            if (LocalConfigPath() is { } path && File.Exists(path)) return ParseAllApps(File.ReadAllText(path));
        }
        catch (IOException ex) { CrashReporter.Log($"[SteamPlaytimeService.ReadAllApps] {ex.Message}"); }
        catch (UnauthorizedAccessException ex) { CrashReporter.Log($"[SteamPlaytimeService.ReadAllApps] {ex.Message}"); }
        return new();
    }

    /// <summary>This account's localconfig.vdf path, or null when Steam or the account isn't found.</summary>
    internal static string? LocalConfigPath()
    {
        var steam = SteamAchievementService.SteamPath();
        if (steam == null) return null;
        var account = SteamAchievementService.AccountId(steam);
        if (account == null) return null;
        return Path.Combine(steam, "userdata", account.Value.ToString(), "config", "localconfig.vdf");
    }

    internal static Dictionary<int, DateTime> ParseAllLastPlayed(string vdf) =>
        ParseAllApps(vdf).Where(a => a.Value.LastPlayed != null).ToDictionary(a => a.Key, a => a.Value.LastPlayed!.Value);

    /// <summary>
    /// "LastPlayed" (unix seconds, > 0) and "Playtime" (minutes) of every direct child block of "apps" in
    /// localconfig.vdf text. One pass over the block: quoted strings and braces only, as in Steam's text KeyValues.
    /// </summary>
    internal static Dictionary<int, AppTimes> ParseAllApps(string vdf)
    {
        var result = new Dictionary<int, AppTimes>();
        int apps = IndexOfKey(vdf, "apps", 0);
        if (apps < 0) return result;
        int open = vdf.IndexOf('{', apps);
        if (open < 0) return result;

        int depth = 0, currentApp = -1;
        string? pendingKey = null; // depth 1: app id; depth 2: a key waiting for its value
        for (int i = open; i < vdf.Length; i++)
        {
            char c = vdf[i];
            if (c == '{')
            {
                depth++;
                if (depth == 2) currentApp = pendingKey != null && int.TryParse(pendingKey, out var id) ? id : -1;
                pendingKey = null;
            }
            else if (c == '}')
            {
                depth--;
                pendingKey = null;
                if (depth == 1) currentApp = -1;
                if (depth == 0) break; // end of "apps"
            }
            else if (c == '"')
            {
                int end = i + 1;
                while (end < vdf.Length && !(vdf[end] == '"' && vdf[end - 1] != '\\')) end++;
                if (end >= vdf.Length) break;
                var token = vdf.Substring(i + 1, end - i - 1);
                i = end;
                if (depth == 1) pendingKey = token;
                else if (depth == 2)
                {
                    if (pendingKey == null) pendingKey = token;
                    else
                    {
                        if (currentApp > 0 && pendingKey.Equals("LastPlayed", StringComparison.OrdinalIgnoreCase)
                            && long.TryParse(token, out var secs) && secs > 0)
                            result[currentApp] = new(result.GetValueOrDefault(currentApp)?.Minutes ?? 0, DateTimeOffset.FromUnixTimeSeconds(secs).UtcDateTime);
                        else if (currentApp > 0 && pendingKey.Equals("Playtime", StringComparison.OrdinalIgnoreCase)
                            && int.TryParse(token, out var minutes) && minutes > 0)
                            result[currentApp] = new(minutes, result.GetValueOrDefault(currentApp)?.LastPlayed);
                        pendingKey = null;
                    }
                }
            }
        }
        return result;
    }

    /// <summary>
    /// The "Playtime" value of the app's block inside the "apps" block of localconfig.vdf text, or null.
    /// Only the app block's own keys count (not keys of blocks nested inside it).
    /// </summary>
    internal static int? ParseMinutes(string vdf, int appId)
    {
        int apps = IndexOfKey(vdf, "apps", 0);
        if (apps < 0) return null;
        int appsOpen = vdf.IndexOf('{', apps);
        if (appsOpen < 0) return null;
        int appsClose = MatchingBrace(vdf, appsOpen);
        if (appsClose < 0) return null;

        // The app's block must be a direct child of "apps"
        var appKey = "\"" + appId + "\"";
        int pos = appsOpen + 1;
        while (pos < appsClose)
        {
            int hit = vdf.IndexOf(appKey, pos, appsClose - pos, StringComparison.Ordinal);
            if (hit < 0) return null;
            int open = SkipSpace(vdf, hit + appKey.Length);
            if (open < appsClose && vdf[open] == '{' && Depth(vdf, appsOpen, hit) == 1)
            {
                int close = MatchingBrace(vdf, open);
                if (close < 0) return null;
                return ReadOwnInt(vdf, open, close, "Playtime");
            }
            pos = hit + appKey.Length;
        }
        return null;
    }

    /// <summary>Index of a quoted key (case-insensitive) that is followed by a block, or -1.</summary>
    private static int IndexOfKey(string s, string key, int from)
    {
        var quoted = "\"" + key + "\"";
        int i = from;
        while ((i = s.IndexOf(quoted, i, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            int next = SkipSpace(s, i + quoted.Length);
            if (next < s.Length && s[next] == '{') return i;
            i += quoted.Length;
        }
        return -1;
    }

    private static int SkipSpace(string s, int i)
    {
        while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        return i;
    }

    /// <summary>Brace depth at <paramref name="at"/>, counting from the block opened at <paramref name="open"/>.</summary>
    private static int Depth(string s, int open, int at)
    {
        int depth = 0;
        bool inString = false;
        for (int i = open; i < at; i++)
        {
            char c = s[i];
            if (c == '"' && (i == 0 || s[i - 1] != '\\')) inString = !inString;
            else if (!inString && c == '{') depth++;
            else if (!inString && c == '}') depth--;
        }
        return depth;
    }

    private static int MatchingBrace(string s, int open)
    {
        int depth = 0;
        bool inString = false;
        for (int i = open; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '"' && (i == 0 || s[i - 1] != '\\')) inString = !inString;
            else if (!inString && c == '{') depth++;
            else if (!inString && c == '}' && --depth == 0) return i;
        }
        return -1;
    }

    /// <summary>An integer value of <paramref name="key"/> directly inside the block (open, close).</summary>
    private static int? ReadOwnInt(string s, int open, int close, string key)
    {
        var quoted = "\"" + key + "\"";
        int i = open + 1;
        while ((i = s.IndexOf(quoted, i, close - i, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            if (Depth(s, open, i) == 1)
            {
                int v = SkipSpace(s, i + quoted.Length);
                if (v < close && s[v] == '"')
                {
                    int end = s.IndexOf('"', v + 1);
                    if (end > v && end < close && int.TryParse(s.AsSpan(v + 1, end - v - 1), out var minutes) && minutes >= 0)
                        return minutes;
                }
            }
            i += quoted.Length;
        }
        return null;
    }
}
