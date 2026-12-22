// DetailPanelBuilder.NeuralRendering.NrNexus.cs — installs and swaps versions for the NR Nexus
// Neural Rendering method (williamstosh/DLSS5-NR-Nexus; NrNexusService does the file work).

using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public partial class DetailPanelBuilder
{
    /// <summary>Addon type for the middle version combo: NR Nexus's own GitHub releases.</summary>
    private const string NrNexusAddonType = "nrnexus";

    /// <summary>
    /// Downloads NR Nexus (the version picked in the NR Nexus Version combo, or Latest) and deploys
    /// <c>renodx-dlss5.addon64</c> + the <c>NR-Nexus\</c> companion folder. If the user explicitly
    /// picked a non-Latest NR DLL version, copies it into <c>NR-Nexus\nvngx_dlssnr.dll</c>; otherwise
    /// keeps the RTX 20–50 runtime bundled inside the NR Nexus archive.
    /// </summary>
    private async Task InstallNrNexusAsync(GameCardViewModel card, Button statusBtn, ComboBox addonVersionCombo,
        ComboBox nrVersionCombo, IDlssStreamlineService dlssSvc, NrNexusService nrNexusSvc)
    {
        var installPath = card.InstallPath!;
        var gameName    = card.GameName;
        var store       = card.Source ?? "";

        var verItem = await DispatchAsync<string?>(_window.DispatcherQueue!, () => addonVersionCombo.SelectedItem as string).ConfigureAwait(false);
        var wanted = PinnedFromCombo(verItem);
        _window.DispatcherQueue?.TryEnqueue(() => statusBtn.Content = wanted == null
            ? L("Downloading NR Nexus (~445 MB)...")
            : L("Downloading NR Nexus v{0}...", wanted));

        var (sourceDir, pinned) = await nrNexusSvc.EnsureSourceAsync(wanted).ConfigureAwait(false);
        if (sourceDir == null)
            throw new InvalidOperationException("NR Nexus couldn't be downloaded");
        _window.ViewModel.SetNrAddonVersion(gameName, pinned, store);

        // Only override the bundled NR-Nexus\nvngx_dlssnr.dll when the user explicitly chose a specific version
        var nrSel = await DispatchAsync<string?>(_window.DispatcherQueue!, () => nrVersionCombo.SelectedItem as string).ConfigureAwait(false);
        string? nrSrc = null;
        if (!string.IsNullOrEmpty(nrSel) && !nrSel.StartsWith("Latest", StringComparison.Ordinal))
        {
            _window.DispatcherQueue?.TryEnqueue(() => statusBtn.Content = L("Getting the NR DLL..."));
            nrSrc = await ResolveNrDllSourceAsync(nrSel, dlssSvc).ConfigureAwait(false);
        }

        _window.DispatcherQueue?.TryEnqueue(() => statusBtn.Content = L("Installing NR Nexus..."));
        await Task.Run(() => nrNexusSvc.Install(installPath, nrSrc, sourceDir, pinned)).ConfigureAwait(false);
        CrashReporter.Log($"[NeuralRendering.NrNexus] Installed {(pinned != null ? $"v{pinned} (pinned)" : "latest")} for '{gameName}'");
    }

    /// <summary>
    /// Version picked while NR Nexus is installed: swaps the add-on and companion folder in place
    /// and saves the pin. "Latest" goes back to auto-updating.
    /// </summary>
    private async Task SwapNrNexusVersionAsync(GameCardViewModel card, string? wanted, NrNexusService nrNexusSvc)
    {
        var installPath = card.InstallPath!;
        var savedNr = _window.ViewModel.GetNrDllVersion(card.GameName, card.Source ?? "");
        var (sourceDir, pinned) = await nrNexusSvc.EnsureSourceAsync(wanted).ConfigureAwait(false);
        if (sourceDir == null)
        {
            CrashReporter.Log($"[NeuralRendering.NrNexus] v{wanted ?? "latest"} not available — swap skipped");
            return;
        }
        // The release brings its own NR DLL: put the version picked in NR DLL Version back over it
        string? nrSrc = null;
        if (!string.IsNullOrEmpty(savedNr))
            nrSrc = await NrNexusService.ResolveSavedNrDllAsync(savedNr, _dlssStreamlineService).ConfigureAwait(false)
                ?? await ResolveNrDllSourceAsync(savedNr, _dlssStreamlineService).ConfigureAwait(false);
        await Task.Run(() => nrNexusSvc.Install(installPath, nrSrc, sourceDir, pinned)).ConfigureAwait(false);
        CrashReporter.Log($"[NeuralRendering.NrNexus] Swapped to {(pinned != null ? $"v{pinned} (pinned)" : "latest")} for '{card.GameName}'");
    }

    /// <summary>
    /// Opens the NR Nexus settings cog dialog to pre-configure Frame Generation settings in
    /// <c>[RenoDX.DLSS5]</c> inside <c>reshade.ini</c> (changes require a game restart, so setting
    /// them here avoids having to launch, change, and restart).
    /// </summary>
    private async Task ShowNrNexusCogAsync(GameCardViewModel card)
    {
        var installPath = card.InstallPath;
        if (string.IsNullOrEmpty(installPath)) return;

        var vals = await Task.Run(() => NrNexusService.ReadIniSection(installPath));
        int ReadInt(string key, int fallback) =>
            vals.TryGetValue(key, out var raw) && int.TryParse(raw, out var n) ? n : fallback;

        var cog = new CogDialog("NR Nexus", _window.Content.XamlRoot);
        cog.AddNote(L("Pre-configure NR Nexus Frame Generation in reshade.ini ([RenoDX.DLSS5]) before launching the game so you don't need a restart."));

        void SaveKey(string key, string val, string label)
        {
            if (NrNexusService.WriteIniValue(installPath, key, val))
            {
                vals[key] = val;
                CrashReporter.Log($"[DetailPanelBuilder.NrNexusCog] {key}={val} for '{card.GameName}'");
                cog.SetSuccess(L("Saved {0} to reshade.ini.", label));
            }
            else
            {
                cog.SetError(L("Couldn't write reshade.ini — close the game if it's running."));
            }
        }

        // ── Frame Generation ──────────────────────────────────────────────────
        cog.AddSection(L("Frame Generation"));

        int fgVal = Math.Clamp(ReadInt("NRIndependentFG", 0), 0, 2);
        cog.AddCombo(L("Frame Generation"),
            L("Enables NR Nexus frame generation (saved as NRIndependentFG). Takes effect on next game launch."),
            new[] { L("Off"), L("On (Optical flow / guides)"), L("On (Native only)") },
            fgVal, i => SaveKey("NRIndependentFG", i.ToString(), L("Frame Generation")));

        int fgInputVal = Math.Clamp(ReadInt("NRFrameGenerationInput", 0), 0, 4);
        cog.AddCombo(L("FG Input Source"),
            L("Nexus FG uses NR Nexus's own pipeline; the Replace options intercept the game's built-in FG SDK."),
            new[] { "Nexus FG", L("Replace game DLSS-G"), L("Replace game FSR FG"), L("Replace game FSR 3.0 FG"), L("Replace game XeSS-FG") },
            fgInputVal, i => SaveKey("NRFrameGenerationInput", i.ToString(), L("FG Input Source")));

        var engineMap = new[] { 3, 2, 1, 0 }; // Display NVIDIA DLSS MFG & VFG first
        var engineLabels = new[] { "NVIDIA DLSS MFG (Streamline)", "NVIDIA VFG (Standalone)", "Intel XeSS-FG", "AMD FSR FG" };
        int engineCur = Array.IndexOf(engineMap, ReadInt("NRIndependentFGBackend", 3));
        if (engineCur < 0) engineCur = 0;
        cog.AddCombo(L("FG Engine"),
            L("Frame generation backend used when Frame Generation is On (saved as NRIndependentFGBackend)."),
            engineLabels, engineCur, i => SaveKey("NRIndependentFGBackend", engineMap[i].ToString(), L("FG Engine")));

        int flowVal = ReadInt("NRTemporalGuideEstimation", 0) != 0 ? 1 : 0;
        cog.AddCombo(L("Optical Flow Estimation"),
            L("Needed only for optical-flow DLAA or FG paths that require estimated motion. NVIDIA VFG works with it off."),
            new[] { L("Off"), L("On") },
            flowVal, i => SaveKey("NRTemporalGuideEstimation", i.ToString(), L("Optical Flow Estimation")));

        // ── NVIDIA DLSS MFG (Streamline) ──────────────────────────────────────
        cog.AddSection("NVIDIA DLSS MFG");

        var mfgModelMap = new[] { 1, 0, 2 }; // Matches NR Nexus display order: XeSS-FG, DLSS-G, NVIDIA VFG
        var mfgModelLabels = new[] { "XeSS-FG", "DLSS-G", "NVIDIA VFG" };
        int mfgModelCur = Array.IndexOf(mfgModelMap, ReadInt("NRDLSSMFGModel", 1));
        if (mfgModelCur < 0) mfgModelCur = 0;
        cog.AddCombo(L("DLSS MFG Model"),
            L("Generation model used inside NVIDIA DLSS MFG with Streamline pacing. NVIDIA VFG needs no motion vectors or depth."),
            mfgModelLabels, mfgModelCur, i => SaveKey("NRDLSSMFGModel", mfgModelMap[i].ToString(), L("DLSS MFG Model")));

        int mfgMultIdx = Math.Clamp(ReadInt("NRDLSSMFGMultiplier", 3) - 2, 0, 4);
        cog.AddCombo(L("DLSS MFG Multiplier"),
            L("Frame multiplier for NVIDIA DLSS MFG (2x–6x)."),
            new[] { "2x", "3x", "4x", "5x", "6x" },
            mfgMultIdx, i => SaveKey("NRDLSSMFGMultiplier", (i + 2).ToString(), L("DLSS MFG Multiplier")));

        // ── NVIDIA VFG (Standalone) ───────────────────────────────────────────
        cog.AddSection("NVIDIA VFG (Standalone)");

        int vfgQual = Math.Clamp(ReadInt("NRIndependentVFGModel", 1), 0, 2);
        cog.AddCombo(L("VFG Quality"),
            L("Quality preset for NVIDIA VFG (shared between DLSS MFG VFG and Standalone VFG)."),
            new[] { L("Low"), L("Medium"), L("High") },
            vfgQual, i => SaveKey("NRIndependentVFGModel", i.ToString(), L("VFG Quality")));

        int vfgMultIdx = Math.Clamp(ReadInt("NRIndependentVFGMultiplier", 2) - 2, 0, 4);
        cog.AddCombo(L("VFG Multiplier"),
            L("Frame multiplier for Standalone NVIDIA VFG (2x–6x)."),
            new[] { "2x", "3x", "4x", "5x", "6x" },
            vfgMultIdx, i => SaveKey("NRIndependentVFGMultiplier", (i + 2).ToString(), L("VFG Multiplier")));

        // ── Intel XeSS-FG (Standalone) ────────────────────────────────────────
        cog.AddSection("Intel XeSS-FG");

        int xefgFramesIdx = Math.Clamp(ReadInt("NRIndependentXeFGFrames", 1) - 1, 0, 2);
        cog.AddCombo(L("XeSS-FG Multiplier"),
            L("Frame multiplier for Standalone Intel XeSS-FG (2x = 1 generated frame, 3x = 2, 4x = 3)."),
            new[] { "2x", "3x", "4x" },
            xefgFramesIdx, i => SaveKey("NRIndependentXeFGFrames", (i + 1).ToString(), L("XeSS-FG Multiplier")));

        int xefgSl = ReadInt("NRIndependentXeFGStreamline", 0) != 0 ? 1 : 0;
        cog.AddCombo(L("XeSS-FG Streamline Pacing"),
            L("Optional NVIDIA Streamline pacing mode for Standalone Intel XeSS-FG."),
            new[] { L("Off"), L("On") },
            xefgSl, i => SaveKey("NRIndependentXeFGStreamline", i.ToString(), L("XeSS-FG Streamline Pacing")));

        int xefgTensor = ReadInt("NRIndependentXeFGTensorCore", 0) != 0 ? 1 : 0;
        cog.AddCombo(L("XeSS-FG Tensor Core"),
            L("Enables Tensor Core acceleration for Intel XeSS-FG on RTX GPUs."),
            new[] { L("Off"), L("On") },
            xefgTensor, i => SaveKey("NRIndependentXeFGTensorCore", i.ToString(), L("XeSS-FG Tensor Core")));

        await cog.ShowAsync();
    }
}
