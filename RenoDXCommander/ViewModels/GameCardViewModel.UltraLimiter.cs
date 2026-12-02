using Microsoft.UI.Xaml;
using RenoDXCommander.Models;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.ViewModels;

// ReLimiter status, install state, and computed properties
public partial class GameCardViewModel
{
    // ── UL computed properties ─────────────────────────────────────────────────────

    /// <summary>Per-component status dot for ReLimiter.</summary>
    public string UlStatusDot => UlStatus == GameStatus.UpdateAvailable ? "🟢"
        : UlStatus == GameStatus.Installed ? "🟢" : "⚪";

    public string UlActionLabel => UlIsInstalling ? L("Installing...")
        : (!IsRsInstalled && !ExcludeFromUpdateAllReShade) ? L("⚠  ReShade required")
        : UlStatus == GameStatus.UpdateAvailable ? L("⬆  Update ReLimiter")
        : UlStatus == GameStatus.Installed ? L("↺  Reinstall ReLimiter")
        : L("⬇  Install ReLimiter");

    public string UlBtnBackground  => UlStatus == GameStatus.UpdateAvailable ? "#201838" : "#182840";
    public string UlBtnForeground  => UlStatus == GameStatus.UpdateAvailable ? "#B898E8" : "#7AACDD";
    public string UlBtnBorderBrush => UlStatus == GameStatus.UpdateAvailable ? "#3A2860" : "#2A4468";

    public Visibility UlProgressVisibility => UlIsInstalling ? Visibility.Visible : Visibility.Collapsed;
    public Visibility UlMessageVisibility  => string.IsNullOrEmpty(UlActionMessage) ? Visibility.Collapsed : Visibility.Visible;
    public Visibility UlDeleteVisibility   => UlStatus == GameStatus.Installed || UlStatus == GameStatus.UpdateAvailable ? Visibility.Visible : Visibility.Collapsed;

    public string UlStatusText => UlIsInstalling ? N("Installing…")
        : UlStatus == GameStatus.UpdateAvailable ? N("Update")
        : UlStatus == GameStatus.Installed ? (UlInstalledVersion ?? N("Installed"))
        : N("Ready");
    public string UlStatusColor => UlIsInstalling ? "#D4A856"
        : UlStatus == GameStatus.UpdateAvailable ? "#B898E8"
        : UlStatus == GameStatus.Installed ? "#5ECB7D"
        : "#A0AABB";
    public string UlShortAction => UlIsInstalling ? "…"
        : UlStatus == GameStatus.UpdateAvailable ? L("⬆ Update")
        : UlStatus == GameStatus.Installed ? L("↺ Reinstall")
        : L("⬇ Install");

    public bool IsUlNotInstalling => !UlIsInstalling;
    public bool IsUlInstalled => UlStatus == GameStatus.Installed || UlStatus == GameStatus.UpdateAvailable;

    // Cached INI existence (populated by RefreshBackupState, called from background threads)
    private bool _ulIniExists;

    /// <summary>True when relimiter.ini is present in the inis folder — enables the 📋 button.</summary>
    public bool UlIniExists => _ulIniExists;

    // ── Card grid properties ──────────────────────────────────────────────────────
    public string CardUlStatusDot => UlIsInstalling ? "#2196F3"
        : UlStatus == GameStatus.UpdateAvailable ? "#4CAF50"
        : UlStatus == GameStatus.Installed ? "#4CAF50" : "#5A6880";
    public bool CardUlInstallEnabled => !UlIsInstalling && (IsRsInstalled || ExcludeFromUpdateAllReShade);

    /// <summary>UL install button disabled when installing, when DC is installed (mutual exclusion), when normal ReShade is active, or when ReShade is not installed.</summary>
    public bool UlInstallEnabled => !UlIsInstalling && !IsDcInstalled && !UseNormalReShade && (IsRsInstalled || ExcludeFromUpdateAllReShade);

    /// <summary>
    /// ReLimiter row is always visible (available in both standard and Luma modes).
    /// </summary>
    public Visibility UlRowVisibility => Visibility.Visible;

    // ── Targeted notification: UlStatus changed ───────────────────────────────────
    private void NotifyUlStatusDependents()
    {
        OnPropertyChanged(nameof(UlStatusDot));
        OnPropertyChanged(nameof(UlActionLabel));
        OnPropertyChanged(nameof(UlBtnBackground));
        OnPropertyChanged(nameof(UlBtnForeground));
        OnPropertyChanged(nameof(UlBtnBorderBrush));
        OnPropertyChanged(nameof(UlDeleteVisibility));
        OnPropertyChanged(nameof(UlStatusText));
        OnPropertyChanged(nameof(UlStatusColor));
        OnPropertyChanged(nameof(UlShortAction));
        OnPropertyChanged(nameof(IsUlInstalled));
        OnPropertyChanged(nameof(UlInstallEnabled));
        OnPropertyChanged(nameof(CardUlStatusDot));
        OnPropertyChanged(nameof(CardUlInstallEnabled));
        OnPropertyChanged(nameof(DcInstallEnabled));
        OnPropertyChanged(nameof(UpdateBadgeVisibility));
    }

    // ── Targeted notification: UlIsInstalling changed ─────────────────────────────
    private void NotifyUlIsInstallingDependents()
    {
        OnPropertyChanged(nameof(UlActionLabel));
        OnPropertyChanged(nameof(UlProgressVisibility));
        OnPropertyChanged(nameof(IsUlNotInstalling));
        OnPropertyChanged(nameof(UlInstallEnabled));
        OnPropertyChanged(nameof(UlStatusText));
        OnPropertyChanged(nameof(UlStatusColor));
        OnPropertyChanged(nameof(UlShortAction));
        OnPropertyChanged(nameof(CardUlStatusDot));
        OnPropertyChanged(nameof(CardUlInstallEnabled));
    }

    partial void OnUlStatusChanged(GameStatus value) => NotifyUlStatusDependents();
    partial void OnUlIsInstallingChanged(bool value) => NotifyUlIsInstallingDependents();
    partial void OnUlInstalledVersionChanged(string? value) => OnPropertyChanged(nameof(UlStatusText));
    partial void OnUlActionMessageChanged(string value) => OnPropertyChanged(nameof(UlMessageVisibility));
}
