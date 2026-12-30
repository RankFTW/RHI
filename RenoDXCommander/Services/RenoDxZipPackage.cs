// RenoDxZipPackage.cs -- RenoDX mods whose wiki snapshot link is a .zip instead of a bare addon
// (e.g. boostedwarr's Batman: Arkham City: renodx-batmanac.zip = renodx-batmanac.addon32 + a 64-bit helper exe).
// The addon and every runtime file the zip ships go next to the addon (docs are skipped), and the extra files are
// listed in "<addon>.rhi-package.txt" beside it so uninstall removes exactly them. Other RHI steps for the same mod
// (e.g. BatmanAcSetup's DLSS / FSR files) add their files to the same list.

using System.IO.Compression;

namespace RenoDXCommander.Services;

internal static class RenoDxZipPackage
{
    /// <summary>The addon inside a known zip, when its name isn't simply the zip's name with .addon64.</summary>
    private static readonly Dictionary<string, string> KnownAddons = new(StringComparer.OrdinalIgnoreCase)
    {
        ["renodx-batmanac.zip"] = "renodx-batmanac.addon32", // Batman: Arkham City is 32-bit
    };

    /// <summary>Files a package may ship that RHI deploys (everything else, such as readmes, is skipped).</summary>
    private static readonly HashSet<string> RuntimeExtensions = new(StringComparer.OrdinalIgnoreCase)
    { ".addon64", ".addon32", ".exe", ".dll", ".json", ".ini", ".fx", ".fxh" };

    internal const string ListSuffix = ".rhi-package.txt";

    /// <summary>True when a URL or file name is a .zip package.</summary>
    internal static bool IsZip(string? urlOrName) =>
        !string.IsNullOrEmpty(urlOrName) && Path.GetExtension(StripQuery(urlOrName)).Equals(".zip", StringComparison.OrdinalIgnoreCase);

    /// <summary>The addon file name a zip package installs ("renodx-batmanac.zip" → "renodx-batmanac.addon32").</summary>
    internal static string AddonNameFor(string zipFileName)
    {
        var name = Path.GetFileName(StripQuery(zipFileName));
        return KnownAddons.TryGetValue(name, out var addon) ? addon : Path.ChangeExtension(name, ".addon64");
    }

    /// <summary>The list file that records a package's extra files, beside the addon.</summary>
    internal static string ListPath(string addonDir, string addonFileName) => Path.Combine(addonDir, addonFileName + ListSuffix);

    /// <summary>
    /// Extracts the package into <paramref name="addonDir"/>: the addon plus its runtime files (paths inside the zip
    /// are kept, checked with SafeCombine). Returns the addon's file name. Throws when the zip has no addon.
    /// Files RHI listed before (from an older version of the package or another RHI step) stay listed.
    /// </summary>
    internal static string Extract(string zipPath, string addonDir)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        var files = zip.Entries
            .Where(e => !string.IsNullOrEmpty(e.Name) && RuntimeExtensions.Contains(Path.GetExtension(e.Name)))
            .ToList();
        var addon = files.FirstOrDefault(e => e.Name.EndsWith(".addon64", StringComparison.OrdinalIgnoreCase)
                                           || e.Name.EndsWith(".addon32", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"'{Path.GetFileName(zipPath)}' has no ReShade addon in it.");

        var list = ListPath(addonDir, addon.Name);
        // A legacy package already owns the files in its list even if it predates .original markers.
        var installed = File.Exists(list);
        var extras = new HashSet<string>(installed ? File.ReadAllLines(list) : [], StringComparer.OrdinalIgnoreCase);
        var destinations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var changes = new PackageChanges();
        foreach (var entry in files)
        {
            var dest = FileHelper.SafeCombine(addonDir, entry == addon ? entry.Name : entry.FullName);
            if (dest == null)
            {
                CrashReporter.Log($"[RenoDxZipPackage.Extract] Skipped unsafe path '{entry.FullName}'");
                continue;
            }
            if (!destinations.Add(dest)) throw new InvalidDataException(entry.FullName);
            var rel = Path.GetRelativePath(addonDir, dest);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            var tmp = changes.Temp(dest);
            entry.ExtractToFile(tmp);

            var owned = entry == addon ? installed : extras.Contains(rel);
            var backup = dest + ".original";
            if (owned && File.Exists(dest))
            {
                // Preserve the previous release until the inventory commits. Never touch the first backup.
                changes.SetAside(dest);
            }
            else if (!owned && (entry != addon || File.Exists(dest)))
            {
                // A marker from a different component is not permission to overwrite its file.
                if (Path.Exists(backup)) throw new IOException($"Existing backup: {backup}");
                if (File.Exists(dest))
                {
                    if (new FileInfo(dest).Length == 0) throw new IOException($"Existing empty file: {dest}");
                    File.Move(dest, backup);
                    changes.Undo.Push(() => File.Move(backup, dest));
                    // The caller normally deletes the addon itself. Track it only when it needs restoring.
                    extras.Add(rel);
                }
                else
                {
                    using (File.Open(backup, FileMode.CreateNew, FileAccess.Write)) { }
                    changes.Undo.Push(() => File.Delete(backup));
                }
            }
            File.Move(tmp, dest);
            changes.Undo.Push(() => File.Delete(dest));
            if (entry != addon) extras.Add(rel);
        }

        var inventory = changes.Temp(list);
        File.WriteAllLines(inventory, extras);
        File.Move(inventory, list, overwrite: true);
        changes.Commit();
        CrashReporter.Log($"[RenoDxZipPackage.Extract] '{Path.GetFileName(zipPath)}' → {addon.Name} + {extras.Count} file(s) in '{addonDir}'");
        return addon.Name;
    }

