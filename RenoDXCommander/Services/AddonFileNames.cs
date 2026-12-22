// AddonFileNames.cs -- treats duplicate-download copies of a ReShade addon as the same addon.
// Browsers and Explorer save a second download as "renodx-ue-extended (1).addon64" or
// "renodx-ue-extended - Copy.addon64". RHI compared names exactly, so such a file wasn't recognised
// (the card showed "Download from Discord") and an update left both copies, which ReShade then loads twice.
using System.Text.RegularExpressions;

namespace RenoDXCommander.Services;

internal static class AddonFileNames
{
    // "<name> (1).addon64", "<name>(2).addon32", "<name> - Copy.addon64", "<name> - Copy (2).addon64"
    private static readonly Regex Duplicate = new(
        @"^(?<name>.+?)(?:\s*\(\d{1,3}\)|\s+-\s+Copy(?:\s*\(\d{1,3}\))?)(?<ext>\.addon(?:64|32))$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The addon's real name without a duplicate-download suffix ("renodx-x (1).addon64" → "renodx-x.addon64").</summary>
    internal static string Canonical(string fileName)
    {
        if (string.IsNullOrEmpty(fileName)) return fileName;
        var m = Duplicate.Match(fileName);
        return m.Success ? m.Groups["name"].Value + m.Groups["ext"].Value : fileName;
    }

    /// <summary>True when both names are the same addon (ignoring case and duplicate-download suffixes).</summary>
    internal static bool SameAddon(string a, string b) =>
        Canonical(a).Equals(Canonical(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>True for a game's RenoDX mod (renodx-*), false for the global helper add-ons that share the prefix.</summary>
    internal static bool IsGameMod(string fileName) =>
        fileName.StartsWith("renodx", StringComparison.OrdinalIgnoreCase)
        && !IsHelper(fileName);

    /// <summary>True for a global helper add-on (MFG Unlock, DLSS 5, DevKit, DOF Fix…): never a game's HDR mod.</summary>
    internal static bool IsHelper(string fileName)
    {
        var name = Canonical(fileName);
        return HelperPrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase));
    }

    private static readonly string[] HelperPrefixes =
    {
        "renodx-devkit", "renodx-dlssfix", "renodx-upgrade", "renodx-dlss5", "renodx-mfgunlock", "renodx-dlss.", "renodx-universal_ue",
    };

    /// <summary>
    /// Deletes the named add-ons from every folder in <paramref name="dirs"/>. Checks first that each file can be
    /// opened for writing, so nothing is deleted when one is in use. Returns the error, or null when none is left.
    /// </summary>
    internal static Exception? DeleteAll(IEnumerable<string> dirs, params string?[] names)
    {
        var files = dirs.SelectMany(dir => names.Where(n => !string.IsNullOrEmpty(n)).Select(n => Path.Combine(dir, n!)))
            .Distinct(StringComparer.OrdinalIgnoreCase).Where(File.Exists).ToList();
        try
        {
            foreach (var file in files)
                using (File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
            foreach (var file in files)
            {
                File.Delete(file);
                CrashReporter.Log($"[AddonFileNames.DeleteAll] Deleted '{file}'");
            }
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[AddonFileNames.DeleteAll] {ex.Message}");
            return ex;
        }
    }

    /// <summary>Added to a replaced add-on's name so ReShade no longer loads it (it loads *.addon / .addon64 / .addon32).</summary>
    internal const string KeptSuffix = ".rhi-backup";

    /// <summary>
    /// Renames every copy of <paramref name="addon"/> in <paramref name="dirs"/> so ReShade doesn't load it, never over
    /// an earlier backup. Checks first that none is in use. Returns the error, or null; <paramref name="keptAs"/> is
    /// the new name (null when there was no such file).
    /// </summary>
    internal static Exception? MoveAside(IEnumerable<string> dirs, string addon, out string? keptAs)
    {
        keptAs = null;
        try
        {
            var files = dirs.Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists)
                .SelectMany(dir => Directory.GetFiles(dir, "*" + Path.GetExtension(addon)))
                .Where(f => SameAddon(Path.GetFileName(f), addon))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList(); // "G:\\Game" and "G:\\Game\\" list the same file
            foreach (var file in files)
                using (File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
            foreach (var file in files)
            {
                var target = file + KeptSuffix;
                for (int i = 2; File.Exists(target); i++) target = file + KeptSuffix + i;
                File.Move(file, target);
                keptAs ??= Path.GetFileName(target);
                CrashReporter.Log($"[AddonFileNames.MoveAside] '{file}' is now '{Path.GetFileName(target)}'");
            }
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[AddonFileNames.MoveAside] '{addon}' — {ex.Message}");
            return ex;
        }
    }

    /// <summary>
    /// Deletes duplicate copies of <paramref name="keepFileName"/> in <paramref name="dir"/> (same addon, other name),
    /// so ReShade doesn't load it twice. Returns the names deleted. Never throws.
    /// </summary>
    internal static List<string> RemoveDuplicates(string dir, string keepFileName)
    {
        var removed = new List<string>();
        try
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return removed;
            var ext = Path.GetExtension(keepFileName);
            foreach (var path in Directory.GetFiles(dir, "*" + ext))
            {
                var name = Path.GetFileName(path);
                if (name.Equals(keepFileName, StringComparison.OrdinalIgnoreCase) || !SameAddon(name, keepFileName)) continue;
                try
                {
                    File.Delete(path);
                    removed.Add(name);
                    CrashReporter.Log($"[AddonFileNames.RemoveDuplicates] Deleted duplicate '{name}' (same addon as '{keepFileName}') in '{dir}'");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    CrashReporter.Log($"[AddonFileNames.RemoveDuplicates] Couldn't delete '{name}' — {ex.Message}");
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            CrashReporter.Log($"[AddonFileNames.RemoveDuplicates] Scan of '{dir}' failed — {ex.Message}");
        }
        return removed;
    }
}
