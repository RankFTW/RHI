// DetailPanelBuilder.NeuralRendering.NrNexusCog.cs -- NR Nexus's ⚙: its frame generation settings in reshade.ini
// ([RenoDX.DLSS5]). What the keys mean and which belong together is in NrNexusFg.

using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public partial class DetailPanelBuilder
{
    /// <summary>
    /// The NR Nexus ⚙. Laid out as NR Nexus 2.0's own page: the algorithm first, then the output it uses. A game on 1.x
    /// keeps that version's Streamline pacing switch and doesn't get Dynamic, which it doesn't have.
    /// </summary>
    private async Task ShowNrNexusCogAsync(GameCardViewModel card)
    {
        var installPath = card.InstallPath;
        if (string.IsNullOrEmpty(installPath)) return;

        var (raw, version, fullscreen, bridge, sourceApi) = await Task.Run(() =>
        {
            _window.ViewModel.RequireNexusCard(card);
            var bridgeInstalled = NrNexusBridgeInstall.IsInstalled(installPath);
            if (!bridgeInstalled && NrNexusBridgeInstall.HasLayout(installPath))
                throw new InvalidDataException(L("Check the installed NR Nexus Bridge files."));
            return (NrNexusService.ReadIniSection(installPath),
                NrNexusService.InstalledConfigVersion(installPath),
                NrNexusService.SupportsFullscreenMode(installPath), bridgeInstalled,
                bridgeInstalled ? NrNexusBridgeInstall.ReadApi(installPath) : GraphicsApiType.Unknown);
        });
        if (_window.IsShuttingDown || card != _nrPanelCard) return;
        // Shown as 2.0 will read it: 1.x's XeSS-FG with Streamline pacing is its Streamline output
        bool v2 = NrNexusFg.IsV2(version), v3 = NrNexusFg.IsV3(version), frayxel = NrNexusFg.HasFrayxel(version);
        var vals = v2 && !v3 && NrNexusFg.KnownVersion(version) ? NrNexusFg.Overlay(raw, NrNexusFg.LegacyUpgrade(raw)) : raw;
        int Select(string key, int min, int max, int fallback) => NrNexusFg.Selection(vals, key, min, max, fallback);
        int Read(string key, int min, int max, int fallback) => NrNexusFg.Number(vals, key, min, max, fallback);

        var cog = new CogDialog("NR Nexus", _window.Content.XamlRoot);
        cog.AddNote(L("Settings apply to this game on its next launch."));

        bool Save(string label, Dictionary<string, string?> changes, bool frameGeneration = true)
        {
            var all = frameGeneration ? NrNexusFg.Complete(raw, changes, version) : changes;
            if (_window.ViewModel.NexusCardError(card) is { } error)
            {
                cog.SetError(error);
                return false;
            }
            if (!NrNexusService.WriteIniValues(installPath, all))
            {
                cog.SetError(L("Couldn't save NR Nexus settings. Close the game if it's running."));
                return false;
            }
            raw = NrNexusFg.Overlay(raw, all);
            vals = NrNexusFg.Overlay(vals, all);
            CrashReporter.Log($"[DetailPanelBuilder.NrNexusCog] {string.Join(", ", all.Select(c => $"{c.Key}={c.Value ?? "(removed)"}"))} for '{card.GameName}'");
            cog.SetSuccess(L("Saved {0} for this game.", label));
            return true;
        }
        bool SaveKey(string label, string key, int value) => Save(label, new() { [key] = NrNexusFg.Text(value) });

        bool SaveDisplay(string label, string key, int value) =>
            Save(label, new() { [key] = NrNexusFg.Text(value) }, frameGeneration: false);

        cog.AddSection(L("Display"));
        cog.AddCombo(L("Fullscreen mode"),
            L("Keep the game on its current display without exclusive mode. Resolution and refresh rate remain separate settings."),
            v3 ? new[] { L("Follow the game"), L("Force borderless fullscreen"), L("Auto") }
                : new[] { L("Follow the game"), L("Force borderless fullscreen") },
            fullscreen ? Select(NrNexusFg.Fullscreen, 0, NrNexusFg.FullscreenMaximum(version), v3 ? 2 : 0) : -1,
            i => fullscreen && SaveDisplay(L("Fullscreen mode"), "NRFullscreenMode", i), isEnabled: fullscreen);
        if (!fullscreen)
            cog.AddNote(L("Fullscreen mode requires NR Nexus 2.3.0-dev.1 or later."));

        if (bridge)
        {
            cog.AddCombo(L("DPI awareness"),
                L("Let this game handle display scaling when RHI launches its executable directly. Other games and Windows settings are unchanged."),
                new[] { L("Follow the game"), L("Enable for this game") },
                Read("NRBridgeDpiAware", 0, 1, 0),
                i => SaveDisplay(L("DPI awareness"), "NRBridgeDpiAware", i));
            if (sourceApi == GraphicsApiType.DirectX9)
                cog.AddCombo(L("D3D9Ex acceleration"),
                    L("Try D3D9Ex resource sharing. Turn this off if the game has rendering issues."),
                    new[] { L("Off"), L("On") }, Read("NRBridgeUpgradeD3D9", 0, 1, 0),
                    i => SaveDisplay(L("D3D9Ex acceleration"), "NRBridgeUpgradeD3D9", i));
        }

        // ── Frame Generation ──────────────────────────────────────────────────
        cog.AddSection(L("Frame Generation"));

        cog.AddCombo(L("Frame Generation"),
            L("Enables NR Nexus frame generation (saved as NRIndependentFG). Takes effect on next game launch."),
            v3 || !NrNexusFg.KnownVersion(version) ? new[] { L("Off"), L("On") } : new[] { L("Off"), L("On (Optical flow / guides)"), L("On (Native only)") },
            NrNexusFg.KnownVersion(version) ? NrNexusFg.EnabledSelection(vals, version) : Select(NrNexusFg.Enabled, 0, 1, 0), i => SaveKey(L("Frame Generation"), NrNexusFg.Enabled, i));

        cog.AddCombo(L("FG Input Source"),
            L("Nexus FG uses NR Nexus's own pipeline; the Replace options intercept the game's built-in FG SDK."),
            v3 ? new[] { "Nexus FG", L("Replace game DLSS-G"), L("Replace game FSR FG"), L("Replace game FSR 3.0 FG"), L("Replace game XeSS-FG"), L("Auto") }
                : new[] { "Nexus FG", L("Replace game DLSS-G"), L("Replace game FSR FG"), L("Replace game FSR 3.0 FG"), L("Replace game XeSS-FG") },
            Select(NrNexusFg.Input, 0, NrNexusFg.InputMaximum(version), v3 ? 5 : 0), i => SaveKey(L("FG Input Source"), NrNexusFg.Input, i));

        static string OutputName(NrNexusFg.Output o) => o switch
        {
            NrNexusFg.Output.Streamline => "NVIDIA Streamline",
            NrNexusFg.Output.IntelSdk => "Intel SDK",
            NrNexusFg.Output.Nexus => "Nexus",
            _ => "AMD FSR",
        };

        // The outputs depend on the algorithm, so the second list is refilled when the first one changes
        var route = NrNexusFg.ReadRoute(vals, version);
        NrNexusFg.Algorithm? algorithm = route?.Algorithm;
        NrNexusFg.Output? output = route?.Output;
        ComboBox? outputCombo = null;
        bool fillingOutputs = false;
        void FillOutputs()
        {
            fillingOutputs = true;
            var outputs = algorithm is { } a ? NrNexusFg.OutputsFor(a) : Array.Empty<NrNexusFg.Output>();
            outputCombo!.ItemsSource = outputs.Select(OutputName).ToList();
            outputCombo.SelectedIndex = output is { } o ? outputs.ToList().IndexOf(o) : -1;
            outputCombo.IsEnabled = outputs.Count > 1;
            fillingOutputs = false;
        }

        cog.AddCombo(L("FG Algorithm"),
            L("What makes the extra frames. NVIDIA VFG needs only the picture, no motion vectors or depth."),
            frayxel ? new[] { "XeSS-FG", "DLSS-G", "NVIDIA VFG", "AMD FSR FG", "Frayxel-FG" }
                : new[] { "XeSS-FG", "DLSS-G", "NVIDIA VFG", "AMD FSR FG" },
            algorithm.HasValue ? (int)algorithm.Value : -1, i =>
            {
                var picked = (NrNexusFg.Algorithm)i;
                if (!Save(L("FG Algorithm"), NrNexusFg.RouteChanges(picked, output ?? NrNexusFg.OutputsFor(picked)[0]))) return false;
                route = NrNexusFg.ReadRoute(vals, version);
                algorithm = route?.Algorithm; output = route?.Output;
                FillOutputs();
                return true;
            });

        outputCombo = CogDialog.MakeCombo(Array.Empty<string>(), -1);
        FillOutputs();
        outputCombo.SelectionChanged += (_, _) =>
        {
            if (fillingOutputs || outputCombo.SelectedIndex < 0 || algorithm is not { } a) return;
            var picked = NrNexusFg.OutputsFor(a)[outputCombo.SelectedIndex];
            if (picked == output) return;
            if (Save(L("Output Method"), NrNexusFg.RouteChanges(a, picked))) output = picked;
            else FillOutputs();
        };
        cog.AddRow(L("Output Method"), outputCombo,
            L("How the frames reach the screen. NVIDIA Streamline is recommended where it works. Each output has its own multiplier below."));

        if (v3)
            cog.AddCombo(L("Scene Feed"),
                L("Automatically discover and reconstruct scene data. Direct inputs and supported estimation remain available when off."),
                new[] { L("Off"), L("On") }, Select(NrNexusFg.SceneFeed, 0, 1, 1),
                i => SaveKey(L("Scene Feed"), NrNexusFg.SceneFeed, i));
        else if (NrNexusFg.KnownVersion(version))
            cog.AddCombo(L("Optical Flow Estimation"),
            L("Needed only for optical-flow DLAA or FG paths that require estimated motion. NVIDIA VFG works with it off."),
            new[] { L("Off"), L("On") },
            Select(NrNexusFg.OpticalFlow, 0, 1, 0), i => SaveKey(L("Optical Flow Estimation"), NrNexusFg.OpticalFlow, i));

        // ── NVIDIA Streamline output ──────────────────────────────────────────
        cog.AddSection("NVIDIA Streamline");

        var slMultipliers = new List<string> { "2x", "3x", "4x", "5x", "6x" };
        if (v2) slMultipliers.Add(L("Dynamic"));
        bool dynamic = v2 && Read(NrNexusFg.SlDynamic, 0, 1, v3 ? 1 : 0) == 1;
        ComboBox? maxCombo = null, targetCombo = null;
        cog.AddCombo(L("Streamline Multiplier"),
            v2 ? L("Frame multiplier with NVIDIA Streamline output. Dynamic lets the driver pick it to reach your display's refresh rate, on graphics cards and drivers that support it.")
               : L("Frame multiplier with NVIDIA Streamline output."),
            slMultipliers, dynamic ? 5 : Read(NrNexusFg.SlMultiplier, 2, 6, 3) - 2, i =>
            {
                bool nowDynamic = i == 5;
                var changes = new Dictionary<string, string?>();
                if (v2) changes[NrNexusFg.SlDynamic] = nowDynamic ? "1" : "0";
                if (!nowDynamic) changes[NrNexusFg.SlMultiplier] = NrNexusFg.Text(i + 2);
                if (!Save(L("Streamline Multiplier"), changes)) return false;
                if (maxCombo != null) maxCombo.IsEnabled = nowDynamic;
                if (targetCombo != null) targetCombo.IsEnabled = nowDynamic;
                return true;
            });

        if (v2)
        {
            var maxima = new[] { 0, 2, 3, 4, 5, 6 };
            maxCombo = cog.AddCombo(L("Dynamic Maximum"),
                L("The highest multiplier Dynamic may use."),
                maxima.Select(m => m == 0 ? L("Auto") : $"{m}x").ToList(),
                Math.Max(0, Array.IndexOf(maxima, Read(NrNexusFg.SlDynamicMaximum, 2, 6, 0))),
                i => SaveKey(L("Dynamic Maximum"), NrNexusFg.SlDynamicMaximum, maxima[i]), dynamic);

            var targets = new List<(int Fps, string Label)> { (0, L("Display refresh rate")) };
            targets.AddRange(DlssPresetService.MfgTargetFpsCaps.Select(c => ((int)c.Fps, L(c.Label))));
            int target = Read(NrNexusFg.SlDynamicTarget, 20, 1000, 0);
            if (targets.All(t => t.Fps != target)) targets.Add((target, L("{0} FPS", target)));
            targetCombo = cog.AddCombo(L("Dynamic Target"),
                L("The frame rate Dynamic aims for. With V-Sync on, Streamline ignores it and stays near the refresh rate."),
                targets.Select(t => t.Label).ToList(), targets.FindIndex(t => t.Fps == target),
                i => SaveKey(L("Dynamic Target"), NrNexusFg.SlDynamicTarget, targets[i].Fps), dynamic);
        }

        // An output with its own multiplier: Auto (the software picks) or fixed
        void AddOwnMultiplier(string label, string help, string autoKey, string key, int max, int valueOf2x)
        {
            var items = new List<string> { L("Auto") };
            for (int m = 2; m <= max; m++) items.Add($"{m}x");
            int current = Read(autoKey, 0, 1, 0) == 1 ? 0 : Read(key, valueOf2x, valueOf2x + max - 2, valueOf2x) - valueOf2x + 1;
            cog.AddCombo(label, help, items, current, i => Save(label, i == 0
                ? new() { [autoKey] = "1" }
                : new() { [autoKey] = "0", [key] = NrNexusFg.Text(i - 1 + valueOf2x) }));
        }

        // ── NVIDIA VFG ────────────────────────────────────────────────────────
        cog.AddSection("NVIDIA VFG");

        cog.AddCombo(L("VFG Quality"),
            L("Quality of NVIDIA VFG, with either output."),
            new[] { L("Low"), L("Medium"), L("High") },
            Read(NrNexusFg.VfgQuality, 0, 2, 1), i => SaveKey(L("VFG Quality"), NrNexusFg.VfgQuality, i));
        AddOwnMultiplier(L("VFG Multiplier"), L("Frame multiplier for NVIDIA VFG with Nexus output (2x–8x)."),
            NrNexusFg.VfgAuto, NrNexusFg.VfgMultiplier, 8, 2);

        // ── Intel XeSS-FG ─────────────────────────────────────────────────────
        if (frayxel)
        {
            cog.AddSection("Frayxel-FG");
            cog.AddCombo(L("Frayxel-FG quality"), L("Frayxel-FG quality with NVIDIA Streamline output."),
                new[] { L("Standard"), L("Balanced"), L("Performance") },
                Select(NrNexusFg.FrayxelQuality, 0, 2, 0), i => SaveKey(L("Frayxel-FG quality"), NrNexusFg.FrayxelQuality, i));
            cog.AddCombo(L("Enhanced HUD protection"), L("Optional extra HUD protection for Frayxel-FG."),
                new[] { L("Off"), L("On") }, Select(NrNexusFg.FrayxelHud, 0, 1, v3 ? 0 : 1),
                i => SaveKey(L("Enhanced HUD protection"), NrNexusFg.FrayxelHud, i));
        }

        cog.AddSection("Intel XeSS-FG");

        AddOwnMultiplier(L("XeSS-FG Multiplier"), L("Frame multiplier for XeSS-FG with Intel SDK or Nexus output (2x–6x)."),
            NrNexusFg.XefgAuto, NrNexusFg.XefgFrames, 6, 1);

        if (!v2)
            cog.AddCombo(L("XeSS-FG Streamline Pacing"),
                L("Optional NVIDIA Streamline pacing mode for Standalone Intel XeSS-FG."),
                new[] { L("Off"), L("On") },
                Read(NrNexusFg.XefgStreamline, 0, 1, 0), i => SaveKey(L("XeSS-FG Streamline Pacing"), NrNexusFg.XefgStreamline, i));

        cog.AddCombo(L("XeSS-FG Tensor Core"),
            L("Enables Tensor Core acceleration for Intel XeSS-FG on RTX GPUs."),
            new[] { L("Off"), L("On") },
            NrNexusFg.TensorCoreOn(vals, v2) ? 1 : 0, i => SaveKey(L("XeSS-FG Tensor Core"), NrNexusFg.TensorCore, i));

        await cog.ShowAsync();
    }
}
