// MainViewModel.HsfLatewarp.cs — NVIDIA's nvngx_latewarp.dll for HSF's Reflex 2 (HSF 0.13+, HsfService.Latewarp.cs):
// which games get it (64-bit DirectX 12 games with DLSS, an RTX card), and placing it at install and in the update
// pass, so existing HSF games get it too. The download (shared with Reflex2Warp) happens only when a game needs it.

using Microsoft.Extensions.DependencyInjection;
using RenoDXCommander.Models;
using RenoDXCommander.Services;

namespace RenoDXCommander.ViewModels;

public partial class MainViewModel
{
    /// <summary>
    /// The folder HSF's Reflex 2 reads Latewarp from in this game, or null when Reflex 2 can't run there (32-bit,
    /// not DirectX 12, no DLSS found, no RTX card). Touches the disk: call off the UI thread.
    /// </summary>
    public string? HsfLatewarpFolder(GameCardViewModel card)
    {
        if (card.Is32Bit || !HsfIsDx12(card) || card.DlssDetection is not { } det) return null;
        if (GpuInfoService.Cached is { } gpus && !GpuInfoService.QueryFailed && gpus.All(g => g.Family == GpuFamily.NotRtx))
            return null;
        return HsfService.LatewarpFolder(det.StreamlineInterposerPath, det.DlssPath, det.DlssdPath, det.DlssgPath);
    }

    /// <summary>
    /// Puts Latewarp where HSF's Reflex 2 reads it, when the game can use it and has none there yet. Never fails the
    /// caller: a failed download or copy is logged and tried again by the next update pass. Call off the UI thread.
    /// </summary>
    private async Task PlaceHsfLatewarpAsync(GameCardViewModel card)
    {
        var installPath = card.InstallPath;
        if (string.IsNullOrEmpty(installPath) || HsfLatewarpFolder(card) is not { } folder) return;
        var home = Path.Combine(HsfService.AddonDir(installPath), HsfService.StreamlineFolder, HsfService.LatewarpDll);
        if (HsfService.HasLatewarp(folder) && Reflex2WarpService.IsExpectedLatewarp(home)) return;
        try
        {
            if (await App.Services.GetRequiredService<Reflex2WarpService>().EnsureLatewarpStagedAsync().ConfigureAwait(false) is { } error)
            {
                _crashReporter.Log($"[MainViewModel.PlaceHsfLatewarp] '{card.GameName}' — {error}");
                return;
            }
            App.Services.GetRequiredService<HsfService>().PlaceLatewarp(installPath, folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _crashReporter.Log($"[MainViewModel.PlaceHsfLatewarp] '{card.GameName}' — {ex.Message}");
        }
    }
}
