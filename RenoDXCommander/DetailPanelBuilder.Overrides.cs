// DetailPanelBuilder.Overrides.cs — builds the detail page's sections below Components for a game
// (Neural Rendering, DLSS / Streamline, Driver Settings, Management, Experimental, Extras).
// The Game Overrides section that used to be built here was removed in 2.9.6.3: its settings live in the
// game settings ⚙ and the component ⚙s (shared code in the *Shared.cs partials).

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public partial class DetailPanelBuilder
{
    // Wiki lookup dropdown items (RenoDX ⚙ › Mod matching)
    internal const string WikiIncludedItem = "Use wiki";
    internal const string WikiExcludedItem = "Ignore wiki";

    private readonly HashSet<string> _builtOverrideSections = new(StringComparer.Ordinal);
    private GameCardViewModel? _overrideSectionsCard;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _lazyFillTimer;
    private int _lazyFillGen;

    private static readonly string[] LazyFillOrder =
        { "NvidiaProfileDlss", "NvidiaProfileDriver", "Extras", "NeuralRendering", "Experimental", "Management" };

    /// <summary>
    /// Builds every section below Components for <paramref name="card"/> in Classic, or defers hidden
    /// sections in Tabs / Spotlight until the user opens that tab/panel or pauses briefly on the game
    /// (so rapid game browsing stays instant while At-a-Glance tiles still get their full colored summaries).
    /// </summary>
    public void BuildOverridesPanel(GameCardViewModel card)
    {
        // A background install's rebuild request for another game must not replace the selected game's sections
        if (!IsSelectedGame(card))
        {
            CrashReporter.Log($"[BuildOverridesPanel] Skipped '{card.GameName}': not the selected game ('{_window.ViewModel.SelectedGame?.GameName}')");
            return;
        }

        // Abort any in-progress drag before the header rows are rebuilt — prevents stale
        // _dragging = true from blocking pointer events on the rebuilt sections.
        if (_dragging) DragEnd(save: false);

        // Cancel any in-flight NVAPI background scans from the previous game.
        // Tasks waiting on _panelScanSemaphore will observe the cancellation and
        // bail out immediately, freeing their thread pool threads.
        if (_window.IsShuttingDown) return;
        _panelScanCts.Cancel();
        _panelScanCts = new CancellationTokenSource();

        // Undo the 2.9.x bug that renamed a component's DLL to the "--------" placeholder
        if (_dllOverrideService.RepairPlaceholderNames(card)) card.NotifyAll();

        if (!ReferenceEquals(_overrideSectionsCard, card))
        {
            _lastBuiltDlssSignature = null;
            _lastBuiltNrPresence = null;
        }
        _overrideSectionsCard = card;
        _builtOverrideSections.Clear();
        _lazyFillGen++;
        _lazyFillTimer?.Stop();

        if (!Layout.IsTabs)
        {
            // Classic: all 6 sections are visible simultaneously
            EnsureOverrideSectionBuilt("NeuralRendering");
            EnsureOverrideSectionBuilt("NvidiaProfileDlss");
            EnsureOverrideSectionBuilt("NvidiaProfileDriver");
            EnsureOverrideSectionBuilt("Management");
            EnsureOverrideSectionBuilt("Experimental");
            EnsureOverrideSectionBuilt("Extras");
            return;
        }

        // Tabs / Spotlight: clear stale headers from the previous game, build ONLY the currently
        // visible section (if any), show fast in-memory summaries immediately, then fill remaining
        // sections one by one at Low priority once the user pauses on this game for 120ms.
        Layout.ClearOverrideHeaders();
        var visibleKey = Layout.IsSpotlight ? Layout.ActivePanelKey : Layout.SelectedTabKey;
        if (!string.IsNullOrEmpty(visibleKey) && IsOverrideSectionKey(visibleKey))
            EnsureOverrideSectionBuilt(visibleKey);

        Layout.SummaryChanged();
        ScheduleLazySectionFill(card, _lazyFillGen);
        CrashReporter.Log($"[BuildOverridesPanel] Lazy init for '{card.GameName}' (eagerly built: {(visibleKey != null && IsOverrideSectionKey(visibleKey) ? visibleKey : "none")})");
    }

    private void ScheduleLazySectionFill(GameCardViewModel card, int gen)
    {
        if (_lazyFillTimer == null)
        {
            _lazyFillTimer = _dispatcherQueue.CreateTimer();
            _lazyFillTimer.Interval = TimeSpan.FromMilliseconds(120);
            _lazyFillTimer.IsRepeating = false;
        }
        else
        {
            _lazyFillTimer.Stop();
        }

        // Rebind Tick to the current card/generation via a clean helper
        _lazyFillPendingCard = card;
        _lazyFillPendingGen = gen;
        if (!_lazyFillTimerHooked)
        {
            _lazyFillTimerHooked = true;
            _lazyFillTimer.Tick += (_, _) =>
            {
                if (_window.IsShuttingDown || !Layout.IsTabs) return;
                if (_lazyFillPendingGen != _lazyFillGen || !ReferenceEquals(_lazyFillPendingCard, _overrideSectionsCard)) return;
                EnqueueNextLazySection(_lazyFillPendingCard!, _lazyFillPendingGen, 0);
            };
        }
        _lazyFillTimer.Start();
    }

    private GameCardViewModel? _lazyFillPendingCard;
    private int _lazyFillPendingGen;
    private bool _lazyFillTimerHooked;

    private void EnqueueNextLazySection(GameCardViewModel card, int gen, int index)
    {
        if (_window.IsShuttingDown || !Layout.IsTabs) return;
        if (gen != _lazyFillGen || !ReferenceEquals(card, _overrideSectionsCard)) return;

        while (index < LazyFillOrder.Length && _builtOverrideSections.Contains(LazyFillOrder[index]))
            index++;
        if (index >= LazyFillOrder.Length) return;

        var key = LazyFillOrder[index];
        _dispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (_window.IsShuttingDown || !Layout.IsTabs) return;
            if (gen != _lazyFillGen || !ReferenceEquals(card, _overrideSectionsCard)) return;
            EnsureOverrideSectionBuilt(key);
            EnqueueNextLazySection(card, gen, index + 1);
        });
    }

    private static bool IsOverrideSectionKey(string key) => key is
        "NeuralRendering" or "NvidiaProfileDlss" or "NvidiaProfileDriver" or
        "Management" or "Experimental" or "Extras";

    /// <summary>Builds a single override section on demand if not yet built for the current card.</summary>
    internal void EnsureOverrideSectionBuilt(string key)
    {
        if (_window.IsShuttingDown || _overrideSectionsCard is not { } card) return;
        if (!IsOverrideSectionKey(key) || !_builtOverrideSections.Add(key)) return;

        var gameName = card.GameName;
        switch (key)
        {
            case "NeuralRendering":
                BuildNeuralRenderingSection(card);
                CrashReporter.Log($"[BuildOverridesPanel] NeuralRendering done: '{gameName}'");
                break;
            case "NvidiaProfileDlss":
                BuildNvidiaProfileSection(card, gameName);
                CrashReporter.Log($"[BuildOverridesPanel] NvidiaProfileDlss done: '{gameName}'");
                break;
            case "NvidiaProfileDriver":
                BuildDriverProfileSection(card, gameName);
                CrashReporter.Log($"[BuildOverridesPanel] NvidiaProfileDriver done: '{gameName}'");
                break;
            case "Management":
                BuildManagementSection(card, gameName);
                CrashReporter.Log($"[BuildOverridesPanel] Dxvk+Management done: '{gameName}'");
                break;
            case "Experimental":
                BuildExperimentalSection(card);
                CrashReporter.Log($"[BuildOverridesPanel] Experimental done: '{gameName}'");
                break;
            case "Extras":
                BuildExtrasSection(card);
                CrashReporter.Log($"[BuildOverridesPanel] Extras done: '{gameName}'");
                break;
        }
    }

    /// <summary>
    /// Fast in-memory summary for a lazy section whose WinUI tree hasn't been built yet.
    /// Zero disk I/O, zero NVAPI calls, zero WinUI control allocation.
    /// </summary>
    internal string? GetLazySectionSummary(string key)
    {
        var card = _overrideSectionsCard;
        if (card == null) return null;

        switch (key)
        {
            case "NvidiaProfileDlss":
            {
                var parts = new List<string>(3);
                if (card.HasDlss) parts.Add($"SR {card.DlssInstalledVersion ?? "?"}");
                if (card.HasDlssd) parts.Add($"RR {card.DlssdInstalledVersion ?? "?"}");
                if (card.HasDlssg) parts.Add($"FG {card.DlssgInstalledVersion ?? "?"}");
                return parts.Count > 0 ? string.Join("  ·  ", parts) : null;
            }
            case "NeuralRendering":
                return card.HasDlssnr
                    ? $"DLSS NR {card.DlssnrInstalledVersion ?? ""}".Trim()
                    : null;
            case "Extras":
            {
                var parts = new List<string>(4);
                if (card.IsOsInstalled) parts.Add("OptiScaler");
                if (card.DxvkStatus is GameStatus.Installed or GameStatus.UpdateAvailable) parts.Add("DXVK");
                if (card.MfgAdaInstalled) parts.Add("MFG Unlock");
                if (card.Rtx40MfgInstalled) parts.Add("RTX 40 MFG");
                return parts.Count > 0 ? string.Join("  ·  ", parts) : null;
            }
            default:
                return null;
        }
    }

    /// <summary>Rebuilds only the two NVAPI-backed sections (DLSS presets + Driver Settings) once NVAPI finishes initializing.</summary>
    public void RebuildNvidiaSections(GameCardViewModel card)
    {
        if (_window.IsShuttingDown) return;
        var gameName = card.GameName;
        if (!Layout.IsTabs || _builtOverrideSections.Contains("NvidiaProfileDlss"))
            BuildNvidiaProfileSection(card, gameName);
        if (!Layout.IsTabs || _builtOverrideSections.Contains("NvidiaProfileDriver"))
            BuildDriverProfileSection(card, gameName);
    }

    /// <summary>
    /// Refreshes the open game's DLSS / Streamline section (and Neural Rendering if NR/upscaler presence changed)
    /// after the background scan merges fresh detection data, skipping all work when nothing rendered changed.
    /// </summary>
    public void RefreshDlssSectionAfterMerge(GameCardViewModel card)
    {
        if (_window.IsShuttingDown) return;
        if (!ReferenceEquals(_overrideSectionsCard, card)) return;

        var sig = ComputeDlssUiSignature(card);
        bool sameBuiltCard = ReferenceEquals(_nvDlssPanelCard, card);
        if (sameBuiltCard && string.Equals(sig, _lastBuiltDlssSignature, StringComparison.Ordinal))
            return;

        var nrPresence = (card.HasDlssnr, card.HasDlssUpscaler);
        bool nrPresenceChanged = sameBuiltCard && _lastBuiltNrPresence.HasValue && _lastBuiltNrPresence.Value != nrPresence;

        // Refresh unbuilt Tabs At-a-Glance / Spotlight Tune tile and Quick Apply chip immediately.
        Layout.SummaryChanged();

        bool dlssBuilt = !Layout.IsTabs || _builtOverrideSections.Contains("NvidiaProfileDlss");
        bool nrBuilt = !Layout.IsTabs || _builtOverrideSections.Contains("NeuralRendering");
        if (!dlssBuilt && !(nrBuilt && nrPresenceChanged)) return;

        if (_window.ViewModel.CurrentPage != AppPage.GameView || _window.SettingsPanel.Visibility == Visibility.Visible)
        {
            _window.MarkLayoutRebuildPending();
            return;
        }
        if (DialogService.IsDialogOpen)
        {
            RebuildNvidiaDlssAfterDialog(card, _panelScanCts.Token);
            return;
        }

        if (dlssBuilt)
            BuildNvidiaProfileSection(card, card.GameName);
        if (nrBuilt && nrPresenceChanged)
            BuildNeuralRenderingSection(card);
    }
}
