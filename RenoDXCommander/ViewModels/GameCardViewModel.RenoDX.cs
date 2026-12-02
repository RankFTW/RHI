using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using RenoDXCommander.Models;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.ViewModels;

// RenoDX status, install state, and computed properties
public partial class GameCardViewModel
{
    // ── RenoDX computed properties ────────────────────────────────────────────────

    public string InstallActionLabel
    {
        get
        {
            if (IsInstalling) return L("Installing...");
            if (IsRtxHdrEnabled) return L("Configure RTX HDR");
            if (IsAutoHdrEnabled) return L("Configure Auto HDR");
            if (!IsRsInstalled && !ExcludeFromUpdateAllReShade && Mod?.SnapshotUrl != null && !IsExternalOnly)
                return L("⚠  ReShade required");
            // No mod available and nothing manually installed
            if (Mod?.SnapshotUrl == null && !IsExternalOnly && string.IsNullOrEmpty(InstalledAddonFileName))
                return L("No RenoDX mod available");
            var name = UseUeExtended ? "UE-Extended" : "RenoDX";
            return Status == GameStatus.UpdateAvailable ? L("⬆  Update {0}", name)
                 : Status == GameStatus.Installed       ? L("↺  Reinstall {0}", name)
                 : L("⬇  Install {0}", name);
        }
    }

    public bool CanInstall => IsRtxHdrEnabled || IsAutoHdrEnabled || (Mod?.SnapshotUrl != null && !IsInstalling && !IsExternalOnly && (IsRsInstalled || ExcludeFromUpdateAllReShade));

    public string GenericModLabel => IsGenericMod
        ? (EngineHint.Contains("Unity")
           ? L("Generic Unity")
           : (IsNativeHdrGame ? L("UE Extended Native HDR")
              : (IsManifestUeExtended || UseUeExtended) ? L("UE Extended")
              : L("Generic UE")))
        : "";

    // Update button colours — purple when an update is available, normal blue otherwise
    public string InstallBtnBackground  => Status == GameStatus.UpdateAvailable ? "#201838" : "#182840";
    public string InstallBtnForeground  => Status == GameStatus.UpdateAvailable ? "#B898E8" : "#7AACDD";
    public string InstallBtnBorderBrush => Status == GameStatus.UpdateAvailable ? "#3A2860" : "#2A4468";

    // UE-Extended toggle label and styling
    public string UeExtendedLabel      => UseUeExtended ? L("⚡ UE Extended") : L("⚡ Standard UE");
    public string UeExtendedBackground => UseUeExtended ? "#201838" : "#1E242C";
    public string UeExtendedForeground => UseUeExtended ? "#B898E8" : "#6B7A8E";
    public string UeExtendedBorderBrush => UseUeExtended ? "#3A2860" : "#283240";
    // Visible on all UE cards — not legacy, not native HDR
    public Visibility UeExtendedToggleVisibility =>
        (EngineHint.Contains("Unreal") && !EngineHint.Contains("Legacy")
         && !IsNativeHdrGame)
            ? Visibility.Visible : Visibility.Collapsed;

    // ── Combined status for simplified card ──────────────────────────────────────

    private bool AnyInstalling => IsInstalling || RsIsInstalling;

    /// <summary>Status dot: 🟢 all installed, 🟠 update available, ⚪ not installed.</summary>
    public string CombinedStatusDot => AnyUpdateAvailable ? "🟠"
        : (Status == GameStatus.Installed && !AnyUpdateAvailable) ? "🟢" : "⚪";

    /// <summary>Label for the primary combined action button.</summary>
    public string CombinedActionLabel
    {
        get
        {
            if (AnyInstalling) return L("Installing…");
            if (IsExternalOnly)
            {
                // External-only: no RenoDX to install, only ReShade
                if (RsStatus == GameStatus.UpdateAvailable) return L("⬆  Update ReShade");
                if (RsStatus == GameStatus.Installed) return L("↺  Reinstall ReShade");
                return L("⬇  Install ReShade");
            }
            if (AnyUpdateAvailable) return L("⬆  Update All");
            if (Status == GameStatus.Installed) return L("↺  Reinstall All");
            return L("⬇  Install All");
        }
    }

