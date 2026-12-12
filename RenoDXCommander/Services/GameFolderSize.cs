// GameFolderSize.cs -- how big a game's folder is, for the Tabs / Spotlight header and RHI.Cli.
// Reads file sizes from the folder listings (nothing is opened). Results are kept for a while, so going back to a game
// doesn't read its folder again.

using System.Collections.Concurrent;

namespace RenoDXCommander.Services;

public static class GameFolderSize
{
    private static readonly TimeSpan FreshFor = TimeSpan.FromMinutes(10);
    private static readonly ConcurrentDictionary<string, (long Bytes, DateTime At)> _sizes = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The last size measured for a folder, or null. <paramref name="fresh"/> = no need to measure it again yet.</summary>
    public static long? Known(string folder, out bool fresh)
    {
        fresh = false;
        if (!_sizes.TryGetValue(folder, out var size)) return null;
        fresh = DateTime.UtcNow - size.At < FreshFor;
        return size.Bytes;
    }

    /// <summary>
    /// Adds up every file in the folder. Null when it doesn't exist or nothing in it can be read (WindowsApps).
    /// Links to other folders aren't followed. Slow on a hard drive: never on the UI thread.
    /// </summary>
    public static long? Measure(string folder, CancellationToken token)
    {
        try
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return null;
            long total = 0;
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", options))
            {
                token.ThrowIfCancellationRequested();
                total += file.Length;
            }
            if (total == 0) return null;
            _sizes[folder] = (total, DateTime.UtcNow);
            return total;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            CrashReporter.Log($"[GameFolderSize.Measure] '{folder}' - {ex.Message}");
            return null;
        }
    }
}
