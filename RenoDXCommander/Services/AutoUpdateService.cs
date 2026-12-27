// AutoUpdateService.cs -- Silent background auto-update for all RHI-managed components.
// Triggered after each update check (startup and 4-hour periodic timer).
// Respects all per-game ExcludeFromUpdateAll* flags via the existing UpdateAll* methods.
// Games that are currently running are queued for retry; a timer polls every 60 seconds.

using Microsoft.Extensions.DependencyInjection;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander.Services;

/// <summary>
/// Silently installs pending component updates one game at a time in the background.
/// Does not show any dialogs or progress UI — all feedback is log-only.
/// </summary>
public class AutoUpdateService
{
    private readonly ICrashReporter _crashReporter;
    private readonly SettingsViewModel _settings;

    // Lazily assigned by the wiring code in MainViewModel.BackgroundScan.cs
    // so that we don't create a circular DI dependency.
    private MainViewModel? _viewModel;

    // Updates deferred because the game was running. By name, not by card: Refresh replaces the cards, and an old one
    // never hears that its game closed or that the component was removed meanwhile.
    private readonly System.Collections.Concurrent.ConcurrentQueue<RetryEntry> _retryQueue = new();

    // 60-second polling timer — null until at least one entry enters the retry queue.
    private System.Threading.Timer? _retryTimer;
    private readonly object _retryTimerLock = new();

    // Guard so two passes never run concurrently (startup + 4h timer can overlap).
    private int _running; // 0 = idle, 1 = running  (Interlocked)
    private volatile bool _updatedAny; // set when a pass ran an update; the library is saved once at the end

    private volatile bool _stopped;

    public void Stop()
    {
        _stopped = true;
        StopRetryTimer();
        _retryQueue.Clear();
    }

    internal readonly record struct RetryEntry(Models.GameKey Game, string Component);

    public AutoUpdateService(ICrashReporter crashReporter, SettingsViewModel settings)
    {
        _crashReporter = crashReporter;
        _settings = settings;
    }

    /// <summary>Called once by the wiring code after DI is fully resolved.</summary>
    public void SetViewModel(MainViewModel viewModel)
    {
        _viewModel = viewModel;
    }

    // ── Public entry point ────────────────────────────────────────────────────────

    /// <summary>
    /// Runs a full silent update pass if AutoUpdateComponents is enabled.
    /// Safe to call from any thread; returns immediately (fire-and-forget internally).
    /// <paramref name="fromTimer"/>: nobody is waiting for it, so nothing may ask for administrator rights.
    /// </summary>
    public void TriggerAsync(bool fromTimer = false)
    {
        if (_stopped) return;
        if (!_settings.AutoUpdateComponents) return;
        if (_viewModel == null) return;

        _ = Task.Run(() => RunPassAsync(fromTimer));
    }

    // ── Main pass ─────────────────────────────────────────────────────────────────

    private async Task RunPassAsync(bool fromTimer)
    {
        if (_stopped) return;
        if (System.Threading.Interlocked.CompareExchange(ref _running, 1, 0) != 0)
        {
            _crashReporter.Log("[AutoUpdateService] Pass skipped — previous pass still running");
            return;
        }

        try
        {
            _crashReporter.Log("[AutoUpdateService] Silent auto-update pass started");
            _updatedAny = false;
            // Run on background thread — the UpdateAll* methods internally dispatch
            // property changes to the UI thread via DispatcherQueue.TryEnqueue().
            await RunUpdatePassAsync(fromTimer).ConfigureAwait(false);
            // If anything was deferred, start the retry watcher.
            if (!_retryQueue.IsEmpty) EnsureRetryTimerRunning();
            SaveLibraryIfUpdated();
            _crashReporter.Log("[AutoUpdateService] Silent auto-update pass complete");
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[AutoUpdateService] Pass failed — {ex.Message}");
        }
        finally
        {
            System.Threading.Interlocked.Exchange(ref _running, 0);
        }
    }