    /// <summary>Can the combined button be clicked?</summary>
    public bool CanCombinedInstall => !AnyInstalling;

    /// <summary>Background for combined button — purple when update, blue otherwise.</summary>
    public string CombinedBtnBackground  => AnyUpdateAvailable ? "#201838" : "#182840";
    public string CombinedBtnForeground  => AnyUpdateAvailable ? "#B898E8" : "#7AACDD";
    public string CombinedBtnBorderBrush => AnyUpdateAvailable ? "#3A2860" : "#2A4468";

    /// <summary>Visibility for the combined action row (non-Luma, non-external, has mod).</summary>
    public Visibility CombinedRowVisibility => ((!IsExternalOnly && Mod?.SnapshotUrl != null || IsExternalOnly)
        && !EffectiveLumaMode && Is32BitUeWipVisibility == Visibility.Collapsed)
        ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Visibility for the expand/collapse chevron on the combined row.</summary>
    public Visibility ComponentExpandVisibility => CombinedRowVisibility;

    /// <summary>Chevron corner radius — rounded right when delete button is hidden.</summary>
    public string ChevronCornerRadius => ReinstallRowVisibility == Visibility.Visible ? "0" : "0,10,10,0";
    /// <summary>Chevron border — full right border when it's the last button.</summary>
    public string ChevronBorderThickness => ReinstallRowVisibility == Visibility.Visible ? "1,1,0,1" : "1";

    // ── Component table: RDX short status text + short action labels ─────────────
    public string RdxStatusText => IsInstalling ? N("Installing…")
        : Status == GameStatus.UpdateAvailable ? (RdxInstalledVersion ?? N("Update"))
        : Status == GameStatus.Installed       ? (RdxInstalledVersion ?? N("Installed"))
        : HdrToggleName != null                ? $"{HdrToggleName} on"
        : Mod?.SnapshotUrl != null             ? N("Ready") : "—";
    /// <summary><see cref="RdxStatusText"/> as shown (it stays English for Copy Report and comparisons).</summary>
    public string RdxStatusDisplay =>
        !IsInstalling && Status is not (GameStatus.UpdateAvailable or GameStatus.Installed) && HdrToggleName != null
            ? L("{0} on", HdrToggleName)
            : L(RdxStatusText);
    public string RdxStatusColor => IsInstalling ? "#D4A856"
        : Status == GameStatus.UpdateAvailable ? "#B898E8"
        : Status == GameStatus.Installed       ? "#5ECB7D"
        : HdrToggleName != null                ? "#5ECB7D"
        : Mod?.SnapshotUrl != null             ? "#A0AABB" : "#404858";

    /// <summary>
    /// "RTX HDR" / "Auto HDR" when one of them gives this game its HDR instead of a RenoDX mod
    /// (both are set on the RenoDX row), else null. A mod installed alongside still shows the mod.
    /// </summary>
    public string? HdrToggleName => IsRtxHdrEnabled ? "RTX HDR" : IsAutoHdrEnabled ? "Auto HDR" : null;

    partial void OnIsRtxHdrEnabledChanged(bool value) => NotifyHdrToggle();
    partial void OnIsAutoHdrEnabledChanged(bool value) => NotifyHdrToggle();
    private void NotifyHdrToggle()
    {
        OnPropertyChanged(nameof(HdrToggleName));
        OnPropertyChanged(nameof(RdxStatusText));
        OnPropertyChanged(nameof(RdxStatusColor));
    }
    public string RdxShortAction => IsInstalling ? "…"
        : Status == GameStatus.UpdateAvailable ? L("⬆ Update")
        : Status == GameStatus.Installed       ? L("↺ Reinstall")
        : L("⬇ Install");

    // Negated installing flag — used for IsEnabled bindings to avoid converter in DataTemplate
    public bool IsNotInstalling => !IsInstalling;

