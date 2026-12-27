using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

/// <summary>
/// Shows a selection dialog listing .ini files from the reshade-presets folder.
/// Selected presets are copied to the game's install folder on Deploy.
/// </summary>
public static class PresetPopupHelper
{
    public static readonly string PresetsDir = RhiPaths.Combine("inis", "reshade-presets");

    /// <summary>
    /// Shows the preset selection popup.
    /// Returns the list of selected preset filenames, or null if cancelled.
    /// </summary>
    public static Task<List<string>?> ShowAsync(XamlRoot xamlRoot) =>
        ShowPickerAsync(xamlRoot, PresetsDir, L("Select ReShade Presets"), L("No preset files found."), L("Presets from: "));

    /// <summary>The same popup for the user's own ReShade.ini files: one at a time, as it replaces the game's.</summary>
    public static async Task<string?> ShowReShadeIniAsync(XamlRoot xamlRoot) =>
        (await ShowPickerAsync(xamlRoot, ReShadeIniLibrary.Folder, L("Select ReShade.ini"), L("No ReShade.ini files found. They can have any name."),
            L("Files from: "), L("Replaces this game's ReShade.ini. The one there now is kept as {0}.", "ReShade.ini" + ReShadeIniLibrary.BackupSuffix),
            single: true))?.FirstOrDefault();

    private static async Task<List<string>?> ShowPickerAsync(XamlRoot xamlRoot, string folder, string title, string emptyText, string fromLabel,
        string? note = null, bool single = false)
    {
        Directory.CreateDirectory(folder);

        var iniFiles = Directory.GetFiles(folder, "*.ini")
            .Select(Path.GetFileName)
            .Where(f => f != null)
            .Cast<string>()
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (iniFiles.Count == 0)
        {
            var emptyPathLink = new TextBlock
            {
                FontSize = 11,
                Opacity = 0.6,
                Foreground = Brush(ResourceKeys.TextPrimaryBrush),
                TextWrapping = TextWrapping.Wrap,
            };
            var emptyLinkRun = new Microsoft.UI.Xaml.Documents.Hyperlink();
            emptyLinkRun.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = folder });
            emptyLinkRun.Click += (s, ev) =>
            {
                try { System.Diagnostics.Process.Start("explorer.exe", folder); }
                catch (Exception ex) { CrashReporter.Log($"[PresetPopupHelper.ShowAsync] Failed to open the folder — {ex.Message}"); }
            };
            emptyPathLink.Inlines.Add(emptyLinkRun);

