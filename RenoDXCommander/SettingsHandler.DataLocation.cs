// SettingsHandler.DataLocation.cs -- "Data location" card in Settings › Tools & Maintenance.
// Lets existing users switch between %LocalAppData%\RHI (default) and <installDir>\Data (self-contained),
// copying their existing data with a progress dialog, optionally deleting the old folder, and restarting RHI.
// Built in C# (XAML constraint), inserted the first time Settings opens and refreshed on each open.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public partial class SettingsHandler
{
    private Border? _dataLocationCard;
    private TextBlock? _dataLocationModeText;
    private TextBlock? _dataLocationPathText;
    private TextBlock? _dataLocationNote;
    private TextBlock? _dataLocationStatus;
    private Button? _dataLocationSwitchBtn;
    private bool _dataLocationCardFailed;
    private bool _dataLocationBusy;

    private void EnsureDataLocationCard()
    {
        if (_dataLocationCard != null) { RefreshDataLocationCard(); return; }
        if (_dataLocationCardFailed) return;
        try
        {
            StackPanel? section = null;
            foreach (var child in _window.SettingsCardsPanel.Children)
                if (child is StackPanel sp && sp.Tag is string t && t == "Section:Tools") { section = sp; break; }
            if (section == null)
            {
                _dataLocationCardFailed = true;
                CrashReporter.Log("[SettingsHandler.EnsureDataLocationCard] Tools section not found — card not added");
                return;
            }

            var card = new Border { Style = FindStyle("SettingsCardStyle") };
            var body = new StackPanel { Spacing = 10 };
            card.Child = body;

            body.Children.Add(MakeCardHead(L("Data location"),
                L("Choose whether RHI stores its settings, logs, caches and downloaded mods in AppData or inside its own installation folder."),
                L("By default RHI stores all of its data in %LocalAppData%\\RHI. Switching to the installation folder keeps everything "
                  + "in a Data subfolder next to RHI.exe (enabled by a portable.mode file) and writes nothing to AppData. "
                  + "Requires write access to the installation folder (move RHI out of Program Files or use Admin Mode).")));

            body.Children.Add(MakeTwoColumns(out var left, out var right));

            // Left: current mode + path + open folder
            var modeRow = new Grid { ColumnSpacing = 10 };
            modeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            modeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = 210 });
            modeRow.Children.Add(new TextBlock
            {
                Text = L("Current location"),
                Style = FindStyle("SettingsLabelStyle"),
                VerticalAlignment = VerticalAlignment.Center,
            });
            _dataLocationModeText = new TextBlock
            {
                Style = FindStyle("SettingsLabelStyle"),
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(_dataLocationModeText, 1);
            modeRow.Children.Add(_dataLocationModeText);
            left.Children.Add(modeRow);

            _dataLocationPathText = new TextBlock
            {
                Style = FindStyle("SettingsHelpStyle"),
                IsTextSelectionEnabled = true,
                TextWrapping = TextWrapping.Wrap,
            };
            left.Children.Add(_dataLocationPathText);

            var openBtn = new Button
            {
                Content = L("Open data folder"),
                Style = FindStyle("SettingsButtonStyle"),
                Foreground = UIFactory.Brush(ResourceKeys.SettingsLabelBrush),
            };
            openBtn.Click += (_, _) =>
            {
                try
                {
                    Directory.CreateDirectory(RhiPaths.DataDir);
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = RhiPaths.DataDir,
                        UseShellExecute = true,
                    });
                }
                catch (Exception ex) { CrashReporter.Log($"[SettingsHandler.DataLocation.Open] {ex.Message}"); }
            };
            left.Children.Add(openBtn);

            // Right: switch button + warning/status
            _dataLocationSwitchBtn = MakeSgdbButton("", "SettingsPrimaryButtonStyle", "SettingsButtonBlueBrush",
                L("Move RHI's data between AppData and RHI's installation folder."));
            _dataLocationSwitchBtn.Click += async (_, _) =>
            {
                try { await SwitchDataLocationAsync(); }
                catch (Exception ex) { CrashReporter.Log($"[SettingsHandler.SwitchDataLocation] {ex.GetType().Name}: {ex.Message}"); }
            };

            var btnWrap = new WrapPanel { HorizontalSpacing = 8, VerticalSpacing = 8 };
            btnWrap.Children.Add(_dataLocationSwitchBtn);
            right.Children.Add(btnWrap);

            _dataLocationNote = new TextBlock
            {
                Style = FindStyle("SettingsHelpStyle"),
                Foreground = UIFactory.Brush(ResourceKeys.AccentAmberBrush),
                TextWrapping = TextWrapping.Wrap,
                Visibility = Visibility.Collapsed,
            };
            right.Children.Add(_dataLocationNote);

            _dataLocationStatus = new TextBlock
            {
                Style = FindStyle("SettingsHelpStyle"),
                TextWrapping = TextWrapping.Wrap,
                Visibility = Visibility.Collapsed,
            };
            right.Children.Add(_dataLocationStatus);

            // Insert after Backup and restore (else after Game library, else right after the heading)
            int insertAt = 1;
            for (int i = 0; i < section.Children.Count; i++)
                if (section.Children[i] is Border { Child: Panel p }
                    && ((_backupStatus != null && ContainsDeep(p, _backupStatus))
                        || (_customFoldersList != null && p.Children.Contains(_customFoldersList))))
                    insertAt = i + 1;
            section.Children.Insert(Math.Min(insertAt, section.Children.Count), card);
            _dataLocationCard = card;
            RefreshDataLocationCard();
        }
        catch (Exception ex)
        {
            _dataLocationCardFailed = true;
            CrashReporter.Log($"[SettingsHandler.EnsureDataLocationCard] Failed — {ex.Message}");
        }
    }

    private void RefreshDataLocationCard()
    {
        if (_dataLocationModeText == null || _dataLocationPathText == null || _dataLocationSwitchBtn == null || _dataLocationNote == null)
            return;

        bool isLocal = RhiPaths.IsLocalMode;
        _dataLocationModeText.Text = isLocal ? L("Installation folder") : L("AppData folder");
        _dataLocationPathText.Text = RhiPaths.DataDir;
        _dataLocationSwitchBtn.Content = isLocal
            ? L("Switch to AppData folder...")
            : L("Switch to installation folder...");

        if (!isLocal && !RhiPaths.CanWriteLocalFolder(out var reason))
        {
            _dataLocationSwitchBtn.IsEnabled = false;
            _dataLocationNote.Text = reason ?? "";
            _dataLocationNote.Visibility = Visibility.Visible;
        }
        else
        {
            _dataLocationSwitchBtn.IsEnabled = !_dataLocationBusy;
            _dataLocationNote.Visibility = Visibility.Collapsed;
        }
    }

    private async Task SwitchDataLocationAsync()
    {
        if (_dataLocationBusy) return;
        var xamlRoot = _window.Content?.XamlRoot;
        if (xamlRoot == null) return;

        bool switchToLocal = !RhiPaths.IsLocalMode;
        string sourceDir = RhiPaths.DataDir;
        string targetDir = switchToLocal ? RhiPaths.LocalDataDir : RhiPaths.AppDataDir;

        if (switchToLocal && !RhiPaths.CanWriteLocalFolder(out var localErr))
        {
            SetDataLocationStatus(localErr ?? L("Installation folder is not writable."), isError: true);
            return;
        }
        if (!switchToLocal && !RhiPaths.CanWriteDirectory(targetDir, out var appDataErr))
        {
            SetDataLocationStatus(appDataErr ?? L("AppData folder is not writable."), isError: true);
            return;
        }

        _dataLocationBusy = true;
        RefreshDataLocationCard();
        SetDataLocationStatus(L("Scanning RHI data folder..."), isError: false);

        try
        {
            var scan = await Task.Run(() => DataLocationMigrationService.Scan(sourceDir, targetDir));
            SetDataLocationStatus("", isError: false);

            // Confirm dialog
            var panel = new StackPanel { Spacing = 12, MaxWidth = 520 };
            panel.Children.Add(new TextBlock
            {
                Text = switchToLocal
                    ? L("Move RHI's data from AppData into a Data folder inside RHI's installation directory. RHI will restart when done.")
                    : L("Move RHI's data from the installation folder back to your Windows AppData folder. RHI will restart when done."),
                TextWrapping = TextWrapping.Wrap,
            });
            panel.Children.Add(new TextBlock
            {
                Text = L("From: {0}\nTo: {1}\nSize: {2} ({3} files)",
                    sourceDir, targetDir, DataLocationMigrationService.FormatBytes(scan.TotalBytes), scan.FileCount),
                FontSize = 12,
                Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
                TextWrapping = TextWrapping.Wrap,
            });

            // Destination already has data? Let user choose whether to copy/overwrite or keep destination's existing data.
            RadioButtons? existingChoice = null;
            if (scan.TargetHasExistingData)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = L("The destination folder already contains files."),
                    Foreground = UIFactory.Brush(ResourceKeys.AccentAmberBrush),
                    TextWrapping = TextWrapping.Wrap,
                });
                existingChoice = new RadioButtons { SelectedIndex = 0 };
                existingChoice.Items.Add(L("Copy current data there (overwrite existing files)"));
                existingChoice.Items.Add(L("Switch without copying (use the data already there)"));
                panel.Children.Add(existingChoice);
            }

            var deleteOldCheck = new CheckBox
            {
                Content = L("Delete the old folder after moving"),
                IsChecked = true,
            };
            if (existingChoice != null)
            {
                existingChoice.SelectionChanged += (_, _) =>
                {
                    bool copying = existingChoice.SelectedIndex == 0;
                    deleteOldCheck.IsEnabled = copying;
                    if (!copying) deleteOldCheck.IsChecked = false;
                };
            }
            panel.Children.Add(deleteOldCheck);

            var confirm = new ContentDialog
            {
                Title = switchToLocal ? L("Switch to installation folder") : L("Switch to AppData folder"),
                Content = panel,
                PrimaryButtonText = L("Switch and restart"),
                CloseButtonText = L("Cancel"),
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = xamlRoot,
            };

            if (await DialogService.ShowSafeAsync(confirm) != ContentDialogResult.Primary)
                return;

            bool shouldCopy = existingChoice == null || existingChoice.SelectedIndex == 0;
            bool deleteOld = shouldCopy && deleteOldCheck.IsChecked == true;

            // Space check when copying
            const long safetyMarginBytes = 50L * 1024 * 1024;
            if (shouldCopy && scan.TargetFreeBytes >= 0 && scan.TargetFreeBytes < scan.TotalBytes + safetyMarginBytes)
            {
                SetDataLocationStatus(
                    L("Not enough free disk space on the target drive (need {0}, available {1}).",
                        DataLocationMigrationService.FormatBytes(scan.TotalBytes + safetyMarginBytes),
                        DataLocationMigrationService.FormatBytes(scan.TargetFreeBytes)),
                    isError: true);
                return;
            }

            // Flush latest settings, library, and window bounds before copying
            ViewModel.SaveSettingsPublic();
            ViewModel.FlushPendingSaves();
            if (!ViewModel.IsLoading)
            {
                ViewModel.SaveLibraryPublic();
                await Task.Run(ViewModel.FlushSaveLibrary);
            }

            if (shouldCopy)
            {
                var progText = new TextBlock { Text = L("Copying files..."), TextWrapping = TextWrapping.Wrap };
                var progBar = new ProgressBar { Minimum = 0, Maximum = Math.Max(1, scan.FileCount), Value = 0 };
                var progStack = new StackPanel { Spacing = 10, MinWidth = 380 };
                progStack.Children.Add(progText);
                progStack.Children.Add(progBar);

                var progDlg = new ContentDialog
                {
                    Title = L("Moving RHI data"),
                    Content = progStack,
                    XamlRoot = xamlRoot,
                };

                var progress = new Progress<(int Done, int Total, string CurrentFile)>(p =>
                {
                    _window.DispatcherQueue.TryEnqueue(() =>
                    {
                        progBar.Maximum = Math.Max(1, p.Total);
                        progBar.Value = p.Done;
                        progText.Text = p.Total > 0
                            ? L("Copying {0} of {1}...", p.Done, p.Total)
                            : L("Copying files...");
                    });
                });

                DataLocationCopyResult copyResult;
                await using (var session = await DialogService.ShowProgressAsync(progDlg))
                {
                    copyResult = await Task.Run(() =>
                        DataLocationMigrationService.CopyData(sourceDir, targetDir, progress));
                }

                if (!copyResult.Success)
                {
                    SetDataLocationStatus(L("Move failed: {0}", copyResult.Error ?? L("Unknown error")), isError: true);
                    return;
                }
            }
            else
            {
                Directory.CreateDirectory(targetDir);
            }

            // Flip the portable.mode marker only after copy verification succeeds
            RhiPaths.SetLocalModeMarker(switchToLocal);
            CrashReporter.Log($"[SettingsHandler.SwitchDataLocation] Switched to {(switchToLocal ? "LocalDataDir" : "AppDataDir")} ('{targetDir}'), deleteOld={deleteOld}");

            if (deleteOld)
            {
                await Task.Run(() => DataLocationMigrationService.TryDeleteDirectoryBestEffort(sourceDir));
                // Always stage deferred cleanup so the restarted RHI removes any final log file flushed on exit
                DataLocationMigrationService.StageDeferredCleanup(targetDir, sourceDir);
            }

            // Restart RHI without re-saving settings to the old folder
            if (!_window.RestartRhi(openSettings: false, saveSettings: false))
            {
                SetDataLocationStatus(L("Switched data location. Please close and reopen RHI to finish."), isError: false);
            }
        }
        finally
        {
            _dataLocationBusy = false;
            RefreshDataLocationCard();
        }
    }

    private void SetDataLocationStatus(string text, bool isError)
    {
        if (_dataLocationStatus == null) return;
        _dataLocationStatus.Text = text;
        _dataLocationStatus.Foreground = UIFactory.Brush(isError ? ResourceKeys.AccentRedBrush : ResourceKeys.TextSecondaryBrush);
        _dataLocationStatus.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }
}
