using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

/// <summary>
/// Builds and shows the global ReShade Addon Manager ContentDialog.
/// Uses the shared categorized two-column card grid (<see cref="AddonPickerUi"/>).
/// </summary>
public static class AddonManagerDialog
{
    /// <summary>
    /// Shows the Addon Manager Window as a ContentDialog.
    /// </summary>
    /// <param name="enabledAddons">The current globally-enabled addon list (persisted in settings).</param>
    /// <param name="onEnabledChanged">Called when the enabled set changes so the caller can persist and redeploy.</param>
    public static async Task ShowAsync(XamlRoot xamlRoot, IAddonPackService addonPackService,
        List<string> enabledAddons, Action onEnabledChanged)
    {
        var packs = addonPackService.AvailablePacks
            .Where(e => !e.HideFromPicker && GetActionType(e) == "download")
            .ToList();

        var customAddons = await Task.Run(() => addonPackService.GetCustomAddons());
        var allEntries = new List<AddonEntry>(packs.Count + customAddons.Count);
        allEntries.AddRange(packs);
        allEntries.AddRange(customAddons);

        if (allEntries.Count == 0)
        {
            var emptyDlg = new ContentDialog
            {
                Title = L("ReShade Addon Manager"),
                Content = new TextBlock
                {
                    Text = L("No addons available. Try refreshing."),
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
            return;
        }

        var tooltip = L("On: downloads the addon if needed and adds it to the global addon set used by games set to Global addons."
            + "\nOff: removes it from that set. Downloaded files are kept.");

        var layout = AddonPickerUi.Build(
            allEntries,
            addonPackService,
            entry => enabledAddons.Contains(entry.PackageName, StringComparer.OrdinalIgnoreCase),
            tooltip);

        foreach (var handle in layout.Cards)
        {
            var h = handle;
            var entry = h.Entry;
            var isCustom = entry.SectionId.StartsWith("custom-", StringComparison.OrdinalIgnoreCase);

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
                            CrashReporter.Log($"[AddonManagerDialog] Download failed for '{entry.PackageName}' — {ex.Message}");
                            failure = L("Download failed: {0}", ex.Message);
                        }
                        finally
                        {
                            h.StatusText.Visibility = Visibility.Collapsed;
                        }

                        if (failure != null)
                        {
                            CrashReporter.Log($"[AddonManagerDialog] '{entry.PackageName}' not enabled — download failed");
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

                    if (!enabledAddons.Contains(entry.PackageName, StringComparer.OrdinalIgnoreCase))
                        enabledAddons.Add(entry.PackageName);
                    onEnabledChanged();
                }
                else
                {
                    enabledAddons.RemoveAll(n => n.Equals(entry.PackageName, StringComparison.OrdinalIgnoreCase));
                    onEnabledChanged();
                }
            });

            // If already enabled but not yet downloaded (selected in a previous session before staging
            // completed), trigger the download now so deploy doesn't skip it.
            if (h.Toggle.IsOn && !isCustom && !addonPackService.IsDownloaded(entry.PackageName))
            {
                h.Toggle.IsEnabled = false;
                h.StatusText.Visibility = Visibility.Visible;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await addonPackService.DownloadAddonAsync(entry);
                        h.Toggle.DispatcherQueue?.TryEnqueue(() => h.TickMark.Visibility = Visibility.Visible);
                    }
                    catch (Exception ex)
                    {
                        CrashReporter.Log($"[AddonManagerDialog] Addon download failed for '{entry.PackageName}' — {ex.Message}");
                    }
                    finally
                    {
                        h.Toggle.DispatcherQueue?.TryEnqueue(() =>
                        {
                            h.StatusText.Visibility = Visibility.Collapsed;
                            h.Toggle.IsEnabled = true;
                        });
                    }
                });
            }
        }

        var dlg = new ContentDialog
        {
            Title = L("ReShade Addon Manager"),
            Content = layout.Root,
            CloseButtonText = L("Close"),
            XamlRoot = xamlRoot,
            Background = Brush(ResourceKeys.SurfaceOverlayBrush),
            MinWidth = 860,
            RequestedTheme = ElementTheme.Dark,
        };
        // ContentDialog caps its width at ~548 px unless this is raised (MinWidth alone does nothing)
        dlg.Resources["ContentDialogMaxWidth"] = 960.0;

        await DialogService.ShowSafeAsync(dlg);
    }

    /// <summary>
    /// Determines the action type for an addon entry.
    /// Returns "download" if any download URL is present, "repository" if only RepositoryUrl, or "none".
    /// </summary>
    internal static string GetActionType(AddonEntry entry)
    {
        if (!string.IsNullOrEmpty(entry.DownloadUrl) ||
            !string.IsNullOrEmpty(entry.DownloadUrl32) ||
            !string.IsNullOrEmpty(entry.DownloadUrl64) ||
            !string.IsNullOrEmpty(entry.ReleaseApiUrl))
            return "download";

        // renodx-dlss5 and renodx-dlss-sf are managed by Renodx5AddonService — treat as downloadable
        if (entry.SectionId.Equals("renodx-dlss5", StringComparison.OrdinalIgnoreCase)
            || entry.SectionId.Equals("renodx-dlss-sf", StringComparison.OrdinalIgnoreCase))
            return "download";

        if (!string.IsNullOrEmpty(entry.RepositoryUrl))
            return "repository";

        return "none";
    }

    /// <summary>Looks up a SolidColorBrush from the merged theme resource dictionaries.</summary>
    private static SolidColorBrush Brush(string key) =>
        (SolidColorBrush)Application.Current.Resources[key];
}
