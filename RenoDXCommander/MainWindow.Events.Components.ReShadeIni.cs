// MainWindow.Events.Components.ReShadeIni.cs -- the ReShade ⚙'s Select ReShade.ini: replaces the game's ReShade.ini with
// one of the user's own (Services/ReShadeIniLibrary.cs).

using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    /// <summary>Lets the user pick a file and puts it in the game. File = the one deployed (null = cancelled or failed).</summary>
    private async Task<(string? File, string? Error)> PickReShadeIniAsync(GameCardViewModel card)
    {
        var file = await PresetPopupHelper.ShowReShadeIniAsync(Content.XamlRoot);
        if (file == null) return (null, null);
        var error = await DeployReShadeIniAsync(card, file);
        // In the Classic layout the ⚙ is closed at this point, so the status bar tells
        ShowStatusBarMessage(error ?? L("{0} is now this game's ReShade.ini.", file), TimeSpan.FromSeconds(8));
        return (error == null ? file : null, error);
    }

    /// <summary>Null = done, else why not.</summary>
    private async Task<string?> DeployReShadeIniAsync(GameCardViewModel card, string file)
    {
        // ReShade writes its settings when the game closes, which would undo this
        if (card.IsRunning) return L("Close the game first: ReShade saves its settings when the game closes.");
        var folder = card.InstallPath;
        if (string.IsNullOrEmpty(folder)) return L("The game's folder wasn't found.");
        bool vulkan = card.RequiresVulkanInstall;
        try
        {
            return await Task.Run(() =>
            {
                if (AuxInstallService.HasBridgeReShade(folder)) return AuxInstallService.BridgeReShadeMessage;
                ReShadeIniLibrary.Deploy(file, folder);
                if (vulkan) VulkanFootprintService.Create(folder); // as Deploy ReShade.ini does
                return null;
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[MainWindow.DeployReShadeIniAsync] '{file}' for '{card.GameName}' — {ex.Message}");
            return L("Couldn't replace ReShade.ini: {0}", ex.Message);
        }
    }

    /// <summary>The keys in a reshade.ini, or the given ones where it has none.</summary>
    private static (string Overlay, string Screenshot) ReadReShadeHotkeys(string iniPath, string overlay, string screenshot)
    {
        try
        {
            if (AuxInstallService.ParseIni(File.ReadAllLines(iniPath)).TryGetValue("INPUT", out var input))
            {
                if (input.TryGetValue("KeyOverlay", out var key) && !string.IsNullOrWhiteSpace(key)) overlay = key;
                if (input.TryGetValue("KeyScreenshot", out var shot) && !string.IsNullOrWhiteSpace(shot)) screenshot = shot;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[MainWindow.ReadReShadeHotkeys] {iniPath} — {ex.Message}");
        }
        return (overlay, screenshot);
    }
}
