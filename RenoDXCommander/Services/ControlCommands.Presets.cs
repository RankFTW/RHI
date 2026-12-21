// ControlCommands.Presets.cs -- parsing and rules for the control pipe's preset commands: Tune presets, display mode
// values, hotkeys and Multi Frame Generation. No UI here, so it is unit-tested.

using System.Globalization;
using System.Text.Json.Nodes;
using RenoDXCommander.Models;

namespace RenoDXCommander.Services;

public static partial class ControlCommands
{
    /// <summary>Reads <c>Name=Value</c> lines (one per line). False with the reason when one can't be read.</summary>
    public static bool TryParseValues(string? raw, out List<IniAssignment> values, out string? error)
    {
        values = new List<IniAssignment>();
        error = null;
        foreach (var line in (raw ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int eq = line.IndexOf('=');
            if (eq <= 0 || line[..eq].Trim().Length == 0)
            {
                error = $"'{line}' isn't Name=Value.";
                return false;
            }
            values.Add(new IniAssignment(line[..eq].Trim(), line[(eq + 1)..].Trim()));
        }
        return true;
    }

    /// <summary>On / off words as a bool, or null when it's neither.</summary>
    public static bool? ParseOnOff(string? raw) => ControlTargets.Normalize(raw ?? "") switch
    {
        "on" or "yes" or "true" or "1" or "install" => true,
        "off" or "no" or "false" or "0" or "leave" or "none" => false,
        _ => null,
    };

    /// <summary>The setting a request names by its key ("DlssSrPreset") or English label ("Super Resolution preset").</summary>
    public static DisplayModeItem? FindItem(IReadOnlyList<DisplayModeItem> items, string? name)
    {
        if (MatchName(items.Select(i => i.Key), name) is { } key) return items.First(i => i.Key == key);
        var norm = ControlTargets.Normalize(name ?? "");
        var byLabel = norm.Length == 0 ? new() : items.Where(i => ControlTargets.Normalize(i.Label) == norm).ToList();
        return byLabel.Count == 1 ? byLabel[0] : null;
    }

    /// <summary>The stored value a request means: one of the values, its label ("Quality"), or a preset's letter ("K").</summary>
    public static string? ResolveChoice(IReadOnlyList<(string Label, string Value)> choices, string? raw)
    {
        var text = raw?.Trim() ?? "";
        if (text.Length == 0) return null;
        foreach (var c in choices) if (c.Label.Equals(text, StringComparison.OrdinalIgnoreCase)) return c.Value;
        foreach (var c in choices) if (c.Value.Equals(text, StringComparison.OrdinalIgnoreCase)) return c.Value;
        var norm = ControlTargets.Normalize(text);
        if (norm.Length == 0) return null;
        var hits = choices.Where(c => ControlTargets.Normalize(c.Label) is var l && (l == norm || l == "preset" + norm))
            .Select(c => c.Value).Distinct().ToList();
        return hits.Count == 1 ? hits[0] : null;
    }

    /// <summary>"90" or "90 FPS" as the stored number; null when it isn't one "Custom..." takes.</summary>
    public static string? ParseCustomFps(string? raw)
    {
        var text = raw?.Trim() ?? "";
        if (text.EndsWith("fps", StringComparison.OrdinalIgnoreCase)) text = text[..^3].TrimEnd();
        return uint.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var fps)
               && fps is >= DlssPresetService.MinCustomFps and <= DlssPresetService.MaxCustomFps
            ? fps.ToString(CultureInfo.InvariantCulture) : null;
    }

    /// <summary>The names a Choice item accepts, with the custom range when it takes one.</summary>
    public static IEnumerable<string> ChoiceNames(DisplayModeItem item)
    {
        var names = (item.Choices?.Invoke() ?? Array.Empty<(string, string)>()).Select(c => c.Item1);
        return item.CustomFps ? names.Append($"{DlssPresetService.MinCustomFps}-{DlssPresetService.MaxCustomFps}") : names;
    }

