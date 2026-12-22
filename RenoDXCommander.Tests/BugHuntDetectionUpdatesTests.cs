// Game detection, automatic updates and refresh: fixes from the December 2026 bug hunt.
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Xunit;

namespace RenoDXCommander.Tests;

public sealed class BugHuntDetectionUpdatesTests : IDisposable
{
    private readonly string _dir = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "rhi-test-hunt-detection", Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.WriteLine($"[BugHuntDetectionUpdatesTests] Couldn't delete {_dir} — {ex.Message}");
        }
    }

    private static DetectedGame Game(string name, string path, string store = "Steam", int? appId = null) =>
        new() { Name = name, InstallPath = path, Source = store, SteamAppId = appId };

    // ── One game per folder ───────────────────────────────────────────────────

    [Fact]
    public void SteamFolderAlsoRegisteredByUbisoft_IsOneSteamGameWithItsAppId()
    {
        var steam = Game("Far Cry® 6", @"C:\Steam\steamapps\common\Far Cry 6", appId: 2369390);
        steam.IsVacProtected = true;
        var ubisoft = Game("Far Cry 6", "C:/Steam/steamapps/common/Far Cry 6/", "Ubisoft");

        var game = Assert.Single(GameInitializationService.CollapseByFolder(new[] { steam, ubisoft }));
        Assert.Equal("Far Cry® 6", game.Name); // Steam's own name: its settings are saved under it
        Assert.Equal("Steam", game.Source);
        Assert.Equal(2369390, game.SteamAppId);
        Assert.True(game.IsVacProtected);
        Assert.Equal(@"C:\Steam\steamapps\common\Far Cry 6", game.InstallPath);
    }

    [Fact]
    public void ShorterNameInASteamFolder_StillWins_WhenItAlwaysDid()
    {
        // EA writes backslashes, so these two were always one game under EA's name
        var game = Assert.Single(GameInitializationService.CollapseByFolder(new[]
        {
            Game("Battlefield™ 1", @"C:\Steam\steamapps\common\Battlefield 1", appId: 1238840),
            Game("Battlefield 1", @"C:\Steam\steamapps\common\Battlefield 1\", "EA"),
        }));
        Assert.Equal(("Battlefield 1", "Steam", 1238840), (game.Name, game.Source, game.SteamAppId!.Value));

        // No entry from Steam: the forward-slash one keeps the store its settings are saved under
        var alone = Assert.Single(GameInitializationService.CollapseByFolder(new[] { Game("Game", "C:/Steam/steamapps/common/Game", "Ubisoft") }));
        Assert.Equal("Ubisoft", alone.Source);
    }

    [Fact]
    public void SavedUbisoftEntryOfASteamGame_IsDropped_OnlyWhenSteamListsItsFolder()
    {
        var fresh = new List<DetectedGame> { Game("Far Cry® 6", @"C:\Steam\steamapps\common\Far Cry 6"), Game("Other", @"C:\Games\Other") };
        var saved = new List<DetectedGame>
        {
            Game("Far Cry 6", "C:/Steam/steamapps/common/Far Cry 6", "Ubisoft"),
            Game("Unplugged", "X:/Steam/steamapps/common/Unplugged", "Ubisoft"),
            Game("Other Ubisoft", "C:/Games/Other", "Ubisoft"),
        };
        var merged = GameInitializationService.MergeSavedGames(fresh, saved, n => n.ToLowerInvariant(), new HashSet<string>());
        Assert.Equal(new[] { "Far Cry® 6", "Other", "Unplugged", "Other Ubisoft" }, merged.Select(g => g.Name));
    }

    // ── Graphics API back to Auto ─────────────────────────────────────────────

    [Fact]
    public void D3D12Core_InOptiScalersFolder_DoesntMakeItADx12Game()
    {
        void Put(string folder) => File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(_dir, folder)).FullName, "D3D12Core.dll"), "x");
        Put("D3D12_OptiScaler");
        Assert.False(MainViewModel.ShipsD3D12Core(_dir));
        Put("D3D12");
        Assert.True(MainViewModel.ShipsD3D12Core(_dir));
    }

    [Fact]
    public void GameProcessFolders_IncludeTheRealFolderBehindALink()
    {
        var real = Directory.CreateDirectory(Path.Combine(_dir, "real", "Game")).FullName;
        var link = Path.Combine(_dir, "link");
        var psi = new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{real}\"") { CreateNoWindow = true, UseShellExecute = false };
        using (var p = System.Diagnostics.Process.Start(psi)!) p.WaitForExit();
        try
        {
            var roots = MainWindow.GameProcessSearchRoots(link);
            Assert.Contains(link.ToLowerInvariant() + "\\", roots);
            Assert.Contains(roots, r => r.EndsWith("\\real\\game\\", StringComparison.Ordinal));
        }
        finally { Directory.Delete(link); } // the link only
    }

    private static GameCardViewModel ApiCard(GraphicsApiType api, string engineHint = "") => new()
    {
        GameName = "Api", Source = "Steam", EngineHint = engineHint, GraphicsApi = api,
        DetectedApis = api == GraphicsApiType.Unknown ? new HashSet<GraphicsApiType>() : new HashSet<GraphicsApiType> { api },
    };

    [Fact]
    public void ScannedApi_GetsPcgwsCorrections()
    {
        var nwjs = ApiCard(GraphicsApiType.DirectX9);
        Assert.True(MainViewModel.CorrectApisFromPcgw(nwjs, EngineType.Unknown, new PcgwApiInfo { HasDirectX11 = true }));
        Assert.Equal(GraphicsApiType.DirectX11, nwjs.GraphicsApi);
        Assert.Equal(GraphicsApiType.DirectX11, Assert.Single(nwjs.DetectedApis));

        var unknown = ApiCard(GraphicsApiType.Unknown);
        Assert.True(MainViewModel.CorrectApisFromPcgw(unknown, EngineType.Unknown, new PcgwApiInfo { HasDirectX9 = true }));
        Assert.Equal(GraphicsApiType.DirectX9, unknown.GraphicsApi);

        var unreal = ApiCard(GraphicsApiType.DirectX11);
        Assert.True(MainViewModel.CorrectApisFromPcgw(unreal, EngineType.Unreal, new PcgwApiInfo { HasDirectX12 = true }));
        Assert.Equal(GraphicsApiType.DirectX12, unreal.GraphicsApi);
        Assert.Contains(GraphicsApiType.DirectX11, unreal.DetectedApis); // kept for Luma

        var right = ApiCard(GraphicsApiType.DirectX9);
        Assert.False(MainViewModel.CorrectApisFromPcgw(right, EngineType.Unknown, new PcgwApiInfo { HasDirectX9 = true, HasDirectX11 = true }));
        Assert.False(MainViewModel.CorrectApisFromPcgw(right, EngineType.Unknown, null));
        Assert.Equal(GraphicsApiType.DirectX9, right.GraphicsApi);
    }

    [Fact]
    public void ScannedApi_GetsTheEnginesCorrections()
    {
        var ue5 = ApiCard(GraphicsApiType.DirectX11, "Unreal Engine 5.3");
        MainViewModel.CorrectApisForEngine(ue5, EngineType.Unreal);
        Assert.Equal(GraphicsApiType.DirectX12, ue5.GraphicsApi);

        var legacy = ApiCard(GraphicsApiType.DirectX11, "Unreal (Legacy)");
        legacy.DetectedApis.Add(GraphicsApiType.DirectX9);
        MainViewModel.CorrectApisForEngine(legacy, EngineType.UnrealLegacy);
        Assert.Equal(GraphicsApiType.DirectX9, legacy.GraphicsApi);
        Assert.Equal(GraphicsApiType.DirectX9, Assert.Single(legacy.DetectedApis));
    }

    [Fact]
    public void CachedApis_DontFollowTheCardsOwnSet()
    {
        var cache = (System.Collections.Concurrent.ConcurrentDictionary<string, (GraphicsApiType Primary, HashSet<GraphicsApiType> All)>)
            typeof(MainViewModel).GetField("_gameApiCache", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
        var card = ApiCard(GraphicsApiType.DirectX9);
        try
        {
            MainViewModel.CacheGameApi(_dir, card.GraphicsApi, card.DetectedApis);
            card.DetectedApis.Add(GraphicsApiType.Vulkan); // what a DXVK install does
            Assert.Equal(GraphicsApiType.DirectX9, Assert.Single(cache[_dir].All));
        }
        finally { MainViewModel.ForgetGameApi(_dir); }
    }

    [Fact]
    public void OtherFolders_StaySeparate()
    {
        var games = GameInitializationService.CollapseByFolder(new[]
        {
            Game("Game", @"C:\Steam\steamapps\common\Game", appId: 1),
            Game("Game", @"D:\Ubisoft\Game", "Ubisoft"),
        });
        Assert.Equal(2, games.Count);
        Assert.Equal("Ubisoft", games[1].Source);
        Assert.Null(games[1].SteamAppId);
    }

    // ── Startup merge ─────────────────────────────────────────────────────────

    [Fact]
    public void SavedGame_IsDroppedWhenItsStoreRenamedIt_AndKeptWhenItsDriveIsGone()
    {
        var fresh = new List<DetectedGame> { Game("Real Name", @"C:\Games\A"), Game("Diablo", @"C:\Games\D", "GOG") };
        var saved = new List<DetectedGame>
        {
            Game("appid_244160", "c:/games/a/"),        // same folder, same store: renamed
            Game("Other Store", @"C:\Games\A", "Epic"), // same folder, another store
            Game("Unplugged", @"X:\Games\B"),
            Game("Diablo (Split)", @"C:\Games\D", "GOG"),
            Game("REAL NAME", @"D:\Old\A"),              // same name: the scan wins
        };
        var merged = GameInitializationService.MergeSavedGames(fresh, saved, n => n.ToLowerInvariant(),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Diablo (Split)" });
        Assert.Equal(new[] { "Real Name", "Diablo", "Other Store", "Unplugged", "Diablo (Split)" }, merged.Select(g => g.Name));
    }

    // ── A renamed game its store moved ────────────────────────────────────────

    private static GameCardViewModel Card(string name, string path, string store = "Steam") => new()
    {
        GameName = name, Source = store, InstallPath = path, DetectedGame = Game(name, path, store),
    };

    private static (int Moved, string Name) Scan(GameNameService svc, string path, string name = "Game", bool fromStoreScan = true)
    {
        var games = new List<DetectedGame> { Game(name, path) };
        return (svc.ApplyGameRenames(games, fromStoreScan), games[0].Name);
    }

    [Fact]
    public void RenamedGame_KeepsItsNameWhenTheStoreMovesIt()
    {
        var svc = new GameNameService(null!, null!, null!, null!);
        string old = Path.Combine(_dir, "old"), moved = Path.Combine(_dir, "new");
        svc.SaveGameRename(Card("Game", old), "Game", "First");
        svc.SaveGameRename(Card("First", old), "First", "Second"); // renamed twice: the store's name is still "Game"

        Assert.Equal((0, "Game"), Scan(svc, moved, fromStoreScan: false)); // saved games are never matched this way
        Assert.Equal((1, "Second"), Scan(svc, moved));
        Assert.Equal((0, "Second"), Scan(svc, moved)); // saved for the new folder
        Assert.Equal("Game", svc.GetOriginalStoreName("Second"));
    }

    [Fact]
    public void RenamedGame_IsNotFollowed_WhileItsOldFolderHoldsTheGame_OrAfterAReset()
    {
        var svc = new GameNameService(null!, null!, null!, null!);
        var old = Directory.CreateDirectory(Path.Combine(_dir, "old")).FullName;
        var moved = Path.Combine(_dir, "new");
        var exe = Path.Combine(Directory.CreateDirectory(Path.Combine(old, "bin")).FullName, "game.exe");
        File.WriteAllText(exe, "x");
        svc.SaveGameRename(Card("Game", old), "Game", "New");
        Assert.Equal((0, "Game"), Scan(svc, moved));

        File.Delete(exe);
        svc.SaveGameRename(Card("New", old), "New", "Game"); // back to the store's name
        Assert.Equal((0, "Game"), Scan(svc, moved));
    }

    [Fact]
    public void RenamedGame_IsFollowed_WhenOnlyModFilesStayBehind()
    {
        var svc = new GameNameService(null!, null!, null!, null!);
        var old = Directory.CreateDirectory(Path.Combine(_dir, "old")).FullName;
        foreach (var file in new[] { "dxgi.dll", "reshade.ini", "renodx-game.addon64", "gitc-uplift-helper64.exe" })
            File.WriteAllText(Path.Combine(old, file), "x");
        svc.SaveGameRename(Card("Game", old), "Game", "New");
        Assert.Equal((1, "New"), Scan(svc, Path.Combine(_dir, "new")));
        Assert.True(File.Exists(Path.Combine(old, "dxgi.dll"))); // nothing is deleted
    }

    [Fact]
    public void RenamedGame_IsNotFollowed_WhenTwoRenamesFit()
    {
        var svc = new GameNameService(null!, null!, null!, null!);
        svc.SaveGameRename(Card("Game", Path.Combine(_dir, "a")), "Game", "A");
        svc.SaveGameRename(Card("Game", Path.Combine(_dir, "b")), "Game", "B");
        Assert.Equal((0, "Game"), Scan(svc, Path.Combine(_dir, "c")));
    }

    // ── Automatic updates ─────────────────────────────────────────────────────

    [Fact]
    public void QueuedUpdates_AreDroppedOnlyWhenAutomaticUpdatesAreOff()
    {
        var settings = new SettingsViewModel { AutoUpdateComponents = true };
        var svc = new AutoUpdateService(new CrashReporterService(), settings);
        Assert.False(svc.DropQueueWhenTurnedOff());
        settings.AutoUpdateComponents = false;
        Assert.True(svc.DropQueueWhenTurnedOff());
    }

    [Fact]
    public void AutomaticUpdate_WaitsWhileTheGameRunsOrIsInSafeMode()
    {
        var file = Path.Combine(_dir, "safe_mode.json");
        File.WriteAllText(file, System.Text.Json.JsonSerializer.Serialize(new[] { new SafeModeGame { GameName = "Safe", InstallPath = @"C:\Games\Safe" } }));
        var safeMode = new SafeModeService(file);

        Assert.True(AutoUpdateService.MustWait(Card("Safe", @"C:\Games\Safe"), safeMode));
        var card = Card("Other", @"C:\Games\Other");
        Assert.False(AutoUpdateService.MustWait(card, safeMode));
        card.IsRunning = true;
        Assert.True(AutoUpdateService.MustWait(card, safeMode));
    }

    // ── RHI.Cli update: the shared Vulkan layer ───────────────────────────────

    private static GameCardViewModel ReShadeCard(string name, GraphicsApiType api, GameStatus status = GameStatus.Installed)
    {
        var card = Card(name, @"C:\Games\" + name);
        card.GraphicsApi = api;
        card.RsStatus = status;
        return card;
    }

    [Fact]
    public void UpdatingAVulkanGame_TakesEveryVulkanGameAlong_UnlessOneRuns()
    {
        var a = ReShadeCard("A", GraphicsApiType.Vulkan);
        var b = ReShadeCard("B", GraphicsApiType.Vulkan, GameStatus.UpdateAvailable);
        var none = ReShadeCard("None", GraphicsApiType.Vulkan, GameStatus.NotInstalled);
        var dx = ReShadeCard("Dx", GraphicsApiType.DirectX11);
        var all = new[] { a, b, none, dx };
        Assert.True(a.RequiresVulkanInstall);

        Assert.Equal(new[] { a, b, none }, ControlCommands.ReShadeUpdateCards(new[] { b }, all).Cards);
        Assert.Equal(new[] { dx }, ControlCommands.ReShadeUpdateCards(new[] { dx }, all).Cards);
        Assert.Empty(ControlCommands.ReShadeUpdateCards(new[] { none }, all).Cards); // no ReShade in it: the others stay out

        a.IsRunning = true;
        var (cards, running) = ControlCommands.ReShadeUpdateCards(new[] { b, dx }, all);
        Assert.Equal(new[] { dx }, cards);
        Assert.Equal("A", running);
    }

    // ── Selection after a refresh ─────────────────────────────────────────────

    [Fact]
    public void Refresh_SelectsTheSameStoresCopyAgain()
    {
        var before = Card("Game", @"C:\Epic\Game", "Epic");
        GameCardViewModel steam = Card("Game", @"C:\Steam\Game"), epic = Card("Game", @"C:\Epic\Game", "Epic");
        Assert.Same(epic, MainViewModel.FindReselect(new[] { steam, epic }, "game", before));
        Assert.Same(steam, MainViewModel.FindReselect(new[] { steam, epic }, "Game", null));
        Assert.Same(steam, MainViewModel.FindReselect(new[] { steam }, "Game", before)); // that copy is gone
        Assert.Same(before, MainViewModel.FindReselect(new[] { steam, epic, before }, "Game", before));
        Assert.Null(MainViewModel.FindReselect(new[] { steam }, "Other", before));
    }

    // ── Add-on file / nxm link handed to the elevated copy ────────────────────

    [Fact]
    public void PendingOpen_ReadsBackOnceAndOnlyWhatMayBeOpened()
    {
        var addon = Path.Combine(_dir, "renodx-game.addon64");
        File.WriteAllText(addon, "x");

        var file = PendingOpenHandOff.Write(_dir, addon);
        Assert.Equal(addon, PendingOpenHandOff.Take(file));
        Assert.False(File.Exists(file));
        Assert.Null(PendingOpenHandOff.Take(file));

        Assert.Equal("nxm://game/mods/1/files/2", PendingOpenHandOff.Take(PendingOpenHandOff.Write(_dir, "nxm://game/mods/1/files/2")));
        Assert.Null(PendingOpenHandOff.Take(PendingOpenHandOff.Write(_dir, Path.Combine(_dir, "renodx-missing.addon64"))));
        Assert.Null(PendingOpenHandOff.Take(PendingOpenHandOff.Write(_dir, "renodx-game.addon64"))); // not a full path
        Assert.Null(PendingOpenHandOff.Take(PendingOpenHandOff.Write(_dir, @"C:\Windows\notepad.exe")));

        File.WriteAllLines(file, new[] { DateTime.UtcNow.AddMinutes(-5).ToString("O"), addon }); // left over
        Assert.Null(PendingOpenHandOff.Take(file));
    }

    [Fact]
    public void PendingOpen_FindsTheTargetInTheArguments()
    {
        Assert.Equal(@"C:\x\renodx-game.addon32", PendingOpenHandOff.FromArgs(new[] { @"C:\x\renodx-game.addon32" }));
        Assert.Equal("nxm://a/mods/1", PendingOpenHandOff.FromArgs(new[] { "--nxm", "nxm://a/mods/1" }));
        Assert.Equal("nxm://a/mods/1", PendingOpenHandOff.FromArgs(new[] { "nxm://a/mods/1" }));
        Assert.Null(PendingOpenHandOff.FromArgs(new[] { @"C:\x\renodx-dlss5.addon64" }));
        Assert.Null(PendingOpenHandOff.FromArgs(new[] { "--minimized" }));
        Assert.Null(PendingOpenHandOff.FromArgs(Array.Empty<string>()));
    }
}
