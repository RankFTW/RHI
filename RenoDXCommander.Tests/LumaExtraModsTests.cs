using RenoDXCommander.Models;
using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public class LumaExtraModsTests
{
    [Fact]
    public void MergeLumaMods_AddsManifestExtraMods_WhenNotInWikiOrReleases()
    {
        var wiki = new List<LumaMod>
        {
            new() { Name = "Batman Arkham Knight", Author = "Filoppi", DownloadUrl = "https://example.com/knight.zip" }
        };
        var extra = new Dictionary<string, LumaExtraModEntry>(ManifestService.ManifestKeyComparer.Instance)
        {
            ["Batman - The Telltale Series"] = new LumaExtraModEntry
            {
                Author = "ModAuthor",
                NexusUrl = "https://www.nexusmods.com/batmanthetelltaleseries/mods/13",
                SpecialNotes = "Native HDR10 + DLSS/FSR/XeSS",
            }
        };

        var merged = LumaService.MergeLumaMods(wiki, new(), extra);

        Assert.Equal(2, merged.Count);
        var telltale = Assert.Single(merged, m => m.Name == "Batman - The Telltale Series");
        Assert.Equal("ModAuthor", telltale.Author);
        Assert.Equal("https://www.nexusmods.com/batmanthetelltaleseries/mods/13", telltale.NexusUrl);
        Assert.Equal("✅", telltale.Status);
        Assert.Equal("Native HDR10 + DLSS/FSR/XeSS", telltale.SpecialNotes);
    }

    [Fact]
    public void MergeLumaMods_WikiEntryWinsOverManifestExtraMod()
    {
        var wiki = new List<LumaMod>
        {
            new() { Name = "Batman: The Telltale Series", Author = "WikiAuthor", NexusUrl = "https://www.nexusmods.com/batmanthetelltaleseries/mods/13" }
        };
        var extra = new Dictionary<string, LumaExtraModEntry>(ManifestService.ManifestKeyComparer.Instance)
        {
            ["Batman - The Telltale Series"] = new LumaExtraModEntry
            {
                Author = "ManifestAuthor",
                NexusUrl = "https://www.nexusmods.com/batmanthetelltaleseries/mods/13",
            }
        };

        var merged = LumaService.MergeLumaMods(wiki, new(), extra);

        var single = Assert.Single(merged);
        Assert.Equal("WikiAuthor", single.Author);
    }

    [Fact]
    public void MergeLumaMods_SkipsManifestEntryWithoutAnyUrl()
    {
        var extra = new Dictionary<string, LumaExtraModEntry>(ManifestService.ManifestKeyComparer.Instance)
        {
            ["Empty Game"] = new LumaExtraModEntry { Author = "Nobody" }
        };

        var merged = LumaService.MergeLumaMods(new(), new(), extra);

        Assert.Empty(merged);
    }
}
