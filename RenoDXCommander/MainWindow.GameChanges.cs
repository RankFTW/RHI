// MainWindow.GameChanges.cs -- once a minute: looks at every game's components and build for the Recent changes card
// (Services/GameChangeLog.cs), and now and then at Steam's playtime totals (Services/PlaySessionStore.cs).

using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    private const int BuildCheckMinutes = 15;

    private bool _changeScanRunning;
    private DateTime _buildsReadUtc = DateTime.MinValue;
    private Dictionary<string, string> _gameBuilds = new(StringComparer.OrdinalIgnoreCase); // "GameName|Store" → build

    private void ScanGameChanges()
    {
        if (SafeModeService.Default.AnyActive) return; // mods set aside aren't removed ones
        if (_changeScanRunning || IsShuttingDown || !ViewModel.HasInitialized || ViewModel.IsLoading) return;
        var looks = new List<(GameChangeLog.Look Look, string Folder, int? SteamId, string? Epic)>();
        foreach (var card in ViewModel.AllCards.ToList())
            if (LookAt(card) is { } look) looks.Add((look, card.InstallPath, card.DetectedGame?.SteamAppId, card.DetectedGame?.EpicAppName));
        _changeScanRunning = true;
        ScanGameChangesAsync(looks).SafeFireAndForget("MainWindow.ScanGameChanges");
    }

    private async Task ScanGameChangesAsync(List<(GameChangeLog.Look Look, string Folder, int? SteamId, string? Epic)> looks)
    {
        try
        {
            bool readBuilds = DateTime.UtcNow - _buildsReadUtc > TimeSpan.FromMinutes(BuildCheckMinutes);
            bool firstLook = _buildsReadUtc == DateTime.MinValue;
            if (readBuilds) _buildsReadUtc = DateTime.UtcNow;
            var builds = _gameBuilds;
            var changed = await Task.Run(() =>
            {
                if (readBuilds)
                {
                    PlaySessionStore.SyncSteam();
                    if (firstLook) SteamGameInfoService.CleanUp();
                    builds = new(StringComparer.OrdinalIgnoreCase);
                    foreach (var (look, folder, steamId, epic) in looks)
                        if (GameChangeLog.ReadBuild(folder, steamId, epic) is { } build) builds[look.Key] = build;
                }
                foreach (var (look, _, _, _) in looks)
                    if (builds.TryGetValue(look.Key, out var build)) look.Files[GameChangeLog.Game] = build;
                return GameChangeLog.Update(looks.Select(l => l.Look).ToList());
            });
            _gameBuilds = builds;
            if (changed.Count > 0 && !IsShuttingDown && ViewModel.SelectedGame is { } game
                && changed.Contains(GameKey.FromCard(game.GameName, game.Source).ToKey(), StringComparer.OrdinalIgnoreCase))
            {
                _detailPanelBuilder.Layout.RefreshChangesCard(force: true);
                _detailPanelBuilder.Layout.RefreshScreenshotsCard(force: true);
            }
        }
        finally { _changeScanRunning = false; }
    }

    /// <summary>The game's components with their versions as RHI shows them, or null while one is being installed.</summary>
    private static GameChangeLog.Look? LookAt(GameCardViewModel c)
    {
        if (string.IsNullOrEmpty(c.InstallPath) || c.IsInstalling || c.RsIsInstalling || c.UlIsInstalling || c.DcIsInstalling || c.RefIsInstalling
            || c.OsIsInstalling || c.DxvkIsInstalling || c.DofFixIsInstalling || c.IsLumaInstalling) return null;
        var managed = new Dictionary<string, string>(StringComparer.Ordinal);
        void Add(string name, GameStatus status, string? version)
        {
            if (status is GameStatus.Installed or GameStatus.UpdateAvailable) managed[name] = version?.Trim() ?? GameChangeLog.Unknown;
        }
        Add("ReShade", c.RsStatus, c.RsInstalledVersion);
        Add("RenoDX", c.Status, c.RdxInstalledVersion);
        Add("Luma", c.LumaStatus, c.LumaRecord?.InstalledBuildNumber is > 0 and var luma ? luma.ToString(System.Globalization.CultureInfo.InvariantCulture) : null);
        Add("ReLimiter", c.UlStatus, c.UlInstalledVersion);
        Add("Display Commander", c.DcStatus, c.DcInstalledVersion);
        Add("RE Framework", c.RefStatus, c.RefInstalledVersion);
        Add("UE DOF Fix", c.DofFixStatus, c.DofFixInstalledVersion);
        Add("OptiScaler", c.OsStatus, c.OsInstalledVersion);
        Add("DXVK", c.DxvkStatus, c.DxvkInstalledVersion);
        if (c.AntiDeadzoneDll is { } proxy) managed["Anti-Deadzone"] = proxy;
        if (c.Gyro4AllRecord is { } gyro) managed["Gyro4All"] = gyro.InstalledVersion ?? GameChangeLog.Unknown;

        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        void File(string name, string? version) { if (!string.IsNullOrWhiteSpace(version)) files[name] = version.Trim(); }
        File("DLSS Super Resolution", c.DlssInstalledVersion);
        File("DLSS Ray Reconstruction", c.DlssdInstalledVersion);
        File("DLSS Frame Generation", c.DlssgInstalledVersion);
        File("DLSS Neural Rendering", c.DlssnrInstalledVersion);
        File("Streamline", c.StreamlineInstalledVersion);
        return new(GameKey.FromCard(c.GameName, c.Source).ToKey(), managed, files);
    }
}
