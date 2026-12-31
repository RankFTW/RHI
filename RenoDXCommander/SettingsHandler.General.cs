using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public partial class SettingsHandler
{
    // ── DLDSR Control ─────────────────────────────────────────────────────────

    private bool _dldsrSliderWired;

    /// <summary>
    /// Initializes the DLDSR Control card: shows it, reads captures/registry/monitors off the UI thread,
    /// and populates the saved states combo and current state text.
    /// </summary>
    private async Task InitDldsrControlAsync()
    {
        _window.DldsrControlCard.Visibility = Visibility.Visible;

        // Wire up slider value changed to update the text display (once: this runs on every Settings open)
        if (!_dldsrSliderWired)
        {
            _dldsrSliderWired = true;
            _window.DldsrSmoothnessSlider.ValueChanged += (s, e) =>
            {
                _window.DldsrSmoothnessValueText.Text = $"{(int)e.NewValue}%";
            };
        }

        try
        {
            var dldsrService = App.Services.GetRequiredService<IDldsrService>();
            var (captures, states, friendlyNames, isAdmin) = await Task.Run(() =>
            {
                var caps = dldsrService.LoadCaptures();
                var st = dldsrService.GetCurrentState();
                var fn = st.Count > 0
                    ? DldsrService.GetMonitorFriendlyNames(st.Select(s => s.MonitorId))
                    : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                bool admin = st.Count == 0 && VulkanLayerService.IsRunningAsAdmin();
                return (caps, st, fn, admin);
            });

            _window.DldsrStateCombo.ItemsSource = captures.Select(c => c.Label).ToList();
            if (_window.DldsrStateCombo.Items.Count > 0)
                _window.DldsrStateCombo.SelectedIndex = 0;

            ApplyDldsrCurrentState(states, friendlyNames, isAdmin);
        }
        catch (Exception ex)
        {
            _window.DldsrCurrentStateText.Text = L("Error: {0}", ex.Message);
            CrashReporter.Log($"[SettingsHandler.InitDldsrControlAsync] {ex.Message}");
        }
    }

    /// <summary>
    /// Populates the DLDSR saved states combo from the captures file.
    /// </summary>
    public void RefreshDldsrStateCombo()
    {
        var dldsrService = App.Services.GetRequiredService<IDldsrService>();
        var captures = dldsrService.LoadCaptures();
        _window.DldsrStateCombo.ItemsSource = captures.Select(c => c.Label).ToList();
        if (_window.DldsrStateCombo.Items.Count > 0)
            _window.DldsrStateCombo.SelectedIndex = 0;
    }

    /// <summary>
    /// Reads the current DLDSR state from the registry and displays it.
    /// </summary>
    public void RefreshDldsrCurrentState()
    {
        try
        {
            var dldsrService = App.Services.GetRequiredService<IDldsrService>();
            var states = dldsrService.GetCurrentState();
            var friendlyNames = states.Count > 0
                ? DldsrService.GetMonitorFriendlyNames(states.Select(s => s.MonitorId))
                : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            bool isAdmin = states.Count == 0 && VulkanLayerService.IsRunningAsAdmin();
            ApplyDldsrCurrentState(states, friendlyNames, isAdmin);
        }
        catch (Exception ex)
        {
            _window.DldsrCurrentStateText.Text = L("Error: {0}", ex.Message);
            CrashReporter.Log($"[SettingsHandler.RefreshDldsrCurrentState] {ex.Message}");
        }
    }

    private void ApplyDldsrCurrentState(List<DldsrState> states, Dictionary<string, string> friendlyNames, bool isAdmin)
    {
        if (states.Count == 0)
        {
            _window.DldsrCurrentStateText.Text = !isAdmin
                ? L("Admin required to read DLDSR state")
                : L("No DLDSR-capable monitors detected");
            return;
        }

        // Reuse the first monitor's smoothness already parsed by GetCurrentState() instead of re-reading the registry
        var firstSmoothness = states[0].Smoothness;
        if (firstSmoothness >= 0 && firstSmoothness <= 100)
        {
            _window.DldsrSmoothnessSlider.Value = firstSmoothness;
            _window.DldsrSmoothnessValueText.Text = $"{firstSmoothness}%";
        }

        // Build a summary: "Monitor1: DLDSR 2.25x (matches: dldsr-on)"
        var lines = new List<string>(states.Count);
        foreach (var s in states)
        {
            var factorPart = string.IsNullOrEmpty(s.EnabledFactors) ? L("Off") : s.EnabledFactors;
            var matchPart = string.IsNullOrEmpty(s.MatchesCapture) ? "" : " " + L("(matches: {0})", s.MatchesCapture);
            // Use friendly monitor name if available, otherwise fall back to shortened key
            string displayName;
            if (friendlyNames.TryGetValue(s.MonitorId, out var fn))
            {
                displayName = fn;
            }
            else
            {
                var shortId = s.MonitorId.Contains('_')
                    ? s.MonitorId.Substring(s.MonitorId.LastIndexOf('_') + 1)
                    : s.MonitorId;
                if (shortId.Length > 12) shortId = shortId.Substring(0, 12) + "...";
                displayName = shortId;
            }
            lines.Add(L("{0}: {1}, {2}% smooth{3}", displayName, factorPart, s.Smoothness, matchPart));
        }

        _window.DldsrCurrentStateText.Text = string.Join("\n", lines);
    }

    /// <summary>
    /// Re-reads global NVIDIA settings from the driver and refreshes the Settings page combos.
    /// Called after Reset All to reflect the cleared values.
    /// </summary>
    public async Task RefreshGlobalNvidiaSettingsAsync()
    {
        var presetSvc = App.Services.GetRequiredService<DlssPresetService>();
        if (!presetSvc.IsSupported) return;

        _window._shaderCacheComboInit = true;
        var snapshot = await presetSvc.FetchNvApiSettingsAsync(timeoutMs: 5000);
        PopulateNvApiCombosFromSnapshot(presetSvc, snapshot);
        _window._shaderCacheComboInit = false;
    }

    public void SettingsBack_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.NavigateToGameViewCommand.Execute(null);
        _window.SettingsPanel.Visibility = Visibility.Collapsed;
        // Always show GameViewPanel — skeleton loading handles the loading state visually
        _window.GameViewPanel.Visibility = Visibility.Visible;
        _window.ApplySpotlightBackdrop();
    }

    // SkipUpdateToggle and VerboseLoggingToggle removed from UI — logic retained in ViewModel

    /// <summary>Set while the Shader Management combo is changed from code (page open, Cancel revert).</summary>
    private bool _suppressShaderModeChange;

    /// <summary>Combo index for the saved shader mode: 0 = Off, 1 = RHI Managed, 2 = Custom.</summary>
    private int SavedShaderModeIndex =>
        ViewModel.Settings.GlobalShadersOff ? 0 : (ViewModel.Settings.UseCustomShaders ? 2 : 1);

    /// <summary>Selects the saved shader mode without triggering the change handler.</summary>
    internal void SyncShaderModeCombo()
    {
        _suppressShaderModeChange = true;
        try { _window.CustomShadersCombo.SelectedIndex = SavedShaderModeIndex; }
        finally { _suppressShaderModeChange = false; }
    }

    public async void CustomShadersCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        try
        {
            if (_suppressShaderModeChange) return;
            if (sender is not ComboBox combo || combo.SelectedIndex < 0) return;

            int previousIndex = SavedShaderModeIndex;
            int newIndex = combo.SelectedIndex;
            if (newIndex == previousIndex) return;

            // Changing this redeploys shaders to every game straight away, so confirm first.
            var confirm = new ContentDialog
            {
                Title = L("Change shader management?"),
                Content = L("RHI will update the shader files in all your ReShade games straight away to match this setting."),
                PrimaryButtonText = L("Change"),
                CloseButtonText = L("Cancel"),
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = combo.XamlRoot ?? _window.Content.XamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };
            var result = await DialogService.ShowSafeAsync(confirm);
            if (result != ContentDialogResult.Primary)
            {
                CrashReporter.Log($"[SettingsHandler.CustomShadersCombo_SelectionChanged] Change to index {newIndex} cancelled — reverting");
                SyncShaderModeCombo();
                return;
            }

            ViewModel.Settings.GlobalShadersOff = newIndex == 0;
            ViewModel.Settings.UseCustomShaders = newIndex == 2;
            ViewModel.SaveSettingsPublic();
            CrashReporter.Log($"[SettingsHandler.CustomShadersCombo_SelectionChanged] Shader management set to index {newIndex}; redeploying shaders");
            // Immediately sync shaders to all games so the setting takes effect without a manual refresh
            ViewModel.DeployAllShaders();
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[SettingsHandler.CustomShadersCombo_SelectionChanged] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    public async void ApplyScreenshotPath_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var screenshotPath = _window.ScreenshotPathBox.Text?.Trim() ?? "";
            var perGame = _window.PerGameScreenshotCombo.SelectedIndex == 1;

            // Persist screenshot settings + hotkeys
            ViewModel.Settings.ScreenshotPath = screenshotPath;
            ViewModel.Settings.PerGameScreenshotFolders = perGame;
            ViewModel.Settings.OverlayHotkey = _currentHotkeyString;
            ViewModel.Settings.ScreenshotHotkey = _currentScreenshotHotkeyString;

            ViewModel.SaveSettingsPublic();

            int updatedCount = await WriteReShadeSettingsToAllGamesAsync();

            // Show confirmation dialog
            var appliedSettings = Plural(updatedCount, "ReShade settings written to {0} game.", "ReShade settings written to {0} games.");
            var dialog = new ContentDialog
            {
                Title = L("Keys and screenshots"),
                Content = appliedSettings,
                CloseButtonText = L("OK"),
                XamlRoot = _window.Content.XamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };
            await DialogService.ShowSafeAsync(dialog);
        }
        catch (Exception unhandledEx)
        {
            CrashReporter.Log($"[SettingsHandler.ApplyScreenshotPath_Click] Unhandled error — {unhandledEx.Message}\n{unhandledEx.StackTrace}");
        }
    }

    /// <summary>
    /// Writes the saved screenshot path, ReShade keys, effect list style, built-in add-ons setting, menu position and startup banner to
    /// every game's reshade.ini ("Write these to all games" and RHI.Cli). Hidden games, games without a reshade.ini and
    /// games whose reshade.ini is locked are skipped. Returns how many games were written.
    /// </summary>
    internal async Task<int> WriteReShadeSettingsToAllGamesAsync()
    {
        int updatedCount = 0;
        var allCards = ViewModel.AllCards.ToList(); // Snapshot the list for background processing
        var screenshotPath = ViewModel.Settings.ScreenshotPath?.Trim() ?? "";
        var perGame = ViewModel.Settings.PerGameScreenshotFolders;
        var currentOverlayHotkey = ViewModel.Settings.OverlayHotkey;
        var currentScreenshotHotkey = ViewModel.Settings.EffectiveReShadeScreenshotHotkey;
        var rsVariableListUseTabs = ViewModel.Settings.RsVariableListUseTabs;
        var shippedAddonsEnabled = ViewModel.Settings.RsShippedAddonsEnabled;
        var overlaySide = ViewModel.Settings.RsOverlaySide;
        var hideBanner = ViewModel.Settings.RsHideStartupBanner;

        await Task.Run(() =>
        {
            foreach (var card in allCards)
            {
                if (string.IsNullOrEmpty(card.InstallPath)) continue;
                if (card.IsHidden) continue; // hidden games are left alone
                if (!System.IO.Directory.Exists(card.InstallPath)) continue;

                // Find all reshade*.ini files (reshade.ini, reshade2.ini, reshade3.ini, etc.)
                var iniFiles = AuxInstallService.ReShadeConfigFiles(card.InstallPath).ToList(); // never ReShadePreset.ini

                if (iniFiles.Count == 0) continue;

                // Skip games where the user has locked reshade.ini updates
                if (!ViewModel.GetKeepRsIniUpdated(card.GameName, card.Source ?? "")) continue;

                try
                {
                    var savePath = string.IsNullOrEmpty(screenshotPath)
                        ? null
                        : perGame ? BuildSavePath(screenshotPath, card.GameName) : screenshotPath;
                    var overlayHotkey = AuxInstallService.IsRdr2(card.GameName)
                        ? null
                        : currentOverlayHotkey;

                    // Display modes: keys this game swaps keep its current mode's values
                    var keepModes = AuxInstallService.KeepDisplayModeValues(card.InstallPath,
                        new[] { DisplayModeItemKeys.RsOverlayKey, DisplayModeItemKeys.RsScreenshotKey });
                    foreach (var iniFile in iniFiles)
                        ApplyScreenshotSettingsToIni(iniFile, savePath, overlayHotkey,
                            currentScreenshotHotkey, rsVariableListUseTabs);
                    keepModes?.Invoke();
                    // Built-in add-ons setting, both ways (reshade.ini + ReShadeN.ini only, not presets)
                    AuxInstallService.WriteShippedAddonsSetting(card.InstallPath, shippedAddonsEnabled);
                    if (!shippedAddonsEnabled) AuxInstallService.ApplyShippedAddonsSettingToGame(card.InstallPath); // URTI keeps Generic Depth
                    // ReShade menu position (nothing is written for "ReShade default")
                    AuxInstallService.WriteOverlaySide(card.InstallPath, overlaySide);
                    AuxInstallService.WriteStartupBanner(card.InstallPath, hideBanner); // both ways
                    updatedCount++;
                }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[SettingsHandler.WriteReShadeSettingsToAllGamesAsync] Failed for '{card.GameName}' — {ex.Message}");
                }
            }
        });
        return updatedCount;
    }

    internal static void ApplyScreenshotSettingsToIni(
        string iniFilePath,
        string? savePath,
        string? overlayHotkey,
        string screenshotHotkey,
        bool useTabs)
    {
        if (!string.IsNullOrWhiteSpace(savePath))
            AuxInstallService.ApplyScreenshotPath(iniFilePath, savePath);
        if (overlayHotkey != null)
            AuxInstallService.ApplyOverlayHotkey(iniFilePath, overlayHotkey);
        AuxInstallService.ApplyScreenshotHotkey(iniFilePath, screenshotHotkey);
        AuxInstallService.ApplyVariableListUseTabs(iniFilePath, useTabs);
    }

    /// <summary>
    /// Builds the effective screenshot save path for a game, appending a sanitized
    /// game name subfolder when per-game folders are enabled.
    /// </summary>
    private static string BuildSavePath(string basePath, string gameName)
    {
        var sanitized = AuxInstallService.SanitizeDirectoryName(gameName);
        if (string.IsNullOrEmpty(sanitized)) return basePath;
        return basePath + @"\" + sanitized;
    }

    /// <summary>
    /// Handles the "Write peak brightness to all games" button in the HDR & Peak Brightness section.
    /// Applies only peak nits to all managed reshade*.ini files.
    /// </summary>
    public async void ApplyPeakNitsToAll_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            // Persist peak nits from textbox (user may not have pressed Enter)
            if (int.TryParse(_window.PeakNitsBox.Text?.Trim(), out var nitsVal) && nitsVal > 0)
                ViewModel.Settings.PeakNits = nitsVal;
            AuxInstallService.GlobalPeakNits = ViewModel.Settings.PeakNits;
            ViewModel.SaveSettingsPublic();

            var peakNits = ViewModel.Settings.PeakNits;
            bool peakEnabled = peakNits > 0 && ViewModel.Settings.PeakNitsEnabled;
            int nexusCount = 0;
            var allCards = ViewModel.AllCards.ToList();
            await Task.Run(() =>
            {
                foreach (var card in allCards)
                {
                    if (ViewModel.SyncNrNexusPeakNits(card, preserveMode: true)) nexusCount++;
                }
            });
            if (!peakEnabled)
            {
                var emptyDialog = new ContentDialog
                {
                    Title = L("Peak Nits"),
                    Content = L("Peak nits is not configured or is disabled.")
                        + (nexusCount > 0 ? "\n" + L("Restored automatic NR Nexus peak brightness for {0} games.", nexusCount) : ""),
                    CloseButtonText = L("OK"),
                    XamlRoot = _window.Content.XamlRoot,
                    RequestedTheme = ElementTheme.Dark,
                };
                await DialogService.ShowSafeAsync(emptyDialog);
                return;
            }

            int updatedCount = 0, modeCount = 0, lumaCount = 0, lumaSkipped = 0;

            await Task.Run(() =>
            {
                foreach (var card in allCards)
                {
                    if (string.IsNullOrEmpty(card.InstallPath)) continue;
                    if (card.IsHidden) continue; // hidden games are left alone
                    if (!System.IO.Directory.Exists(card.InstallPath)) continue;

                    // Skip games whose display mode sets their peak brightness
                    if (AuxInstallService.KeepDisplayModeValues(card.InstallPath, new[] { DisplayModeItemKeys.RdxPeakNits }) != null)
                    {
                        modeCount++;
                        continue;
                    }

                    // Luma (Luma.toml, or reshade.ini [Luma] for the add-on format) — the same value as RenoDX
                    if (card.LumaRecord != null)
                    {
                        try
                        {
                            if (ViewModel.WriteLumaPeakNits(card, peakNits)) lumaCount++;
                            else lumaSkipped++;
                        }
                        catch (Exception ex)
                        {
                            lumaSkipped++;
                            CrashReporter.Log($"[SettingsHandler.ApplyPeakNitsToAll_Click] Luma failed for '{card.GameName}' — {ex.Message}");
                        }
                    }

                    var iniFiles = AuxInstallService.ReShadeConfigFiles(card.InstallPath).ToList(); // never ReShadePreset.ini

                    if (iniFiles.Count == 0) continue;

                    // Skip games where reshade.ini updates are locked
                    if (!ViewModel.GetKeepRsIniUpdated(card.GameName, card.Source ?? "")) continue;

                    try
                    {
                        foreach (var iniFile in iniFiles)
                            AuxInstallService.ApplyPeakNits(iniFile, peakNits);
                        updatedCount++;
                    }
                    catch (Exception ex)
                    {
                        CrashReporter.Log($"[SettingsHandler.ApplyPeakNitsToAll_Click] Failed for '{card.GameName}' — {ex.Message}");
                    }
                }
            });
            CrashReporter.Log($"[SettingsHandler.ApplyPeakNitsToAll_Click] {peakNits} nits: {updatedCount} reshade.ini, {lumaCount} Luma ({lumaSkipped} skipped), {modeCount} display-mode games");

            var dialog = new ContentDialog
            {
                Title = L("Peak Nits"),
                Content = (updatedCount == 1 ? L("Applied peak nits ({0}) to {1} reshade.ini file", peakNits, updatedCount) : L("Applied peak nits ({0}) to {1} reshade.ini files", peakNits, updatedCount))
                    + (lumaCount > 0 ? " " + Plural(lumaCount, "and {0} Luma game.", "and {0} Luma games.") : ".")
                    + (nexusCount > 0 ? "\n" + L("Synchronized NR Nexus peak brightness for {0} games.", nexusCount) : "")
                    + (lumaSkipped > 0 ? "\n\n" + Plural(lumaSkipped, "{0} Luma game was skipped (running, or set to keep its own reshade.ini).", "{0} Luma games were skipped (running, or set to keep their own reshade.ini).") : "")
                    + (modeCount > 0 ? "\n\n" + Plural(modeCount, "{0} game kept the peak brightness of its display mode.", "{0} games kept the peak brightness of their display mode.") : ""),
                CloseButtonText = L("OK"),
                XamlRoot = _window.Content.XamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };
            await DialogService.ShowSafeAsync(dialog);
        }
        catch (Exception unhandledEx)
        {
            CrashReporter.Log($"[SettingsHandler.ApplyPeakNitsToAll_Click] Unhandled error — {unhandledEx.Message}\n{unhandledEx.StackTrace}");
        }
    }

    public void OpenLogsFolder_Click(object sender, RoutedEventArgs e)
    {
        var logsDir = RhiPaths.Combine("logs");
        System.IO.Directory.CreateDirectory(logsDir);
        CrashReporter.Log("[SettingsHandler.OpenLogsFolder_Click] User opened logs folder");
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(logsDir) { UseShellExecute = true });
    }

    private const string AdminTaskName = "RHI Admin Mode";
    private bool _adminComboInit = true;

    /// <summary>
    /// Checks if the scheduled task exists and sets the combo box accordingly.
    /// Called during settings page initialization.
    /// </summary>
    public async Task InitAdminModeComboAsync(ComboBox combo)
    {
        _adminComboInit = true;
        // When UAC is disabled or the task exists, show as On
        // Run the schtasks query on a background thread to avoid blocking UI
        bool isUacDisabled = await Task.Run(() => IsUacDisabled());
        bool taskRegistered = !isUacDisabled && await IsAdminTaskRegisteredAsync();
        bool isOn = isUacDisabled || taskRegistered;
        combo.SelectedIndex = isOn ? 1 : 0;
        // Grey out when UAC is off — no task needed, state can't be changed
        if (isUacDisabled) combo.IsEnabled = false;
        _adminComboInit = false;
    }

    public async void AdminModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        try
        {
            if (_adminComboInit) return;
            if (sender is not ComboBox combo) return;

            bool enable = combo.SelectedIndex == 1;
            CrashReporter.Log($"[SettingsHandler.AdminModeCombo] Admin mode = {(enable ? "On" : "Off")}");

            // When UAC is disabled, all processes already run as admin — no task needed.
            if (await Task.Run(() => IsUacDisabled()))
            {
                await DialogService.ShowSafeAsync(new ContentDialog
                {
                    Title = L("Admin Mode"),
                    Content = L("UAC is disabled on this system — RHI always runs as administrator."),
                    CloseButtonText = L("OK"),
                    XamlRoot = _window.Content.XamlRoot,
                    RequestedTheme = ElementTheme.Dark,
                });
                _adminComboInit = true;
                combo.SelectedIndex = 1; // keep showing On
                _adminComboInit = false;
                return;
            }

            try
            {
                // Run schtasks operations on background thread to avoid blocking UI
                if (enable)
                    await Task.Run(() => CreateAdminTask());
                else
                    await Task.Run(() => DeleteAdminTask());

                // Show restart notice
                await DialogService.ShowSafeAsync(new ContentDialog
                {
                    Title = L("Admin Mode"),
                    Content = enable
                        ? L("Admin Mode enabled. Restart RHI for it to take effect.")
                        : L("Admin Mode disabled. RHI will launch normally on next start."),
                    CloseButtonText = L("OK"),
                    XamlRoot = _window.Content.XamlRoot,
                    RequestedTheme = ElementTheme.Dark,
                });
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[SettingsHandler.AdminModeCombo] Failed: {ex.Message}");
                // Revert the selection on failure
                _adminComboInit = true;
                combo.SelectedIndex = enable ? 0 : 1;
                _adminComboInit = false;
            }
        }
        catch (Exception unhandledEx)
        {
            CrashReporter.Log($"[SettingsHandler.AdminModeCombo_SelectionChanged] Unhandled error — {unhandledEx.Message}\n{unhandledEx.StackTrace}");
        }
    }

    private static Task<bool> IsAdminTaskRegisteredAsync() => App.IsAdminTaskRegisteredFastAsync();

    /// <summary>
    /// Returns true when UAC is disabled system-wide (EnableLUA=0).
    /// When UAC is off, all processes already run with full admin rights,
    /// so the scheduled task elevation path is unnecessary.
    /// </summary>
    private static bool IsUacDisabled()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System");
            return key?.GetValue("EnableLUA") is int val && val == 0;
        }
        catch { return false; }
    }

    private static void CreateAdminTask()
    {
        var exePath = Environment.ProcessPath ?? System.Reflection.Assembly.GetExecutingAssembly().Location;
        // Create a scheduled task that runs RHI with highest privileges — no auto-start trigger,
        // and battery conditions disabled so Admin Mode works on handhelds and laptops.
        // RHI launches itself through the task via "schtasks /Run" for UAC-free elevation.
        using var definition = Services.AdminTaskXml.WriteDefinition(exePath);
        var result = RunSchtasksElevatedSync(Services.AdminTaskXml.CreateArgs(AdminTaskName, definition));
        if (result != 0)
            throw new InvalidOperationException($"schtasks /Create failed (exit {result})");
    }

    private static void DeleteAdminTask()
    {
        var result = RunSchtasksElevatedSync($"/Delete /TN \"{AdminTaskName}\" /F");
        if (result != 0)
            throw new InvalidOperationException($"schtasks /Delete failed (exit {result})");
    }

    /// <summary>Runs schtasks.exe elevated (UAC prompt) and waits for completion synchronously.
    /// This is acceptable since it's called from a background thread.</summary>
    private static int RunSchtasksElevatedSync(string arguments)
    {
        var psi = new System.Diagnostics.ProcessStartInfo("schtasks.exe", arguments)
        {
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden,
        };
        using var proc = System.Diagnostics.Process.Start(psi)!;
        proc.WaitForExit(15000);
        return proc.ExitCode;
    }

    private static async Task<(int ExitCode, string Output)> RunSchtasksAsync(string arguments)
    {
        var psi = new System.Diagnostics.ProcessStartInfo("schtasks.exe", arguments)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        using var proc = System.Diagnostics.Process.Start(psi)!;
        
        var stdoutTask = proc.StandardOutput.ReadToEndAsync();
        var stderrTask = proc.StandardError.ReadToEndAsync();
        
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            await proc.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(); } catch (Exception ex) { CrashReporter.Log($"[SettingsHandler.RunSchtasksAsync] Failed to kill timed-out schtasks process — {ex.Message}"); }
            return (-1, "Timeout");
        }
        
        var stdout = await stdoutTask;
        var stderr = await stderrTask;
        return (proc.ExitCode, (stdout + stderr).Trim());
    }

    public void OpenAppDataFolder_Click(object sender, RoutedEventArgs e)
    {
        var appDataDir = RhiPaths.DataDir;
        System.IO.Directory.CreateDirectory(appDataDir);
        CrashReporter.Log("[SettingsHandler.OpenAppDataFolder_Click] User opened AppData folder");
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(appDataDir) { UseShellExecute = true });
    }

    public void OpenCustomFolder_Click(object sender, RoutedEventArgs e)
    {
        var customDir = RhiPaths.Combine("Custom");
        System.IO.Directory.CreateDirectory(customDir);
        CrashReporter.Log("[SettingsHandler.OpenCustomFolder_Click] User opened Custom folder");
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(customDir) { UseShellExecute = true });
    }

    public void OpenDownloadsFolder_Click(object sender, RoutedEventArgs e)
    {
        System.IO.Directory.CreateDirectory(DownloadPaths.Root);
        CrashReporter.Log("[SettingsHandler.OpenDownloadsFolder_Click] User opened downloads cache folder");
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(DownloadPaths.Root) { UseShellExecute = true });
    }
}
