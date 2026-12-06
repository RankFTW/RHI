using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>Gyro4All's games list (docs/GAMES.md): parsing and matching detected game names.</summary>
public class Gyro4AllGamesTests
{
    // Excerpt of the real file (Dec 2026): emoji status marks, code spans, bold, a link
    private const string Sample =
        "## Supported games\n\n" +
        "| Game | Status | Engine | Arch | What to know |\n" +
        "|---|---|---|---|---|\n" +
        "| Alan Wake 2 | ✅ Works | Northlight | x64 | Install next to `AlanWake2.exe` in the game's main folder. Rename `msvcp140.dll` and `msvcp140_2.dll` in that folder (e.g. to `.bak`: incompatible old VC++ runtime shipped). |\n" +
        "| Alan Wake Remastered | ✅ Works (tested on the Epic version) | Northlight | x64 | Install next to `Game_f_x64_EOS.exe` in the game's main folder. |\n" +
        "| Control (2019, Ultimate Edition) | ✅ Works (tested on the Steam version, DX12) | Northlight | x64 | Install next to `Control_DX12.exe`. |\n" +
        "| Cronos: The New Dawn | ✅ Works | Unreal Engine 5.5.4 | x64 | |\n" +
        "| Cyberpunk 2077 | ✅ Works | REDengine 4 | x64 | With **RED4ext** installed, install Gyro4All [as version.dll](https://example). |\n" +
        "\nSome text\n\n" +
        "| Game | Status | Engine |\n|---|---|---|\n" +
        "| Far Cry 5 | ⚠️ Not supported yet | Dunia 2 |\n";

    [Fact]
    public void Parse_ReadsRowsAndCleansCells()
    {
        var list = Gyro4AllService.ParseGamesList(Sample);
        Assert.Equal(6, list.Count);
        var aw2 = list[0];
        Assert.Equal("Alan Wake 2", aw2.Name);
        Assert.Equal("Works", aw2.Status);
        Assert.Equal("Northlight", aw2.Engine);
        Assert.Equal("x64", aw2.Arch);
        Assert.StartsWith("Install next to AlanWake2.exe", aw2.Notes);
        Assert.Equal("", list[3].Notes);
        Assert.Equal("With RED4ext installed, install Gyro4All as version.dll.", list[4].Notes);
        Assert.Equal("Not supported yet", list[5].Status);
        Assert.Equal("", list[5].Arch); // table without that column
    }

    [Theory]
    [InlineData("Alan Wake 2", "Alan Wake 2")]
    [InlineData("Alan Wake Remastered", "Alan Wake Remastered")]
    [InlineData("Control", "Control (2019, Ultimate Edition)")]
    [InlineData("Control Ultimate Edition", "Control (2019, Ultimate Edition)")]
    [InlineData("Cyberpunk 2077 Game of the Year Edition", "Cyberpunk 2077")]
    [InlineData("Control - Ultimate Edition", "Control (2019, Ultimate Edition)")]
    [InlineData("Cronos: The New Dawn", "Cronos: The New Dawn")]
    [InlineData("Cyberpunk 2077", "Cyberpunk 2077")]
    public void FindGame_Matches(string detected, string expected)
    {
        var list = Gyro4AllService.ParseGamesList(Sample);
        Assert.Equal(expected, Gyro4AllService.FindGame(list, detected)?.Name);
    }

    [Theory]
    [InlineData("Alan Wake")]     // not Alan Wake 2 / Remastered
    [InlineData("Alan Wake 3")]
    [InlineData("Far Cry 6")]
    [InlineData("Control Resonant")]   // another game, reported by gfgerard (#205)
    [InlineData("Cronos: The New Dawn Prologue")]
    [InlineData("Cyberpunk 2077 Phantom Liberty")]
    public void FindGame_NoFalseMatches(string detected)
    {
        var list = Gyro4AllService.ParseGamesList(Sample);
        Assert.Null(Gyro4AllService.FindGame(list, detected));
    }
}
