using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using RenoDXCommander.Models;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.ViewModels;

// Luma status, install state, and computed properties
public partial class GameCardViewModel
{
    // ── Luma computed properties ───────────────────────────────────────────────────

    public bool ExcludeFromUpdateAllLuma { get; set; }

    /// <summary>True when a matching Luma mod exists in the wiki.</summary>
    public bool IsLumaAvailable => LumaMod != null;

    /// <summary>Nexus Mods URL for this Luma mod, if available.</summary>
    public string? LumaNexusUrl => LumaMod?.NexusUrl;

    /// <summary>Discord URL for this Luma mod, if available.</summary>
    public string? LumaDiscordUrl => LumaMod?.DiscordUrl;

    /// <summary>True when this Luma mod is only available via Discord (no direct GitHub or Nexus download URL).</summary>
    public bool LumaIsDiscordOnly => LumaMod?.DiscordUrl != null && LumaMod?.DownloadUrl == null && LumaMod?.NexusUrl == null;

    /// <summary>True when this Luma mod is only available via an external page (Nexus or Discord, no direct GitHub download URL).</summary>
    public bool LumaIsExternalOnly => LumaMod?.DownloadUrl == null && (LumaMod?.NexusUrl != null || LumaMod?.DiscordUrl != null);

    /// <summary>True when the scraped Luma UE wiki entry shows HDR support for this game.</summary>
    public bool LumaHdrSupported { get; set; }
    /// <summary>True when the scraped Luma UE wiki entry shows DLSS/FSR support for this game.</summary>
    public bool LumaDlssFsrSupported { get; set; }

    // ── Luma badge + button visibility ─────────────────────────────────────────────
    public Visibility LumaBadgeVisibility => (LumaFeatureEnabled && IsLumaAvailable) ? Visibility.Visible : Visibility.Collapsed;
    public string LumaBadgeLabel => "Luma";
    public string LumaBadgeBackground => "#1A2030";
    public string LumaBadgeForeground => "#6B7A8E";
    public string LumaBadgeBorderBrush => "#283240";

    // EffectiveLumaMode: true when Luma feature is enabled and a Luma mod is available
    private bool EffectiveLumaMode => LumaFeatureEnabled && LumaMod != null;
    public Visibility LumaInstallVisibility => (EffectiveLumaMode && (LumaMod?.DownloadUrl != null || LumaMod?.NexusUrl != null || LumaMod?.DiscordUrl != null)
        && LumaStatus == GameStatus.NotInstalled) ? Visibility.Visible : Visibility.Collapsed;
    public Visibility LumaReinstallVisibility => (EffectiveLumaMode
        && (LumaStatus == GameStatus.Installed || LumaStatus == GameStatus.UpdateAvailable))
        ? Visibility.Visible : Visibility.Collapsed;
    public bool IsLumaNotInstalling => !IsLumaInstalling;
    public Visibility LumaProgressVisibility => IsLumaInstalling ? Visibility.Visible : Visibility.Collapsed;
    public Visibility LumaMessageVisibility => string.IsNullOrEmpty(LumaActionMessage) ? Visibility.Collapsed : Visibility.Visible;
    public string LumaActionLabel => IsLumaInstalling ? L("Installing...")
        : LumaStatus == GameStatus.UpdateAvailable ? L("⬆  Update Luma")
        : LumaStatus == GameStatus.Installed ? L("↺  Reinstall Luma")
        : LumaIsDiscordOnly ? L("Get on Discord")
        : LumaIsExternalOnly ? L("Get on Nexus Mods")
        : L("⬇  Install Luma");

