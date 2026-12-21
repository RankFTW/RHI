// MainWindow.Tune.cs -- the Tune button next to a game's name (Classic+ here; Tabs / Spotlight in DetailLayoutHost.Header)
// and what it does: pick a preset (menu when several are shown), show the plan (what changes, what's skipped and why),
// run it (installs through the normal install flows, then DLSS / Streamline swaps, then NVIDIA settings) and record
// exactly what Tune changed. Clicking a tuned game's button updates it to its preset or puts back only that
// (MainWindow.Tune.Update.cs). Built in C# (XAML constraint).

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    private Button? _classicTuneBtn;
    private readonly HashSet<string> _tuneBusyGames = new(StringComparer.OrdinalIgnoreCase);

    internal static readonly TabsTheme.Look TuneLook = TabsTheme.BlueButton;
    internal static readonly TabsTheme.Look TunedLook = TabsTheme.PurpleButton; // same as the HDR / display mode toggles when on

    /// <summary>What the button shows for a game: visible, text, tooltip, tuned.</summary>
    internal (bool Visible, string Text, string Tooltip, bool Tuned, bool Busy) TuneButtonState(GameCardViewModel? card)
    {
        if (card == null || !ViewModel.TunePresetsOn) return (false, "", "", false, false);
        var key = MainViewModel.DisplayModeKey(card);
        bool busy = _tuneBusyGames.Contains(key);
        var st = ViewModel.TunedStateFor(card);
        if (st != null)
            return (true, busy ? L("Working...") : L("Tuned"), busy ? L("Working on this game...") :
                L("Tuned with {0}. Click to update it to the preset or remove the tuning.", st.PresetName), true, busy);
        var visible = ViewModel.TunePresetStore.Visible;
        if (visible.Count == 0) return (false, "", "", false, false);
        string tip = visible.Count == 1
            ? L("Tune this game with {0}: installs and applies everything in the preset in one go. You see the plan first.", visible[0].Name)
            : L("Tune this game with one of your presets: installs and applies everything in it in one go. You see the plan first.");
        return (true, busy ? L("Working...") : L("Tune"), busy ? L("Working on this game...") : tip, false, busy);
    }

    /// <summary>Puts the Tune button after the Classic+ header's game settings cog, once.</summary>
    internal void EnsureClassicTuneButton()
    {
        if (_classicTuneBtn != null) return;
        if (DetailGameName.Parent is not Grid row) return; // EnsureClassicGameSettingsButton made it
        var btn = new Button { Content = L("Tune"), Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        TabsTheme.Apply(btn, TuneLook, height: 28, fontSize: 12);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(btn, L("Tune"));
        btn.Click += async (s, e) =>
        {
            try { if (btn.Tag is GameCardViewModel c) await TuneButtonClickAsync(btn, c); }
            catch (Exception ex) { CrashReporter.Log($"[MainWindow.Tune] Classic button — {ex.GetType().Name}: {ex.Message}"); }
        };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(btn, row.ColumnDefinitions.Count - 1);
        row.Children.Add(btn);
        _classicTuneBtn = btn;
    }

    private bool? _classicTuneLookTuned;

    internal void RefreshClassicTuneButton(GameCardViewModel? card)
    {
        HookTuneEvents();
        EnsureClassicTuneButton();
        if (_classicTuneBtn == null) return;
        var (visible, text, tip, tuned, busy) = TuneButtonState(card);
        _classicTuneBtn.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (!visible) return;
        _classicTuneBtn.Tag = card;
        _classicTuneBtn.Content = text;
        _classicTuneBtn.IsEnabled = !busy;
        if (_classicTuneLookTuned != tuned)
        {
            _classicTuneLookTuned = tuned;
            TabsTheme.Apply(_classicTuneBtn, tuned ? TunedLook : TuneLook, height: 28, fontSize: 12);
        }
        ToolTipService.SetToolTip(_classicTuneBtn, tip);
    }

    /// <summary>Redraws every Tune button for the shown game (Classic+ and the Tabs / Spotlight header).</summary>
    internal void RefreshTuneButtons()
    {
        var card = _detailPanelBuilder.CurrentDetailCard;
        RefreshClassicTuneButton(card);
        _detailPanelBuilder.Layout.RefreshHeaderTune(card);
    }

    private bool _tuneEventsHooked;

    private void HookTuneEvents()
    {
        if (_tuneEventsHooked) return;
        _tuneEventsHooked = true;
        ViewModel.TunePresetsChanged += () => DispatcherQueue.TryEnqueue(RefreshTuneButtons);
    }

    // ── Click ───────────────────────────────────────────────────────────────────

    internal async Task TuneButtonClickAsync(FrameworkElement anchor, GameCardViewModel card)
    {
        HookTuneEvents();
        var key = MainViewModel.DisplayModeKey(card);
        if (_tuneBusyGames.Contains(key)) return;
        var xamlRoot = anchor.XamlRoot ?? Content.XamlRoot;

        var st = ViewModel.TunedStateFor(card);
        if (st != null)
        {
            await TunedClickAsync(card, st, xamlRoot);
            return;
        }

        var presets = ViewModel.TunePresetStore.Visible;
        if (presets.Count == 0) return;
        if (presets.Count == 1)
        {
            await TuneAsync(card, presets[0], xamlRoot);
            return;
        }

        // Several presets: a menu under the button
        var menu = new MenuFlyout();
        foreach (var p in presets)
        {
            var preset = p;
            var item = new MenuFlyoutItem { Text = preset.Name };
            item.Click += async (s, e) =>
            {
                try { await TuneAsync(card, preset, xamlRoot); }
                catch (Exception ex) { CrashReporter.Log($"[MainWindow.Tune] Menu — {ex.GetType().Name}: {ex.Message}"); }
            };
            menu.Items.Add(item);
        }
        menu.Items.Add(new MenuFlyoutSeparator());
        var manage = new MenuFlyoutItem { Text = L("Edit presets...") };
        manage.Click += (s, e) => OpenTunePresetSettings();
        menu.Items.Add(manage);
        menu.ShowAt(anchor);
    }

    /// <summary>Opens Settings at the Tune presets section.</summary>
    internal void OpenTunePresetSettings()
    {
        try
        {
            SettingsButton_Click(this, new RoutedEventArgs());
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => _settingsHandler.JumpToTunePresets());
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            CrashReporter.Log($"[MainWindow.OpenTunePresetSettings] {ex.Message}");
        }
    }

    private void SetTuneBusy(GameCardViewModel card, bool busy)
    {
        var key = MainViewModel.DisplayModeKey(card);
        if (busy) _tuneBusyGames.Add(key); else _tuneBusyGames.Remove(key);
        RefreshTuneButtons();
    }

    // ── Tune ────────────────────────────────────────────────────────────────────

    /// <summary>What a tune or untune did, and what it couldn't do.</summary>
    private sealed record TuneOutcome(List<string> Done, List<string> Failed);

    /// <summary>What a preset would do in the game (nothing changes).</summary>
    private async Task<TunePlan> PlanTuneAsync(GameCardViewModel card, TunePreset preset)
    {
        CrashReporter.Log($"[MainWindow.TuneAsync] '{card.GameName}' with '{preset.Name}'");
        SetTuneBusy(card, true);
        TunePlan plan;
        try
        {
            var facts = await ViewModel.BuildTuneFactsAsync(card, preset);
            if (facts.Blocker == null) await AddExtraFactsAsync(card, preset, facts);
            plan = TunePlanner.Build(preset, facts);
        }
        finally { SetTuneBusy(card, false); }

        foreach (var s in plan.Steps)
            CrashReporter.Log($"[MainWindow.TuneAsync]   {s.Kind} {s.Id}: {(s.Runs ? "run " + s.Detail : "skip — " + s.Skip)}");
        return plan;
    }

    private async Task TuneAsync(GameCardViewModel card, TunePreset preset, XamlRoot? xamlRoot)
    {
        if (WaitsForSafeMode()) return;
        var plan = await PlanTuneAsync(card, preset);
        if (plan.Blocker != null)
        {
            await ShowTuneMessageAsync(L("Can't tune {0}", card.GameName), plan.Blocker, xamlRoot);
            return;
        }
        if (!plan.Running.Any())
        {
            await ShowTuneMessageAsync(L("{0} is already tuned", card.GameName),
                L("Nothing in {0} needs doing for this game:", preset.Name) + "\n\n" + string.Join("\n", plan.Skipped.Select(s => $"{s.Label}: {s.Skip}")), xamlRoot);
            return;
        }
        if (!await ConfirmTunePlanAsync(card, preset, plan, xamlRoot)) return;

        if (await RunTunePlanAsync(card, preset, plan, xamlRoot, ask: true) is not { } outcome) return;
        // Summary first: the DLSS / Driver Settings sections don't draw while a dialog is open (freeze guard)
        await ShowTuneSummaryAsync(card, outcome.Done, outcome.Failed, plan.Skipped.Select(s => $"{s.Label}: {s.Skip}").ToList(), tuning: true, xamlRoot);
        RefreshAfterTune(card);
    }

    /// <summary>
    /// Runs a plan and records what it changed, so untuning puts back only that. <paramref name="ask"/> = components
    /// show their install warnings (the button); false = they were settled beforehand (control pipe).
    /// <paramref name="previous"/> = an update: the part of the old record that stays. Null = RHI is closing.
    /// </summary>
    private async Task<TuneOutcome?> RunTunePlanAsync(GameCardViewModel card, TunePreset preset, TunePlan plan, XamlRoot? xamlRoot, bool ask,
        TunedGameState? previous = null)
    {
        var state = new TunedGameState { PresetId = preset.Id, PresetName = preset.Name, TunedUtc = DateTime.UtcNow, Applied = preset.Clone() };
        var done = new List<string>();
        var failed = new List<string>();
        SetTuneBusy(card, true);
        try
        {
            using (ViewModel.BeginActivity(L("Tuning {0}...", card.GameName)))
            {
                // Components, in the plan's order (ReShade first)
                foreach (var step in plan.Running.Where(s => s.Kind == TuneStepKind.Install))
                {
                    if (IsShuttingDown) return null;
                    ShowStatusBarMessage(L("Tuning {0}: installing {1}...", card.GameName, step.Label), TimeSpan.FromMinutes(5));
                    if (step.Id == TuneComponentIds.NeuralRendering)
                    {
                        await TuneNeuralRenderingAsync(card, preset, step, state, done, failed);
                        continue;
                    }
                    if (TuneComponentIds.IsExtra(step.Id))
                    {
                        await TuneExtraAsync(card, step, state, done, failed, xamlRoot);
                        continue;
                    }
                    if (IsComponentInstalled(card, step.Id)) continue; // came with an earlier step (Luma's ReShade)
                    try
                    {
                        if (step.Id == BackupComponents.OptiScaler && !TuneOsDllName(card, step.Target, state, failed)) continue;
                        if (!await InstallForTuneAsync(card, step.Id, ask))
                        {
                            failed.Add(L("{0}: cancelled", step.Label));
                            continue;
                        }
                        // Some installs (ReLimiter, Display Commander) set the card's status through a queued UI update
                        await FlushDispatcherAsync();
                        if (IsComponentInstalled(card, step.Id))
                        {
                            state.Installed.Add(step.Id);
                            done.Add(L("Installed {0}", step.Label));
                        }
                        else failed.Add(L("{0}: didn't install (the game's page shows why)", step.Label));
                    }
                    catch (Exception ex)
                    {
                        CrashReporter.Log($"[MainWindow.TuneAsync] {step.Label} — {ex.GetType().Name}: {ex.Message}");
                        failed.Add($"{step.Label}: {ex.Message}");
                    }
                }

                // DLSS / Streamline files
                foreach (var step in plan.Running.Where(s => s.Kind == TuneStepKind.Dll))
                {
                    if (IsShuttingDown) return null;
                    ShowStatusBarMessage(L("Tuning {0}: {1} {2}...", card.GameName, step.Label, L(TuneDll.Label(step.Target))), TimeSpan.FromMinutes(5));
                    var (rec, err) = await ViewModel.ApplyTuneDllAsync(card, step.Id, step.Target);
                    if (rec == null && err == null) continue; // an earlier step (Neural Rendering) already put that version in
                    if (rec != null)
                    {
                        state.Dlls[step.Id] = rec;
                        done.Add($"{step.Label} {step.Detail}");
                    }
                    else failed.Add($"{step.Label}: {err}");
                }

                // NVIDIA settings
                var nv = plan.Running.Where(s => s.Kind == TuneStepKind.Nvidia).ToList();
                if (nv.Count > 0)
                {
                    ShowStatusBarMessage(L("Tuning {0}: NVIDIA settings...", card.GameName), TimeSpan.FromMinutes(2));
                    var (before, errors) = await ViewModel.ApplyTuneNvidiaAsync(card, nv.Select(s => (s.Id, s.Target)).ToList());
                    foreach (var (k, v) in before) state.NvidiaBefore[k] = v;
                    foreach (var s in nv.Where(s => before.ContainsKey(s.Id))) done.Add($"{s.Label}: {s.Detail}");
                    failed.AddRange(errors);
                }
            }
        }
        finally
        {
            var record = TuneUpdate.Merge(previous, state);
            bool changed = !TuneUpdate.IsEmpty(record);
            if (changed) ViewModel.SaveTunedState(card, record);
            else if (previous != null) ViewModel.ClearTunedState(card);
            SetTuneBusy(card, false);
            CrashReporter.Log($"[MainWindow.TuneAsync] '{card.GameName}' done: {done.Count} changed, {failed.Count} failed, tuned={changed}"
                + (state.Installed.Count > 0 ? $"; installed {string.Join(", ", state.Installed)}" : ""));
            foreach (var f in failed) CrashReporter.Log($"[MainWindow.TuneAsync]   failed: {f}");
        }

        ShowStatusBarMessage(failed.Count == 0 ? L("Tuned {0}.", card.GameName)
            : failed.Count == 1 ? L("Tuned {0} with {1} problem.", card.GameName, failed.Count) : L("Tuned {0} with {1} problems.", card.GameName, failed.Count), TimeSpan.FromSeconds(8));
        return new TuneOutcome(done, failed);
    }

    /// <summary>Lets updates the installs queued on the UI thread run before the card is checked.</summary>
    private Task FlushDispatcherAsync()
    {
        var tcs = new TaskCompletionSource();
        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => tcs.TrySetResult()))
            tcs.TrySetResult();
        return tcs.Task;
    }

    /// <summary>Installs one component the way its button does (incl. its warnings unless <paramref name="ask"/> is off). False = the user cancelled.</summary>
    private async Task<bool> InstallForTuneAsync(GameCardViewModel card, string id, bool ask)
    {
        if (!ask)
        {
            await InstallComponentForControlAsync(card, id);
            return true;
        }
        var anchor = (FrameworkElement?)_classicTuneBtn ?? (FrameworkElement)Content;
        switch (id)
        {
            case BackupComponents.ReLimiter:
                if (!await _installEventHandler.ConfirmUlV4WarningsAsync(card, anchor)) return false;
                if (!await _installEventHandler.ConfirmLimiterWithFrameWarpAsync(card, anchor, "ReLimiter")) return false;
                break;
            case BackupComponents.DisplayCommander:
                if (!await _installEventHandler.ConfirmLimiterWithFrameWarpAsync(card, anchor, "Display Commander")) return false;
                break;
            case BackupComponents.OptiScaler:
                // The button's flow (install warning, first-time setup notice, DXVK / ReShade handling)
                await _installEventHandler.InstallOptiScalerAsync(card, anchor);
                return true;
        }
        await InstallForRestoreAsync(card, id);
        return true;
    }

    private void RefreshAfterTune(GameCardViewModel card)
    {
        ViewModel.SaveLibraryPublic();
        if (ReferenceEquals(_detailPanelBuilder.CurrentDetailCard, card))
        {
            PopulateDetailPanel(card);
            BuildOverridesPanel(card);
        }
        RefreshTuneButtons();
    }

    /// <summary>Extras the preset installs: installed now, why not, and the DLL name / variant / version to use.</summary>
    private async Task AddExtraFactsAsync(GameCardViewModel card, TunePreset preset, TuneGameFacts facts)
    {
        if (preset.Extras == null || preset.Extras.Count == 0) return;
        var ids = preset.Extras.Keys.Where(id => TuneComponentIds.ExtraOrder.Contains(id, StringComparer.OrdinalIgnoreCase)).ToList();
        var installed = await Task.Run(() => ids.Where(id => _detailPanelBuilder.TuneExtraInstalled(card, id)).ToList());
        foreach (var id in installed) facts.ExtrasInstalled.Add(id);
        foreach (var id in ids)
        {
            try
            {
                // "Needs ReShade" / "needs OptiScaler" doesn't count when the preset installs it first (checked again just before the install)
                if (_detailPanelBuilder.TuneExtraBlocked(card, id) is { } why
                    && !(preset.ReShade && !card.IsRsInstalled && why.Contains("ReShade", StringComparison.OrdinalIgnoreCase))
                    && !(id == TuneExtraIds.UnityBridge && preset.OptiScaler && !card.IsOsInstalled && why.Contains("OptiScaler", StringComparison.OrdinalIgnoreCase)))
                    facts.ExtrasBlocked[id] = why;
                facts.ExtrasOption[id] = _detailPanelBuilder.TuneExtraResolveOption(card, id, preset.Extras[id] ?? "");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                CrashReporter.Log($"[MainWindow.AddExtraFactsAsync] {id} — {ex.Message}");
                facts.ExtrasBlocked[id] = ex.Message;
            }
        }
    }

    /// <summary>Installs one Extra through its row's install code (its prompts included, pickers left out).</summary>
    private async Task TuneExtraAsync(GameCardViewModel card, TuneStep step, TunedGameState state, List<string> done, List<string> failed, XamlRoot? xamlRoot)
    {
        var id = TuneComponentIds.ExtraOf(step.Id);
        try
        {
            // An extra installed earlier in this run can rule this one out (e.g. two frame generation unlocks)
            if (_detailPanelBuilder.TuneExtraBlocked(card, id) is { } why)
            {
                failed.Add($"{step.Label}: {L(why)}");
                return;
            }
            var settingBefore = _detailPanelBuilder.GetTuneExtraSetting(card, id);
            var err = await _detailPanelBuilder.InstallExtraForTuneAsync(card, id, step.Target, xamlRoot);
            await FlushDispatcherAsync();
            bool now = await Task.Run(() => _detailPanelBuilder.TuneExtraInstalled(card, id));
            if (now)
            {
                state.Installed.Add(step.Id);
                if (id is "DXVK" or "dgVoodoo2") state.SettingsBefore[TuneSettingKeys.ExtraPrefix + id] = settingBefore ?? "";
                done.Add(string.IsNullOrEmpty(step.Detail) ? L("Installed {0}", step.Label) : L("Installed {0} ({1})", step.Label, step.Detail));
            }
            else
            {
                // Put back a variant / version the install set, since nothing was installed
                if (id is "DXVK" or "dgVoodoo2") _detailPanelBuilder.SetTuneExtraSetting(card, id, settingBefore);
                failed.Add($"{step.Label}: {(err == DetailPanelBuilder.TuneCancelled ? L("cancelled") : err != null ? L(err) : L("didn't install (the Extras section shows why)"))}");
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.TuneExtraAsync] {id} — {ex.GetType().Name}: {ex.Message}");
            failed.Add($"{step.Label}: {ex.Message}");
        }
    }

    /// <summary>Sets OptiScaler's DLL name for the game before it installs (remembering the old one). False = can't.</summary>
    private bool TuneOsDllName(GameCardViewModel card, string name, TunedGameState state, List<string> failed)
    {
        if (string.IsNullOrEmpty(name)) return true;
        var current = ViewModel.GetDllOverride(card.GameName)?.OsFileName ?? "";
        if (current.Equals(name, StringComparison.OrdinalIgnoreCase)) return true;
        if (!_detailPanelBuilder.ApplyOsDllName(card, card.GameName, name))
        {
            failed.Add(L("OptiScaler: {0} is used by ReShade or Display Commander in this game", name));
            return false;
        }
        state.SettingsBefore[TuneSettingKeys.OsDllName] = current;
        CrashReporter.Log($"[MainWindow.TuneOsDllName] '{card.GameName}': OptiScaler DLL name '{current}' → '{name}'");
        return true;
    }

    /// <summary>Installs the preset's Neural Rendering method with its versions, remembering the game's old choices.</summary>
    private async Task TuneNeuralRenderingAsync(GameCardViewModel card, TunePreset preset, TuneStep step, TunedGameState state,
        List<string> done, List<string> failed)
    {
        string store = card.Source ?? "";
        bool auto = preset.NrMethod.Equals(TuneNr.Auto, StringComparison.OrdinalIgnoreCase);
        var before = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [TuneSettingKeys.NrAddonVersion] = ViewModel.GetNrAddonVersion(card.GameName, store) ?? "",
            [TuneSettingKeys.NrDllVersion] = ViewModel.GetNrDllVersion(card.GameName, store) ?? "",
            [TuneSettingKeys.NrMethod] = ViewModel.GetNrMethodOverride(card.GameName, store) ?? "",
        };
        try
        {
            bool ok = await _detailPanelBuilder.InstallNrForTuneAsync(card, step.Target,
                auto ? "" : preset.NrAddonVersion ?? "", preset.NrDllVersion ?? "");
            await FlushDispatcherAsync(); // the card's DLSS detection is refreshed on the UI thread (the DLSS steps read it)
            foreach (var (k, v) in before) state.SettingsBefore[k] = v; // version choices were saved either way
            if (ok)
            {
                state.Installed.Add(TuneComponentIds.NeuralRendering);
                state.NrMethodInstalled = step.Target;
                done.Add(L("Installed Neural Rendering ({0})", step.Detail));
            }
            else failed.Add(L("Neural Rendering: {0} didn't install (the Neural Rendering section shows why)", DetailPanelBuilder.NrMethodLabel(step.Target)));
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.TuneNeuralRenderingAsync] {ex.GetType().Name}: {ex.Message}");
            failed.Add(L("Neural Rendering: {0}", ex.Message));
        }
    }

    // ── Untune ──────────────────────────────────────────────────────────────────

    private async Task UntuneAsync(GameCardViewModel card, TunedGameState st, XamlRoot? xamlRoot)
    {
        var lines = TunePlanner.DescribeUndo(st);
        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(new TextBlock
        {
            Text = L("{0} was tuned with {1} on {2:d MMM yyyy}. "
                 + "This removes what tuning added and puts back what it changed. Anything you installed or changed yourself stays.", card.GameName, st.PresetName, st.TunedUtc.ToLocalTime()),
            TextWrapping = TextWrapping.Wrap,
        });
        body.Children.Add(BulletList(lines.Count > 0 ? lines : new List<string> { L("Nothing to put back") }));
        var dialog = new ContentDialog
        {
            Title = L("Remove tuning?"),
            Content = new ScrollViewer { Content = body, MaxHeight = 460, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            PrimaryButtonText = L("Remove tuning"),
            CloseButtonText = L("Cancel"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = xamlRoot,
        };
        if (await DialogService.ShowSafeAsync(dialog) == ContentDialogResult.Primary) await UntuneConfirmedAsync(card, st, xamlRoot);
    }

    private async Task UntuneConfirmedAsync(GameCardViewModel card, TunedGameState st, XamlRoot? xamlRoot)
    {
        var outcome = await RunUntuneAsync(card, st);
        if (outcome.Failed.Count > 0)
            await ShowTuneSummaryAsync(card, outcome.Done, outcome.Failed, new List<string>(), tuning: false, xamlRoot);
        RefreshAfterTune(card); // after the dialog (freeze guard skips sections while one is open)
    }

    /// <summary>
    /// Puts back what tuning changed and forgets the record. Failed = what was left as it is, and why.
    /// <paramref name="keep"/> = an update: only part of the tuning is undone and this is the record that stays.
    /// </summary>
    private async Task<TuneOutcome> RunUntuneAsync(GameCardViewModel card, TunedGameState st, TunedGameState? keep = null)
    {
        CrashReporter.Log($"[MainWindow.UntuneAsync] '{card.GameName}' ({st.PresetName})");
        var done = new List<string>();
        var problems = new List<string>();
        SetTuneBusy(card, true);
        try
        {
            using (ViewModel.BeginActivity(keep == null ? L("Removing tuning from {0}...", card.GameName) : L("Updating the tuning of {0}...", card.GameName)))
            {
                // NVIDIA settings
                if (st.NvidiaBefore.Count > 0)
                {
                    var errs = await ViewModel.RevertTuneNvidiaAsync(card, st.NvidiaBefore);
                    problems.AddRange(errs);
                    if (errs.Count < st.NvidiaBefore.Count) done.Add(L("NVIDIA settings put back"));
                }

                // DLSS / Streamline files
                foreach (var (slot, d) in st.Dlls)
                {
                    var err = await ViewModel.RevertTuneDllAsync(card, slot, d);
                    if (err == null) done.Add(L("{0} put back", TuneDllSlots.Label(slot)));
                    else problems.Add(err);
                }

                // Components, newest first (limiter and mod before ReShade)
                foreach (var id in Enumerable.Reverse(st.Installed))
                {
                    string label = TuneComponentIds.Label(id);
                    if (id == TuneComponentIds.NeuralRendering)
                    {
                        await UntuneNeuralRenderingAsync(card, st, done, problems);
                        continue;
                    }
                    if (TuneComponentIds.IsExtra(id))
                    {
                        var extra = TuneComponentIds.ExtraOf(id);
                        if (!await Task.Run(() => _detailPanelBuilder.TuneExtraInstalled(card, extra))) continue; // removed by hand
                        try
                        {
                            var err = await _detailPanelBuilder.UninstallExtraForTuneAsync(card, extra);
                            await FlushDispatcherAsync();
                            if (err == null && !await Task.Run(() => _detailPanelBuilder.TuneExtraInstalled(card, extra))) done.Add(L("Removed {0}", label));
                            else problems.Add($"{label}: {(err != null ? L(err) : L("wasn't removed (the Extras section shows why)"))}");
                        }
                        catch (Exception ex)
                        {
                            CrashReporter.Log($"[MainWindow.UntuneAsync] {label} — {ex.GetType().Name}: {ex.Message}");
                            problems.Add($"{label}: {ex.Message}");
                        }
                        continue;
                    }
                    if (!IsComponentInstalled(card, id)) continue; // already removed by hand
                    if (id == BackupComponents.ReShade && card.RequiresVulkanInstall)
                    {
                        problems.Add(L("ReShade kept: in Vulkan games it's shared by every Vulkan game (remove it from the ReShade row if you want)"));
                        continue;
                    }
                    try
                    {
                        UninstallForTune(card, id);
                        await FlushDispatcherAsync();
                        if (!IsComponentInstalled(card, id)) done.Add(L("Removed {0}", label));
                        else problems.Add(L("{0} wasn't removed (the game's page shows why)", label));
                    }
                    catch (Exception ex)
                    {
                        CrashReporter.Log($"[MainWindow.UntuneAsync] {label} — {ex.GetType().Name}: {ex.Message}");
                        problems.Add($"{label}: {ex.Message}");
                    }
                }

                RestoreTuneSettings(card, st);
            }
        }
        finally
        {
            if (keep != null && !TuneUpdate.IsEmpty(keep)) ViewModel.SaveTunedState(card, keep);
            else ViewModel.ClearTunedState(card);
            SetTuneBusy(card, false);
            CrashReporter.Log($"[MainWindow.UntuneAsync] '{card.GameName}' done: {done.Count} put back, {problems.Count} left");
            foreach (var p in problems) CrashReporter.Log($"[MainWindow.UntuneAsync]   left: {p}");
        }

        if (keep == null) ShowStatusBarMessage(problems.Count == 0 ? L("Removed tuning from {0}.", card.GameName) : L("Removed tuning from {0}; some things were left.", card.GameName), TimeSpan.FromSeconds(8));
        return new TuneOutcome(done, problems);
    }

    private async Task UntuneNeuralRenderingAsync(GameCardViewModel card, TunedGameState st, List<string> done, List<string> problems)
    {
        var method = st.NrMethodInstalled;
        if (method == null) return;
        var path = card.InstallPath ?? "";
        bool is32 = card.Is32Bit;
        var now = await Task.Run(() => DetailPanelBuilder.DetectInstalledNrMethod(path, is32));
        if (now == null) return; // removed by hand
        if (now != method)
        {
            problems.Add(L("Neural Rendering kept: it's {0} now, not what tuning installed", DetailPanelBuilder.NrMethodLabel(now)));
            return;
        }
        try
        {
            await _detailPanelBuilder.RemoveNrForTuneAsync(card, method);
            var after = await Task.Run(() => DetailPanelBuilder.DetectInstalledNrMethod(path, is32));
            if (after == null) done.Add(L("Removed Neural Rendering ({0})", DetailPanelBuilder.NrMethodLabel(method)));
            else problems.Add(L("Neural Rendering wasn't fully removed (the Neural Rendering section shows what's left)"));
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.UntuneNeuralRenderingAsync] {ex.GetType().Name}: {ex.Message}");
            problems.Add(L("Neural Rendering: {0}", ex.Message));
        }
    }

    /// <summary>Puts back the per-game choices Tune changed (OptiScaler DLL name, Neural Rendering versions and method).</summary>
    private void RestoreTuneSettings(GameCardViewModel card, TunedGameState st)
    {
        string store = card.Source ?? "";
        static string? Null(string v) => string.IsNullOrEmpty(v) ? null : v;
        foreach (var (key, value) in st.SettingsBefore)
        {
            switch (key)
            {
                case TuneSettingKeys.OsDllName:
                    if (!card.IsOsInstalled)
                        _detailPanelBuilder.ApplyOsDllName(card, card.GameName, string.IsNullOrEmpty(value) ? DllOverrideService.PlaceholderName : value);
                    break;
                case TuneSettingKeys.NrAddonVersion: ViewModel.SetNrAddonVersion(card.GameName, Null(value), store); break;
                case TuneSettingKeys.NrDllVersion: ViewModel.SetNrDllVersion(card.GameName, Null(value), store); break;
                case TuneSettingKeys.NrMethod: ViewModel.SetNrMethodOverride(card.GameName, Null(value), store); break;
                default:
                    if (key.StartsWith(TuneSettingKeys.ExtraPrefix, StringComparison.Ordinal))
                        _detailPanelBuilder.SetTuneExtraSetting(card, key[TuneSettingKeys.ExtraPrefix.Length..], Null(value));
                    break;
            }
        }
        if (st.SettingsBefore.Count > 0)
            CrashReporter.Log($"[MainWindow.RestoreTuneSettings] '{card.GameName}': {string.Join(", ", st.SettingsBefore.Select(kv => $"{kv.Key}='{kv.Value}'"))}");
    }

    private void UninstallForTune(GameCardViewModel card, string id)
    {
        switch (id)
        {
            case BackupComponents.OptiScaler: _installEventHandler.UninstallOptiScaler(card); break;
            case BackupComponents.ReLimiter: ViewModel.UninstallUl(card); break;
            case BackupComponents.DisplayCommander: ViewModel.UninstallDc(card); break;
            case BackupComponents.ReFramework: ViewModel.UninstallREFramework(card); break;
            case BackupComponents.DofFix:
                if (!string.IsNullOrEmpty(card.InstallPath) && _dofFixService.Uninstall(card.InstallPath))
                {
                    card.DofFixStatus = GameStatus.NotInstalled;
                    card.DofFixInstalledVersion = null;
                    card.NotifyAll();
                }
                break;
            case BackupComponents.RenoDx: ViewModel.UninstallModCommand.Execute(card); break;
            case BackupComponents.Luma: ViewModel.UninstallLumaCommand.Execute(card); break;
            case BackupComponents.ReShade: ViewModel.UninstallReShadeCommand.Execute(card); break;
        }
    }

    // ── Dialogs ─────────────────────────────────────────────────────────────────

    private async Task<bool> ConfirmTunePlanAsync(GameCardViewModel card, TunePreset preset, TunePlan plan, XamlRoot? xamlRoot)
    {
        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(new TextBlock
        {
            Text = L("{0} will do this in {1}. Click the game's Tuned button later to update or remove it.", preset.Name, card.GameName),
            TextWrapping = TextWrapping.Wrap,
        });
        body.Children.Add(Heading(L("Changes")));
        body.Children.Add(BulletList(plan.Running.Select(TuneStepLine).ToList()));
        var skipped = plan.Skipped.ToList();
        if (skipped.Count > 0)
        {
            body.Children.Add(Heading(L("Skipped")));
            body.Children.Add(BulletList(skipped.Select(s => $"{s.Label}: {s.Skip}").ToList(), dim: true));
        }
        var dialog = new ContentDialog
        {
            Title = L("Tune {0}", card.GameName),
            Content = new ScrollViewer { Content = body, MaxHeight = 460, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            PrimaryButtonText = L("Tune"),
            CloseButtonText = L("Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = xamlRoot,
        };
        return await DialogService.ShowSafeAsync(dialog) == ContentDialogResult.Primary;
    }

    private async Task ShowTuneSummaryAsync(GameCardViewModel card, List<string> done, List<string> failed, List<string> skipped, bool tuning, XamlRoot? xamlRoot)
    {
        var body = new StackPanel { Spacing = 8 };
        if (done.Count > 0) { body.Children.Add(Heading(tuning ? L("Done") : L("Put back"))); body.Children.Add(BulletList(done)); }
        if (failed.Count > 0) { body.Children.Add(Heading(tuning ? L("Didn't work") : L("Left as it is"))); body.Children.Add(BulletList(failed)); }
        if (skipped.Count > 0) { body.Children.Add(Heading(L("Skipped"))); body.Children.Add(BulletList(skipped, dim: true)); }
        if (tuning && done.Count == 0 && ViewModel.TunedStateFor(card) == null)
            body.Children.Add(new TextBlock { Text = L("Nothing changed, so the game isn't marked as tuned."), TextWrapping = TextWrapping.Wrap });
        var dialog = new ContentDialog
        {
            Title = tuning ? L("Tuned {0}", card.GameName) : L("Removed tuning from {0}", card.GameName),
            Content = new ScrollViewer { Content = body, MaxHeight = 460, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            CloseButtonText = L("OK"),
            XamlRoot = xamlRoot,
        };
        await DialogService.ShowSafeAsync(dialog);
    }

    private static async Task ShowTuneMessageAsync(string title, string text, XamlRoot? xamlRoot)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = new ScrollViewer
            {
                Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
                MaxHeight = 400,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            },
            CloseButtonText = L("OK"),
            XamlRoot = xamlRoot,
        };
        await DialogService.ShowSafeAsync(dialog);
    }

    private static TextBlock Heading(string text) => new()
    {
        Text = text,
        FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
        Margin = new Thickness(0, 4, 0, 0),
    };

    private static StackPanel BulletList(List<string> lines, bool dim = false)
    {
        var panel = new StackPanel { Spacing = 3 };
        foreach (var l in lines)
            panel.Children.Add(new TextBlock
            {
                Text = "• " + l,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 13,
                Opacity = dim ? 0.7 : 1.0,
            });
        return panel;
    }
}
