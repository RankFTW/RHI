// LumaPackage.cs — Luma's two release formats and its settings file (docs/luma-standalone-plan.md).
//   ReShadeAddon (Filoppi's releases until the switch): dxgi.dll = ReShade, Luma = Luma-<Game>.addon.
//   Standalone (Luma 2 era): dxgi.dll = Luma itself, which loads ReShade64.dll / ReShade32.dll from beside it.
// The format is read from each archive's contents, so RHI follows Luma's releases without a setting or flag.
// LumaToml edits Luma.toml (Luma's settings in the standalone builds) line by line. LumaSource is the GitHub repo
// RHI downloads Luma from (a test repo with unlock.txt + luma_repo.txt). Pure logic except the small file helpers.

namespace RenoDXCommander.Services;

public enum LumaFormat
{
    /// <summary>dxgi.dll is ReShade and Luma is a ReShade add-on (Luma-&lt;Game&gt;.addon).</summary>
    ReShadeAddon,
    /// <summary>dxgi.dll is Luma, which loads ReShade64.dll / ReShade32.dll beside it.</summary>
    Standalone,
}

public static class LumaPackage
{
    /// <summary>Luma's own DLL in the standalone format (always this name in Luma's releases).</summary>
    public const string StandaloneDll = "dxgi.dll";

