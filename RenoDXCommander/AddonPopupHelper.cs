using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using System.IO;

namespace RenoDXCommander;

/// <summary>
/// Builds and shows the per-game addon selection ContentDialog.
/// Uses the shared categorized two-column card grid (<see cref="AddonPickerUi"/>).
/// </summary>
public static class AddonPopupHelper
{
    public enum PopupContext { Global, PerGame }

    /// <summary>Whether the pickers (and RHI.Cli) offer this add-on.</summary>
    internal static bool IsOffered(AddonEntry a) => !a.HideFromPicker
        && (!string.IsNullOrEmpty(a.DownloadUrl)
            || !string.IsNullOrEmpty(a.DownloadUrl32)
            || !string.IsNullOrEmpty(a.DownloadUrl64)
            || !string.IsNullOrEmpty(a.ReleaseApiUrl)
            || a.SectionId.Equals("renodx-dlss5", StringComparison.OrdinalIgnoreCase)
            || a.SectionId.Equals("renodx-dlss-sf", StringComparison.OrdinalIgnoreCase)); // managed by Renodx5AddonService

    internal enum MfgConflict { UniversalMfg, Extras }

    /// <summary>What keeps the MFG Unlock add-on out of a game folder: Universal MFG Unlocker, the Extras copy, or null.</summary>
    internal static MfgConflict? MfgUnlockConflict(string? installPath)
    {
        if (string.IsNullOrEmpty(installPath)) return null;
        if (Rtx40MfgService.KnownProxyNames.Any(n =>
            {
                var candidate = Path.Combine(installPath, n);
                return File.Exists(candidate) && File.Exists(candidate + ".original");
            })) return MfgConflict.UniversalMfg;
        return File.Exists(Path.Combine(ModInstallService.GetAddonDeployPath(installPath), "renodx-mfgunlock.addon64"))
            ? MfgConflict.Extras : null;
    }

