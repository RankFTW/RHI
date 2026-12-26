// MainWindow.Events.Components.ReShadeOverrides.cs — the ReShade ⚙'s Setup and Shaders and addons sections (and Updates).
// ReShade's per-game settings (Graphics API, ReShade Channel, Shaders, Addons, ReShade DLL name, Select
// ReShade Preset), kept in both places so people find them either way. Both call the shared methods in
// DetailPanelBuilder.Overrides.RsShared.cs (Graphics API: DetailPanelBuilder.Overrides.ApiShared.cs).

using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    /// <summary>
    /// Adds the Setup and Shaders and addons sections. Picks that open a dialog (pickers, the Vulkan confirmation) can't open over the
    /// cog when it is itself a dialog (Classic layout), so they go through <paramref name="closeThenRun"/>: the cog closes,
    /// the action runs, and the cog opens again. In Tabs / Spotlight the cog isn't a dialog and they run in place.
    /// Returns the ReShade DLL name dropdown (null when not shown) so "Load ReShade as ASI" can grey it out.
    /// </summary>
    private ComboBox? AddRsPerGameSections(CogDialog cog, GameCardViewModel card, Action<Func<Task>> closeThenRun,
        Action<ComboBox?> addLoadingRows)
    {
        var dp = _detailPanelBuilder;
        if (dp == null) return null;
        var gameName = card.GameName;

        // ── Setup: which ReShade, for which API, under which name ──
        cog.AddSection(L("Setup"));

        ComboBox? addonCombo = null;
        ComboBox? vramEvictCombo = null;

        AddSharedOverrideCombo(cog, N("Graphics API"),
            N("The graphics API RHI treats this game as using. Auto uses the detected one. Switching between DirectX and Vulkan "
            + "removes the ReShade install of the other kind (install ReShade again afterwards). Reset in the game's ⚙ goes back to Auto."),
            () => (DetailPanelBuilder.ApiItems, dp.GetApiDisplay(card)),
            _ => false,
            async sel =>
            {
                var (removed, error) = await dp.PickApiOverrideAsync(card, gameName, sel);
                if (error != null) { cog.SetError(error); return false; }
                cog.SetSuccess(removed
                    ? L("Graphics API set to {0}. ReShade was removed because the game moved between DirectX and Vulkan: install it again.", sel)
                    : L("Graphics API set to {0}.", sel));
                return true;
            },
            reopens: null, closeThenRun: closeThenRun);

        AddSharedOverrideCombo(cog, N("ReShade channel"),
            N("The ReShade build for this game. Vulkan games share one ReShade, so a change applies to every Vulkan game."),
            () => { var (items, sel) = dp.GetRsChannelChoices(card); return (items, sel); },
            sel => DetailPanelBuilder.RsChannelPickNeedsDialog(card, sel),
            async sel =>
            {
                bool ok = await dp.ApplyRsChannelAsync(card, gameName, sel);
                if (addonCombo != null) addonCombo.IsEnabled = !card.UseNormalReShade;
                if (vramEvictCombo != null) vramEvictCombo.IsEnabled = !card.UseNormalReShade;
                if (card.UseNormalReShade)
                    VramEvictClient.SyncSingleFolder(card.InstallPath, enable: false, card.Is32Bit, card.RequiresVulkanInstall);
                else if (ViewModel.ResolveVramEvictAddon(gameName, card.Source ?? ""))
                    VramEvictClient.SyncSingleFolder(card.InstallPath, enable: true, card.Is32Bit, card.RequiresVulkanInstall);
                return ok;
            },
            reopens: item => item == "Custom", closeThenRun: closeThenRun);

        // Vulkan games load ReShade as a layer, not a DLL in the game folder, so there's no name to change
        ComboBox? dllCombo = null;
        if (!card.RequiresVulkanInstall)
        {
            dllCombo = AddSharedOverrideCombo(cog, N("ReShade DLL name"),
                N("Renames ReShade's DLL in this game's folder. -------- uses the default name. Names used by Display Commander or OptiScaler aren't listed. Greyed out while Load ReShade as ASI is on."),
                () => { var (items, sel) = dp.GetRsDllNameChoices(card); return (items, sel); },
                _ => false,
                sel =>
                {
                    var error = dp.ApplyRsDllName(card, gameName, sel);
                    if (error == null)
                    {
                        _detailPanelBuilder?.UpdateDetailComponentRows(card);
                        dp.QueueOverridesRebuild(gameName);
                    }
                    else cog.SetError(error);
                    return Task.FromResult(error == null);
                },
                reopens: null, closeThenRun: closeThenRun,
                enabled: () => !ViewModel.GetRsAsiMode(gameName, card.Source ?? ""),
                formatItem: v => ViewModel.IsManifestReShadeDll(gameName, v) ? L("{0} (Manifest)", v) : L(v));
        }
        addLoadingRows(dllCombo); // Load ReShade as ASI, right under the DLL name it replaces

        // ── Shaders and addons: what ReShade loads ──
        cog.AddSection(L("Shaders and addons"));
        var shaderCombo = AddSharedOverrideCombo(cog, N("Shaders"),
            N("Global uses the shaders chosen in Settings, Custom your own shader folders, Select picks packs for this game, Global + Select adds packs to the global ones for this game, Off installs none."),
            () => (DetailPanelBuilder.ShaderModeItems, dp.GetShaderModeDisplay(card)),
            ReShadeModes.OpensPicker,
            async sel =>
            {
                bool ok = await dp.ApplyShaderModeAsync(card, gameName, sel);
                if (ok) dp.QueueOverridesRebuild(gameName);
                return ok;
            },
            reopens: ReShadeModes.OpensPicker, closeThenRun: closeThenRun);

        addonCombo = AddSharedOverrideCombo(cog, N("Addons"),
            N("Global uses the addons chosen in Settings, Select picks addons for this game, Global + Select adds addons to the global ones for this game, Off installs none. Needs the addon build of ReShade (any channel except No Addons)."),
            () => (DetailPanelBuilder.AddonModeItems, dp.GetAddonModeDisplay(card)),
            ReShadeModes.OpensPicker,
            async sel =>
            {
                bool ok = await dp.ApplyAddonModeAsync(card, gameName, sel);
                if (ok) dp.QueueOverridesRebuild(gameName);
                return ok;
            },
            reopens: ReShadeModes.OpensPicker, closeThenRun: closeThenRun,
            enabled: () => !card.UseNormalReShade);

        var vramEvictItems = new[] { "Global", "On", "Off" };
        vramEvictCombo = AddSharedOverrideCombo(cog, N("Quick Switch"),
            N("Lets you suspend and quick-switch this game. Global follows Settings → Overlay, Quick Switch & Achievements; On opts this game in; Off opts it out. Needs the addon build of ReShade (any channel except No Addons)."),
            () =>
            {
                var ov = ViewModel.GetVramEvictAddonOverride(gameName, card.Source ?? "");
                var cur = ov == null ? "Global" : ov.Value ? "On" : "Off";
                return (vramEvictItems, cur);
            },
            _ => false,
            sel =>
            {
                bool? val = sel switch { "On" => true, "Off" => false, _ => null };
                ViewModel.SetVramEvictAddonOverride(gameName, val, card.Source ?? "");
                bool effective = !card.UseNormalReShade && ViewModel.ResolveVramEvictAddon(gameName, card.Source ?? "");
                if (card.RsStatus is GameStatus.Installed or GameStatus.UpdateAvailable)
                    VramEvictClient.SyncSingleFolder(card.InstallPath, effective, card.Is32Bit, card.RequiresVulkanInstall);
                cog.SetSuccess(effective
                    ? L("Quick Switch enabled for {0}. Restart the game if it's currently running.", gameName)
                    : L("Quick Switch disabled for {0}.", gameName));
                return Task.FromResult(true);
            },
            reopens: null, closeThenRun: closeThenRun,
            enabled: () => !card.UseNormalReShade);

        var presetBtn = cog.MakeButton(L("Select ReShade Preset"), CogButtonKind.Secondary, async () =>
        {
            if (!cog.IsEmbedded) { closeThenRun(() => dp.PickReShadePresetAsync(card, gameName)); return; }
            if (await dp.PickReShadePresetAsync(card, gameName))
            {
                (shaderCombo.Tag as Action)?.Invoke(); // re-reads the saved mode (items are shown translated)
                cog.SetSuccess(L("Presets and their shaders installed."));
            }
        }, L("Pick .ini preset files to copy to this game's folder. Place presets in the reshade-presets folder."));
        cog.AddButtons(presetBtn);

        return dllCombo;
    }

    /// <summary>
    /// The ReShade ⚙'s Updates section: whether Update All updates ReShade in this game (the same choice as the ReShade
    /// Update All choice every component ⚙ has; Vulkan games share it), and whether RHI keeps its reshade.ini updated.
    /// </summary>
    private void AddRsUpdatesSection(CogDialog cog, GameCardViewModel card)
    {
        var gameName = card.GameName;
        var store = card.Source ?? "";
        AddUpdateAllSection(cog, card, UpdateAllComponent.ReShade);

        cog.AddCombo(L("Keep ReShade.ini updated"),
            L("No stops RHI from changing this game's reshade.ini when ReShade is installed or updated, or when you use the Settings buttons that write to all games."),
            new[] { L("Yes"), L("No") },
            ViewModel.GetKeepRsIniUpdated(gameName, store) ? 0 : 1,
            i =>
            {
                ViewModel.SetKeepRsIniUpdated(gameName, i == 0, store);
                cog.SetSuccess(i == 0
                    ? L("RHI will keep this game's reshade.ini updated.")
                    : L("RHI will leave this game's reshade.ini alone."));
            });
    }

    /// <summary>
    /// A cog dropdown whose change runs <paramref name="apply"/> (may open dialogs, may be cancelled). Afterwards the
    /// dropdown re-reads the saved value, so a cancelled pick goes back by itself. Picking an item <paramref name="reopens"/> accepts
    /// while it's already the saved value runs it again (reopens its picker).
    /// <paramref name="label"/> and <paramref name="help"/> are English (pass N("...")): translated here, logged in English.
    /// </summary>
    private static ComboBox AddSharedOverrideCombo(CogDialog cog, string label, string help,
        Func<(IList<string> Items, string Selected)> read,
        Func<string, bool> needsDialog,
        Func<string, Task<bool>> apply,
        Func<string, bool>? reopens,
        Action<Func<Task>> closeThenRun,
        Func<bool>? enabled = null,
        Func<string, string>? formatItem = null)
    {
        var combo = MakeSharedOverrideCombo(cog, label, read, needsDialog, apply, reopens, closeThenRun, enabled, formatItem);
        cog.AddRow(L(label), combo, L(help));
        return combo;
    }

    /// <summary>The dropdown of <see cref="AddSharedOverrideCombo"/>, not added anywhere (for compact grids).</summary>
    private static ComboBox MakeSharedOverrideCombo(CogDialog cog, string label,
        Func<(IList<string> Items, string Selected)> read,
        Func<string, bool> needsDialog,
        Func<string, Task<bool>> apply,
        Func<string, bool>? reopens,
        Action<Func<Task>> closeThenRun,
        Func<bool>? enabled = null,
        Func<string, string>? formatItem = null)
    {
        // The items are values (saved / compared in English); the dropdown shows them translated and picks go by index
        var (items, selected) = read();
        var fmt = formatItem ?? (v => L(v));
        List<string> Shown(IList<string> values) => values.Select(fmt).ToList();
        var combo = CogDialog.MakeCombo(Shown(items), items.IndexOf(selected), enabled?.Invoke() ?? true);
        bool quiet = false, busy = false;
        string? PickedValue() => combo.SelectedIndex >= 0 && combo.SelectedIndex < items.Count ? items[combo.SelectedIndex] : null;

        void Reload()
        {
            var (newItems, newSel) = read();
            quiet = true;
            items = newItems;
            combo.ItemsSource = Shown(newItems);
            combo.SelectedIndex = newItems.IndexOf(newSel);
            quiet = false;
            combo.IsEnabled = enabled?.Invoke() ?? true;
        }

        async Task PickAsync(string picked)
        {
            busy = true;
            if (!cog.IsEmbedded && needsDialog(picked))
            {
                closeThenRun(() => apply(picked)); // the cog closes; it opens again once this has run
                return;
            }
            combo.IsEnabled = false;
            try
            {
                cog.ClearStatus();
                if (await apply(picked))
                    cog.SetSuccess(L("{0}: {1}.", L(label), fmt(read().Selected)));
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[MainWindow.RsCogButton_Click] '{label}' change failed — {ex}");
                cog.SetError(L("Couldn't change {0}: {1}", L(label), ex.Message));
            }
            finally
            {
                Reload();
                busy = false;
            }
        }

        combo.SelectionChanged += (_, _) => UIFactory.Safe(async () => {
            if (quiet || busy || PickedValue() is not { } picked) return;
            await PickAsync(picked);
        });
        combo.DropDownClosed += (_, _) => UIFactory.Safe(async () => {
            if (quiet || busy || reopens == null) return;
            if (PickedValue() is { } item && reopens(item) && read().Selected == item)
                await PickAsync(item);
        });

        // Lets another control refresh the list after it changed the saved value (without applying it again)
        combo.Tag = (Action)Reload;
        return combo;
    }
}
