using RenoDXCommander.Models;
using RenoDXCommander.ViewModels;
using Xunit;

namespace RenoDXCommander.Tests;

public sealed class ManualRecordMatchingTests
{
    [Theory]
    [InlineData("ReShade")]
    [InlineData("ReShadeNormal")]
    [InlineData("DisplayCommander")]
    [InlineData("OptiScaler")]
    public void ManualAuxRecord_ReaddingSameTitleNeverSelectsTheOldFolder(string type)
    {
        var old = new AuxInstalledRecord { GameName = "Game", Store = "Manual", InstallPath = @"D:\First", AddonType = type };
        var other = new AuxInstalledRecord { GameName = "Game", Store = "Manual", InstallPath = @"D:\Second", AddonType = "Other" };
        var current = new AuxInstalledRecord { GameName = "GAME", Store = "", InstallPath = "d:/second/", AddonType = type };

        AuxInstalledRecord? Pick(params AuxInstalledRecord[] records)
            => MainViewModel.ManualAuxRecord(records, "Game", @"D:\Second", r => r.AddonType == type);

        Assert.Null(Pick(old, other));
        Assert.Same(current, Pick(old, other, current));
        Assert.Same(current, Pick(current, old));
        Assert.Equal(@"D:\First", old.InstallPath);
    }

    [Theory]
    [InlineData("Manual", true)]
    [InlineData("manual", false)]
    [InlineData("Custom", true)]
    public void ManualCard_IndexRequiresCurrentFolderEvenWithAnExactStoreMatch(string store, bool added)
    {
        var game = new DetectedGame { Name = "Game", Source = store, IsManuallyAdded = added };
        var old = new InstalledModRecord { GameName = game.Name, Store = store, InstallPath = @"D:\First" };
        var current = new InstalledModRecord { GameName = game.Name, InstallPath = @"D:\Second" };
        var byStore = new Dictionary<(string, string), InstalledModRecord> { [(game.Name, store)] = old };
        var byPath = new Dictionary<(string, string), InstalledModRecord> { [(game.Name, old.InstallPath)] = old };

        Assert.Null(MainViewModel.IndexedRecord(game, current.InstallPath, byStore, byPath));
        byPath.Add((game.Name, current.InstallPath), current);
        Assert.Same(current, MainViewModel.IndexedRecord(game, "D:/Second/", byStore, byPath));
        Assert.Null(MainViewModel.IndexedRecord(game, "", byStore, byPath));
    }

    [Fact]
    public void DetectedGame_StillUsesStoreForPathReconciliation()
    {
        var game = new DetectedGame { Name = "Game", Source = "Xbox" };
        var old = new InstalledModRecord { GameName = game.Name, Store = game.Source, InstallPath = @"D:\Version1" };
        var byStore = new Dictionary<(string, string), InstalledModRecord> { [(game.Name, game.Source)] = old };
        var byPath = new Dictionary<(string, string), InstalledModRecord>();
        Assert.Same(old, MainViewModel.IndexedRecord(game, @"D:\Version2", byStore, byPath));
    }
}