    /// <summary>
    /// Shows the per-game addon selection popup.
    /// Returns the list of enabled addon package names, or null if cancelled.
    /// <paramref name="locked"/> addons are shown on and can't be changed ("Global + Select": the global addons, null in
    /// every other mode); they aren't in the returned list.
    /// </summary>
    public static async Task<List<string>?> ShowAsync(
        XamlRoot xamlRoot,
        IAddonPackService addonPackService,
        List<string>? currentSelection,
        PopupContext context,
        string? installPath = null,
        IReadOnlyCollection<string>? locked = null)
    {
        var availableAddons = addonPackService.AvailablePacks
            .Where(IsOffered)
            .ToList();

        // Include custom addons off the UI thread (directory scan)
        var customAddons = await Task.Run(() => addonPackService.GetCustomAddons());
        availableAddons.AddRange(customAddons);

        if (availableAddons.Count == 0)
        {
            var emptyDlg = new ContentDialog
            {
                Title = L("Select Addons"),
                Content = new TextBlock
                {
                    Text = L("No addons available."),
                    FontSize = 13,
                    Foreground = Brush(ResourceKeys.TextPrimaryBrush),
                },
                CloseButtonText = L("Close"),
                XamlRoot = xamlRoot,
                Background = Brush(ResourceKeys.SurfaceOverlayBrush),
                MinWidth = 750,
                RequestedTheme = ElementTheme.Dark,
            };
            emptyDlg.Resources["ContentDialogMaxWidth"] = 960.0;
            await DialogService.ShowSafeAsync(emptyDlg);
            return null;
        }

        var selected = new HashSet<string>(currentSelection ?? [], StringComparer.OrdinalIgnoreCase);

        var lockedNames = new HashSet<string>(locked ?? [], StringComparer.OrdinalIgnoreCase);
        selected.UnionWith(lockedNames);

        var layout = AddonPickerUi.Build(
            availableAddons,
            addonPackService,
            entry => selected.Contains(entry.PackageName),
            "",
            note: locked == null ? null : L("The greyed-out addons are the global ones. This game gets them plus what you turn on here."));

        foreach (var handle in layout.Cards)
        {
            var h = handle;
            var entry = h.Entry;
            var isCustom = entry.SectionId.StartsWith("custom-", StringComparison.OrdinalIgnoreCase);

            // Mutual exclusivity checks (dlss5 ↔ dlss-sf, mfgunlock ↔ RTX40MFG.asi / Extras)
            bool isMutuallyExclusive = entry.SectionId.Equals("renodx-dlss5", StringComparison.OrdinalIgnoreCase)
                                    || entry.SectionId.Equals("renodx-dlss-sf", StringComparison.OrdinalIgnoreCase)
                                    || entry.SectionId.Equals("mfgunlock", StringComparison.OrdinalIgnoreCase);
            string? mutualExclusivePeer = entry.SectionId.Equals("renodx-dlss5", StringComparison.OrdinalIgnoreCase)
                ? "DLSS Tool (ShortFuse)"
                : entry.SectionId.Equals("renodx-dlss-sf", StringComparison.OrdinalIgnoreCase)
                ? "DLSS5 Tool" : null;
            bool peerIsSelected = mutualExclusivePeer != null && selected.Contains(mutualExclusivePeer);

            var mfgConflict = entry.SectionId.Equals("mfgunlock", StringComparison.OrdinalIgnoreCase) ? MfgUnlockConflict(installPath) : null;
            bool rtx40MfgConflict = mfgConflict == MfgConflict.UniversalMfg;
            if (rtx40MfgConflict) peerIsSelected = true;

            bool extrasInstalledConflict = mfgConflict == MfgConflict.Extras;
            if (extrasInstalledConflict) peerIsSelected = true;

            if (peerIsSelected)
            {
                h.Toggle.IsEnabled = false;
                h.Toggle.Opacity = 0.35;
                ToolTipService.SetToolTip(h.Toggle, rtx40MfgConflict
                    ? L("Universal MFG Unlocker is already installed and conflicts with this addon. Remove it from the Extras section first.")
                    : extrasInstalledConflict
                    ? L("MFG Unlock is installed from the Extras section. Remove it there to change it here.")
                    : L("Disable {0} first to enable this addon.", mutualExclusivePeer));
            }

            bool isLocked = lockedNames.Contains(entry.PackageName);
            if (isLocked)
            {
                h.Toggle.IsEnabled = false;
                h.Card.Opacity = ShaderPopupHelper.LockedOpacity;
            }

            h.Toggle.Toggled += (_, _) => UIFactory.Safe(async () => {
                if (h.SuppressToggle) return;

                if (h.Toggle.IsOn)
                {
                    h.ErrorText.Visibility = Visibility.Collapsed;
                    if (!isCustom && !addonPackService.IsDownloaded(entry.PackageName))
                    {
                        h.Toggle.IsEnabled = false;
                        h.StatusText.Visibility = Visibility.Visible;
                        string? failure = null;
                        try
                        {
                            await addonPackService.DownloadAddonAsync(entry);
                            if (!addonPackService.IsDownloaded(entry.PackageName))
                                failure = L("Download failed. Check your connection and try again.");
                        }
                        catch (Exception ex)
                        {
                            CrashReporter.Log($"[AddonPopupHelper] Download failed for '{entry.PackageName}' — {ex.Message}");
                            failure = L("Download failed: {0}", ex.Message);
                        }
                        finally
                        {
                            h.StatusText.Visibility = Visibility.Collapsed;
                        }

                        if (failure != null)
                        {
                            h.ErrorText.Text = failure;
                            h.ErrorText.Visibility = Visibility.Visible;
                            h.SuppressToggle = true;
                            h.Toggle.IsOn = false;
                            h.SuppressToggle = false;
                            h.Toggle.IsEnabled = true;
                            return;
                        }
                        h.TickMark.Visibility = Visibility.Visible;
                        h.Toggle.IsEnabled = true;
                    }
                }
            });

            if (isMutuallyExclusive && mutualExclusivePeer != null)
            {
                var capturedPeerName = mutualExclusivePeer;
                h.Toggle.Toggled += (_, _) =>
                {
                    if (h.SuppressToggle) return;
                    var peer = layout.Cards.FirstOrDefault(c => c.Entry.PackageName.Equals(capturedPeerName, StringComparison.OrdinalIgnoreCase));
                    if (peer != null)
                    {
                        peer.Toggle.IsEnabled = !h.Toggle.IsOn;
                        peer.Toggle.Opacity = h.Toggle.IsOn ? 0.35 : 1.0;
                        ToolTipService.SetToolTip(peer.Toggle, h.Toggle.IsOn
                            ? L("Disable {0} first to enable this addon.", entry.PackageName)
                            : null);
                    }
                };
            }

            // If already selected but not yet downloaded, trigger staging download in the background
            if (h.Toggle.IsOn && !isCustom && !addonPackService.IsDownloaded(entry.PackageName))
            {
                h.Toggle.IsEnabled = false;
                h.StatusText.Visibility = Visibility.Visible;
                var capturedPeerBlocked = peerIsSelected || isLocked;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await addonPackService.DownloadAddonAsync(entry);
                        h.Toggle.DispatcherQueue?.TryEnqueue(() => h.TickMark.Visibility = Visibility.Visible);
                    }
                    catch (Exception ex)
                    {
                        CrashReporter.Log($"[AddonPopupHelper.ShowAsync] Addon download failed for '{entry.PackageName}' — {ex.Message}");
                    }
                    finally
                    {
                        h.Toggle.DispatcherQueue?.TryEnqueue(() =>
                        {
                            h.StatusText.Visibility = Visibility.Collapsed;
                            h.Toggle.IsEnabled = !capturedPeerBlocked;
                        });
                    }
                });
            }
        }

        var dlg = new ContentDialog
        {
            Title = L("Select Addons"),
            Content = layout.Root,
            PrimaryButtonText = L("Deploy"),
            CloseButtonText = L("Cancel"),
            XamlRoot = xamlRoot,
            Background = Brush(ResourceKeys.SurfaceOverlayBrush),
            MinWidth = 860,
            RequestedTheme = ElementTheme.Dark,
        };
        dlg.Resources["ContentDialogMaxWidth"] = 960.0;

        var dialogResult = await DialogService.ShowSafeAsync(dlg);
        if (dialogResult != ContentDialogResult.Primary)
            return null;

        var confirmed = new List<string>();
        foreach (var h in layout.Cards)
        {
            if (h.Toggle.IsOn && !lockedNames.Contains(h.Entry.PackageName))
                confirmed.Add(h.Entry.PackageName);
        }
        return confirmed;
    }

    /// <summary>
    /// Pure logic: computes the checkbox model for the popup.
    /// Returns one entry per available addon with its pre-checked state.
    /// Visible to tests via InternalsVisibleTo.
    /// </summary>
    internal static List<(string PackageName, bool IsChecked)> ComputeCheckboxModel(
        IReadOnlyList<AddonEntry> availableAddons,
        List<string>? currentSelection)
    {
        var selected = new HashSet<string>(currentSelection ?? [], StringComparer.OrdinalIgnoreCase);
        var model = new List<(string PackageName, bool IsChecked)>(availableAddons.Count);
        foreach (var addon in availableAddons)
            model.Add((addon.PackageName, selected.Contains(addon.PackageName)));
        return model;
    }

    /// <summary>Looks up a SolidColorBrush from the merged theme resource dictionaries.</summary>
    private static SolidColorBrush Brush(string key) =>
        (SolidColorBrush)Application.Current.Resources[key];
}
