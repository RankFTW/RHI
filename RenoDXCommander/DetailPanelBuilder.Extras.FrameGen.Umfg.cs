// DetailPanelBuilder.Extras.FrameGen.Umfg.cs — Universal MFG Unlocker ⚙ sections: RTX Hair (dxcompiler.dll / dxil.dll
// beside the exe, RTXMFG.RtxHair.ini) and DLSS 5 (nvngx_dlssnr.dll beside the exe). Wording follows the mod's
// docs/compatibility.md ("Path traced hair") and docs/menu.md.

using Microsoft.Extensions.DependencyInjection;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace RenoDXCommander;

public partial class DetailPanelBuilder
{
    /// <summary>Shown in the ⚙ and on the Remove button: the mod can leave a game at the lower resolution it set.</summary>
    private static string UmfgDlaaFirstText => L("Before you remove the mod, pick DLAA in its menu. Some games otherwise stay at the lower resolution it set.");

    /// <summary>Games without DLSS (the mod's "scene feed", 1.8.0+): what it does here and whether NVIDIA's file is there.</summary>
    private static void AddUmfgNoDlssSection(CogDialog cog, bool isInstalled, bool isPlugin, bool hsf,
        string installPath, bool fits)
    {
        cog.AddSection(L("Games without DLSS"));
        if (!fits)
        {
            cog.AddIntro(L("The mod can also add DLSS and frame generation to 64-bit DirectX 11, DirectX 12 and Vulkan games without DLSS Frame Generation. This isn't one of them."));
            return;
        }
        if (hsf)
        {
            cog.AddIntro(L("Not used here: HSF adds the frame generation in this game."));
            return;
        }
        cog.AddIntro(L("This game has no DLSS Frame Generation, so the mod adds DLSS upscaling, DLAA and frame generation itself (RTX cards; other cards get XeMFG). "
            + "Press Backspace in the game, then pick an MFG mode and a DLSS quality. If the menu doesn't open, try winmm.dll or dinput8.dll as the DLL name."));
        if (isPlugin)
        {
            cog.AddNote(L("Through OptiScaler this needs the mod author's own OptiScaler build, with FGInput set to Plugin. "
                + "On an RTX card, also set Streamline/DLSS Enabler to Yes in OptiScaler's ⚙."));
        }
        else if (isInstalled && Rtx40MfgService.HasRtxCard)
        {
            var missing = Rtx40MfgService.MissingStreamlineFiles(installPath);
            if (missing.Count == 0)
                cog.AddNote(L("NVIDIA's {0} (needed on RTX cards): installed.", string.Join(", ", Rtx40MfgService.StreamlineDlssFiles.Prepend(Rtx40MfgService.StreamlineInterposerName))));
            else
                cog.AddWarning(L("NVIDIA's {0} (needed on RTX cards): missing. Reinstall the mod to add it.", string.Join(", ", missing)));
        }
        cog.AddNote(UmfgDlaaFirstText);
    }

