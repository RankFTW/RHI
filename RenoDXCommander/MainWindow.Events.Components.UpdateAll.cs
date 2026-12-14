// MainWindow.Events.Components.UpdateAll.cs — the "Update All" row each component's ⚙ has (v2.9.6): whether Update All and
// automatic updates update that component in this game (it was Game Overrides › Update inclusion until 2.9.6.3).
// A component switched off for every game in Settings (Components to check) shows that instead.

using Microsoft.UI.Xaml.Controls;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    internal enum UpdateAllComponent { ReShade, RenoDx, ReLimiter, DisplayCommander, OptiScaler, ReFramework, Dxvk, Luma }

    /// <summary>Adds an "Updates" section with the component's Update All row.</summary>
    private void AddUpdateAllSection(CogDialog cog, GameCardViewModel card, UpdateAllComponent component)
    {
        cog.AddSection(L("Updates"));
        AddUpdateAllRow(cog, card, component);
    }

    /// <summary>Include / Exclude this component from Update All for this game.</summary>
    private ComboBox AddUpdateAllRow(CogDialog cog, GameCardViewModel card, UpdateAllComponent component)
    {
        var vm = ViewModel;
        var s = vm.Settings;
        var gameName = card.GameName;
        var store = card.Source ?? "";
        var (name, isExcluded, toggle, globallyOff) = component switch
        {
            UpdateAllComponent.ReShade => ("ReShade", (Func<bool>)(() => vm.IsUpdateAllExcludedReShade(gameName, store)),
                (Action)(() => vm.ToggleUpdateAllExclusionReShade(gameName, store)), s.GlobalSkipRsUpdates),
            UpdateAllComponent.RenoDx => ("RenoDX", () => vm.IsUpdateAllExcludedRenoDx(gameName, store),
                () => vm.ToggleUpdateAllExclusionRenoDx(gameName, store), s.GlobalSkipRdxUpdates),
            UpdateAllComponent.ReLimiter => ("ReLimiter", () => vm.IsUpdateAllExcludedUl(gameName, store),
                () => vm.ToggleUpdateAllExclusionUl(gameName, store), s.GlobalSkipUlUpdates),
            UpdateAllComponent.DisplayCommander => ("Display Commander", () => vm.IsUpdateAllExcludedDc(gameName, store),
                () => vm.ToggleUpdateAllExclusionDc(gameName, store), s.GlobalSkipDcUpdates),
            UpdateAllComponent.OptiScaler => ("OptiScaler", () => vm.IsUpdateAllExcludedOs(gameName, store),
                () => vm.ToggleUpdateAllExclusionOs(gameName, store), s.GlobalSkipOsUpdates),
            UpdateAllComponent.ReFramework => ("RE Framework", () => vm.IsUpdateAllExcludedRef(gameName, store),
                () => vm.ToggleUpdateAllExclusionRef(gameName, store), s.GlobalSkipRefUpdates),
            UpdateAllComponent.Luma => ("Luma", () => vm.IsUpdateAllExcludedLuma(gameName, store),
                () => vm.ToggleUpdateAllExclusionLuma(gameName, store), s.GlobalSkipLumaUpdates),
            _ => ("DXVK", () => vm.IsUpdateAllExcludedDxvk(gameName, store),
                () => vm.ToggleUpdateAllExclusionDxvk(gameName, store), s.GlobalSkipDxvkUpdates),
        };

        string help = globallyOff
            ? L("Updates for {0} are off for every game in Settings › General › Updates (Components to check).", name)
            : L("Include: Update All and automatic updates update {0} in this game. Exclude: they leave it as it is.", name)
              + (component == UpdateAllComponent.ReShade && card.RequiresVulkanInstall
                  ? L(" Vulkan games share one ReShade, so this applies to every Vulkan game.") : "");
        return cog.AddCombo(L("Update All"), help, new[] { L("Include"), L("Exclude") }, isExcluded() || globallyOff ? 1 : 0,
            i =>
            {
                bool exclude = i == 1;
                if (isExcluded() != exclude) toggle();
                _detailPanelBuilder?.UpdateDetailComponentRows(card);
                _detailPanelBuilder?.QueueOverridesRebuild(gameName); // the component notes show "not in Update All"
                cog.SetSuccess(exclude ? L("Update All leaves {0} alone in this game.", name) : L("Update All updates {0} in this game.", name));
            },
            isEnabled: !globallyOff);
    }
}
