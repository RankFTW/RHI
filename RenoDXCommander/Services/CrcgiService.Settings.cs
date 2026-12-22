// CrcgiService.Settings.cs -- CRCGI's settings for the ⚙: the effect's values and compile-time switches in the game's
// ReShade preset (the installed effect's section, CrcgiPreset; from v4 each build has its own: [CRCGI_v4_0.fx] / [CRCGI_v4_0_PixelShader.fx]). ReShade reads the preset at
// game start (or on reload); saving in the overlay while the game runs writes over these values. The compute add-on's
// own settings (UI exclusion, optimisation) live in ReShade.ini and its overlay tab. The repo's per-game presets folder
// and the Injector's crcgi_injector.ini (Level) went away in v3, so RHI no longer offers them.

namespace RenoDXCommander.Services;

public partial class CrcgiService
{
    // ── The effect's section in the game's preset ─────────────────────────────

    /// <summary>The effect section RHI edits: the installed effect ("CRCGI_v3.fx"), else the staged one.</summary>
    public static string? EffectSection(string installPath) => MarkerValue(installPath, "effect") ?? StagedEffect;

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
