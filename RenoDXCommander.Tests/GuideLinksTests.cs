using System.Runtime.CompilerServices;
using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public class GuideLinksTests
{
    private static string DocsFolder([CallerFilePath] string thisFile = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "docs"));

    [Theory]
    [InlineData("fr", "guide/fr.md")]
    [InlineData("FR", "guide/fr.md")]
    [InlineData("en", "DETAILED_GUIDE.md")]
    [InlineData("de", "DETAILED_GUIDE.md")]
    [InlineData("", "DETAILED_GUIDE.md")]
    public void UrlFor_PicksTheTranslationOrEnglish(string language, string file)
    {
        Assert.Equal("https://github.com/RankFTW/RHI/blob/main/docs/" + file, GuideLinks.UrlFor(language));
        Assert.True(File.Exists(Path.Combine(DocsFolder(), file)), file);
    }

    [Fact]
    public void Translated_MatchesTheGuideFolder() =>
        Assert.Equal(
            Directory.GetFiles(Path.Combine(DocsFolder(), "guide"), "*.md").Select(f => Path.GetFileNameWithoutExtension(f)!).Order(),
            GuideLinks.Translated.Order());
}
