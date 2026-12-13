using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>
/// The log's privacy filter. Users post their logs publicly, so a mistake here would put
/// Windows user names and Steam account ids into them.
/// </summary>
public class LogSanitiserTests
{
    [Theory]
    [InlineData(@"C:\Users\SomeName\AppData\x", @"%USERPROFILE%\AppData\x")]
    [InlineData(@"c:\users\Some Name\Documents\file.ini", @"%USERPROFILE%\Documents\file.ini")]
    [InlineData(@"Copied C:\Users\A\one.dll to C:\Users\B\two.dll", @"Copied %USERPROFILE%\one.dll to %USERPROFILE%\two.dll")]
    public void UserProfile_IsReplaced(string input, string expected)
        => Assert.Equal(expected, CrashReporter.SanitisePath(input));

    [Theory]
    [InlineData(@"D:\Steam\userdata\12345678\760\remote", @"D:\Steam\userdata\[userid]\760\remote")]
    [InlineData(@"D:\Steam\UserData\42\config\grid", @"D:\Steam\UserData\[userid]\config\grid")]
    public void SteamUserId_IsReplaced(string input, string expected)
        => Assert.Equal(expected, CrashReporter.SanitisePath(input));

    [Fact]
    public void WindowsAppsPackage_LosesVersionAndPublisher()
        => Assert.Equal(
            @"C:\Program Files\WindowsApps\Microsoft.Game_[ver]\x",
            CrashReporter.SanitisePath(@"C:\Program Files\WindowsApps\Microsoft.Game_1.2.3.0_x64__8wekyb3d8bbwe\x"));

    [Theory]
    [InlineData(@"C:/Users/SomeName/AppData/x", "%USERPROFILE%/AppData/x")]
    [InlineData(@"D:\Users\SomeName\Games\x", @"%USERPROFILE%\Games\x")]
    [InlineData(@"""C:\\Users\\SomeName\\x""", @"""%USERPROFILE%\\x""")]
    public void UserProfile_OtherSpellings(string input, string expected)
        => Assert.Equal(expected, CrashReporter.SanitisePath(input, ownProfile: null));

    [Theory]
    [InlineData(@"E:\Profiles\Jo Smith\AppData\x", @"%USERPROFILE%\AppData\x")]
    [InlineData(@"Folder 'E:\Profiles\Jo Smith' missing", "Folder '%USERPROFILE%' missing")]
    [InlineData(@"e:/profiles/jo smith/x", "%USERPROFILE%/x")]
    [InlineData(@"E:\\Profiles\\Jo Smith\\x", @"%USERPROFILE%\\x")]
    [InlineData(@"E:\Profiles\Jo Smithson\x", @"E:\Profiles\Jo Smithson\x")] // somebody else
    public void OwnProfile_AnyFolder(string input, string expected)
        => Assert.Equal(expected, CrashReporter.SanitisePath(input, CrashReporter.BuildProfileRegex(@"E:\Profiles\Jo Smith")));

    [Fact]
    public void ProfileRegex_NeverMatchesADrive()
    {
        Assert.Null(CrashReporter.BuildProfileRegex(@"C:\"));
        Assert.Null(CrashReporter.BuildProfileRegex(""));
        Assert.Null(CrashReporter.BuildProfileRegex(null));
    }

    [Theory]
    [InlineData(@"Scan of \\MARKS-PC\Games\x failed", @"Scan of \\[pc]\Games\x failed")]
    [InlineData(@"'\\nas.local\share\x'", @"'\\[pc]\share\x'")]
    [InlineData(@"\\?\C:\Games\x", @"\\?\C:\Games\x")]
    [InlineData(@"\\.\pipe\x", @"\\.\pipe\x")]
    [InlineData(@"""G:\\Program Files (x86)\\Steam\\x""", @"""G:\\Program Files (x86)\\Steam\\x""")]
    public void ComputerName_InNetworkPaths(string input, string expected)
        => Assert.Equal(expected, CrashReporter.SanitisePath(input, ownProfile: null));

    [Fact]
    public void AccountId_IsReplaced()
        => Assert.Equal("Listening on RHI_Control_[sid] (elevated=True)",
            CrashReporter.SanitisePath("Listening on RHI_Control_S-1-5-21-1111111111-222222222-3333333333-1001 (elevated=True)"));

    [Theory]
    [InlineData("")]
    [InlineData("[BuildCards] 109 games, nothing to hide")]
    [InlineData("https://github.com/Users/someone/repo")]
    [InlineData(@"D:\Games\Some Game\reshade.ini")]
    public void OtherText_IsUnchanged(string input)
        => Assert.Equal(input, CrashReporter.SanitisePath(input));
}
