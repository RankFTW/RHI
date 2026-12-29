// DetailPanelBuilder.Extras.HsfEngine.cs: HSF ⚙ › Frame generation engine (DLSS-G / XeMFG / ANR),
// HSF.ini [HSF] FgEngine, plus opt-in ANR (Apex Neural Rendering, HSF 0.14+) file management in HSF_anr\.

using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public partial class DetailPanelBuilder
{
    private void AddHsfFgEngineSection(CogDialog cog, GameCardViewModel card, HsfService svc, bool isInstalled, bool rhiInstalled)
    {
        var installPath = card.InstallPath ?? "";
        bool supportsXe = HsfService.SupportsXeMfg(installPath, card.Is32Bit) && HsfService.HasXeFgFiles(installPath);
        bool supportsAnr = HsfService.SupportsAnr(installPath, card.Is32Bit);
        bool hasAnr = supportsAnr && HsfService.HasAnrFiles(installPath);
        bool showAnr = supportsAnr && (FeatureFlags.AnrFg || hasAnr);
        if (!supportsXe && !showAnr) return;

        cog.AddSection(L("Frame generation engine"));
        cog.AddIntro(supportsAnr
            ? L("Pick which engine generates frames: NVIDIA DLSS-G (default), Intel XeMFG, or Apex Compute ANR (experimental, 2x to 6x). "
                + "HSF's in-game menu switches engines live without a restart in most games.")
            : L("XeMFG runs Intel's XeSS frame generation inside DLSS-G in place of NVIDIA's own (experimental). "
                + "The change applies the next time the game starts. HSF's own menu has the same choice (FG ENGINE)."));

        var engineValues = new List<string> { HsfService.EngineDlssg };
        var engineLabels = new ObservableCollection<string> { "DLSS-G" };
        if (supportsXe)
        {
            engineValues.Add(HsfService.EngineXeMfg);
            engineLabels.Add("XeMFG");
        }
        if (hasAnr)
        {
            engineValues.Add(HsfService.EngineAnr);
            engineLabels.Add("ANR");
        }

        var current = HsfService.ReadFgEngine(installPath);
        int selectedIdx = Math.Max(0, engineValues.FindIndex(v => v.Equals(current, StringComparison.OrdinalIgnoreCase)));

        ComboBox? engineCombo = null;
        bool suppressCombo = false;
        if (engineValues.Count > 1)
        {
            engineCombo = cog.AddCombo(L("Engine"),
                supportsAnr
                    ? L("DLSS-G: NVIDIA's frame generation (default). XeMFG: Intel's XeSS frame generation run inside DLSS-G, 2x to 6x. "
                        + "ANR: Apex Compute's neural frame generation (experimental, needs ANR files below). "
                        + "If XeMFG or ANR can't start, HSF falls back to DLSS-G; HSF.log says why.")
                    : L("DLSS-G: NVIDIA's frame generation. XeMFG: Intel's XeSS frame generation run inside DLSS-G, 2x to 6x. "
                        + "If XeMFG can't start, HSF falls back to DLSS-G and its overlay says "
                        + "DLSS-G (XEMFG FAILED); HSF.log says why."),
                engineLabels, selectedIdx,
                i =>
                {
                    if (suppressCombo || i < 0 || i >= engineValues.Count) return true;
                    var engine = engineValues[i];
                    if (!svc.WriteFgEngine(installPath, engine))
                    {
                        cog.SetError(L("Couldn't change HSF.ini. Close the game and try again."));
                        return false;
                    }
                    cog.SetSuccess(engine switch
                    {
                        HsfService.EngineXeMfg => L("XeMFG set. It applies the next time the game starts."),
                        HsfService.EngineAnr   => L("ANR set. It applies the next time the game starts."),
                        _                      => L("DLSS-G set. It applies the next time the game starts."),
                    });
                    return true;
                });
        }

        if (showAnr)
        {
            var rhiAnr = HsfService.IsRhiAnrInstalled(installPath);
            var anrVer = rhiAnr ? HsfService.ReadAnrVersion(installPath) : null;

            static string AnrHelpText(bool present, bool rhiOwned, string? ver) => !present
                ? L("Not installed. Downloads Apex Compute's ANR FG (closed source) into HSF_anr next to HSF.ini. FgEngine stays on DLSS-G until you pick ANR.")
                : rhiOwned
                    ? L("Installed ({0}) in HSF_anr. HSF detects new files within seconds without a restart. RHI updates and removes it with HSF.", ver ?? L("RHI"))
                    : L("Installed (manual copy in HSF_anr). HSF updates and uninstalls leave your manual copy alone unless you remove or reinstall it here.");

            var installAnrBtn = new Button
            {
                Content = hasAnr ? L("Reinstall ANR") : L("Install ANR"),
                FontSize = 12,
                Padding = new Thickness(12, 5, 12, 5),
                CornerRadius = new CornerRadius(7),
                Background = UIFactory.Brush(ResourceKeys.AccentBlueBgBrush),
                Foreground = UIFactory.Brush(ResourceKeys.AccentBlueBrush),
                BorderBrush = UIFactory.Brush(ResourceKeys.AccentBlueBorderBrush),
                BorderThickness = new Thickness(1),
            };
            var removeAnrBtn = new Button
            {
                Content = L("Remove"),
                FontSize = 12,
                Padding = new Thickness(10, 5, 10, 5),
                CornerRadius = new CornerRadius(7),
                Background = UIFactory.Brush(ResourceKeys.AccentRedBgBrush),
                Foreground = UIFactory.Brush(ResourceKeys.AccentRedBrush),
                BorderBrush = UIFactory.Brush(ResourceKeys.AccentPurpleBorderBrush),
                BorderThickness = new Thickness(1),
                Visibility = hasAnr ? Visibility.Visible : Visibility.Collapsed,
            };

            var anrHelpBlock = new TextBlock
            {
                Text = AnrHelpText(hasAnr, rhiAnr, anrVer),
                FontSize = 11.5,
                Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush),
                TextWrapping = TextWrapping.Wrap,
            };

            void SyncAnrChoice(bool nowPresent)
            {
                bool nowRhi = nowPresent && HsfService.IsRhiAnrInstalled(installPath);
                var nowVer = nowRhi ? HsfService.ReadAnrVersion(installPath) : null;
                anrHelpBlock.Text = AnrHelpText(nowPresent, nowRhi, nowVer);

                if (engineCombo == null) return;
                suppressCombo = true;
                try
                {
                    int anrIdx = engineValues.IndexOf(HsfService.EngineAnr);
                    if (nowPresent && anrIdx < 0)
                    {
                        engineValues.Add(HsfService.EngineAnr);
                        engineLabels.Add("ANR");
                    }
                    else if (!nowPresent && anrIdx >= 0)
                    {
                        bool wasAnr = engineCombo.SelectedIndex == anrIdx;
                        engineValues.RemoveAt(anrIdx);
                        engineLabels.RemoveAt(anrIdx);
                        if (wasAnr || engineCombo.SelectedIndex < 0 || engineCombo.SelectedIndex >= engineValues.Count)
                            engineCombo.SelectedIndex = 0;
                    }
                }
                finally { suppressCombo = false; }
            }

            installAnrBtn.Click += async (_, _) =>
            {
                try
                {
                    var st = _window.ViewModel.Settings;
                    var xamlRoot = installAnrBtn.XamlRoot ?? _window.Content.XamlRoot;
                    bool cogHidden = false;
                    if (!HsfService.HasAnrFiles(installPath) && !st.AnrFgClosedSourceDismissed && xamlRoot != null)
                    {
                        if (!cog.IsEmbedded) { cog.Hide(); cogHidden = true; }
                        bool go = await ShowClosedSourceNoticeAsync("ANR FG", "Apex Compute",
                            () => st.AnrFgClosedSourceDismissed, () =>
                            {
                                st.AnrFgClosedSourceDismissed = true;
                                _window.ViewModel.SaveSettingsPublic();
                            },
                            xamlRoot, "https://github.com/apex-compute/ANR");
                        if (!go)
                        {
                            if (cogHidden) _ = ShowHsfSettingsAsync(card, isInstalled, rhiInstalled, svc);
                            return;
                        }
                    }

                    installAnrBtn.IsEnabled = false;
                    removeAnrBtn.IsEnabled = false;
                    if (!cogHidden) cog.SetStatus(L("Downloading and installing ANR FG..."));
                    var error = await _window.ViewModel.InstallHsfAnrAsync(card);
                    if (cogHidden)
                    {
                        if (error != null) await ShowHsfErrorAsync(error, _window.Content.XamlRoot, L("ANR wasn't installed"));
                        _ = ShowHsfSettingsAsync(card, isInstalled, rhiInstalled, svc);
                        return;
                    }

                    installAnrBtn.IsEnabled = true;
                    removeAnrBtn.IsEnabled = true;
                    if (error != null)
                    {
                        cog.SetError(error);
                        return;
                    }
                    installAnrBtn.Content = L("Reinstall ANR");
                    removeAnrBtn.Visibility = Visibility.Visible;
                    SyncAnrChoice(true);
                    cog.SetSuccess(L("ANR files installed in HSF_anr. Pick ANR here or in HSF's in-game menu."));
                }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[AddHsfFgEngineSection] Install ANR failed — {ex.Message}");
                    installAnrBtn.IsEnabled = true;
                    removeAnrBtn.IsEnabled = true;
                    cog.SetError(L("Couldn't install ANR files: {0}", ex.Message));
                }
            };

            removeAnrBtn.Click += async (_, _) =>
            {
                try
                {
                    installAnrBtn.IsEnabled = false;
                    removeAnrBtn.IsEnabled = false;
                    cog.SetStatus(L("Removing ANR files..."));
                    var error = await _window.ViewModel.RemoveHsfAnrAsync(card);
                    installAnrBtn.IsEnabled = true;
                    removeAnrBtn.IsEnabled = true;
                    if (error != null)
                    {
                        cog.SetError(error);
                        return;
                    }
                    installAnrBtn.Content = L("Install ANR");
                    removeAnrBtn.Visibility = Visibility.Collapsed;
                    SyncAnrChoice(false);
                    cog.SetSuccess(L("ANR files removed from HSF_anr."));
                }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[AddHsfFgEngineSection] Remove ANR failed — {ex.Message}");
                    installAnrBtn.IsEnabled = true;
                    removeAnrBtn.IsEnabled = true;
                    cog.SetError(L("Couldn't remove ANR files: {0}", ex.Message));
                }
            };

            var btnRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            btnRow.Children.Add(installAnrBtn);
            btnRow.Children.Add(removeAnrBtn);
            var anrPanel = new StackPanel { Spacing = 6 };
            anrPanel.Children.Add(btnRow);
            anrPanel.Children.Add(anrHelpBlock);
            cog.AddRow(L("ANR files"), anrPanel, null);
            cog.AddNote(L("HSF with ANR has been tested on RTX 50 cards so far. If ANR can't start, HSF falls back to DLSS-G; HSF.log says why."));
        }

        if (supportsXe)
            cog.AddNote(L("XeFG can't use scRGB HDR output: in a game that has it, HSF stays on DLSS-G."));
    }
}
