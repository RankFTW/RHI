// MainWindow.FooterWarning.cs — the anti-cheat line in the footer: about the open game when RHI knows it has anti-cheat
// (Steam's VAC flag, Easy Anti-Cheat / BattlEye files, the manifest's anti-cheat list), else a general one.

using static RenoDXCommander.Services.Localization;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    /// <summary>Called when a game is shown and when the page changes (Settings, About and Help get the general line).</summary>
    private void UpdateFooterWarning()
    {
        var card = ViewModel.CurrentPage == AppPage.GameView ? ViewModel.SelectedGame : null;
        var found = card == null ? null : AntiCheatDetector.Known(card.InstallPath, ViewModel.StoreFolderOf(card));
        string? own = card switch
        {
            null => null,
            { IsVacProtected: true } => L("⚠ This game uses Valve Anti-Cheat (VAC). Mods can get you permanently banned."),
            _ when found is { Count: > 0 } => L("⚠ This game comes with {0}. Mods can get you banned if you play online.", string.Join(", ", found)),
            { IsDxvkBlacklisted: true } => L("⚠ This game is on RHI's anti-cheat list. Mods can get you banned."),
            _ => null,
        };
        FooterWarningText.Text = own ?? L("⚠ Mods can trigger anti-cheat and get you banned. Remove them before you play online.");
        FooterWarningText.Foreground = UIFactory.Brush(own != null ? ResourceKeys.AccentAmberBrush : ResourceKeys.AccentAmberDimBrush);

        if (card != null && found == null && !string.IsNullOrEmpty(card.InstallPath))
            FindAntiCheatAsync(card).SafeFireAndForget("MainWindow.FindAntiCheat");
    }

    private async Task FindAntiCheatAsync(GameCardViewModel card)
    {
        var found = await FindAntiCheatFilesAsync(card);
        if (found.Count > 0 && !IsShuttingDown && ReferenceEquals(ViewModel.SelectedGame, card)) UpdateFooterWarning();
    }

    private Task<IReadOnlyList<string>> FindAntiCheatFilesAsync(GameCardViewModel card)
    {
        var storeFolder = ViewModel.StoreFolderOf(card);
        return Task.Run(() => AntiCheatDetector.Find(card.InstallPath, storeFolder));
    }
}