    private async Task RunUpdatePassAsync(bool fromTimer)
    {
        if (_stopped || _viewModel == null) return;
        var vm = _viewModel;

        // Snapshot once; each component below is updated with ONE call that covers only the
        // outdated, non-running games. (Calling the full Update All once per outdated game
        // repeated the work for every game and also updated games that were running.)
        var cards = vm.AllCards.ToList();

        // ── RenoDX ──────────────────────────────────────────────────────────────
        await UpdateComponentAsync("RenoDX", cards.Where(c => IsWantedNow(c, "RenoDX")),
            batch => vm.UpdateAllRenoDxAsync(batch, saveAfter: false)).ConfigureAwait(false);

        // ── ReShade (per-game DLL) ──────────────────────────────────────────────
        // Only outdated games: the manual Update All reinstalls into every ReShade game.
        await UpdateComponentAsync("ReShade", cards.Where(c => IsWantedNow(c, "ReShade") && !c.RequiresVulkanInstall),
            batch => vm.UpdateAllReShadeAsync(batch)).ConfigureAwait(false);

        // ── ReShade (Vulkan) ────────────────────────────────────────────────────
        // One global layer shared by every Vulkan game: update it only when none is running.
        var vulkanOutdated = cards.Where(c => IsWantedNow(c, "ReShade") && c.RequiresVulkanInstall).ToList();

        if (vulkanOutdated.Count > 0)
        {
            var vulkanGroup = VulkanGroup(cards);
            if (vulkanGroup.Any(MustWait))
            {
                foreach (var vc in vulkanOutdated) EnqueueRetry(vc, "ReShade");
            }
            else if (MayUpdateVulkanLayer(vm, vulkanGroup, fromTimer))
            {
                await TryUpdateAsync("ReShade", vulkanOutdated,
                    () => vm.UpdateAllReShadeAsync(vulkanGroup)).ConfigureAwait(false);
                await Pause().ConfigureAwait(false);
            }
        }

        // ── ReLimiter ────────────────────────────────────────────────────────────
        await UpdateComponentAsync("ReLimiter", cards.Where(c => IsWantedNow(c, "ReLimiter")),
            batch => vm.UpdateAllUlAsync(batch)).ConfigureAwait(false);

        // ── Display Commander ────────────────────────────────────────────────────
        await UpdateComponentAsync("DC", cards.Where(c => IsWantedNow(c, "DC")),
            batch => vm.UpdateAllDcAsync(batch)).ConfigureAwait(false);

        // ── OptiScaler ───────────────────────────────────────────────────────────
        await UpdateComponentAsync("OptiScaler", cards.Where(c => IsWantedNow(c, "OptiScaler")),
            batch => vm.UpdateAllOsAsync(batch)).ConfigureAwait(false);

        // ── RE Framework ─────────────────────────────────────────────────────────
        await UpdateComponentAsync("REFramework", cards.Where(c => IsWantedNow(c, "REFramework")),
            batch => vm.UpdateAllRefAsync(batch)).ConfigureAwait(false);

        // ── DXVK ─────────────────────────────────────────────────────────────────
        await UpdateComponentAsync("DXVK", cards.Where(c => IsWantedNow(c, "DXVK")),
            batch => vm.UpdateAllDxvkAsync(batch)).ConfigureAwait(false);

        // ── Luma ─────────────────────────────────────────────────────────────────
        await UpdateComponentAsync("Luma", cards.Where(c => IsWantedNow(c, "Luma")),
            batch => vm.UpdateAllLumaAsync(batch)).ConfigureAwait(false);

        // ── DOF Fix ──────────────────────────────────────────────────────────────
        await UpdateComponentAsync("DofFix", cards.Where(c => IsWantedNow(c, "DofFix")),
            batch => vm.UpdateAllDofFixAsync(batch, saveAfter: false)).ConfigureAwait(false);

        // ── Nexus Mods (dev-unlocked, premium only) ──────────────────────────
        // Per-card by nature (UpdateNexusModAsync takes one card).
        if (FeatureFlags.NexusMods)
        {
            var nexusDl = vm.AllCards.Count > 0
                ? App.Services.GetRequiredService<NexusDownloadService>()
                : null;

            if (nexusDl?.IsApiKeyConfigured == true && nexusDl.IsPremium)
            {
                var nexusCards = cards.Where(c => IsWantedNow(c, "Nexus")).ToList();

                foreach (var card in nexusCards)
                {
                    if (MustWait(card)) { EnqueueRetry(card, "Nexus"); continue; }
                    await TryUpdateAsync("Nexus", new[] { card },
                        () => vm.UpdateNexusModAsync(card)).ConfigureAwait(false);
                    await Pause().ConfigureAwait(false);
                }
            }
        }
    }

