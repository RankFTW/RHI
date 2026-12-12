using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public sealed class ReShadeIniLibraryTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rhi-ini-" + Guid.NewGuid().ToString("N"));
    private string Library => Path.Combine(_root, "library");
    private string Game => Path.Combine(_root, "game");
    private string GameIni => Path.Combine(Game, "ReShade.ini");
    private string Backup => GameIni + ReShadeIniLibrary.BackupSuffix;

    public ReShadeIniLibraryTests()
    {
        Directory.CreateDirectory(Library);
        Directory.CreateDirectory(Game);
        File.WriteAllText(Path.Combine(Library, "My HDR setup.ini"), "[INPUT]\nKeyOverlay=36,0,0,0\n");
        File.WriteAllText(Path.Combine(Library, "Other.ini"), "other");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Replaces_the_games_ini_and_keeps_the_old_one()
    {
        File.WriteAllText(GameIni, "old");
        ReShadeIniLibrary.DeployFrom(Library, "My HDR setup.ini", Game);
        Assert.Equal("[INPUT]\nKeyOverlay=36,0,0,0\n", File.ReadAllText(GameIni));
        Assert.Equal("old", File.ReadAllText(Backup));
        ReShadeIniLibrary.DeployFrom(Library, "My HDR setup.ini", Game); // the same again: "old" isn't lost
        Assert.Equal("old", File.ReadAllText(Backup));
    }

    [Fact]
    public void A_game_without_one_gets_it_and_no_backup()
    {
        ReShadeIniLibrary.DeployFrom(Library, "Other.ini", Game);
        Assert.Equal("other", File.ReadAllText(GameIni));
        Assert.False(File.Exists(Backup));
    }

    [Fact]
    public void A_missing_or_outside_file_changes_nothing()
    {
        File.WriteAllText(GameIni, "old");
        File.WriteAllText(Path.Combine(_root, "secret.ini"), "x");
        Assert.ThrowsAny<IOException>(() => ReShadeIniLibrary.DeployFrom(Library, "Gone.ini", Game));
        Assert.ThrowsAny<IOException>(() => ReShadeIniLibrary.DeployFrom(Library, "..\\secret.ini", Game));
        Assert.Equal("old", File.ReadAllText(GameIni));
        Assert.False(File.Exists(Backup));
    }
}
