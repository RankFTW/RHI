// GameDetectionService.Steam.cs — Steam platform game detection
using System.Text.RegularExpressions;
using RenoDXCommander.Models;

namespace RenoDXCommander.Services;

public partial class GameDetectionService
{
    // ── Steam ─────────────────────────────────────────────────────────────────────

    public List<DetectedGame> FindSteamGames()
    {
        var games = new List<DetectedGame>();
        var steamPath = ReadRegistry(@"SOFTWARE\Valve\Steam", "SteamPath")
                     ?? ReadRegistry(@"SOFTWARE\WOW6432Node\Valve\Steam", "SteamPath");
        if (steamPath == null) return games;
        steamPath = steamPath.Replace('/', '\\');

        foreach (var library in FindSteamLibraries(steamPath))
        {
            var steamapps = Path.Combine(library, "steamapps");
            if (!Directory.Exists(steamapps)) continue;
            foreach (var acf in Directory.GetFiles(steamapps, "appmanifest_*.acf"))
            {
                try
                {
                    var content = File.ReadAllText(acf);
                    var name       = ExtractVdfValue(content, "name");
                    var installDir = ExtractVdfValue(content, "installdir");
                    if (installDir == null) continue;
                    var acfAppId = ExtractAppIdFromAcfFilename(Path.GetFileName(acf));
                    // A placeholder name ("appid_244160") is replaced below from Steam's appinfo.vdf
                    if (name == null && acfAppId == null) continue;
                    name ??= "";
                    var rootPath = Path.Combine(steamapps, "common", installDir);
                    if (!Directory.Exists(rootPath)) continue;
                    var game = new DetectedGame { Name = name, InstallPath = rootPath, Source = "Steam" };
                    if (acfAppId.HasValue)
                        game.SteamAppId = acfAppId.Value;
                    games.Add(game);
                }
                catch (Exception ex) { CrashReporter.Log($"[GameDetectionService.FindSteamGames] Failed to parse ACF '{acf}' — {ex.Message}"); }
            }
        }
        EnrichFromAppInfo(games, steamPath);
        return games;
    }

    /// <summary>
    /// Steam writes "appid_&lt;id&gt;" (or no name) into an app manifest when it installs a game before it has
    /// the app's details, and keeps it until the game updates; the Steam library shows the real name from
    /// appcacheppinfo.vdf. Use that name. Games whose name can't be found keep the placeholder (or the
    /// install folder's name when there is none at all).
    /// </summary>
    private static void EnrichFromAppInfo(List<DetectedGame> games, string steamPath)
    {
        var ids = games.Where(g => g.SteamAppId.HasValue).Select(g => g.SteamAppId!.Value).Distinct().ToList();
        if (ids.Count == 0) return;
        var info = SteamAppInfoReader.ReadAppInfo(Path.Combine(steamPath, "appcache", "appinfo.vdf"), ids);
        int vacCount = 0;
        int skippedNonGame = 0;
        for (int i = games.Count - 1; i >= 0; i--)
        {
            var g = games[i];
            if (g.SteamAppId is int id && info.TryGetValue(id, out var meta))
            {
                if (SteamAppInfoReader.IsNonGameAppType(meta.AppType))
                {
                    CrashReporter.Log($"[GameDetectionService.EnrichFromAppInfo] Skipping non-game Steam app '{(string.IsNullOrWhiteSpace(g.Name) ? meta.Name : g.Name)}' (AppID {id}, type='{meta.AppType}')");
                    games.RemoveAt(i);
                    skippedNonGame++;
                    continue;
                }
                if (meta.IsVac)
                {
                    g.IsVacProtected = true;
                    vacCount++;
                }
                if (SteamAppInfoReader.IsPlaceholderName(g.Name, g.SteamAppId))
                {
                    var old = g.Name;
                    if (!string.IsNullOrWhiteSpace(meta.Name))
                        g.Name = meta.Name;
                    else if (string.IsNullOrWhiteSpace(g.Name))
                        g.Name = Path.GetFileName(g.InstallPath.TrimEnd(Path.DirectorySeparatorChar));
                    CrashReporter.Log(g.Name == old
                        ? $"[GameDetectionService.EnrichFromAppInfo] '{old}': no name in Steam's appinfo.vdf, kept"
                        : $"[GameDetectionService.EnrichFromAppInfo] '{old}' -> '{g.Name}' (Steam's manifest has no real name)");
                }
            }
            else if (SteamAppInfoReader.IsPlaceholderName(g.Name, g.SteamAppId) && string.IsNullOrWhiteSpace(g.Name))
            {
                g.Name = Path.GetFileName(g.InstallPath.TrimEnd(Path.DirectorySeparatorChar));
            }
        }
        if (vacCount > 0)
            CrashReporter.Log($"[GameDetectionService.EnrichFromAppInfo] Detected {vacCount} VAC-protected Steam game(s)");
        if (skippedNonGame > 0)
            CrashReporter.Log($"[GameDetectionService.EnrichFromAppInfo] Auto-skipped {skippedNonGame} non-game Steam app(s) via appinfo.vdf");
    }

    /// <summary>
    /// Extracts the numeric Steam AppID from an ACF filename like "appmanifest_601150.acf".
    /// Returns null if the filename does not match the expected pattern.
    /// </summary>
    internal static int? ExtractAppIdFromAcfFilename(string filename)
    {
        var name = Path.GetFileNameWithoutExtension(filename);
        if (name != null
            && name.StartsWith("appmanifest_")
            && int.TryParse(name["appmanifest_".Length..], out var appId))
        {
            return appId;
        }
        return null;
    }

    private List<string> FindSteamLibraries(string steamPath)
    {
        var libraries = new List<string> { steamPath };
        var vdfPath   = Path.Combine(steamPath, "steamapps", "libraryfolders.vdf");
        if (!File.Exists(vdfPath)) return libraries;
        foreach (Match m in Regex.Matches(File.ReadAllText(vdfPath), @"""path""\s+""([^""]+)"""))
        {
            var lib = m.Groups[1].Value.Replace(@"\\", @"\");
            if (Directory.Exists(lib) && !libraries.Contains(lib)) libraries.Add(lib);
        }
        return libraries;
    }
}
