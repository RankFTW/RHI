// DetailPanelBuilder.Extras.HsfEngine.cs: HSF ⚙ › Frame generation engine (DLSS-G / XeMFG), HSF.ini [HSF] FgEngine.
// Shown when the game's HSF build knows XeMFG and Intel's XeSS frame generation files are there (HsfService.FgEngine).
// Both engines run 2x to 6x with no unlocker since HSF 0.12.

using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public partial class DetailPanelBuilder
{
    private void AddHsfFgEngineSection(CogDialog cog, GameCardViewModel card, HsfService svc)
    {
        var installPath = card.InstallPath ?? "";
        if (!HsfService.SupportsXeMfg(installPath, card.Is32Bit) || !HsfService.HasXeFgFiles(installPath)) return;

        cog.AddSection(L("Frame generation engine"));
        cog.AddIntro(L("XeMFG runs Intel's XeSS frame generation inside DLSS-G in place of NVIDIA's own (experimental). "
            + "The change applies the next time the game starts. HSF's own menu has the same choice (FG ENGINE)."));
        bool isXeMfg = HsfService.ReadFgEngine(installPath) == HsfService.EngineXeMfg;
        cog.AddCombo(L("Engine"),
            L("DLSS-G: NVIDIA's frame generation. XeMFG: Intel's XeSS frame generation run inside DLSS-G, 2x to 6x. "
            + "If XeMFG can't start, HSF falls back to DLSS-G and its overlay says "
            + "DLSS-G (XEMFG FAILED); HSF.log says why."),
            new[] { "DLSS-G", "XeMFG" }, isXeMfg ? 1 : 0,
            i =>
            {
                var engine = i == 1 ? HsfService.EngineXeMfg : HsfService.EngineDlssg;
                if (!svc.WriteFgEngine(installPath, engine))
                {
                    cog.SetError(L("Couldn't change HSF.ini. Close the game and try again."));
                    return false;
                }
                cog.SetSuccess(i == 1
                    ? L("XeMFG set. It starts the next time the game starts.")
                    : L("DLSS-G set. It applies the next time the game starts."));
                return true;
            });
        cog.AddNote(L("XeFG can't use scRGB HDR output: in a game that has it, HSF stays on DLSS-G."));
    }
}