            var emptyDlg = new ContentDialog
            {
                Title = title,
                Content = new StackPanel
                {
                    Spacing = 8,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = emptyText,
                            FontSize = 13,
                            Foreground = Brush(ResourceKeys.TextPrimaryBrush),
                        },
                        new TextBlock
                        {
                            Text = L("Place .ini files in:"),
                            FontSize = 11,
                            Opacity = 0.6,
                            Foreground = Brush(ResourceKeys.TextPrimaryBrush),
                        },
                        emptyPathLink,
                    },
                },
                PrimaryButtonText = L("Open Folder"),
                CloseButtonText = L("Cancel"),
                XamlRoot = xamlRoot,
                Background = Brush(ResourceKeys.SurfaceOverlayBrush),
                RequestedTheme = ElementTheme.Dark,
                MinWidth = 500,
            };

            var emptyResult = await DialogService.ShowSafeAsync(emptyDlg);
            if (emptyResult == ContentDialogResult.Primary)
            {
                try { System.Diagnostics.Process.Start("explorer.exe", folder); }
                catch (Exception ex) { CrashReporter.Log($"[PresetPopupHelper.ShowAsync] Failed to open the folder — {ex.Message}"); }
            }
            return null;
        }

        var panel = new StackPanel { Spacing = 4 };
        var checkBoxes = new List<(string FileName, CheckBox Box)>();

        var pathLink = new TextBlock
        {
            FontSize = 11,
            Opacity = 0.6,
            Foreground = Brush(ResourceKeys.TextPrimaryBrush),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 6),
        };
        pathLink.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = fromLabel });
        var linkRun = new Microsoft.UI.Xaml.Documents.Hyperlink();
        linkRun.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = folder });
        linkRun.Click += (s, e) =>
        {
            try { System.Diagnostics.Process.Start("explorer.exe", folder); }
            catch (Exception ex) { CrashReporter.Log($"[PresetPopupHelper.ShowAsync] Failed to open the folder — {ex.Message}"); }
        };
        pathLink.Inlines.Add(linkRun);
        panel.Children.Add(pathLink);
        if (note != null)
            panel.Children.Add(new TextBlock
            {
                Text = note,
                FontSize = 12,
                Opacity = 0.8,
                Foreground = Brush(ResourceKeys.TextPrimaryBrush),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 6),
            });

        foreach (var file in iniFiles)
        {
            var cb = new CheckBox
            {
                Content = new TextBlock
                {
                    Text = file,
                    FontSize = 13,
                    Foreground = Brush(ResourceKeys.TextPrimaryBrush),
                },
                IsChecked = false,
            };
            checkBoxes.Add((file, cb));
            panel.Children.Add(cb);
        }

        var scrollViewer = new ScrollViewer
        {
            Content = panel,
            MaxHeight = 500,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };

        var dlg = new ContentDialog
        {
            Title = title,
            Content = scrollViewer,
            PrimaryButtonText = L("Deploy"),
            IsPrimaryButtonEnabled = false,
            CloseButtonText = L("Cancel"),
            XamlRoot = xamlRoot,
            Background = Brush(ResourceKeys.SurfaceOverlayBrush),
            RequestedTheme = ElementTheme.Dark,
            MinWidth = 500,
        };

        // Enable Deploy only when at least one file is ticked
        foreach (var (_, box) in checkBoxes)
        {
            if (single)
                box.Checked += (s, e) => { foreach (var other in checkBoxes) if (other.Box != box) other.Box.IsChecked = false; };
            box.Checked += (s, e) => dlg.IsPrimaryButtonEnabled = checkBoxes.Any(cb => cb.Box.IsChecked == true);
            box.Unchecked += (s, e) => dlg.IsPrimaryButtonEnabled = checkBoxes.Any(cb => cb.Box.IsChecked == true);
        }

        var result = await DialogService.ShowSafeAsync(dlg);
        if (result != ContentDialogResult.Primary)
            return null;

        var selected = new List<string>();
        foreach (var (fileName, box) in checkBoxes)
        {
            if (box.IsChecked == true)
                selected.Add(fileName);
        }
        return selected;
    }

    /// <summary>
    /// Copies the selected preset .ini files to the game's install folder.
    /// </summary>
    public static int DeployPresets(List<string> selectedFiles, string installPath)
        => CopyPresets(selectedFiles, installPath).Count;

    internal static List<string> CopyPresets(IEnumerable<string> selectedFiles, string installPath)
    {
        var deployed = new List<string>();
        foreach (var fileName in selectedFiles)
        {
            try
            {
                var src = FileHelper.SafeCombine(PresetsDir, fileName);
                var dest = FileHelper.SafeCombine(installPath, fileName);
                if (src == null || dest == null || Path.GetFileName(fileName) != fileName)
                    throw new IOException("Invalid preset filename.");
                File.Copy(src, dest, overwrite: true);
                deployed.Add(dest);
                CrashReporter.Log($"[PresetPopupHelper.DeployPresets] Copied '{fileName}' to '{installPath}'");
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[PresetPopupHelper.DeployPresets] Failed to copy '{fileName}' — {ex.Message}");
            }
        }
        return deployed;
    }

    private static SolidColorBrush Brush(string key) =>
        (SolidColorBrush)Application.Current.Resources[key];
}