    /// <summary>Adds files (relative to the addon folder) to the package's list. Never throws.</summary>
    internal static void AddToList(string addonDir, string addonFileName, IEnumerable<string> relPaths)
    {
        var list = ListPath(addonDir, addonFileName);
        try
        {
            var all = (File.Exists(list) ? File.ReadAllLines(list) : Array.Empty<string>()).Concat(relPaths).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            using var changes = new PackageChanges();
            var inventory = changes.Temp(list);
            File.WriteAllLines(inventory, all);
            File.Move(inventory, list, overwrite: true);
            changes.Commit();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[RenoDxZipPackage.AddToList] '{list}' — {ex.Message}");
        }
    }

    /// <summary>True when a file (relative to the addon folder) is on the package's list, i.e. RHI placed it.</summary>
    internal static bool IsListed(string addonDir, string addonFileName, string relPath) =>
        ReadList(ListPath(addonDir, addonFileName)).Contains(relPath, StringComparer.OrdinalIgnoreCase);

    /// <summary>Keep the list and undo partial cleanup if a file is locked. A failed uninstall must
    /// reach ModInstallService so it retains its record. A replacement has already installed the new addon.</summary>
    internal static void RemoveFiles(string addonDir, string addonFileName, string? keepFor = null, bool removeAddon = false)
    {
        var list = ListPath(addonDir, addonFileName);
        if (!File.Exists(list)) return;
        try
        {
            using var changes = new PackageChanges();
            var keepList = keepFor == null ? null : ListPath(addonDir, keepFor);
            var keep = new HashSet<string>(keepList != null && File.Exists(keepList)
                ? File.ReadAllLines(keepList) : [], StringComparer.OrdinalIgnoreCase);
            var files = File.ReadAllLines(list).ToHashSet(StringComparer.OrdinalIgnoreCase);
            // The primary addon is normally tracked by the install record. Only a listed
            // primary has a package-owned backup. Include the ordinary primary in rollback too.
            if (removeAddon && !files.Contains(addonFileName)
                && FileHelper.SafeCombine(addonDir, addonFileName) is { } main && File.Exists(main))
                changes.SetAside(main);
            foreach (var rel in files)
            {
                if (keep.Contains(rel) || FileHelper.SafeCombine(addonDir, rel) is not { } path) continue;
                if (File.Exists(path)) changes.SetAside(path);
                var backup = path + ".original";
                if (!File.Exists(backup)) continue; // legacy package, no marker
                if (new FileInfo(backup).Length == 0) changes.SetAside(backup);
                else
                {
                    File.Move(backup, path);
                    changes.Undo.Push(() => File.Move(path, backup));
                }
            }
            File.Delete(list);
            changes.Commit();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[RenoDxZipPackage.RemoveFiles] Kept '{list}' for retry: {ex.Message}");
            if (keepFor == null) throw;
        }
    }

    // Keep old files on the same volume until the inventory is committed. A failed rollback
    // must leave the previous file available for recovery, even when its old name is occupied.
    private sealed class PackageChanges : IDisposable
    {
        internal Stack<Action> Undo { get; } = new();
        private readonly HashSet<string> _temporary = new(StringComparer.OrdinalIgnoreCase);

        internal string Temp(string path)
        {
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".rhi-tmp";
            _temporary.Add(temp);
            return temp;
        }

        internal void SetAside(string path)
        {
            var previous = Temp(path);
            File.Move(path, previous);
            Undo.Push(() =>
            {
                _temporary.Remove(previous);
                File.Move(previous, path);
            });
        }

        internal void Commit() => Undo.Clear();

        public void Dispose()
        {
            while (Undo.TryPop(out var restore))
            {
                try { restore(); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { CrashReporter.Log($"[RenoDxZipPackage] Rollback failed: {ex.Message}"); }
            }
            foreach (var path in _temporary)
            {
                try { File.Delete(path); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { CrashReporter.Log($"[RenoDxZipPackage] Could not remove '{path}': {ex.Message}"); }
            }
        }
    }

    private static List<string> ReadList(string list)
    {
        try
        {
            return File.Exists(list)
                ? File.ReadAllLines(list).Select(l => l.Trim()).Where(l => l.Length > 0).ToList()
                : new List<string>();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[RenoDxZipPackage.ReadList] '{list}' — {ex.Message}");
            return new List<string>();
        }
    }

    private static string StripQuery(string s)
    {
        int q = s.IndexOfAny(new[] { '?', '#' });
        return q >= 0 ? s[..q] : s;
    }
}
