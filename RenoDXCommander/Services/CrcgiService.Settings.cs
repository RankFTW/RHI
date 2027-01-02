// CrcgiService.Settings.cs -- CRCGI's settings for the ⚙: the effect's values and compile-time switches in the game's
// ReShade preset (the installed effect's section, CrcgiPreset; v5 uses [CRCGI_Compute.fx] / [CRCGI_Pixel.fx]). ReShade reads the preset at
// game start (or on reload); saving in the overlay while the game runs writes over these values. The compute add-on's
// own settings (UI exclusion, optimisation) live in ReShade.ini and its overlay tab. The repo's per-game presets folder
// and the Injector's crcgi_injector.ini (Level) went away in v3, so RHI no longer offers them.

namespace RenoDXCommander.Services;

public partial class CrcgiService
{
    // ── The effect's section in the game's preset ─────────────────────────────

    internal const string V5ComputeEffect = "CRCGI_Compute.fx";
    internal const string V5PixelEffect = "CRCGI_Pixel.fx";

    internal static bool IsV5Effect(string? effect) =>
        string.Equals(effect, V5ComputeEffect, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(effect, V5PixelEffect, StringComparison.OrdinalIgnoreCase);

    /// <summary>Use the installed effect, even when a newer release has already been staged.</summary>
    public static string? EffectSection(string installPath)
    {
        if (MarkerValue(installPath, "effect") is { } effect) return effect;
        // A manual v5 install has no RHI marker. The two builds use separate preset sections.
        var dir = AddonDir(installPath);
        bool HasAddon(string stem) => File.Exists(Path.Combine(dir, stem + ".addon64"))
            || File.Exists(Path.Combine(dir, stem + ".addon32"));
        if (HasAddon("CRCGI_Addon")) return V5ComputeEffect;
        if (HasAddon("CRCGI_Pixel_Addon")) return V5PixelEffect;
        if (HasAddon("CRCGI_v4_0_Compute")) return "CRCGI_v4_0.fx";
        if (HasAddon("CRCGI_v4_0_Pixel")) return "CRCGI_v4_0_PixelShader.fx";
        if (HasAddon("CRCGI_v3_Compute")) return "CRCGI_v3.fx";
        if (HasAddon("crcgi_injector")) return "CRCGI_v2.fx";
        return StagedEffect;
    }

    // CLI edits require a real install. Neither a staged download nor a stale marker is enough.
    internal static string? InstalledV5Section(string installPath)
    {
        if (!IsInstalledIn(installPath)) return null;
        var section = EffectSection(installPath);
        if (section == null || !IsV5Effect(section)) return null;
        var shaders = Path.Combine(installPath, ShaderPackService.GameReShadeShaders, "Shaders");
        return File.Exists(Path.Combine(shaders, section)) ||
               File.Exists(Path.Combine(shaders, "Effects", section)) ? section : null;
    }

    public static string PresetFile(string installPath) => UpliftService.PresetPath(installPath);

    public static string? ReadPreset(string installPath)
    {
        try { var p = PresetFile(installPath); return File.Exists(p) ? File.ReadAllText(p) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[CrcgiService.ReadPreset] {ex.Message}");
            return null;
        }
    }

    /// <summary>Applies an edit to the game's preset text and saves it. False when the file can't be written.</summary>
    public bool EditPreset(string installPath, Func<string?, string> edit, string what)
    {
        var path = PresetFile(installPath);
        try
        {
            var text = File.Exists(path) ? File.ReadAllText(path) : null;
            var updated = edit(text);
            if (updated == text) return true;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, updated);
            _crashReporter.Log($"[CrcgiService.EditPreset] {what} in '{path}'");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _crashReporter.Log($"[CrcgiService.EditPreset] {what} not written to '{path}' — {ex.Message}");
            return false;
        }
    }
}
