using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

/// <summary>
/// Builds and shows the Addon Manager ContentDialog.
/// Displays all available addons with download/repository actions and status indicators.
/// Requirements: 2.2, 2.3, 2.4, 2.5, 2.6, 2.7, 4.3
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

        if (packs.Count == 0)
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
            emptyDlg.Resources["ContentDialogMaxWidth"] = 900.0;
            await DialogService.ShowSafeAsync(emptyDlg);
            return;
        }

        var panel = new StackPanel { Spacing = 8 };

        // Folder link at top
        var customFolderPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RHI", "Custom", "Addons");
        var folderLink = new HyperlinkButton
        {
            Content = L("Place custom .addon64/.addon32 files here"),
            FontSize = 11,
            Foreground = Brush(ResourceKeys.AccentBlueBrush),
            Padding = new Thickness(0),
            Margin = new Thickness(0, 0, 0, 4),
        };
        folderLink.Click += (_, _) =>
        {
            try
            {
                Directory.CreateDirectory(customFolderPath);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = customFolderPath,
                    UseShellExecute = true,
                });
            }
            catch (Exception ex) { CrashReporter.Log($"[AddonManagerDialog.ShowAsync] Failed to open custom addon folder '{customFolderPath}' — {ex.Message}"); }
        };
        panel.Children.Add(folderLink);

        foreach (var entry in packs)
        {
            var row = BuildAddonRow(entry, addonPackService, xamlRoot, enabledAddons, onEnabledChanged);
            panel.Children.Add(row);
        }

        // Custom addons section
        var customAddons = addonPackService.GetCustomAddons();
        if (customAddons.Count > 0)
        {
            panel.Children.Add(new TextBlock
            {
                Text = L("Custom Addons"),
                FontSize = 12,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = Brush(ResourceKeys.TextPrimaryBrush),
                Opacity = 0.6,
                Margin = new Thickness(0, 12, 0, 4),
            });

            foreach (var entry in customAddons)
            {
                var row = BuildAddonRow(entry, addonPackService, xamlRoot, enabledAddons, onEnabledChanged);
                panel.Children.Add(row);
            }
        }

        var scrollViewer = new ScrollViewer
        {
            Content = panel,
            MaxHeight = 600,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };

        var dlg = new ContentDialog
        {
            Title = L("ReShade Addon Manager"),
            Content = scrollViewer,
            CloseButtonText = L("Close"),
            XamlRoot = xamlRoot,
            Background = Brush(ResourceKeys.SurfaceOverlayBrush),
            MinWidth = 820,
            RequestedTheme = ElementTheme.Dark,
        };
        // ContentDialog caps its width at ~548 px unless this is raised (MinWidth alone does nothing)
        dlg.Resources["ContentDialogMaxWidth"] = 900.0;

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

    /// <summary>
    /// Builds a single addon row. Toggle on = download (if needed) + enable.
    /// Toggle off = disable (files stay in staging). No separate Download/Update buttons.
    /// Repository-only entries get a link.
    /// </summary>
    private static Border BuildAddonRow(AddonEntry entry, IAddonPackService addonPackService,
        XamlRoot xamlRoot, List<string> enabledAddons, Action onEnabledChanged)
    {
        var isCustomAddon = entry.SectionId.StartsWith("custom-", StringComparison.OrdinalIgnoreCase);
        var isDownloaded = isCustomAddon || addonPackService.IsDownloaded(entry.PackageName);
        var actionType = GetActionType(entry);
        if (isCustomAddon) actionType = "download"; // Custom addons use toggle without download
        var isEnabled = enabledAddons.Contains(entry.PackageName, StringComparer.OrdinalIgnoreCase);

        // Left side: name (with green ✓ if downloaded) + description
        var textPanel = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };

        var nameRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        nameRow.Children.Add(new TextBlock
        {
            Text = entry.PackageName,
            FontSize = 13,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = Brush(ResourceKeys.TextPrimaryBrush),
        });
        var versionLabel = addonPackService.GetVersionLabel(entry.SectionId);
        if (!string.IsNullOrEmpty(versionLabel))
            nameRow.Children.Add(new TextBlock
            {
                Text = versionLabel,
                FontSize = 11,
                Foreground = Brush(ResourceKeys.TextSecondaryBrush),
                VerticalAlignment = VerticalAlignment.Center,
                Opacity = 0.7,
            });
        var tickMark = new TextBlock
        {
            Text = "✓",
            FontSize = 13,
            Foreground = Brush(ResourceKeys.AccentGreenBrush),
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = isDownloaded ? Visibility.Visible : Visibility.Collapsed,
        };
        ToolTipService.SetToolTip(tickMark, isCustomAddon ? L("Local file.") : L("Downloaded."));
        nameRow.Children.Add(tickMark);
        textPanel.Children.Add(nameRow);

        if (!string.IsNullOrEmpty(entry.PackageDescription))
        {
            textPanel.Children.Add(new TextBlock
            {
                Text = L(entry.PackageDescription),
                FontSize = 11,
                Opacity = 0.6,
                Foreground = Brush(ResourceKeys.TextPrimaryBrush),
                TextWrapping = TextWrapping.Wrap,
            });
        }

        // "How to use" link when the entry has both a download URL and a repository/wiki URL
        if (!string.IsNullOrEmpty(entry.RepositoryUrl) && actionType == "download")
        {
            textPanel.Children.Add(new HyperlinkButton
            {
                Content = L("How to use"),
                NavigateUri = new Uri(entry.RepositoryUrl),
                FontSize = 11,
                Foreground = Brush(ResourceKeys.AccentBlueBrush),
                Padding = new Thickness(0),
            });
        }

        // Shown under the description when a download fails
        var errorText = new TextBlock
        {
            FontSize = 11,
            Foreground = Brush(ResourceKeys.AccentRedBrush),
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
        };
        textPanel.Children.Add(errorText);

        // Right side: toggle or repository link
        FrameworkElement rightElement;

        if (actionType == "download")
        {
            bool suppressToggle = false;

            var toggle = new ToggleSwitch
            {
                IsOn = isEnabled,
                OnContent = L("On"),
                OffContent = L("Off"),
                VerticalAlignment = VerticalAlignment.Center,
            };
            ToolTipService.SetToolTip(toggle, L("On: downloads the addon if needed and adds it to the global addon set used by games set to Global addons."
                + "\nOff: removes it from that set. Downloaded files are kept."));

            toggle.Toggled += async (s, ev) =>
            {
                if (suppressToggle) return;

                if (toggle.IsOn)
                {
                    errorText.Visibility = Visibility.Collapsed;
                    // Download if not already staged (skip for custom addons — they're local files)
                    if (!isCustomAddon && !addonPackService.IsDownloaded(entry.PackageName))
                    {
                        toggle.IsEnabled = false;
                        string? failure = null;
                        try
                        {
                            await addonPackService.DownloadAddonAsync(entry);
                            // The service logs and swallows most errors, so check the result
                            if (!addonPackService.IsDownloaded(entry.PackageName))
                                failure = L("Download failed. Check your connection and try again.");
                        }
                        catch (Exception ex)
                        {
                            CrashReporter.Log($"[AddonManagerDialog.BuildAddonRow] Download failed for '{entry.PackageName}' — {ex.Message}");
                            failure = L("Download failed: {0}", ex.Message);
                        }

                        if (failure != null)
                        {
                            CrashReporter.Log($"[AddonManagerDialog.BuildAddonRow] '{entry.PackageName}' not enabled — download failed");
                            errorText.Text = failure;
                            errorText.Visibility = Visibility.Visible;
                            suppressToggle = true;
                            toggle.IsOn = false;
                            suppressToggle = false;
                            toggle.IsEnabled = true;
                            return;
                        }
                        tickMark.Visibility = Visibility.Visible;
                        toggle.IsEnabled = true;
                    }

                    if (!enabledAddons.Contains(entry.PackageName, StringComparer.OrdinalIgnoreCase))
                        enabledAddons.Add(entry.PackageName);
                    onEnabledChanged();
                }
                else
                {
                    // Disable — files stay in staging
                    enabledAddons.RemoveAll(n => n.Equals(entry.PackageName, StringComparison.OrdinalIgnoreCase));
                    onEnabledChanged();
                }
            };

            rightElement = toggle;

            // If already enabled but not yet downloaded (selected in a previous session before staging
            // completed), trigger the download now so deploy doesn't skip it.
            if (isEnabled && !isCustomAddon && !addonPackService.IsDownloaded(entry.PackageName))
            {
                toggle.IsEnabled = false;
                var capturedEntry2 = entry;
                var capturedTick2 = tickMark;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await addonPackService.DownloadAddonAsync(capturedEntry2);
                        toggle.DispatcherQueue?.TryEnqueue(() => capturedTick2.Visibility = Visibility.Visible);
                    }
                    catch (Exception ex) { CrashReporter.Log($"[AddonManagerDialog.BuildAddonRow] Addon download failed for '{capturedEntry2.PackageName}' — {ex.Message}"); }
                    finally
                    {
                        toggle.DispatcherQueue?.TryEnqueue(() => toggle.IsEnabled = true);
                    }
                });
            }
        }
        else if (actionType == "repository")
        {
            rightElement = new HyperlinkButton
            {
                Content = L("Repository"),
                NavigateUri = new Uri(entry.RepositoryUrl!),
                FontSize = 11,
                Foreground = Brush(ResourceKeys.AccentBlueBrush),
                HorizontalAlignment = HorizontalAlignment.Right,
            };
        }
        else
        {
            rightElement = new TextBlock();
        }

        // Compose the row: [text] [toggle/link]
        var rowGrid = new Grid { ColumnSpacing = 12 };
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(textPanel, 0);
        Grid.SetColumn(rightElement, 1);
        rowGrid.Children.Add(textPanel);
        rowGrid.Children.Add(rightElement);

        return new Border
        {
            Child = rowGrid,
            Padding = new Thickness(10, 8, 10, 8),
            CornerRadius = new CornerRadius(6),
            Background = Brush(ResourceKeys.SurfaceRaisedBrush),
            BorderBrush = Brush(ResourceKeys.BorderSubtleBrush),
            BorderThickness = new Thickness(1),
        };
    }

    /// <summary>Looks up a SolidColorBrush from the merged theme resource dictionaries.</summary>
    private static SolidColorBrush Brush(string key) =>
        (SolidColorBrush)Application.Current.Resources[key];
}
