// DetailPanelBuilder.Components.cs — Component row updates, property-changed handling, and message color logic.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public partial class DetailPanelBuilder
{
    private readonly AddonInfoResolver _addonInfoResolver = new();

    /// <summary>Tooltip on the RenoDX row when the game has standalone Luma (Luma 2).</summary>
    internal static string RdxWithLuma2Warning =>
        L("RenoDX may not work with Luma 2, the Luma build installed in this game: Luma does the HDR itself. " +
        "If the picture looks wrong (washed out, too bright or too dark), remove RenoDX.");

    /// <summary>
    /// Returns true when the Info button for this addon has real per-game content
    /// (manifest or wiki), meaning the arrow indicator should be shown on the install button.
    /// ReLimiter and Display Commander always return true since they have changelog content.
    /// </summary>
    private bool HasRealInfoContent(GameCardViewModel card, AddonType addonType)
    {
        // ReLimiter and Display Commander always have changelog content worth highlighting
        if (addonType is AddonType.ReLimiter or AddonType.DisplayCommander)
            return true;

        var manifest = _window.ViewModel.Manifest;
        var osWikiData = _optiScalerWikiService.CachedData;
        var hdrDatabase = _hdrDatabaseService.CachedData;
        var sourceType = _addonInfoResolver.GetSourceType(card, addonType, manifest, osWikiData, hdrDatabase);
        return sourceType is InfoSourceType.Manifest or InfoSourceType.Wiki;
    }

    /// <summary>
    /// Prepends a left-aligned arrow indicator to the install button when the
    /// Info button has real per-game content, drawing attention to it.
    /// The arrow sits on the left edge while the label text stays centered.
    /// Skipped when the button shows an update (purple state).
    /// </summary>
    private static object WithInfoArrow(string label, bool hasInfo, bool isUpdate, Button? btn = null)
    {
        if (!hasInfo || isUpdate)
        {
            // Reset to default centered alignment when no arrow
            if (btn != null) btn.HorizontalContentAlignment = HorizontalAlignment.Center;
            return label;
        }

        // Stretch content so the Grid fills the full button width
        if (btn != null) btn.HorizontalContentAlignment = HorizontalAlignment.Stretch;

        var grid = new Grid();

        grid.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        });

        var arrow = new TextBlock
        {
            Text = "◄",
            FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
        };
        ToolTipService.SetToolTip(arrow, L("This game has notes, see Info."));
        grid.Children.Add(arrow);

        return grid;
    }

    /// <summary>
    /// Sets a state-dependent tooltip on a component row's status/version text.
    /// <paramref name="clickTarget"/> describes where clicking the status goes (null = not clickable
    /// in this state), matching the *_PointerPressed handlers in MainWindow.Events.Install.cs.
    /// </summary>
    private static void SetComponentStatusTooltip(TextBlock status, bool installed, bool update, string? clickTarget)
    {
        string? tip;
        // Status text comes from GameCardViewModel (and "Ready" from this file): English or translated
        if (status.Text.StartsWith("Installing", StringComparison.Ordinal)
            || status.Text.StartsWith(L("Installing"), StringComparison.Ordinal))
            tip = null;
        else if (update)
            tip = clickTarget != null
                ? L("Update available. Click to open {0}.", clickTarget)
                : L("Installed. An update is available.");
        else if (installed)
            tip = clickTarget != null
                ? L("Installed version. Click to open {0}.", clickTarget)
                : L("Installed version.");
        else if (status.Text == "Ready" || status.Text == L("Ready"))
            tip = L("Not installed.");
        else
            tip = null;
        ToolTipService.SetToolTip(status, tip);
    }

    /// <summary>
    /// Applies Info button styling (highlighted vs muted) based on the resolved source type.
    /// Also sets the Tag, tooltip, and click handler.
    /// </summary>
    private void ApplyInfoButtonStyle(Button infoBtn, GameCardViewModel card, AddonType addonType)
    {
        infoBtn.Tag = card;
        var manifest = _window.ViewModel.Manifest;
        var osWikiData = _optiScalerWikiService.CachedData;
        var hdrDatabase = _hdrDatabaseService.CachedData;
        var sourceType = _addonInfoResolver.GetSourceType(card, addonType, manifest, osWikiData, hdrDatabase);

        // ReLimiter and Display Commander always have useful content
        // (release notes from GitHub when available, fallback description + releases link otherwise)
        if (sourceType == InfoSourceType.Fallback
            && addonType is AddonType.ReLimiter or AddonType.DisplayCommander)
        {
            sourceType = InfoSourceType.Wiki;
        }

        var tooltip = _addonInfoResolver.GetTooltip(card, addonType, manifest, osWikiData, hdrDatabase);
        ToolTipService.SetToolTip(infoBtn, tooltip);

        if (sourceType is InfoSourceType.None)
        {
            // Greyed-out state: no content available at all
            infoBtn.Background = UIFactory.Brush(ResourceKeys.SurfaceOverlayBrush);
            infoBtn.Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush);
            infoBtn.BorderBrush = UIFactory.Brush(ResourceKeys.BorderStrongBrush);
            infoBtn.Opacity = 0.3;
            infoBtn.IsHitTestVisible = false;
        }
        else
        {
            // Always use blue highlighted style when clickable
            // (arrow indicator on install button shows game-specific content separately)
            infoBtn.Background = UIFactory.Brush(ResourceKeys.AccentBlueBgBrush);
            infoBtn.Foreground = UIFactory.Brush(ResourceKeys.AccentBlueBrush);
            infoBtn.BorderBrush = UIFactory.Brush(ResourceKeys.AccentBlueBorderBrush);
            infoBtn.Opacity = 1.0;
            infoBtn.IsHitTestVisible = true;
        }
        infoBtn.BorderThickness = new Thickness(1);
    }
    public void UpdateDetailComponentRows(GameCardViewModel card)
    {
        _window.ViewModel.SetLastUiAction($"UpdateDetailComponentRows({card.GameName})");
        bool isLumaMode = card.LumaFeatureEnabled && card.IsLumaMode;

        // RE Framework row — visible only for RE Engine games when not in Luma mode
        _window.DetailRefRow.Visibility = card.RefRowVisibility;
        if (card.RefRowVisibility == Visibility.Visible)
        {
            _window.DetailRefStatus.Text = L(card.RefStatusText);
            _window.DetailRefStatus.Foreground = UIFactory.GetBrush(card.RefStatusColor);
            _window.DetailRefStatus.TextDecorations = card.IsRefInstalled
                ? Windows.UI.Text.TextDecorations.Underline
                : Windows.UI.Text.TextDecorations.None;
            SetComponentStatusTooltip(_window.DetailRefStatus, card.IsRefInstalled,
                card.RefStatus == GameStatus.UpdateAvailable,
                card.IsRefInstalled ? L("the REFramework nightly releases page") : null);
            _window.DetailRefInstallBtn.Tag = card;
            _window.DetailRefInstallBtn.Content = WithInfoArrow(card.RefActionLabel, HasRealInfoContent(card, AddonType.REFramework), card.RefStatus == GameStatus.UpdateAvailable, _window.DetailRefInstallBtn);
            _window.DetailRefInstallBtn.IsEnabled = card.IsRefNotInstalling;
            _window.DetailRefInstallBtn.Background = UIFactory.GetBrush(card.RefBtnBackground);
            _window.DetailRefInstallBtn.Foreground = UIFactory.GetBrush(card.RefBtnForeground);
            _window.DetailRefInstallBtn.BorderBrush = UIFactory.GetBrush(card.RefBtnBorderBrush);
            _window.DetailRefInstallBtn.BorderThickness = new Thickness(1);
            _window.DetailRefDeleteBtn.Tag = card;
            var refShow = card.RefDeleteVisibility == Visibility.Visible;
            _window.DetailRefDeleteBtn.Opacity = refShow ? 1 : 0;
            _window.DetailRefDeleteBtn.IsHitTestVisible = refShow;
            _window.DetailRefCogBtn.Tag = card;
            _window.DetailRefCogBtn.Opacity = card.IsRefInstalled ? 1.0 : 0.35;
            _window.DetailRefCogBtn.IsEnabled = card.IsRefInstalled;
            ApplyInfoButtonStyle(_window.DetailRefInfoBtn, card, AddonType.REFramework);
        }

        // ReShade row — always visible (RHI now manages ReShade even in Luma mode)
        _window.DetailRsRow.Visibility = Visibility.Visible;
        {
            if (card.RequiresVulkanInstall)
            {
                // Vulkan layer install path — RS is "installed" when reshade.ini exists
                // in the game folder (the Vulkan layer needs it to function for this game).
                // Use cached property from card instead of File.Exists on UI thread.
                bool rsIniExists = card.VulkanRsIniExists;
                if (rsIniExists)
                {
                    // Use cached Vulkan layer version from card instead of reading from disk
                    var vulkanVersion = card.VulkanLayerInstalledVersion;
                    _window.DetailRsStatus.Text = (vulkanVersion ?? L("Installed")) + "\n(Vulkan)";
                    _window.DetailRsStatus.Foreground = UIFactory.GetBrush("#5ECB7D");
                    _window.DetailRsStatus.TextDecorations = Windows.UI.Text.TextDecorations.Underline;
                }
                else
                {
                    _window.DetailRsStatus.Text = L("Ready");
                    _window.DetailRsStatus.Foreground = UIFactory.GetBrush("#A0AABB");
                    _window.DetailRsStatus.TextDecorations = Windows.UI.Text.TextDecorations.None;
                }
                SetComponentStatusTooltip(_window.DetailRsStatus, rsIniExists,
                    rsIniExists && card.RsStatus == GameStatus.UpdateAvailable,
                    rsIniExists ? "reshade.me" : null);
                _window.DetailRsInstallBtn.Tag = card;
                _window.DetailRsInstallBtn.Content = WithInfoArrow(card.RsActionLabel, HasRealInfoContent(card, AddonType.ReShade), card.RsStatus == GameStatus.UpdateAvailable, _window.DetailRsInstallBtn);
                _window.DetailRsInstallBtn.IsEnabled = card.IsRsNotInstalling;
                _window.DetailRsInstallBtn.Background = UIFactory.GetBrush(card.RsBtnBackground);
                _window.DetailRsInstallBtn.Foreground = UIFactory.GetBrush(card.RsBtnForeground);
                _window.DetailRsInstallBtn.BorderBrush = UIFactory.GetBrush(card.RsBtnBorderBrush);
                _window.DetailRsInstallBtn.BorderThickness = new Thickness(1);
                _window.DetailRsIniBtn.Tag = card;
                _window.DetailRsIniBtn.IsEnabled = card.RsIniExists || card.VulkanRsIniExists;
                _window.DetailRsIniBtn.Opacity = (card.RsIniExists || card.VulkanRsIniExists) ? 1 : 0.3;
                _window.DetailRsDeleteBtn.Tag = card;
                _window.DetailRsDeleteBtn.Opacity = rsIniExists ? 1 : 0;
                _window.DetailRsDeleteBtn.IsHitTestVisible = rsIniExists;
            }
            else
            {
                // Standard DX ReShade install path
                _window.DetailRsStatus.Text = L(card.RsStatusText);
                _window.DetailRsStatus.Foreground = UIFactory.GetBrush(card.RsStatusColor);
                _window.DetailRsStatus.TextDecorations = card.IsRsInstalled
                    ? Windows.UI.Text.TextDecorations.Underline
                    : Windows.UI.Text.TextDecorations.None;
                SetComponentStatusTooltip(_window.DetailRsStatus, card.IsRsInstalled,
                    card.RsStatus == GameStatus.UpdateAvailable,
                    card.IsRsInstalled ? "reshade.me" : null);
                _window.DetailRsInstallBtn.Tag = card;
                _window.DetailRsInstallBtn.Content = WithInfoArrow(card.RsActionLabel, HasRealInfoContent(card, AddonType.ReShade), card.RsStatus == GameStatus.UpdateAvailable, _window.DetailRsInstallBtn);
                _window.DetailRsInstallBtn.IsEnabled = card.IsRsNotInstalling;
                _window.DetailRsInstallBtn.Background = UIFactory.GetBrush(card.RsBtnBackground);
                _window.DetailRsInstallBtn.Foreground = UIFactory.GetBrush(card.RsBtnForeground);
                _window.DetailRsInstallBtn.BorderBrush = UIFactory.GetBrush(card.RsBtnBorderBrush);
                _window.DetailRsInstallBtn.BorderThickness = new Thickness(1);
                _window.DetailRsIniBtn.Tag = card;
                _window.DetailRsIniBtn.IsEnabled = card.RsIniExists || card.VulkanRsIniExists;
                _window.DetailRsIniBtn.Opacity = (card.RsIniExists || card.VulkanRsIniExists) ? 1 : 0.3;
                _window.DetailRsDeleteBtn.Tag = card;
                var rsShow = card.RsDeleteVisibility == Visibility.Visible;
                _window.DetailRsDeleteBtn.Opacity = rsShow ? 1 : 0;
                _window.DetailRsDeleteBtn.IsHitTestVisible = rsShow;
            }
            ApplyInfoButtonStyle(_window.DetailRsInfoBtn, card, AddonType.ReShade);

            // Grey out ReShade row when RE Engine game needs REFramework first
            // (unless user has excluded REF via Update Inclusion toggle)
            bool rsNeedsRef = card.IsREEngineGame && !card.IsRefInstalled && !card.ExcludeFromUpdateAllRef;
            if (rsNeedsRef)
            {
                _window.DetailRsInstallBtn.IsEnabled = false;
                _window.DetailRsInstallBtn.Opacity = 0.35;
                _window.DetailRsInstallBtn.IsHitTestVisible = false;
            }
            else
            {
                _window.DetailRsInstallBtn.Opacity = 1.0;
                _window.DetailRsInstallBtn.IsHitTestVisible = true;
            }
        }

        // ReLimiter row — hidden when in Luma mode
        _window.DetailUlRow.Visibility = card.UlRowVisibility;
        bool ulGreyed = card.UseNormalReShade || card.IsDcInstalled || (!card.IsRsInstalled && !card.ExcludeFromUpdateAllReShade);
        _window.DetailUlRow.Opacity = 1.0;
        _window.DetailUlRow.IsHitTestVisible = true;
        if (card.UlRowVisibility == Visibility.Visible)
        {
            // Strikethrough the label and status when the other limiter (DC) is installed or normal ReShade is active
            var ulStrike = (card.IsDcInstalled || card.UseNormalReShade)
                ? Windows.UI.Text.TextDecorations.Strikethrough
                : Windows.UI.Text.TextDecorations.None;
            _window.DetailUlLabel.TextDecorations = ulStrike;
            _window.DetailUlLabel.Opacity = ulGreyed ? 0.35 : 1.0;

            _window.DetailUlStatus.Text = L(card.UlStatusText);
            _window.DetailUlStatus.Foreground = UIFactory.GetBrush(card.UlStatusColor);
            _window.DetailUlStatus.TextDecorations = card.IsUlInstalled
                ? Windows.UI.Text.TextDecorations.Underline
                : (card.IsDcInstalled || card.UseNormalReShade) ? Windows.UI.Text.TextDecorations.Strikethrough
                : Windows.UI.Text.TextDecorations.None;
            _window.DetailUlStatus.Opacity = ulGreyed ? 0.35 : 1.0;
            SetComponentStatusTooltip(_window.DetailUlStatus, card.IsUlInstalled,
                card.UlStatus == GameStatus.UpdateAvailable,
                card.UlStatus == GameStatus.UpdateAvailable && _window.ViewModel.LatestUlReleasePageUrl != null
                    ? L("the latest ReLimiter release page")
                    : card.IsUlInstalled ? L("the ReLimiter feature guide") : null);
            _window.DetailUlInstallBtn.Tag = card;
            var ulLabel = WithInfoArrow(card.UlActionLabel, HasRealInfoContent(card, AddonType.ReLimiter), card.UlStatus == GameStatus.UpdateAvailable, _window.DetailUlInstallBtn);
            if (card.IsDcInstalled || card.UseNormalReShade)
            {
                _window.DetailUlInstallBtn.Content = new TextBlock { Text = card.UlActionLabel, TextDecorations = Windows.UI.Text.TextDecorations.Strikethrough, HorizontalAlignment = HorizontalAlignment.Center };
                _window.DetailUlInstallBtn.HorizontalContentAlignment = HorizontalAlignment.Center;
            }
            else
            {
                _window.DetailUlInstallBtn.Content = ulLabel;
            }
            _window.DetailUlInstallBtn.IsEnabled = card.UlInstallEnabled;
            _window.DetailUlInstallBtn.Background = UIFactory.GetBrush(card.UlBtnBackground);
            _window.DetailUlInstallBtn.Foreground = UIFactory.GetBrush(card.UlBtnForeground);
            _window.DetailUlInstallBtn.BorderBrush = UIFactory.GetBrush(card.UlBtnBorderBrush);
            _window.DetailUlInstallBtn.BorderThickness = new Thickness(1);
            _window.DetailUlInstallBtn.Opacity = ulGreyed ? 0.35 : 1.0;
            _window.DetailUlInstallBtn.IsHitTestVisible = !card.UseNormalReShade;
            _window.DetailUlIniBtn.Tag = card;
            _window.DetailUlIniBtn.IsEnabled = card.UlIniExists;
            _window.DetailUlIniBtn.Opacity = ulGreyed ? 0.35 : (card.UlIniExists ? 1 : 0.3);
            _window.DetailUlIniBtn.IsHitTestVisible = !card.UseNormalReShade;
            _window.DetailUlDeleteBtn.Tag = card;
            var ulShow = card.UlDeleteVisibility == Visibility.Visible;
            _window.DetailUlDeleteBtn.Opacity = ulShow ? 1 : 0;
            _window.DetailUlDeleteBtn.IsHitTestVisible = ulShow;
            ApplyInfoButtonStyle(_window.DetailUlInfoBtn, card, AddonType.ReLimiter);
        }

        // Display Commander row — always visible (available in Luma mode)
        _window.DetailDcRow.Visibility = card.DcRowVisibility;
        bool dcGreyed = card.UseNormalReShade || card.IsUlInstalled || (!card.IsRsInstalled && !card.ExcludeFromUpdateAllReShade);
        _window.DetailDcRow.Opacity = 1.0;
        _window.DetailDcRow.IsHitTestVisible = true;
        if (card.DcRowVisibility == Visibility.Visible)
        {
            // Strikethrough the label and status when the other limiter (UL) is installed or normal ReShade is active
            var dcStrike = (card.IsUlInstalled || card.UseNormalReShade)
                ? Windows.UI.Text.TextDecorations.Strikethrough
                : Windows.UI.Text.TextDecorations.None;
            _window.DetailDcLabel.TextDecorations = dcStrike;
            _window.DetailDcLabel.Opacity = dcGreyed ? 0.35 : 1.0;

            _window.DetailDcStatus.Text = L(card.DcStatusText);
            _window.DetailDcStatus.Foreground = UIFactory.GetBrush(card.DcStatusColor);
            _window.DetailDcStatus.TextDecorations = card.IsDcInstalled
                ? Windows.UI.Text.TextDecorations.Underline
                : (card.IsUlInstalled || card.UseNormalReShade) ? Windows.UI.Text.TextDecorations.Strikethrough
                : Windows.UI.Text.TextDecorations.None;
            _window.DetailDcStatus.Opacity = dcGreyed ? 0.35 : 1.0;
            SetComponentStatusTooltip(_window.DetailDcStatus, card.IsDcInstalled,
                card.DcStatus == GameStatus.UpdateAvailable,
                card.IsDcInstalled ? L("the Display Commander latest build page") : null);
            _window.DetailDcInstallBtn.Tag = card;
            var dcLabel = WithInfoArrow(card.DcActionLabel, HasRealInfoContent(card, AddonType.DisplayCommander), card.DcStatus == GameStatus.UpdateAvailable, _window.DetailDcInstallBtn);
            if (card.IsUlInstalled || card.UseNormalReShade)
            {
                _window.DetailDcInstallBtn.Content = new TextBlock { Text = card.DcActionLabel, TextDecorations = Windows.UI.Text.TextDecorations.Strikethrough, HorizontalAlignment = HorizontalAlignment.Center };
                _window.DetailDcInstallBtn.HorizontalContentAlignment = HorizontalAlignment.Center;
            }
            else
            {
                _window.DetailDcInstallBtn.Content = dcLabel;
            }
            _window.DetailDcInstallBtn.IsEnabled = card.DcInstallEnabled;
            _window.DetailDcInstallBtn.Background = UIFactory.GetBrush(card.DcBtnBackground);
            _window.DetailDcInstallBtn.Foreground = UIFactory.GetBrush(card.DcBtnForeground);
            _window.DetailDcInstallBtn.BorderBrush = UIFactory.GetBrush(card.DcBtnBorderBrush);
            _window.DetailDcInstallBtn.BorderThickness = new Thickness(1);
            _window.DetailDcInstallBtn.Opacity = dcGreyed ? 0.35 : 1.0;
            _window.DetailDcInstallBtn.IsHitTestVisible = !card.UseNormalReShade;
            _window.DetailDcIniBtn.Tag = card;
            _window.DetailDcIniBtn.IsEnabled = card.DcIniExists;
            _window.DetailDcIniBtn.Opacity = dcGreyed ? 0.35 : (card.DcIniExists ? 1 : 0.3);
            _window.DetailDcIniBtn.IsHitTestVisible = !card.UseNormalReShade;
            _window.DetailDcDeleteBtn.Tag = card;
            var dcShow = card.DcDeleteVisibility == Visibility.Visible;
            _window.DetailDcDeleteBtn.Opacity = dcShow ? 1 : 0;
            _window.DetailDcDeleteBtn.IsHitTestVisible = dcShow;
            ApplyInfoButtonStyle(_window.DetailDcInfoBtn, card, AddonType.DisplayCommander);
        }

        // Recommended separator — visible when DOF Fix is available
        _window.DetailRecommendedSeparator.Visibility = card.DofFixRowVisibility == Visibility.Visible
            ? Visibility.Visible : Visibility.Collapsed;

        // DOF Fix row
        _window.DetailDofFixRow.Visibility = card.DofFixRowVisibility;
        if (card.DofFixRowVisibility == Visibility.Visible)
        {
            bool dofGreyed = !card.IsRsInstalled && !card.ExcludeFromUpdateAllReShade;
            _window.DetailDofFixStatus.Text = L(card.DofFixStatusText);
            _window.DetailDofFixStatus.Foreground = UIFactory.GetBrush(card.DofFixStatusColor);
            _window.DetailDofFixStatus.TextDecorations = card.IsDofFixInstalled
                ? Windows.UI.Text.TextDecorations.Underline
                : Windows.UI.Text.TextDecorations.None;
            SetComponentStatusTooltip(_window.DetailDofFixStatus, card.IsDofFixInstalled,
                card.DofFixStatus == GameStatus.UpdateAvailable,
                card.IsDofFixInstalled && !string.IsNullOrEmpty(card.DofFixInstalledVersion)
                    ? L("the installed version's release page") : null);
            _window.DetailDofFixInstallBtn.Tag = card;
            _window.DetailDofFixInstallBtn.Content = WithInfoArrow(card.DofFixActionLabel, true, card.DofFixStatus == GameStatus.UpdateAvailable, _window.DetailDofFixInstallBtn);
            _window.DetailDofFixInstallBtn.IsEnabled = card.DofFixInstallEnabled && !dofGreyed;
            _window.DetailDofFixInstallBtn.Background = UIFactory.GetBrush(card.DofFixBtnBackground);
            _window.DetailDofFixInstallBtn.Foreground = UIFactory.GetBrush(card.DofFixBtnForeground);
            _window.DetailDofFixInstallBtn.BorderBrush = UIFactory.GetBrush(card.DofFixBtnBorderBrush);
            _window.DetailDofFixInstallBtn.BorderThickness = new Thickness(1);
            _window.DetailDofFixInstallBtn.Opacity = dofGreyed ? 0.35 : 1.0;
            _window.DetailDofFixCogBtn.Tag = card;
            _window.DetailDofFixInfoBtn.Tag = card;
            // DOF Fix always has release notes — show blue highlighted style
            _window.DetailDofFixInfoBtn.Background = UIFactory.Brush(ResourceKeys.AccentBlueBgBrush);
            _window.DetailDofFixInfoBtn.Foreground = UIFactory.Brush(ResourceKeys.AccentBlueBrush);
            _window.DetailDofFixInfoBtn.BorderBrush = UIFactory.Brush(ResourceKeys.AccentBlueBorderBrush);
            _window.DetailDofFixInfoBtn.BorderThickness = new Thickness(1);
            _window.DetailDofFixInfoBtn.Opacity = 1.0;
            _window.DetailDofFixInfoBtn.IsHitTestVisible = true;
            _window.DetailDofFixDeleteBtn.Tag = card;
            var dofShow = card.DofFixDeleteVisibility == Visibility.Visible;
            _window.DetailDofFixDeleteBtn.Opacity = dofShow ? 1 : 0;
            _window.DetailDofFixDeleteBtn.IsHitTestVisible = dofShow;
        }

        // RenoDX row (also used for external-only / Discord link)
        bool showRdx = !isLumaMode || card.LumaRenodxCompatible;
        _window.DetailRdxRow.Visibility = showRdx ? Visibility.Visible : Visibility.Collapsed;

        bool rdxGreyed = !card.IsRtxHdrEnabled && !card.IsAutoHdrEnabled && (card.UseNormalReShade || (!card.IsRsInstalled && !card.ExcludeFromUpdateAllReShade)
            || (card.Mod?.SnapshotUrl == null && !card.IsExternalOnly && string.IsNullOrEmpty(card.InstalledAddonFileName)));
        _window.DetailRdxRow.Opacity = 1.0;
        _window.DetailRdxRow.IsHitTestVisible = true;
        if (showRdx)
        {
            _window.DetailRdxInstallBtn.Tag = card;
            if (card.IsExternalOnly)
            {
                // Strikethrough for external-only when normal ReShade is active
                var extStrike = card.UseNormalReShade
                    ? Windows.UI.Text.TextDecorations.Strikethrough
                    : Windows.UI.Text.TextDecorations.None;
                _window.DetailRdxLabel.TextDecorations = extStrike;
                _window.DetailRdxLabel.Opacity = rdxGreyed ? 0.35 : 1.0;

                _window.DetailRdxStatus.Text = card.IsRdxInstalled ? (card.RdxInstalledVersion ?? L("Installed")) : "";
                _window.DetailRdxStatus.Foreground = UIFactory.GetBrush("#5ECB7D");
                _window.DetailRdxStatus.TextDecorations = card.UseNormalReShade
                    ? Windows.UI.Text.TextDecorations.Strikethrough
                    : card.IsRdxInstalled
                        ? Windows.UI.Text.TextDecorations.Underline
                        : Windows.UI.Text.TextDecorations.None;
                _window.DetailRdxStatus.Opacity = rdxGreyed ? 0.35 : 1.0;
                SetComponentStatusTooltip(_window.DetailRdxStatus, card.IsRdxInstalled,
                    card.Status == GameStatus.UpdateAvailable,
                    card.IsRdxInstalled ? L("the mod's page") : null);
                var extLabel = WithInfoArrow(card.ExternalDisplayLabel, HasRealInfoContent(card, AddonType.RenoDX), card.Status == GameStatus.UpdateAvailable, _window.DetailRdxInstallBtn);
                _window.DetailRdxInstallBtn.Content = card.UseNormalReShade
                    ? (object)new TextBlock { Text = card.ExternalDisplayLabel, TextDecorations = Windows.UI.Text.TextDecorations.Strikethrough }
                    : extLabel;
                _window.DetailRdxInstallBtn.IsEnabled = card.UseNormalReShade ? false : true;
                var isNexusUpdate = card.Status == GameStatus.UpdateAvailable;
                _window.DetailRdxInstallBtn.Background = UIFactory.GetBrush(isNexusUpdate ? "#201838" : "#182840");
                _window.DetailRdxInstallBtn.Foreground = UIFactory.GetBrush(isNexusUpdate ? "#B898E8" : "#7AACDD");
                _window.DetailRdxInstallBtn.BorderBrush = UIFactory.GetBrush(isNexusUpdate ? "#3A2860" : "#2A4468");
                _window.DetailRdxInstallBtn.BorderThickness = new Thickness(1);
                _window.DetailRdxInstallBtn.Opacity = rdxGreyed ? 0.35 : 1.0;
                _window.DetailRdxInstallBtn.IsHitTestVisible = !card.UseNormalReShade;
                _window.DetailRdxDeleteBtn.Tag = card;
                var extInstalled = card.IsRdxInstalled;
                _window.DetailRdxDeleteBtn.Opacity = extInstalled ? 1 : 0;
                _window.DetailRdxDeleteBtn.IsHitTestVisible = extInstalled;
            }
            else
            {
                // Strikethrough RenoDX label and status when normal ReShade is active
                var rdxStrike = card.UseNormalReShade
                    ? Windows.UI.Text.TextDecorations.Strikethrough
                    : Windows.UI.Text.TextDecorations.None;
                _window.DetailRdxLabel.TextDecorations = rdxStrike;
                _window.DetailRdxLabel.Opacity = rdxGreyed ? 0.35 : 1.0;
                // RTX HDR / Auto HDR give the game its HDR when no RenoDX mod is installed: name the row after it
                bool rdxModInstalled = card.Status is GameStatus.Installed or GameStatus.UpdateAvailable;
                _window.DetailRdxLabel.Text = !rdxModInstalled && card.HdrToggleName is { } hdrName ? hdrName : "RenoDX HDR";

                _window.DetailRdxStatus.Text = card.RdxStatusDisplay;
                _window.DetailRdxStatus.Foreground = UIFactory.GetBrush(card.RdxStatusColor);
                _window.DetailRdxStatus.TextDecorations = card.UseNormalReShade
                    ? Windows.UI.Text.TextDecorations.Strikethrough
                    : card.IsRdxInstalled
                        ? Windows.UI.Text.TextDecorations.Underline
                        : Windows.UI.Text.TextDecorations.None;
                _window.DetailRdxStatus.Opacity = rdxGreyed ? 0.35 : 1.0;
                SetComponentStatusTooltip(_window.DetailRdxStatus, card.IsRdxInstalled,
                    card.Status == GameStatus.UpdateAvailable,
                    card.IsRdxInstalled ? L("the mod's page") : null);
                var rdxLabel = WithInfoArrow(card.InstallActionLabel, HasRealInfoContent(card, AddonType.RenoDX), card.Status == GameStatus.UpdateAvailable, _window.DetailRdxInstallBtn);
                _window.DetailRdxInstallBtn.Content = card.UseNormalReShade
                    ? (object)new TextBlock { Text = card.InstallActionLabel, TextDecorations = Windows.UI.Text.TextDecorations.Strikethrough }
                    : rdxLabel;
                _window.DetailRdxInstallBtn.IsEnabled = card.UseNormalReShade ? false : card.CanInstall;
                _window.DetailRdxInstallBtn.Background = UIFactory.GetBrush(card.InstallBtnBackground);
                _window.DetailRdxInstallBtn.Foreground = UIFactory.GetBrush(card.InstallBtnForeground);
                _window.DetailRdxInstallBtn.BorderBrush = UIFactory.GetBrush(card.InstallBtnBorderBrush);
                _window.DetailRdxInstallBtn.BorderThickness = new Thickness(1);
                _window.DetailRdxInstallBtn.Opacity = rdxGreyed ? 0.35 : 1.0;
                bool noModAvailable = card.Mod?.SnapshotUrl == null && !card.IsExternalOnly && string.IsNullOrEmpty(card.InstalledAddonFileName);
                _window.DetailRdxInstallBtn.IsHitTestVisible = card.IsRtxHdrEnabled || card.IsAutoHdrEnabled || (!noModAvailable && !card.UseNormalReShade && (card.IsRsInstalled || card.ExcludeFromUpdateAllReShade));
                _window.DetailRdxDeleteBtn.Tag = card;
                var rdxShow = card.ReinstallRowVisibility == Visibility.Visible;
                _window.DetailRdxDeleteBtn.Opacity = rdxShow ? 1 : 0;
                _window.DetailRdxDeleteBtn.IsHitTestVisible = rdxShow;
            }
            ApplyInfoButtonStyle(_window.DetailRdxInfoBtn, card, AddonType.RenoDX);

            // Standalone Luma (Luma 2) does its own HDR; RenoDX alongside it can break the picture (user report, Queen's Domain)
            bool lumaStandalone = card.LumaRecord?.Standalone == true;
            _window.DetailRdxLabel.Foreground = UIFactory.Brush(lumaStandalone ? ResourceKeys.AccentAmberBrush : ResourceKeys.TextSecondaryBrush);
            ToolTipService.SetToolTip(_window.DetailRdxLabel, lumaStandalone ? RdxWithLuma2Warning : null);
        }

        // Luma row — visible whenever this game has a Luma mod (always show alongside RenoDX)
        bool hasLumaRow = card.LumaFeatureEnabled && card.LumaMod != null;
        // HDR Mods separator — always visible between ReShade and RenoDX
        _window.DetailHdrModSeparator.Visibility = Visibility.Visible;
        if (hasLumaRow)
        {
            _window.DetailLumaRow.Visibility = Visibility.Visible;
            _window.DetailLumaStatus.Text = card.LumaStatusDisplay;
            _window.DetailLumaStatus.Foreground = UIFactory.GetBrush(card.LumaStatusColor);
            _window.DetailLumaStatus.TextDecorations = card.IsLumaInstalled
                ? Windows.UI.Text.TextDecorations.Underline
                : Windows.UI.Text.TextDecorations.None;
            SetComponentStatusTooltip(_window.DetailLumaStatus, card.IsLumaInstalled,
                card.LumaStatus == GameStatus.UpdateAvailable,
                card.IsLumaInstalled ? L("the Luma releases page") : null);
            _window.DetailLumaInstallBtn.Tag = card;
            _window.DetailLumaInstallBtn.Content = WithInfoArrow(card.LumaActionLabel, HasRealInfoContent(card, AddonType.Luma), card.LumaStatus == GameStatus.UpdateAvailable, _window.DetailLumaInstallBtn);
            _window.DetailLumaInstallBtn.IsEnabled = card.IsLumaNotInstalling;
            _window.DetailLumaInstallBtn.Background = UIFactory.GetBrush(card.LumaBtnBackground);
            _window.DetailLumaInstallBtn.Foreground = UIFactory.GetBrush(card.LumaBtnForeground);
            _window.DetailLumaInstallBtn.BorderBrush = UIFactory.GetBrush(card.LumaBtnBorderBrush);
            _window.DetailLumaInstallBtn.BorderThickness = new Thickness(1);

            // Luma no longer needs ReShade installed first: its install adds ReShade itself (beside standalone Luma
            // as ReShade64.dll / ReShade32.dll, or as before for the add-on format)
            bool lumaRsRequired = false;
            _window.DetailLumaRow.Opacity = 1.0;
            _window.DetailLumaLabel.Opacity = lumaRsRequired ? 0.35 : 1.0;
            _window.DetailLumaStatus.Opacity = lumaRsRequired ? 0.35 : 1.0;
            _window.DetailLumaInstallBtn.Opacity = lumaRsRequired ? 0.35 : 1.0;
            _window.DetailLumaInstallBtn.IsHitTestVisible = !lumaRsRequired;
            _window.DetailLumaInstallBtn.IsEnabled = card.IsLumaNotInstalling && !lumaRsRequired;
            _window.DetailLumaIniBtn.Opacity = lumaRsRequired ? 0.35 : 1.0;
            _window.DetailLumaIniBtn.IsHitTestVisible = !lumaRsRequired;
            _window.DetailLumaIniBtn.Tag = card;
            _window.DetailLumaIniBtn.IsEnabled = true;
            _window.DetailLumaIniBtn.Opacity = 1.0;
            _window.DetailLumaDeleteBtn.Tag = card;
            var lumaShow = card.LumaReinstallVisibility == Visibility.Visible;
            _window.DetailLumaDeleteBtn.Opacity = lumaShow ? 1 : 0;
            _window.DetailLumaDeleteBtn.IsHitTestVisible = lumaShow;
            ApplyInfoButtonStyle(_window.DetailLumaInfoBtn, card, AddonType.Luma);
        }
        else
        {
            _window.DetailLumaRow.Visibility = Visibility.Collapsed;
            _window.DetailLumaRow.Opacity = 1.0;
        }        _window.DetailUeExtendedBtn.Tag = card;
        _window.DetailUeExtendedBtn.Opacity = 1;
        _window.DetailUeExtendedBtn.IsHitTestVisible = true;

        // No mod message
        _window.DetailNoModMsg.Visibility = card.NoModVisibility;

        UpdateDetailProgressRows(card);
        Layout.RefreshOverviewCards(); // Tabs: Overview cards copy these rows
    }

    public void UpdateDetailProgressRows(GameCardViewModel card)
    {
        // Progress bars
        _window.DetailRefProgress.Visibility = card.RefRowVisibility == Visibility.Visible ? card.RefProgressVisibility : Visibility.Collapsed;
        _window.DetailRefProgress.Value = card.RefProgress;
        _window.DetailRefMessage.Visibility = card.RefRowVisibility == Visibility.Visible ? card.RefMessageVisibility : Visibility.Collapsed;
        _window.DetailRefMessage.Text = card.RefActionMessage;
        _window.DetailRefMessage.Foreground = UIFactory.GetBrush(GetMessageColor(card.RefActionMessage));
        _window.DetailRsProgress.Visibility = card.RsProgressVisibility;
        _window.DetailRsProgress.Value = card.RsProgress;
        _window.DetailRsMessage.Visibility = card.RsMessageVisibility;
        _window.DetailRsMessage.Text = card.RsActionMessage;
        _window.DetailRsMessage.Foreground = UIFactory.GetBrush(GetMessageColor(card.RsActionMessage));
        _window.DetailUlProgress.Visibility = card.UlRowVisibility == Visibility.Visible ? card.UlProgressVisibility : Visibility.Collapsed;
        _window.DetailUlProgress.Value = card.UlProgress;
        _window.DetailUlMessage.Visibility = card.UlRowVisibility == Visibility.Visible ? card.UlMessageVisibility : Visibility.Collapsed;
        _window.DetailUlMessage.Text = card.UlActionMessage;
        _window.DetailUlMessage.Foreground = UIFactory.GetBrush(GetMessageColor(card.UlActionMessage));
        _window.DetailDcProgress.Visibility = card.DcRowVisibility == Visibility.Visible ? card.DcProgressVisibility : Visibility.Collapsed;
        _window.DetailDcProgress.Value = card.DcProgress;
        _window.DetailDcMessage.Visibility = card.DcRowVisibility == Visibility.Visible ? card.DcMessageVisibility : Visibility.Collapsed;
        _window.DetailDcMessage.Text = card.DcActionMessage;
        _window.DetailDcMessage.Foreground = UIFactory.GetBrush(GetMessageColor(card.DcActionMessage));
        _window.DetailDofFixProgress.Visibility = card.DofFixRowVisibility == Visibility.Visible ? card.DofFixProgressVisibility : Visibility.Collapsed;
        _window.DetailDofFixProgress.Value = card.DofFixProgress;
        _window.DetailDofFixMessage.Visibility = card.DofFixRowVisibility == Visibility.Visible ? card.DofFixMessageVisibility : Visibility.Collapsed;
        _window.DetailDofFixMessage.Text = card.DofFixActionMessage;
        _window.DetailDofFixMessage.Foreground = UIFactory.GetBrush(GetMessageColor(card.DofFixActionMessage));
        _window.DetailDxvkProgress.Visibility = Visibility.Collapsed;
        _window.DetailDxvkProgress.Value = 0;
        _window.DetailDxvkMessage.Visibility = Visibility.Collapsed;
        _window.DetailDxvkMessage.Text = "";
        _window.DetailRdxProgress.Visibility = card.ProgressVisibility;
        _window.DetailRdxProgress.Value = card.InstallProgress;
        _window.DetailRdxMessage.Visibility = card.MessageVisibility;
        _window.DetailRdxMessage.Text = card.ActionMessage;
        _window.DetailRdxMessage.Foreground = UIFactory.GetBrush(GetMessageColor(card.ActionMessage));
        _window.DetailLumaProgress.Visibility = card.LumaProgressVisibility;
        _window.DetailLumaProgress.Value = card.LumaProgress;
        _window.DetailLumaMessage.Visibility = card.LumaMessageVisibility;
        _window.DetailLumaMessage.Text = card.LumaActionMessage;
        _window.DetailLumaMessage.Foreground = UIFactory.GetBrush(GetMessageColor(card.LumaActionMessage));
        Layout.RefreshOverviewProgress();
    }

    // Coalesce bursts (e.g. NotifyAll() firing ~218 properties) into a single UI-thread pass
    private readonly object _pendingPropsLock = new();
    private readonly HashSet<string> _pendingProps = new(StringComparer.Ordinal);
    private int _detailPropsFlushQueued;
    private int _progressRefreshQueued;

    public void DetailCard_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (_currentDetailCard == null) return;
        if (e.PropertyName is { } name
            && name is not ("ActionMessage" or "MessageVisibility")
            && (name.EndsWith("Progress") || name.EndsWith("ActionMessage") || name.EndsWith("MessageVisibility")))
        {
            if (System.Threading.Interlocked.Exchange(ref _progressRefreshQueued, 1) == 0)
            {
                bool ok = _dispatcherQueue.TryEnqueue(() =>
                {
                    System.Threading.Interlocked.Exchange(ref _progressRefreshQueued, 0);
                    if (_currentDetailCard == null) return;
                    UpdateDetailProgressRows(_currentDetailCard);
                    UpdateOsFeedback(_currentDetailCard);
                });
                if (!ok) System.Threading.Interlocked.Exchange(ref _progressRefreshQueued, 0);
            }
            return;
        }

        lock (_pendingPropsLock)
        {
            if (!string.IsNullOrEmpty(e.PropertyName))
                _pendingProps.Add(e.PropertyName);
        }

        if (System.Threading.Interlocked.Exchange(ref _detailPropsFlushQueued, 1) != 0)
            return;

        bool queued = _dispatcherQueue.TryEnqueue(() =>
        {
            HashSet<string> batch;
            lock (_pendingPropsLock)
            {
                batch = new HashSet<string>(_pendingProps, StringComparer.Ordinal);
                _pendingProps.Clear();
                System.Threading.Interlocked.Exchange(ref _detailPropsFlushQueued, 0);
            }

            if (_currentDetailCard == null) return;
            var card = _currentDetailCard;
            UpdateDetailComponentRows(card);

            // Run OnExtrasCardPropertyChanged once for the burst (with a matching extras trigger if any)
            string? extrasTrigger = null;
            foreach (var p in batch)
            {
                if (p is "IsOsInstalled" or "OsActionLabel" or "OsStatusText"
                    or "OsStatusColor" or "OsDeleteVisibility" or "OsRowVisibility"
                    or "OsInstallEnabled" or "OsBtnBackground" or "OsInstalledFile" or "Is32Bit"
                    or "MfgAdaInstalled" or "Rtx40MfgInstalled")
                {
                    extrasTrigger = p;
                    break;
                }
            }
            OnExtrasCardPropertyChanged(card, extrasTrigger);

            if (batch.Contains("IsRunning") || batch.Contains("IsFavourite") || batch.Contains("IsHidden")
                || batch.Contains("Is32Bit") || batch.Contains("GraphicsApiLabel"))
                _dispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, Layout.RefreshHeader);

            // Refresh 32-bit / 64-bit badge when bitness changes
            if (batch.Contains("Is32Bit") || batch.Contains("Is32BitBadgeVisibility"))
            {
                _window.Detail32BitBadge.Visibility = card.Is32Bit
                    ? Visibility.Visible : Visibility.Collapsed;
                _window.Detail64BitBadge.Visibility = !card.Is32Bit
                    ? Visibility.Visible : Visibility.Collapsed;
            }

            // Refresh Graphics API badges when API changes
            if (batch.Contains("HasGraphicsApiBadge") || batch.Contains("GraphicsApiLabel"))
            {
                UpdateGraphicsApiBadges(_window, card);
            }

            // Refresh addon file badge when install state changes
            if (batch.Contains("InstalledAddonFileName") || batch.Contains("Status") || batch.Contains("ActionMessage"))
            {
                if (!string.IsNullOrEmpty(card.InstalledAddonFileName))
                {
                    _window.DetailInstalledFile.Text = $"{card.InstalledAddonFileName}";
                    _window.DetailInstalledFileBadge.Visibility = Visibility.Visible;
                    _window.DetailSepModPlatform.Visibility = Visibility.Visible;
                }
                else
                {
                    _window.DetailInstalledFileBadge.Visibility = Visibility.Collapsed;
                    _window.DetailSepModPlatform.Visibility = Visibility.Collapsed;
                }
            }

            // Refresh PCGW / Nexus Mods / UW Fix / Ultra+ link visibility when URLs change
            if (batch.Contains("PcgwUrl") || batch.Contains("HasPcgwUrl"))
                _window.DetailPcgwBtn.Visibility = card.HasPcgwUrl ? Visibility.Visible : Visibility.Collapsed;
            if (batch.Contains("NexusModsUrl") || batch.Contains("HasNexusModsUrl"))
                _window.DetailNexusModsBtn.Visibility = card.HasNexusModsUrl ? Visibility.Visible : Visibility.Collapsed;
            if (batch.Contains("UwFixUrl") || batch.Contains("HasUwFixUrl"))
                _window.DetailUwFixBtn.Visibility = card.HasUwFixUrl ? Visibility.Visible : Visibility.Collapsed;
            if (batch.Contains("UltraPlusUrl") || batch.Contains("HasUltraPlusUrl"))
                _window.DetailUltraPlusBtn.Visibility = card.HasUltraPlusUrl ? Visibility.Visible : Visibility.Collapsed;
        });
        if (!queued) System.Threading.Interlocked.Exchange(ref _detailPropsFlushQueued, 0);
    }

    /// <summary>Returns a color hex string based on message content: green for installs, red for removals, blue default.
    /// The ✅ / ✖ marks stay in translated messages too.</summary>
    private static string GetMessageColor(string message) =>
        message.Contains('✅') ? "#5ECB7D"
        : message.Contains('✖') ? "#E06060"
        : "#7AACDD";
}
