// MassDlssDeployDialog.cs — Batch DLSS & Streamline deployment dialog
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

/// <summary>
/// Builds and shows the Mass DLSS & Streamline batch deploy dialog.
/// Allows users to select games and deploy specific DLSS/Streamline versions to all at once.
/// </summary>
public class MassDlssDeployDialog
{
    private readonly MainViewModel _viewModel;
    private readonly IDlssStreamlineService _dlssService;
    private readonly XamlRoot _xamlRoot;
    private readonly Action? _onComplete;

    // Shown in the combos and compared with SelectedItem in this file only (the language can't change while RHI runs)
    private static string NoneOption => L("None");
    private static string DefaultOption => L("Default (Restore)");
    private static string CustomOption => L("Custom");

    public MassDlssDeployDialog(MainViewModel viewModel, IDlssStreamlineService dlssService, XamlRoot xamlRoot, Action? onComplete = null)
    {
        _viewModel = viewModel;
        _dlssService = dlssService;
        _xamlRoot = xamlRoot;
        _onComplete = onComplete;
    }

    public async Task ShowAsync()
    {
        // ── Build eligible game list (games with DLSS or Streamline detected) ──
        var eligibleCards = _viewModel.AllCards
            .Where(c => c.HasAnyDlssStreamline && !c.IsHidden)
            .OrderBy(c => c.GameName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (eligibleCards.Count == 0)
        {
            var emptyDialog = new ContentDialog
            {
                Title = L("No DLSS/Streamline Games"),
                Content = L("No games with DLSS or Streamline DLLs were detected.\nRun a Full Refresh to scan for them."),
                CloseButtonText = L("OK"),
                XamlRoot = _xamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };
            await DialogService.ShowSafeAsync(emptyDialog);
            return;
        }

        // ── Left side: Game checkboxes ──
        var checkBoxes = new List<CheckBox>();
        var gameListPanel = new StackPanel { Spacing = 2 };

        foreach (var card in eligibleCards)
        {
            var isV1 = IsV1Game(card);
            var cb = new CheckBox
            {
                Content = card.GameName,
                FontSize = 12,
                IsEnabled = !isV1,
                Foreground = UIFactory.ThemedBrush(isV1
                    ? Windows.UI.Color.FromArgb(255, 120, 120, 120)
                    : Windows.UI.Color.FromArgb(255, 220, 220, 220)),
            };
            if (isV1)
                ToolTipService.SetToolTip(cb, L("Skipped — v1.x DLSS/Streamline not compatible with newer versions"));
            checkBoxes.Add(cb);
            gameListPanel.Children.Add(cb);
        }

        var selectAllBtn = new Button
        {
            Content = L("Select All"), FontSize = 11, Padding = new Thickness(8, 4, 8, 4),
            Background = UIFactory.ThemedBrush(Windows.UI.Color.FromArgb(255, 30, 40, 60)),
            Foreground = UIFactory.ThemedBrush(Windows.UI.Color.FromArgb(255, 180, 190, 220)),
            CornerRadius = new CornerRadius(6),
        };
        selectAllBtn.Click += (_, _) => { foreach (var cb in checkBoxes) if (cb.IsEnabled) cb.IsChecked = true; };

        var deselectAllBtn = new Button
        {
            Content = L("Deselect All"), FontSize = 11, Padding = new Thickness(8, 4, 8, 4),
            Background = UIFactory.ThemedBrush(Windows.UI.Color.FromArgb(255, 30, 40, 60)),
            Foreground = UIFactory.ThemedBrush(Windows.UI.Color.FromArgb(255, 180, 190, 220)),
            CornerRadius = new CornerRadius(6),
        };
        deselectAllBtn.Click += (_, _) => { foreach (var cb in checkBoxes) cb.IsChecked = false; };

        var buttonRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 0, 0, 8) };
        buttonRow.Children.Add(selectAllBtn);
        buttonRow.Children.Add(deselectAllBtn);

