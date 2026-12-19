using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public class ConfigPathExpansionTests
{
    [Theory]
    [InlineData(
        @"%USERPROFILE%\Documents\My Games\Octopath_Traveler\Config\WindowsNoEditor",
        @"D:\Mis Documentos",
        @"D:\Mis Documentos\My Games\Octopath_Traveler\Config\WindowsNoEditor")]
    [InlineData(
        "%UserProfile%/Documents/My Games/Octopath_Traveler0/Steam/",
        @"C:\Users\Mark\OneDrive\Documents\",
        @"C:\Users\Mark\OneDrive\Documents\My Games\Octopath_Traveler0\Steam\")]
    [InlineData(
        @"  %USERPROFILE%\Documents  ",
        @"E:\Docs",
        @"E:\Docs")]
    public void ExpandConfigPath_RemapsUserProfileDocuments_ToRealMyDocuments(
        string input, string realDocs, string expected)
    {
        var actual = AuxInstallService.ExpandConfigPath(input, realDocs);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void ExpandConfigPath_DoesNotRemapPrefixCollision()
    {
        var actual = AuxInstallService.ExpandConfigPath(
            @"%USERPROFILE%\DocumentsBackup\Game",
            @"D:\Mis Documentos");

        Assert.DoesNotContain(@"D:\Mis Documentos", actual);
        Assert.EndsWith(@"\DocumentsBackup\Game", actual);
    }

    [Fact]
    public void ExpandConfigPath_PreservesOtherEnvVars()
    {
        var expected = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MyGame", "Saved", "Config", "Windows");

        var actual = AuxInstallService.ExpandConfigPath(
            @"%LOCALAPPDATA%\MyGame\Saved\Config\Windows",
            @"D:\Mis Documentos");

        Assert.Equal(expected, actual);
    }
}
