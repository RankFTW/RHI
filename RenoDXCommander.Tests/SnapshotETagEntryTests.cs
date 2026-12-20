using System.Text.Json;
using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public class SnapshotETagEntryTests
{
    private const string A = "\"6b1d3316-3e2ac00\"", B = "\"6b1d3319-3e2ac00\"", C = "\"6b2e0000-3e2ac00\"";

    private static string[] Tags(SnapshotETagEntry e, string? hash) => e.TagsFor(hash).Select(t => t.ToString()).ToArray();

    [Fact]
    public void SameBuild_KeepsEveryTagSeen()
    {
        var e = SnapshotETagEntry.After(SnapshotETagEntry.After(null, A, "AB12"), B, "ab12");
        Assert.Equal(new[] { B, A }, Tags(e, "AB12"));
        // Seen again: no duplicate
        Assert.Equal(new[] { A, B }, Tags(SnapshotETagEntry.After(e, A, "AB12"), "AB12"));
    }

    [Fact]
    public void NewBuild_ForgetsTheOldTags()
    {
        var e = SnapshotETagEntry.After(SnapshotETagEntry.After(null, A, "AB12"), C, "FF00");
        Assert.Equal(new[] { C }, Tags(e, "FF00"));
    }

    [Theory]
    [InlineData("FF00")] // another build is installed: an unchanged server file is an update for it
    [InlineData("")]
    [InlineData(null)]
    public void OtherInstalledBuild_SendsNoTags(string? installed) =>
        Assert.Empty(Tags(SnapshotETagEntry.After(null, A, "AB12"), installed));

    [Fact]
    public void Tags_AreCapped()
    {
        SnapshotETagEntry? e = null;
        for (int i = 0; i < 40; i++) e = SnapshotETagEntry.After(e, $"\"{i}\"", "AB12");
        Assert.Equal(SnapshotETagEntry.MaxTags, Tags(e!, "AB12").Length);
        Assert.Equal("\"39\"", Tags(e!, "AB12")[0]);
    }

    [Fact]
    public void FileFromOlderVersion_StillReads()
    {
        var e = JsonSerializer.Deserialize<SnapshotETagEntry>("{\"ETag\":\"\\u00226b1d3316-3e2ac00\\u0022\",\"Hash\":\"AB12\"}")!;
        Assert.Equal(new[] { A }, Tags(e, "AB12"));
    }
}
