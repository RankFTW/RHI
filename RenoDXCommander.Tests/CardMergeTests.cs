using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>
/// A scan's cards are built from records it read seconds earlier: whatever was installed, updated or removed meanwhile wins.
/// </summary>
public class CardMergeTests
{
    private static GameCardViewModel Card(string name = "Control", string store = "Steam") =>
        new() { GameName = name, Source = store, InstallPath = @"C:\Games\" + name };

    public static TheoryData<CardParts, Action<GameCardViewModel>, Action<GameCardViewModel>> Parts => new()
    {
        { CardParts.RenoDx, c => c.IsInstalling = true, c => c.Status = GameStatus.Installed },
        { CardParts.ReShade, c => c.RsIsInstalling = true, c => c.RsStatus = GameStatus.Installed },
        { CardParts.ReLimiter, c => c.UlIsInstalling = true, c => c.UlStatus = GameStatus.Installed },
        { CardParts.DisplayCommander, c => c.DcIsInstalling = true, c => c.DcStatus = GameStatus.Installed },
        { CardParts.OptiScaler, c => c.OsIsInstalling = true, c => c.OsStatus = GameStatus.Installed },
        { CardParts.REFramework, c => c.RefIsInstalling = true, c => c.RefStatus = GameStatus.Installed },
        { CardParts.Luma, c => c.IsLumaInstalling = true, c => c.LumaStatus = GameStatus.Installed },
        { CardParts.DofFix, c => c.DofFixIsInstalling = true, c => c.DofFixStatus = GameStatus.Installed },
        { CardParts.Dxvk, c => c.DxvkIsInstalling = true, c => c.DxvkStatus = GameStatus.Installed },
        { CardParts.Gyro4All, c => c.Gyro4AllIsInstalling = true, c => c.Gyro4AllRecord = new Gyro4AllInstalledRecord() },
    };

    [Theory]
    [MemberData(nameof(Parts))]
    public void InstalledDuringTheScan_IsKept(CardParts part, Action<GameCardViewModel> start, Action<GameCardViewModel> finish)
    {
        var card = Card();
        var scanStart = CardInstallSnapshot.Take(new[] { card });
        Assert.Equal(CardParts.None, scanStart.ChangedSince(card));

        start(card);
        Assert.True(scanStart.ChangedSince(card).HasFlag(part)); // still installing

        card = Card();
        scanStart = CardInstallSnapshot.Take(new[] { card });
        finish(card);
        Assert.Equal(part, scanStart.ChangedSince(card)); // started and finished during the scan

        card = Card();
        start(card);
        Assert.True(CardInstallSnapshot.Take(new[] { card }).ChangedSince(card).HasFlag(part)); // was installing when the scan began
    }

    [Fact]
    public void Merge_KeepsOnlyTheChangedComponent()
    {
        var card = Card();
        card.DcStatus = GameStatus.UpdateAvailable;
        var scanStart = CardInstallSnapshot.Take(new[] { card });
        card.RsStatus = GameStatus.Installed;
        card.RsInstalledVersion = "6.5";

        var fresh = Card();
        fresh.DcStatus = GameStatus.Installed;
        fresh.OsStatus = GameStatus.Installed;
        fresh.EngineHint = "Unity";
        MainViewModel.MergeFreshCard(card, fresh, scanStart.ChangedSince(card));

        Assert.Equal(GameStatus.Installed, card.RsStatus);          // newer than the scan
        Assert.Equal("6.5", card.RsInstalledVersion);
        Assert.Equal(GameStatus.Installed, card.OsStatus);          // found by the scan
        Assert.Equal(GameStatus.UpdateAvailable, card.DcStatus);    // found by the update check
        Assert.Equal("Unity", card.EngineHint);
    }

    [Fact]
    public void Merge_TakesARemovalTheScanFound()
    {
        var card = Card();
        card.RsStatus = GameStatus.Installed;
        var scanStart = CardInstallSnapshot.Take(new[] { card });
        MainViewModel.MergeFreshCard(card, Card(), scanStart.ChangedSince(card));
        Assert.Equal(GameStatus.NotInstalled, card.RsStatus);
    }

    [Fact]
    public void AnUpdateBeingFound_IsNotAnInstall()
    {
        var card = Card();
        card.RsStatus = GameStatus.Installed;
        var scanStart = CardInstallSnapshot.Take(new[] { card });
        card.RsStatus = GameStatus.UpdateAvailable;
        Assert.Equal(CardParts.None, scanStart.ChangedSince(card));
    }

    [Fact]
    public void Refresh_KeepsTheCardAnInstallReportsTo()
    {
        GameCardViewModel busy = Card(), sameNameOtherStore = Card(store: "GOG"), idle = Card("Quake");
        var shown = new[] { busy, sameNameOtherStore, idle };
        var scanStart = CardInstallSnapshot.Take(shown);
        busy.DxvkIsInstalling = true;

        var fresh = new List<GameCardViewModel> { Card(), Card(store: "GOG"), Card("Quake"), Card("New") };
        var result = MainViewModel.KeepCardsInUse(fresh, shown, scanStart);

        Assert.Same(busy, result[0]);
        Assert.Same(fresh[1], result[1]);
        Assert.Same(fresh[2], result[2]);
        Assert.Same(fresh[3], result[3]);
    }

    [Fact]
    public void Retry_UsesTheGamesCurrentCard_AndOnlyWhenStillWanted()
    {
        var entry = new AutoUpdateService.RetryEntry(GameKey.From("Control", "Steam"), "ReShade");
        var now = Card();
        var cards = new[] { Card(store: "GOG"), now };

        Assert.Null(AutoUpdateService.FindWanted(cards, entry));    // uninstalled meanwhile
        now.RsStatus = GameStatus.UpdateAvailable;
        Assert.Same(now, AutoUpdateService.FindWanted(cards, entry));
        now.ExcludeFromUpdateAllReShade = true;
        Assert.Null(AutoUpdateService.FindWanted(cards, entry));    // turned off meanwhile
        Assert.Null(AutoUpdateService.FindWanted(Array.Empty<GameCardViewModel>(), entry));
    }

    // ── DLL names and links set after the merge ──────────────────────────────

    [Fact]
    public void DefaultReShadeName_IsUnknownWithoutApis()
    {
        Assert.Null(MainViewModel.DefaultReShadeNameFor(new()));
        Assert.Equal("d3d9.dll", MainViewModel.DefaultReShadeNameFor(new() { GraphicsApiType.DirectX9 }));
        Assert.Equal("opengl32.dll", MainViewModel.DefaultReShadeNameFor(new() { GraphicsApiType.OpenGL }));
        Assert.Equal("dxgi.dll", MainViewModel.DefaultReShadeNameFor(new() { GraphicsApiType.DirectX12 }));
    }

    [Fact]
    public void CardsToRename_LeavesOutGamesBeingInstalled()
    {
        var idle = Card("Idle");
        var reshade = Card("ReShade"); reshade.RsIsInstalling = true;
        var dxvk = Card("DXVK"); dxvk.DxvkIsInstalling = true;
        var dc = Card("DC"); dc.DcIsInstalling = true;
        var renodx = Card("RenoDX"); renodx.IsInstalling = true; // doesn't touch the DLL name
        Assert.Equal(new[] { idle, renodx }, MainViewModel.CardsToRename(new[] { idle, reshade, dxvk, dc, renodx }));
    }

    [Fact]
    public void ShownCard_IsTheOneInTheList_OfTheSameStore()
    {
        var steam = Card();
        var epic = Card(store: "Epic");
        var shown = new[] { epic, steam };
        Assert.Same(steam, MainViewModel.ShownCardFor(Card(), shown));     // a scan's copy
        Assert.Same(epic, MainViewModel.ShownCardFor(epic, shown));        // already in the list
        Assert.Null(MainViewModel.ShownCardFor(Card("Alan Wake"), shown)); // removed meanwhile
    }

    [Fact]
    public void ModCopy_ChangesOnlyItsOwnCard()
    {
        var shared = new GameMod { Name = "Generic Unity Engine", SnapshotUrl = "64", SnapshotUrl32 = "32", Maintainer = "Voosh", IsGenericUnity = true };
        var a = shared.Copy();
        var b = shared.Copy();
        a.SnapshotUrl = a.SnapshotUrl32;
        Assert.Equal("64", b.SnapshotUrl);
        Assert.Equal("64", shared.SnapshotUrl);
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(shared), System.Text.Json.JsonSerializer.Serialize(b)); // nothing left out
    }
}
