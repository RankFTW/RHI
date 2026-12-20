// MainWindow.Tune.Update.cs -- the Tuned button: offers to bring the game up to date when it no longer matches its preset
// (edited preset, newer DLSS files with "Newest", something changed by hand), or to remove the tuning. What changes is
// worked out by Services/TuneUpdate.cs; the steps run through the normal tune / untune code in MainWindow.Tune.cs.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    /// <summary>What updating a tuned game would do: undo <see cref="Split"/>.Undo, then run <see cref="Plan"/>.</summary>
    private sealed record TuneUpdatePlan(TunePreset Preset, TuneSplit Split, TunePlan Plan)
    {
        public List<string> Removes => TunePlanner.DescribeUndo(Split.Undo);
        public bool Any => Removes.Count > 0 || Plan.Running.Any();
    }

    /// <summary>Compares a tuned game with its preset as it is now (nothing changes). Null = the preset was deleted.</summary>
    private async Task<TuneUpdatePlan?> PlanTuneUpdateAsync(GameCardViewModel card, TunedGameState st)
    {
        if (ViewModel.TunePresetStore.Get(st.PresetId) is not { } preset) return null;
        CrashReporter.Log($"[MainWindow.PlanTuneUpdateAsync] '{card.GameName}' with '{preset.Name}'");
        SetTuneBusy(card, true);
        try
        {
            var facts = await ViewModel.BuildTuneFactsAsync(card, preset);
            if (facts.Blocker == null) await AddExtraFactsAsync(card, preset, facts);
            var split = TuneUpdate.Split(st, preset, facts);
            var update = new TuneUpdatePlan(preset, split, TunePlanner.Build(preset, TuneUpdate.AfterUndo(facts, split.Undo)));
            foreach (var r in update.Removes) CrashReporter.Log($"[MainWindow.PlanTuneUpdateAsync]   undo: {r}");
            foreach (var s in update.Plan.Running) CrashReporter.Log($"[MainWindow.PlanTuneUpdateAsync]   {s.Kind} {s.Id}: {s.Detail}");
            return update;
        }
        finally { SetTuneBusy(card, false); }
    }

    /// <summary>Undoes what the preset no longer asks for, then applies the rest. Null = RHI is closing.</summary>
    private async Task<(TuneOutcome Outcome, TunePlan Plan)?> RunTuneUpdateAsync(GameCardViewModel card, TuneUpdatePlan update, XamlRoot? xamlRoot, bool ask)
    {
        var done = new List<string>();
        var failed = new List<string>();
        var plan = update.Plan;
        if (update.Removes.Count > 0 || update.Split.Undo.SettingsBefore.Count > 0)
        {
            var undone = await RunUntuneAsync(card, update.Split.Undo, update.Split.Keep);
            done.AddRange(undone.Done);
            failed.AddRange(undone.Failed);
            if (IsShuttingDown) return null;
            plan = await PlanTuneAsync(card, update.Preset); // from the game as it really is now
            if (plan.Blocker != null)
            {
                failed.Add(plan.Blocker);
                return (new TuneOutcome(done, failed), plan);
            }
        }
        if (await RunTunePlanAsync(card, update.Preset, plan, xamlRoot, ask, update.Split.Keep) is not { } ran) return null;
        done.AddRange(ran.Done);
        failed.AddRange(ran.Failed);
        return (new TuneOutcome(done, failed), plan);
    }

    /// <summary>A click on the Tuned button.</summary>
    private async Task TunedClickAsync(GameCardViewModel card, TunedGameState st, XamlRoot? xamlRoot)
    {
        if (WaitsForSafeMode()) return;
        if (card.IsRunning)
        {
            await ShowTuneMessageAsync(L("Can't change the tuning of {0}", card.GameName), L("The game is running. Close it first."), xamlRoot);
            return;
        }
        var update = await PlanTuneUpdateAsync(card, st);
        if (update is not { Any: true, Plan.Blocker: null })
        {
            await UntuneAsync(card, st, xamlRoot);
            return;
        }

        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(new TextBlock
        {
            Text = L("{0} was tuned with {1} on {2:d MMM yyyy} and no longer matches the preset.", card.GameName, update.Preset.Name, st.TunedUtc.ToLocalTime()),
            TextWrapping = TextWrapping.Wrap,
        });
        body.Children.Add(Heading(L("Update")));
        body.Children.Add(BulletList(update.Removes.Concat(update.Plan.Running.Select(TuneStepLine)).ToList()));
        body.Children.Add(Heading(L("Remove tuning")));
        body.Children.Add(BulletList(TunePlanner.DescribeUndo(st), dim: true));
        var dialog = new ContentDialog
        {
            Title = L("Update the tuning of {0}?", card.GameName),
            Content = new ScrollViewer { Content = body, MaxHeight = 460, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            PrimaryButtonText = L("Update"),
            SecondaryButtonText = L("Remove tuning"),
            CloseButtonText = L("Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = xamlRoot,
        };
        switch (await DialogService.ShowSafeAsync(dialog))
        {
            case ContentDialogResult.Primary:
                if (await RunTuneUpdateAsync(card, update, xamlRoot, ask: true) is not { } ran) return;
                await ShowTuneSummaryAsync(card, ran.Outcome.Done, ran.Outcome.Failed, new List<string>(), tuning: true, xamlRoot);
                RefreshAfterTune(card); // after the dialog (freeze guard skips sections while one is open)
                break;
            case ContentDialogResult.Secondary:
                await UntuneConfirmedAsync(card, st, xamlRoot);
                break;
        }
    }

    /// <summary>One step of a plan as a line ("Install RenoDX", "Streamline: 2.8.0 → 2.9.0").</summary>
    private static string TuneStepLine(TuneStep s) => s.Kind == TuneStepKind.Install
        ? L("Install {0}", s.Label) : string.IsNullOrEmpty(s.Detail) ? s.Label : $"{s.Label}: {s.Detail}";
}
