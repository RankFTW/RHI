// MainViewModel.HsfLatewarp.cs — NVIDIA's nvngx_latewarp.dll for HSF's Reflex 2 (HSF 0.13+, HsfService.Latewarp.cs):
// which games get it (64-bit DirectX 12 games with DLSS, an RTX card), and placing it next to the game's DLSS at install
// and in the update pass, so existing HSF games get it too. The download (shared with Reflex2Warp) happens only when a
// game needs it. Every outcome is logged, so a game that didn't get it says why.

using Microsoft.Extensions.DependencyInjection;
using RenoDXCommander.Models;
using RenoDXCommander.Services;

namespace RenoDXCommander.ViewModels;

public partial class MainViewModel
{
    /// <summary>
    /// The folder HSF's Reflex 2 reads Latewarp from in this game (next to the game's DLSS), or null with the reason
    /// when Reflex 2 can't run there (32-bit, not DirectX 12, no DLSS, no RTX card). When the card hasn't been scanned
    /// for DLSS yet, scans the game now. Touches the disk: call off the UI thread.
    /// </summary>
    public (string? Folder, string Why) HsfLatewarpTarget(GameCardViewModel card)
    {
        if (card.Is32Bit) return (null, "32-bit game");
        if (!HsfIsDx12(card)) return (null, "not a DirectX 12 game");
        if (GpuInfoService.Cached is { } gpus && !GpuInfoService.QueryFailed && gpus.All(g => g.Family == GpuFamily.NotRtx))
            return (null, "no RTX card");
        var det = card.DlssDetection;
        if (det == null && !string.IsNullOrEmpty(card.InstallPath))
            det = _dlssStreamlineService.TryFastDetect(card.GameName, card.InstallPath) ?? _dlssStreamlineService.Detect(card.InstallPath);
        if (det == null) return (null, "couldn't scan the game for DLSS");
        var folder = HsfService.LatewarpFolder(det.StreamlineInterposerPath, det.DlssPath, det.DlssdPath, det.DlssgPath);
        return folder == null ? (null, "no DLSS found in the game") : (folder, "");
    }

    /// <summary>The folder only (null when Reflex 2 can't run in the game). Touches the disk: call off the UI thread.</summary>
    public string? HsfLatewarpFolder(GameCardViewModel card) => HsfLatewarpTarget(card).Folder;

    /// <summary>
    /// Puts Latewarp next to the game's DLSS, where HSF's Reflex 2 reads it, when the game can use it and has none there
    /// yet, and takes away a copy an earlier build left in HSF_streamline\. Never fails the caller: a failed download or
    /// copy is logged and tried again by the next update pass. Call off the UI thread.
    /// </summary>
    private async Task PlaceHsfLatewarpAsync(GameCardViewModel card)
    {
        var installPath = card.InstallPath;
        if (string.IsNullOrEmpty(installPath)) return;
        var svc = App.Services.GetRequiredService<HsfService>();
        try
        {
            svc.RemoveHomeLatewarp(installPath);
            var (folder, why) = HsfLatewarpTarget(card);
            if (folder == null)
            {
                _crashReporter.Log($"[MainViewModel.PlaceHsfLatewarp] '{card.GameName}' — skipped: {why}");
                return;
            }
            if (HsfService.HasLatewarp(folder)) return; // already next to the game's DLSS (logged when it was placed)
            if (await App.Services.GetRequiredService<Reflex2WarpService>().EnsureLatewarpStagedAsync().ConfigureAwait(false) is { } error)
            {
                _crashReporter.Log($"[MainViewModel.PlaceHsfLatewarp] '{card.GameName}' — {error}");
                return;
            }
            var result = svc.PlaceLatewarp(installPath, folder);
            if (!result.StartsWith("placed", StringComparison.Ordinal))
                _crashReporter.Log($"[MainViewModel.PlaceHsfLatewarp] '{card.GameName}' — {result}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _crashReporter.Log($"[MainViewModel.PlaceHsfLatewarp] '{card.GameName}' — {ex.Message}");
        }
    }
}
