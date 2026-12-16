// LumaNexusUpdate.cs -- decides from a Nexus mod's file list whether a Luma install is out of date.
// The mod page's "updatedAt" changes on any page edit (description, optional files, images), so it
// flagged updates for installs that were already on the newest file. The file list (needs an API key)
// says exactly when the newest MAIN file was uploaded.
using System.Text.RegularExpressions;

namespace RenoDXCommander.Services;

internal static class LumaNexusUpdate
{
    // "<name> (1).zip", "<name>(2).7z", "<name> - Copy.zip": browser / Explorer duplicate-download names
    private static readonly Regex Duplicate = new(
        @"^(?<name>.+?)(?:\s*\(\d{1,3}\)|\s+-\s+Copy(?:\s*\(\d{1,3}\))?)(?<ext>\.[A-Za-z0-9]{1,5})$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The newest MAIN file (highest upload time), or null when the mod has none.</summary>
    internal static NexusModFile? LatestMainFile(IReadOnlyList<NexusModFile> files) =>
        files.Where(f => string.Equals(f.CategoryName, "MAIN", StringComparison.OrdinalIgnoreCase))
             .OrderByDescending(f => f.UploadedTimestamp)
             .FirstOrDefault();

    /// <summary>
    /// True = a newer MAIN file than the installed one is on Nexus; false = up to date;
    /// null = can't tell from the list (no MAIN files, or the list couldn't be read), so the caller
    /// falls back to the page-date check.
    /// With a known file ID the installed file's own upload time is compared; otherwise the install time.
    /// </summary>
    internal static bool? HasNewerFile(IReadOnlyList<NexusModFile> files, int? installedFileId, DateTime installedAt)
    {
        var latest = LatestMainFile(files);
        if (latest == null) return null;
        if (installedFileId != null)
        {
            if (latest.FileId == installedFileId.Value) return false;
            var installedFile = files.FirstOrDefault(f => f.FileId == installedFileId.Value);
            if (installedFile != null) return latest.UploadedTimestamp > installedFile.UploadedTimestamp;
            // The installed file was deleted from the page: fall through to the install time.
        }
        return UploadedUtc(latest) > ToUtc(installedAt);
    }

    /// <summary>
    /// The Nexus file a dropped archive came from, matched by file name (duplicate-download
    /// suffixes ignored). Any category, so an old download is recognised as the old file it is.
    /// Null when no file has that name.
    /// </summary>
    internal static int? MatchArchive(IReadOnlyList<NexusModFile> files, string archiveFileName)
    {
        if (string.IsNullOrWhiteSpace(archiveFileName)) return null;
        var name = Canonical(Path.GetFileName(archiveFileName));
        var matches = files.Where(f => !string.IsNullOrEmpty(f.FileName)
                && string.Equals(Canonical(f.FileName), name, StringComparison.OrdinalIgnoreCase))
            .Select(f => f.FileId).Distinct().ToList();
        return matches.Count == 1 ? matches[0] : null;
    }

    internal static string Canonical(string fileName)
    {
        if (string.IsNullOrEmpty(fileName)) return fileName;
        var m = Duplicate.Match(fileName);
        return m.Success ? m.Groups["name"].Value + m.Groups["ext"].Value : fileName;
    }

    internal static DateTime UploadedUtc(NexusModFile file) =>
        DateTimeOffset.FromUnixTimeSeconds(file.UploadedTimestamp).UtcDateTime;

    // Records are written with DateTime.UtcNow; an Unspecified kind is treated as UTC.
    private static DateTime ToUtc(DateTime t) => t.Kind switch
    {
        DateTimeKind.Local => t.ToUniversalTime(),
        DateTimeKind.Unspecified => DateTime.SpecifyKind(t, DateTimeKind.Utc),
        _ => t,
    };
}
