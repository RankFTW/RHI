// SavedThemes.cs — the user's saved colour themes (Settings › General › Appearance › Saved themes): named copies of
// Custom colours, saved by hand or when a theme code is imported. Persisted as JSON under "SavedThemes" in the
// settings file. Pure logic (no WinUI objects) so it can be unit-tested; SettingsHandler.ThemeSaved.cs is the UI.

using System.Text.Json;

namespace RenoDXCommander.Services;

/// <summary>A saved theme: its name and colours in <see cref="ThemePalette.ToCustomString"/> form.</summary>
public sealed class SavedTheme
{
    public string Name { get; set; } = "";
    public string Colors { get; set; } = "";
}

public static class SavedThemes
{
    public const int MaxNameLength = 40;

    /// <summary>Reads the saved JSON. Unreadable JSON, nameless entries and later duplicates of a name are dropped.</summary>
    public static List<SavedTheme> Parse(string? json)
    {
        var result = new List<SavedTheme>();
        if (string.IsNullOrWhiteSpace(json)) return result;
        List<SavedTheme>? loaded;
        try { loaded = JsonSerializer.Deserialize<List<SavedTheme>>(json); }
        catch (JsonException ex)
        {
            CrashReporter.Log($"[SavedThemes.Parse] Unreadable saved themes — {ex.Message}");
            return result;
        }
        foreach (var t in loaded ?? new())
        {
            var name = CleanName(t?.Name);
            if (name.Length == 0 || string.IsNullOrWhiteSpace(t!.Colors) || Find(result, name) != null) continue;
            result.Add(new SavedTheme { Name = name, Colors = t.Colors });
        }
        return result;
    }

    public static string Serialize(IEnumerable<SavedTheme> themes) => JsonSerializer.Serialize(themes.ToList());

    /// <summary>Trimmed, inner whitespace runs collapsed to one space, at most <see cref="MaxNameLength"/> characters.</summary>
    public static string CleanName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        var clean = string.Join(' ', name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return clean.Length > MaxNameLength ? clean[..MaxNameLength].TrimEnd() : clean;
    }

    public static SavedTheme? Find(IEnumerable<SavedTheme> themes, string? name) =>
        themes.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary><paramref name="baseName"/>, or "baseName 2", "baseName 3", … when that name is taken.</summary>
    public static string UniqueName(IEnumerable<SavedTheme> themes, string baseName)
    {
        var list = themes as IList<SavedTheme> ?? themes.ToList();
        baseName = CleanName(baseName);
        if (baseName.Length == 0) baseName = "My theme";
        if (Find(list, baseName) == null) return baseName;
        for (int n = 2; ; n++)
        {
            var suffix = " " + n;
            var stem = baseName.Length + suffix.Length > MaxNameLength ? baseName[..(MaxNameLength - suffix.Length)].TrimEnd() : baseName;
            var candidate = stem + suffix;
            if (Find(list, candidate) == null) return candidate;
        }
    }

    /// <summary>Adds a theme, or replaces the colours of the one with the same name (keeping its place in the list).</summary>
    public static SavedTheme AddOrReplace(List<SavedTheme> themes, string name, ThemePalette palette)
    {
        name = CleanName(name);
        if (name.Length == 0) throw new ArgumentException("A saved theme needs a name", nameof(name));
        var existing = Find(themes, name);
        if (existing != null)
        {
            existing.Colors = palette.ToCustomString();
            return existing;
        }
        var t = new SavedTheme { Name = name, Colors = palette.ToCustomString() };
        themes.Add(t);
        return t;
    }

    /// <summary>False when the new name is empty or another saved theme already has it (a change of case alone is allowed).</summary>
    public static bool TryRename(List<SavedTheme> themes, SavedTheme theme, string newName)
    {
        newName = CleanName(newName);
        if (newName.Length == 0) return false;
        var other = Find(themes, newName);
        if (other != null && !ReferenceEquals(other, theme)) return false;
        theme.Name = newName;
        return true;
    }

    public static ThemePalette PaletteOf(SavedTheme theme) => ThemePalette.ParseCustom(theme.Colors, ThemePalette.Default);

    /// <summary>True when the saved theme has exactly these colours (compared in saved form, so key order and case don't matter).</summary>
    public static bool Matches(SavedTheme theme, string? customColours) =>
        !string.IsNullOrWhiteSpace(customColours)
        && string.Equals(PaletteOf(theme).ToCustomString(),
            ThemePalette.ParseCustom(customColours, ThemePalette.Default).ToCustomString(), StringComparison.OrdinalIgnoreCase);
}