    /// <summary>
    /// The game is running, or its mods are set aside for safe mode: an update now would put a mod back into the folder.
    /// </summary>
    private static bool MustWait(GameCardViewModel c) => MustWait(c, SafeModeService.Default);

    internal static bool MustWait(GameCardViewModel c, SafeModeService safeMode) => c.IsRunning || safeMode.IsActive(c.InstallPath);

    /// <summary><see cref="IsWanted"/>, and the component is on in Settings (Components to check).</summary>
    private bool IsWantedNow(GameCardViewModel c, string component) => !IsOffForEveryGame(_settings, component) && IsWanted(c, component);

    /// <summary>
    /// Turned off for every game in Settings (Components to check). Update checks skip it too, but a game can still
    /// be marked as having an update from before it was turned off.
    /// </summary>
    internal static bool IsOffForEveryGame(SettingsViewModel s, string component) => component switch
    {
        "RenoDX" or "Nexus" => s.GlobalSkipRdxUpdates,
        "ReShade"     => s.GlobalSkipRsUpdates,
        "ReLimiter"   => s.GlobalSkipUlUpdates,
        "DC"          => s.GlobalSkipDcUpdates,
        "OptiScaler"  => s.GlobalSkipOsUpdates,
        "REFramework" => s.GlobalSkipRefUpdates,
        "DXVK"        => s.GlobalSkipDxvkUpdates,
        "Luma"        => s.GlobalSkipLumaUpdates,
        _ => false,
    };

    /// <summary>True when <paramref name="component"/> has an update for this game and the game's settings allow it.</summary>
    internal static bool IsWanted(GameCardViewModel c, string component) =>
        !c.IsHidden && !string.IsNullOrEmpty(c.InstallPath) && component switch
        {
            "RenoDX"      => c.Status == Models.GameStatus.UpdateAvailable && !c.ExcludeFromUpdateAllRenoDx && !c.IsExternalOnly,
            "ReShade"     => c.RsStatus == Models.GameStatus.UpdateAvailable && !c.ExcludeFromUpdateAllReShade,
            "ReLimiter"   => c.UlStatus == Models.GameStatus.UpdateAvailable && !c.ExcludeFromUpdateAllUl,
            "DC"          => c.DcStatus == Models.GameStatus.UpdateAvailable && !c.ExcludeFromUpdateAllDc,
            "OptiScaler"  => c.OsStatus == Models.GameStatus.UpdateAvailable && !c.ExcludeFromUpdateAllOs,
            "REFramework" => c.RefStatus == Models.GameStatus.UpdateAvailable && !c.ExcludeFromUpdateAllRef,
            "DXVK"        => c.DxvkStatus == Models.GameStatus.UpdateAvailable && !c.ExcludeFromUpdateAllDxvk,
            "Luma"        => c.LumaStatus == Models.GameStatus.UpdateAvailable && !c.ExcludeFromUpdateAllLuma && c.LumaMod?.DownloadUrl != null,
            "DofFix"      => c.DofFixStatus == Models.GameStatus.UpdateAvailable && !c.ExcludeFromUpdateAllDofFix,
            "Nexus"       => c.Status == Models.GameStatus.UpdateAvailable && !c.ExcludeFromUpdateAllRenoDx && c.IsExternalOnly && !string.IsNullOrEmpty(c.NexusUrl),
            _ => false,
        };

    /// <summary>
    /// Updates one component: running games go to the retry queue, the rest are updated
    /// together in a single call.
    /// </summary>
    private async Task UpdateComponentAsync(string component, IEnumerable<GameCardViewModel> outdated,
        Func<IReadOnlyList<GameCardViewModel>, Task> updateBatch)
    {
        if (_stopped) return;
        var batch = new List<GameCardViewModel>();
        foreach (var card in outdated)
        {
            if (MustWait(card)) EnqueueRetry(card, component);
            else batch.Add(card);
        }
        if (batch.Count == 0) return;

        await TryUpdateAsync(component, batch, () => updateBatch(batch)).ConfigureAwait(false);
        await Pause().ConfigureAwait(false);
    }

