using RenoDXCommander.Models;
using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public class PathCacheAndStreamlineTests
{
    [Theory]
    [InlineData(@"D:\Games\Townfall", @"D:\Games\Townfall\BonusApp\Townfall_BonusContent\Binaries\Win64", true)]
    [InlineData(@"D:\Games\Game", @"D:\Games\Game\Digital Artbook\Binaries\Win64", true)]
    [InlineData(@"D:\Games\Game", @"D:\Games\Game\Soundtrack\Binaries\Win64", true)]
    [InlineData(@"D:\Games\Townfall", @"D:\Games\Townfall\Townfall\Binaries\Win64", false)]
    [InlineData(@"D:\Games\BonusApp", @"D:\Games\BonusApp\Game\Binaries\Win64", false)] // root itself is not checked
    public void ContainsSkippedFolderSegment_DetectsBonusSubfolders(string root, string candidate, bool expected)
    {
        Assert.Equal(expected, GameDetectionService.ContainsSkippedFolderSegment(root, candidate));
    }

    [Fact]
    public void FindEntry_MatchesExactOrBaseVersionWhenSuffixDropped()
    {
        var list = new List<DlssManifestEntry>
        {
            new() { Version = "2.14.16.0", Url = "https://example.invalid/sl.zip" },
            new() { Version = "2.14.1.0",  Url = "https://example.invalid/sl-old.zip" },
        };

        var exact = DlssStreamlineService.FindEntry(list, null, "2.14.16.0");
        Assert.NotNull(exact);
        Assert.Equal("2.14.16.0", exact!.Version);

        var fallback = DlssStreamlineService.FindEntry(list, null, "2.14.16.0-v2");
        Assert.NotNull(fallback);
        Assert.Equal("2.14.16.0", fallback!.Version);

        var missing = DlssStreamlineService.FindEntry(list, null, "9.9.9.9-v2");
        Assert.Null(missing);
    }
}
