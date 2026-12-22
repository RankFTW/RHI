// DetailPanelBuilder.Extras.RtxEncoreSettings.cs -- RTX Encore ⚙: settings worth choosing before launch
// (frame generation, XeFG, HUD/UI, upscaling, Smooth Motion, Neural Rendering core options, compatibility),
// the Neural Rendering DLL and the Intel XeSS files status. Settings are edited in place in
// rtx-encore.jsonc (RtxEncoreConfig), beside the mod. The overlay, NR styles/per-pass tuning, shortcuts
// and diagnostics stay in RTX Encore's in-game menu (Insert).

using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public partial class DetailPanelBuilder
{
    private static string[] RtxOffOn => new[] { L("Off"), L("On") };
    private static readonly string[] RtxOffOnValues = { "false", "true" };

    /// <summary>The Games without DLSS status line: which NVIDIA files RHI put in for RTX Encore, or why not.</summary>
    private static string RtxEncoreNoDlssStatusText(RtxEncoreService svc, string installPath, bool encoreInstalled)
    {
        if (!encoreInstalled)
            return L("RHI installs the NVIDIA files when RTX Encore is installed in a game that ships no DLSS.");
        var st = svc.ReadNoDlssRuntimeStatus(installPath);
        string Part(string what, bool installed, bool missing, RtxEncoreService.NoDlssUnitState? last)
        {
            if (installed) return L("{0}: installed by RHI.", what);
            if (missing) return L("{0}: {1}.", what, RtxEncoreService.ReasonUserRemoved);
            if (last?.Reason is { Length: > 0 } r) return L("{0}: not installed ({1}).", what, r);
            return L("{0}: not installed yet (RHI checks when RTX Encore is installed and when RHI starts).", what);
        }
        return L("NVIDIA files RTX Encore needs here.") + " " +
               Part(L("DLSS upscaling file"), st.UpscalingInstalled, st.UpscalingMissing, st.LastResult?.Upscaling) + " " +
               Part(L("Frame generation files"), st.FrameGenInstalled, st.FrameGenMissing, st.LastResult?.FrameGeneration);
    }

    /// <summary>⚙ dialog for RTX Encore. Every change is saved as soon as it's made.</summary>
    private async Task ShowRtxEncoreSettingsAsync(GameCardViewModel card, RtxEncoreService svc,
        string installPath, bool isInstalled, bool nrDeployed)
    {
        var gameName = card.GameName;
        var store    = card.Source ?? "";
        var installedAs = _window.ViewModel.GetRtxEncoreInstalledAs(gameName, store);
        string? modDir  = isInstalled && !string.IsNullOrEmpty(installedAs) ? svc.ModDir(installPath, installedAs) : null;
        string? cfgPath = modDir != null ? Path.Combine(modDir, RtxEncoreConfig.FileName) : null;
        bool canEdit = cfgPath != null;

        var cog = new CogDialog("RTX Encore", _window.Content.XamlRoot);
        cog.AddIntro(L("Set these before you play. Most need a game restart to apply (the tooltips say which). " +
                     "The overlay, Neural Rendering styles, shortcuts and diagnostics are in RTX Encore's in-game menu (Insert)."));
        if (!canEdit)
            cog.AddNote(L("Install RTX Encore to change these settings."));
        else if (!File.Exists(cfgPath))
            cog.AddNote(L("This game has no rtx-encore.jsonc yet. Changing a setting creates one with just that setting; " +
                        "RTX Encore adds the rest with its defaults the first time the game starts."));
        if (card.IsRunning)
            cog.AddWarning(L("The game is running. Changes apply the next time it starts, and RTX Encore's in-game menu may overwrite them while it's open."));

        Button? openCfgBtn = null;

        // Settings a user preset saves and applies: every setting below except the per-game graphics API
        var presetSettings = new List<RtxEncorePresetSetting>();
        var gameApiValue = card.GraphicsApi switch
        {
            GraphicsApiType.DirectX11 => "d3d11",
            GraphicsApiType.Vulkan    => "vulkan",
            _                         => "d3d12",
        };
        cog.AddContent(BuildRtxEncorePresetsPanel(cog, gameName, cfgPath, presetSettings,
            afterApply: () =>
            {
                // Smooth Motion on from a preset in a file without an API yet: the game's own API, as the dropdown does
                if (string.Equals(RtxEncoreConfig.Get(cfgPath!, "smoothMotion", "smoothMotionEnabled"), "true", StringComparison.OrdinalIgnoreCase)
                    && RtxEncoreConfig.Get(cfgPath!, "smoothMotion", "smoothMotionApi") == null)
                    RtxEncoreConfig.SetString(cfgPath!, "smoothMotion", "smoothMotionApi", gameApiValue);
            },
            reopen: () =>
            {
                cog.Hide();
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
                timer.Tick += (_, _) => UIFactory.Safe(async () => {
                    timer.Stop();
                    try { await ShowRtxEncoreSettingsAsync(card, svc, installPath, isInstalled, nrDeployed); }
                    catch (Exception ex) { CrashReporter.Log($"[RtxEncoreCog] Reopen after preset failed — {ex.Message}"); }
                });
                timer.Start();
            }));

        // One dropdown bound to one setting in rtx-encore.jsonc. values are the file's values ("true", "4", "xefg").
        CogDialog.CompactCell Choice(string label, string help, string section, string key,
            string[] displays, string[] values, string defaultValue, Action<int>? after = null, bool inPresets = true)
        {
            if (inPresets) presetSettings.Add(new(section, key, defaultValue));
            var current = canEdit ? RtxEncoreConfig.Get(cfgPath!, section, key) : null;
            int idx = Array.FindIndex(values, v => string.Equals(v, current ?? defaultValue, StringComparison.OrdinalIgnoreCase));
            if (idx < 0) idx = Array.FindIndex(values, v => string.Equals(v, defaultValue, StringComparison.OrdinalIgnoreCase));
            return cog.CompactCombo(label, help, displays, idx, i =>
            {
                if (!canEdit) return false;
                var v = values[i];
                bool raw = v is "true" or "false" || int.TryParse(v, out _);
                RtxEncoreConfig.Set(cfgPath!, section, key, raw ? v : "\"" + v + "\"");
                CrashReporter.Log($"[RtxEncoreCog] '{gameName}': {section}.{key} = {v}");
                if (openCfgBtn != null) openCfgBtn.IsEnabled = true;
                cog.SetSuccess(L("Saved. Restart the game if it's running."));
                after?.Invoke(i);
                return true;
            }, isEnabled: canEdit);
        }

        void MarkSaved() { if (openCfgBtn != null) openCfgBtn.IsEnabled = true; }

        // A number box bound to one setting in rtx-encore.jsonc
        CogDialog.CompactCell Number(string label, string help, string section, string key, int min, int max, int defaultValue)
        {
            presetSettings.Add(new(section, key, defaultValue.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            return new(label, help, BuildRtxEncoreNumberBox(cog, cfgPath, gameName, section, key, label, min, max, defaultValue, MarkSaved));
        }

        // ── Frame generation ────────────────────────────────────────────────────
        cog.AddSection(L("Frame generation"));
        var xefgControls = new List<Control>();
        void SetXefgEnabled(bool on) { foreach (var c in xefgControls) c.IsEnabled = canEdit && on; }
        ComboBox? multiplierCombo = null;
        var dynamicControls = new List<Control>();

        var engineCell = Choice(L("Engine"),
            L("Game keeps the game's own frame generation. XeFG replaces the game's DLSS frame generation with Intel XeSS frame generation. " +
            "DLSS-FG replaces a game's own Intel frame generation with DLSS frame generation; it uses Fixed mode (Game decides runs it at 2x, Dynamic isn't available). " +
            "For games that ship no frame generation, turn on Frame generation under Games without DLSS; Game or DLSS-FG then adds DLSS Frame Generation, XeFG adds Intel XeFG. "
            + "Don't combine XeFG with Neural Rendering or Smooth Motion. Restart the game to apply."),
            "renderingEngines", "frameGenerationEngine",
            new[] { L("Game"), "DLSS-FG", "XeFG" }, new[] { "game", "dlss-fg", "xefg" }, "game",
            i => SetXefgEnabled(i == 2));
        var modeCell = Choice(L("Mode"),
            L("Game decides: the game (or NVIDIA Profile Inspector) chooses the multiplier. Fixed: the multiplier next to it. " +
            "Dynamic: frame generation adapts toward a target frame rate (the monitor's refresh rate by default)."),
            "frameGeneration", "mode",
            new[] { L("Game decides"), L("Fixed"), L("Dynamic") }, new[] { "game", "fixed", "dynamic" }, "game",
            i =>
            {
                if (multiplierCombo != null) multiplierCombo.IsEnabled = canEdit && i == 1;
                foreach (var c in dynamicControls) c.IsEnabled = canEdit && i == 2;
            });
        var multiplierCell = Choice(L("Multiplier"),
            L("Used in Fixed mode. 5x and 6x are experimental. On an 8 GB card, 2x or 3x is the safer starting point."),
            "frameGeneration", "multiplier",
            new[] { "2x", "3x", "4x", "5x", "6x" }, new[] { "2", "3", "4", "5", "6" }, "4");
        multiplierCombo = (ComboBox)multiplierCell.Control;
        multiplierCombo.IsEnabled = canEdit && ((ComboBox)modeCell.Control).SelectedIndex == 1;
        var presetCell = Choice(L("DLSS FG preset"),
            L("Game: no override. A and B use normal frame generation; C uses the faster Lite mode (with some image-quality trade-offs) and needs DLSS FG 310.9.16. " +
            "Lite doesn't use Frame protection, Protection tuning or the HUD/UI options. B needs the game's HUD-less inputs. Restart the game to apply."),
            "dlssPresets", "dlssFgPreset",
            new[] { L("Game"), "A", "B", "C" }, new[] { "game", "a", "b", "c" }, "game");
        var flipCell = Choice(L("Flip metering bypass"),
            L("Streamline paces the generated frames itself instead of NVIDIA's flip metering. Try it when 3x or 4x looks choppy while 2x is smooth. Restart the game to apply."),
            "frameGeneration", "flipMeteringBypass", RtxOffOn, RtxOffOnValues, "false");
        var fpsCell = Number(L("Frame limit (FPS)"),
            L("1 to 1000 FPS, or 0 for no RTX Encore limit. Applied through Reflex, or through XeLL with XeFG (needs a restart then). Paused in Dynamic mode. Generated frames may count toward the limit. Press Enter or click away to save."),
            "nativeMenuFeatures", "reflexFrameLimit", 0, 1000, 0);
        var targetCell = Number(L("Dynamic target FPS"),
            L("Used in Dynamic mode: the frame rate frame generation adapts toward. 0 follows the refresh rate of the monitor showing the game. Press Enter or click away to save."),
            "frameGeneration", "dynamicTargetFrameRate", 0, 1000, 0);
        var exp56Cell = Choice(L("Dynamic up to 6x"),
            L("Lets Dynamic mode go up to 5x and 6x (needs plenty of VRAM). Off: Dynamic stays at 4x or less."),
            "frameGeneration", "dynamicExperimental56", RtxOffOn, RtxOffOnValues, "false");
        dynamicControls.AddRange(new[] { targetCell.Control, exp56Cell.Control }.OfType<Control>());
        bool isDynamic = ((ComboBox)modeCell.Control).SelectedIndex == 2;
        foreach (var c in dynamicControls) c.IsEnabled = canEdit && isDynamic;
        cog.AddCompactGrid(engineCell, modeCell, multiplierCell, presetCell, targetCell, exp56Cell, flipCell, fpsCell);

        // ── XeFG ────────────────────────────────────────────────────────────────
        cog.AddSection(L("XeFG engine"));
        var tensorCell = Choice(L("NVIDIA Tensor Cores (experimental)"),
            L("Runs XeFG on NVIDIA Tensor Cores. DirectX 12, RTX 30, 40 and 50 on NVIDIA driver 621.01 or the 621.12 hotfix; only the RTX 4090 has been tested in games. " +
            "If it can't be used, standard XeFG runs instead; if it fails while running, restart the game."),
            "xefg", "xefgTensorCores", RtxOffOn, RtxOffOnValues, "false");
        var pacingCell = Choice(L("Variable pacing above 2x"),
            L("Paces XeFG above 2x using the game's real frame timing. Off can make multipliers above 2x unavailable. Restart the game to apply."),
            "xefg", "xefgMfg4VariablePacing", RtxOffOn, RtxOffOnValues, "true");
        var uiCell = Choice(L("HUD/UI handling"),
            L("Interpolate: the HUD is generated along with the scene. Game layers: uses the game's separate HUD-less and UI images, when the game provides them. Restart the game to apply."),
            "xefg", "xefgUiHandling", new[] { L("Interpolate"), L("Game layers") }, new[] { "interpolate", "game" }, "interpolate");
        var alphaCell = Choice(L("UI alpha"),
            L("How the game's UI layer stores transparency, for Game layers. Leave Unknown unless you know it: Unknown never guesses and doesn't use UI layers. Restart the game to apply."),
            "xefg", "xefgUiAlpha", new[] { L("Unknown"), L("Straight"), L("Premultiplied") }, new[] { "unknown", "straight", "premultiplied" }, "unknown");
        xefgControls.AddRange(new[] { tensorCell.Control, pacingCell.Control, uiCell.Control, alphaCell.Control }.OfType<Control>());
        SetXefgEnabled(((ComboBox)engineCell.Control).SelectedIndex == 2);
        cog.AddCompactGrid(tensorCell, pacingCell, uiCell, alphaCell);
        cog.AddNote(L("These only apply when Engine is XeFG."));

        // ── Games without DLSS (RTX Encore 2.0+: DLSS / XeSS, frame generation on the displayed image) ──
        cog.AddSection(L("Games without DLSS"));
        cog.AddNote(RtxEncoreNoDlssStatusText(svc, installPath, canEdit));
        // Always shown here (the install dialog can be dismissed): DLSS-FG + ReShade as dxgi.dll crashes at startup (RTX Encore #133)
        if (canEdit && IsReShadeDxgi(card) && svc.ReadNoDlssRuntimeStatus(installPath).FrameGenInstalled)
            cog.AddWarning(EncoreDlssFgReShadeWarningText);
        var noDlssEngines = new[] { "dlss", "xess", "nis", "fsr1" };
        presetSettings.Add(new("dlssSuperResolution", "dlssWithoutGameDlss", "false"));
        presetSettings.Add(new("dlssSuperResolution", "dlssWithoutGameDlssEngine", "dlss"));
        int upIdx = 0;
        if (canEdit && string.Equals(RtxEncoreConfig.Get(cfgPath!, "dlssSuperResolution", "dlssWithoutGameDlss"), "true", StringComparison.OrdinalIgnoreCase))
        {
            var eng = RtxEncoreConfig.Get(cfgPath!, "dlssSuperResolution", "dlssWithoutGameDlssEngine") ?? "dlss";
            int e = Array.FindIndex(noDlssEngines, v => v.Equals(eng, StringComparison.OrdinalIgnoreCase));
            upIdx = (e < 0 ? 0 : e) + 1;
        }
        var upscalingCell = cog.CompactCombo(L("Upscaling"),
            L("Games without DLSS: DLAA or upscaling on the displayed image. XeSS needs the Intel files; NIS and FSR 1 need no runtime. Experimental."),
            new[] { L("None"), "DLSS", "XeSS", "NIS", "FSR 1" }, upIdx, i =>
            {
                if (!canEdit) return false;
                // The in-game menu's Engine: None = off, otherwise on with that engine (no separate switch)
                RtxEncoreConfig.SetBool(cfgPath!, "dlssSuperResolution", "dlssWithoutGameDlss", i > 0);
                if (i > 0) RtxEncoreConfig.SetString(cfgPath!, "dlssSuperResolution", "dlssWithoutGameDlssEngine", noDlssEngines[i - 1]);
                CrashReporter.Log($"[RtxEncoreCog] '{gameName}': dlssSuperResolution.dlssWithoutGameDlss = {(i > 0 ? "true, engine " + noDlssEngines[i - 1] : "false")}");
                MarkSaved();
                cog.SetSuccess(L("Saved. Restart the game if it's running."));
                return true;
            }, isEnabled: canEdit);
        cog.AddCompactGrid(
            upscalingCell,
            Choice(L("Output"),
                L("Game resolution (DLAA): native resolution. Screen resolution: run the game windowed at a lower resolution; RTX Encore upscales it to the screen."),
                "dlssSuperResolution", "dlssWithoutGameDlssOutput",
                new[] { L("Game resolution (DLAA)"), L("Screen resolution") }, new[] { "game", "screen" }, "game"),
            Choice(L("Motion estimation"),
                L("How RTX Encore measures motion for the upscaler, Neural Rendering and frame generation. Game motion vectors uses the game's when available, otherwise RTX Encore's own estimation."),
                "dlssSuperResolution", "presentOpticalFlow",
                new[] { L("Game motion vectors"), "RTX Encore", L("Shader (vort)"), L("Optical Flow (Quality)"), L("Optical Flow (Fast)") },
                new[] { "game", "encore", "shader", "quality", "fast" }, "game"),
            Choice(L("Frame generation"),
                L("Adds frame generation to games that ship none. Uses Engine above: Game or DLSS-FG = DLSS Frame Generation, XeFG = Intel XeFG. Needs Smooth Motion off. Experimental. Restart the game to apply."),
                "frameGeneration", "frameGenerationWithoutGameFg", RtxOffOn, RtxOffOnValues, "false"));
        cog.AddNote(L("Only used in games that ship no DLSS; games with DLSS keep theirs. Neural Rendering in a game without DLSS is turned on in RTX Encore's menu (Insert) › Image quality › Neural Rendering."));

        // ── Image quality ───────────────────────────────────────────────────────
        cog.AddSection(L("Generated frame quality"));
        cog.AddCompactGrid(
            Choice(L("High-multiplier quality"),
                L("Keeps generated frames clean from 3x to 6x. Leave on. Restart the game to apply."),
                "imageQuality", "highMultiplierQuality", RtxOffOn, RtxOffOnValues, "true"),
            Choice(L("Frame protection"),
                L("Protects generated frames against tearing on thin geometry (fences, wires, foliage) and ghosting in moving shadows. No effect with the Lite preset (C). Restart the game to apply."),
                "imageQuality", "frameProtection", RtxOffOn, RtxOffOnValues, "true"),
            Choice(L("Fast frame generation"),
                L("Lowers the GPU cost of each generated frame, with the same image. Restart the game to apply."),
                "imageQuality", "fastFrameGeneration", RtxOffOn, RtxOffOnValues, "true"),
            Choice(L("Protection tuning"),
                L("Refined (default) or Classic. No effect with the Lite preset (C). Restart the game to apply."),
                "imageQuality", "protectionTuning", new[] { L("Refined"), L("Classic") }, new[] { "refined", "classic" }, "refined"));

        // ── HUD and UI ──────────────────────────────────────────────────────────
        cog.AddSection(L("HUD and UI (DLSS FG)"));
        cog.AddCompactGrid(
            Choice(L("Auto UI recomposition"),
                L("Turns DLSS FG's UI recomposition on when the game provides HUD-less images, even if the game doesn't ask for it. Off follows the game. " +
                "Turn it off in No Man's Sky (duplicated generated frames)."),
                "hudUi", "autoUiRecomposition", RtxOffOn, RtxOffOnValues, "true"),
            Choice(L("UI assist"),
                L("DirectX 12: captures the HUD-less scene and builds the UI layer itself when the game doesn't provide them."),
                "hudUi", "uiAssist", RtxOffOn, RtxOffOnValues, "true"),
            Choice(L("Force UI recomposition"),
                L("Asks DLSS FG to recompose the HUD separately even when the game doesn't request it."),
                "hudUi", "forceUiRecomposition", RtxOffOn, RtxOffOnValues, "false"));

        // ── Upscaling ───────────────────────────────────────────────────────────
        cog.AddSection(L("Upscaling"));
        var customScaleCell = Number(L("Custom render scale (%)"),
            L("Render scale in percent (50 to 100) when DLSS render scale is Custom. Press Enter or click away to save."),
            "dlssSuperResolution", "dlssCustomScale", 50, 100, 67);
        var renderScaleCell = Choice(L("DLSS render scale"),
            L("Forces the DLSS render resolution. Game: no override. The game must already use DLSS."),
            "dlssSuperResolution", "dlssRenderScale",
            new[] { L("Game"), "DLAA", L("Quality"), L("Balanced"), L("Performance"), L("Ultra Performance"), L("Custom") },
            new[] { "game", "dlaa", "quality", "balanced", "performance", "ultra-performance", "custom" }, "game",
            i => ((Control)customScaleCell.Control).IsEnabled = canEdit && i == 6);
        ((Control)customScaleCell.Control).IsEnabled = canEdit && ((ComboBox)renderScaleCell.Control).SelectedIndex == 6;
        var xessTensorCell = Choice(L("XeSS on Tensor Cores (experimental)"),
            L("Runs XeSS Super Resolution on NVIDIA Tensor Cores (RTX 30, 40 and 50, DirectX 12, driver 621.01 or 621.12; tested on the RTX 4090). " +
            "Only applies when Upscaler is XeSS. If it can't be used, standard XeSS runs instead; if it fails while running, restart the game. Applies live."),
            "xess", "xessTensorCores", RtxOffOn, RtxOffOnValues, "false");
        var upscalerCell = Choice(L("Upscaler"),
            L("Game keeps the game's DLSS Super Resolution. XeSS replaces compatible DLSS Super Resolution with Intel XeSS. " +
            "Applies live in DirectX; Vulkan needs XeSS set before the game starts."),
            "renderingEngines", "reconstructionEngine", new[] { L("Game"), "XeSS" }, new[] { "game", "xess" }, "game",
            i => ((Control)xessTensorCell.Control).IsEnabled = canEdit && i == 1);
        ((Control)xessTensorCell.Control).IsEnabled = canEdit && ((ComboBox)upscalerCell.Control).SelectedIndex == 1;
        cog.AddCompactGrid(
            upscalerCell,
            xessTensorCell,
            renderScaleCell,
            customScaleCell,
            Choice(L("Fast Super Resolution"),
                L("RTX 30 only, DirectX 12, DLSS 310.9.x: faster DLSS Super Resolution for presets L and M. No effect with Ray Reconstruction or DLAA. The image is very close to NVIDIA's but not identical. Restart the game to apply."),
                "dlssSuperResolution", "fastSuperResolution", RtxOffOn, RtxOffOnValues, "false"),
            Choice(L("DLSS SR preset"),
                L("Game: no override. Applies to all quality modes; which presets work depends on the game's DLSS DLL. A to F are legacy. Applies live."),
                "dlssPresets", "dlssSrPreset",
                new[] { L("Game"), L("Default"), "A", "B", "C", "D", "E", "F", "J", "K", "L", "M" },
                new[] { "game", "default", "a", "b", "c", "d", "e", "f", "j", "k", "l", "m" }, "game"),
            Choice(L("DLSS RR preset"),
                L("Ray Reconstruction preset. Game: no override. A to C are legacy; F needs nvngx_dlssd 310.9.1 or newer. Doesn't turn RR on. Applies live."),
                "dlssPresets", "dlssRrPreset",
                new[] { L("Game"), L("Default"), "A", "B", "C", "D", "E", "F" },
                new[] { "game", "default", "a", "b", "c", "d", "e", "f" }, "game"),
            Choice(L("RR Performance"),
                L("RTX 30 only, experimental: faster Ray Reconstruction. Works with DLSS RR preset F in DirectX 12 and Vulkan games. On is RTX Encore's default; turn it off if Ray Reconstruction looks wrong or the game crashes. Restart the game to apply."),
                "dlssPresets", "rrPerformance", RtxOffOn, RtxOffOnValues, "true"),
            Choice(L("SR HDR input"),
                L("Colour input mode for the upscaler. Game: follow the game. On: HDR linear input. Off: SDR input. Doesn't turn on display HDR. Restart the game to apply."),
                "superResolutionInputs", "srHdr", new[] { L("Game"), L("On"), L("Off") }, new[] { "game", "on", "off" }, "game"),
            Choice(L("SR auto exposure"),
                L("Upscaler auto exposure. Game: follow the game. Some DLSS presets (L) force it. XeSS auto exposure costs GPU time and isn't recommended for SDR. Restart the game to apply."),
                "superResolutionInputs", "srAutoExposure", new[] { L("Game"), L("On"), L("Off") }, new[] { "game", "on", "off" }, "game"));

        // ── Smooth Motion ───────────────────────────────────────────────────────
        cog.AddSection(L("Smooth Motion"));
        var apiDisplays = new[] { "DirectX 12", "DirectX 11", "Vulkan" };
        var apiValues   = new[] { "d3d12", "d3d11", "vulkan" };
        var smCell = Choice("Smooth Motion",
            L("NVIDIA's driver frame interpolation, also for games without frame generation. RTX 40 and 50: turns on NVIDIA's own Smooth Motion. RTX 30: DirectX 11, 12 and Vulkan. " +
            "RTX 20 (experimental): DirectX 12, driver 621.01. Needs one of the drivers RTX Encore lists. Restart the game to apply."),
            "smoothMotion", "smoothMotionEnabled", RtxOffOn, RtxOffOnValues, "false",
            i =>
            {
                // Turning it on in a file without an API yet: use the game's own API, not RTX Encore's DirectX 12 default
                if (i == 1 && canEdit && RtxEncoreConfig.Get(cfgPath!, "smoothMotion", "smoothMotionApi") == null)
                    RtxEncoreConfig.SetString(cfgPath!, "smoothMotion", "smoothMotionApi", gameApiValue);
            });
        var smApiCell = Choice(L("Graphics API"),
            L("The game's graphics API, which Smooth Motion needs to know. Restart the game to apply."),
            "smoothMotion", "smoothMotionApi", apiDisplays, apiValues, gameApiValue, inPresets: false);
        cog.AddCompactGrid(smCell, smApiCell);

        // ── Neural Rendering DLL ────────────────────────────────────────────────
        cog.AddSection(L("Neural Rendering"));
        AddRtxEncoreNrSetting(cog, card, svc, installPath, isInstalled, nrDeployed);
        cog.AddCompactGrid(
            Choice("Neural Rendering",
                L("Turns DLSS Neural Rendering on. Needs the NR DLL above. The first launch prepares it in the background. Applies live."),
                "neuralRendering/core", "nrEnabled", RtxOffOn, RtxOffOnValues, "false"),
            Choice(L("NR model"),
                L("B (default): smaller and much faster. A: the larger network of NR 310.8.0. Auto: the DLL's choice (B). Applies live."),
                "dlssPresets", "dlssNrPreset", new[] { "B", "A", L("Auto") }, new[] { "b", "a", "auto" }, "b"),
            Choice(L("NR precision"),
                L("RTX 20 and 30: Exact gives the same output as NVIDIA; Fast is quicker with small image differences. No effect on RTX 40 and 50. Restart the game to apply."),
                "neuralRendering/optimizations", "nrPrecision", new[] { L("Exact"), L("Fast") }, new[] { "exact", "fast" }, "exact"),
            Choice(L("NR fast processing"),
                L("RTX 20 and 30: faster Neural Rendering processing with exactly the same output. Restart the game to apply."),
                "neuralRendering/optimizations", "nrFastProcessing", RtxOffOn, RtxOffOnValues, "true"));

        // ── Compatibility ───────────────────────────────────────────────────────
        cog.AddSection(L("Compatibility"));
        cog.AddCompactGrid(
            Choice(L("GPU series"),
                L("Leave on Auto unless RTX Encore detects your GPU wrongly. Restart the game to apply."),
                "general", "gpuSeries", new[] { L("Auto"), "RTX 40", "RTX 30", "RTX 20" }, new[] { "auto", "rtx40", "rtx30", "rtx20" }, "auto"),
            Choice(L("NVIDIA App FG models"),
                L("Loads the frame generation models the NVIDIA App downloaded. Restart the game to apply."),
                "compatibility", "forceOTA", RtxOffOn, RtxOffOnValues, "false"),
            Choice(L("Disable in-game menu"),
                L("For games that reject RTX Encore's in-game menu (Star Wars Outlaws). Frame generation keeps working; change settings here instead. Restart the game to apply."),
                "compatibility", "disableInGameMenu", RtxOffOn, RtxOffOnValues, "false"),
            Choice(L("FG in menus"),
                L("Keeps frame generation running in menus and loading screens. Leave Off: idling at 1x there avoids device-hang crashes."),
                "compatibility", "disableMenuDetection", RtxOffOn, RtxOffOnValues, "false"),
            Choice(L("Ray-traced HairWorks"),
                L("Prepares the ray-traced HairWorks conversion in games with a verified profile. The game's own hair setting still decides. Restart the game to apply."),
                "nativeMenuFeatures", "hairEnabled", RtxOffOn, RtxOffOnValues, "true"));

        // ── Intel XeSS files ────────────────────────────────────────────────────
        cog.AddSection(L("Intel XeSS files"));
        AddRtxEncoreKeepGameIntelSetting(cog, card, isInstalled);
        if (modDir != null)
        {
            var (intelComplete, inGameFolders, keptNames) = Rtx40MfgService.GetEncoreIntelState(modDir);
            if (keptNames.Count > 0)
                cog.AddWarning((keptNames.Count == 1
                    ? L("The game's own {0} is kept as it is. ", string.Join(", ", keptNames))
                    : L("The game's own {0} are kept as they are. ", string.Join(", ", keptNames))) +
                    L("RTX Encore's XeSS upscaler and XeFG engine need Intel's XeSS SDK 3.0.2 versions, so they may not work in this game."));
            else if (intelComplete)
                cog.AddNote(inGameFolders > 0
                    ? L("Intel XeSS SDK files for the XeSS upscaler and XeFG engine are installed ({0} of them replace the game's own copies, which are restored when you remove RTX Encore).", inGameFolders)
                    : L("Intel XeSS SDK files for the XeSS upscaler and XeFG engine are installed."));
            else
                cog.AddWarning(L("Intel XeSS SDK files for the XeSS upscaler and XeFG engine (libxess.dll, libxess_fg.dll, libxell.dll) aren't all installed. Reinstall RTX Encore to add them."));
        }

        openCfgBtn = cog.MakeOpenFileButton(L("Open rtx-encore.jsonc"), cfgPath);
        cog.AddButtons(openCfgBtn,
            cog.MakeButton(L("Open GitHub page"), CogButtonKind.Secondary,
                async () => { await Windows.System.Launcher.LaunchUriAsync(new Uri(RtxEncoreService.RepoUrl)); }));

        AddHideExtraSection(cog, ExtraIds.RtxEncore);
        await cog.ShowAsync();
    }

    /// <summary>Whole-number box for one rtx-encore.jsonc setting: saves on Enter and when focus leaves.</summary>
    private static TextBox BuildRtxEncoreNumberBox(CogDialog cog, string? cfgPath, string gameName,
        string section, string key, string label, int min, int max, int defaultValue, Action onSaved)
    {
        var fallback = defaultValue.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var current = cfgPath != null ? RtxEncoreConfig.Get(cfgPath, section, key) : null;
        var box = CogDialog.MakeTextBox(current ?? fallback, fallback);
        box.IsEnabled = cfgPath != null;
        string saved = box.Text;
        void Save()
        {
            if (cfgPath == null) return;
            var text = box.Text.Trim();
            if (text == saved) return;
            if (!int.TryParse(text, out var value) || value < min || value > max)
            {
                cog.SetError(L("{0} must be a number from {1} to {2}.", label, min, max));
                box.Text = saved;
                return;
            }
            try
            {
                RtxEncoreConfig.SetInt(cfgPath, section, key, value);
                saved = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
                box.Text = saved;
                CrashReporter.Log($"[RtxEncoreCog] '{gameName}': {section}.{key} = {value}");
                onSaved();
                cog.SetSuccess(L("Saved. Restart the game if it's running."));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                CrashReporter.Log($"[RtxEncoreCog] {section}.{key} save failed — {ex.Message}");
                cog.SetError(L("Couldn't save {0}: {1}", label, ex.Message));
                box.Text = saved;
            }
        }
        box.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) { Save(); e.Handled = true; } };
        box.LostFocus += (_, _) => Save();
        return box;
    }

    /// <summary>The "Deploy NR DLL" setting: copies nvngx_dlssnr.dll 310.9.16 beside RTX Encore, or removes it.</summary>
    private void AddRtxEncoreNrSetting(CogDialog cog, GameCardViewModel card, RtxEncoreService svc,
        string installPath, bool isInstalled, bool nrDeployed)
    {
        var gameName = card.GameName;
        var store    = card.Source ?? "";
        bool nrOn = nrDeployed;
        bool suppress = false;
        ComboBox? nrCombo = null;

        void Revert()
        {
            if (nrCombo == null) return;
            suppress = true;
            nrCombo.SelectedIndex = nrOn ? 1 : 0;
            suppress = false;
        }

        async Task ApplyAsync(bool enable)
        {
            if (enable == nrOn) return;
            _window.ViewModel.SetRtxEncoreNrDllDeployed(gameName, enable, store);
            if (!isInstalled)
            {
                nrOn = enable;
                cog.SetSuccess(enable ? L("Saved. nvngx_dlssnr.dll will be deployed when RTX Encore is installed.") : L("Saved."));
                return;
            }
            if (enable)
            {
                if (nrCombo != null) nrCombo.IsEnabled = false;
                try
                {
                    if (svc.GetNrDllCachedPath() == null)
                        cog.SetStatus(L("Downloading nvngx_dlssnr.dll {0}...", RtxEncoreService.NrRequiredVer));
                    var dlssS = App.Services.GetRequiredService<IDlssStreamlineService>();
                    var cached = await svc.EnsureNrDllCachedAsync(dlssS);
                    if (cached == null)
                    {
                        CrashReporter.Log($"[RtxEncoreCog] NR {RtxEncoreService.NrRequiredVer} not available — not deployed");
                        _window.ViewModel.SetRtxEncoreNrDllDeployed(gameName, false, store);
                        Revert();
                        cog.SetError(L("Couldn't download nvngx_dlssnr.dll {0}. Nothing was deployed.", RtxEncoreService.NrRequiredVer));
                        return;
                    }
                    var installedAs = _window.ViewModel.GetRtxEncoreInstalledAs(gameName, store);
                    if (await Task.Run(() => svc.DeployNrDll(installPath, installedAs)))
                    {
                        // A game with no DLSS of its own may be in the scan skip cache: un-skip it so the NR DLL shows
                        dlssS.RecordDlssFound(gameName);
                        nrOn = true;
                        cog.SetSuccess(L("Deployed nvngx_dlssnr.dll {0} beside RTX Encore.", RtxEncoreService.NrRequiredVer));
                    }
                    else
                    {
                        _window.ViewModel.SetRtxEncoreNrDllDeployed(gameName, false, store);
                        Revert();
                        cog.SetError(L("Couldn't copy nvngx_dlssnr.dll beside RTX Encore."));
                    }
                    RequestExtrasRebuild(card);
                    await RefreshDlssAfterNrDllChangeAsync(card);
                }
                finally
                {
                    if (nrCombo != null) nrCombo.IsEnabled = true;
                }
            }
            else
            {
                svc.RemoveNrDll(installPath, _window.ViewModel.GetRtxEncoreInstalledAs(gameName, store));
                nrOn = false;
                cog.SetSuccess(L("Removed nvngx_dlssnr.dll."));
                RequestExtrasRebuild(card);
                await RefreshDlssAfterNrDllChangeAsync(card);
            }
        }

        nrCombo = cog.AddCombo(L("Deploy NR DLL"),
            L("Copies NVIDIA's Neural Rendering DLL (nvngx_dlssnr.dll {0}) beside RTX Encore (in plugins\\ for the .asi) for its Neural Rendering. " +
            "Then turn Neural Rendering on below or in RTX Encore's in-game menu. If RTX Encore isn't installed yet, the choice is saved and applied when you install it.", RtxEncoreService.NrRequiredVer),
            new[] { L("No"), L("Yes") }, nrOn ? 1 : 0, i =>
            {
                if (suppress) return true;
                _ = ApplySafeAsync(i == 1);
                return true;
            });

        async Task ApplySafeAsync(bool enable)
        {
            try { await ApplyAsync(enable); }
            catch (Exception ex)
            {
                CrashReporter.Log($"[RtxEncoreCog] NR DLL change failed — {ex.Message}");
                cog.SetError(L("Couldn't change the NR DLL: {0}", ex.Message));
            }
        }
    }
    /// <summary>
    /// "Game's Intel files": replace the game's own XeSS / XeLL DLLs with XeSS SDK 3.0.2 (what RTX Encore's XeSS
    /// and XeFG need) or keep them, for games whose launcher checks file hashes and asks for a repair.
    /// Applied at once when RTX Encore is installed; the startup check follows the same choice.
    /// </summary>
    private void AddRtxEncoreKeepGameIntelSetting(CogDialog cog, GameCardViewModel card, bool isInstalled)
    {
        var vm = _window.ViewModel;
        var gameName = card.GameName;
        var store = card.Source ?? "";
        bool keep = vm.GetRtxEncoreKeepGameIntel(gameName, store);
        ComboBox? combo = null;

        var help = L("Replace puts Intel's XeSS SDK 3.0.2 versions of libxess.dll, libxess_fg.dll and libxell.dll over the copies the game ships " +
                   "(the game's files are kept as .encore-original and put back when you remove RTX Encore). RTX Encore's XeSS upscaler and XeFG engine need them. " +
                   "Keep leaves the game's own files alone, for games whose launcher checks its files and asks for a repair; XeSS and XeFG may not work then.");
        if (vm.IsRtxEncoreKeepGameIntelDefault(gameName))
            help += " " + L("This game's launcher is known to check its files, so Keep is the default here.");

        combo = cog.AddCombo(L("Game's Intel files"), help, new[] { L("Replace"), L("Keep") }, keep ? 1 : 0, i =>
        {
            bool want = i == 1;
            if (want == keep) return true;
            if (card.IsRunning)
            {
                cog.SetError(L("Close the game first: its files are in use."));
                return false; // AddCombo puts the previous pick back
            }
            vm.SetRtxEncoreKeepGameIntel(gameName, want, store);
            keep = want;
            _ = ApplyAsync(want);
            return true;
        });

        async Task ApplyAsync(bool want)
        {
            if (!isInstalled)
            {
                cog.SetSuccess(L("Saved. Applied when RTX Encore is installed."));
                return;
            }
            combo!.IsEnabled = false;
            cog.SetStatus(want ? L("Putting the game's own Intel files back...") : L("Installing XeSS SDK files..."));
            try
            {
                bool ok = await vm.ApplyRtxEncoreIntelFilesAsync(card);
                _window.DispatcherQueue?.TryEnqueue(() =>
                {
                    combo.IsEnabled = true;
                    if (ok) cog.SetSuccess(want ? L("The game's own Intel files are in place. RTX Encore's XeSS and XeFG may not work in this game.")
                                                : L("Intel's XeSS SDK 3.0.2 files are installed."));
                    else cog.SetError(L("Couldn't change every Intel file. See the log for details."));
                });
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[RtxEncoreCog] '{gameName}': Intel files change failed — {ex.Message}");
                _window.DispatcherQueue?.TryEnqueue(() => { combo.IsEnabled = true; cog.SetError(L("Couldn't change the Intel files: {0}", ex.Message)); });
            }
        }
    }
}