    /// <summary>A typed value in the form the setting stores, or the reason it can't be used.</summary>
    public static (string? Value, string? Error) ParseItemValue(DisplayModeItem item, string raw)
    {
        switch (item.Kind)
        {
            case DisplayModeValueKind.Choice:
                var choices = item.Choices?.Invoke() ?? Array.Empty<(string, string)>();
                if (ResolveChoice(choices, raw) is { } v) return (v, null);
                if (item.CustomFps && ParseCustomFps(raw) is { } custom) return (custom, null);
                return (null, $"'{raw}' isn't a value of {item.Key}. Use one of: {string.Join(", ", ChoiceNames(item))}.");
            case DisplayModeValueKind.Number or DisplayModeValueKind.Decimal:
                return item.Normalize(raw) is { } n ? (n, null)
                    : (null, FormattableString.Invariant($"'{raw}' isn't a value of {item.Key}. Use {(item.AllowZero ? "0 or " : "")}{item.Min}-{item.Max}."));
            case DisplayModeValueKind.ReShadeKey or DisplayModeValueKind.ReLimiterKey:
                // ReShade's screenshot key is the one key that can be cleared
                if (item.Key == DisplayModeItemKeys.RsScreenshotKey && raw.Trim().Equals("none", StringComparison.OrdinalIgnoreCase)) return ("0,0,0,0", null);
                if (ParseHotkey(raw) is not { } k) return (null, $"'{raw}' isn't a key {item.Key} can use. Example: Ctrl+Shift+F12.");
                return (item.Kind == DisplayModeValueKind.ReLimiterKey
                    ? HotkeyManager.BuildUlHotkeyString(k.Vk, k.Shift, k.Ctrl, k.Alt)
                    : HotkeyManager.BuildHotkeyString(k.Vk, k.Shift, k.Ctrl, k.Alt), null);
            default:
                return raw.Trim().Length == 0 && item.Key != DisplayModeItemKeys.LaunchArgs
                    ? (null, $"{item.Key} needs a value.") : (raw.Trim(), null);
        }
    }