    // Component table: Luma short status/action (consistent with RS/DC/RDX)
    public string LumaStatusText => IsLumaInstalling ? N("Installing…")
        : LumaStatus == GameStatus.UpdateAvailable ? N("Update")
        : LumaStatus == GameStatus.Installed
            ? (LumaRecord?.InstalledBuildNumber > 0 ? $"Build {LumaRecord.InstalledBuildNumber}" : N("Installed"))
        : N("Ready");
    /// <summary><see cref="LumaStatusText"/> as shown (it stays English for Copy Report and comparisons).</summary>
    public string LumaStatusDisplay =>
        !IsLumaInstalling && LumaStatus == GameStatus.Installed && LumaRecord?.InstalledBuildNumber > 0
            ? L("Build {0}", LumaRecord.InstalledBuildNumber)
            : L(LumaStatusText);
    public string LumaStatusColor => IsLumaInstalling ? "#D4A856"
        : LumaStatus == GameStatus.UpdateAvailable ? "#B898E8"
        : LumaStatus == GameStatus.Installed       ? "#5ECB7D"
        : "#A0AABB";
    public string LumaShortAction => IsLumaInstalling ? "…"
        : LumaStatus == GameStatus.UpdateAvailable ? L("⬆ Update")
        : LumaStatus == GameStatus.Installed       ? L("↺ Reinstall")
        : L("⬇ Install");

    public string LumaBtnBackground  => LumaStatus == GameStatus.UpdateAvailable ? "#201838" : "#182840";
    public string LumaBtnForeground  => LumaStatus == GameStatus.UpdateAvailable ? "#B898E8" : "#7AACDD";
    public string LumaBtnBorderBrush => LumaStatus == GameStatus.UpdateAvailable ? "#3A2860" : "#2A4468";

    public bool IsLumaInstalled => LumaStatus is GameStatus.Installed or GameStatus.UpdateAvailable;

    // RenoDX row: hidden only when IsExternalOnly (Luma condition removed — both rows always visible)
    public Visibility RenoDxRowVisibility => IsExternalOnly ? Visibility.Collapsed : Visibility.Visible;

    // ── Targeted notification: LumaStatus changed ─────────────────────────────────
    private void NotifyLumaStatusDependents()
    {
        OnPropertyChanged(nameof(LumaActionLabel));
        OnPropertyChanged(nameof(LumaInstallVisibility));
        OnPropertyChanged(nameof(LumaReinstallVisibility));
        OnPropertyChanged(nameof(LumaStatusText));
        OnPropertyChanged(nameof(LumaStatusColor));
        OnPropertyChanged(nameof(LumaShortAction));
        OnPropertyChanged(nameof(LumaBtnBackground));
        OnPropertyChanged(nameof(LumaBtnForeground));
        OnPropertyChanged(nameof(LumaBtnBorderBrush));
        OnPropertyChanged(nameof(IsLumaInstalled));
        OnPropertyChanged(nameof(CardLumaStatusDot));
        OnPropertyChanged(nameof(CardLumaInstallEnabled));
        // Update badge
        OnPropertyChanged(nameof(UpdateBadgeVisibility));
        // Managed state
        OnPropertyChanged(nameof(IsManaged));
        OnPropertyChanged(nameof(SidebarItemForeground));
        // Card grid
        OnPropertyChanged(nameof(CardPrimaryActionLabel));
        // Author badge — may switch from RenoDX author to Luma author on install
        OnPropertyChanged(nameof(AuthorList));
        OnPropertyChanged(nameof(HasAuthors));
    }

    // ── Targeted notification: IsLumaInstalling changed ───────────────────────────
    private void NotifyIsLumaInstallingDependents()
    {
        OnPropertyChanged(nameof(LumaActionLabel));
        OnPropertyChanged(nameof(IsLumaNotInstalling));
        OnPropertyChanged(nameof(LumaProgressVisibility));
        OnPropertyChanged(nameof(LumaStatusText));
        OnPropertyChanged(nameof(LumaStatusColor));
        OnPropertyChanged(nameof(LumaShortAction));
        OnPropertyChanged(nameof(CardLumaStatusDot));
        OnPropertyChanged(nameof(CardLumaInstallEnabled));
        // Card grid
        OnPropertyChanged(nameof(CardPrimaryActionLabel));
        OnPropertyChanged(nameof(CanCardInstall));
    }

