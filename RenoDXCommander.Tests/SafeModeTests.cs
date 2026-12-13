extern alias cli;

using cli::RHI.Cli;
using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>Safe mode: what is set aside, that the game's own files stand in, and that everything comes back.</summary>
public class SafeModeTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rhi-safe-" + Guid.NewGuid().ToString("N"));
    private readonly string _game;
    private readonly SafeModeService _safe;

    public SafeModeTests()
    {
        _game = Path.Combine(_root, "Game");
        Directory.CreateDirectory(_game);
        _safe = new SafeModeService(Path.Combine(_root, "state", "safe_mode.json"));
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { /* temp folder; left for the OS to clean */ }
    }

    private string P(string rel) => Path.Combine(_game, rel);

    private void Put(string rel, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(P(rel))!);
        File.WriteAllText(P(rel), content);
    }

    private Dictionary<string, string> Snapshot() => Directory.GetFiles(_game, "*", SearchOption.AllDirectories)
        .ToDictionary(f => Path.GetRelativePath(_game, f), File.ReadAllText);

    private FolderMovePlan Inventory(string group, params (string Rel, bool Hooked)[] files)
    {
        var plan = new FolderMovePlan { OldDir = _game, NewDir = Path.Combine(_root, "none") };
        var g = new FolderMoveGroup { Name = group };
        foreach (var (rel, hooked) in files)
            g.Entries.Add(new FolderMoveEntry { Source = P(rel), Dest = Path.Combine(_root, "none", rel), HookedBackup = hooked });
        plan.Groups.Add(g);
        return plan;
    }

    [Fact]
    public void Mods_are_set_aside_the_games_files_stand_in_and_everything_comes_back()
    {
        Put("game.exe", "exe");
        Put("dxgi.dll", "reshade"); Put("dxgi.dll.original", "");             // RHI's own, nothing there before
        Put("dinput8.dll", "ref"); Put("dinput8.dll.original", "game dinput"); // replaced the game's file
        Put("binkw64.dll", "encore"); Put("binkw64Hooked.dll", "game bink");
        Put("renodx-x.addon64", "mod");
        Put("reshade.ini", "ini");
        Put("libxess.dll", "maybe the game's");                                // no backup, not an entry point: stays
        Put(@"plugins\nvngx_dlss.dll", "new dlss"); Put(@"plugins\nvngx_dlss.dll.original", "game dlss");
        var before = Snapshot();

        var files = SafeModeService.PlanFiles(Inventory("Test", ("dxgi.dll", false), ("dinput8.dll", false), ("binkw64.dll", true),
            ("renodx-x.addon64", false), ("reshade.ini", false), ("libxess.dll", false)), _game);
        Assert.Null(_safe.TurnOn("Game", "Steam", _game, files));

        Assert.True(_safe.IsActive(_game));
        Assert.False(File.Exists(P("dxgi.dll")));
        Assert.False(File.Exists(P("renodx-x.addon64")));
        Assert.Equal("game dinput", File.ReadAllText(P("dinput8.dll")));
        Assert.Equal("game bink", File.ReadAllText(P("binkw64.dll")));
        Assert.Equal("game dlss", File.ReadAllText(P(@"plugins\nvngx_dlss.dll")));
        Assert.Equal("maybe the game's", File.ReadAllText(P("libxess.dll")));
        Assert.True(File.Exists(P("reshade.ini")));

        // A restart of RHI in between reads the saved state
        var reopened = new SafeModeService(Path.Combine(_root, "state", "safe_mode.json"));
        Assert.Empty(reopened.TurnOff(_game));
        Assert.Equal(before, Snapshot());
        Assert.False(reopened.AnyActive);
        Assert.False(File.Exists(Path.Combine(_root, "state", "safe_mode.json")));
    }

    [Fact]
    public void Vulkan_sets_the_ini_aside_because_the_layer_is_shared()
    {
        Put("reshade.ini", "ini");
        var files = SafeModeService.PlanFiles(Inventory("ReShade (Vulkan)", ("reshade.ini", false)), _game);
        Assert.Equal(P("reshade.ini"), Assert.Single(files).Path);
    }

    [Fact]
    public void An_interrupted_restore_can_run_again()
    {
        Put("d3d11.dll", "mod"); Put("d3d11.dll.original", "game");
        var files = SafeModeService.PlanFiles(Inventory("Test", ("d3d11.dll", false)), null);
        Assert.Null(_safe.TurnOn("Game", "", _game, files));
        File.Move(P("d3d11.dll"), P("d3d11.dll.original")); // half done: the game's file is back in its backup

        Assert.Empty(_safe.TurnOff(_game));
        Assert.Equal("mod", File.ReadAllText(P("d3d11.dll")));
        Assert.Equal("game", File.ReadAllText(P("d3d11.dll.original")));
        Assert.Empty(_safe.TurnOff(_game)); // nothing left to do
    }

    [Fact]
    public void A_file_that_appeared_meanwhile_is_kept()
    {
        Put("dxgi.dll", "mod");
        var files = SafeModeService.PlanFiles(Inventory("ReShade", ("dxgi.dll", false)), null);
        Assert.Null(_safe.TurnOn("Game", "", _game, files));
        Put("dxgi.dll", "someone else's");

        Assert.Empty(_safe.TurnOff(_game));
        Assert.Equal("mod", File.ReadAllText(P("dxgi.dll")));
        Assert.Equal("someone else's", File.ReadAllText(P("dxgi.dll" + SafeModeService.NewcomerSuffix)));
    }

    [Fact]
    public void A_file_in_use_means_nothing_is_changed()
    {
        Put("dxgi.dll", "reshade");
        Put("version.dll", "mfg");
        var before = Snapshot();
        var files = SafeModeService.PlanFiles(Inventory("ReShade", ("dxgi.dll", false), ("version.dll", false)), null);
        using (new FileStream(P("version.dll"), FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.NotNull(_safe.TurnOn("Game", "", _game, files));
        Assert.False(_safe.AnyActive);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void A_file_still_in_use_at_the_end_stays_for_the_next_try()
    {
        Put("d3d11.dll", "mod"); Put("d3d11.dll.original", "game");
        Put("x.asi", "asi");
        var files = SafeModeService.PlanFiles(Inventory("Test", ("d3d11.dll", false), ("x.asi", false)), null);
        Assert.Null(_safe.TurnOn("Game", "", _game, files));
        using (new FileStream(P("d3d11.dll"), FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Equal("d3d11.dll", Assert.Single(_safe.TurnOff(_game)));
        Assert.True(File.Exists(P("x.asi")));
        Assert.True(_safe.IsActive(_game));
        Assert.Empty(_safe.TurnOff(_game));
        Assert.Equal("mod", File.ReadAllText(P("d3d11.dll")));
    }

    [Fact]
    public void Mods_RHI_did_not_install_are_named()
    {
        Put("dxgi.dll", "reshade"); Put("winmm.dll", "mine"); Put("fix.asi", "mine"); Put("steam_api64.dll", "game");
        var files = SafeModeService.PlanFiles(Inventory("ReShade", ("dxgi.dll", false)), null);
        Assert.Equal(new[] { "fix.asi", "winmm.dll" }, SafeModeService.OtherMods(_game, files));
    }

    [Fact]
    public void Cli_takes_safe_mode_and_mods_back()
    {
        var launch = PipeCommand.Parse(["launch", "Control", "--safe-mode"]);
        Assert.Null(launch.Error);
        Assert.True(launch.Request!.Options!.ContainsKey("safe-mode"));
        Assert.Null(PipeCommand.Parse(["launch", "Control"]).Request!.Options);
        Assert.Equal("game-mods-back", PipeCommand.Parse(["game", "mods-back", "Control"]).Request!.Command);
        Assert.True(ControlCommands.WorksInSafeMode("game-mods-back"));
        Assert.False(ControlCommands.WorksInSafeMode("install"));
    }
}