    // ── Dynamic corner radius for Row 7b install buttons ─────────────────────────
    private bool HasR7bRightButtons => R7bLumaSwitchVisibility == Visibility.Visible || UeExtendedToggleVisibility == Visibility.Visible;
    public string R7bInstallCornerRadius     => HasR7bRightButtons ? "10,0,0,10" : "10";
    public string R7bInstallBorderThickness  => HasR7bRightButtons ? "1,1,0,1"   : "1";
    public string R7bInstallMargin           => HasR7bRightButtons ? "0,0,1,0"   : "0";
    // Row 7b: Luma switch button — visible when game supports both RenoDX and Luma
    public Visibility R7bLumaSwitchVisibility     => (LumaFeatureEnabled && IsLumaAvailable) ? Visibility.Visible : Visibility.Collapsed;
    public string R7bLumaSwitchCornerRadius       => UeExtendedToggleVisibility == Visibility.Visible ? "0" : "0,10,10,0";
    public string R7bLumaSwitchBorderThickness    => UeExtendedToggleVisibility == Visibility.Visible ? "0,1,0,1" : "0,1,1,1";
    public string R7bLumaSwitchMargin             => UeExtendedToggleVisibility == Visibility.Visible ? "0,0,1,0" : "0";

    /// <summary>True when any component (RenoDX, ReShade, Luma, DC) is installed or has an update.</summary>
    public bool IsManaged =>
        Status is GameStatus.Installed or GameStatus.UpdateAvailable ||
        RsStatus is GameStatus.Installed or GameStatus.UpdateAvailable ||
        LumaStatus is GameStatus.Installed or GameStatus.UpdateAvailable ||
        DcStatus is GameStatus.Installed or GameStatus.UpdateAvailable;

    // ── Per-component installed state (card install flyout uninstall visibility) ──
    public bool IsRdxInstalled  => Status is GameStatus.Installed or GameStatus.UpdateAvailable;

    // ── External link label: "Update" when Nexus update available, "Redownload" when installed ──
    public string ExternalDisplayLabel =>
        Status == GameStatus.UpdateAvailable && IsRdxInstalled
            ? L("⬆  Update RenoDX")
            : IsRdxInstalled && !string.IsNullOrEmpty(ExternalLabel)
                ? "↺  " + ShownExternalLabel(ExternalLabel, redownload: true)
                : "⬇  " + ShownExternalLabel(ExternalLabel, redownload: false);

    /// <summary>
    /// ExternalLabel is a value (RHI's two built-in labels in English, or a manifest label): RHI's own are shown
    /// translated; a manifest label stays as written (with the old English "Redownload" rewrite).
    /// </summary>
    private static string ShownExternalLabel(string? label, bool redownload) => label switch
    {
        "Download from Nexus Mods" => redownload ? L("Redownload from Nexus Mods") : L("Download from Nexus Mods"),
        "Download from Discord"    => redownload ? L("Redownload from Discord")    : L("Download from Discord"),
        null                       => "",
        _                          => redownload ? label.Replace("Download", "Redownload") : label,
    };

    // Compact list item highlight — purple when any component has an update available
    private bool AnyUpdateAvailable => Status == GameStatus.UpdateAvailable
                                    || RsStatus == GameStatus.UpdateAvailable;