        var leftPanel = new StackPanel { Spacing = 0, Width = 280 };
        leftPanel.Children.Add(buttonRow);
        leftPanel.Children.Add(new ScrollViewer
        {
            Content = gameListPanel,
            MaxHeight = 400,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        });

        // ── Right side: Version dropdowns (pre-populated with saved defaults) ──
        var settings = _viewModel.Settings;
        var dlssCombo  = BuildVersionCombo(_dlssService.DlssVersions,       settings.DefaultDlssVersion,  includeDriverOverride: true, currentDriverOverride: settings.DefaultSrDriverOverride);
        var dlssdCombo = BuildVersionCombo(_dlssService.DlssdVersions,      settings.DefaultDlssdVersion, includeDriverOverride: true, currentDriverOverride: settings.DefaultRrDriverOverride);
        var dlssgCombo = BuildVersionCombo(_dlssService.DlssgVersions,      settings.DefaultDlssgVersion, includeDriverOverride: true, currentDriverOverride: settings.DefaultFgDriverOverride);
        var slCombo    = BuildVersionCombo(_dlssService.StreamlineVersions,  settings.DefaultStreamlineVersion);

        // WinUI 3 ContentDialog ComboBoxes can leave stale text rendered in ContentPresenter when
        // switching selections; force ContentPresenter to rebind to the new SelectedItem cleanly.
        static void RefreshComboPresenter(ComboBox cb)
        {
            cb.SelectionChanged += (_, _) =>
            {
                if (FindDescendant<ContentPresenter>(cb, "ContentPresenter") is { } cp)
                {
                    cp.Content = null;
                    cp.Content = cb.SelectedItem;
                }
            };
        }
        RefreshComboPresenter(dlssCombo);
        RefreshComboPresenter(dlssdCombo);
        RefreshComboPresenter(dlssgCombo);
        RefreshComboPresenter(slCombo);

        // ── Preset dropdowns (pre-populated with saved defaults) ──
        var srPresetCombo = BuildPresetCombo(DlssPresetService.SrPresets, settings.DefaultSrPreset);
        var rrPresetCombo = BuildPresetCombo(DlssPresetService.RrPresets, settings.DefaultRrPreset);
        var fgPresetCombo = BuildPresetCombo(DlssPresetService.FgPresets, settings.DefaultFgPreset);
        RefreshComboPresenter(srPresetCombo);
        RefreshComboPresenter(rrPresetCombo);
        RefreshComboPresenter(fgPresetCombo);

        var rightPanel = new StackPanel { Spacing = 8, Width = 320 };
        rightPanel.Children.Add(BuildDropdownSection(L("DLSS Super Resolution"), dlssCombo));
        rightPanel.Children.Add(BuildDropdownSection(L("DLSS Ray Reconstruction"), dlssdCombo));
        rightPanel.Children.Add(BuildDropdownSection(L("DLSS Frame Generation"), dlssgCombo));
        rightPanel.Children.Add(BuildDropdownSection("Streamline", slCombo));

        // Presets section
        rightPanel.Children.Add(new Border
        {
            Height = 1,
            Background = UIFactory.ThemedBrush(Windows.UI.Color.FromArgb(255, 60, 70, 90)),
            Margin = new Thickness(0, 4, 0, 4),
        });
        rightPanel.Children.Add(BuildDropdownSection(L("SR Preset"), srPresetCombo));
        rightPanel.Children.Add(BuildDropdownSection(L("RR Preset"), rrPresetCombo));
        rightPanel.Children.Add(BuildDropdownSection(L("FG Preset"), fgPresetCombo));

        // Auto-create profiles checkbox
        var autoCreateCheck = new CheckBox
        {
            Content = L("Auto-create NVIDIA profiles"),
            IsChecked = true,
            FontSize = 11,
            Foreground = UIFactory.ThemedBrush(Windows.UI.Color.FromArgb(255, 180, 190, 220)),
            Margin = new Thickness(0, 4, 0, 0),
        };
        ToolTipService.SetToolTip(autoCreateCheck,
            L("If a game has no matching NVIDIA driver profile, create one so the presets can be applied. "
            + "Also adds the game's exe to a matched profile that's missing it."));
        rightPanel.Children.Add(autoCreateCheck);

