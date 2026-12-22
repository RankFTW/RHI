// DetailPanelBuilder.Extras.MfgUnlockFrameWarp.cs — MFG Unlock ⚙ › Frame Warp (mod 1.13.0+, WIP): the switch for NVIDIA
// Reflex 2 Frame Warp, which also brings the nvngx_latewarp.dll the mod needs (MainViewModel.MfgFrameWarp.cs). The other
// [FrameWarp] settings are in the mod's panel (Latency page).

using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public partial class DetailPanelBuilder
{
    private void AddMfgUnlockFrameWarpSection(CogDialog cog, GameCardViewModel card)
    {
        var vm = _window.ViewModel;
        var installPath = card.InstallPath ?? "";
        cog.AddSection("Frame Warp");
        cog.AddIntro(L("NVIDIA Reflex 2 Frame Warp turns each frame to where your mouse has moved the camera, just before it's shown, so aiming feels quicker. "
            + "Its author calls it a work in progress: edges can smear in quick turns, and not every game works."));
        if (string.IsNullOrEmpty(installPath)) return;
        if (vm.MfgFrameWarpBlock(card) is { } block) { cog.AddNote(block); return; }
        if (!card.MfgAdaInstalled) { cog.AddNote(L("Install MFG Unlock first to use Frame Warp.")); return; }

        bool enabled = MfgUnlockLatewarp.IsEnabled(installPath);
        bool present = MfgUnlockLatewarp.Find(installPath) != null;
        // On in the ini but the DLL is gone: show Off, so On brings it back
        bool on = enabled && present;
        if (enabled && !present)
            cog.AddWarning(L("Frame Warp is on in MFGAdaUnlock.ini, but nvngx_latewarp.dll is missing, so it can't run. Choose On to add it."));

        bool suppress = false;
        ComboBox? combo = null;

        async Task ApplyAsync(bool enable)
        {
            if (combo != null) combo.IsEnabled = false;
            string? error;
            try
            {
                if (enable) cog.SetStatus(L("Downloading..."));
                error = await vm.SetMfgFrameWarpAsync(card, enable);
            }
            catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or TaskCanceledException)
            {
                CrashReporter.Log($"[MfgAdaCog] Frame Warp change failed — {ex.Message}");
                error = L("Couldn't change Frame Warp: {0}", ex.Message);
            }
            if (error == null) on = enable;
            if (combo != null)
            {
                suppress = true;
                combo.SelectedIndex = on ? 1 : 0;
                suppress = false;
                combo.IsEnabled = true;
            }
            if (error != null) cog.SetError(error);
            else cog.SetSuccess(enable ? L("Frame Warp is on. It starts with the game.") : L("Frame Warp is off."));
        }

        combo = cog.AddCombo("Frame Warp",
            L("On also adds NVIDIA's nvngx_latewarp.dll next to MFG Unlock; Off takes it away again. Needs a DirectX 12 game with DLSS that uses Streamline, DLSS turned on, and a mouse. "
            + "Its other settings are on the Latency page of the mod's panel in the ReShade overlay."),
            new[] { L("Off"), L("On (experimental)") }, on ? 1 : 0, i =>
            {
                if (suppress || (i == 1) == on) return true;
                _ = ApplyAsync(i == 1);
                return true;
            });

        var others = new List<string>();
        if (Reflex2WarpService.IsInstalledIn(installPath)) others.Add("Reflex2Warp");
        if (FrameWarpService.IsInstalledIn(installPath)) others.Add("FrameWarp");
        if (others.Count > 0)
            cog.AddWarning(L("{0} is also installed in this game and does the same job. Use one or the other.", string.Join(L(" and "), others)));
    }
}
