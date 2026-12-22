using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>Launches that overlap or never start, and which folders count as an Unreal game's own.</summary>
public class BugHuntLaunchTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "rhi-bughunt-launch-" + Guid.NewGuid().ToString("N"));

    public BugHuntLaunchTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (DirectoryNotFoundException) { }
    }

    private LaunchSessionStore Store() => new(Path.Combine(_dir, "launch_sessions.json"));

    private static LaunchSession Session(string game, DateTime started, string res, bool seen) => new()
    {
        GameName = game, Store = "Steam", InstallPath = @"C:\Games\" + game, StartedUtc = started, GameSeen = seen,
        HdrToggled = true, ResToggled = true, ResolutionToRestore = res,
        LayoutToggled = true, LayoutToRestore = new DisplayLayoutSnapshot { Summary = res, Signature = res },
    };

    [Fact]
    public void Finish_NextLaunchStillStarting_KeepsSettingsAndHandsOnTheDesktopState()
    {
        var store = Store();
        var now = DateTime.UtcNow;
        var closed = Session("A", now.AddHours(-1), "3840x2160@120", seen: true);
        var starting = Session("B", now.AddSeconds(-3), "1920x1080@120", seen: false); // noted A's game resolution
        store.Add(closed);
        store.Add(starting);

        var first = store.Finish(closed.Id);
        Assert.False(first.RevertHdr);
        Assert.False(first.RevertResolution);
        Assert.False(first.RevertLayout);

        var last = store.Finish(starting.Id);
        Assert.True(last.RevertHdr);
        Assert.True(last.RevertResolution);
        Assert.True(last.RevertLayout);
        Assert.Equal("3840x2160@120", last.ResolutionToRestore);
        Assert.Equal("3840x2160@120", last.LayoutToRestore?.Summary);
    }

    [Fact]
    public void Finish_NextLaunchNeverFoundInTime_DoesNotKeepSettings()
    {
        var store = Store();
        var now = DateTime.UtcNow;
        var closed = Session("A", now.AddHours(-1), "3840x2160@120", seen: true);
        var lost = Session("B", now - LaunchSessionStore.StartTimeout - TimeSpan.FromSeconds(5), "1920x1080@120", seen: false);
        store.Add(closed);
        store.Add(lost);

        var r = store.Finish(closed.Id);
        Assert.True(r.RevertHdr);
        Assert.True(r.RevertResolution);
        Assert.True(r.RevertLayout);
        Assert.Equal("3840x2160@120", Assert.Single(store.GetAll()).ResolutionToRestore);
    }

    [Fact]
    public void Finish_LaunchThatNeverStarted_IsRevertedWhileAnotherGameIsSuspended()
    {
        var store = Store();
        var now = DateTime.UtcNow;
        var suspended = Session("A", now.AddHours(-1), "3840x2160@120", seen: true);
        var cancelled = Session("B", now.AddMinutes(-5), "3840x2160@120", seen: false);
        store.Add(suspended);
        store.Add(cancelled);

        var r = store.Finish(cancelled.Id, s => s.Matches("A", "Steam"));
        Assert.True(r.RevertHdr);
        Assert.True(r.RevertResolution);
        Assert.True(r.RevertLayout);
        Assert.Equal("A", Assert.Single(store.GetAll()).GameName);
    }

    [Fact]
    public void Finish_WhileTheNextLaunchIsBeingPrepared_KeepsSettingsAndHandedOnValues()
    {
        var store = Store();
        var closed = Session("A", DateTime.UtcNow.AddHours(-1), "3840x2160@120", seen: true);
        store.Add(closed);

        // B is saved before its first display change, then each change is noted
        var preparing = new LaunchSession { GameName = "B", Store = "Epic", InstallPath = @"C:\Games\B" };
        store.Add(preparing);
        void Note(Action<LaunchSession> change) { change(preparing); store.Update(preparing.Id, change); }
        Note(s => { s.LayoutToggled = true; s.LayoutToRestore = new DisplayLayoutSnapshot { Summary = "A's layout" }; });
        Note(s => s.HdrToggled = true);
        Note(s => { s.ResToggled = true; s.ResolutionToRestore = "1920x1080@120"; });

        var first = store.Finish(closed.Id);
        Assert.False(first.RevertHdr || first.RevertResolution || first.RevertLayout);

        store.Add(preparing); // started: already saved, so neither added again nor overwritten
        store.MarkSeen(preparing.Id);
        Assert.True(Assert.Single(store.GetAll()).GameSeen);

        var last = store.Finish(preparing.Id);
        Assert.True(last.RevertHdr && last.RevertResolution && last.RevertLayout);
        Assert.Equal("3840x2160@120", last.ResolutionToRestore);
        Assert.Equal("3840x2160@120", last.LayoutToRestore?.Summary);
        Assert.Empty(store.GetAll());
    }

    [Theory]
    [InlineData(false, false, true, false)] // no other game: nothing to put back
    [InlineData(true, false, true, true)]   // already in the other game's layout
    [InlineData(true, false, false, false)] // the switch failed: this game doesn't use that layout
    [InlineData(true, true, false, true)]   // the other game closed meanwhile and handed its layout on
    public void KeepUnchangedLayout_OnlyWhenThereIsALayoutToPutBack(bool otherGame, bool otherCloses, bool inUse, bool expected)
    {
        var store = Store();
        var other = Session("A", DateTime.UtcNow.AddHours(-1), "3840x2160@120", seen: true);
        if (otherGame) store.Add(other);
        var preparing = new LaunchSession { GameName = "B", Store = "Steam" };
        store.Add(preparing);
        var noted = new DisplayLayoutSnapshot { Summary = "A's layout" };
        store.Update(preparing.Id, s => { s.LayoutToggled = true; s.LayoutToRestore = noted; });
        if (otherCloses) store.Finish(other.Id);

        Assert.Equal(expected, store.KeepUnchangedLayout(preparing.Id, noted, inUse));

        var saved = Assert.Single(store.GetAll(), s => s.Id == preparing.Id);
        Assert.Equal(expected, saved.LayoutToggled);
        Assert.Equal(!expected ? null : otherCloses ? "3840x2160@120" : "A's layout", saved.LayoutToRestore?.Summary);
    }

    [Fact]
    public void Update_LaunchNoLongerSaved_DoesNotAddItBack()
    {
        var store = Store();
        var s = Session("A", DateTime.UtcNow, "3840x2160@120", seen: false);
        store.Add(s);
        store.Finish(s.Id);
        store.Update(s.Id, x => x.HdrToggled = true);
        store.MarkSeen(s.Id);
        Assert.Empty(store.GetAll());
    }

    [Fact]
    public void UnrealRoots_Ue3Game_DoesNotIncludeTheLibraryFolder()
    {
        var game = Path.Combine(_dir, "Epic", "rocketleague");
        var exeFolder = Path.Combine(game, "Binaries", "Win64");
        Directory.CreateDirectory(exeFolder);

        Assert.Equal(new[] { game }, GameProcessFolders.UnrealRoots(exeFolder));
    }

    [Fact]
    public void UnrealRoots_Ue5Game_IncludesTheGameRoot()
    {
        var game = Path.Combine(_dir, "Games", "SomeGame");
        var exeFolder = Path.Combine(game, "Project", "Binaries", "Win64");
        Directory.CreateDirectory(exeFolder);
        Directory.CreateDirectory(Path.Combine(game, "Engine"));

        Assert.Equal(new[] { Path.Combine(game, "Project"), game }, GameProcessFolders.UnrealRoots(exeFolder));
    }

    [Theory]
    [InlineData(@"D:\Binaries\Win64")]
    [InlineData(@"D:\Games\SomeGame")]
    public void UnrealRoots_NoGameFolderAboveBinaries_AddsNothing(string path) =>
        Assert.Empty(GameProcessFolders.UnrealRoots(path));
}