    private void AddUmfgRtxHairSection(CogDialog cog, GameCardViewModel card, Rtx40MfgService mfgSvc, bool isInstalled, bool isHsfMods)
    {
        var installPath = card.InstallPath ?? "";
        cog.AddSection(L("RTX Hair"));
        cog.AddIntro(L("In DirectX 12 and Vulkan games with NVIDIA RTX Hair, which needs an RTX 50, the mod lets the game offer RTX Hair on RTX 40 and RTX 30 too (experimental). "
            + "It's on by default. In DirectX 12 games it needs Microsoft's dxcompiler.dll and dxil.dll beside the game: RHI installs them with the mod. Vulkan games need no extra files."));

        if (!isInstalled || string.IsNullOrEmpty(installPath) || isHsfMods)
        {
            if (isHsfMods) cog.AddNote(L("Not used here: HSF's helper loads the mod in its own process."));
            return;
        }

        // Status of the two files
        var family = GpuInfoService.Cached is { } gpus ? GpuInfoService.Primary(gpus)?.Family : null;
        bool dx12 = _window.ViewModel.UmfgRunsDx12(card);
        var owned = Rtx40MfgService.DxcFilesOwnedIn(installPath);
        var present = Rtx40MfgService.DxcFiles.Where(f => File.Exists(Path.Combine(installPath, f))).ToList();
        if (family is GpuFamily.Rtx50 or GpuFamily.Newer)
            cog.AddNote(L("Your {0} card has RTX Hair itself, so RHI doesn't install the extra files.", GpuInfoService.FamilyLabel(family.Value)));
        else if (!dx12)
            cog.AddNote(card.RequiresVulkanInstall || card.IsVulkanOnly
                ? L("This game runs Vulkan: no extra files needed.")
                : L("RHI doesn't see DirectX 12 in this game, so the extra files aren't installed."));
        else if (present.Count == Rtx40MfgService.DxcFiles.Length)
            cog.AddNote(owned.Count == present.Count
                ? L("dxcompiler.dll and dxil.dll: installed by RHI{0}.", mfgSvc.DxcStagedVersion is { } v ? $" ({v})" : "")
                : owned.Count == 0 ? L("dxcompiler.dll and dxil.dll: the game's own copies are there (left as they are).")
                : L("dxcompiler.dll and dxil.dll: there (one is the game's own, left as it is)."));
        else if (family is GpuFamily.Rtx20 or GpuFamily.NotRtx)
            cog.AddNote(L("RTX Hair is for RTX 40 and RTX 30 cards, so RHI doesn't install the extra files on this PC."));
        else
            cog.AddWarning(L("Missing beside the game: {0}. "
                + "Reinstall the mod to add them (RHI downloads them from Microsoft's DirectX Shader Compiler release).", string.Join(", ", Rtx40MfgService.DxcFiles.Except(present, StringComparer.OrdinalIgnoreCase))));

        bool on = Rtx40MfgService.IsRtxHairOn(installPath);
        cog.AddCombo(L("RTX Hair"),
            L("Off writes Universal=0 under [RtxHair] in the mod's {0}. Restart the game after changing it.", Rtx40MfgService.RtxHairIniName),
            new[] { L("On"), L("Off") }, on ? 0 : 1,
            idx =>
            {
                bool ok = Rtx40MfgService.SetRtxHairOn(installPath, idx == 0);
                if (ok) cog.SetSuccess(idx == 0 ? L("RTX Hair on (the mod's default).") : L("RTX Hair off for this game."));
                else cog.SetError(L("Couldn't write {0}. Check that the game folder is writable.", Rtx40MfgService.RtxHairIniName));
                return ok;
            });
    }

