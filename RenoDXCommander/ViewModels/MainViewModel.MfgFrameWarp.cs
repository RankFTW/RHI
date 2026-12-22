// MainViewModel.MfgFrameWarp.cs — MFG Unlock's Frame Warp (NVIDIA Reflex 2, MfgUnlockLatewarp.cs): why a game can't use it,
// the ⚙ switch (writes [FrameWarp] Enabled and brings nvngx_latewarp.dll), and keeping the file with games that have it on
// (also when the player turned it on in the mod's own panel). The download is shared with Reflex2Warp and HSF.

using Microsoft.Extensions.DependencyInjection;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.ViewModels;

public partial class MainViewModel
{
    /// <summary>Why MFG Unlock's Frame Warp can't run in this game, or null. (No DLSS found is only a note: the scan can miss it.)</summary>
    public string? MfgFrameWarpBlock(GameCardViewModel card)
    {
        if (string.IsNullOrEmpty(card.InstallPath)) return L("This game has no install folder.");
        if (card.Is32Bit || !HsfIsDx12(card)) return L("Frame Warp works in 64-bit DirectX 12 games only.");
        if (GpuInfoService.Cached is { } gpus && !GpuInfoService.QueryFailed && gpus.All(g => g.Family == GpuFamily.NotRtx))
            return L("Frame Warp needs an NVIDIA RTX card, so it isn't offered on this PC.");
        return null;
    }

    /// <summary>Turns MFG Unlock's Frame Warp on (with nvngx_latewarp.dll) or off (RHI's copy goes). Returns an error, or null.</summary>
    public async Task<string?> SetMfgFrameWarpAsync(GameCardViewModel card, bool on)
    {
        if (on && MfgFrameWarpBlock(card) is { } block) return block;
        var installPath = card.InstallPath;
        if (string.IsNullOrEmpty(installPath)) return L("This game has no install folder.");
        if (card.IsRunning) return L("Close the game first: its files are in use.");
        try
        {
            return await Task.Run(async () =>
            {
                if (on && await PlaceMfgLatewarpAsync(card).ConfigureAwait(false) is { } error) return error;
                Dlssg20_30Service.WriteIniValue(Path.Combine(installPath, MfgUnlockLatewarp.IniName), MfgUnlockLatewarp.IniSection, "Enabled", on ? "1" : "0");
                if (!on) MfgUnlockLatewarp.Remove(installPath, dir => LatewarpUsedByOthers(card, dir));
                _crashReporter.Log($"[MainViewModel.SetMfgFrameWarp] '{card.GameName}': {(on ? "On" : "Off")}");
                return null;
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _crashReporter.Log($"[MainViewModel.SetMfgFrameWarp] '{card.GameName}' — {ex.Message}");
            return L("Couldn't change Frame Warp: {0}", ex.Message);
        }
    }

    /// <summary>Brings Latewarp when the mod would find none. Returns an error, or null. Call off the UI thread.</summary>
    private static async Task<string?> PlaceMfgLatewarpAsync(GameCardViewModel card)
    {
        if (MfgUnlockLatewarp.Find(card.InstallPath!) != null) return null;
        if (await App.Services.GetRequiredService<Reflex2WarpService>().EnsureLatewarpStagedAsync().ConfigureAwait(false) is { } error) return error;
        return MfgUnlockLatewarp.Place(card.InstallPath!, Reflex2WarpService.LatewarpStaged) ? null : L("Couldn't download NVIDIA Latewarp: {0}", Reflex2WarpService.LatewarpDll);
    }

    /// <summary>Reflex2Warp or HSF reads Latewarp from this folder too.</summary>
    private bool LatewarpUsedByOthers(GameCardViewModel card, string dir)
    {
        static bool Same(string a, string b) => string.Equals(a.TrimEnd('\\', '/'), b.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
        var path = card.InstallPath!;
        if (Reflex2WarpService.IsInstalledIn(path) && Reflex2WarpDlssFolders(card).Any(d => Same(d, dir))) return true;
        return HsfService.IsInstalledIn(path, card.Is32Bit) && HsfLatewarpFolder(card) is { } hsfDir && Same(hsfDir, dir)
            && App.Services.GetRequiredService<HsfService>().TakeOverLatewarp(path, dir);
    }

    /// <summary>MFG Unlock was removed: RHI's Latewarp goes with it. Call off the UI thread.</summary>
    public void RemoveMfgLatewarp(GameCardViewModel card)
    {
        try { MfgUnlockLatewarp.Remove(card.InstallPath!, dir => LatewarpUsedByOthers(card, dir)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { _crashReporter.Log($"[MainViewModel.RemoveMfgLatewarp] '{card.GameName}' — {ex.Message}"); }
    }

    /// <summary>
    /// Brings one game in line: Frame Warp on and the mod installed = the file is there; the mod gone = RHI's copy goes.
    /// Never fails the caller. Returns an error (also logged), or null. Call off the UI thread.
    /// </summary>
    internal async Task<string?> ReconcileMfgLatewarpAsync(GameCardViewModel card)
    {
        var path = card.InstallPath;
        if (string.IsNullOrEmpty(path) || card.IsRunning) return null;
        try
        {
            bool installed = MfgAdaAddonPresent(path);
            if (!installed) { MfgUnlockLatewarp.Remove(path, dir => LatewarpUsedByOthers(card, dir)); return null; }
            if (!MfgUnlockLatewarp.IsEnabled(path) || MfgFrameWarpBlock(card) != null) return null;
            if (await PlaceMfgLatewarpAsync(card).ConfigureAwait(false) is not { } error) return null;
            _crashReporter.Log($"[MainViewModel.ReconcileMfgLatewarp] '{card.GameName}' — {error}");
            return error;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _crashReporter.Log($"[MainViewModel.ReconcileMfgLatewarp] '{card.GameName}' — {ex.Message}");
            return ex.Message;
        }
    }

    private async Task ReconcileMfgLatewarpForAllGamesAsync()
    {
        foreach (var c in _allCards.ToList().Where(c => !c.IsHidden && !string.IsNullOrEmpty(c.InstallPath)))
            await ReconcileMfgLatewarpAsync(c).ConfigureAwait(false);
    }
}