    /// <summary>All non-hidden Vulkan games — they share one ReShade layer.</summary>
    private static List<GameCardViewModel> VulkanGroup(IEnumerable<GameCardViewModel> cards) =>
        cards.Where(c => c.RequiresVulkanInstall && !c.IsHidden && !string.IsNullOrEmpty(c.InstallPath)).ToList();

    // ── Per-card update wrapper ───────────────────────────────────────────────────

    /// <summary>
    /// Runs an update call. The UpdateAll* methods catch per-game errors themselves; an
    /// IOException that still escapes (file locked) re-queues the affected games for retry.
    /// </summary>
    private async Task TryUpdateAsync(string component, IReadOnlyList<GameCardViewModel> games, Func<Task> update)
    {
        if (_stopped || !_settings.AutoUpdateComponents) return; // turned off while the pass was running
        var names = string.Join(", ", games.Select(g => "'" + g.GameName + "'"));
        try
        {
            _crashReporter.Log($"[AutoUpdateService] Updating {component} for {names}");
            _updatedAny = true;
            await update().ConfigureAwait(false);
        }
        catch (IOException ioEx)
        {
            _crashReporter.Log($"[AutoUpdateService] {component} for {names} — file locked, queued for retry ({ioEx.Message})");
            foreach (var g in games) EnqueueRetry(g, component);
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[AutoUpdateService] {component} for {names} — failed ({ex.Message})");
        }
    }

    /// <summary>
    /// Saves game_library.json after a pass that updated something. Without this the saved "update available"
    /// flags stayed until the next full update check, so a restart within the check cooldown restored them and
    /// the next pass installed the same updates again (seen Nov 2026: ReLimiter v4 installed twice in 24 games).
    /// </summary>
    private void SaveLibraryIfUpdated()
    {
        if (!_updatedAny || _stopped) return;
        _viewModel?.SaveLibraryAfterUpdates();
    }

    // ── Retry queue & timer ───────────────────────────────────────────────────────

    private void EnqueueRetry(GameCardViewModel card, string component)
    {
        if (_stopped) return;
        var entry = new RetryEntry(Models.GameKey.FromCard(card.GameName, card.Source), component);
        if (_retryQueue.Contains(entry)) return;
        _retryQueue.Enqueue(entry);
        _crashReporter.Log($"[AutoUpdateService] {component} for '{card.GameName}' queued for retry (running={card.IsRunning}, safe mode={SafeModeService.Default.IsActive(card.InstallPath)})");
    }

    private void EnsureRetryTimerRunning()
    {
        lock (_retryTimerLock)
        {
            if (_stopped || _retryTimer != null) return;
            _retryTimer = new System.Threading.Timer(
                _ => _ = Task.Run(RetryPassAsync),
                null,
                TimeSpan.FromSeconds(60),
                TimeSpan.FromSeconds(60));
            _crashReporter.Log("[AutoUpdateService] Retry watcher started (60s interval)");
        }
    }

    private async Task RetryPassAsync()
    {
        if (_stopped || Interlocked.CompareExchange(ref _running, 1, 0) != 0) return;
        var attempted = new List<(GameCardViewModel Card, string Component)>();
        try { await RetryPassCoreAsync(attempted).ConfigureAwait(false); }
        catch (Exception ex) { _crashReporter.Log($"[AutoUpdateService] Retry pass failed — {ex.Message}"); }
        finally
        {
            // Component methods queue status changes and may catch failures internally. Check after those
            // callbacks run, including when a later retry is deferred or the pass ends early.
            try
            {
                if (!_stopped && _viewModel != null)
                    FinishRetries(attempted, _viewModel.SaveLibraryAfterUpdates);
            }
            finally { Interlocked.Exchange(ref _running, 0); }
        }
    }

