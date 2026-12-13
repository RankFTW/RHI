using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

/// <summary>
/// The per-game Shaders / Addons modes and what each one loads. Saved values: "Global" (= no entry), "Custom" (shaders
/// only), "Select", "Off" and <see cref="GlobalSelect"/> ("GlobalSelect"): the global set plus the game's own extras.
/// In that mode the game's saved selection holds only the extras, so the game keeps following the global set.
/// </summary>
public static class ReShadeModes
{
    public const string GlobalSelect = "GlobalSelect";
    /// <summary>What the drop-downs, notes and RHI.Cli show for <see cref="GlobalSelect"/>.</summary>
    public static readonly string GlobalSelectLabel = N("Global + Select");

    public static bool IsGlobalSelect(string? mode) => string.Equals(mode, GlobalSelect, StringComparison.OrdinalIgnoreCase);

    /// <summary>The (untranslated) label of a saved mode.</summary>
    public static string Label(string mode) => IsGlobalSelect(mode) ? GlobalSelectLabel : mode;

    /// <summary>The mode a drop-down label stands for.</summary>
    public static string FromLabel(string label) => label == GlobalSelectLabel ? GlobalSelect : label;

    /// <summary>The modes whose pick opens the per-game picker.</summary>
    public static bool OpensPicker(string label) => label == "Select" || label == GlobalSelectLabel;

    private static bool Is(string? mode, string value) => string.Equals(mode, value, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The shader packs a game gets (null = none, RHI's shaders are removed). <paramref name="perGame"/> is the game's own
    /// selection, null when it never had one. The custom-shaders sentinel can be in the list together with packs.
    /// </summary>
    public static List<string>? ResolveShaders(string? mode, IReadOnlyList<string>? perGame, bool globalOff, bool useCustom,
        IReadOnlyList<string> globalPacks)
    {
        if (Is(mode, "Off")) return null;
        if (Is(mode, "Custom")) return new() { ShaderPackService.CustomShaderSentinel };
        if (Is(mode, "Select") && perGame != null) return perGame.ToList();

        // A per-game mode is honoured even when the global setting is Off; "Global" inherits the Off
        List<string>? global = globalOff ? null
            : useCustom ? new() { ShaderPackService.CustomShaderSentinel }
            : globalPacks.ToList();
        if (!IsGlobalSelect(mode) || perGame is not { Count: > 0 }) return global;
        return Union(global, perGame);
    }

    /// <summary>The add-ons a game gets, never null. Off = none.</summary>
    public static List<string> ResolveAddons(string? mode, IReadOnlyList<string>? perGame, IReadOnlyList<string>? global)
    {
        if (Is(mode, "Off")) return new();
        if (Is(mode, "Select")) return perGame?.ToList() ?? new();
        if (!IsGlobalSelect(mode) || perGame is not { Count: > 0 }) return global?.ToList() ?? new();
        return Union(GlobalAddonsBeside(perGame, global), perGame);
    }

    /// <summary>The two DLSS 5 tools can't be loaded together; the one picked for the game wins over the global one.</summary>
    private static readonly (string A, string B)[] ExclusiveAddons = { ("DLSS5 Tool", "DLSS Tool (ShortFuse)") };

    /// <summary>The global add-ons that can be used beside the game's own picks.</summary>
    public static List<string> GlobalAddonsBeside(IReadOnlyList<string>? perGame, IReadOnlyList<string>? global)
    {
        if (global == null) return new();
        if (perGame is not { Count: > 0 }) return global.ToList();
        bool Picked(string name) => perGame.Contains(name, StringComparer.OrdinalIgnoreCase);
        return global.Where(g => !ExclusiveAddons.Any(x => (Is(g, x.A) && Picked(x.B) && !Picked(x.A)) || (Is(g, x.B) && Picked(x.A) && !Picked(x.B)))).ToList();
    }

    /// <summary>The picks that aren't in the global set: what <see cref="GlobalSelect"/> saves for the game.</summary>
    public static List<string> Extras(IEnumerable<string> picked, IEnumerable<string> global)
    {
        var set = new HashSet<string>(global, StringComparer.OrdinalIgnoreCase);
        return picked.Where(p => !set.Contains(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// RHI.Cli's shaders value: "global+id1,id2" = Global + Select with those extras, anything else as typed. "global+select"
    /// alone names no packs.
    /// </summary>
    public static bool TrySplitGlobalPlus(string text, out string extras)
    {
        extras = "";
        int plus = text.IndexOf('+');
        if (plus < 0 || !text[..plus].Trim().Equals("global", StringComparison.OrdinalIgnoreCase)) return false;
        extras = text[(plus + 1)..].Trim();
        if (extras.Equals("select", StringComparison.OrdinalIgnoreCase)) extras = "";
        return true;
    }

    /// <summary>RHI.Cli's add-ons mode: global, select, global+select (also "GlobalSelect") or off; null = not a mode.</summary>
    public static string? ParseAddonMode(string? text)
    {
        var norm = new string((text ?? "").Where(char.IsLetter).ToArray()).ToLowerInvariant();
        return norm switch { "global" => "Global", "select" => "Select", "globalselect" => GlobalSelect, "off" => "Off", _ => null };
    }

    public static List<string> Union(IEnumerable<string>? first, IEnumerable<string>? second)
        => (first ?? Array.Empty<string>()).Concat(second ?? Array.Empty<string>()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}
