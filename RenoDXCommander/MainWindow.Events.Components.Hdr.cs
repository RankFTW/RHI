// MainWindow.Events.Components.Hdr.cs — RTX HDR and Auto HDR config dialog handlers.
// Both write each change as it's made (sliders when let go): RTX HDR to the NVIDIA
// profile, Auto HDR to the Windows registry.

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    // ── Cog dialog helpers for the slider rows below ──

    /// <summary>Value readout shown to the right of a slider in a cog dialog row.</summary>
    private static TextBlock HdrCogValueText(string text, double width = 48) => new()
    {
        Text = text,
        FontSize = 12,
        Width = width,
        TextAlignment = TextAlignment.Right,
        VerticalAlignment = VerticalAlignment.Center,
        Foreground = UIFactory.Brush(ResourceKeys.TextPrimaryBrush),
    };

    /// <summary>Small text aligned with the control column of a cog dialog row (warnings, readouts).</summary>
    private static TextBlock HdrCogControlText(string text, string brushKey, double opacity = 1.0) => new()
    {
        Text = text,
        FontSize = 11,
        TextWrapping = TextWrapping.Wrap,
        Foreground = UIFactory.Brush(brushKey),
        Opacity = opacity,
        Margin = new Thickness(CogDialog.LabelColumnWidth + CogDialog.ColumnGap, -4, 0, 0),
    };

    /// <summary>Horizontal row of compact preset buttons aligned with the control column.</summary>
    private static StackPanel HdrCogPresetRow(params Button[] buttons)
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Margin = new Thickness(CogDialog.LabelColumnWidth + CogDialog.ColumnGap, -2, 0, 0),
        };
        foreach (var b in buttons) panel.Children.Add(b);
        return panel;
    }

    /// <summary>
    /// Calls <paramref name="commit"/> when a slider is let go (not every step while dragging);
    /// keyboard, controller and preset-button changes come in single steps and commit at once.
    /// The caller skips values it has already written.
    /// </summary>
    private static void HdrCogCommitOnRelease(Slider slider, Action commit)
    {
        bool dragging = false;
        slider.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((s, ev) => dragging = true), true);
        slider.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((s, ev) => { dragging = false; commit(); }), true);
        slider.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler((s, ev) => { dragging = false; commit(); }), true);
        slider.ValueChanged += (s, ev) => { if (!dragging) commit(); };
    }

    private static string HdrCogSigned(int val) => $"{(val > 0 ? "+" : "")}{val}";

    internal async void RtxHdrConfigButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var card = (sender as FrameworkElement)?.Tag as GameCardViewModel
                    ?? (sender as Button)?.Tag as GameCardViewModel;
            if (card == null || string.IsNullOrEmpty(card.InstallPath)) return;

            var dlssPresetService = App.Services.GetRequiredService<DlssPresetService>();

            // Read current values off the UI thread — these call _sessionLock.Wait(5000) and
            // will block the UI thread for up to 25s total if NVAPI is hung (e.g. after GPU sleep/wake).
            var (currentContrast, currentSaturation, currentPeakBrightness, currentMiddleGrey, currentDebanding) =
                await Task.Run(() => (
                    (int)dlssPresetService.GetRtxHdrContrast(card.GameName, card.InstallPath),
                    (int)dlssPresetService.GetRtxHdrSaturation(card.GameName, card.InstallPath),
                    (int)dlssPresetService.GetRtxHdrPeakBrightness(card.GameName, card.InstallPath),
                    (int)dlssPresetService.GetRtxHdrMiddleGrey(card.GameName, card.InstallPath),
                    (int)dlssPresetService.GetRtxHdrDebanding(card.GameName, card.InstallPath)
                ));

            // Convert stored values to display values
            int contrastDisplay = currentContrast > 0 ? currentContrast - 100 : 0;
            int saturationDisplay = currentSaturation > 0 ? currentSaturation - 100 : 0;
            int peakBrightnessDisplay = currentPeakBrightness > 0 ? currentPeakBrightness : ViewModel.Settings.PeakNits;
            if (peakBrightnessDisplay < 400) peakBrightnessDisplay = 510; // fallback default

            var cog = new CogDialog("RTX HDR", Content.XamlRoot);
            cog.AddIntro(L("Changes are written to the game's NVIDIA driver profile as you make them (sliders when you let go)."));

            // Writes run one at a time off the UI thread (NVAPI profile writes are kernel-mode calls).
            Task writeChain = Task.CompletedTask;
            void QueueWrite(string logName, Func<bool> write, string errorText)
            {
                writeChain = writeChain.ContinueWith(_ =>
                {
                    bool ok;
                    try { ok = write(); }
                    catch (Exception ex)
                    {
                        CrashReporter.Log($"[RtxHdrConfigButton_Click] {logName} write threw — {ex.Message}");
                        ok = false;
                    }
                    CrashReporter.Log($"[RtxHdrConfigButton_Click] {logName} for '{card.GameName}' written={ok}");
                    if (!ok) DispatcherQueue?.TryEnqueue(() => cog.SetError(errorText));
                }, TaskScheduler.Default);
            }

            void LiveSlider(Slider slider, Func<uint> stored, Func<uint, bool> write, string logName)
            {
                uint last = stored();
                HdrCogCommitOnRelease(slider, () =>
                {
                    var v = stored();
                    if (v == last) return;
                    last = v;
                    QueueWrite(logName, () => write(v), L("A setting wasn't written. See the log for details."));
                });
            }

            cog.AddSection(L("Picture"));

            // ── Peak Brightness ───────────────────────────────────────────────────
            var nitsSlider = new Slider { Minimum = 400, Maximum = 2000, StepFrequency = 10, Value = peakBrightnessDisplay };
            var nitsValue = HdrCogValueText(L("{0} nits", peakBrightnessDisplay), 64);
            cog.AddRow(L("Peak Brightness"), CogDialog.Inline(nitsSlider, nitsValue),
                L("Set this to your display's peak brightness in nits."));
            var nitsWarning = HdrCogControlText(L("High values may look unnatural"), ResourceKeys.AccentAmberBrush,
                peakBrightnessDisplay > 600 ? 1.0 : 0.0);
            cog.Body.Children.Add(nitsWarning);
            nitsSlider.ValueChanged += (s, ev) =>
            {
                nitsValue.Text = L("{0} nits", (int)nitsSlider.Value);
                nitsWarning.Opacity = (int)nitsSlider.Value > 600 ? 1.0 : 0.0;
            };

            // ── Contrast ──────────────────────────────────────────────────────────
            var contrastSlider = new Slider { Minimum = -100, Maximum = 100, StepFrequency = 1, Value = contrastDisplay };
            var contrastValue = HdrCogValueText(HdrCogSigned(contrastDisplay));
            contrastSlider.ValueChanged += (s, ev) => contrastValue.Text = HdrCogSigned((int)contrastSlider.Value);
            cog.AddRow(L("Contrast"), CogDialog.Inline(contrastSlider, contrastValue),
                L("0 is gamma 2.0 (default), +25 is gamma 2.2 and +50 is gamma 2.4. Higher values give deeper shadows."));

            // Gamma preset buttons
            var gammaButtons = new List<Button>();
            foreach (var (label, value) in new[] { (L("Gamma 2.0"), 0), (L("Gamma 2.2"), 25), (L("Gamma 2.4"), 50) })
            {
                var btn = CogDialog.StyledButton(label, CogButtonKind.Secondary, compact: true);
                var capturedValue = value;
                btn.Click += (s, ev) => contrastSlider.Value = capturedValue;
                gammaButtons.Add(btn);
            }
            cog.Body.Children.Add(HdrCogPresetRow(gammaButtons.ToArray()));

            // ── Middle Grey ───────────────────────────────────────────────────────
            // ITU-recommended paper white nits per peak brightness (interpolated for values between table entries)
            // Source: https://www.rtings.com/tv/learn/rtx-hdr (table from community research)
            // Formula: midGreyNits = paperWhiteNits × (0.5 ^ gamma)
            // gamma: 2.0 = contrast 0, 2.2 = contrast +25, 2.4 = contrast +50
            static double CalcPaperWhiteNits(double peakNits)
            {
                // ITU lookup table: (peakNits, paperWhiteNits)
                (double peak, double pw)[] table =
                {
                    (400,  101), (600,  138), (800,  172),
                    (1000, 203), (1500, 276), (2000, 343),
                };
                if (peakNits <= table[0].peak)  return table[0].pw;
                if (peakNits >= table[^1].peak) return table[^1].pw;
                for (int i = 0; i < table.Length - 1; i++)
                {
                    if (peakNits >= table[i].peak && peakNits <= table[i + 1].peak)
                    {
                        double t = (peakNits - table[i].peak) / (table[i + 1].peak - table[i].peak);
                        return table[i].pw + t * (table[i + 1].pw - table[i].pw);
                    }
                }
                return 203; // fallback
            }
            static double GammaFor(int contrastVal)
            {
                double gamma = contrastVal switch { 25 => 2.2, 50 => 2.4, _ => 2.0 };
                // For non-preset contrast values interpolate gamma linearly between anchors
                if (contrastVal != 0 && contrastVal != 25 && contrastVal != 50)
                    gamma = 2.0 + (contrastVal / 100.0) * 0.4; // rough linear: 0→2.0, 100→2.4
                return gamma;
            }
            static int CalcAutoMiddleGrey(double peakNits, int contrastVal)
            {
                var pw = CalcPaperWhiteNits(peakNits);
                var mg = pw * Math.Pow(0.5, GammaFor(contrastVal));
                return Math.Clamp((int)Math.Round(mg), 10, 100);
            }
            // Perceived paperwhite from middle grey and gamma: paperwhite = midGrey / (0.5 ^ gamma)
            static int CalcPerceivedPaperwhite(int midGrey, int contrastVal)
                => (int)Math.Round(midGrey / Math.Pow(0.5, GammaFor(contrastVal)));

            int mgInitial = (currentMiddleGrey >= 10 && currentMiddleGrey <= 100) ? currentMiddleGrey : 50;

            var mgSlider = new Slider { Minimum = 10, Maximum = 100, StepFrequency = 1, Value = mgInitial };
            var mgValue = HdrCogValueText(mgInitial.ToString());
            cog.AddRow(L("Middle Grey"), CogDialog.Inline(mgSlider, mgValue),
                L("Sets how bright mid-tones and paper white look. Auto works it out from Peak Brightness and Contrast; the number buttons aim for that paper white in nits."));

            // Paper white readout + washed-out warning, aligned with the control column
            var mgInfoPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 10,
                Margin = new Thickness(CogDialog.LabelColumnWidth + CogDialog.ColumnGap, -4, 0, 0),
            };
            var mgPaperWhite = new TextBlock { FontSize = 11, Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush) };
            var mgWarning = new TextBlock { Text = L("High values may look washed out"), FontSize = 11, Foreground = UIFactory.Brush(ResourceKeys.AccentAmberBrush) };
            mgInfoPanel.Children.Add(mgPaperWhite);
            mgInfoPanel.Children.Add(mgWarning);
            cog.Body.Children.Add(mgInfoPanel);

            void UpdateMiddleGreyReadout()
            {
                int mg = (int)mgSlider.Value;
                int pw = CalcPerceivedPaperwhite(mg, (int)contrastSlider.Value);
                mgValue.Text = mg.ToString();
                mgPaperWhite.Text = L("Paper white about {0} nits", pw);
                mgWarning.Opacity = pw > 203 ? 1.0 : 0.0;
            }
            UpdateMiddleGreyReadout();
            mgSlider.ValueChanged += (s, ev) => UpdateMiddleGreyReadout();
            // Also update when contrast changes (gamma affects perceived paperwhite)
            contrastSlider.ValueChanged += (s, ev) => UpdateMiddleGreyReadout();

            // Auto button + paper white preset buttons
            var mgButtons = new List<Button>();
            var autoMgBtn = CogDialog.StyledButton(L("Auto"), CogButtonKind.Secondary, compact: true);
            ToolTipService.SetToolTip(autoMgBtn, L("Calculate Middle Grey from Peak Brightness and Gamma using the ITU formula"));
            autoMgBtn.Click += (s, ev) =>
            {
                mgSlider.Value = CalcAutoMiddleGrey((int)nitsSlider.Value, (int)contrastSlider.Value);
                UpdateMiddleGreyReadout();
            };
            mgButtons.Add(autoMgBtn);
            foreach (var presetPw in new[] { 100, 125, 150, 175, 200 })
            {
                var presetBtn = CogDialog.StyledButton(presetPw.ToString(), CogButtonKind.Secondary, compact: true);
                var capturedPw = presetPw;
                ToolTipService.SetToolTip(presetBtn, L("Set Middle Grey to achieve about {0} nits paper white", presetPw));
                presetBtn.Click += (s, ev) =>
                {
                    // Reverse formula: midGrey = paperwhite × (0.5 ^ gamma)
                    var gamma = GammaFor((int)contrastSlider.Value);
                    mgSlider.Value = Math.Clamp((int)Math.Round(capturedPw * Math.Pow(0.5, gamma)), 10, 100);
                    UpdateMiddleGreyReadout();
                };
                mgButtons.Add(presetBtn);
            }
            cog.Body.Children.Add(HdrCogPresetRow(mgButtons.ToArray()));

            // ── Saturation ────────────────────────────────────────────────────────
            var satSlider = new Slider { Minimum = -100, Maximum = 100, StepFrequency = 1, Value = saturationDisplay };
            var satValue = HdrCogValueText(HdrCogSigned(saturationDisplay));
            satSlider.ValueChanged += (s, ev) => satValue.Text = HdrCogSigned((int)satSlider.Value);
            cog.AddRow(L("Saturation"), CogDialog.Inline(satSlider, satValue),
                L("-25 gives neutral saturation. Higher values make colours more vivid, lower values more muted."));

            LiveSlider(nitsSlider, () => (uint)nitsSlider.Value,
                v => dlssPresetService.SetRtxHdrPeakBrightness(card.GameName, card.InstallPath, v), "PeakNits");
            LiveSlider(contrastSlider, () => (uint)(100 + (int)contrastSlider.Value),
                v => dlssPresetService.SetRtxHdrContrast(card.GameName, card.InstallPath, v), "Contrast");
            LiveSlider(mgSlider, () => (uint)mgSlider.Value,
                v => dlssPresetService.SetRtxHdrMiddleGrey(card.GameName, card.InstallPath, v), "MidGrey");
            LiveSlider(satSlider, () => (uint)(100 + (int)satSlider.Value),
                v => dlssPresetService.SetRtxHdrSaturation(card.GameName, card.InstallPath, v), "Saturation");

            // ── Debanding ─────────────────────────────────────────────────────────
            var debandingOptions = new (string name, uint value)[]
            {
                (L("No Debanding"), 0x06),
                (L("Low Debanding"), 0x0A),
                (L("High Debanding"), 0x02),
                (L("High Debanding (Indicator)"), 0x03),
                (L("High Debanding (Indicator + Debug)"), 0x23),
            };
            bool isAdmin = VulkanLayerService.IsRunningAsAdmin();
            int selectedDbIndex = 0;
            for (int i = 0; i < debandingOptions.Length; i++)
                if (currentDebanding == (int)debandingOptions[i].value) selectedDbIndex = i;
            var debandingCombo = CogDialog.MakeCombo(debandingOptions.Select(o => o.name).ToList(), selectedDbIndex, true);
            cog.AddRow(L("Debanding"), debandingCombo,
                L("Smooths colour banding in gradients. The Indicator options add an on-screen indicator, useful for testing. "
                + "This setting also turns RTX HDR on in the driver itself, so it works without the NVIDIA App."));
            if (!isAdmin)
                cog.Body.Children.Add(HdrCogControlText(L("Without Admin Mode, Windows asks for admin rights when this is written."), ResourceKeys.AccentAmberBrush));
            uint lastDebanding = (uint)currentDebanding;
            debandingCombo.SelectionChanged += (s, ev) =>
            {
                var v = debandingOptions[Math.Max(0, debandingCombo.SelectedIndex)].value;
                if (v == lastDebanding) return; // written (maybe with UAC) only when it changes
                lastDebanding = v;
                QueueWrite($"Debanding 0x{v:X2}", () => dlssPresetService.SetRtxHdrDriverFlags(card.GameName, card.InstallPath, v),
                    L("RTX HDR: debanding wasn't saved (admin rights were refused or the write failed). See the log for details."));
            };

            // ── Default preset buttons ────────────────────────────────────────────
            var defaultsPath = RhiPaths.Combine("rtx_hdr_defaults.json");

            // Load current defaults (if any) to show whether "Set Default" is available
            bool hasDefaults = File.Exists(defaultsPath);

            cog.AddSection(L("Defaults"));
            cog.AddNote(L("Save as Default stores these values as your RTX HDR preset. Set Default loads that preset and writes it."));

            var saveDefaultBtn = CogDialog.StyledButton(L("Save as Default"), CogButtonKind.Secondary);
            ToolTipService.SetToolTip(saveDefaultBtn, L("Save current slider values as your default RTX HDR preset"));
            var setDefaultBtn = CogDialog.StyledButton(L("Set Default"), CogButtonKind.Secondary);
            setDefaultBtn.IsEnabled = hasDefaults;
            ToolTipService.SetToolTip(setDefaultBtn, hasDefaults ? L("Apply your saved default preset to the sliders") : L("No default saved yet. Use Save as Default first."));

            saveDefaultBtn.Click += (s, ev) =>
            {
                try
                {
                    var defaults = new Dictionary<string, object>
                    {
                        ["PeakBrightness"] = (int)nitsSlider.Value,
                        ["Contrast"]       = (int)contrastSlider.Value,
                        ["Saturation"]     = (int)satSlider.Value,
                        ["MiddleGrey"]     = (int)mgSlider.Value,
                        ["Debanding"]      = (int)debandingOptions[Math.Max(0, debandingCombo.SelectedIndex)].value,
                    };
                    Directory.CreateDirectory(Path.GetDirectoryName(defaultsPath)!);
                    File.WriteAllText(defaultsPath, JsonSerializer.Serialize(defaults,
                        new JsonSerializerOptions { WriteIndented = true }));
                    setDefaultBtn.IsEnabled = true;
                    ToolTipService.SetToolTip(setDefaultBtn, L("Apply your saved default preset to the sliders"));
                    cog.SetSuccess(L("Saved as your default RTX HDR preset."));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    CrashReporter.Log($"[RtxHdrConfigButton_Click] Failed to save defaults — {ex.Message}");
                    cog.SetError(L("Couldn't save the default preset: {0}", ex.Message));
                }
            };

            setDefaultBtn.Click += (s, ev) =>
            {
                try
                {
                    var json = File.ReadAllText(defaultsPath);
                    var defaults = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json);
                    if (defaults == null) return;

                    if (defaults.TryGetValue("PeakBrightness", out var pb)) nitsSlider.Value = Math.Clamp(pb.GetInt32(), 400, 2000);
                    if (defaults.TryGetValue("Contrast", out var ct)) contrastSlider.Value = Math.Clamp(ct.GetInt32(), -100, 100);
                    if (defaults.TryGetValue("Saturation", out var sat)) satSlider.Value = Math.Clamp(sat.GetInt32(), -100, 100);
                    if (defaults.TryGetValue("MiddleGrey", out var mg))
                    {
                        var mgVal = Math.Clamp(mg.GetInt32(), 10, 100);
                        mgSlider.Value = mgVal;
                    }
                    if (defaults.TryGetValue("Debanding", out var db))
                    {
                        var dbVal = db.GetInt32();
                        for (int i = 0; i < debandingOptions.Length; i++)
                        {
                            if ((int)debandingOptions[i].value == dbVal) { debandingCombo.SelectedIndex = i; break; }
                        }
                    }
                    UpdateMiddleGreyReadout();
                    cog.SetStatus(L("Default preset loaded and written."));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
                                              or InvalidOperationException or FormatException)
                {
                    CrashReporter.Log($"[RtxHdrConfigButton_Click] Failed to apply defaults — {ex.Message}");
                    cog.SetError(L("Couldn't load the default preset: {0}", ex.Message));
                }
            };

            cog.AddButtons(saveDefaultBtn, setDefaultBtn);

            // ── Dialog ────────────────────────────────────────────────────────────
            await cog.ShowAsync();
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.RtxHdrConfigButton_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }

    internal async void AutoHdrConfigButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var card = (sender as FrameworkElement)?.Tag as GameCardViewModel
                    ?? (sender as Button)?.Tag as GameCardViewModel;
            if (card == null || string.IsNullOrEmpty(card.InstallPath)) return;

            var autoHdrService  = App.Services.GetRequiredService<IAutoHdrService>();
            var gameNameService = App.Services.GetRequiredService<IGameNameService>();

            // Resolve the exe path so we can read the live registry value
            var exePath = autoHdrService.ResolveExePath(
                card.GameName, card.InstallPath,
                gameNameService.LaunchExeOverrides,
                ViewModel.Manifest?.LaunchExeOverrides);

            // Read current strength from registry (fall back to persisted value, then 50)
            int currentStrength = 50;
            if (!string.IsNullOrEmpty(exePath))
            {
                var liveStrength = autoHdrService.GetStrength(exePath);
                currentStrength = liveStrength >= 0 ? liveStrength : card.AutoHdrStrength;
            }
            else
            {
                currentStrength = card.AutoHdrStrength;
            }

            var cog = new CogDialog("Auto HDR", Content.XamlRoot);
            cog.AddIntro(L("Windows Auto HDR settings for this game. Changes are saved as you make them (the slider when you let go) and take effect on the next game launch."));

            // ── Brightness / Intensity ────────────────────────────────────────────
            var strengthSlider = new Slider { Minimum = 0, Maximum = 100, StepFrequency = 1, Value = currentStrength };
            var strengthValue = HdrCogValueText(currentStrength.ToString());
            cog.AddRow(L("Brightness"), CogDialog.Inline(strengthSlider, strengthValue),
                L("How much Auto HDR brightens the game. 0 is no boost, 50 is the default and 100 is the maximum (about 1000 nits peak)."));
            var strengthWarning = HdrCogControlText(L("High values may look unnatural"), ResourceKeys.AccentAmberBrush,
                currentStrength > 75 ? 1.0 : 0.0);
            cog.Body.Children.Add(strengthWarning);
            strengthSlider.ValueChanged += (s, ev) =>
            {
                strengthValue.Text = ((int)strengthSlider.Value).ToString();
                strengthWarning.Opacity = (int)strengthSlider.Value > 75 ? 1.0 : 0.0;
            };

            // ── Preset buttons ────────────────────────────────────────────────────
            var presetButtons = new List<Button>();
            foreach (var (label, value) in new[] { (L("Low (25)"), 25), (L("Default (50)"), 50), (L("High (75)"), 75), (L("Max (100)"), 100) })
            {
                var btn = CogDialog.StyledButton(label, CogButtonKind.Secondary, compact: true);
                var capturedValue = value;
                btn.Click += (s, ev) => strengthSlider.Value = capturedValue;
                presetButtons.Add(btn);
            }
            cog.Body.Children.Add(HdrCogPresetRow(presetButtons.ToArray()));

            if (string.IsNullOrEmpty(exePath))
                cog.AddWarning(L("Couldn't find the game's exe, so this setting won't be written to the Windows registry."));
            else
                cog.AddNote(L("Exe: {0}", exePath));

            // Saved and written as it changes; registry writes run one at a time off the UI thread.
            int lastStrength = currentStrength;
            Task writeChain = Task.CompletedTask;
            HdrCogCommitOnRelease(strengthSlider, () =>
            {
                int newStrength = (int)strengthSlider.Value;
                if (newStrength == lastStrength) return;
                lastStrength = newStrength;
                card.AutoHdrStrength = newStrength;
                gameNameService.AutoHdrStrengths[card.GameName] = newStrength;
                ViewModel.SaveSettingsPublic();
                if (string.IsNullOrEmpty(exePath)) return;
                writeChain = writeChain.ContinueWith(_ =>
                {
                    try
                    {
                        autoHdrService.Enable(exePath, newStrength);
                        CrashReporter.Log($"[AutoHdrConfigButton_Click] Applied Auto HDR strength={newStrength} for '{card.GameName}' exe='{exePath}'");
                    }
                    catch (Exception ex)
                    {
                        CrashReporter.Log($"[AutoHdrConfigButton_Click] Write failed — {ex.Message}");
                        DispatcherQueue?.TryEnqueue(() => cog.SetError(L("A setting wasn't written. See the log for details.")));
                    }
                }, TaskScheduler.Default);
            });

            await cog.ShowAsync();
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.AutoHdrConfigButton_Click] Unhandled error — {ex.Message}\n{ex.StackTrace}");
        }
    }
}