    /// <summary>Reads "Ctrl+Shift+F12" (ReLimiter's key names, or 0x.. for any other key). Null when it isn't a key.</summary>
    public static (int Vk, bool Shift, bool Ctrl, bool Alt)? ParseHotkey(string? raw)
    {
        bool shift = false, ctrl = false, alt = false;
        int vk = 0;
        foreach (var part in (raw ?? "").Split('+', StringSplitOptions.TrimEntries))
        {
            switch (part.ToLowerInvariant())
            {
                case "": return null;
                case "ctrl" or "control": ctrl = true; continue;
                case "shift": shift = true; continue;
                case "alt": alt = true; continue;
            }
            if (vk != 0) return null; // two keys
            if (part.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(part[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex) && hex is > 0 and < 255) vk = hex;
            else
                for (int i = 1; i < 255 && vk == 0; i++)
                    if (HotkeyManager.UlKeyName(i).Equals(part, StringComparison.OrdinalIgnoreCase)) vk = i;
            if (vk is 0 or 0x10 or 0x11 or 0x12) return null; // unknown, or a modifier by its code
        }
        return vk == 0 ? null : (vk, shift, ctrl, alt);
    }

    /// <summary>Choices as [{ "label", "value" }], for the read replies.</summary>
    public static JsonArray ChoicesJson(DisplayModeItem item)
        => new((item.Choices?.Invoke() ?? Array.Empty<(string, string)>())
            .Select(c => (JsonNode)new JsonObject { ["label"] = c.Item1, ["value"] = c.Item2 }).ToArray());

    // ── Multi Frame Generation ───────────────────────────────────────────────

    public const uint MfgDefault = 0, MfgFixed = 2, MfgDynamic = 4, MfgMaxRefresh = 0x01000000;

    /// <summary>The MFG settings a request asks for; null = not asked for. 0 = app-controlled / follow global.</summary>
    public sealed record MfgChange(uint? Mode, uint? Count, uint? Max, uint? Target)
    {
        public bool Any => Mode != null || Count != null || Max != null || Target != null;
    }

    /// <summary>
    /// Checks the MFG options as the game page's dialog does: a frame count needs Fixed, the maximum and target need
    /// Dynamic. <paramref name="currentMode"/> counts when no mode is asked for.
    /// </summary>
    public static (MfgChange? Change, string? Error) ParseMfg(IReadOnlyDictionary<string, string>? options, uint? mode, uint currentMode)
    {
        uint? count = null, max = null, target = null;
        if (OptValue(options, "fg-count") is { } c && (count = Multiplier(c, "appcontrolled", 1)) == null)
            return (null, $"Unknown --fg-count '{c}'. Use 2x, 3x, 4x, 5x, 6x or 'app'.");
        if (OptValue(options, "fg-max") is { } m && (max = Multiplier(m, "followglobal", 2)) == null)
            return (null, $"Unknown --fg-max '{m}'. Use 3x, 4x, 5x, 6x or 'global'.");
        if (OptValue(options, "fg-target") is { } t)
        {
            var norm = ControlTargets.Normalize(t);
            if (norm is "global" or "off" or "0" or "default" or "followglobal") target = 0;
            else if (norm is "max" or "maxrefresh" or "maxrefreshrate") target = MfgMaxRefresh;
            else if (uint.TryParse(norm.EndsWith("fps", StringComparison.Ordinal) ? norm[..^3] : norm, out var fps) && fps is >= 20 and <= 1000) target = fps;
            else return (null, $"Unknown --fg-target '{t}'. Use 'max' (the display's refresh rate), 'global', or 20-1000.");
        }
        var effective = mode ?? currentMode;
        if (count != null && effective != MfgFixed) return (null, "--fg-count needs FG Mode Fixed. Add --fg-mode Fixed.");
        if ((max != null || target != null) && effective != MfgDynamic)
            return (null, "--fg-max and --fg-target need FG Mode Dynamic. Add --fg-mode Dynamic.");
        return (new MfgChange(mode, count, max, target), null);

        // "3x" / "3" = 3 frames per rendered frame, stored as 2
        static uint? Multiplier(string raw, string zeroWord, uint lowest)
        {
            var norm = ControlTargets.Normalize(raw);
            if (norm is "0" or "default" or "global" or "app" or "auto" || norm == zeroWord) return 0;
            return uint.TryParse(norm.TrimEnd('x'), out var n) && n is >= 2 and <= 6 && n - 1 >= lowest ? n - 1 : null;
        }
    }

    public static string MfgMultiplierName(uint value, string zero) => value == 0 ? zero : $"{value + 1}x";

    public static string MfgTargetName(uint value) => value switch
    {
        0 => "Follow global",
        MfgMaxRefresh => "Max refresh rate",
        _ => value.ToString(CultureInfo.InvariantCulture),
    };

    // ── Tune presets ─────────────────────────────────────────────────────────

    /// <summary>The lists a Tune preset's values are checked against (RHI's own, passed in so this stays testable).</summary>
    public sealed class TuneLists
    {
        /// <summary>DLL field → versions RHI offers.</summary>
        public IReadOnlyDictionary<string, IReadOnlyList<string>> DllVersions { get; init; } = new Dictionary<string, IReadOnlyList<string>>();
        public IReadOnlyList<string> NrDllVersions { get; init; } = Array.Empty<string>();
        public IReadOnlyList<string> NrMethods { get; init; } = Array.Empty<string>();
        public Func<string, IReadOnlyList<string>> NrAddonVersions { get; init; } = _ => Array.Empty<string>();
        public IReadOnlyList<string> OsDllNames { get; init; } = Array.Empty<string>();
        public Func<string, IReadOnlyList<string>> ExtraOptions { get; init; } = _ => Array.Empty<string>();
    }

    /// <summary>A preset's own settings, besides the Extras and the NVIDIA items.</summary>
    public static readonly IReadOnlyList<string> TuneFields = new[]
    {
        nameof(TunePreset.ReShade), nameof(TunePreset.HdrMod), nameof(TunePreset.FrameLimiter), nameof(TunePreset.DofFix),
        nameof(TunePreset.OptiScaler), nameof(TunePreset.OsDllName), nameof(TunePreset.NrMethod), nameof(TunePreset.NrAddonVersion),
        nameof(TunePreset.NrDllVersion), nameof(TunePreset.DlssSr), nameof(TunePreset.DlssRr), nameof(TunePreset.DlssFg), nameof(TunePreset.Streamline),
    };

    private static bool IsLeave(string value) => ControlTargets.Normalize(value) is "" or "leave" or "none" or "off";

    /// <summary>Changes one setting of <paramref name="p"/> the way the preset editor does. Null = done, else why not.</summary>
    public static string? ApplyTuneValue(TunePreset p, string name, string value, TuneLists lists)
    {
        value = value.Trim();
        if (MatchName(TuneFields, name) is { } field) return ApplyTuneField(p, field, value, lists);

        if (ControlTargets.Find(name) is { Kind: ControlTargets.Kind.Extra } extra)
        {
            if (ParseOnOff(value) == false || value.Length == 0) { p.Extras.Remove(extra.AppId); return null; }
            if (ParseOnOff(value) == true || IsDefaultWord(value)) { p.Extras[extra.AppId] = ""; return null; }
            var options = lists.ExtraOptions(extra.AppId);
            if (MatchName(options, value) is not { } option)
                return $"'{value}' isn't an option of {extra.Name}. Use on, leave{(options.Count > 0 ? ", " + string.Join(", ", options) : "")}.";
            p.Extras[extra.AppId] = option;
            return null;
        }

        if (FindItem(TuneItems.All, name) is { } item)
        {
            if (value.Length == 0 || value.Equals("leave", StringComparison.OrdinalIgnoreCase)) { p.Nvidia.Remove(item.Key); return null; }
            var (stored, error) = ParseItemValue(item, value);
            if (error != null) return error;
            p.Nvidia[item.Key] = stored!;
            return null;
        }
        return $"A Tune preset has no setting called '{name}'.";
    }

    private static string? ApplyTuneField(TunePreset p, string field, string value, TuneLists lists)
    {
        string? Bad(params string[] valid) => $"'{value}' isn't a value of {field}. Use one of: {string.Join(", ", valid)}.";
        var norm = ControlTargets.Normalize(value);
        switch (field)
        {
            case nameof(TunePreset.ReShade) or nameof(TunePreset.DofFix) or nameof(TunePreset.OptiScaler):
                if (ParseOnOff(value) is not { } on) return Bad("on", "leave");
                if (field == nameof(TunePreset.ReShade)) p.ReShade = on;
                else if (field == nameof(TunePreset.DofFix)) p.DofFix = on;
                else p.OptiScaler = on;
                return null;

            case nameof(TunePreset.HdrMod):
                if (IsLeave(value)) p.HdrMod = TuneHdrMod.None;
                else if (MatchName([TuneHdrMod.RenoDx, TuneHdrMod.Luma, TuneHdrMod.RenoDxElseLuma], value) is { } mod) p.HdrMod = mod;
                else return Bad("leave", "renodx", "luma", "renodx-else-luma");
                return null;

            case nameof(TunePreset.FrameLimiter):
                if (IsLeave(value)) p.FrameLimiter = TuneLimiter.None;
                else if (MatchName([TuneLimiter.ReLimiter, TuneLimiter.DisplayCommander], value) is { } limiter) p.FrameLimiter = limiter;
                else return Bad("leave", "relimiter", "display-commander");
                return null;

            case nameof(TunePreset.OsDllName):
                if (value.Length == 0 || IsDefaultWord(value)) p.OsDllName = "";
                else if (MatchName(lists.OsDllNames, value) is { } dll) p.OsDllName = dll;
                else return Bad(lists.OsDllNames.Prepend("default").ToArray());
                return null;

            case nameof(TunePreset.NrMethod):
            {
                string method;
                if (IsLeave(value)) method = TuneNr.None;
                else if (norm == "auto") method = TuneNr.Auto;
                else if (FindNrMethod(value, lists.NrMethods) is { } found) method = found;
                else return Bad(lists.NrMethods.Select(NrMethodName).Prepend("auto").Prepend("leave").ToArray());
                if (method != p.NrMethod) p.NrAddonVersion = ""; // versions belong to one method
                p.NrMethod = method;
                return null;
            }

            case nameof(TunePreset.NrAddonVersion):
            {
                if (value.Length == 0 || norm is "latest" or "default") { p.NrAddonVersion = ""; return null; }
                if (p.NrMethod is null or "" or TuneNr.Auto) return "NrAddonVersion needs a fixed NrMethod (not auto).";
                var versions = lists.NrAddonVersions(p.NrMethod);
                if (versions.FirstOrDefault(v => v.Equals(value, StringComparison.OrdinalIgnoreCase)) is not { } version)
                    return Bad(versions.Prepend("latest").ToArray());
                p.NrAddonVersion = version;
                return null;
            }

            case nameof(TunePreset.NrDllVersion):
                if (value.Length == 0 || norm is "latest" or "default") p.NrDllVersion = "";
                else if (lists.NrDllVersions.FirstOrDefault(v => v.Equals(value, StringComparison.OrdinalIgnoreCase)) is { } nr) p.NrDllVersion = nr;
                else return Bad(lists.NrDllVersions.Prepend("latest").ToArray());
                return null;

            default: // the DLSS / Streamline files
            {
                bool streamline = field == nameof(TunePreset.Streamline);
                var versions = lists.DllVersions.TryGetValue(field, out var list) ? list : Array.Empty<string>();
                string stored;
                if (IsLeave(value)) stored = TuneDll.Leave;
                else if (norm is "newest" or "latest") stored = TuneDll.Newest;
                else if (norm == "custom") stored = TuneDll.Custom;
                else if (norm == "nvidiaoverride" && !streamline) stored = TuneDll.DriverOverride;
                else if (versions.FirstOrDefault(v => v.Equals(value, StringComparison.OrdinalIgnoreCase)) is { } version) stored = version;
                else return Bad(new[] { "leave", "newest", "custom" }.Concat(streamline ? [] : ["nvidia-override"]).Concat(versions).ToArray());
                if (field == nameof(TunePreset.DlssSr)) p.DlssSr = stored;
                else if (field == nameof(TunePreset.DlssRr)) p.DlssRr = stored;
                else if (field == nameof(TunePreset.DlssFg)) p.DlssFg = stored;
                else p.Streamline = stored;
                return null;
            }
        }
    }

    /// <summary>A preset's settings under the names <see cref="ApplyTuneValue"/> takes; only what it changes.</summary>
    public static JsonObject TunePresetJson(TunePreset p, int tunedGames)
    {
        var settings = new JsonObject();
        void Add(string name, string? value) { if (!string.IsNullOrEmpty(value)) settings[name] = value; }
        if (p.ReShade) Add(nameof(p.ReShade), "on");
        Add(nameof(p.HdrMod), p.HdrMod);
        Add(nameof(p.FrameLimiter), p.FrameLimiter);
        if (p.DofFix) Add(nameof(p.DofFix), "on");
        if (p.OptiScaler) Add(nameof(p.OptiScaler), "on");
        Add(nameof(p.OsDllName), p.OsDllName);
        Add(nameof(p.NrMethod), p.NrMethod is null or "" or TuneNr.Auto ? p.NrMethod : NrMethodName(p.NrMethod));
        Add(nameof(p.NrAddonVersion), p.NrAddonVersion);
        Add(nameof(p.NrDllVersion), p.NrDllVersion);
        Add(nameof(p.DlssSr), p.DlssSr);
        Add(nameof(p.DlssRr), p.DlssRr);
        Add(nameof(p.DlssFg), p.DlssFg);
        Add(nameof(p.Streamline), p.Streamline);
        foreach (var (id, option) in p.Extras) settings[ControlTargets.NameOf(id)] = string.IsNullOrEmpty(option) ? "on" : option;
        foreach (var (key, value) in p.Nvidia) settings[key] = TuneItems.Get(key)?.Format(value) ?? value;
        return new JsonObject
        {
            ["id"] = p.Id,
            ["name"] = p.Name,
            ["builtIn"] = TunePresetStore.IsBuiltIn(p.Id),
            ["hidden"] = p.Hidden,
            ["tunedGames"] = tunedGames,
            ["settings"] = settings,
        };
    }

    // ── Display layouts and monitors ─────────────────────────────────────────

    /// <summary>
    /// The stored value of a layout a request names: off, extend, duplicate, "only &lt;monitor&gt;", "main &lt;monitor&gt;", a saved layout's name,
    /// or the stored value itself. Null when nothing (or more than one monitor) matches.
    /// </summary>
    public static string? ResolveLayout(string? raw, IReadOnlyList<DisplayLayoutMonitor> monitors, IReadOnlyList<SavedDisplayLayout> saved)
    {
        var text = raw?.Trim() ?? "";
        if (text.Length == 0) return null;
        // A saved layout can have any name: an exact one wins
        if (saved.FirstOrDefault(s => s.Name.Equals(text, StringComparison.OrdinalIgnoreCase)) is { } named) return DisplayLayoutService.SavedPrefix + named.Id;
        switch (ControlTargets.Normalize(text))
        {
            case "off" or "dontchange" or "none": return DisplayLayoutService.Off;
            case "extend" or "extendalldisplays": return DisplayLayoutService.Extend;
            case "clone" or "duplicate" or "mirror" or "duplicatealldisplays": return DisplayLayoutService.Clone;
        }
        if (text.StartsWith(DisplayLayoutService.SavedPrefix, StringComparison.OrdinalIgnoreCase) || text.StartsWith("saved:", StringComparison.OrdinalIgnoreCase))
        {
            var id = text[6..].Trim();
            return saved.FirstOrDefault(s => s.Id.Equals(id, StringComparison.OrdinalIgnoreCase) || s.Name.Equals(id, StringComparison.OrdinalIgnoreCase)) is { } hit
                ? DisplayLayoutService.SavedPrefix + hit.Id : null;
        }
        if (text.Length > 5 && text.StartsWith("only", StringComparison.OrdinalIgnoreCase) && text[4] is ' ' or ':' or '|')
        {
            var name = text[5..].Trim();
            var matches = monitors.Where(m => m.DevicePath.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
            if (matches.Count == 0) matches = monitors.Where(m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
            return matches.Count == 1 ? DisplayLayoutService.OnlyPrefix + matches[0].DevicePath : null;
        }
        // "main <monitor>" / "primary <monitor>": every display on, that one the main display
        foreach (var word in new[] { "main", "primary" })
        {
            if (text.Length <= word.Length + 1 || !text.StartsWith(word, StringComparison.OrdinalIgnoreCase) || text[word.Length] is not (' ' or ':' or '|')) continue;
            var name = text[(word.Length + 1)..].Trim();
            if (name.StartsWith("display ", StringComparison.OrdinalIgnoreCase)) name = name[8..].Trim(); // "main display LG TV"
            var matches = monitors.Where(m => m.DevicePath.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
            if (matches.Count == 0) matches = monitors.Where(m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
            return matches.Count == 1 ? DisplayLayoutService.PrimaryPrefix + matches[0].DevicePath : null;
        }
        return null;
    }

    /// <summary>The monitor a request names: its name, or its Windows display ("DISPLAY1") when two share a name.</summary>
    public static HdrToggleService.MonitorTarget? FindMonitor(IReadOnlyList<HdrToggleService.MonitorTarget> monitors, string? raw)
    {
        var text = raw?.Trim() ?? "";
        if (text.Length == 0) return null;
        var byDisplay = monitors.Where(m => DisplayName(m).Equals(text, StringComparison.OrdinalIgnoreCase) || m.GdiName.Equals(text, StringComparison.OrdinalIgnoreCase)).ToList();
        if (byDisplay.Count == 1) return byDisplay[0];
        var byName = monitors.Where(m => m.Name.Equals(text, StringComparison.OrdinalIgnoreCase)).ToList();
        return byName.Count == 1 ? byName[0] : null;
    }

    /// <summary>"DISPLAY1" for a monitor's \\.\DISPLAY1.</summary>
    public static string DisplayName(HdrToggleService.MonitorTarget m) => m.GdiName.TrimStart('\\', '.');

    /// <summary>The colour profile a request names, with or without its .icm / .icc extension.</summary>
    public static string? FindColorProfile(IReadOnlyList<string> profiles, string? raw)
    {
        var text = raw?.Trim() ?? "";
        if (text.Length == 0) return null;
        if (profiles.FirstOrDefault(p => p.Equals(text, StringComparison.OrdinalIgnoreCase)) is { } exact) return exact;
        var hits = profiles.Where(p => Path.GetFileNameWithoutExtension(p).Equals(text, StringComparison.OrdinalIgnoreCase)).ToList();
        return hits.Count == 1 ? hits[0] : null;
    }
}
