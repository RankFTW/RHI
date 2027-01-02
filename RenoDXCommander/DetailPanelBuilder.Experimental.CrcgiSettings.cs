// DetailPanelBuilder.Experimental.CrcgiSettings.cs -- CRCGI's ⚙: the build (Auto / Compute / Pixel, MainViewModel.Crcgi),
// the effect's main settings and quality switches in the game's ReShade preset (compact grid, help in tooltips), and a
// reset to CRCGI's own defaults. The other settings (ADV / EXPERT) and the compute add-on's own options stay in ReShade's
// overlay (tuned per game while watching it). Writes go through CrcgiService.Settings.cs; values follow ReShade's own
// format (floats as 1.000000).

using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public partial class DetailPanelBuilder
{
    /// <summary>One ⚙ setting: a uniform (key in the effect's section) or a compile-time switch (IsDefine).</summary>
    internal sealed record CrcgiSetting(string Label, string Help, string Key, bool IsDefine, string[] Displays, string[] Values, string Default);

    private static string F(double v) => v.ToString("0.000000", CultureInfo.InvariantCulture);
    private static readonly string[] CrcgiOffOn = { N("Off"), N("On") }; // English; translated where shown (Cell)
    private static readonly string[] CrcgiZeroOne = { "0", "1" };

    /// <summary>Both v5 builds declare the same controls. Older games keep their existing defaults and limits.</summary>
    internal static CrcgiSetting[] CrcgiSettingsFor(string? effect)
    {
        bool v5 = CrcgiService.IsV5Effect(effect);
        List<CrcgiSetting> settings =
        [
            v5 ? new(N("GI Intensity"), N("How strong the bounced light is. Set to 0 to turn off indirect light."),
                "Intensity", false, [N("0 (off)"), "0.5", "0.75", N("1 (default)"), "1.2", "1.5", "2", "3", "4", "8"],
                [F(0), F(0.5), F(0.75), F(1), F(1.2), F(1.5), F(2), F(3), F(4), F(8)], F(1))
            : new(N("GI Intensity"), N("How strong the bounced light is. 1.2 is CRCGI's default; above 2 is very strong."),
                "Intensity", false, ["0.5", "0.75", "1", N("1.2 (default)"), "1.5", "2", "3"],
                [F(0.5), F(0.75), F(1), F(1.2), F(1.5), F(2), F(3)], F(1.2)),
            new(N("Occlusion Amount"), N("Soft contact shadows in crevices, corners and under overhangs. Above 1 is darker still; below 0 lights them instead of darkening them."),
                "OcclusionAmount", false, ["-1", N("-0.5 (lighter)"), N("0 (off)"), "0.5", N("1 (default)"), "1.5", "2"],
                [F(-1), F(-0.5), F(0), F(0.5), F(1), F(1.5), F(2)], F(1)),
            new(N("Multibounce"), N("Light keeps bouncing from surface to surface over a few frames, filling rooms more evenly."),
                "Multibounce", false, CrcgiOffOn, CrcgiZeroOne, "1"),
            new(N("Multibounce strength"), N("How much light each extra bounce passes on."),
                "MultibounceAmount", false, ["0", "0.5", N("1 (default)"), "1.5", "2"],
                [F(0), F(0.5), F(1), F(1.5), F(2)], F(1)),
            new(N("Sky Light"), N("Adds ambient light from the sky to open areas (its strength and colour are in the Sky settings in the overlay)."),
                "ProcessSkyColor", false, CrcgiOffOn, CrcgiZeroOne, "1"),
            new(N("Dark Area Boost"), N("Lifts the bounced light in dark scenes."),
                "DarkAreaBoost", false, [N("0 (default)"), "0.5", "1", "2", "4"],
                [F(0), F(0.5), F(1), F(2), F(4)], F(0)),
            new(N("Frames Accumulated"), N("How many frames the light is averaged over: more is smoother and less noisy, fewer reacts faster with less trailing."),
                "TemporalFrames", false, ["1", "4", "8", v5 ? "12" : N("12 (default)"), v5 ? N("16 (default)") : "16", "32", "64"],
                [F(1), F(4), F(8), F(12), F(16), F(32), F(64)], F(v5 ? 16 : 12)),
            new(N("Effect resolution"), N("The resolution the light is worked out at (the biggest performance lever). Higher costs much more GPU time."),
                "CRCGI_RESOLUTION_DIVISOR", true, [N("Full"), N("Half"), N("Quarter (default)")],
                ["1", "2", "4"], "4"),
            new(N("Cascades"), v5 ? N("More cascades split the lighting range into finer steps and use more GPU time and memory.")
                : N("How far the light reaches: each extra cascade adds a longer range, more rays and more memory."),
                "CRCGI_CASCADES", true, v5 ? ["4", "5", N("6 (default)"), "7", "8"] : ["4", N("5 (default)"), "6"],
                v5 ? ["4", "5", "6", "7", "8"] : ["4", "5", "6"], v5 ? "6" : "5"),
        ];
        if (v5)
            settings.Add(new(N("Probe density"), N("Higher density samples more points at the same effect resolution and uses more GPU memory."),
                "CRCGI_PROBE_DENSITY", true, [N("100% (default)"), "125%", "150%", "200%"],
                ["100", "125", "150", "200"], "100"));
        return settings.ToArray();
    }

    private static int CrcgiIndex(string[] values, string? current, string def)
    {
        var v = current ?? def;
        for (int i = 0; i < values.Length; i++)
        {
            if (string.Equals(values[i], v, StringComparison.OrdinalIgnoreCase)) return i;
            if (double.TryParse(values[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var a)
                && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var b) && Math.Abs(a - b) < 1e-4)
                return i;
        }
        return -1;
    }

    internal async Task ShowCrcgiSettingsAsync(GameCardViewModel card)
    {
        var installPath = card.InstallPath ?? "";
        var svc = App.Services.GetRequiredService<CrcgiService>();
        var (isInstalled, isOurs, section, presetText, build, choice, version) = await Task.Run(() =>
        {
            bool installed = CrcgiService.IsInstalledIn(installPath);
            bool ours = installed && CrcgiService.IsRhiInstalled(installPath);
            var effect = installed ? CrcgiService.EffectSection(installPath) : null;
            return (installed, ours, effect, effect != null ? CrcgiService.ReadPreset(installPath) : null,
                ours ? CrcgiService.InstalledBuild(installPath) : null,
                ours ? CrcgiService.InstalledChoice(installPath) : CrcgiService.ChoiceAuto,
                ours ? CrcgiService.InstalledVersion(installPath) ?? "?" : "?");
        });
        var settings = CrcgiSettingsFor(section ?? CrcgiService.V5PixelEffect);
        bool canEdit = section != null;
        bool reopen = false;

        var cog = new CogDialog("CRCGI", _window.Content.XamlRoot);
        cog.AddIntro(L("CRCGI adds global illumination: light bouncing off lit surfaces onto nearby ones, sky light, and soft contact and overhang shadows. "
            + "It's a ReShade effect built on radiance cascades that works from the picture and the depth buffer. It costs GPU time."));
        cog.AddWarning(L("Single player only: the compute build's add-on hooks the game's rendering. Never use it online."));
        if (card.IsRunning)
            cog.AddWarning(L("The game is running: ReShade reads these at the next start (or reload the preset in ReShade). Saving in ReShade's overlay overwrites them."));

        cog.AddSection(L("This game"));
        cog.AddNote(!isInstalled ? L("Not installed. Install CRCGI to change its settings here.")
            : !isOurs ? L("Installed by hand (not by RHI). Install replaces it with the latest release and RHI keeps it updated.")
            : build == CrcgiService.BuildCompute
              ? L("Installed: v{0}, compute build ({1} with the {2}-bit Compute Offload add-on). "
                + "RHI turned the effect on in the game's ReShade preset and turned on ReShade's Generic Depth add-on, which it reads depth through.",
                  version, section ?? "", card.Is32Bit ? "32" : "64")
            : build == CrcgiService.BuildPixel
              ? L("Installed: v{0}, pixel shader build ({1}). "
                + "RHI turned the effect on in the game's ReShade preset and turned on ReShade's Generic Depth add-on, which it reads depth through.",
                  version, section ?? "")
            : L("Installed: v{0}, an older CRCGI. RHI updates it to the latest release at the next check.", version));

        // ── Build ─────────────────────────────────────────────────────────────
        if (isOurs)
        {
            var vm = _window.ViewModel;
            string[] choices = { CrcgiService.ChoiceAuto, CrcgiService.BuildCompute, CrcgiService.BuildPixel };
            var note = vm.ResolveCrcgiBuild(card, choice).Note;
            var autoName = vm.ResolveCrcgiBuild(card, CrcgiService.ChoiceAuto).Build == CrcgiService.BuildCompute ? L("Compute") : L("Pixel shader");
            cog.AddSection(L("Build"));
            cog.AddCompactGrid(cog.CompactCombo(L("Build"),
                L("Compute: CRCGI's Compute Offload add-on runs the effect as compute shaders (faster; DirectX 11, 12, Vulkan and OpenGL 4.3 or newer). "
                + "Pixel shader: a plain ReShade effect that works everywhere but is slower. With add-on support it also gets CRCGI's small add-on for keeping the effect off the game's interface. "
                + "Auto picks compute for DirectX 11, 12, Vulkan and DXVK games."),
                new[] { L("Auto ({0})", autoName), L("Compute"), L("Pixel shader") }, Math.Max(0, Array.IndexOf(choices, choice)), i =>
                {
                    if (card.IsRunning) { cog.SetError(L("Close the game first: its files are in use.")); return false; }
                    var picked = choices[i];
                    _ = SwitchCrcgiBuildAsync(picked);
                    return true;
                }));
            if (note != null) cog.AddNote(note); // the choice resolves to the pixel shader build, and why

            async Task SwitchCrcgiBuildAsync(string picked)
            {
                try
                {
                    cog.SetStatus(L("Changing the build..."));
                    var err = await vm.SetCrcgiBuildAsync(card, picked);
                    if (err != null) { cog.SetError(err); return; }
                    reopen = true; // show the new state
                    cog.Hide();
                    RequestExperimentalRebuild(card);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                              or System.Runtime.InteropServices.COMException)
                {
                    CrashReporter.Log($"[ShowCrcgiSettings] Build switch to {picked} failed — {ex.Message}");
                    cog.SetError(L("Couldn't change CRCGI's build: {0}", ex.Message));
                }
            }
        }

        // ── Main settings + quality ───────────────────────────────────────────
        CogDialog.CompactCell Cell(CrcgiSetting s)
        {
            var current = !canEdit ? null
                : s.IsDefine ? CrcgiPreset.GetDefine(presetText, section!, s.Key)
                : CrcgiPreset.GetValue(presetText, section!, s.Key);
            var displays = s.Displays.Select(d => L(d)).ToArray();
            var values = s.Values;
            int idx = CrcgiIndex(values, current, s.Default);
            if (idx < 0 && current != null)
            {
                // A value set in the overlay that isn't in the list: show it as it is
                displays = displays.Append(current).ToArray();
                values = values.Append(current).ToArray();
                idx = values.Length - 1;
            }
            if (idx < 0) idx = Math.Max(0, Array.IndexOf(values, s.Default));
            return cog.CompactCombo(L(s.Label), L(s.Help), displays, idx, i =>
            {
                if (!canEdit) return false;
                var value = values[i];
                bool ok = svc.EditPreset(installPath,
                    t => s.IsDefine ? CrcgiPreset.SetDefine(t, section!, s.Key, value) : CrcgiPreset.SetValue(t, section!, s.Key, value),
                    $"{s.Key}={value}");
                if (ok) cog.SetSuccess(card.IsRunning ? L("Saved. Reload the preset in ReShade (or restart the game) to see it.") : L("Saved."));
                else cog.SetError(L("Couldn't write the game's ReShade preset. Close the game and try again."));
                return ok;
            }, isEnabled: canEdit);
        }

        cog.AddSection(L("Light"));
        cog.AddCompactGrid(settings.Where(s => !s.IsDefine && s.Key is not "TemporalFrames").Select(Cell).ToArray());
        cog.AddSection(L("Quality and speed"));
        cog.AddNote(L("Changing these makes ReShade recompile the effect (a short pause)."));
        cog.AddCompactGrid(settings.Where(s => s.IsDefine || s.Key is "TemporalFrames").Select(Cell).ToArray());

        // ── Files / reset ─────────────────────────────────────────────────────
        cog.AddSection(L("More"));
        cog.AddNote(L("The other settings are in ReShade's overlay under CRCGI (set CRCGI_ADVANCED_SETTINGS=1 or CRCGI_EXPERT_MODE=1 in ReShade's preprocessor definitions to see them all); "
            + "CRCGI's add-on has its own options under ReShade › Add-ons, such as quality presets and keeping the effect off the game's interface. "
            + "Reset puts every value RHI can change back to CRCGI's defaults; values you set in the overlay that RHI doesn't show are kept."));
        var resetBtn = cog.MakeButton(L("Reset to CRCGI's defaults"), CogButtonKind.Secondary, () =>
        {
            if (!canEdit) return;
            bool ok = svc.EditPreset(installPath, t => CrcgiPreset.Reset(t, section!,
                settings.Where(s => !s.IsDefine).Select(s => s.Key), settings.Where(s => s.IsDefine).Select(s => s.Key)),
                "Reset to defaults");
            if (ok) { reopen = true; cog.Hide(); }
            else cog.SetError(L("Couldn't write the game's ReShade preset. Close the game and try again."));
        });
        resetBtn.IsEnabled = canEdit;
        cog.AddButtons(resetBtn,
            cog.MakeOpenFileButton(L("Open ReShade preset"), canEdit ? CrcgiService.PresetFile(installPath) : null),
            cog.MakeButton(L("Open README"), CogButtonKind.Secondary,
                async () => { await Windows.System.Launcher.LaunchUriAsync(new Uri(CrcgiService.ReadmeUrl)); }));

        await cog.ShowAsync();
        if (reopen) await ShowCrcgiSettingsAsync(card);
    }
}