    // ── Targeted notification: LumaFeatureEnabled changed ─────────────────────────
    private void NotifyLumaFeatureEnabledDependents()
    {
        // All Luma-related visibility properties
        OnPropertyChanged(nameof(LumaBadgeVisibility));
        OnPropertyChanged(nameof(LumaInstallVisibility));
        OnPropertyChanged(nameof(LumaReinstallVisibility));
        OnPropertyChanged(nameof(CardLumaVisible));
        OnPropertyChanged(nameof(R7bLumaSwitchVisibility));
        OnPropertyChanged(nameof(R7bLumaSwitchCornerRadius));
        OnPropertyChanged(nameof(R7bLumaSwitchBorderThickness));
        OnPropertyChanged(nameof(R7bLumaSwitchMargin));
        OnPropertyChanged(nameof(R7bInstallCornerRadius));
        OnPropertyChanged(nameof(R7bInstallBorderThickness));
        OnPropertyChanged(nameof(R7bInstallMargin));
        // Row visibility
        OnPropertyChanged(nameof(RenoDxRowVisibility));
        OnPropertyChanged(nameof(ReShadeRowVisibility));
        // Combined card
        OnPropertyChanged(nameof(CombinedRowVisibility));
        OnPropertyChanged(nameof(ComponentExpandVisibility));
        // Visibility
        OnPropertyChanged(nameof(ExternalBtnVisibility));
        OnPropertyChanged(nameof(InstalledFileLabelVisible));
        OnPropertyChanged(nameof(NoModVisibility));
        OnPropertyChanged(nameof(SwitchToLumaVisibility));
        // Wiki status (hidden in Luma mode)
        OnPropertyChanged(nameof(WikiStatusIcon));
        OnPropertyChanged(nameof(WikiStatusIconVisible));
        // Card grid
        OnPropertyChanged(nameof(CardPrimaryActionLabel));
        OnPropertyChanged(nameof(HasExtraLinks));
        OnPropertyChanged(nameof(ExtraLinkVisibility));
    }

    // ── Targeted notification: IsLumaMode changed ─────────────────────────────────
    private void NotifyIsLumaModeDependents()
    {
        // Luma badge styling
        OnPropertyChanged(nameof(LumaBadgeLabel));
        OnPropertyChanged(nameof(LumaBadgeBackground));
        OnPropertyChanged(nameof(LumaBadgeForeground));
        OnPropertyChanged(nameof(LumaBadgeBorderBrush));
        // Luma visibility
        OnPropertyChanged(nameof(LumaInstallVisibility));
        OnPropertyChanged(nameof(LumaReinstallVisibility));
        OnPropertyChanged(nameof(CardLumaVisible));
        // Row visibility
        OnPropertyChanged(nameof(RenoDxRowVisibility));
        OnPropertyChanged(nameof(ReShadeRowVisibility));
        // Combined card
        OnPropertyChanged(nameof(CombinedRowVisibility));
        OnPropertyChanged(nameof(ComponentExpandVisibility));
        // Visibility
        OnPropertyChanged(nameof(ExternalBtnVisibility));
        OnPropertyChanged(nameof(InstalledFileLabelVisible));
        OnPropertyChanged(nameof(NoModVisibility));
        OnPropertyChanged(nameof(SwitchToLumaVisibility));
        // Wiki status (hidden in Luma mode)
        OnPropertyChanged(nameof(WikiStatusIcon));
        OnPropertyChanged(nameof(WikiStatusIconVisible));
        // Card grid
        OnPropertyChanged(nameof(CardPrimaryActionLabel));
        OnPropertyChanged(nameof(HasExtraLinks));
        OnPropertyChanged(nameof(ExtraLinkVisibility));
        // Author badge (switches between RenoDX and Luma author)
        OnPropertyChanged(nameof(AuthorList));
        OnPropertyChanged(nameof(HasAuthors));
    }

    partial void OnLumaStatusChanged(GameStatus value) => NotifyLumaStatusDependents();
    partial void OnIsLumaInstallingChanged(bool value) => NotifyIsLumaInstallingDependents();
    partial void OnLumaFeatureEnabledChanged(bool value) => NotifyLumaFeatureEnabledDependents();
    partial void OnIsLumaModeChanged(bool value) => NotifyIsLumaModeDependents();
    partial void OnLumaActionMessageChanged(string value) => OnPropertyChanged(nameof(LumaMessageVisibility));
}
