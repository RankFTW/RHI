using RenoDXCommander.ViewModels;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>Display Commander's RELEASE_NOTES.md, shown by its Info button.</summary>
public class DisplayCommanderReleaseNotesTests
{
    [Fact]
    public void Extract_StartsAtInstalledVersion_AndSkipsTitleAndIntro()
    {
        const string notes = "# Release notes\n\nIntro.\n\n## v1.28.1\n\n- newer\n\n## v1.28.0\n\n- installed\n";

        var result = MainViewModel.ExtractDcChangelogEntries(notes, "1.28.0.3633", 3);

        Assert.StartsWith("## v1.28.0", result);
        Assert.Contains("- installed", result);
        Assert.DoesNotContain("newer", result);
        Assert.DoesNotContain("Intro.", result);
    }
}
