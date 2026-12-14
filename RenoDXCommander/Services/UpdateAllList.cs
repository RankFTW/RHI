// UpdateAllList.cs -- which components of which games Update All covers: the one source for the Update All button's
// colour and count, its tooltip, and the "weren't installed" list shown after a run.

using RenoDXCommander.Models;
using RenoDXCommander.ViewModels;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

/// <summary>What Update All leaves out for every game (Settings, global update inclusion), plus the ReLimiter version pin.</summary>
internal sealed record UpdateAllSkips(
    bool RenoDx = false, bool ReShade = false, bool ReLimiter = false, bool DisplayCommander = false,
    bool OptiScaler = false, bool ReFramework = false, Func<GameCardViewModel, bool>? ReLimiterPinned = null,
    bool Dxvk = false, bool Luma = false);

/// <summary>One update Update All covers. <paramref name="Message"/> is the component's current status text (why it was skipped, after a run).</summary>
internal sealed record UpdateAllItem(GameCardViewModel Card, string Component, string Message);

internal static class UpdateAllList
{
    /// <summary>The components of one game that Update All would update. In-memory flags only; the caller checks the folder.</summary>
    public static IEnumerable<UpdateAllItem> For(GameCardViewModel c, UpdateAllSkips skips)
    {
        if (c.IsHidden || string.IsNullOrEmpty(c.InstallPath)) yield break;

        if (c.Status == GameStatus.UpdateAvailable && !c.ExcludeFromUpdateAllRenoDx && !c.IsExternalOnly && !skips.RenoDx)
            yield return new(c, "RenoDX", c.ActionMessage);
        if (c.RsStatus == GameStatus.UpdateAvailable && !c.ExcludeFromUpdateAllReShade && !skips.ReShade)
            yield return new(c, "ReShade", c.RsActionMessage);
        if (c.UlStatus == GameStatus.UpdateAvailable && !c.ExcludeFromUpdateAllUl && !skips.ReLimiter && skips.ReLimiterPinned?.Invoke(c) != true)
            yield return new(c, "ReLimiter", c.UlActionMessage);
        if (c.DcStatus == GameStatus.UpdateAvailable && !c.ExcludeFromUpdateAllDc && !skips.DisplayCommander)
            yield return new(c, "Display Commander", c.DcActionMessage);
        if (c.OsStatus == GameStatus.UpdateAvailable && !c.ExcludeFromUpdateAllOs && !skips.OptiScaler)
            yield return new(c, "OptiScaler", c.OsActionMessage);
        if (c.DxvkStatus == GameStatus.UpdateAvailable && !c.ExcludeFromUpdateAllDxvk && !skips.Dxvk)
            yield return new(c, "DXVK", c.DxvkActionMessage);
        if (c.RefStatus == GameStatus.UpdateAvailable && !c.ExcludeFromUpdateAllRef && !skips.ReFramework)
            yield return new(c, "RE Framework", c.RefActionMessage);
        if (c.LumaStatus == GameStatus.UpdateAvailable && !c.ExcludeFromUpdateAllLuma && !skips.Luma)
            yield return new(c, "Luma", c.LumaActionMessage);
        if (c.Gyro4AllUpdateAvailable)
            yield return new(c, "Gyro4All", c.Gyro4AllActionMessage);
        if (c.DofFixStatus == GameStatus.UpdateAvailable && !c.ExcludeFromUpdateAllDofFix)
            yield return new(c, "DOF Fix", c.DofFixActionMessage);
    }

    /// <summary>One line per game: "Lies of P: ReShade, RenoDX". At most <paramref name="maxGames"/> games, then "…and 3 more".</summary>
    public static string Describe(IReadOnlyList<UpdateAllItem> items, int maxGames = 20)
    {
        var games = items.GroupBy(i => i.Card)
            .OrderBy(g => g.Key.GameName, StringComparer.OrdinalIgnoreCase).ToList();
        var lines = games.Take(maxGames).Select(g => $"{g.Key.GameName}: {string.Join(", ", g.Select(i => i.Component))}").ToList();
        if (games.Count > maxGames) lines.Add(L("…and {0} more", games.Count - maxGames));
        return string.Join("\n", lines);
    }
}
