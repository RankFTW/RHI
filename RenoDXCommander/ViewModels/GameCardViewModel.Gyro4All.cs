using CommunityToolkit.Mvvm.ComponentModel;
using RenoDXCommander.Models;

namespace RenoDXCommander.ViewModels;

// Gyro4All (per-game gyro aiming mod, installed from the Game settings cog)
public partial class GameCardViewModel
{
    /// <summary>The Gyro4All install RHI placed in this game, or null.</summary>
    public Gyro4AllInstalledRecord? Gyro4AllRecord { get; set; }

    /// <summary>Newest release version seen by the update check (no leading "v"), or null when unknown.</summary>
    public string? Gyro4AllLatestVersion { get; set; }

    [ObservableProperty] private bool _gyro4AllUpdateAvailable;
    [ObservableProperty] private bool _gyro4AllIsInstalling;
    [ObservableProperty] private string _gyro4AllActionMessage = "";

    public bool IsGyro4AllInstalled => Gyro4AllRecord != null;
}
