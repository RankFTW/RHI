using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>NexusDownloadService.SafeFileName: a server-supplied download name can't leave the download folder.</summary>
public class NexusFileNameTests
{
    [Theory]
    [InlineData("renodx-game.zip", "renodx-game.zip")]
    [InlineData("\"renodx-game.zip\"", "renodx-game.zip")]
    [InlineData("..\\..\\Windows\\evil.dll", "evil.dll")]
    [InlineData("../../evil.dll", "evil.dll")]
    [InlineData("C:\\Windows\\System32\\evil.dll", "evil.dll")]
    [InlineData("mod:name?.zip", "mod_name_.zip")]
    [InlineData("archive.7z.", "archive.7z")]
    public void KeepsOnlyTheFileName(string input, string expected)
        => Assert.Equal(expected, NexusDownloadService.SafeFileName(input));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("..")]
    [InlineData("folder/")]
    public void NothingUsableIsNull(string? input)
        => Assert.Null(NexusDownloadService.SafeFileName(input));
}
