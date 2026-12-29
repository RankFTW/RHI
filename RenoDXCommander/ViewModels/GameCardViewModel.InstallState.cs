// GameCardViewModel.InstallState.cs -- which components of a game are being installed, and which changed since a moment.

using RenoDXCommander.Models;

namespace RenoDXCommander.ViewModels;

/// <summary>The components of a card whose install state a scan can overwrite.</summary>
[Flags]
public enum CardParts
{
    None = 0,
    RenoDx = 1,
    ReShade = 2,
    ReLimiter = 4,
    DisplayCommander = 8,
    OptiScaler = 16,
    REFramework = 32,
    Luma = 64,
    DofFix = 128,
    Dxvk = 256,
    Gyro4All = 512,
    AntiDeadzone = 1024,
}

public partial class GameCardViewModel
{
    internal string? AntiDeadzoneDll { get; set; }
    internal bool AntiDeadzoneBusy { get; set; }

    /// <summary>The components being installed, updated or removed right now.</summary>
    internal CardParts InstallingParts =>
        (IsInstalling ? CardParts.RenoDx : 0)
        | (RsIsInstalling ? CardParts.ReShade : 0)
        | (UlIsInstalling ? CardParts.ReLimiter : 0)
        | (DcIsInstalling ? CardParts.DisplayCommander : 0)
        | (OsIsInstalling ? CardParts.OptiScaler : 0)
        | (RefIsInstalling ? CardParts.REFramework : 0)
        | (IsLumaInstalling ? CardParts.Luma : 0)
        | (DofFixIsInstalling ? CardParts.DofFix : 0)
        // DXVK's install also switches ReShade over
        | (DxvkIsInstalling ? CardParts.Dxvk | CardParts.ReShade : 0)
        | (AntiDeadzoneBusy ? CardParts.AntiDeadzone : 0)
        | (Gyro4AllIsInstalling ? CardParts.Gyro4All : 0);
}

/// <summary>What was installed on each card at one moment, to see later what changed. Safe to use from any thread.</summary>
internal sealed class CardInstallSnapshot
{
    private readonly Dictionary<GameCardViewModel, (CardParts Installing, (CardParts Part, object State)[] Parts)> _cards =
        new(ReferenceEqualityComparer.Instance);

    private CardInstallSnapshot() { }

    public static CardInstallSnapshot Take(IReadOnlyList<GameCardViewModel> cards)
    {
        var snapshot = new CardInstallSnapshot();
        foreach (var c in cards) snapshot._cards[c] = (c.InstallingParts, Read(c));
        return snapshot;
    }

    /// <summary>
    /// The components of <paramref name="card"/> installed, updated or removed since, plus the ones being worked on then or
    /// now. None for a card that wasn't there, unless something is being installed on it.
    /// </summary>
    public CardParts ChangedSince(GameCardViewModel card)
    {
        var changed = card.InstallingParts;
        if (!_cards.TryGetValue(card, out var then)) return changed;
        changed |= then.Installing;
        var now = Read(card);
        for (int i = 0; i < now.Length; i++)
            if (!now[i].State.Equals(then.Parts[i].State)) changed |= now[i].Part;
        return changed;
    }

    private static (CardParts Part, object State)[] Read(GameCardViewModel c)
    {
        // An update check only marks an update; nothing was installed or removed
        static GameStatus Is(GameStatus s) => s == GameStatus.UpdateAvailable ? GameStatus.Installed : s;
        return
        [
            (CardParts.RenoDx, (Is(c.Status), c.InstalledRecord, c.InstalledAddonFileName, c.RdxInstalledVersion)),
            (CardParts.ReShade, (Is(c.RsStatus), c.RsRecord, c.RsInstalledFile, c.RsInstalledVersion)),
            (CardParts.ReLimiter, (Is(c.UlStatus), c.UlInstalledFile, c.UlInstalledVersion)),
            (CardParts.DisplayCommander, (Is(c.DcStatus), c.DcInstalledFile, c.DcInstalledVersion)),
            (CardParts.OptiScaler, (Is(c.OsStatus), c.OsInstalledFile, c.OsInstalledVersion)),
            (CardParts.REFramework, (Is(c.RefStatus), c.RefRecord, c.RefInstalledVersion)),
            (CardParts.Luma, (Is(c.LumaStatus), c.LumaRecord)),
            (CardParts.DofFix, (Is(c.DofFixStatus), c.DofFixInstalledVersion)),
            (CardParts.Dxvk, (Is(c.DxvkStatus), c.DxvkRecord, c.DxvkInstalledVersion, c.DxvkEnabled)),
            (CardParts.AntiDeadzone, ValueTuple.Create(c.AntiDeadzoneDll)),
            (CardParts.Gyro4All, ValueTuple.Create(c.Gyro4AllRecord)),
        ];
    }
}
