// MainWindow.Events.Components.cs — Per-component cog button (⚙️) dialog handlers (RS, RDX, UL, DC, OS, DXVK).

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
    // ── Component Cog Button Handlers ────────────────────────────────────────────

    private async void RsCogButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not FrameworkElement { Tag: GameCardViewModel card }) return;
            if (string.IsNullOrEmpty(card.InstallPath)) return;

            // Read all file state on background thread to avoid blocking UI
            var installPath = card.InstallPath;
            bool rsPresetExists = false;
            bool reshadeIniExists = false;
            bool reshadeLogExists = false;
            string currentHotkey = ViewModel.Settings.OverlayHotkey;
            string currentScreenshotHotkey = ViewModel.Settings.ScreenshotHotkey;
            
            await Task.Run(() =>
            {
                rsPresetExists = File.Exists(AuxInstallService.RsPresetIniPath);
                reshadeIniExists = File.Exists(Path.Combine(installPath, "reshade.ini"));
                reshadeLogExists = File.Exists(Path.Combine(installPath, "ReShade.log"));
                
                // Read current keys from reshade.ini (game folder)
                var iniPath = Path.Combine(installPath, "reshade.ini");
                if (reshadeIniExists)
                    (currentHotkey, currentScreenshotHotkey) = ReadReShadeHotkeys(iniPath, currentHotkey, currentScreenshotHotkey);
            });

            var reshadeIniPath = Path.Combine(installPath, "reshade.ini");
            var reshadeLogPath = Path.Combine(installPath, "ReShade.log");
            var cog = new CogDialog("ReShade", Content.XamlRoot);

            // ── Setup, then Shaders and addons (pickers close the dialog first, then
            // it reopens), Hotkeys, Updates, Files ──
            Func<Task>? runAfterClose = null;
            // Load ReShade as ASI (not for Vulkan: ReShade is a global layer there), added to the Setup section under
            // the DLL name it replaces
            void AddLoadingRows(ComboBox? dllNameCombo)
            {
                if (!card.RequiresVulkanInstall)
                {
                    var asiName = AuxInstallService.RsAsiName(card.Is32Bit);
                    ComboBox? asiCombo = null;
                    bool asiReverting = false;
                    asiCombo = cog.AddCombo(L("Load ReShade as ASI"),
                        L("On renames ReShade to {0} so an ASI loader (such as ASI Loader in Extras) loads it. "
                        + "RHI doesn't install a loader for you. Installs and updates keep the name, and ReShade's DLL name is greyed out while this is on.", asiName),
                        new[] { L("Off"), L("On") },
                        ViewModel.GetRsAsiMode(card.GameName, card.Source ?? "") ? 1 : 0,
                        i =>
                        {
                            if (asiReverting) return true;
                            bool on = i == 1;
                            _ = ApplyAsiModeAsync(on);
                            return true;

                            async Task ApplyAsiModeAsync(bool turnOn)
                            {
                                try
                                {
                                    var error = await ViewModel.SetRsAsiModeAsync(card, turnOn);
                                    if (error != null)
                                    {
                                        cog.SetError(error);
                                        asiReverting = true;
                                        if (asiCombo != null) asiCombo.SelectedIndex = turnOn ? 0 : 1;
                                        asiReverting = false;
                                        return;
                                    }
                                    bool installed = card.RsRecord != null;
                                    cog.SetSuccess(turnOn
                                        ? (installed ? L("ReShade is now {0}. Make sure an ASI loader is installed in this game.", asiName) : L("ReShade will be installed as {0}.", asiName))
                                        : (installed ? L("ReShade is back to {0}.", card.RsInstalledFile) : L("ReShade will be installed under its normal DLL name.")));
                                    card.NotifyAll();
                                    if (dllNameCombo != null) dllNameCombo.IsEnabled = !turnOn;
                                    _detailPanelBuilder?.UpdateDetailComponentRows(card);
                                    _detailPanelBuilder?.QueueOverridesRebuild(card.GameName); // sections and override notes that show ReShade's file name follow the change
                                }
                                catch (Exception ex)
                                {
                                    _crashReporter.Log($"[RsCogButton_Click] ASI mode change failed — {ex}");
                                    cog.SetError(L("Couldn't change Load ReShade as ASI: {0}", ex.Message));
                                }
                            }
                        });
                }
            }

            AddRsPerGameSections(cog, card, action => { runAfterClose = action; cog.Hide(); }, AddLoadingRows);

            // ── Hotkeys ───────────────────────────────────────────────────────────
            // Capture box + Apply per key: a key press only fills the box, Apply writes it.
            cog.AddSection(L("Hotkeys"));
            var hotkeyString = currentHotkey;
            var screenshotHotkeyString = currentScreenshotHotkey;

            // PreviewKeyDown, as on the Settings page: a TextBox uses Insert, Delete, Home and End itself (caret moves,
            // editing) before KeyDown, so those keys could never be set here. Modifiers alone, Tab / Enter / Esc are never
            // captured; Backspace means "none" for the screenshot key only (allowClear).
            TextBox MakeHotkeyBox(Func<string> getValue, Action<string> setValue, bool allowClear)
            {
                var box = CogDialog.MakeTextBox(HotkeyManager.FormatHotkeyDisplay(getValue()), L("Click then press a key..."));
                box.IsReadOnly = true;
                box.GotFocus += (s, ev) => box.Text = L("Press a key...");
                box.PreviewKeyDown += (s, ev) =>
                {
                    var key = ev.Key;
                    if (key is Windows.System.VirtualKey.None
                        or Windows.System.VirtualKey.Shift or Windows.System.VirtualKey.Control or Windows.System.VirtualKey.Menu
                        or Windows.System.VirtualKey.LeftShift or Windows.System.VirtualKey.RightShift
                        or Windows.System.VirtualKey.LeftControl or Windows.System.VirtualKey.RightControl
                        or Windows.System.VirtualKey.LeftMenu or Windows.System.VirtualKey.RightMenu
                        or Windows.System.VirtualKey.LeftWindows or Windows.System.VirtualKey.RightWindows
                        or Windows.System.VirtualKey.Tab or Windows.System.VirtualKey.Enter or Windows.System.VirtualKey.Escape)
                        return;
                    if (key == Windows.System.VirtualKey.Back && !allowClear) { ev.Handled = true; return; }
                    var vk = (int)key;
                    bool shift = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Shift).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
                    bool ctrl  = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
                    bool alt   = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Menu).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
                    setValue(HotkeyManager.BuildScreenshotHotkeyString(vk, shift, ctrl, alt));
                    box.Text = HotkeyManager.FormatHotkeyDisplay(getValue());
                    ev.Handled = true;
                };
                box.LostFocus += (s, ev) => { if (box.Text == L("Press a key...")) box.Text = HotkeyManager.FormatHotkeyDisplay(getValue()); };
                return box;
            }

            // Writes the key to every reshade*.ini in the game folder.
            async Task ApplyHotkeyAsync(string keyLabel, string hotkey, Action<string, string> applyToIni)
            {
                var gamePath = card.InstallPath;
                if (string.IsNullOrEmpty(gamePath)) return;
                var (count, error) = await Task.Run(() =>
                {
                    try
                    {
                        // reshade.ini + ReShadeN.ini only, never ReShadePreset.ini
                        var iniFiles = AuxInstallService.ReShadeConfigFiles(gamePath).ToList();
                        foreach (var file in iniFiles)
                            applyToIni(file, hotkey);
                        return (iniFiles.Count, (string?)null);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                    {
                        return (0, ex.Message);
                    }
                });
                if (error != null)
                {
                    cog.SetError(L("Couldn't set the {0}: {1}", L(keyLabel).ToLowerInvariant(), error));
                    _crashReporter.Log($"[RsCogButton_Click] Failed to apply {keyLabel.ToLowerInvariant()} for '{card.GameName}' — {error}");
                    return;
                }
                if (count == 0)
                {
                    cog.SetStatus(L("No reshade.ini in the game folder, so nothing was changed."));
                    return;
                }
                cog.SetSuccess(L("{0} set to {1} in {2} ini file(s).", L(keyLabel), HotkeyManager.FormatHotkeyDisplay(hotkey), count));
                _crashReporter.Log($"[RsCogButton_Click] Applied {keyLabel.ToLowerInvariant()} '{hotkey}' to {count} ini file(s) for '{card.GameName}'");
            }

            var hotkeyBox = MakeHotkeyBox(() => hotkeyString, v => hotkeyString = v, allowClear: false);
            var applyKeyBtn = CogDialog.StyledButton(L("Apply"), CogButtonKind.Secondary, compact: true);
            applyKeyBtn.Click += async (s, ev) =>
            {
                try { await ApplyHotkeyAsync(N("Overlay key"), hotkeyString, AuxInstallService.ApplyOverlayHotkey); }
                catch (Exception ex)
                {
                    cog.SetError(L("Couldn't set the overlay key: {0}", ex.Message));
                    _crashReporter.Log($"[RsCogButton_Click] Overlay key apply failed — {ex}");
                }
            };
            cog.AddRow(L("Overlay Key"), CogDialog.Inline(hotkeyBox, applyKeyBtn),
                L("Opens the ReShade overlay in game. Click the box, press a key, then Apply. Saved to every reshade*.ini in the game folder."));

            var screenshotHotkeyBox = MakeHotkeyBox(() => screenshotHotkeyString, v => screenshotHotkeyString = v, allowClear: true);
            var applyScreenshotKeyBtn = CogDialog.StyledButton(L("Apply"), CogButtonKind.Secondary, compact: true);
            applyScreenshotKeyBtn.Click += async (s, ev) =>
            {
                try { await ApplyHotkeyAsync(N("Screenshot key"), screenshotHotkeyString, AuxInstallService.ApplyScreenshotHotkey); }
                catch (Exception ex)
                {
                    cog.SetError(L("Couldn't set the screenshot key: {0}", ex.Message));
                    _crashReporter.Log($"[RsCogButton_Click] Screenshot key apply failed — {ex}");
                }
            };
            cog.AddRow(L("Screenshot Key"), CogDialog.Inline(screenshotHotkeyBox, applyScreenshotKeyBtn),
                L("Takes a ReShade screenshot. Click the box, press a key (Backspace for none), then Apply. Saved to every reshade*.ini in the game folder."));

            AddRsUpdatesSection(cog, card);

            // ── Files ─────────────────────────────────────────────────────────────
            cog.AddSection(L("Files"));
            var openIniBtn = cog.MakeOpenFileButton(L("Open ReShade.ini"), reshadeIniPath);

            var deployIniBtn = cog.MakeButton(L("Deploy ReShade.ini"), CogButtonKind.Primary, async () =>
            {
                var screenshotPath = BuildScreenshotSavePath(card.GameName);
                var overlayHotkey = ViewModel.Settings.OverlayHotkey;
                var screenshotHotkey = ViewModel.Settings.ScreenshotHotkey;
                var installPath = card.InstallPath;
                var gameName = card.GameName;
                bool vulkan = card.RequiresVulkanInstall;
                bool nativeHdr = card.UseUeExtended && card.Status == GameStatus.Installed;

                // File work off the UI thread (peak nits may read the RenoDX addon to find its key spelling)
                var conflict = await Task.Run(() =>
                {
                    if (AuxInstallService.HasBridgeReShade(installPath)) return AuxInstallService.BridgeReShadeMessage;
                    if (vulkan)
                    {
                        AuxInstallService.MergeRsVulkanIni(installPath, gameName, screenshotPath, overlayHotkey, screenshotHotkey);
                        VulkanFootprintService.Create(installPath);
                    }
                    else
                        AuxInstallService.MergeRsIni(installPath, screenshotPath, overlayHotkey, screenshotHotkey);

                    if (nativeHdr)
                        AuxInstallService.ApplyRenoDxNativeHdrSettings(installPath);

                    // Force-apply manifest [renodx] INI overrides on redeploy
                    if (AuxInstallService.GlobalManifest?.RenodxIniOverrides != null
                        && AuxInstallService.GlobalManifest.RenodxIniOverrides.TryGetValue(gameName, out var cogIniOvr))
                        AuxInstallService.ApplyRenodxIniOverrides(installPath, cogIniOvr, forceOverwrite: true);
                    return null;
                });
                if (conflict != null) { cog.SetError(conflict); return; }
                if (vulkan) await ViewModel.DeployShadersForCardAsync(card);

                openIniBtn.IsEnabled = File.Exists(reshadeIniPath);
                cog.SetSuccess(L("ReShade.ini deployed."));
                _crashReporter.Log($"[RsCogButton_Click] Deployed ReShade.ini for '{card.GameName}'");
            }, L("Merges RHI's ReShade.ini template into this game's reshade.ini. Template values replace existing ones; other settings are kept."));

            var selectIniBtn = cog.MakeButton(L("Select ReShade.ini"), CogButtonKind.Secondary, async () =>
            {
                if (!cog.IsEmbedded)
                {
                    runAfterClose = () => PickReShadeIniAsync(card);
                    cog.Hide();
                    return;
                }
                var (file, error) = await PickReShadeIniAsync(card);
                if (error != null) { cog.SetError(error); return; }
                if (file == null) return;
                openIniBtn.IsEnabled = true;
                // The new file brings its own keys
                (hotkeyString, screenshotHotkeyString) = await Task.Run(() =>
                    ReadReShadeHotkeys(reshadeIniPath, ViewModel.Settings.OverlayHotkey, ViewModel.Settings.ScreenshotHotkey));
                hotkeyBox.Text = HotkeyManager.FormatHotkeyDisplay(hotkeyString);
                screenshotHotkeyBox.Text = HotkeyManager.FormatHotkeyDisplay(screenshotHotkeyString);
                cog.SetSuccess(L("{0} is now this game's ReShade.ini.", file));
            }, L("Replaces this game's ReShade.ini with one of your own. Put yours in the reshade-inis folder, under any name."));

            var deployPresetBtn = cog.MakeButton(L("Deploy ReShadePreset.ini"), CogButtonKind.Primary, () =>
            {
                AuxInstallService.CopyRsPresetIniIfPresent(card.InstallPath);
                cog.SetSuccess(L("ReShadePreset.ini deployed."));
                _crashReporter.Log($"[RsCogButton_Click] Deployed ReShadePreset.ini for '{card.GameName}'");
            }, rsPresetExists ? L("Copies ReShadePreset.ini from RHI's config folder into the game folder.") : L("No ReShadePreset.ini found in RHI config folder"));
            deployPresetBtn.IsEnabled = rsPresetExists;

            var openLogBtn = cog.MakeOpenFileButton(L("Open ReShade.log"), reshadeLogPath);

            // Copied as a file (not text) so Discord shows "ReShade.log"
            var copyLogBtn = cog.MakeButton(L("Copy ReShade.log"), CogButtonKind.Secondary, async () =>
            {
                if (!File.Exists(reshadeLogPath)) { cog.SetError(L("ReShade.log wasn't found.")); return; }
                await CopyFileToClipboardAsFileAsync(reshadeLogPath);
                cog.SetSuccess(L("Copied ReShade.log to the clipboard. Paste it into Discord to attach it."));
            }, L("Copies ReShade.log to the clipboard as a file."));
            copyLogBtn.IsEnabled = reshadeLogExists;

            cog.AddButtons(deployIniBtn, selectIniBtn, deployPresetBtn, openIniBtn, openLogBtn, copyLogBtn);

            // No default button: Enter in the key/number boxes must not close the dialog
            cog.Build().DefaultButton = ContentDialogButton.None;
            await cog.ShowAsync();

            // A Game overrides pick that opens a dialog closed the cog: run it now, then open the cog again
            if (runAfterClose != null)
            {
                try { await runAfterClose(); }
                catch (Exception ex) { CrashReporter.Log($"[MainWindow.RsCogButton_Click] Game overrides change failed — {ex}"); }
                RsCogButton_Click(sender, e);
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.RsCogButton_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    private async void RefCogButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not FrameworkElement { Tag: GameCardViewModel card }) return;
            if (string.IsNullOrEmpty(card.InstallPath)) return;

            var installPath = card.InstallPath;
            var storageDir = Path.Combine(installPath, "_storage_");
            bool storageExists = Directory.Exists(storageDir);

            var cog = new CogDialog("RE Framework", Content.XamlRoot);
            AddUpdateAllSection(cog, card, UpdateAllComponent.ReFramework);
            cog.AddSection(L("Files"));
            cog.AddIntro(L("The _storage_ folder in the game folder holds data saved by RE Framework and its scripts. Deleting it clears that data."));
            var foundNote = cog.AddNote(storageExists ? L("Found: {0}", storageDir) : L("No _storage_ folder in the game folder."));

            var deleteText = L("Delete _storage_ folder");
            Button? deleteStorageBtn = null;
            deleteStorageBtn = cog.MakeButton(deleteText, CogButtonKind.Danger, async () =>
            {
                var btn = deleteStorageBtn!;
                btn.IsEnabled = false;
                btn.Content = L("Deleting...");
                try
                {
                    await Task.Run(() => Directory.Delete(storageDir, recursive: true));
                    btn.Content = deleteText;
                    btn.Opacity = CogDialog.DisabledOpacity;
                    foundNote.Text = L("No _storage_ folder in the game folder.");
                    cog.SetSuccess(L("_storage_ folder deleted."));
                    CrashReporter.Log($"[RefCogButton_Click] Deleted _storage_ folder: '{storageDir}'");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    btn.IsEnabled = true;
                    btn.Content = deleteText;
                    cog.SetError(L("Couldn't delete the _storage_ folder: {0}", ex.Message));
                    CrashReporter.Log($"[RefCogButton_Click] Failed to delete _storage_ folder: {ex.Message}");
                }
            });
            deleteStorageBtn.IsEnabled = storageExists;
            deleteStorageBtn.Opacity = storageExists ? 1.0 : CogDialog.DisabledOpacity;
            cog.AddButtons(deleteStorageBtn);

            await cog.ShowAsync();
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.RefCogButton_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    /// <summary>
    /// Copies a file (e.g. a log) to the clipboard as a file rather than text, so pasting it into
    /// Discord attaches it under its real name. Used by the ReShade and ReLimiter cog dialogs.
    /// </summary>
    private static async Task CopyFileToClipboardAsFileAsync(string path)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "RHI_clipboard");
        Directory.CreateDirectory(tempDir);
        var tempFile = Path.Combine(tempDir, Path.GetFileName(path));
        File.Copy(path, tempFile, overwrite: true);

        var storageFile = await Windows.Storage.StorageFile.GetFileFromPathAsync(tempFile);
        var dataPackage = new Windows.ApplicationModel.DataTransfer.DataPackage();
        dataPackage.SetStorageItems(new[] { storageFile });
        Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(dataPackage);
        Windows.ApplicationModel.DataTransfer.Clipboard.Flush();
    }

    private void SupportGuide_Click(object sender, RoutedEventArgs e)
    {
        _ = Windows.System.Launcher.LaunchUriAsync(
            new Uri(GuideLinks.UrlFor(Localization.Current)));
    }

    private void SupportKofi_Click(object sender, RoutedEventArgs e)
    {
        _ = Windows.System.Launcher.LaunchUriAsync(
            new Uri("https://ko-fi.com/rankftw"));
    }

}
