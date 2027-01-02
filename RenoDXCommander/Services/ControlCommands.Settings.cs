// ControlCommands.Settings.cs -- parsing and rules for the control pipe's per-game settings commands
// (component-config, reshade-settings, optiscaler-settings, addons). No UI here, so it is unit-tested.

using System.Text.Json.Nodes;

namespace RenoDXCommander.Services;

public static partial class ControlCommands
{
    // CRCGI definitions are written only to the active effect's preset section.
    // Keep this separate from operations that switch presets or replace ReShade.ini.
    internal static bool TryParseCrcgiQuality(IReadOnlyDictionary<string, string> options,
        out string? cascades, out string? density)
    {
        cascades = OptValue(options, "crcgi-cascades")?.ToLowerInvariant();
        density = OptValue(options, "crcgi-probe-density")?.ToLowerInvariant();
        return options.Count > 0 && options.Keys.All(k => k is "crcgi-cascades" or "crcgi-probe-density")
            && (!options.ContainsKey("crcgi-cascades") || cascades is "4" or "5" or "6" or "7" or "8" or "default")
            && (!options.ContainsKey("crcgi-probe-density") || density is "100" or "125" or "150" or "200" or "default");
    }

    public static bool TryParseCapturePreset(string? raw, out string preset)
        => CapturePresets.TryNormalize(raw, out preset);