    public static bool IsAddonFile(string fileName) =>
        fileName.EndsWith(".addon", StringComparison.OrdinalIgnoreCase)
        || fileName.EndsWith(".addon64", StringComparison.OrdinalIgnoreCase)
        || fileName.EndsWith(".addon32", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The format of a Luma package from the file names at its content root (after any game-name folder is
    /// stripped) and whether its root dxgi.dll is ReShade. An add-on at the root or a ReShade dxgi.dll = the
    /// add-on format; a dxgi.dll that isn't ReShade = standalone; nothing to go by = the add-on format (as before).
    /// </summary>
    public static LumaFormat Detect(IEnumerable<string> rootFileNames, bool rootDxgiIsReShade)
    {
        bool hasAddon = false, hasDxgi = false;
        foreach (var name in rootFileNames)
        {
            if (IsAddonFile(name)) hasAddon = true;
            else if (name.Equals(StandaloneDll, StringComparison.OrdinalIgnoreCase)) hasDxgi = true;
        }
        if (hasAddon) return LumaFormat.ReShadeAddon;
        return hasDxgi && !rootDxgiIsReShade ? LumaFormat.Standalone : LumaFormat.ReShadeAddon;
    }

    /// <summary>True for an archive path at the content root: "dxgi.dll", not "Luma/dxgi.dll".</summary>
    public static bool IsRootFile(string relativePath, string fileName) =>
        relativePath.Replace('\\', '/').Trim('/').Equals(fileName, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Line edits of Luma.toml: only the key's line changes, the rest (comments, other tables) is kept.</summary>
public static class LumaToml
{
    public const string FileName = "Luma.toml";
    public const string LumaSection = "Luma";
    public const string DisplayModeKey = "DisplayMode";   // 0 SDR, 1 HDR
    public const string OverlayKeyKey = "OverlayKey";     // Win32 virtual-key code; Luma's default is Insert
    public const string ScenePeakWhiteKey = "ScenePeakWhite"; // peak nits; 0 or less = the display's own (same key in reshade.ini [Luma] for the add-on format)

    /// <summary>Luma.toml for a game: Luma\Luma.toml when it exists (Luma 2's place), else beside Luma's dll.</summary>
    public static string PathFor(string gameDir)
    {
        var inFolder = Path.Combine(gameDir, "Luma", FileName);
        return File.Exists(inFolder) ? inFolder : Path.Combine(gameDir, FileName);
    }

    private static bool IsTableHeader(string trimmed, out string name)
    {
        name = "";
        if (!trimmed.StartsWith('[') || trimmed.StartsWith("[[")) return false;
        int end = trimmed.IndexOf(']');
        if (end < 0) return false;
        name = trimmed[1..end].Trim().Trim('"');
        return true;
    }

    private static bool IsKeyLine(string trimmed, string key)
    {
        int eq = trimmed.IndexOf('=');
        if (eq <= 0) return false;
        return trimmed[..eq].Trim().Trim('"').Equals(key, StringComparison.Ordinal);
    }

    /// <summary>The raw value of <paramref name="key"/> in [<paramref name="section"/>], or null.</summary>
    public static string? GetValue(string text, string section, string key)
    {
        string? current = null;
        foreach (var raw in text.Split('\n'))
        {
            var t = raw.Trim();
            if (IsTableHeader(t, out var name)) { current = name; continue; }
            if (current == section && IsKeyLine(t, key))
                return t[(t.IndexOf('=') + 1)..].Trim().Trim('"');
        }
        return null;
    }

    /// <summary>
    /// Sets <paramref name="key"/> = <paramref name="value"/> (written as is: pass numbers bare, strings quoted) in
    /// [<paramref name="section"/>]; adds the key at the end of the table, or the table at the end of the text.
    /// </summary>
    public static string SetValue(string text, string section, string key, string value)
    {
        var nl = text.Contains("\r\n") ? "\r\n" : "\n";
        var lines = text.Length == 0 ? new List<string>() : text.Replace("\r\n", "\n").Split('\n').ToList();
        if (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        var newLine = $"{key} = {value}";

        string? current = null;
        int tableEnd = -1;
        for (int i = 0; i < lines.Count; i++)
        {
            var t = lines[i].Trim();
            if (IsTableHeader(t, out var name))
            {
                if (current == section) break; // past our table
                current = name;
                if (name == section) tableEnd = i + 1;
                continue;
            }
            if (current != section) continue;
            if (IsKeyLine(t, key)) { lines[i] = newLine; return string.Join(nl, lines) + nl; }
            if (t.Length > 0) tableEnd = i + 1;
        }

        if (tableEnd >= 0) lines.Insert(tableEnd, newLine);
        else
        {
            if (lines.Count > 0 && lines[^1].Trim().Length > 0) lines.Add("");
            lines.Add($"[{section}]");
            lines.Add(newLine);
        }
        return string.Join(nl, lines) + nl;
    }

    /// <summary>Removes <paramref name="key"/> from [<paramref name="section"/>] (the table header stays).</summary>
    public static string RemoveValue(string text, string section, string key)
    {
        var nl = text.Contains("\r\n") ? "\r\n" : "\n";
        var lines = text.Replace("\r\n", "\n").Split('\n').ToList();
        string? current = null;
        for (int i = 0; i < lines.Count; i++)
        {
            var t = lines[i].Trim();
            if (IsTableHeader(t, out var name)) { current = name; continue; }
            if (current == section && IsKeyLine(t, key)) { lines.RemoveAt(i); break; }
        }
        return string.Join(nl, lines).TrimEnd('\n', '\r') + nl;
    }

    // ── File helpers ─────────────────────────────────────────────────────────

    public static string? Get(string gameDir, string section, string key)
    {
        try
        {
            var path = PathFor(gameDir);
            return File.Exists(path) ? GetValue(File.ReadAllText(path), section, key) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[LumaToml.Get] '{gameDir}' — {ex.Message}");
            return null;
        }
    }

    /// <summary>Writes one key (creates Luma.toml when missing). False when the file couldn't be written.</summary>
    public static bool Set(string gameDir, string section, string key, string value) =>
        Edit(gameDir, text => SetValue(text, section, key, value), create: true);

    public static bool Remove(string gameDir, string section, string key) =>
        Edit(gameDir, text => RemoveValue(text, section, key), create: false);

    private static bool Edit(string gameDir, Func<string, string> change, bool create)
    {
        var path = PathFor(gameDir);
        try
        {
            if (!File.Exists(path) && !create) return true;
            var text = File.Exists(path) ? File.ReadAllText(path) : "";
            var updated = change(text);
            if (updated != text) File.WriteAllText(path, updated);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[LumaToml.Edit] '{path}' — {ex.Message}");
            return false;
        }
    }
}

/// <summary>
/// The GitHub repo Luma is downloaded from. Defaults to Filoppi/Luma-Framework, can be switched to
/// Izueh/Luma-Framework in Settings › ReShade &amp; Luma (or overridden via %LocalAppData%\RHI\luma_repo.txt
/// with unlock.txt for dev testing).
/// </summary>
public static class LumaSource
{
    public const string DefaultRepo = "Filoppi/Luma-Framework";
    public const string IzuehRepo   = "Izueh/Luma-Framework";

    private static readonly string OverrideFile = RhiPaths.Combine("luma_repo.txt");

    private static string? _configuredRepo;
    private static string? _repo;

    public static string Repo => _repo ??= ReadRepo();

    public static bool IsOverridden => !Repo.Equals(DefaultRepo, StringComparison.OrdinalIgnoreCase);

    public static string NormalizeRepo(string? repo)
    {
        var v = (repo ?? "").Trim();
        if (v.Equals("izueh", StringComparison.OrdinalIgnoreCase)
            || v.Equals(IzuehRepo, StringComparison.OrdinalIgnoreCase))
            return IzuehRepo;
        return DefaultRepo;
    }

    public static void SetConfiguredRepo(string? repo)
    {
        _configuredRepo = NormalizeRepo(repo);
        _repo = null;
    }

    private static string ReadRepo()
    {
        try
        {
            if (DevUnlockService.IsUnlocked && File.Exists(OverrideFile))
            {
                var line = File.ReadLines(OverrideFile).Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);
                if (line != null && IsRepoName(line))
                {
                    CrashReporter.Log($"[LumaSource] Using test repo '{line}' (luma_repo.txt)");
                    return line;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[LumaSource] luma_repo.txt unreadable — {ex.Message}");
        }
        return _configuredRepo ?? DefaultRepo;
    }

    /// <summary>"owner/name" with GitHub's allowed characters only.</summary>
    public static bool IsRepoName(string s) =>
        System.Text.RegularExpressions.Regex.IsMatch(s, @"^[A-Za-z0-9-]+/[A-Za-z0-9._-]+$");

    public static string ReleasesListApi => $"https://api.github.com/repos/{Repo}/releases?per_page=1";
    public static string LatestReleaseApi => $"https://api.github.com/repos/{Repo}/releases/latest";

    /// <summary>
    /// A Luma release download from Filoppi's repo, pointed at the test repo's latest release when one is set
    /// (same asset name). Anything else is returned unchanged.
    /// </summary>
    public static string ResolveDownloadUrl(string url) => ResolveDownloadUrl(url, Repo);

    public static string ResolveDownloadUrl(string url, string repo)
    {
        if (repo.Equals(DefaultRepo, StringComparison.OrdinalIgnoreCase)) return url;
        var prefix = $"https://github.com/{DefaultRepo}/releases/";
        if (!url.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return url;
        var asset = url[(url.LastIndexOf('/') + 1)..];
        return asset.Length == 0 ? url : $"https://github.com/{repo}/releases/latest/download/{asset}";
    }

    /// <summary>Downloads are only taken from Filoppi's GitHub, or the test repo when one is set.</summary>
    public static bool IsAllowedDownload(string url) =>
        url.StartsWith($"https://github.com/{DefaultRepo.Split('/')[0]}/", StringComparison.OrdinalIgnoreCase)
        || (IsOverridden && url.StartsWith($"https://github.com/{Repo}/", StringComparison.OrdinalIgnoreCase));
}
