// MainWindow.Events.Components.Rdx.ModMatching.cs — RenoDX ⚙ › Mod matching (v2.9.6, from Game Overrides, removed in
// 2.9.6.3): the wiki mod name the game is looked up by and whether it's looked up on the RenoDX / Luma wikis at all.
// The logic is in DetailPanelBuilder.Overrides.GameShared.cs.

using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.ViewModels;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    private void AddRdxModMatchingSection(CogDialog cog, GameCardViewModel card)
    {
        var dp = _detailPanelBuilder;
        if (dp == null) return;
        var gameName = card.GameName;

        cog.AddSection(L("Mod matching"));
        var wikiBox = CogDialog.MakeTextBox(dp.GetWikiName(gameName), L("Exact wiki name (blank = the game name)"));
        void SaveWiki()
        {
            var text = wikiBox.Text?.Trim() ?? "";
            if (text == dp.GetWikiName(gameName)) return;
            dp.SetWikiName(gameName, text);
            dp.QueueOverridesRebuild(gameName);
            cog.SetSuccess(text.Length > 0
                ? L("Saved: RHI looks this game up as \"{0}\". Refresh to find its mod.", text)
                : L("Saved: RHI looks this game up by its own name. Refresh to find its mod."));
        }
        wikiBox.KeyDown += (s, e) => { if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; SaveWiki(); } };
        wikiBox.LostFocus += (s, e) => SaveWiki();
        cog.AddRow(L("Wiki mod name"), wikiBox,
            L("The name this game is listed under on the RenoDX / Luma wiki, when it differs from the game's name. Leave blank to use the game's name. "
            + "Saved when you press Enter or leave the box."));

        cog.AddCombo(L("Wiki lookup"),
            L("Use wiki: look this game up on the RenoDX and Luma wikis to find its mod. Ignore wiki: skip wiki lookups for this game."),
            new[] { L("Use wiki"), L("Ignore wiki") }, // shown text of WikiIncludedItem / WikiExcludedItem; picks go by index
            dp.GetWikiLookupDisplay(gameName) == DetailPanelBuilder.WikiExcludedItem ? 1 : 0,
            i =>
            {
                dp.SetWikiLookup(gameName, i == 1 ? DetailPanelBuilder.WikiExcludedItem : DetailPanelBuilder.WikiIncludedItem);
                dp.QueueOverridesRebuild(gameName);
                cog.SetSuccess(i == 1 ? L("RHI skips wiki lookups for this game.") : L("RHI looks this game up on the wikis."));
            });
    }
}
