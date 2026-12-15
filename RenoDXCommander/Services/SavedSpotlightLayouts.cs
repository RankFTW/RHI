// SavedSpotlightLayouts.cs — named snapshots of a user's Spotlight layout (games list position, block arrangement,
// cards, cover size, banner height, page width, panel side, filters pin, inline components). Persisted as JSON
// under "SavedSpotlightLayouts" in settings.json. Pure logic (no WinUI objects) so it can be unit-tested.

using System.Text.Json;

namespace RenoDXCommander.Services;

public sealed class SavedSpotlightLayout
{
    public string Name { get; set; } = "";
    public string PageLayout { get; set; } = "";
    public string Cards { get; set; } = "";
    public string ListPosition { get; set; } = nameof(SpotlightListPosition.Top);
    public string PageAlign { get; set; } = nameof(SpotlightPageAlign.Center);
    public int ListColumns { get; set; } = SpotlightListLayout.DefaultColumns;
    public double CoverScale { get; set; } = 1.0;
    public double PageWidth { get; set; }
    public double HeroHeight { get; set; }
    public bool PanelLeft { get; set; }
    public bool ShelfPlain { get; set; }
    public bool FiltersAlwaysVisible { get; set; }
    public bool InlineComponents { get; set; }
}

public static class SavedSpotlightLayouts
{
    public const int MaxNameLength = 40;

    public static List<SavedSpotlightLayout> Parse(string? json)
    {
        var result = new List<SavedSpotlightLayout>();
        if (string.IsNullOrWhiteSpace(json)) return result;
        List<SavedSpotlightLayout>? loaded;
        try { loaded = JsonSerializer.Deserialize<List<SavedSpotlightLayout>>(json); }
        catch (JsonException ex)
        {
            CrashReporter.Log($"[SavedSpotlightLayouts.Parse] Unreadable saved layouts — {ex.Message}");
            return result;
        }
        foreach (var l in loaded ?? new())
        {
            var name = CleanName(l?.Name);
            if (name.Length == 0 || Find(result, name) != null) continue;
            l!.Name = name;
            result.Add(l);
        }
        return result;
    }

    public static string Serialize(IEnumerable<SavedSpotlightLayout> layouts)
        => JsonSerializer.Serialize(layouts.ToList());

    public static string CleanName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        var clean = string.Join(' ', name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return clean.Length > MaxNameLength ? clean[..MaxNameLength].TrimEnd() : clean;
    }

    public static SavedSpotlightLayout? Find(IEnumerable<SavedSpotlightLayout> layouts, string? name)
        => layouts.FirstOrDefault(l => string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Adds a layout or replaces an existing one with the same name (keeping its position in the list).</summary>
    public static bool Save(List<SavedSpotlightLayout> layouts, SavedSpotlightLayout entry)
    {
        var name = CleanName(entry.Name);
        if (name.Length == 0) return false;
        entry.Name = name;
        int idx = layouts.FindIndex(l => string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0) layouts[idx] = entry;
        else layouts.Add(entry);
        return true;
    }

    public static bool Remove(List<SavedSpotlightLayout> layouts, string? name)
    {
        int idx = layouts.FindIndex(l => string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase));
        if (idx < 0) return false;
        layouts.RemoveAt(idx);
        return true;
    }
}
