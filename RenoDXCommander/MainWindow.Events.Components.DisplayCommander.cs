// MainWindow.Events.Components.DisplayCommander.cs — Display Commander (DC) cog dialog.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    private const string DcSection = "DisplayCommander";

    /// <summary>
    /// Display Commander ⚙: the [DisplayCommander] settings worth choosing before launch, written to the
    /// game's DisplayCommander.ini. Labels match Display Commander's own menu. Defaults are the mod's own
    /// (settings/main_tab_settings.cpp and advanced_tab_settings.cpp in pmnoxx/display-commander).
    /// </summary>
    private async void DcCogButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not FrameworkElement { Tag: GameCardViewModel card }) return;

            // DisplayCommander.ini lives in the addon deploy path (honours AddonPath in reshade.ini), same as CopyDcIni.
            // Re-resolved on every write, as AddonPath may change while the dialog is open.
            string? CurrentIni() => string.IsNullOrEmpty(card.InstallPath)
                ? null
                : Path.Combine(ModInstallService.GetAddonDeployPath(card.InstallPath), "DisplayCommander.ini");

            // Read DisplayCommander.ini once off the UI thread instead of 9 separate synchronous disk reads
            var (dcIniFile, dcIniValues) = await Task.Run(() =>
            {
                var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var iniFile = CurrentIni();
                if (string.IsNullOrEmpty(iniFile) || !File.Exists(iniFile)) return (iniFile, map);
                try
                {
                    bool inSec = false;
                    var secHeader = $"[{DcSection}]";
                    foreach (var raw in File.ReadLines(iniFile))
                    {
                        var line = raw.Trim();
                        if (line.Length == 0 || line[0] == ';' || line[0] == '#') continue;
                        if (line[0] == '[') { inSec = line.Equals(secHeader, StringComparison.OrdinalIgnoreCase); continue; }
                        if (!inSec) continue;
                        int eq = line.IndexOf('=');
                        if (eq > 0)
                            map[line[..eq].Trim()] = line[(eq + 1)..].Trim();
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    CrashReporter.Log($"[MainWindow.DcCogButton_Click] Couldn't read DisplayCommander.ini — {ex.Message}");
                }
                return (iniFile, map);
            });

            string? Read(string key) => dcIniValues.TryGetValue(key, out var v) ? v : null;
            int ReadInt(string key, int fallback) => int.TryParse(Read(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : fallback;
            bool ReadBool(string key) => ReadInt(key, 0) != 0;
            double fpsLimit = double.TryParse(Read("fps_limit"), NumberStyles.Float, CultureInfo.InvariantCulture, out var f) && f > 0 ? f : 0;

            var cog = new CogDialog("Display Commander", Content.XamlRoot);

            // Writes one key; shows the result in the dialog. Returns false (pick reverted) on failure.
            bool Write(string key, string value, string label, string shown)
            {
                var iniFile = CurrentIni();
                if (iniFile == null || !Directory.Exists(Path.GetDirectoryName(iniFile)))
                {
                    cog.SetError(L("The game folder wasn't found."));
                    return false;
                }
                try
                {
                    Dlssg20_30Service.WriteIniValue(iniFile, DcSection, key, value);
                    cog.SetSuccess(L("{0}: {1}.", label, shown));
                    CrashReporter.Log($"[MainWindow.DcCogButton_Click] {key}={value} for '{card.GameName}'");
                    return true;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    cog.SetError(L("Couldn't save {0}: {1}", label, ex.Message));
                    CrashReporter.Log($"[MainWindow.DcCogButton_Click] {key} write failed — {ex.Message}");
                    return false;
                }
            }
            CogDialog.CompactCell OnOff(string key, string label, string help) =>
                cog.CompactCombo(label, help, new[] { L("Off"), L("On") }, ReadBool(key) ? 1 : 0,
                    i => Write(key, i == 1 ? "1" : "0", label, i == 1 ? L("On") : L("Off")));

            cog.AddIntro(L("Saved in this game's DisplayCommander.ini. Display Commander saves its settings while the game runs, " +
                         "so change these with the game closed. Everything else is in its in-game menu."));
            if (card.IsRunning)
                cog.AddWarning(L("The game is running. Display Commander may overwrite changes made now; close the game first."));

            // ── DLL name (a pick that has to ask first
            //    closes this dialog, runs, then reopens it, because dialogs can't open over each other) ──
            Func<Task>? runAfterClose = null;
            if (_detailPanelBuilder is { } dp)
            {
                var capturedName = card.GameName;
                cog.AddSection(L("Setup"));
                AddSharedOverrideCombo(cog, N("DLL name"),
                    N("Renames Display Commander's DLL in this game's folder. -------- uses the default name. Names used by ReShade or OptiScaler aren't listed."),
                    () => { var (items, sel) = dp.GetDcDllNameChoices(card); return (items, sel); },
                    sel => DetailPanelBuilder.DcNamePickNeedsDialog(card, sel),
                    async sel =>
                    {
                        bool ok = await dp.ApplyDcDllNameAsync(card, capturedName, sel);
                        if (ok)
                        {
                            dp.UpdateDetailComponentRows(card);
                            dp.QueueOverridesRebuild(capturedName);
                        }
                        return ok;
                    },
                    reopens: null,
                    closeThenRun: action => { runAfterClose = action; cog.Hide(); },
                    formatItem: v => ViewModel.IsManifestDcDll(capturedName, v) ? L("{0} (Manifest)", v) : L(v));
            }

            // ── Frame rate ─────────────────────────────────────────────────────────
            cog.AddSection(L("Frame Rate"));
            AddDcFpsLimitRow(cog, fpsLimit, fps => Write("fps_limit",
                fps.ToString("0.###", CultureInfo.InvariantCulture), L("FPS Limit"),
                fps == 0 ? L("No limit") : L("{0} FPS", fps.ToString("0.###", CultureInfo.InvariantCulture))));

            var limiterModes = new[] { L("DC's fps limiter"), "NVIDIA Reflex" };
            var windowModes = new[] { L("No changes"), L("Borderless fullscreen"), L("Borderless windowed"), L("No exclusive fullscreen") };
            int windowMode = Math.Clamp(ReadInt("WindowMode", 0), 0, windowModes.Length - 1);
            cog.AddCompactGrid(
                cog.CompactCombo(L("FPS Limiter Mode"),
                    L("How Display Commander limits the frame rate. NVIDIA Reflex works in DX11 and DX12 games; Vulkan games need the game's own Reflex."),
                    limiterModes, Math.Clamp(ReadInt("fps_limiter_mode", 0), 0, 1),
                    i => Write("fps_limiter_mode", i.ToString(CultureInfo.InvariantCulture), L("FPS Limiter Mode"), limiterModes[i])),
                OnOff("inject_reflex", L("Inject Reflex"),
                    L("When the game has no Reflex of its own, use Display Commander's Reflex (sleep and latency markers) for lower latency.")),
                cog.CompactCombo(L("Window Mode"),
                    L("No changes: leave the window alone. Borderless fullscreen / windowed: resize the game's window. " +
                    "No exclusive fullscreen: stop the game switching to exclusive fullscreen, without resizing."),
                    windowModes, windowMode,
                    i => Write("WindowMode", i.ToString(CultureInfo.InvariantCulture), L("Window Mode"), windowModes[i])),
                null);

            // ── Reflex (Advanced tab, "NVIDIA Reflex (Minimal)") ──────────────────
            cog.AddSection(L("Reflex"));
            cog.AddCompactGrid(
                OnOff("ReflexAutoConfigure", L("Auto Configure Reflex"), L("Configure Reflex automatically when the game starts.")),
                OnOff("ReflexEnableSleep", L("Enable Reflex Sleep Mode"), L("Let Display Commander make Reflex sleep calls. Off by default for safety.")),
                OnOff("ReflexUseMarkers", L("Use Reflex Markers"), L("Tell NVIDIA Reflex to use latency markers.")),
                OnOff("ReflexGenerateMarkers", L("Generate Reflex Markers"), L("Add markers to the frame timeline for latency measurement.")));

            // ── Other ─────────────────────────────────────────────────────────────
            cog.AddSection(L("Other"));
            var graceSeconds = new[] { 0, 1, 2, 5, 10, 61 };
            var graceLabels = new[] { L("Off"), L("1 second"), L("2 seconds"), L("5 seconds"), L("10 seconds"), L("Always") };
            int grace = ReadInt("WinUpGraceSeconds", 1);
            int graceIdx = Array.IndexOf(graceSeconds, grace);
            var graceItems = graceLabels.ToList();
            if (graceIdx < 0) { graceItems.Add(L("{0} seconds", grace)); graceIdx = graceItems.Count - 1; }
            cog.AddCompactGrid(
                cog.CompactCombo(L("Win+Up grace time"),
                    L("How long after you switch away from a borderless game Win+Up still restores its window. " +
                    "Not in Display Commander's menu; only set in its ini."),
                    graceItems, graceIdx, i =>
                    {
                        if (i >= graceSeconds.Length) return true; // existing custom value
                        return Write("WinUpGraceSeconds", graceSeconds[i].ToString(CultureInfo.InvariantCulture), L("Win+Up grace time"), graceLabels[i]);
                    }),
                null);
            cog.AddNote(L("Target Display and Display Commander's ReShade options (global shaders path, screenshots path) are left to its in-game menu. " +
                        "RHI manages ReShade's shader and screenshot folders itself."));

            AddUpdateAllSection(cog, card, UpdateAllComponent.DisplayCommander);

            // ── Files ─────────────────────────────────────────────────────────────
            cog.AddSection(L("Files"));
            var openIniBtn = cog.MakeOpenFileButton(L("Open DisplayCommander.ini"), dcIniFile);
            var deployBtn = cog.MakeButton(L("Deploy DisplayCommander.ini"), CogButtonKind.Primary, () =>
            {
                if (string.IsNullOrEmpty(card.InstallPath)) return;
                AuxInstallService.CopyDcIni(card.InstallPath);
                openIniBtn.IsEnabled = dcIniFile != null && File.Exists(dcIniFile);
                cog.SetSuccess(L("DisplayCommander.ini copied to the game folder. Close and reopen this dialog to see its settings."));
                CrashReporter.Log($"[MainWindow.DcCogButton_Click] Deployed DisplayCommander.ini for '{card.GameName}'");
            }, L("Copies RHI's DisplayCommander.ini template into the game folder, replacing the game's current one."));
            cog.AddButtons(deployBtn, openIniBtn);

            // No default button: Enter in the FPS box must not close the dialog
            cog.Build().DefaultButton = ContentDialogButton.None;
            await cog.ShowAsync();

            if (runAfterClose != null)
            {
                try { await runAfterClose(); }
                catch (Exception ex) { CrashReporter.Log($"[MainWindow.DcCogButton_Click] DLL name change failed — {ex}"); }
                DcCogButton_Click(sender, e);
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.DcCogButton_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    /// <summary>
    /// FPS Limit dropdown (No limit, VRR presets, Custom...) with an inline box for a custom value.
    /// Display Commander stores a decimal (e.g. 239.99), so custom values may have decimals.
    /// </summary>
    private static void AddDcFpsLimitRow(CogDialog cog, double current, Func<double, bool> write)
    {
        var presets = VrrFpsPresets;
        string Fmt(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

        List<string> Items(double fps)
        {
            var items = new List<string> { L("No limit") };
            items.AddRange(presets.Select(p => p.Label));
            if (fps > 0 && !presets.Any(p => p.Fps == fps)) items.Add(L("{0} (Custom)", Fmt(fps)));
            items.Add(L("Custom..."));
            return items;
        }
        int Index(List<string> items, double fps)
        {
            if (fps <= 0) return 0;
            int i = Array.FindIndex(presets, p => p.Fps == fps);
            return i >= 0 ? i + 1 : items.Count - 2;
        }

        var items0 = Items(current);
        var combo = CogDialog.MakeCombo(items0, Index(items0, current));
        cog.AddRow(L("FPS Limit"), combo,
            L("Frame rate cap for this game. Each VRR preset sits just under that refresh rate. Custom... lets you type your own value."));

        var box = CogDialog.MakeTextBox("", L("20-1000, decimals allowed"));
        var setBtn = CogDialog.StyledButton(L("Set"), CogButtonKind.Secondary, compact: true);
        var customRow = cog.AddRow(L("Custom FPS"), CogDialog.Inline(box, setBtn), L("Type a frame rate from 20 to 1000, then press Set or Enter."));
        customRow.Visibility = Visibility.Collapsed;

        bool suppress = false;
        void Refresh(double fps)
        {
            suppress = true;
            current = fps;
            var items = Items(fps);
            combo.ItemsSource = items;
            combo.SelectedIndex = Index(items, fps);
            customRow.Visibility = Visibility.Collapsed;
            suppress = false;
        }

        combo.SelectionChanged += (_, _) =>
        {
            if (suppress) return;
            // "Custom..." is always the last item
            if (combo.SelectedIndex == combo.Items.Count - 1)
            {
                customRow.Visibility = Visibility.Visible;
                box.Text = "";
                box.Focus(FocusState.Programmatic);
                return;
            }
            customRow.Visibility = Visibility.Collapsed;
            int idx = combo.SelectedIndex;
            double fps;
            if (idx == 0) fps = 0;
            else if (idx > 0 && idx - 1 < presets.Length) fps = presets[idx - 1].Fps;
            else return; // the "(Custom)" item: already the current value
            if (write(fps)) current = fps;
            else Refresh(current);
        };

        void SetCustom()
        {
            var text = box.Text.Trim().Replace(',', '.');
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var fps) || fps < 20 || fps > 1000)
            {
                cog.SetError(L("Enter a frame rate from 20 to 1000."));
                return;
            }
            fps = Math.Round(fps, 3);
            if (write(fps)) Refresh(fps);
        }
        setBtn.Click += (_, _) => SetCustom();
        box.KeyDown += (_, ev) =>
        {
            if (ev.Key != Windows.System.VirtualKey.Enter) return;
            ev.Handled = true;
            SetCustom();
        };
    }
}