    // ── Targeted notification: Status changed ─────────────────────────────────────
    private void NotifyStatusDependents()
    {
        OnPropertyChanged(nameof(InstallActionLabel));
        OnPropertyChanged(nameof(CanInstall));
        // GenericModLabel removed — it depends on IsGenericMod/EngineHint/UseUeExtended, not Status
        OnPropertyChanged(nameof(InstallBtnBackground));
        OnPropertyChanged(nameof(InstallBtnForeground));
        OnPropertyChanged(nameof(InstallBtnBorderBrush));
        OnPropertyChanged(nameof(InstallOnlyBtnVisibility));
        OnPropertyChanged(nameof(ReinstallRowVisibility));
        OnPropertyChanged(nameof(IsNotInstalling));
        OnPropertyChanged(nameof(IsRdxInstalled));
        OnPropertyChanged(nameof(ExternalDisplayLabel));
        OnPropertyChanged(nameof(RdxStatusText));
        OnPropertyChanged(nameof(RdxStatusColor));
        OnPropertyChanged(nameof(RdxShortAction));
        OnPropertyChanged(nameof(CardRdxStatusDot));
        OnPropertyChanged(nameof(CardRdxInstallEnabled));
        OnPropertyChanged(nameof(UpdateBadgeVisibility));
        // Combined card
        OnPropertyChanged(nameof(CombinedStatusDot));
        OnPropertyChanged(nameof(CombinedActionLabel));
        OnPropertyChanged(nameof(CanCombinedInstall));
        OnPropertyChanged(nameof(CombinedBtnBackground));
        OnPropertyChanged(nameof(CombinedBtnForeground));
        OnPropertyChanged(nameof(CombinedBtnBorderBrush));
        OnPropertyChanged(nameof(CombinedRowVisibility));
        OnPropertyChanged(nameof(ComponentExpandVisibility));
        OnPropertyChanged(nameof(ChevronCornerRadius));
        OnPropertyChanged(nameof(ChevronBorderThickness));
        OnPropertyChanged(nameof(R7bInstallCornerRadius));
        OnPropertyChanged(nameof(R7bInstallBorderThickness));
        OnPropertyChanged(nameof(R7bInstallMargin));
        // Managed state
        OnPropertyChanged(nameof(IsManaged));
        OnPropertyChanged(nameof(SidebarItemForeground));
        // Card grid
        OnPropertyChanged(nameof(CardPrimaryActionLabel));
        OnPropertyChanged(nameof(CanCardInstall));
        // Visibility
        OnPropertyChanged(nameof(ExternalBtnVisibility));
        OnPropertyChanged(nameof(NoModVisibility));
        OnPropertyChanged(nameof(SwitchToLumaVisibility));
    }

    // ── Targeted notification: IsInstalling changed ───────────────────────────────
    private void NotifyIsInstallingDependents()
    {
        OnPropertyChanged(nameof(InstallActionLabel));
        OnPropertyChanged(nameof(CanInstall));
        OnPropertyChanged(nameof(IsNotInstalling));
        OnPropertyChanged(nameof(ProgressVisibility));
        OnPropertyChanged(nameof(CardRdxStatusDot));
        OnPropertyChanged(nameof(CardRdxInstallEnabled));
        OnPropertyChanged(nameof(RdxStatusText));
        OnPropertyChanged(nameof(RdxStatusColor));
        OnPropertyChanged(nameof(RdxShortAction));
        // Combined card
        OnPropertyChanged(nameof(CombinedActionLabel));
        OnPropertyChanged(nameof(CanCombinedInstall));
        // Card grid
        OnPropertyChanged(nameof(CardPrimaryActionLabel));
        OnPropertyChanged(nameof(CanCardInstall));
    }

    partial void OnStatusChanged(GameStatus value) => NotifyStatusDependents();
    partial void OnIsInstallingChanged(bool value) => NotifyIsInstallingDependents();
    partial void OnInstalledAddonFileNameChanged(string? value)
    {
        OnPropertyChanged(nameof(InstalledFileLabel));
        OnPropertyChanged(nameof(InstalledFileLabelVisible));
        OnPropertyChanged(nameof(NoModVisibility));
        OnPropertyChanged(nameof(SwitchToLumaVisibility));
    }
    partial void OnRdxInstalledVersionChanged(string? value)
    {
        OnPropertyChanged(nameof(RdxStatusText));
    }
    partial void OnActionMessageChanged(string value) => OnPropertyChanged(nameof(MessageVisibility));
    partial void OnUseUeExtendedChanged(bool value)
    {
        OnPropertyChanged(nameof(GenericModLabel));
        OnPropertyChanged(nameof(InstallActionLabel));
    }
}
