namespace RenoDXCommander.Services;

/// <summary>
/// Sizes (percent) of the parts of RHI's window that Ctrl + mouse wheel changes one at a time, by key
/// ("Page.Spotlight", "List.Spotlight", "Panel", "Card.Achievements"…). Saved as "key=110;key=80"; a part at
/// 100% isn't saved. The top bar and the Classic+ / Tabs game list have their own older settings.
/// </summary>
public sealed class SectionScales
{
    public const int Min = 50, Max = 200, Step = 5;
    public const string SpotlightList = "List.Spotlight", Panel = "Panel", Footer = "Footer", Settings = "Settings";

    private readonly Dictionary<string, int> _sizes = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The game page, per layout.</summary>
    public static string Page(string layout) => "Page." + layout;
    public static string Card(string card) => "Card." + card;

    public int Percent(string key) => _sizes.TryGetValue(key, out var p) ? p : 100;
    public double Factor(string key) => Percent(key) / 100.0;
    public bool Any => _sizes.Count > 0;

    public void Set(string key, int percent)
    {
        percent = Math.Clamp(percent, Min, Max);
        if (percent == 100) _sizes.Remove(key);
        else _sizes[key] = percent;
    }

    public void Clear() => _sizes.Clear();

    /// <summary>The next size up or down, on a multiple of 5 (a size set by dragging can be in between).</summary>
    public static int Next(int current, bool up) => Math.Clamp(
        up ? (current / Step + 1) * Step : (current + Step - 1) / Step * Step - Step, Min, Max);

    public static SectionScales Parse(string? saved)
    {
        var s = new SectionScales();
        foreach (var part in (saved ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int at = part.LastIndexOf('=');
            if (at > 0 && int.TryParse(part[(at + 1)..], out var p)) s.Set(part[..at].Trim(), p);
        }
        return s;
    }

    public override string ToString() =>
        string.Join(";", _sizes.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}={p.Value}"));
}
