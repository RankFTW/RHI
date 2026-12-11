// MainWindow.Control.Driver.cs -- driver-settings' Multi Frame Generation details (frame count, dynamic maximum and
// target) and resetting a game's NVIDIA profile, through the same DlssPresetService calls as the game page.

using System.Text.Json.Nodes;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    /// <summary>Writes the MFG settings. A mode change clears what the other modes use, as the dialog does. NVAPI: background thread.</summary>
    private static List<string> ApplyMfgChange(DlssPresetService svc, string game, string path, ControlCommands.MfgChange change, uint currentMode)
    {
        var failed = new List<string>();
        void Step(string name, bool ok) { if (!ok) failed.Add(name); }
        if (change.Mode is { } mode)
        {
            Step("fgMode", svc.SetMfgMode(game, path, mode));
            if (mode != currentMode)
            {
                // Deleting a value that isn't there reports false: nothing to worry about
                if (mode != ControlCommands.MfgFixed) svc.SetMfgGenerationFactor(game, path, 0);
                svc.DeleteMfgDynamicMaxCount(game, path);
                svc.DeleteMfgDynamicTargetFps(game, path);
            }
        }
        if (change.Count is { } count) Step("fgCount", svc.SetMfgGenerationFactor(game, path, count));
        if (change.Max is { } max)
        {
            if (max == 0) svc.DeleteMfgDynamicMaxCount(game, path);
            else Step("fgMax", svc.SetMfgDynamicMaxCount(game, path, max));
        }
        if (change.Target is { } target)
        {
            if (target == 0) svc.DeleteMfgDynamicTargetFps(game, path);
            else Step("fgTarget", svc.SetMfgDynamicTargetFps(game, path, target));
        }
        CrashReporter.Log($"[MainWindow.Control.DriverSettings] '{game}' MFG mode={change.Mode} count={change.Count} max={change.Max} target={change.Target}"
                          + (failed.Count > 0 ? $" — failed: {string.Join(", ", failed)}" : ""));
        return failed;
    }

    private static void AddMfgResult(JsonObject result, DlssPresetService svc, string game, string path)
    {
        result["fgCount"] = ControlCommands.MfgMultiplierName(svc.GetMfgGenerationFactor(game, path), "App-controlled");
        result["fgMax"] = ControlCommands.MfgMultiplierName(svc.GetMfgDynamicMaxCount(game, path), "Follow global");
        result["fgTarget"] = ControlCommands.MfgTargetName(svc.GetMfgDynamicTargetFps(game, path));
    }

    /// <summary>Puts a game's NVIDIA profile back to NVIDIA's defaults (the profile only, not the game's DLSS files).</summary>
    private async Task<ControlReply> ResetDriverProfileForControlAsync(GameCardViewModel card, bool force)
    {
        if (!VulkanLayerService.IsRunningAsAdmin())
            return ControlErrors.Refused("Resetting a game's NVIDIA profile needs RHI in Admin Mode.", "Settings › General › Admin Mode.");
        if (!force)
            return ControlErrors.NeedsConfirmation("profile_reset",
                $"This puts {card.GameName}'s NVIDIA profile back to NVIDIA's defaults: DLSS presets, render scale, frame generation, frame cap and driver overrides. It can't be undone.");
        return await RunGatedControlChangeAsync($"driver-settings reset {card.GameName}", async () =>
        {
            var (name, path) = (card.GameName, card.InstallPath ?? "");
            bool ok = await Task.Run(() => _dlssPresetService.RestoreProfileDefaults(name, path));
            if (!ok)
                return ControlErrors.Failed($"{name}'s NVIDIA profile wasn't reset.", "The game may have no NVIDIA profile yet, so there's nothing to reset; RHI's log shows why.");
            if (ReferenceEquals(ViewModel.SelectedGame, card)) BuildOverridesPanel(card);
            return ControlReply.Success(new JsonObject
            {
                ["game"] = name,
                ["reset"] = true,
                ["note"] = "Only the NVIDIA profile was reset. 'dlss restore' puts the game's original DLSS / Streamline files back.",
            });
        });
    }
}
