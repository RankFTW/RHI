// MainWindow.FooterWarning.cs — the anti-cheat line in the footer: about the open game when RHI knows it has anti-cheat
// (Steam's VAC flag, the manifest's anti-cheat list), else a general one.

using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    /// <summary>Called when a game is shown and when the page changes (Settings, About and Help get the general line).</summary>
    private void UpdateFooterWarning()
    {
        var card = ViewModel.CurrentPage == AppPage.GameView ? ViewModel.SelectedGame : null;
        bool known = card is { IsVacProtected: true } or { IsDxvkBlacklisted: true };
        FooterWarningText.Text = card?.IsVacProtected == true ? L("⚠ This game uses Valve Anti-Cheat (VAC). Mods can get you permanently banned.")
            : known ? L("⚠ This game is on RHI's anti-cheat list. Mods can get you banned.")
            : L("⚠ Mods can trigger anti-cheat and get you banned. Remove them before you play online.");
        FooterWarningText.Foreground = UIFactory.Brush(known ? ResourceKeys.AccentAmberBrush : ResourceKeys.AccentAmberDimBrush);
    }
}
