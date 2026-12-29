// MainWindow.Events.Components.Dxvk.cs — DXVK cog dialog handler (DxvkCogButton_Click).
// Built with CogDialog: every setting applies as soon as it changes; results show in the dialog.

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
    internal async void DxvkCogButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not FrameworkElement { Tag: GameCardViewModel card }) return;
            var gameName = card.GameName;
            var store    = card.Source ?? "";
            var folder = card.InstallPath ?? "";
            var x86 = card.Is32Bit;
            bool dx8Game = card.GraphicsApi == GraphicsApiType.DirectX8 || DxvkService.RecordOwnsD3d8(card.DxvkRecord);
            var dxvk = App.Services.GetRequiredService<IDxvkService>();

            // Pre-fetch both values off the UI thread — each calls _sessionLock.Wait(5000)
            // and will block the UI thread if NVAPI is hung after GPU sleep/wake.
            var (currentPresentMethod, currentPresentFlags, pipeline) = await Task.Run(() => (
                _dlssPresetService.GetVulkanPresentMethod(gameName, folder),
                _dlssPresetService.GetVulkanPresentMethodFlags(gameName, folder),
                dx8Game && dxvk.FindRecord(gameName, folder) is { } record
                    ? DxvkService.ReadDx8Pipeline(folder, record, x86) : null
            ));

            var cog = new CogDialog("DXVK", Content.XamlRoot);

            // ── Variant selector ──────────────────────────────────────────────────
            // Resolve current variant — Lilium HDR is default when no override is set
            var currentOverride = ViewModel.GetDxvkVariantOverride(gameName, store);
            string currentVariantDisplay;
            if (currentOverride != null)
            {
                currentVariantDisplay = currentOverride switch
                {
                    "Stable"    => "Stable",
                    "LiliumHdr" => "Lilium HDR",
                    _           => "Development",
                };
            }
            else if (card.DxvkEnabled)
            {
                // Already installed — show effective global variant
                currentVariantDisplay = ViewModel.ResolveDxvkVariant(gameName, store) switch
                {
                    DxvkVariant.Stable    => "Stable",
                    DxvkVariant.LiliumHdr => "Lilium HDR",
                    _                     => "Development",
                };
            }
            else
            {
                // Default: Lilium HDR
                currentVariantDisplay = "Lilium HDR";
            }

            var variantItems = new List<string> { "Lilium HDR", N("Development"), N("Stable") }; // values: shown translated, picked by index
            int variantIdx = variantItems.IndexOf(currentVariantDisplay);
            if (variantIdx < 0) variantIdx = 0;

            cog.AddSection("DXVK");

            FrameworkElement? liliumPresetRow = null;
            ComboBox? variantCombo = null;
            // The variant in effect; a change DXVK's uninstall refused puts the dropdown back on it
            string committedVariant = variantItems[variantIdx];
            bool revertingVariant = false;
            async Task ApplyVariantAsync(ComboBox combo, string selected)
            {
                if (await DxvkCogChangeVariantAsync(cog, card, combo, selected)) { committedVariant = selected; return; }
                revertingVariant = true;
                try { combo.SelectedIndex = variantItems.IndexOf(committedVariant); }
                finally { revertingVariant = false; }
            }
            variantCombo = cog.AddCombo(L("Variant"),
                L("Lilium HDR (default) is an HDR-focused build. Development is the latest nightly build, Stable the last release. " +
                "Changing it on a game with DXVK installed uninstalls DXVK so you can install the new variant."),
                variantItems.Select(v => L(v)).ToList(), variantIdx, i =>
                {
                    var selected = variantItems[i];
                    if (liliumPresetRow != null)
                        liliumPresetRow.Visibility = selected == "Lilium HDR" ? Visibility.Visible : Visibility.Collapsed;
                    if (revertingVariant) return true;
                    if (variantCombo != null)
                        _ = ApplyVariantAsync(variantCombo, selected);
                    return true;
                });

            // ── Lilium HDR Preset row (shown when Lilium selected) ─────────────────
            bool isLiliumSelected = variantItems[variantIdx] == "Lilium HDR";
            var isDx9Api = card.DxvkRecord?.InstalledDlls?.Any(d => d.Equals("d3d9.dll", StringComparison.OrdinalIgnoreCase)) == true
                           || card.GraphicsApi is GraphicsApiType.DirectX8 or GraphicsApiType.DirectX9;
            var presetArray = isDx9Api ? DxvkService.LiliumD3d9Presets : DxvkService.LiliumD3d11Presets;
            var presetNames = presetArray.Select(p => L(p.Name)).ToList();
            int currentPresetIdx = ViewModel.GetLiliumPreset(gameName, store);

            var liliumPresetCombo = cog.AddCombo(L("Lilium Preset"),
                L("Safest only upgrades the swap chain and works almost everywhere. Higher tiers also upgrade back buffers and " +
                "render targets for better HDR, but may cause visual issues. Changing it rewrites dxvk.conf."),
                presetNames,
                currentPresetIdx >= 0 && currentPresetIdx < presetNames.Count ? currentPresetIdx : 0,
                idx =>
                {
                    ViewModel.SetLiliumPreset(gameName, idx, store);
                    // Re-deploy dxvk.conf with new preset if DXVK is installed
                    if (dx8Game && card.DxvkRecord?.IsLiliumHdrMode == true)
                        _ = DeployDx8ConfigAsync(idx);
                    else if (!dx8Game && !string.IsNullOrEmpty(card.InstallPath))
                        _ = DxvkCogWriteLiliumConfAsync(cog, card.InstallPath, isDx9Api, idx, presetNames[idx]);
                    else
                        cog.SetSuccess(L("Lilium preset set to {0}.", presetNames[idx]));
                });
            // AddRow puts the combo in a grid inside the row panel: hide the whole row when not Lilium
            liliumPresetRow = (liliumPresetCombo.Parent as FrameworkElement)?.Parent as FrameworkElement;
            if (liliumPresetRow != null)
                liliumPresetRow.Visibility = isLiliumSelected ? Visibility.Visible : Visibility.Collapsed;

            // ── Deploy dxvk.conf button ───────────────────────────────────────────
            cog.AddSection("dxvk.conf");
            if (pipeline?.ReduceStutter is bool reduced)
            {
                var combo = CogDialog.MakeCombo([L("Follow DXVK"), L("Reduce first-use stutter")], reduced ? 1 : 0);
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(combo, L("DirectX 8 pipelines"));
                cog.AddRow(L("DirectX 8 pipelines"), combo,
                    L("On supported GPUs, skipping background pipeline optimization may reduce first-use stutter but lower sustained frame rates. Applies on the next game launch."));
                combo.SelectionChanged += async (_, _) =>
                {
                    if (!combo.IsEnabled || combo.SelectedIndex < 0) return;
                    combo.IsEnabled = false;
                    try
                    {
                        if (!CanEditDx8()) return;
                        bool requested = combo.SelectedIndex == 1;
                        var others = ViewModel.AllCards.Where(c => c != card).Select(c => c.InstallPath).ToArray();
                        var result = await Task.Run(() =>
                            ControlCommands.GraphicsFolderBlock(folder, others) != null
                                ? new Dx8PipelineSetting(null, L("Check the game folder. It must be local and used by only one game."))
                                : dxvk.SetDx8Pipeline(gameName, store, folder, x86, requested));
                        if (result.Error != null) { cog.SetError(result.Error); return; }
                        reduced = requested;
                        if (card.InstallPath == folder) card.DxvkRecord = result.Record;
                        cog.SetSuccess(L("dxvk.conf updated for this game."));
                    }
                    catch (Exception ex)
                    {
                        CrashReporter.Log($"[DxvkCog.Pipelines] {ex.Message}");
                        cog.SetError(L("Couldn't change {0}: {1}", "dxvk.conf", ex.Message));
                    }
                    finally
                    {
                        combo.SelectedIndex = reduced ? 1 : 0;
                        combo.IsEnabled = true;
                    }
                };
            }
            else if (pipeline?.Error is { } reason) cog.AddNote(reason);

            bool CanEditDx8()
            {
                if (card.InstallPath == folder && card.GameName == gameName && (card.Source ?? "") == store
                    && card.Is32Bit == x86 && !card.IsRunning && !card.DxvkIsInstalling
                    && !SafeModeService.Default.IsActive(folder) && DxvkService.RecordOwnsD3d8(card.DxvkRecord)) return true;
                cog.SetError(L("Close the game and check its DirectX 8 DXVK installation before editing dxvk.conf."));
                return false;
            }

            async Task DeployDx8ConfigAsync(int preset)
            {
                try
                {
                    if (!CanEditDx8()) return;
                    var others = ViewModel.AllCards.Where(c => c != card).Select(c => c.InstallPath).ToArray();
                    if (await Task.Run(() => ControlCommands.GraphicsFolderBlock(folder, others)) != null)
                    {
                        cog.SetError(L("Check the game folder. It must be local and used by only one game."));
                        return;
                    }
                    if (!CanEditDx8()) return;
                    var record = await Task.Run(() => dxvk.DeployDx8Conf(gameName, store, folder, preset));
                    if (card.InstallPath == folder) card.DxvkRecord = record;
                    cog.SetSuccess(L("dxvk.conf copied to the game folder."));
                }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[DxvkCog.DX8] {ex.Message}");
                    cog.SetError(L("Couldn't copy dxvk.conf: {0}", ex.Message));
                }
            }

            cog.AddButtons(cog.MakeButton(L("Deploy dxvk.conf"), CogButtonKind.Primary, () =>
            {
                if (dx8Game)
                {
                    _ = DeployDx8ConfigAsync(ViewModel.GetLiliumPreset(gameName, store));
                    return;
                }
                var error = ViewModel.CopyDxvkConf(card);
                if (error == null) cog.SetSuccess(L("dxvk.conf copied to the game folder."));
                else cog.SetError(L("Couldn't copy dxvk.conf: {0}", error));
            }));
            cog.AddNote(L("Copies dxvk.conf into the game folder: the selected Lilium preset for Lilium HDR installs, otherwise your dxvk.conf template."));

            // ── Vulkan/OpenGL Present Method ──────────────────────────────────────
            cog.AddSection(L("NVIDIA Driver Profile"));

            var flagOptions = new (string Label, uint Value)[]
            {
                (L("Standard"),    0x000802A5u),
                (L("Alternative"), 0x00080004u),
            };
            bool presentIsYes = currentPresentMethod == 0x00000001;
            ComboBox? flagsCombo = null;

            // Prefer DXGI Swapchain: No = 0x00000002 (Auto), Yes = 0x00000001 (Preferred layered on DXGI Swapchain)
            cog.AddCombo(L("Prefer DXGI Swapchain"),
                L("Sets the Vulkan/OpenGL present method to 'Prefer layered on DXGI Swapchain' in the game's NVIDIA driver profile. " +
                "Recommended for DXVK: better compatibility and HDR support."),
                new List<string> { L("No"), L("Yes") }, presentIsYes ? 1 : 0, i =>
                {
                    bool isYes = i == 1;
                    uint value = isYes ? 0x00000001u : 0x00000002u;
                    if (flagsCombo != null)
                    {
                        flagsCombo.IsEnabled = isYes;
                        flagsCombo.Opacity = isYes ? 1.0 : CogDialog.DisabledOpacity;
                    }
                    // No → clear the flags; Yes → write the selected flags
                    uint? flagsValue = null;
                    if (!isYes)
                        flagsValue = 0x00000000u;
                    else if (flagsCombo != null && flagsCombo.SelectedIndex >= 0 && flagsCombo.SelectedIndex < flagOptions.Length)
                        flagsValue = flagOptions[flagsCombo.SelectedIndex].Value;
                    var capturedName = card.GameName; var capturedPath = card.InstallPath ?? "";
                    _ = DxvkCogProfileWriteAsync(cog, N("Prefer DXGI Swapchain"), () =>
                    {
                        bool ok = _dlssPresetService.SetVulkanPresentMethod(capturedName, capturedPath, value);
                        if (flagsValue.HasValue)
                            ok &= _dlssPresetService.SetVulkanPresentMethodFlags(capturedName, capturedPath, flagsValue.Value);
                        return ok;
                    });
                });

            // DXVK as Native flags — only active when Prefer DXGI Swapchain is Yes
            int flagsIdx = 0;
            if (presentIsYes)
            {
                var flagMatch = Array.FindIndex(flagOptions, f => f.Value == currentPresentFlags);
                flagsIdx = flagMatch >= 0 ? flagMatch : 0; // default to Standard
            }
            flagsCombo = cog.AddCombo(L("DXVK as Native"),
                L("Standard treats DXVK as native. Alternative allows DXVK promotion and DirectFlip. Only used when Prefer DXGI Swapchain is Yes."),
                flagOptions.Select(f => f.Label).ToList(), flagsIdx, i =>
                {
                    var capturedName = card.GameName; var capturedPath = card.InstallPath ?? "";
                    var capturedVal = flagOptions[i].Value;
                    _ = DxvkCogProfileWriteAsync(cog, N("DXVK as Native"),
                        () => _dlssPresetService.SetVulkanPresentMethodFlags(capturedName, capturedPath, capturedVal));
                }, isEnabled: presentIsYes);
            if (!presentIsYes) flagsCombo.Opacity = CogDialog.DisabledOpacity;

            AddUpdateAllSection(cog, card, UpdateAllComponent.Dxvk);

            _detailPanelBuilder?.AddHideExtraSection(cog, ExtraIds.Dxvk);
            await cog.ShowAsync();
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.DxvkCogButton_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    /// <summary>
    /// Saves the per-game DXVK variant override. If DXVK is installed it's uninstalled first so the
    /// user can install the new variant, and the override is saved only once that uninstall succeeded
    /// (a kept install keeps its variant, or Update would deploy another variant's DLLs over it).
    /// The detail panel is rebuilt either way. False when the variant wasn't changed.
    /// </summary>
    private async Task<bool> DxvkCogChangeVariantAsync(CogDialog cog, GameCardViewModel card, ComboBox variantCombo, string selected)
    {
        var gameName = card.GameName;
        var store    = card.Source ?? "";
        string variantValue = selected switch
        {
            "Lilium HDR"  => "LiliumHdr",
            "Development" => "Development",
            "Stable"      => "Stable",
            _             => "LiliumHdr",
        };
        variantCombo.IsEnabled = false;
        try
        {
            bool wasInstalled = card.DxvkEnabled || card.DxvkStatus == GameStatus.Installed || card.DxvkStatus == GameStatus.UpdateAvailable;
            if (wasInstalled)
            {
                // Already installed — uninstall first so user can install the new variant
                cog.SetStatus(L("Uninstalling DXVK..."));
                await ViewModel.HandleDxvkToggleAsync(card, false, Content.XamlRoot);
                if (card.DxvkStatus is GameStatus.Installed or GameStatus.UpdateAvailable)
                {
                    // Not removed (game running): the installed variant stays, so its override does too
                    cog.SetError(card.DxvkActionMessage is { Length: > 0 } m ? m : L("DXVK couldn't be uninstalled."));
                    CrashReporter.Log($"[MainWindow.DxvkCogChangeVariantAsync] '{gameName}' uninstall refused — variant left unchanged");
                    PopulateDetailPanel(card);
                    return false;
                }
            }
            ViewModel.SetDxvkVariantOverride(gameName, variantValue, store);
            card.DxvkVariantPending = true;
            card.NotifyAll();
            PopulateDetailPanel(card);
            BuildOverridesPanel(card);

            cog.SetSuccess(wasInstalled
                ? L("Variant set to {0}. DXVK was uninstalled; install it again to use the new variant.", selected)
                : L("Variant set to {0}. It will be used when you install DXVK.", selected));
            CrashReporter.Log($"[MainWindow.DxvkCogChangeVariantAsync] '{gameName}' variant → {variantValue} (wasInstalled={wasInstalled})");
            return true;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.DxvkCogChangeVariantAsync] Failed for '{gameName}' — {ex.Message}\n{ex.StackTrace}");
            cog.SetError(L("Couldn't change the variant: {0}", ex.Message));
            return false;
        }
        finally
        {
            variantCombo.IsEnabled = true;
        }
    }

    /// <summary>Rewrites the game's dxvk.conf with the chosen Lilium HDR preset (off the UI thread).</summary>
    private static async Task DxvkCogWriteLiliumConfAsync(CogDialog cog, string installPath, bool isDx9Api, int idx, string presetName)
    {
        var confPath = Path.Combine(installPath, "dxvk.conf");
        var confContent = isDx9Api
            ? DxvkService.GetLiliumD3d9ConfContent(idx)
            : DxvkService.GetLiliumD3d11ConfContent(idx);
        try
        {
            await Task.Run(() => File.WriteAllText(confPath, confContent));
            cog.SetSuccess(L("Lilium preset set to {0}. dxvk.conf updated.", presetName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[DxvkCog.LiliumPreset] Failed to write dxvk.conf — {ex.Message}");
            cog.SetError(L("Lilium preset saved, but dxvk.conf couldn't be written: {0}", ex.Message));
        }
    }

    /// <summary>Runs an NVIDIA profile write off the UI thread and reports the result in the dialog.</summary>
    private static async Task DxvkCogProfileWriteAsync(CogDialog cog, string settingName, Func<bool> write)
    {
        try
        {
            bool ok = await Task.Run(write);
            if (ok) cog.SetSuccess(L("{0} saved to the NVIDIA driver profile.", L(settingName)));
            else cog.SetError(L("Couldn't save {0} to the NVIDIA driver profile. See the log for details.", L(settingName)));
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.DxvkCogProfileWriteAsync] {settingName} write failed — {ex.Message}");
            cog.SetError(L("Couldn't save {0}: {1}", L(settingName), ex.Message));
        }
    }
}
