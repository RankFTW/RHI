// MainWindow.Events.Components.FrameLimiters.cs — ReLimiter (UL) and Display Commander (DC) cog dialog handlers.

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    /// <summary>
    /// VRR frame rate caps (same as the global settings), used by the ReLimiter and Display Commander ⚙.
    /// Computed like ReLimiter from the displays' exact refresh rates (<see cref="VrrCaps"/>); read once per dialog.
    /// </summary>
    private static (int Fps, string Label)[] VrrFpsPresets
        => VrrCaps.Presets().Select(p => (p.Fps, L("{0} ({1}Hz VRR)", p.Fps, p.Hz))).ToArray();

    private async void UlCogButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not FrameworkElement { Tag: GameCardViewModel card }) return;
            // relimiter.ini lives in the addon deploy path (honours AddonPath in reshade.ini)
            string? ulIniFile = string.IsNullOrEmpty(card.InstallPath)
                ? null
                : Path.Combine(ModInstallService.GetAddonDeployPath(card.InstallPath), "relimiter.ini");
            bool ulIniExists = ulIniFile != null && File.Exists(ulIniFile);

            // Re-resolved on every write, as before (AddonPath may change while the dialog is open)
            string? CurrentUlIniFile() => string.IsNullOrEmpty(card.InstallPath)
                ? null
                : Path.Combine(ModInstallService.GetAddonDeployPath(card.InstallPath), "relimiter.ini");

            // Find the relimiter log file (relimiter_*.log)
            string? logFile = null;
            if (!string.IsNullOrEmpty(card.InstallPath) && Directory.Exists(card.InstallPath))
            {
                try
                {
                    logFile = Directory.GetFiles(card.InstallPath, "relimiter_*.log").FirstOrDefault();
                }
                catch (Exception ex) { CrashReporter.Log($"[MainWindow.UlCogButton_Click] Failed to locate relimiter log file — {ex.Message}"); }
            }

            // Read current per-game values from the game's relimiter.ini
            int currentTargetFps = 0;
            bool currentDlssHooks = ViewModel.Settings.UlDlssHooks; // default to global
            if (ulIniExists)
            {
                try
                {
                    var ulIni = AuxInstallService.ParseIni(File.ReadAllLines(ulIniFile!));
                    if (ulIni.TryGetValue("FrameLimiter", out var flSection))
                    {
                        if (flSection.TryGetValue("target_fps", out var fpsVal) && int.TryParse(fpsVal, out var parsedFps))
                            currentTargetFps = parsedFps;
                        if (flSection.TryGetValue("dlss_info_hooks", out var hooksVal))
                            currentDlssHooks = hooksVal.Equals("true", StringComparison.OrdinalIgnoreCase);
                    }
                }
                catch (Exception ex) { CrashReporter.Log($"[MainWindow.UlCogButton_Click] Failed to read relimiter.ini, using defaults — {ex.Message}"); }
            }

            var cog = new CogDialog("ReLimiter", Content.XamlRoot);

            // ── Version ───────────────────────────────────────────────────────────
            AddUlVersionSection(cog, card);

            // ── Frame Limiter ─────────────────────────────────────────────────────
            cog.AddSection(L("Frame Limiter"));
            if (!ulIniExists)
                cog.AddWarning(L("Deploy relimiter.ini (under Files) to change these settings."));

            var vrrPresets = VrrFpsPresets;
            var vrrFpsSet = new HashSet<int>(vrrPresets.Select(p => p.Fps));

            // Items: Auto VRR (0 = ReLimiter's automatic VRR cap since 4.0.4), presets, "<n> (Custom)" when the current value isn't a preset, "Custom..."
            List<string> BuildFpsItems(int fps)
            {
                var items = new List<string> { SettingsHandler.UlAutoVrrLabel };
                items.AddRange(vrrPresets.Select(p => p.Label));
                if (fps > 0 && !vrrFpsSet.Contains(fps))
                    items.Add(L("{0} (Custom)", fps));
                items.Add(L("Custom..."));
                return items;
            }
            int FpsIndex(List<string> items, int fps)
            {
                if (fps == 0) return 0; // Auto VRR
                int matchIdx = Array.FindIndex(vrrPresets, p => p.Fps == fps);
                return matchIdx >= 0 ? matchIdx + 1 : items.Count - 2; // +1 for "Auto VRR"; custom item sits before "Custom..."
            }

            var fpsItems = BuildFpsItems(currentTargetFps);
            var targetFpsCombo = CogDialog.MakeCombo(fpsItems, FpsIndex(fpsItems, currentTargetFps));
            bool suppressFpsChange = false;

            var targetFpsRow = cog.AddRow(L("Target FPS"), targetFpsCombo,
                L("Frame rate cap for this game, saved in its relimiter.ini. Each VRR preset sits just under that refresh rate. " +
                "Auto VRR leaves the cap to ReLimiter, which follows your display's VRR range; Custom... lets you type your own value."));

            // Inline custom FPS input (shown when "Custom..." is selected; no nested dialogs)
            var customFpsBox = CogDialog.MakeTextBox("", "20-1000");
            var customFpsBtn = CogDialog.StyledButton(L("Set"), CogButtonKind.Secondary, compact: true);
            var customFpsRow = cog.AddRow(L("Custom FPS"), CogDialog.Inline(customFpsBox, customFpsBtn),
                L("Type a frame rate from 20 to 1000, then press Set or Enter."));
            customFpsRow.Visibility = Visibility.Collapsed;

            // Rebuild the combo after setting a custom value
            void RefreshFpsCombo(int newFps)
            {
                suppressFpsChange = true;
                currentTargetFps = newFps;
                var items = BuildFpsItems(newFps);
                targetFpsCombo.ItemsSource = items;
                targetFpsCombo.SelectedIndex = FpsIndex(items, newFps);
                customFpsRow.Visibility = Visibility.Collapsed;
                suppressFpsChange = false;
            }

            // Writes target_fps; returns false (with the error shown) on failure
            bool WriteTargetFps(int fps)
            {
                var iniFile = CurrentUlIniFile();
                if (iniFile == null || !File.Exists(iniFile))
                {
                    cog.SetError(L("relimiter.ini wasn't found. Deploy it first."));
                    return false;
                }
                try
                {
                    AuxInstallService.ApplyUlTargetFps(iniFile, fps);
                    currentTargetFps = fps;
                    cog.SetSuccess(fps == 0 ? L("Target FPS set to Auto VRR for this game.") : L("Target FPS set to {0} for this game.", fps));
                    CrashReporter.Log($"[MainWindow.UlCogButton_Click] target_fps={fps} for '{card.GameName}'");
                    return true;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    cog.SetError(L("Couldn't save Target FPS: {0}", ex.Message));
                    CrashReporter.Log($"[MainWindow.UlCogButton_Click] target_fps write failed — {ex.Message}");
                    return false;
                }
            }

            targetFpsCombo.SelectionChanged += (s, ev) =>
            {
                if (suppressFpsChange) return;
                if (string.IsNullOrEmpty(card.InstallPath)) return;

                // "Custom..." (always the last item) shows the inline TextBox for manual entry
                if (targetFpsCombo.SelectedIndex == targetFpsCombo.Items.Count - 1)
                {
                    customFpsRow.Visibility = Visibility.Visible;
                    customFpsBox.Text = "";
                    customFpsBox.Focus(FocusState.Programmatic);
                    return;
                }

                customFpsRow.Visibility = Visibility.Collapsed;

                // Handle preset/Off selection
                int newFps;
                var idx = targetFpsCombo.SelectedIndex;
                if (idx == 0)
                    newFps = 0; // Off
                else if (idx > 0 && idx - 1 < vrrPresets.Length)
                    newFps = vrrPresets[idx - 1].Fps;
                else
                    return; // Custom label item — don't set

                WriteTargetFps(newFps);
            };

            void SetCustomFps()
            {
                if (string.IsNullOrEmpty(card.InstallPath)) return;
                if (!int.TryParse(customFpsBox.Text, out var customFps) || customFps < 20 || customFps > 1000)
                {
                    cog.SetError(L("Enter a whole number from 20 to 1000."));
                    return;
                }
                if (WriteTargetFps(customFps))
                    RefreshFpsCombo(customFps);
            }
            customFpsBtn.Click += (s, ev) => SetCustomFps();
            customFpsBox.KeyDown += (s, ev) =>
            {
                if (ev.Key == Windows.System.VirtualKey.Enter)
                {
                    ev.Handled = true;
                    SetCustomFps();
                }
            };

            // ── Compatibility ─────────────────────────────────────────────────────
            cog.AddSection(L("Compatibility"));
            var dlssHooksCombo = cog.AddCombo(L("DLSS Hooks"),
                L("Shows DLSS version and preset info on the ReLimiter overlay. Turn it off if the game crashes with it on."),
                new[] { L("Off"), L("On") }, currentDlssHooks ? 1 : 0, i =>
                {
                    var iniFile = CurrentUlIniFile();
                    if (iniFile == null || !File.Exists(iniFile))
                    {
                        cog.SetError(L("relimiter.ini wasn't found. Deploy it first."));
                        return false;
                    }
                    try
                    {
                        AuxInstallService.ApplyUlDlssHooks(iniFile, i == 1);
                        cog.SetSuccess(i == 1 ? L("DLSS Hooks turned on for this game.") : L("DLSS Hooks turned off for this game."));
                        CrashReporter.Log($"[MainWindow.UlCogButton_Click] dlss_info_hooks={(i == 1)} for '{card.GameName}'");
                        return true;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        cog.SetError(L("Couldn't save DLSS Hooks: {0}", ex.Message));
                        CrashReporter.Log($"[MainWindow.UlCogButton_Click] dlss_info_hooks write failed — {ex.Message}");
                        return false;
                    }
                });

            // Greyed out until relimiter.ini exists (rows stay in place so the layout doesn't jump)
            if (!ulIniExists)
            {
                // AddCombo returns the ComboBox; its row is combo → label grid → row panel
                var dlssHooksRow = ((dlssHooksCombo.Parent as FrameworkElement)?.Parent as FrameworkElement) ?? dlssHooksCombo;
                foreach (var row in new[] { targetFpsRow, dlssHooksRow })
                {
                    row.Opacity = CogDialog.DisabledOpacity;
                    row.IsHitTestVisible = false;
                }
                targetFpsCombo.IsTabStop = false;
                dlssHooksCombo.IsTabStop = false;
            }

            AddUpdateAllSection(cog, card, UpdateAllComponent.ReLimiter);

            // ── Files ─────────────────────────────────────────────────────────────
            cog.AddSection(L("Files"));
            var openIniBtn = cog.MakeOpenFileButton(L("Open relimiter.ini"), ulIniFile);
            var deployBtn = cog.MakeButton(L("Deploy relimiter.ini"), CogButtonKind.Primary, () =>
            {
                if (string.IsNullOrEmpty(card.InstallPath)) return;
                AuxInstallService.CopyUlIni(card.InstallPath, MainViewModel.UlInstalledMajor(card));
                openIniBtn.IsEnabled = ulIniFile != null && File.Exists(ulIniFile);
                cog.SetSuccess(L("relimiter.ini copied to the game folder. Close and reopen this dialog to change its settings."));
                CrashReporter.Log($"[MainWindow.UlCogButton_Click] Deployed relimiter.ini for '{card.GameName}'");
            }, L("Copies RHI's relimiter.ini template into the game folder, replacing the game's current one."));

            var openLogBtn = cog.MakeOpenFileButton(L("Open ReLimiter log"), logFile);

            // Copied as a file (not text) so Discord shows the log's real name
            var copyLogBtn = cog.MakeButton(L("Copy ReLimiter log"), CogButtonKind.Secondary, async () =>
            {
                if (logFile == null || !File.Exists(logFile)) { cog.SetError(L("The ReLimiter log wasn't found.")); return; }
                await CopyFileToClipboardAsFileAsync(logFile);
                cog.SetSuccess(L("Copied {0} to the clipboard. Paste it into Discord to attach it.", Path.GetFileName(logFile)));
            }, L("Copies the ReLimiter log to the clipboard as a file."));
            copyLogBtn.IsEnabled = logFile != null;

            cog.AddButtons(deployBtn, openIniBtn, openLogBtn, copyLogBtn);

            // No default button: Enter in the key/number boxes must not close the dialog
            cog.Build().DefaultButton = ContentDialogButton.None;
            await cog.ShowAsync();
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.UlCogButton_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

}
