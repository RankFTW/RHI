// PendingOpenHandOff.cs -- a double-clicked add-on file or an nxm:// link, handed from the RHI that Windows started to the
// elevated copy (Admin Mode). schtasks /Run can't pass arguments, so it goes through a small file, like rhi_pending_launch.

namespace RenoDXCommander.Services;

internal static class PendingOpenHandOff
{
    internal const string FileName = "rhi_pending_open";

    /// <summary>A leftover file mustn't open anything later.</summary>
    private static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(2);

    /// <summary>True for a RenoDX add-on file RHI installs when it's opened (not RHI's own DLSS 5 add-ons).</summary>
    internal static bool IsAddonArg(string arg)
    {
        var name = Path.GetFileName(arg);
        return Path.GetExtension(arg).ToLowerInvariant() is ".addon64" or ".addon32"
            && name.StartsWith("renodx-", StringComparison.OrdinalIgnoreCase)
            && !name.StartsWith("renodx-dlss5", StringComparison.OrdinalIgnoreCase)
            && !name.StartsWith("renodx-dlss.", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsNxmUrl(string arg) => arg.StartsWith("nxm://", StringComparison.OrdinalIgnoreCase);

    /// <summary>The add-on file or nxm:// link in RHI's arguments (without the exe), or null.</summary>
    internal static string? FromArgs(string[] args)
    {
        if (args.Length == 0) return null;
        if (IsAddonArg(args[0]) || IsNxmUrl(args[0])) return args[0];
        var nxm = Array.IndexOf(args, "--nxm");
        return nxm >= 0 && nxm < args.Length - 1 && IsNxmUrl(args[nxm + 1]) ? args[nxm + 1] : null;
    }

    /// <summary>Writes the hand-off file and returns its path.</summary>
    internal static string Write(string dir, string target)
    {
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, FileName);
        File.WriteAllLines(path, new[] { DateTime.UtcNow.ToString("O"), target });
        return path;
    }

    /// <summary>
    /// Reads and deletes the hand-off file. Any program can write it, so only a fresh nxm:// link or an existing RenoDX
    /// add-on file comes back (null otherwise); the user still picks the game and confirms.
    /// </summary>
    internal static string? Take(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            var lines = File.ReadAllLines(path);
            File.Delete(path);
            if (lines.Length < 2
                || !DateTime.TryParse(lines[0], null, System.Globalization.DateTimeStyles.RoundtripKind, out var written)
                || DateTime.UtcNow - written.ToUniversalTime() >= MaxAge) return null;
            var target = lines[1].Trim();
            if (IsNxmUrl(target) || (IsAddonArg(target) && Path.IsPathFullyQualified(target) && File.Exists(target))) return target;
            CrashReporter.Log("[PendingOpenHandOff.Take] Ignored a hand-off that isn't an add-on file or an nxm link");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[PendingOpenHandOff.Take] Couldn't read '{path}' — {ex.Message}");
        }
        return null;
    }
}