        // ── Separator ──
        var separator = new Border
        {
            Width = 1,
            Background = UIFactory.ThemedBrush(Windows.UI.Color.FromArgb(255, 60, 70, 90)),
            VerticalAlignment = VerticalAlignment.Stretch,
            Margin = new Thickness(16, 0, 16, 0),
        };

        // ── Right-side separator (constrains combo panel visually) ──
        var rightSeparator = new Border
        {
            Width = 1,
            Background = UIFactory.ThemedBrush(Windows.UI.Color.FromArgb(255, 60, 70, 90)),
            VerticalAlignment = VerticalAlignment.Stretch,
            Margin = new Thickness(16, 0, 0, 0),
        };

        // ── Main layout ──
        var mainGrid = new Grid();
        mainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        mainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        mainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        mainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(leftPanel, 0);
        Grid.SetColumn(separator, 1);
        Grid.SetColumn(rightPanel, 2);
        Grid.SetColumn(rightSeparator, 3);
        mainGrid.Children.Add(leftPanel);
        mainGrid.Children.Add(separator);
        mainGrid.Children.Add(rightPanel);
        mainGrid.Children.Add(rightSeparator);

        // ── Dialog ──
        var dialog = new ContentDialog
        {
            Title = L("Batch DLSS & Streamline Deploy"),
            Content = mainGrid,
            PrimaryButtonText = L("Deploy"),
            SecondaryButtonText = L("Restore"),
            CloseButtonText = L("Cancel"),
            XamlRoot = _xamlRoot,
            RequestedTheme = ElementTheme.Dark,
        };
        dialog.Resources["ContentDialogMaxWidth"] = 800.0;

        var result = await DialogService.ShowSafeAsync(dialog);