    internal static void FinishRetries(IReadOnlyList<(GameCardViewModel Card, string Component)> attempts,
        Action<Func<bool>> requestSave)
    {
        if (attempts.Count > 0) requestSave(() => RetryCompleted(attempts));
    }

    internal static bool RetryCompleted(IEnumerable<(GameCardViewModel Card, string Component)> attempts) =>
        attempts.Any(a => (a.Component switch
        {
            "RenoDX" or "Nexus" => a.Card.Status,
            "ReShade" => a.Card.RsStatus,
            "ReLimiter" => a.Card.UlStatus,
            "DC" => a.Card.DcStatus,
            "OptiScaler" => a.Card.OsStatus,
            "REFramework" => a.Card.RefStatus,
            "DXVK" => a.Card.DxvkStatus,
            "Luma" => a.Card.LumaStatus,
            "DofFix" => a.Card.DofFixStatus,
            _ => Models.GameStatus.NotInstalled
        }) == Models.GameStatus.Installed);

    private async Task RetryPassCoreAsync(List<(GameCardViewModel Card, string Component)> attempted)
    {
        if (_stopped || _viewModel == null) return;
        if (DropQueueWhenTurnedOff()) return;
        if (_retryQueue.IsEmpty)
        {
            StopRetryTimer();
            return;
        }

        // Drain the queue into a snapshot to avoid infinite loops on persistent failures.
        var snapshot = new List<RetryEntry>();
        while (_retryQueue.TryDequeue(out var entry))
            snapshot.Add(entry);

        _crashReporter.Log($"[AutoUpdateService] Retry pass — {snapshot.Count} pending update(s)");

        var stillPending = new List<RetryEntry>();

        foreach (var entry in snapshot)
        {
            if (_stopped || DropQueueWhenTurnedOff()) return;
            var card = IsOffForEveryGame(_settings, entry.Component) ? null : FindWanted(_viewModel.AllCards, entry);
            if (card == null)
            {
                _crashReporter.Log($"[AutoUpdateService] Retry: {entry.Component} for '{entry.Game}' — no longer needed, dropping");
                continue;
            }
            if (MustWait(card) || card.InstallingParts != CardParts.None)
            {
                // Still running, in safe mode, or something is being installed in it — re-queue.
                stillPending.Add(entry);
                continue;
            }

            try
            {
                _crashReporter.Log($"[AutoUpdateService] Retry: {entry.Component} for '{entry.Game.Name}'");
                // Run on background thread — UpdateAll* methods internally dispatch
                // property changes to the UI thread via DispatcherQueue.TryEnqueue().
                var update = RunRetryUpdateAsync(entry.Component, card);
                if (update != null)
                {
                    await update.ConfigureAwait(false);
                    attempted.Add((card, entry.Component));
                }
            }
            catch (IOException ioEx)
            {
                _crashReporter.Log($"[AutoUpdateService] Retry: {entry.Component} for '{entry.Game.Name}' — still locked ({ioEx.Message}), re-queued");
                stillPending.Add(entry);
            }
            catch (Exception ex)
            {
                _crashReporter.Log($"[AutoUpdateService] Retry: {entry.Component} for '{entry.Game.Name}' — failed ({ex.Message}), dropping");
            }

            await Pause().ConfigureAwait(false);
        }

        // Re-enqueue anything still pending.
        foreach (var entry in stillPending)
            _retryQueue.Enqueue(entry);

        if (_retryQueue.IsEmpty)
        {
            _crashReporter.Log("[AutoUpdateService] Retry queue empty — stopping retry watcher");
            StopRetryTimer();
        }
    }

    /// <summary>
    /// Automatic component updates were turned off after something was queued: nothing may be written any more. The games
    /// stay marked as having an update, so turning it back on queues them again at the next check.
    /// </summary>
    internal bool DropQueueWhenTurnedOff()
    {
        if (_settings.AutoUpdateComponents) return false;
        _retryQueue.Clear();
        StopRetryTimer();
        _crashReporter.Log("[AutoUpdateService] Automatic component updates are off — queued updates dropped");
        return true;
    }

