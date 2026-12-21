// DetailPanelBuilder.Extras.HdrBridgeSettings.cs — HDR Bridge ⚙: tone mapping on / off and preset (hdrbridge.cfg, next
// to the add-on), Borderless fullscreen (reshade.ini [HDRBRIDGE]), and the files. Everything else stays in the
// HDR Bridge tab of the ReShade overlay.

using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public partial class DetailPanelBuilder
{
    private async Task ShowHdrBridgeSettingsAsync(GameCardViewModel card)
    {
        var vm          = _window.ViewModel;
        var svc         = App.Services.GetRequiredService<HdrBridgeService>();
        var gameName    = card.GameName;
        var installPath = card.InstallPath ?? "";
        var installedAs = vm.GetHdrBridgeInstalledAs(gameName, card.Source ?? "");
        bool installed  = HdrBridgeService.IsInstalledIn(installPath, installedAs);
        var cfgPath     = installed ? HdrBridgeService.CfgPathOf(installPath, installedAs) : null;
        var iniPath     = installed ? HdrBridgeService.ReShadeIniPath(installPath) : null;

        var cog = new CogDialog("HDR Bridge", _window.Content.XamlRoot);
        cog.AddIntro(L("For SDR monitors: HDR Bridge tells the game an HDR display is connected so the game turns on its HDR output, then tone maps the picture back to SDR before ReShade's effects run. Turn on HDR in the game's display settings and use fullscreen."));

        var apis = new HashSet<GraphicsApiType>(card.DetectedApis ?? new HashSet<GraphicsApiType>()) { card.GraphicsApi };
        apis.Remove(GraphicsApiType.Unknown);
        if (apis.Count > 0 && !apis.Contains(GraphicsApiType.DirectX11) && !apis.Contains(GraphicsApiType.DirectX12))
            cog.AddWarning(L("HDR Bridge covers DirectX 11 and 12 only, so it won't work in this game."));
        cog.AddNote(L("Not meant for HDR monitors: leave it off there. Needs ReShade 6 with full add-on support."));
        if (!installed)
            cog.AddNote(L("Install HDR Bridge to change these settings."));
        else
            cog.AddNote(L("Installed as {0}, {1}.", HdrBridgeService.Addon64, svc.StagedVersion ?? L("version unknown")) + " "
                + (File.Exists(cfgPath)
                    ? L("Settings file: hdrbridge.cfg in {0}.", Path.GetDirectoryName(cfgPath)!)
                    : L("Settings file: hdrbridge.cfg in {0} (the add-on creates it the first time the game starts; changes made here go in first).", Path.GetDirectoryName(cfgPath)!)));
        if (card.IsRunning)
            cog.AddWarning(L("The game is running: restart it for changes made here to apply, or use the HDR Bridge tab of the ReShade overlay."));

        bool canEdit = installed && cfgPath != null;

        // ── Tone mapping ────────────────────────────────────────────────────────
        cog.AddSection(L("Tone mapping"));
        var offOn = new[] { L("Off"), L("On") };
        // Enabled: 1 / 0, on when the line is missing
        bool enabledNow = !string.Equals(canEdit ? HdrBridgeService.GetCfg(cfgPath!, "Enabled") : null, "0", StringComparison.Ordinal);
        cog.AddCombo(L("Tone mapping"),
            L("Off stops the tone mapping to SDR (the game's HDR picture is shown as it is). On is the normal setting."),
            offOn, enabledNow ? 1 : 0, i =>
            {
                if (!canEdit) return false;
                HdrBridgeService.SetCfg(cfgPath!, "Enabled", i == 1 ? "1" : "0");
                CrashReporter.Log($"[HdrBridgeCog] '{gameName}': Enabled = {(i == 1 ? 1 : 0)}");
                cog.SetSuccess(L("Saved."));
                return true;
            }, isEnabled: canEdit);

        // Preset: shown as the add-on names it in its own ReShade tab (not translated)
        var presetValues = HdrBridgeService.Presets.ToList();
        var currentPreset = canEdit ? HdrBridgeService.GetCfg(cfgPath!, "Preset") : null;
        int presetIdx = presetValues.FindIndex(p => string.Equals(p, currentPreset, StringComparison.OrdinalIgnoreCase));
        if (presetIdx < 0 && !string.IsNullOrEmpty(currentPreset)) { presetValues.Add(currentPreset); presetIdx = presetValues.Count - 1; }
        if (presetIdx < 0) presetIdx = 0;
        cog.AddCombo(L("Preset"),
            L("The look of the tone mapping. The same presets as in the HDR Bridge tab of the ReShade overlay."),
            presetValues, presetIdx, i =>
            {
                if (!canEdit) return false;
                HdrBridgeService.SetCfg(cfgPath!, "Preset", presetValues[i]);
                CrashReporter.Log($"[HdrBridgeCog] '{gameName}': Preset = {presetValues[i]}");
                cog.SetSuccess(L("Saved."));
                return true;
            }, isEnabled: canEdit);

        // ── Display ─────────────────────────────────────────────────────────────
        cog.AddSection(L("Display"));
        bool borderless = !string.Equals(iniPath != null ? HdrBridgeService.GetIni(iniPath, "BorderlessFullscreen") : null, "0", StringComparison.Ordinal);
        cog.AddCombo(L("Borderless fullscreen"),
            L("When the game asks for exclusive fullscreen, HDR Bridge runs it in a borderless fullscreen window instead. On by default. Restart the game after changing it."),
            offOn, borderless ? 1 : 0, i =>
            {
                if (iniPath == null) return false;
                HdrBridgeService.SetIni(iniPath, "BorderlessFullscreen", i == 1 ? "1" : "0");
                CrashReporter.Log($"[HdrBridgeCog] '{gameName}': BorderlessFullscreen = {(i == 1 ? 1 : 0)}");
                cog.SetSuccess(L("Saved."));
                return true;
            }, isEnabled: iniPath != null);
        cog.AddNote(L("The other settings are in the HDR Bridge tab of the ReShade overlay. In games that use an HDR10 swap chain the overlay looks washed out: in ReShade's Settings tab set Overlay color space to SDR."));

        // ── Files ───────────────────────────────────────────────────────────────
        cog.AddSection(L("Files"));
        var openCfg = cog.MakeOpenFileButton(L("Open hdrbridge.cfg"), cfgPath != null && File.Exists(cfgPath) ? cfgPath : null);
        cog.AddButtons(openCfg,
            cog.MakeButton(L("Open GitHub page"), CogButtonKind.Secondary, async () => { await Windows.System.Launcher.LaunchUriAsync(new Uri(HdrBridgeService.RepoUrl)); }));

        AddHideExtraSection(cog, ExtraIds.HdrBridge);
        await cog.ShowAsync();
    }
}