    private void AddUmfgDlss5Section(CogDialog cog, GameCardViewModel card, Rtx40MfgService mfgSvc, bool isInstalled, bool isHsfMods)
    {
        var installPath = card.InstallPath ?? "";
        cog.AddSection("DLSS 5");
        cog.AddIntro(L("The mod's DLSS 5 tab appears when NVIDIA's nvngx_dlssnr.dll (a version that supports your card) is beside the game's exe, "
            + "in games running DLSS Super Resolution, DLAA or Ray Reconstruction. RHI can install just that DLL here, or a full method from the Neural Rendering section."));
        if (string.IsNullOrEmpty(installPath)) return;

        var dest = Path.Combine(installPath, Rtx40MfgService.NrDllName);
        bool present = File.Exists(dest);
        bool gamesOwn = present && !File.Exists(dest + ".original");
        bool owned = Rtx40MfgService.OwnsNrDll(installPath);
        var others = present
            ? Models.RhiInstallManifest.GetSharedFileOwners(installPath, Rtx40MfgService.NrDllName)
                .Where(o => !o.Equals(Rtx40MfgService.NrOwnerName, StringComparison.OrdinalIgnoreCase)).ToList()
            : new System.Collections.Generic.List<string>();
        string? ver = null;
        if (present)
        {
            try
            {
                var vi = System.Diagnostics.FileVersionInfo.GetVersionInfo(DlssNrCostScalerService.ResolveRealNrDllPath(dest));
                ver = $"{vi.FileMajorPart}.{vi.FileMinorPart}.{vi.FileBuildPart}";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { CrashReporter.Log($"[UmfgCog] Couldn't read the NR DLL version — {ex.Message}"); }
        }
        string verText = ver != null ? $" ({ver})" : "";
        cog.AddNote(!present ? L("nvngx_dlssnr.dll: not beside the game's exe.")
            : gamesOwn ? L("nvngx_dlssnr.dll{0}: the game's own (left as it is).", verText)
            : others.Count > 0 ? L("nvngx_dlssnr.dll{0}: installed by RHI ({1}).", verText, string.Join(", ", others))
            : L("nvngx_dlssnr.dll{0}: installed by RHI for the mod.", verText));

        if (!isInstalled || isHsfMods || gamesOwn) return;
        var family = GpuInfoService.Cached is { } gpus ? GpuInfoService.Primary(gpus)?.Family : null;
        if (family is GpuFamily.NotRtx)
        {
            cog.AddNote(L("DLSS 5 needs an NVIDIA RTX card, so RHI doesn't offer the DLL on this PC."));
            return;
        }
        var version = Rtx40MfgService.NrVersionFor(family);

        bool on = owned;
        bool suppress = false;
        Microsoft.UI.Xaml.Controls.ComboBox? combo = null;
        void Revert()
        {
            if (combo == null) return;
            suppress = true;
            combo.SelectedIndex = on ? 1 : 0;
            suppress = false;
        }

        async Task ApplyAsync(bool enable)
        {
            if (enable == on) return;
            if (!enable)
            {
                await Task.Run(() => mfgSvc.RemoveNrDll(installPath));
                on = false;
                cog.SetSuccess(others.Count > 0
                    ? L("The mod no longer uses its own copy; nvngx_dlssnr.dll stays for the other components that use it.")
                    : L("Removed nvngx_dlssnr.dll."));
                RequestExtrasRebuild(card);
                await RefreshDlssAfterNrDllChangeAsync(card); // #174: NR column / NR section
                return;
            }
            if (combo != null) combo.IsEnabled = false;
            try
            {
                var dlssS = App.Services.GetRequiredService<IDlssStreamlineService>();
                var cached = ResolveCachedNrDllPath(version);
                if (cached == null)
                {
                    cog.SetStatus(L("Downloading nvngx_dlssnr.dll {0}...", version));
                    cached = await dlssS.EnsureSpecificDlssnrCachedAsync(version);
                }
                if (cached == null)
                {
                    Revert();
                    cog.SetError(L("Couldn't download nvngx_dlssnr.dll {0}. Nothing was installed.", version));
                    return;
                }
                var result = await Task.Run(() => mfgSvc.DeployNrDll(installPath, cached));
                switch (result)
                {
                    case Rtx40MfgService.NrDeployResult.Failed:
                        Revert();
                        cog.SetError(L("Couldn't copy nvngx_dlssnr.dll beside the game's exe. Check that the game folder is writable."));
                        return;
                    case Rtx40MfgService.NrDeployResult.GamesOwn:
                        Revert();
                        cog.SetError(L("The game has its own nvngx_dlssnr.dll, so RHI left it as it is."));
                        return;
                    case Rtx40MfgService.NrDeployResult.SharedWithOther:
                        cog.SetSuccess(L("RHI's nvngx_dlssnr.dll from the Neural Rendering section is already here; the mod uses that one. It stays while either needs it."));
                        break;
                    default:
                        cog.SetSuccess(L("Installed nvngx_dlssnr.dll {0} beside the game's exe. Restart the game to see the mod's DLSS 5 tab.", version));
                        break;
                }
                // A game with no DLSS of its own may be in the scan skip cache: un-skip it so the NR DLL shows
                dlssS.RecordDlssFound(card.GameName);
                on = true;
                RequestExtrasRebuild(card);
                await RefreshDlssAfterNrDllChangeAsync(card); // #174: NR column / NR section
            }
            finally
            {
                if (combo != null) combo.IsEnabled = true;
            }
        }

        combo = cog.AddCombo(L("Install NR DLL"),
            L("Copies only NVIDIA's Neural Rendering DLL (nvngx_dlssnr.dll {0}, picked for your "
            + "{1}) beside the game's exe for the mod's DLSS 5 tab: no ReShade, add-on or host. "
            + "No removes it again (kept while a Neural Rendering method still uses it). Removing the mod removes it too.",
              version, family is { } f ? GpuInfoService.FamilyLabel(f) : L("card")),
            new[] { L("No"), L("Yes") }, on ? 1 : 0, i =>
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
                CrashReporter.Log($"[UmfgCog] NR DLL change failed — {ex.Message}");
                Revert();
                cog.SetError(L("Couldn't change the NR DLL: {0}", ex.Message));
            }
        }
    }
}