    /// <summary>The game's card as it is now, or null when the game is gone or the update isn't wanted any more.</summary>
    internal static GameCardViewModel? FindWanted(IReadOnlyList<GameCardViewModel> cards, RetryEntry entry) =>
        cards.FirstOrDefault(c => entry.Game.Matches(c.GameName, c.Source ?? "")) is { } card && IsWanted(card, entry.Component) ? card : null;

    // Retries update just the one game — except Vulkan ReShade, which is a shared layer.
    private Task? RunRetryUpdateAsync(string component, GameCardViewModel card)
    {
        var vm = _viewModel!;
        var one = new[] { card };
        return component switch
        {
            "RenoDX"      => vm.UpdateAllRenoDxAsync(one, saveAfter: false),
            "ReShade"     => card.RequiresVulkanInstall
                                ? RetryVulkanAsync(vm)
                                : vm.UpdateAllReShadeAsync(one),
            "ReLimiter"   => vm.UpdateAllUlAsync(one),
            "DC"          => vm.UpdateAllDcAsync(one),
            "OptiScaler"  => vm.UpdateAllOsAsync(one),
            "REFramework" => vm.UpdateAllRefAsync(one),
            "DXVK"        => vm.UpdateAllDxvkAsync(one),
            "Luma"        => vm.UpdateAllLumaAsync(one),
            "DofFix"      => vm.UpdateAllDofFixAsync(one, saveAfter: false),
            "Nexus"       => vm.UpdateNexusModAsync(card),
            _             => null,
        };
    }

    private Task? RetryVulkanAsync(MainViewModel vm)
    {
        var group = VulkanGroup(vm.AllCards.ToList());
        return RetryVulkanGroup(group, () => MayUpdateVulkanLayer(vm, group, fromTimer: true),
            () => vm.UpdateAllReShadeAsync(group));
    }

    internal static Task? RetryVulkanGroup(IReadOnlyList<GameCardViewModel> group, Func<bool> mayUpdate, Func<Task> update)
    {
        // A Vulkan game is still running or in safe mode: throw IOException so the retry loop re-queues it.
        if (group.Any(MustWait))
            throw new IOException("A Vulkan game is still running or in safe mode");
        // Dropped from the queue without administrator rights: the games keep their update mark
        return mayUpdate() ? update() : null;
    }

    /// <summary>
    /// False when updating the shared Vulkan layer would show an administrator prompt that must not appear: from a timer,
    /// or for a build RHI already asked about at an earlier start. The games stay marked; Update All still asks.
    /// </summary>
    private bool MayUpdateVulkanLayer(MainViewModel vm, IReadOnlyList<GameCardViewModel> group, bool fromTimer)
    {
        if (VulkanLayerService.IsRunningAsAdmin()) return true;
        // UpdateAllReShadeAsync leaves the layer alone then: don't use up the one attempt
        if (group.Any(c => c.ExcludeFromUpdateAllReShade && !c.IsLumaMode
            && c.RsStatus is Models.GameStatus.Installed or Models.GameStatus.UpdateAvailable)) return false;
        // The same games as UpdateAllReShadeAsync, so it's the same channel
        var channel = VulkanLayerService.ResolveLayerChannel(group
            .Where(c => c.RsStatus is Models.GameStatus.Installed or Models.GameStatus.UpdateAvailable && !c.IsLumaMode)
            .Select(c => vm.ResolveReShadeChannel(c.GameName, c.Source ?? "")));
        var writes = VulkanLayerService.PendingLayerWrites(channel);
        if (writes.Count == 0) return true; // nothing to write: no prompt
        if (!fromTimer && VulkanLayerService.ClaimAutomaticAttempt(writes, RhiPaths.Combine("vulkan_layer_tried.json"))) return true;
        _crashReporter.Log($"[AutoUpdateService] Vulkan ReShade layer left for Update All — it needs administrator rights ({(fromTimer ? "background check" : "already asked for this build")})");
        return false;
    }

    private void StopRetryTimer()
    {
        lock (_retryTimerLock)
        {
            _retryTimer?.Dispose();
            _retryTimer = null;
        }
    }

    /// <summary>2-second breathing gap between individual card updates — keeps the pass non-disruptive.</summary>
    private Task Pause() => _stopped ? Task.CompletedTask : Task.Delay(TimeSpan.FromSeconds(2));
}
