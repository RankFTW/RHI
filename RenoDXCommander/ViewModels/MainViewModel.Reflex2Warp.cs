// MainViewModel.Reflex2Warp.cs — Reflex2Warp (NVIDIA Reflex 2 Frame Warp as a ReShade add-on): what blocks it in a game,
// install / remove for the Experimental row and the control pipe, and keeping RHI installs up to date at launch and with
// the 4-hour refresh (nothing is downloaded unless a game uses it).

using Microsoft.Extensions.DependencyInjection;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.ViewModels;

public partial class MainViewModel
{
    /// <summary>Why Reflex2Warp can't go into this game (a short button label and the full reason), or null when it can.</summary>
    public (string Short, string Long)? Reflex2WarpBlock(GameCardViewModel card)
    {
        if (string.IsNullOrEmpty(card.InstallPath)) return (L("No install folder"), L("This game has no install folder."));
        if (card.Is32Bit) return (L("64-bit games only"), L("Reflex2Warp is a 64-bit add-on: it works in 64-bit games only."));
        bool dx12 = !card.RequiresVulkanInstall
                    && (card.GraphicsApi is GraphicsApiType.DirectX12 or GraphicsApiType.Unknown || card.DetectedApis.Contains(GraphicsApiType.DirectX12));
        if (!dx12) return (L("DX12 only"), L("Reflex2Warp works in DirectX 12 games only."));
        // Not blocked while the cards are unknown (Windows couldn't be asked, or hasn't answered yet)
        if (GpuInfoService.Cached is { } gpus && !GpuInfoService.QueryFailed && gpus.All(g => g.Family == GpuFamily.NotRtx))
            return (L("Needs a GeForce RTX card"), L("Reflex2Warp uses NVIDIA's Reflex 2 Frame Warp, which needs a GeForce RTX graphics card."));
        if (!card.HasDlssUpscaler) return (L("Needs DLSS"), L("Reflex2Warp works through the game's DLSS, and RHI found no DLSS in this game."));
        if (card.IsDxvkBlacklisted) return (L("Anti-cheat game"), L("This game is on RHI's anti-cheat list. Reflex2Warp hooks the game's NVIDIA libraries: never use it online."));
        if (!card.IsRsInstalled) return (L("Install ReShade first"), L("Install ReShade first: Reflex2Warp is a ReShade add-on."));
        if (card.UseNormalReShade) return (L("Needs ReShade with addons"), L("Reflex2Warp needs ReShade with add-on support. Change this game's ReShade channel from No Addons."));
        if (!Reflex2WarpService.ReShadeNewEnough(card.RsInstalledVersion))
            return (L("Needs ReShade 6.8+"), L("Reflex2Warp needs ReShade 6.8 or newer, and this game has {0}. Change its ReShade channel or update ReShade.", card.RsInstalledVersion ?? ""));
        return null;
    }

    /// <summary>The game also has FrameWarp: two add-ons that each warp and show the picture. Touches the disk.</summary>
    public static bool Reflex2WarpConflictsWithFrameWarp(GameCardViewModel card) => FrameWarpService.IsInstalledIn(card.InstallPath ?? "");

    private static IReadOnlyList<string> Reflex2WarpDlssFolders(GameCardViewModel card) =>
        Reflex2WarpService.DlssFolders(card.InstallPath ?? "", card.DlssDetection?.DlssPath, card.DlssDetection?.DlssdPath);

    /// <summary>NVIDIA's Frame Warp file is beside the game's DLSS, and where that is. Hashes files: call off the UI thread.</summary>
    public static (bool Ok, IReadOnlyList<string> Folders) Reflex2WarpLatewarpState(GameCardViewModel card)
    {
        var folders = Reflex2WarpDlssFolders(card);
        return (Reflex2WarpService.HasLatewarp(folders), folders);
    }

    /// <summary>Downloads (or updates) Reflex2Warp and NVIDIA's Frame Warp file and installs both. Returns an error, or null.</summary>
    public async Task<string?> InstallReflex2WarpAsync(GameCardViewModel card)
    {
        if (Reflex2WarpBlock(card) is { } block) return block.Long;
        var installPath = card.InstallPath!;
        var svc = App.Services.GetRequiredService<Reflex2WarpService>();
        try
        {
            var error = await Task.Run(async () =>
            {
                var folders = Reflex2WarpDlssFolders(card);
                if (folders.Count == 0 || !folders.All(Directory.Exists))
                    return L("RHI couldn't find the folder with this game's DLSS. Refresh the game and try again.");
                await svc.CheckForUpdateAsync().ConfigureAwait(false);
                if (!await svc.EnsureStagingAsync().ConfigureAwait(false))
                    return svc.LastError ?? L("Couldn't download Reflex2Warp. Try again later.");
                if (await svc.EnsureLatewarpStagedAsync().ConfigureAwait(false) is { } latewarpError) return latewarpError;
                svc.Install(installPath, folders);
                return null;
            });
            if (error == null)
                _crashReporter.Log($"[MainViewModel.InstallReflex2Warp] Reflex2Warp {svc.StagedVersion} installed for '{card.GameName}'");
            return error;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _crashReporter.Log($"[MainViewModel.InstallReflex2Warp] '{card.GameName}' — {ex.Message}");
            return ex is UnauthorizedAccessException
                ? L("Couldn't write into the game folder (access denied). Close the game, or try Admin Mode.")
                : L("Couldn't install Reflex2Warp: {0}", ex.Message);
        }
    }

    /// <summary>Removes Reflex2Warp and the Frame Warp file RHI put beside the game's DLSS.</summary>
    public async Task UninstallReflex2WarpAsync(GameCardViewModel card)
    {
        if (string.IsNullOrEmpty(card.InstallPath)) return;
        var svc = App.Services.GetRequiredService<Reflex2WarpService>();
        await Task.Run(async () =>
        {
            svc.Uninstall(card.InstallPath, Reflex2WarpDlssFolders(card));
            await ReconcileMfgLatewarpAsync(card).ConfigureAwait(false); // MFG Unlock's Frame Warp may have used the same file
        });
    }

    /// <summary>Updates Reflex2Warp in the games RHI installed it in. A game that's running keeps its files until the next check.</summary>
    private async Task RefreshReflex2WarpInstallsAsync(string caller)
    {
        try
        {
            var cards = _allCards
                .Where(c => !string.IsNullOrEmpty(c.InstallPath) && Reflex2WarpService.IsRhiInstalled(c.InstallPath!))
                .GroupBy(c => c.InstallPath!, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .ToList();
            if (cards.Count == 0) return;

            var svc = App.Services.GetRequiredService<Reflex2WarpService>();
            await svc.CheckForUpdateAsync().ConfigureAwait(false);
            if ((!svc.IsStagingReady || svc.HasUpdate) && !AntivirusGuard.IsBlocked(Reflex2WarpService.Component, svc.LatestVersion))
                await svc.EnsureStagingAsync().ConfigureAwait(false);
            if (!svc.IsStagingReady || !_settingsViewModel.AutoUpdateComponents) return;

            int updated = 0;
            foreach (var c in cards)
                if (!c.IsRunning && await svc.UpdateInstalledAsync(c.InstallPath!, Reflex2WarpDlssFolders(c)).ConfigureAwait(false)) updated++;
            _crashReporter.Log($"[{caller}] Reflex2Warp {svc.StagedVersion}: {cards.Count} game(s), {updated} updated");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                      or HttpRequestException or TaskCanceledException)
        {
            _crashReporter.Log($"[{caller}] Reflex2Warp refresh failed — {ex.Message}");
        }
    }
}
