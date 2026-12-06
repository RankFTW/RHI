// AuxInstallService.IniOverrides.cs — manifest "reshadeIniOverrides": per-game reshade.ini keys in any
// section (e.g. Arknights: Endfield needs [INSTALL] PreventUnloading=1). Applied after every template write
// (MergeRsIni / MergeRsVulkanIni / CopyRsIni), so install, update, Update All and the Deploy reshade.ini
// buttons all keep them. Those writers aren't called for games whose reshade.ini is locked, so locked games
// are left alone. Line edits only: every other line, comment and duplicate key stays as it was.
namespace RenoDXCommander.Services;

public partial class AuxInstallService
{
    /// <summary>
    /// The manifest's reshade.ini overrides for the game installed in a folder (section → key → value), or null.
    /// Set at startup by MainViewModel (folder → card → manifest).
    /// </summary>
    public static Func<string, Dictionary<string, Dictionary<string, string>>?>? ReShadeIniOverridesResolver { get; set; }

    /// <summary>After a template write: writes the manifest's keys for this game into reshade.ini and ReShadeN.ini.</summary>
    internal static void ApplyReShadeIniOverridesToGame(string gameDir)
    {
        Dictionary<string, Dictionary<string, string>>? overrides;
        try { overrides = ReShadeIniOverridesResolver?.Invoke(gameDir); }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            CrashReporter.Log($"[AuxInstallService.ApplyReShadeIniOverridesToGame] Lookup failed for '{gameDir}' — {ex.Message}");
            return;
        }
        if (overrides == null || overrides.Count == 0) return;

        foreach (var ini in ReShadeConfigFiles(gameDir))
        {
            try
            {
                var text = File.ReadAllText(ini);
                var updated = SetIniValuesInText(text, overrides);
                if (updated == text) continue;
                File.WriteAllText(ini, updated);
                CrashReporter.Log($"[AuxInstallService.ApplyReShadeIniOverridesToGame] Manifest keys written to '{ini}'");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                CrashReporter.Log($"[AuxInstallService.ApplyReShadeIniOverridesToGame] Failed for '{ini}' — {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Pure: sets each key in its section. An existing key's value is replaced in place (first match, section and key
    /// compared ignoring case); a missing key goes after the section's last line; a missing section is added at the end.
    /// Section or key names with line breaks, '[' / ']' or '=' are skipped. Keeps the text's own line endings.
    /// Returns the same instance when nothing changed.
    /// </summary>
    public static string SetIniValuesInText(string text, Dictionary<string, Dictionary<string, string>> overrides)
    {
        var nl = text.Contains("\r\n") ? "\r\n" : "\n";
        var lines = text.Replace("\r\n", "\n").Split('\n').ToList();
        // A file ending in a newline splits into a trailing empty item: keep it out of the edits
        bool endsWithNewline = lines.Count > 0 && lines[^1].Length == 0;
        if (endsWithNewline) lines.RemoveAt(lines.Count - 1);
        bool changed = false;

        foreach (var (rawSection, keys) in overrides)
        {
            var section = rawSection?.Trim() ?? "";
            if (!IsValidIniName(section, isSection: true) || keys == null) continue;

            foreach (var (rawKey, rawValue) in keys)
            {
                var key = rawKey?.Trim() ?? "";
                if (!IsValidIniName(key, isSection: false)) continue;
                var value = (rawValue ?? "").Replace("\r", "").Replace("\n", "").Trim();
                var wanted = $"{key}={value}";

                // Find the section (first one with this name)
                int start = lines.FindIndex(l => IsSectionHeader(l, section));
                if (start < 0)
                {
                    if (lines.Count > 0 && lines[^1].Trim().Length > 0) lines.Add("");
                    lines.Add($"[{section}]");
                    lines.Add(wanted);
                    changed = true;
                    continue;
                }
                int end = lines.FindIndex(start + 1, l => l.TrimStart().StartsWith('['));
                if (end < 0) end = lines.Count;

                int keyLine = -1;
                for (int i = start + 1; i < end; i++)
                {
                    var t = lines[i].TrimStart();
                    if (t.StartsWith(';') || t.StartsWith('#')) continue;
                    int eq = t.IndexOf('=');
                    if (eq > 0 && t[..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) { keyLine = i; break; }
                }
                if (keyLine >= 0)
                {
                    var t = lines[keyLine].TrimStart();
                    var currentValue = t[(t.IndexOf('=') + 1)..].Trim();
                    if (currentValue == value) continue;
                    var existingKey = t[..t.IndexOf('=')].Trim();
                    lines[keyLine] = $"{existingKey}={value}";
                    changed = true;
                    continue;
                }

                // Insert after the section's last non-blank line
                int insertAt = end;
                while (insertAt - 1 > start && lines[insertAt - 1].Trim().Length == 0) insertAt--;
                lines.Insert(insertAt, wanted);
                changed = true;
            }
        }

        if (!changed) return text;
        return string.Join(nl, lines) + (endsWithNewline ? nl : "");
    }

    private static bool IsSectionHeader(string line, string section)
    {
        var t = line.Trim();
        return t.Length > 2 && t[0] == '[' && t[^1] == ']'
               && t[1..^1].Trim().Equals(section, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsValidIniName(string name, bool isSection) =>
        name.Length > 0
        && name.IndexOfAny(['\r', '\n', '[', ']']) < 0
        && (isSection || (name.IndexOf('=') < 0 && !name.StartsWith(';') && !name.StartsWith('#')));
}