    public static bool TryParseCaptureMethod(string? raw, out string method)
    {
        method = CaptureProtocol.NormalizeMethod(raw);
        return method.Equals(raw?.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>An option's value, trimmed; null when it's missing or blank.</summary>
    public static string? OptValue(IReadOnlyDictionary<string, string>? options, string key)
        => options != null && options.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;

    public static bool OptFlag(IReadOnlyDictionary<string, string>? options, string key)
        => OptValue(options, key)?.Equals("true", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>Whether a value means "back to the default": default, auto or RHI's own placeholder.</summary>
    public static bool IsDefaultWord(string value)
        => value.Equals("default", StringComparison.OrdinalIgnoreCase) || value.Equals("auto", StringComparison.OrdinalIgnoreCase)
           || value == DllOverrideService.PlaceholderName;

    /// <summary>The item a request names, ignoring case, spaces and punctuation; an exact match (ignoring case) wins.</summary>
    public static string? MatchName(IEnumerable<string> items, string? wanted)
    {
        var raw = wanted?.Trim() ?? "";
        var list = items as IReadOnlyCollection<string> ?? items.ToList();
        if (list.FirstOrDefault(i => i.Equals(raw, StringComparison.OrdinalIgnoreCase)) is { } exact) return exact;
        var norm = ControlTargets.Normalize(raw);
        if (norm.Length == 0) return null;
        var matches = list.Where(i => ControlTargets.Normalize(i) == norm).ToList();
        return matches.Count == 1 ? matches[0] : null; // two that only differ in punctuation: don't guess
    }

    // ── Settings files (component-config) ────────────────────────────────────

    /// <summary>Accept the Nexus SR modes or an exact advertised/previously saved pin; never guess a version.</summary>
    public static bool TryParseNrNexusSrSelection(string? value, IReadOnlyList<string> offered, string saved, out string selection)
    {
        selection = "";
        if (string.IsNullOrWhiteSpace(value)) return false;
        if (value.Equals("Bundled", StringComparison.OrdinalIgnoreCase)) return true;
        if (value.Equals(NrNexusService.LatestSr, StringComparison.OrdinalIgnoreCase))
        {
            selection = NrNexusService.LatestSr;
            return true;
        }
        var match = offered.FirstOrDefault(v => v.Equals(value, StringComparison.OrdinalIgnoreCase));
        if (match == null && saved.Equals(value, StringComparison.OrdinalIgnoreCase)) match = saved;
        if (match == null) return false;
        selection = match;
        return true;
    }

    /// <summary>One key=value line of a settings file.</summary>
    public record IniEntry(string Section, string Key, string Value);

    /// <summary>A change asked for: <c>Section.Key=Value</c>.</summary>
    public record IniAssignment(string Name, string Value);

    /// <summary>Every key in the file, in order; the first one counts when a key is there twice. Comments are left out.</summary>
    public static List<IniEntry> ReadIni(IEnumerable<string> lines)
    {
        var result = new List<IniEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var section = "";
        foreach (var raw in lines)
        {
            var t = raw.Trim();
            if (t.Length == 0 || t[0] is ';' or '#') continue;
            if (t[0] == '[' && t.EndsWith(']')) { section = t[1..^1].Trim(); continue; }
            int eq = t.IndexOf('=');
            if (eq <= 0) continue;
            var key = t[..eq].Trim();
            if (seen.Add($"{section}\n{key}")) result.Add(new IniEntry(section, key, t[(eq + 1)..].Trim()));
        }
        return result;
    }

    /// <summary>Reads <c>Section.Key=Value</c> lines (one per line). False with the reason when one can't be read.</summary>
    public static bool TryParseAssignments(string? raw, out List<IniAssignment> assignments, out string? error)
    {
        assignments = new List<IniAssignment>();
        error = null;
        foreach (var line in (raw ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int eq = line.IndexOf('=');
            var name = eq > 0 ? line[..eq].Trim() : "";
            int dot = name.LastIndexOf('.');
            if (dot <= 0 || dot == name.Length - 1 || name.IndexOfAny(new[] { '[', ']', ';', '#', '\r' }) >= 0)
            {
                error = $"'{line}' isn't Section.Key=Value.";
                return false;
            }
            assignments.Add(new IniAssignment(name, line[(eq + 1)..].Trim()));
        }
        if (assignments.Count == 0) error = "Nothing to set.";
        return error == null;
    }

    /// <summary>
    /// The section and key an assignment means: one already in the file (its spelling is kept; a section or key may
    /// hold dots itself), else split at the last dot. Known says whether the file has it.
    /// </summary>
    public static (string Section, string Key, bool Known) ResolveSetting(string name, IEnumerable<IniEntry> existing)
    {
        if (existing.FirstOrDefault(e => e.Section.Length > 0 && $"{e.Section}.{e.Key}".Equals(name, StringComparison.OrdinalIgnoreCase)) is { } e)
            return (e.Section, e.Key, true);
        int dot = name.LastIndexOf('.');
        return (name[..dot].Trim(), name[(dot + 1)..].Trim(), false);
    }

    /// <summary>The settings as { "Section": { "Key": "Value" } }.</summary>
    public static JsonObject IniJson(IEnumerable<IniEntry> entries)
    {
        var result = new JsonObject();
        foreach (var group in entries.GroupBy(e => e.Section, StringComparer.OrdinalIgnoreCase))
        {
            var section = new JsonObject();
            foreach (var e in group) section[e.Key] = e.Value;
            result[group.Key] = section;
        }
        return result;
    }

    // ── ReShade channel ──────────────────────────────────────────────────────

    public enum RsChannelKind { Stable, Nightly, Async, NoAddons, Legacy, LegacyNoAddons, Custom }

    /// <summary>
    /// Reads a ReShade channel. A version number ("6.3.3") means Legacy with that version. Null when it isn't one.
    /// </summary>
    public static (RsChannelKind Kind, string? Version)? ParseRsChannel(string? raw)
    {
        var text = raw?.Trim() ?? "";
        switch (ControlTargets.Normalize(text))
        {
            case "stable" or "default" or "addon" or "addons": return (RsChannelKind.Stable, null);
            case "nightly": return (RsChannelKind.Nightly, null);
            case "async": return (RsChannelKind.Async, null);
            case "noaddons" or "noaddon": return (RsChannelKind.NoAddons, null);
            case "legacy": return (RsChannelKind.Legacy, null);
            case "legacynoaddons" or "legacynoaddon": return (RsChannelKind.LegacyNoAddons, null);
            case "custom": return (RsChannelKind.Custom, null);
        }
        return text.Contains('.') && System.Version.TryParse(text, out _) ? (RsChannelKind.Legacy, text) : null;
    }

    /// <summary>Splits a list of names at ';' (names and file names can hold commas), trimmed and without repeats.</summary>
    public static List<string> SplitNames(string? raw, char separator = ';')
        => (raw ?? "").Split(separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                      .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    // ── Overrides ────────────────────────────────────────────────────────────

    /// <summary>The Graphics API item a request names ("dx12", "DirectX12", "vulkan", "auto"), or null.</summary>
    public static string? ParseApi(string? raw, IEnumerable<string> items)
    {
        var norm = ControlTargets.Normalize(raw ?? "");
        if (norm.StartsWith("dx", StringComparison.Ordinal)) norm = "directx" + norm[2..];
        else if (norm.StartsWith("d3d", StringComparison.Ordinal)) norm = "directx" + norm[3..];
        else if (norm == "ddraw") norm = "directdraw";
        else if (norm == "default") norm = "auto";
        return items.FirstOrDefault(i => ControlTargets.Normalize(i) == norm);
    }

    /// <summary>The components Update All can leave out of one game (game overrides --exclude-updates / --include-updates).</summary>
    public static readonly IReadOnlyList<string> UpdateAllComponents =
        ["reshade", "renodx", "relimiter", "display-commander", "optiscaler", "re-framework", "dxvk", "luma"];

    /// <summary>Reads a comma-separated list of <see cref="UpdateAllComponents"/>. False with the first name that isn't one.</summary>
    public static bool TryParseUpdateComponents(string? raw, out List<string> components, out string? unknown)
    {
        components = new List<string>();
        unknown = null;
        foreach (var name in SplitNames(raw, ','))
        {
            if (MatchName(UpdateAllComponents, name) is not { } match) { unknown = name; return false; }
            if (!components.Contains(match)) components.Add(match);
        }
        return true;
    }

    /// <summary>"32" / "64" / "auto" (also "32-bit", "x64") as the Bitness dropdown's item, or null.</summary>
    public static string? ParseBitness(string? raw) => ControlTargets.Normalize(raw ?? "") switch
    {
        "32" or "32bit" or "x86" => "32-bit",
        "64" or "64bit" or "x64" => "64-bit",
        "auto" or "default" => "Auto",
        _ => null,
    };
}
