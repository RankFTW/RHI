// DetailPanelBuilder.Extras.FrameGen.Dlssg2030Settings.cs — ⚙ dialog for DLSSG for SM86.
// Edits the game's dlssg_sm86.ini. The mod treats a mistyped value as "turn frame generation
// off", so every setting is a dropdown of valid values only.

using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace RenoDXCommander;

public partial class DetailPanelBuilder
{
    private async Task ShowDlssg2030SettingsAsync(string installPath, bool isInstalled)
    {
        var iniPath = string.IsNullOrEmpty(installPath) ? "" : Path.Combine(installPath, Dlssg20_30Service.IniFileName);
        var logPath = string.IsNullOrEmpty(installPath) ? "" : Path.Combine(installPath, Dlssg20_30Service.LogRelPath);
        bool hasIni = isInstalled && File.Exists(iniPath);

        var cog = new CogDialog("DLSSG for SM86", _window.Content.XamlRoot);
        cog.AddIntro(L("Choose DLSS up to 6X or XeSS on CUDA up to 4X on RTX 20, 30, 40 and 50 cards. The game may limit the multiplier."));
        if (await Sm86WarningAsync() is { } warning) cog.AddWarning(warning);
        cog.AddIntro(L("These settings are saved in the game's dlssg_sm86.ini. Exit the game completely and start it again for changes to apply. " +
                     "Needs NVIDIA driver R580 or newer; on older drivers the mod turns itself off. " +
                     "Hardware-accelerated GPU scheduling must be on in Windows (Settings › System › Display › Graphics), or the game's frame generation option stays greyed out."));
        if (!hasIni)
            cog.AddWarning(L("Install DLSSG for SM86 on this game to change these settings."));

        // One labelled dropdown bound to [section] key. Options are (label, ini value).
        ComboBox AddSetting(string label, string help, string section, string key, string fallback,
            (string Label, string Value)[] options, Func<string, bool>? beforeWrite = null)
        {
            var current = hasIni ? Dlssg20_30Service.ReadIniValue(iniPath, section, key) : null;
            var idx = Array.FindIndex(options, o => o.Value.Equals(current ?? fallback, StringComparison.OrdinalIgnoreCase));
            if (idx < 0) idx = Array.FindIndex(options, o => o.Value == fallback);
            return cog.AddCombo(label, help, options.Select(o => o.Label).ToList(), idx, i =>
            {
                var value = options[i].Value;
                if (beforeWrite != null && !beforeWrite(value)) return false;
                try
                {
                    Dlssg20_30Service.WriteIniValue(iniPath, section, key, value);
                    cog.SetSuccess(L("Saved {0}. Restart the game to apply.", label));
                    CrashReporter.Log($"[Dlssg2030Settings] {section}.{key}={value} in '{installPath}'");
                    return true;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    cog.SetError(L("Couldn't save {0}: {1}", label, ex.Message));
                    CrashReporter.Log($"[Dlssg2030Settings] Write failed — {ex.Message}");
                    return false;
                }
            }, isEnabled: hasIni);
        }

        AddSetting(L("Frame Generation"),
            L("Off leaves the game's own DLSS Frame Generation untouched (no FG on RTX 20/30) without uninstalling."),
            "General", "Enabled", "1",
            new[] { (L("On"), "1"), (L("Off"), "0") });

        ComboBox? framesCombo = null;
        bool engineIsXess = hasIni && "XeSS".Equals(Dlssg20_30Service.ReadIniValue(iniPath, "FrameGeneration", "Engine"), StringComparison.OrdinalIgnoreCase);
        AddSetting(L("Engine"),
            L("DLSS uses NVIDIA's frame generation model. XeSS uses Intel's model: up to 4X, uses about 0.5 GB more video memory, and on RTX 30 is faster at 1440p and below but slower at 4K. " +
            "It doesn't work with HDR (16-bit) output, and a game it can't handle closes instead of falling back to DLSS."),
            "FrameGeneration", "Engine", "DLSS",
            new[] { (L("DLSS (default)"), "DLSS"), ("XeSS (CUDA)", "XeSS") },
            beforeWrite: value =>
            {
                engineIsXess = value == "XeSS";
                // XeSS can't do 5X/6X: the mod would turn FG off, so drop to 4X
                if (engineIsXess && framesCombo != null && framesCombo.SelectedIndex is 3 or 4)
                    framesCombo.SelectedIndex = 2;
                return true;
            });

        framesCombo = AddSetting(L("Max Frames"),
            L("The multiplier the mod tells the game it supports. The game's own menu can still pick a lower one. " +
            "6X only works in games that offer 6X or Dynamic multi frame generation; games whose own frame generation stops at 4X stay at 4X."),
            "FrameGeneration", "MaxGeneratedFrames", "3",
            new[] { ("2X", "1"), ("3X", "2"), (L("4X (default)"), "3"), ("5X", "4"), ("6X", "5"), (L("Game decides"), "0") },
            beforeWrite: value =>
            {
                if ((value == "4" || value == "5") && engineIsXess)
                {
                    cog.SetError(L("XeSS goes up to 4X. Switch Engine to DLSS for 5X or 6X."));
                    return false;
                }
                return true;
            });

        AddSetting(L("Preset"),
            L("A is the default. B cleans up the HUD in generated frames, but only works if the game provides the extra images (most don't). C is FG Lite: much cheaper to run, slightly lower quality."),
            "DLSSG", "Preset", "A",
            new[] { (L("A (default)"), "A"), (L("B: HUD recomposition"), "B"), (L("C: FG Lite"), "C") });

        AddSetting(L("Speed Tier"),
            L("How far the image may differ from NVIDIA's official output. Exact tiers match it bit for bit; Fast and Fastest are a few percent quicker with tiny differences."),
            "DLSSG", "Optimized", "1",
            new[] { (L("Exact"), "0"), (L("Exact, optimised (default)"), "1"), (L("Fast"), "2"), (L("Fastest"), "3") });

        AddSetting(L("Super Resolution"),
            L("RTX 20/30 only. Speeds up DLSS Super Resolution with the mod's own kernels. Auto Performance is the fastest, Auto Precision stays closest to NVIDIA's image; both speed up only the Performance and Ultra Performance modes. " +
              "The M / L options pin that preset on every quality mode (slower than the game's default in Quality, Balanced and DLAA); FP16 runs NVIDIA's own kernels for comparison. No effect while Ray Reconstruction is on."),
            "SuperResolution", "Mode", "Off",
            new[]
            {
                (L("Off (default)"), "Off"), (L("Auto Performance"), "Auto-PERF"), (L("Auto Precision"), "Auto-INT8"),
                ("M-PERF", "M-PERF"), ("L-PERF", "L-PERF"), ("M-INT8", "M-INT8"), ("L-INT8", "L-INT8"), ("M-FP16", "M-FP16"), ("L-FP16", "L-FP16"),
            });

        AddSetting(L("Ray Reconstruction"),
            L("RTX 20/30 only, needs NVIDIA driver 580 or newer. Speeds up DLSS Ray Reconstruction with the mod's own kernels. Performance is the fastest, Mixed stays closest to NVIDIA's image. Off leaves the game's own Ray Reconstruction untouched."),
            "RayReconstruction", "Mode", "Off",
            new[] { (L("Off (default)"), "Off"), (L("Performance"), "Performance"), (L("Mixed"), "Mixed") });

        AddSetting(L("Log detail"),
            L("Details records whether the mod loaded and why frame generation is off. Use it to check the install or report a problem."),
            "Logging", "Level", "1",
            new[] { (L("Errors only (default)"), "1"), (L("Details"), "2") });

        cog.AddSection(L("Files"));
        cog.AddButtons(cog.MakeOpenFileButton(L("Open dlssg_sm86.ini"), iniPath), cog.MakeOpenFileButton(L("Open log"), logPath));

        AddHideExtraSection(cog, ExtraIds.Dlssg2030);
        await cog.ShowAsync();
    }
}
