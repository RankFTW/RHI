// SnapshotETagEntry.cs — the ETags the RenoDX update check has seen for one add-on build.
//
// GitHub Pages builds an ETag from the file's timestamp and size, and the same deployed file can get
// timestamps a few seconds apart ("6b1d3316-3e2ac00" / "6b1d3319-3e2ac00"), so the ETag of an unchanged
// file flips between checks. Remembering only the last one made RHI download the whole add-on again on
// about half of the checks.

using System.Net.Http.Headers;

namespace RenoDXCommander.Services;

internal sealed class SnapshotETagEntry
{
    /// <summary>Safety cap: far more than one build was ever seen with.</summary>
    internal const int MaxTags = 16;

    /// <summary>The newest ETag (the only one versions before 2.9.7.1 Beta 4 know).</summary>
    public string ETag { get; set; } = "";

    /// <summary>SHA-256 of the build every ETag here was downloaded with.</summary>
    public string Hash { get; set; } = "";

    /// <summary>Earlier ETags of the same build.</summary>
    public List<string>? OtherETags { get; set; }

    /// <summary>
    /// The entry after a full download answered <paramref name="etag"/> with a file hashing to <paramref name="hash"/>:
    /// the same build keeps its earlier ETags, another build starts over.
    /// </summary>
    internal static SnapshotETagEntry After(SnapshotETagEntry? previous, string etag, string hash)
    {
        var entry = new SnapshotETagEntry { ETag = etag, Hash = hash };
        if (previous != null && previous.Hash.Equals(hash, StringComparison.OrdinalIgnoreCase))
        {
            var others = previous.All().Where(t => t != etag).Take(MaxTags - 1).ToList();
            if (others.Count > 0) entry.OtherETags = others;
        }
        return entry;
    }

    /// <summary>The ETags to send as If-None-Match when <paramref name="installedHash"/> is this build; otherwise none.</summary>
    internal List<EntityTagHeaderValue> TagsFor(string? installedHash)
    {
        var tags = new List<EntityTagHeaderValue>();
        if (string.IsNullOrEmpty(installedHash) || !Hash.Equals(installedHash, StringComparison.OrdinalIgnoreCase)) return tags;
        foreach (var t in All())
            if (EntityTagHeaderValue.TryParse(t, out var tag)) tags.Add(tag);
        return tags;
    }

    private IEnumerable<string> All() =>
        new[] { ETag }.Concat(OtherETags ?? []).Where(t => !string.IsNullOrEmpty(t)).Distinct();
}