        if (result == ContentDialogResult.Primary)
        {
            await ExecuteDeployAsync(eligibleCards, checkBoxes, dlssCombo, dlssdCombo, dlssgCombo, slCombo, srPresetCombo, rrPresetCombo, fgPresetCombo, autoCreateCheck.IsChecked == true);
        }
        else if (result == ContentDialogResult.Secondary)
        {
            await ExecuteRestoreAllAsync(eligibleCards, checkBoxes);
        }
    }

    private async Task ExecuteDeployAsync(
        List<GameCardViewModel> eligibleCards,
        List<CheckBox> checkBoxes,
        ComboBox dlssCombo, ComboBox dlssdCombo, ComboBox dlssgCombo, ComboBox slCombo,
        ComboBox srPresetCombo, ComboBox rrPresetCombo, ComboBox fgPresetCombo,
        bool autoCreateProfiles)
    {
        var dlssVersion  = dlssCombo.SelectedItem  as string;
        var dlssdVersion = dlssdCombo.SelectedItem as string;
        var dlssgVersion = dlssgCombo.SelectedItem as string;
        var slVersion    = slCombo.SelectedItem    as string;

        var srPresetSelection = srPresetCombo.SelectedItem as string;
        var rrPresetSelection = rrPresetCombo.SelectedItem as string;
        var fgPresetSelection = fgPresetCombo.SelectedItem as string;

        // "NVIDIA Override" in the version combo means: write the driver DLL override, skip file swap
        bool srDriverEnable = dlssVersion  == NvidiaOverrideOption;
        bool rrDriverEnable = dlssdVersion == NvidiaOverrideOption;
        bool fgDriverEnable = dlssgVersion == NvidiaOverrideOption;

        // Nothing selected at all
        bool anyDllSelected    = dlssVersion  != NoneOption || dlssdVersion != NoneOption || dlssgVersion != NoneOption || slVersion != NoneOption;
        bool anyPresetSelected = srPresetSelection != NoneOption || rrPresetSelection != NoneOption || fgPresetSelection != NoneOption;
        if (!anyDllSelected && !anyPresetSelected)
            return;

        int dlssCount = 0, dlssdCount = 0, dlssgCount = 0, slCount = 0;
        int srPresetCount = 0, rrPresetCount = 0, fgPresetCount = 0, presetMissedCount = 0;
        int srDriverCount = 0, rrDriverCount = 0, fgDriverCount = 0;
        int skippedNoComponent = 0, skippedAlreadyAtVersion = 0, skippedOwned = 0;
        var failedGames = new List<string>();
        // Set auto-create flag on preset service
        var presetService = App.Services.GetRequiredService<DlssPresetService>();
        var previousAutoCreate = presetService.AutoCreateProfiles;
        presetService.AutoCreateProfiles = autoCreateProfiles;
        presetService.ProfilesCreatedCount = 0;

        // Show progress
        var progressText = new TextBlock
        {
            Text = L("Deploying to selected games..."),
            FontSize = 12,
            Foreground = UIFactory.ThemedBrush(Windows.UI.Color.FromArgb(255, 200, 200, 200)),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var progressRing = new ProgressRing
        {
            IsActive = true,
            Width = 24,
            Height = 24,
        };
        var progressPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            VerticalAlignment = VerticalAlignment.Center,
        };
        progressPanel.Children.Add(progressRing);
        progressPanel.Children.Add(progressText);

        var progressContainer = new Grid
        {
            MinWidth = 350,
        };
        progressContainer.Children.Add(progressPanel);

        var progressDialog = new ContentDialog
        {
            Title = L("Deploying..."),
            Content = progressContainer,
            XamlRoot = _xamlRoot,
            RequestedTheme = ElementTheme.Dark,
        };

        await using var progressSession = await DialogService.ShowProgressAsync(progressDialog, 10);
        if (progressSession == null) return;

        // Count selected games for progress
        int totalSelected = 0;
        for (int j = 0; j < checkBoxes.Count; j++)
            if (checkBoxes[j].IsChecked == true && !IsV1Game(eligibleCards[j])) totalSelected++;
        int processed = 0;

        for (int i = 0; i < eligibleCards.Count; i++)
        {
            var card = eligibleCards[i];
            var cb = checkBoxes[i];
            if (cb.IsChecked != true) continue;

            var detection = card.DlssDetection;
            if (detection == null) { skippedNoComponent++; continue; }

            // Skip games whose install folder no longer exists — avoids hangs on
            // deleted/moved/disconnected paths
            if (string.IsNullOrEmpty(card.InstallPath) || !Directory.Exists(card.InstallPath))
            {
                CrashReporter.Log($"[MassDlssDeployDialog] Skipping '{card.GameName}' — install path not found: '{card.InstallPath}'");
                skippedNoComponent++;
                continue;
            }

            processed++;
            progressText.Text = $"[{processed}/{totalSelected}] {card.GameName}";
            await Task.Delay(1); // Yield to UI thread so text updates visually
            try
            {

                // DLSS SR — skip v1.x
                if (dlssVersion != NoneOption && detection.DlssPath != null
                    && !(card.DlssInstalledVersion?.StartsWith("1.") == true))
                {
                    if (srDriverEnable)
                    {
                        if (presetService.IsSupported && card.HasDlss)
                        { presetService.SetSrDriverOverride(card.GameName, card.InstallPath, true); srDriverCount++; }
                    }
                    else if (dlssVersion == DefaultOption)
                    {
                        if (_dlssService.HasBackup(detection.DlssPath))
                        { if (_dlssService.Restore(detection.DlssPath, card.InstallPath)) dlssCount++; else skippedOwned++; }
                    }
                    else if (dlssVersion == CustomOption)
                    {
                        await _dlssService.SwapDlssCustomAsync(detection.DlssPath); dlssCount++;
                    }
                    else
                    {
                        var installed = DlssStreamlineService.FormatVersion(_dlssService.GetFileVersion(detection.DlssPath));
                        if (installed == dlssVersion) { skippedAlreadyAtVersion++; }
                        else { await _dlssService.SwapDlssAsync(detection.DlssPath, dlssVersion!); dlssCount++; }
                    }
                }
                else if (dlssVersion != NoneOption && detection.DlssPath == null) { skippedNoComponent++; }

                // DLSS RR
                if (dlssdVersion != NoneOption && detection.DlssdPath != null)
                {
                    if (rrDriverEnable)
                    {
                        if (presetService.IsSupported && card.HasDlssd)
                        { presetService.SetRrDriverOverride(card.GameName, card.InstallPath, true); rrDriverCount++; }
                    }
                    else if (dlssdVersion == DefaultOption)
                    {
                        if (_dlssService.HasBackup(detection.DlssdPath))
                        { if (_dlssService.Restore(detection.DlssdPath, card.InstallPath)) dlssdCount++; else skippedOwned++; }
                    }
                    else if (dlssdVersion == CustomOption)
                    {
                        await _dlssService.SwapDlssCustomAsync(detection.DlssdPath); dlssdCount++;
                    }
                    else
                    {
                        var installed = DlssStreamlineService.FormatVersion(_dlssService.GetFileVersion(detection.DlssdPath));
                        if (installed == dlssdVersion) { skippedAlreadyAtVersion++; }
                        else { await _dlssService.SwapDlssdAsync(detection.DlssdPath, dlssdVersion!); dlssdCount++; }
                    }
                }
                else if (dlssdVersion != NoneOption && detection.DlssdPath == null) { skippedNoComponent++; }

                // DLSS FG
                if (dlssgVersion != NoneOption && detection.DlssgPath != null)
                {
                    if (fgDriverEnable)
                    {
                        if (presetService.IsSupported && card.HasDlssg)
                        { presetService.SetFgDriverOverride(card.GameName, card.InstallPath, true); fgDriverCount++; }
                    }
                    else if (dlssgVersion == DefaultOption)
                    {
                        if (_dlssService.HasBackup(detection.DlssgPath))
                        { if (_dlssService.Restore(detection.DlssgPath, card.InstallPath)) dlssgCount++; else skippedOwned++; }
                    }
                    else if (dlssgVersion == CustomOption)
                    {
                        await _dlssService.SwapDlssCustomAsync(detection.DlssgPath); dlssgCount++;
                    }
                    else
                    {
                        var installed = DlssStreamlineService.FormatVersion(_dlssService.GetFileVersion(detection.DlssgPath));
                        if (installed == dlssgVersion) { skippedAlreadyAtVersion++; }
                        else { await _dlssService.SwapDlssgAsync(detection.DlssgPath, dlssgVersion!); dlssgCount++; }
                    }
                }
                else if (dlssgVersion != NoneOption && detection.DlssgPath == null) { skippedNoComponent++; }

                // Streamline — skip v1.x
                if (slVersion != NoneOption && detection.StreamlineFolder != null
                    && !(card.StreamlineInstalledVersion?.StartsWith("1.") == true))
                {
                    if (slVersion == DefaultOption)
                    {
                        if (_dlssService.RestoreStreamline(detection.StreamlineFolder, card.InstallPath) == 0) slCount++; else skippedOwned++;
                    }
                    else if (slVersion == CustomOption)
                    {
                        await _dlssService.SwapStreamlineCustomAsync(detection.StreamlineFolder); slCount++;
                    }
                    else
                    {
                        var installed = DlssStreamlineService.FormatVersion(_dlssService.GetFileVersion(detection.StreamlineInterposerPath!));
                        if (installed == slVersion) { skippedAlreadyAtVersion++; }
                        else { await _dlssService.SwapStreamlineAsync(detection.StreamlineFolder, slVersion!); slCount++; }
                    }
                }
                else if (slVersion != NoneOption && detection.StreamlineFolder == null) { skippedNoComponent++; }

                // ── Apply presets ──
                if (anyPresetSelected)
                {
                    var profileCountBefore = presetService.IsSupported ? 0 : -1; // can't track if not supported
                    bool presetApplied = false;

                    if (srPresetSelection != NoneOption)
                    {
                        var srValue = GetPresetValue(DlssPresetService.SrPresets, srPresetSelection!);
                        if (presetService.SetSrPreset(card.GameName, card.InstallPath, srValue))
                        { srPresetCount++; presetApplied = true; }
                        else if (!presetApplied) presetMissedCount++;
                    }
                    if (rrPresetSelection != NoneOption)
                    {
                        var rrValue = GetPresetValue(DlssPresetService.RrPresets, rrPresetSelection!);
                        if (presetService.SetRrPreset(card.GameName, card.InstallPath, rrValue))
                        { rrPresetCount++; presetApplied = true; }
                        else if (!presetApplied) presetMissedCount++;
                    }
                    if (fgPresetSelection != NoneOption)
                    {
                        var fgValue = GetPresetValue(DlssPresetService.FgPresets, fgPresetSelection!);
                        if (presetService.SetFgPreset(card.GameName, card.InstallPath, fgValue))
                        { fgPresetCount++; presetApplied = true; }
                        else if (!presetApplied) presetMissedCount++;
                    }
                }
            }
            catch (DlssSwapException ex)
            {
                // Keep going with the other games; report this one at the end
                CrashReporter.Log($"[MassDlssDeployDialog] '{card.GameName}' failed — {ex.Message}");
                failedGames.Add($"{card.GameName}: {L(ex.Message)}");
            }

            // Refresh card versions
            card.RefreshDlssVersions(_dlssService);
            card.NotifyAll();
        }

        // Close progress dialog — release gate explicitly before Hide
        await progressSession.DisposeAsync();

        // Restore auto-create flag
        presetService.AutoCreateProfiles = previousAutoCreate;

        // ── Show results ──
        var report = new System.Text.StringBuilder();
        if (dlssCount > 0) report.AppendLine(L("DLSS SR deployed to {0} game(s)", dlssCount));
        if (dlssdCount > 0) report.AppendLine(L("DLSS RR deployed to {0} game(s)", dlssdCount));
        if (dlssgCount > 0) report.AppendLine(L("DLSS FG deployed to {0} game(s)", dlssgCount));
        if (slCount > 0) report.AppendLine(L("Streamline deployed to {0} game(s)", slCount));
        if (srPresetCount > 0) report.AppendLine(L("SR Preset applied to {0} game(s)", srPresetCount));
        if (rrPresetCount > 0) report.AppendLine(L("RR Preset applied to {0} game(s)", rrPresetCount));
        if (fgPresetCount > 0) report.AppendLine(L("FG Preset applied to {0} game(s)", fgPresetCount));
        if (srDriverCount > 0) report.AppendLine(L("SR NVIDIA Override set on {0} game(s)", srDriverCount));
        if (rrDriverCount > 0) report.AppendLine(L("RR NVIDIA Override set on {0} game(s)", rrDriverCount));
        if (fgDriverCount > 0) report.AppendLine(L("FG NVIDIA Override set on {0} game(s)", fgDriverCount));
        if (autoCreateProfiles && presetService.ProfilesCreatedCount > 0)
            report.AppendLine(L("NVIDIA profiles created: {0}", presetService.ProfilesCreatedCount));
        if (skippedAlreadyAtVersion > 0) report.AppendLine("\n" + L("Skipped: {0} (already at selected version)", skippedAlreadyAtVersion));
        if (skippedNoComponent > 0) report.AppendLine(L("Skipped: {0} (component not present)", skippedNoComponent));
        if (skippedOwned > 0) report.AppendLine(L("Left as they are: {0} (placed or used by another RHI component)", skippedOwned));
        if (presetMissedCount > 0) report.AppendLine(L("Presets missed: {0} game(s) (no NVIDIA profile found)", presetMissedCount));
        if (failedGames.Count > 0)
        {
            report.AppendLine("\n" + L("Failed: {0} game(s)", failedGames.Count));
            foreach (var f in failedGames) report.AppendLine($"  • {f}");
        }

        if (report.Length == 0) report.Append(L("No changes made."));

        var resultDialog = new ContentDialog
        {
            Title = L("Batch Deploy Complete"),
            Content = new TextBlock { Text = report.ToString().TrimEnd(), TextWrapping = TextWrapping.Wrap, FontSize = 12 },
            CloseButtonText = L("OK"),
            XamlRoot = _xamlRoot,
            RequestedTheme = ElementTheme.Dark,
        };
        await DialogService.ShowSafeAsync(resultDialog);
        _onComplete?.Invoke();
    }

    private async Task ExecuteRestoreAllAsync(List<GameCardViewModel> eligibleCards, List<CheckBox> checkBoxes)
    {
        int restoredCount = 0;
        int keptCount = 0;
        int presetsResetCount = 0;
        var presetService = App.Services.GetRequiredService<DlssPresetService>();

        // Show progress
        var progressText = new TextBlock
        {
            Text = L("Restoring selected games..."),
            FontSize = 12,
            Foreground = UIFactory.ThemedBrush(Windows.UI.Color.FromArgb(255, 200, 200, 200)),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var progressRing = new ProgressRing { IsActive = true, Width = 24, Height = 24 };
        var progressPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            VerticalAlignment = VerticalAlignment.Center,
        };
        progressPanel.Children.Add(progressRing);
        progressPanel.Children.Add(progressText);

        var progressContainer = new Grid { MinWidth = 350 };
        progressContainer.Children.Add(progressPanel);

        var progressDialog = new ContentDialog
        {
            Title = L("Restoring..."),
            Content = progressContainer,
            XamlRoot = _xamlRoot,
            RequestedTheme = ElementTheme.Dark,
        };

        await using var progressSession = await DialogService.ShowProgressAsync(progressDialog, 10);
        if (progressSession == null) return;

        var restoreFailures = new List<string>();
        for (int i = 0; i < eligibleCards.Count; i++)
        {
            var card = eligibleCards[i];
            var cb = checkBoxes[i];
            if (cb.IsChecked != true) continue;

            var detection = card.DlssDetection;
            if (detection == null) continue;

            progressText.Text = L("Restoring {0}...", card.GameName);
            await Task.Delay(1);

            // Restore DLL backups
            if (card.HasAnyDlssBackup)
            {
                // Files another RHI component placed or uses are left alone: don't count those games as restored
                try
                {
                    if (await Task.Run(() => _dlssService.RestoreAll(detection, card.InstallPath)) == 0) restoredCount++;
                    else keptCount++;
                }
                catch (DlssSwapException ex)
                {
                    restoreFailures.Add($"{card.GameName}: {L(ex.Message)}");
                    card.RefreshDlssVersions(_dlssService);
                    card.NotifyAll();
                    continue;
                }
                card.RefreshDlssVersions(_dlssService);
                card.NotifyAll();
            }

            // Put presets, render scale, frame generation and driver overrides back to global
            if (presetService.ResetDlssOverrides(card.GameName, card.InstallPath ?? "")) presetsResetCount++;
        }

        await progressSession.DisposeAsync();

        var reportText = new System.Text.StringBuilder();
        if (restoredCount > 0) reportText.AppendLine(L("Restored {0} game(s) to default DLLs.", restoredCount));
        if (keptCount > 0) reportText.AppendLine(L("Left some DLLs as they are in {0} game(s): another RHI component placed or uses them.", keptCount));
        if (presetsResetCount > 0) reportText.AppendLine(L("Reset presets to Default on {0} game(s).", presetsResetCount));
        if (restoreFailures.Count > 0)
        {
            reportText.AppendLine(L("Failed: {0} game(s)", restoreFailures.Count));
            foreach (var failure in restoreFailures) reportText.AppendLine(failure);
        }
        if (restoreFailures.Count == 0 && restoredCount == 0 && keptCount == 0 && presetsResetCount == 0) reportText.Append(L("No games had backups to restore or presets to reset."));

        var resultDialog = new ContentDialog
        {
            Title = L("Restore Complete"),
            Content = new TextBlock
            {
                Text = reportText.ToString().TrimEnd(),
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12,
            },
            CloseButtonText = L("OK"),
            XamlRoot = _xamlRoot,
            RequestedTheme = ElementTheme.Dark,
        };
        await DialogService.ShowSafeAsync(resultDialog);
        _onComplete?.Invoke();
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static bool IsV1Game(GameCardViewModel card)
    {
        // No longer used for greying out — games with v1.x are selectable.
        // Per-component v1.x skipping is handled during deployment.
        return false;
    }

    private static string NvidiaOverrideOption => L("NVIDIA Override");

    private ComboBox BuildVersionCombo(IReadOnlyList<string> versions, string savedDefault = "", bool includeDriverOverride = false, bool currentDriverOverride = false)
    {
        var items = new List<string> { NoneOption, DefaultOption };
        items.AddRange(versions);
        items.Add(CustomOption);
        if (includeDriverOverride)
            items.Add(NvidiaOverrideOption);

        int selectedIdx = 0; // Default to "None"
        if (includeDriverOverride && currentDriverOverride)
        {
            selectedIdx = items.Count - 1; // "NVIDIA Override" is last
        }
        else if (!string.IsNullOrEmpty(savedDefault))
        {
            // Settings save the English "Custom" (DlssDefaultsDialog); the list shows it translated
            var idx = items.IndexOf(savedDefault == "Custom" ? CustomOption : savedDefault);
            if (idx >= 0) selectedIdx = idx;
        }

        var combo = new ComboBox
        {
            FontSize = 12,
            CornerRadius = new CornerRadius(6),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        foreach (var item in items)
            combo.Items.Add(item);
        combo.SelectedIndex = selectedIdx;
        return combo;
    }

    private static T? FindDescendant<T>(DependencyObject root, string? name = null) where T : FrameworkElement
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match && (name == null || match.Name == name))
                return match;
            var nested = FindDescendant<T>(child, name);
            if (nested != null) return nested;
        }
        return null;
    }

    private static StackPanel BuildDropdownSection(string label, ComboBox combo)
    {
        var panel = new StackPanel { Spacing = 4 };
        panel.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 12,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = UIFactory.ThemedBrush(Windows.UI.Color.FromArgb(255, 200, 210, 230)),
        });
        panel.Children.Add(combo);
        return panel;
    }

    private static ComboBox BuildPresetCombo((string Name, uint Value)[] presets, uint savedDefault = 0)
    {
        var items = new List<string> { NoneOption };
        foreach (var (name, _) in presets)
            items.Add(name);

        int selectedIdx = 0; // Default to "None"
        if (savedDefault != 0)
        {
            var presetIdx = Array.FindIndex(presets, p => p.Value == savedDefault);
            if (presetIdx >= 0) selectedIdx = presetIdx + 1; // +1 for "None" at index 0
        }

        var presetCombo = new ComboBox
        {
            FontSize = 12,
            CornerRadius = new CornerRadius(6),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        foreach (var item in items)
            presetCombo.Items.Add(item);
        presetCombo.SelectedIndex = selectedIdx;
        ToolTipService.SetToolTip(presetCombo,
            L("Preset applied through each game's NVIDIA driver profile. None leaves each game's current preset unchanged."));
        return presetCombo;
    }

    private static uint GetPresetValue((string Name, uint Value)[] presets, string selection)
    {
        foreach (var (name, value) in presets)
        {
            if (string.Equals(name, selection, StringComparison.OrdinalIgnoreCase))
                return value;
        }
        return 0; // Default
    }
}
