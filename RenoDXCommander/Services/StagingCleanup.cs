using RenoDXCommander.ViewModels;

namespace RenoDXCommander.Services;

/// <summary>
/// What Settings' "Purge Staging Files" and "Clear NVIDIA Shader Cache" delete. Shared by those buttons and the control
/// pipe (cache-clear). File work only: call from a background thread.
/// </summary>
public static class StagingCleanup
{
    public readonly record struct Result(int Deleted, long Bytes, int Skipped);

    /// <summary>
    /// Deletes downloaded DLSS / Streamline versions and component downloads. Kept: shader packs, .json metadata and
    /// RenoDX add-ons that are installed in a game (<paramref name="installedAddons"/>). Locked files are skipped.
    /// </summary>
    public static Result PurgeStaging(IReadOnlySet<string> installedAddons)
        => PurgeStaging(RhiPaths.DataDir, DownloadPaths.Root, installedAddons);

    internal static Result PurgeStaging(string rhiRoot, string downloadsRoot, IReadOnlySet<string> installedAddons)
    {
        int deleted = 0, skipped = 0;
        long bytes = 0;

        void DeleteFile(string file)
        {
            try
            {
                var fi = new FileInfo(file);
                long size = fi.Length;
                fi.Delete();
                deleted++;
                bytes += size;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { skipped++; /* locked: left in place */ }
        }

        // Never purge %LocalAppData%\RHI\zerohook or starlit-observatory: user-downloaded standalone tools live there
        // (ZeroHook's Auto-Run task or Starlit Observatory's tray/startup may point straight at them).
        var folders = new[] { "DLSS", "DLSS-D", "DLSS-G", "Streamline" }
            .Select(name => Path.Combine(rhiRoot, name))
            .Where(f => !f.TrimEnd('\\').Equals(ZeroHookService.DefaultFolder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
                     && !f.TrimEnd('\\').Equals(StarlitObservatoryService.DefaultFolder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
        foreach (var folder in folders)
        {
            if (!Directory.Exists(folder)) continue;
            foreach (var dir in Directory.GetDirectories(folder))
            {
                try
                {
                    var files = new DirectoryInfo(dir).GetFiles("*", SearchOption.AllDirectories);
                    long size = files.Sum(f => f.Length);
                    Directory.Delete(dir, recursive: true);
                    deleted += files.Length;
                    bytes += size;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { skipped++; /* locked: left in place */ }
            }
            foreach (var file in Directory.GetFiles(folder)) DeleteFile(file);
        }

        if (!Directory.Exists(downloadsRoot)) return new Result(deleted, bytes, skipped);
        foreach (var dir in Directory.GetDirectories(downloadsRoot))
        {
            var dirName = Path.GetFileName(dir);
            if (dirName.Equals("shaders", StringComparison.OrdinalIgnoreCase)) continue;
            bool isRenodxDir = dirName.Equals("renodx", StringComparison.OrdinalIgnoreCase);
            try
            {
                foreach (var file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                {
                    if (Path.GetExtension(file).Equals(".json", StringComparison.OrdinalIgnoreCase)) continue;
                    // Keep renodx addons that are currently installed on at least one game
                    if (isRenodxDir && installedAddons.Contains(Path.GetFileName(file))) continue;
                    DeleteFile(file);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { skipped++; /* unreadable folder */ }
        }
        // Loose files in the downloads root (e.g. the .reorganised marker)
        foreach (var file in Directory.GetFiles(downloadsRoot)) DeleteFile(file);
        return new Result(deleted, bytes, skipped);
    }

    /// <summary>Empties NVIDIA's DXCache and GLCache. Files in use by running games are skipped.</summary>
    public static Result ClearNvidiaShaderCache()
    {
        int deleted = 0, skipped = 0;
        long bytes = 0;
        var nvidia = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NVIDIA");
        foreach (var path in new[] { Path.Combine(nvidia, "DXCache"), Path.Combine(nvidia, "GLCache") })
        {
            if (!Directory.Exists(path)) continue;
            try
            {
                foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                {
                    try
                    {
                        long size = new FileInfo(file).Length;
                        File.Delete(file);
                        deleted++;
                        bytes += size;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { skipped++; /* in use */ }
                }
                // Try to remove empty subdirectories
                foreach (var dir in Directory.EnumerateDirectories(path, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length))
                {
                    try { Directory.Delete(dir); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* not empty or locked: left in place */ }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                CrashReporter.Log($"[StagingCleanup.ClearNvidiaShaderCache] Error enumerating '{path}': {ex.Message}");
            }
        }
        return new Result(deleted, bytes, skipped);
    }

    /// <summary>The add-on files PurgeStaging keeps: those installed in a game.</summary>
    public static HashSet<string> InstalledAddons(IEnumerable<GameCardViewModel> cards) => new(
        cards.Where(c => c.InstalledRecord != null && !string.IsNullOrEmpty(c.InstalledAddonFileName)).Select(c => c.InstalledAddonFileName!),
        StringComparer.OrdinalIgnoreCase);
}
