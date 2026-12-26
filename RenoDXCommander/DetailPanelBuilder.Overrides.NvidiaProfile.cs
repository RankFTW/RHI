// DetailPanelBuilder.Overrides.NvidiaProfile.cs — DLSS / Streamline section (independent panel).

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public partial class DetailPanelBuilder
{
    private int _nvDlssBuildGen;
    private GameCardViewModel? _nvDlssPanelCard;
    private string? _lastBuiltDlssSignature;
    private (bool HasNr, bool HasUpscaler)? _lastBuiltNrPresence;
    private volatile bool _nvDlssRebuildPending;

    /// <summary>
    /// Fingerprint of every card-side DLSS / Streamline field rendered in the DLSS / Streamline section.
    /// Used after background merge to skip rebuilding when nothing changed.
    /// </summary>
    internal static string ComputeDlssUiSignature(GameCardViewModel card)
    {
        var d = card.DlssDetection;
        return string.Join("\x1F",
            card.HasAnyDlssStreamline ? "1" : "0",
            card.HasDlssUpscaler ? "1" : "0",
            card.HasDlss ? "1" : "0",
            card.HasDlssd ? "1" : "0",
            card.HasDlssg ? "1" : "0",
            card.HasDlssnr ? "1" : "0",
            card.HasStreamline ? "1" : "0",
            card.DlssInstalledVersion ?? "",
            card.DlssdInstalledVersion ?? "",
            card.DlssgInstalledVersion ?? "",
            card.DlssnrInstalledVersion ?? "",
            card.StreamlineInstalledVersion ?? "",
            d?.OriginalDlssVersion ?? "",
            d?.OriginalDlssdVersion ?? "",
            d?.OriginalDlssgVersion ?? "",
            d?.OriginalDlssnrVersion ?? "",
            d?.OriginalStreamlineVersion ?? "",
            card.DlssHasBackup ? "1" : "0",
            card.DlssdHasBackup ? "1" : "0",
            card.DlssgHasBackup ? "1" : "0",
            card.DlssnrHasBackup ? "1" : "0",
            card.StreamlineHasBackup ? "1" : "0",
            card.DlssnrIsCustom ? "1" : "0",
            card.StreamlineIsCustom ? "1" : "0");
    }

    internal void BuildNvidiaProfileSection(GameCardViewModel card, string capturedName)
    {
        // A swap that finishes after another game was selected must not clear that game's section
        if (!IsSelectedGame(card)) return;

        // Defer cleanly before clearing anything if Settings or a dialog is open.
        if (_window.SettingsPanel.Visibility == Visibility.Visible)
        {
            _window.MarkLayoutRebuildPending();
            return;
        }
        if (DialogService.IsDialogOpen)
        {
            RebuildNvidiaDlssAfterDialog(card, _panelScanCts.Token);
            return;
        }

        // ══════════════════════════════════════════════════════════════════════
        // DLSS / Streamline — independent collapsible section
        // ══════════════════════════════════════════════════════════════════════

        var buildGen = ++_nvDlssBuildGen;
        bool keepExisting = ReferenceEquals(_nvDlssPanelCard, card) && _window.NvidiaProfileDlssPanel.Children.Count > 0;
        if (!keepExisting)
        {
            _window.NvidiaProfileDlssPanel.Children.Clear();
            _nvDlssPanelCard = null;
        }

        // ── Collapsible header ────────────────────────────────────────────────
        const string nvSectionKey = "NvidiaProfileDlss";
        bool nvCollapsed = Layout.IsCollapsed(nvSectionKey);

        var driverVer = _dlssPresetService.DriverVersionString;
        var headerText = "DLSS / Streamline";

        var nvArrow = new TextBlock
        {
            Text              = nvCollapsed ? "▶" : "▼",
            FontSize          = 10,
            Foreground        = UIFactory.Brush(ResourceKeys.TextTertiaryBrush),
            VerticalAlignment = VerticalAlignment.Center,
            Margin            = new Thickness(0, 0, 6, 0),
        };
        var nvTitle = new TextBlock
        {
            Text              = headerText,
            FontSize          = 13,
            FontWeight        = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground        = UIFactory.Brush(ResourceKeys.TextPrimaryBrush),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var nvHeaderRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 0 };
        ToolTipService.SetToolTip(nvArrow, SectionHeaderTooltip);
        ToolTipService.SetToolTip(nvTitle, SectionHeaderTooltip);
        nvHeaderRow.Children.Add(MakeDragHandle(_window.NvidiaProfileDlssContainer));
        nvHeaderRow.Children.Add(nvArrow);
        nvHeaderRow.Children.Add(nvTitle);

        var nvBody = new StackPanel { Spacing = 6, Visibility = nvCollapsed ? Visibility.Collapsed : Visibility.Visible };
        if (!keepExisting)
        {
            _window.NvidiaProfileDlssPanel.Children.Add(nvHeaderRow);
            Layout.RegisterHeader(nvSectionKey, nvHeaderRow);
            _window.NvidiaProfileDlssPanel.Children.Add(nvBody);
            _nvHeaderRow = nvHeaderRow;
        }

        nvHeaderRow.PointerEntered += (s, e) => nvTitle.Foreground = UIFactory.Brush(ResourceKeys.AccentTealBrush);
        nvHeaderRow.PointerExited  += (s, e) => nvTitle.Foreground = UIFactory.Brush(ResourceKeys.TextPrimaryBrush);
        var nvHandCursor  = HandCursor;
        var nvArrowCursor = ArrowCursor;
        var nvCursorProp  = DetailPanelBuilder.CursorProp;
        nvHeaderRow.PointerEntered += (s, e) => nvCursorProp?.SetValue(nvHeaderRow, nvHandCursor);
        nvHeaderRow.PointerExited  += (s, e) => nvCursorProp?.SetValue(nvHeaderRow, nvArrowCursor);

        nvHeaderRow.PointerPressed += (s, e) =>
        {
            bool nowCollapsed = nvBody.Visibility == Visibility.Visible;
            nvBody.Visibility = nowCollapsed ? Visibility.Collapsed : Visibility.Visible;
            nvArrow.Text = nowCollapsed ? "▶" : "▼";
            // Show/hide summary TextBlock at index 3 (appended by BuildNvidiaProfileBody)
            if (nvHeaderRow.Children.Count > 3
                && nvHeaderRow.Children[3] is TextBlock nvSummaryTb)
                nvSummaryTb.Visibility = nowCollapsed ? Visibility.Visible : Visibility.Collapsed;
            Layout.SetCollapsed(nvSectionKey, nowCollapsed);
        };

        // Capture card state before the background scan
        var gameName    = card.GameName;
        var installPath = card.InstallPath ?? "";
        var gameSource  = card.Source ?? "";
        var hasAnyDlss  = card.HasAnyDlssStreamline;
        var hasDlss     = card.HasDlss;
        var hasDlssd    = card.HasDlssd;
        var hasDlssg    = card.HasDlssg;
        var hasStreamline = card.HasStreamline;
        var hasDlssnr   = card.HasDlssnr;
        var capturedCard = card;

        // Dedicated slot for the DLSS rows (atomic swap)
        var dlssContainer = new StackPanel { Spacing = nvBody.Spacing };
        nvBody.Children.Add(dlssContainer);

        // Fetch NVAPI/preset values off the UI thread, then build body on dispatcher
        var scanToken = _panelScanCts.Token;
        _ = Task.Run(async () =>
        {
            if (_window.ViewModel.SelectedGame?.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase) != true
                || _window.ViewModel.SelectedGame?.Source != gameSource)
                return;

            CrashReporter.Log($"[BuildNvidiaProfileSection] Waiting for semaphore: '{gameName}'");
            try { await _panelScanSemaphore.WaitAsync(scanToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { CrashReporter.Log($"[BuildNvidiaProfileSection] Semaphore cancelled: '{gameName}'"); return; }
            CrashReporter.Log($"[BuildNvidiaProfileSection] Semaphore acquired, reading NVAPI: '{gameName}'");
            DlssProfileData? dlssData = null;
            try
            {
                if (hasAnyDlss && _dlssPresetService.IsSupported)
                {
                    var svc = _dlssPresetService;
                    using var scanCts = new CancellationTokenSource(TimeSpan.FromSeconds(4));
                    var scanCt = scanCts.Token;
                    var nvapiTask = Task.Run(() =>
                    {
                        svc.PrimeProfileCache(gameName, installPath, scanCt);
                        return new DlssProfileData(
                            SrDriverOverride: svc.IsSrDriverOverrideActive(gameName, installPath),
                            RrDriverOverride: svc.IsRrDriverOverrideActive(gameName, installPath),
                            FgDriverOverride: svc.IsFgDriverOverrideActive(gameName, installPath),
                            NrDriverOverride: FeatureFlags.DlssNr && svc.IsNrDriverOverrideActive(gameName, installPath),
                            SrPreset:         hasDlss  ? svc.GetSrPreset(gameName, installPath)  : 0u,
                            RrPreset:         hasDlssd ? svc.GetRrPreset(gameName, installPath)  : 0u,
                            FgPreset:         hasDlssg ? svc.GetFgPreset(gameName, installPath)  : 0u,
                            NrPreset:         hasDlssnr && FeatureFlags.DlssNr ? svc.GetNrPreset(gameName, installPath) : 0u,
                            SrRenderScale:    hasDlss  ? svc.GetSrRenderScale(gameName, installPath) : 0u,
                            RrRenderScale:    hasDlssd ? svc.GetRrRenderScale(gameName, installPath) : 0u,
                            MfgMode:          hasDlssg ? svc.GetMfgMode(gameName, installPath)   : 0u);
                    }, scanCt);
                    using var delayCts = new CancellationTokenSource();
                    var delayTask = Task.Delay(5000, delayCts.Token);
                    var completed = await Task.WhenAny(nvapiTask, delayTask).ConfigureAwait(false);
                    delayCts.Cancel();
                    if (completed == nvapiTask)
                        dlssData = await nvapiTask.ConfigureAwait(false);
                    else
                        CrashReporter.Log($"[BuildNvidiaProfileSection] NVAPI reads timed out for '{gameName}' — using defaults");
                }
            }
            finally
            {
                CrashReporter.Log($"[BuildNvidiaProfileSection] Semaphore releasing: '{gameName}'");
                _panelScanSemaphore.Release();
            }

            _window.DispatcherQueue?.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (scanToken.IsCancellationRequested || buildGen != _nvDlssBuildGen) return;
                if (_window.SettingsPanel.Visibility == Microsoft.UI.Xaml.Visibility.Visible)
                {
                    _window.MarkLayoutRebuildPending();
                    return;
                }
                if (DialogService.IsDialogOpen)
                {
                    RebuildNvidiaDlssAfterDialog(capturedCard, scanToken);
                    return;
                }

                var current = _window.ViewModel.SelectedGame;
                if (current == null || !current.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase)
                    || current.Source != gameSource)
                    return;

                var sw = System.Diagnostics.Stopwatch.StartNew();
                _window.ViewModel.SetLastUiAction($"BuildNvidiaProfileBody({gameName})");
                CrashReporter.Log($"[BuildNvidiaProfileBody] Starting UI build for '{gameName}' hasDlss={hasDlss} hasDlssd={hasDlssd} hasDlssg={hasDlssg} hasDlssnr={hasDlssnr} hasStreamline={hasStreamline}");

                if (dlssData != null)
                {
                    capturedCard.CachedSrDriverOverride = dlssData.SrDriverOverride;
                    capturedCard.CachedRrDriverOverride = dlssData.RrDriverOverride;
                    capturedCard.CachedFgDriverOverride = dlssData.FgDriverOverride;
                    capturedCard.CachedNrDriverOverride = dlssData.NrDriverOverride;
                }

                var tempBody = new StackPanel { Spacing = dlssContainer.Spacing };
                var dlssAvailW = dlssContainer.ActualWidth > 0 ? dlssContainer.ActualWidth : _window.NvidiaProfileDlssPanel.ActualWidth;
                BuildNvidiaProfileBody(capturedCard, capturedName, tempBody, dlssData,
                    hasDlss, hasDlssd, hasDlssg, hasStreamline, hasDlssnr, dlssAvailW, nvHeaderRow);
                // Tabs (mockup A): the same controls as one card, arranged before it's shown
                if (Layout.IsTabs) Layout.ArrangeDlss(tempBody);
                if (keepExisting)
                {
                    _window.NvidiaProfileDlssPanel.Children.Clear();
                    _window.NvidiaProfileDlssPanel.Children.Add(nvHeaderRow);
                    Layout.RegisterHeader(nvSectionKey, nvHeaderRow);
                    _window.NvidiaProfileDlssPanel.Children.Add(nvBody);
                    _nvHeaderRow = nvHeaderRow;
                }
                dlssContainer.Children.Clear();
                dlssContainer.Children.Add(tempBody);
                _nvDlssPanelCard = capturedCard;
                _lastBuiltDlssSignature = ComputeDlssUiSignature(capturedCard);
                _lastBuiltNrPresence = (capturedCard.HasDlssnr, capturedCard.HasDlssUpscaler);
                sw.Stop();
                if (sw.ElapsedMilliseconds > 50)
                    CrashReporter.Log($"[BuildNvidiaProfileBody] SLOW: '{gameName}' took {sw.ElapsedMilliseconds}ms on UI thread");
            });
        });
    }

    private void RebuildNvidiaDlssAfterDialog(GameCardViewModel card, CancellationToken scanToken)
    {
        if (_nvDlssRebuildPending) return;
        _nvDlssRebuildPending = true;
        var lifetime = _window.LifetimeToken;
        _ = Task.Run(async () =>
        {
            try
            {
                while (DialogService.IsDialogOpen && !lifetime.IsCancellationRequested)
                    await Task.Delay(300, scanToken).ConfigureAwait(false);
                await Task.Delay(150, scanToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { _nvDlssRebuildPending = false; return; }
            if (lifetime.IsCancellationRequested || scanToken.IsCancellationRequested) { _nvDlssRebuildPending = false; return; }
            _window.DispatcherQueue?.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                _nvDlssRebuildPending = false;
                if (scanToken.IsCancellationRequested || DialogService.IsDialogOpen) return;
                if (!ReferenceEquals(_window.ViewModel.SelectedGame, card)) return;
                CrashReporter.Log($"[DetailPanelBuilder.RebuildNvidiaDlssAfterDialog] Rebuilding for '{card.GameName}'");
                BuildNvidiaProfileSection(card, card.GameName);
            });
        });
    }

    // Data fetched off the UI thread for the DLSS/SL grid
    private sealed record DlssProfileData(
        bool SrDriverOverride, bool RrDriverOverride, bool FgDriverOverride, bool NrDriverOverride,
        uint SrPreset, uint RrPreset, uint FgPreset, uint NrPreset,
        uint SrRenderScale, uint RrRenderScale, uint MfgMode);

    private void BuildNvidiaProfileBody(GameCardViewModel card, string capturedName,
        StackPanel nvBody, DlssProfileData? dlssData,
        bool hasDlss, bool hasDlssd, bool hasDlssg, bool hasStreamline, bool hasDlssnr,
        double containerWidth = 0, StackPanel? headerRow = null)
    {
        var targetHeaderRow = headerRow ?? _nvHeaderRow;
        // Clear the loading indicator (or any stale content from a previous build pass)
        nvBody.Children.Clear();
        CrashReporter.Log($"[BuildNvidiaProfileBody] Body cleared, HasAnyDlssStreamline={card.HasAnyDlssStreamline} for '{card.GameName}'");

        if (card.HasAnyDlssStreamline)
        {
            var dlssService = _dlssStreamlineService;
            var presetService = _dlssPresetService;
            var capturedGameName = card.GameName;
            var capturedInstallPath = card.InstallPath ?? "";
            // Values shown in the header summary (and Spotlight's Tune tile); the preset and render
            // scale callbacks update them so the summary follows changes made in the panel.
            var nvSummaryData = dlssData ?? new DlssProfileData(false, false, false, false, 0, 0, 0, 0, 0, 0, 0);
            void PatchNvSummary(Func<DlssProfileData, DlssProfileData> change)
            {
                nvSummaryData = change(nvSummaryData);
                UpdateNvSummary(card, nvSummaryData, targetHeaderRow);
            }
            // hasDlss/hasDlssd/hasDlssg/hasStreamline/hasDlssnr passed as method params

            var dlssRowGrid = new Grid { ColumnSpacing = 12 };
            // Use fixed-pixel column widths to avoid the WinUI infinite layout loop
            // (star columns + StackPanel + ScrollViewer = permanent hang).
            // NR col may be appended later — we recalculate colW there if needed.
            const double DlssDivW = 1.0;
            int dlssInitialCols = 4; // SR, RR, FG, SL (NR added later if dev-unlocked)
            int dlssInitialDivs = 3;
            const double DlssColSpacing = 12.0; // dlssRowGrid.ColumnSpacing
            // Total width consumed: ColumnSpacing between all 7 columns (6 gaps) + 3 divider columns
            double dlssOverhead = (dlssInitialCols + dlssInitialDivs - 1) * DlssColSpacing + dlssInitialDivs * DlssDivW;
            double dlssColW = containerWidth > dlssOverhead
                ? (containerWidth - dlssOverhead) / dlssInitialCols
                : 160.0;

            dlssRowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(dlssColW) }); // 0 SR
            dlssRowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(DlssDivW) });  // 1 div
            dlssRowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(dlssColW) }); // 2 RR
            dlssRowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(DlssDivW) });  // 3 div
            dlssRowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(dlssColW) }); // 4 FG
            dlssRowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(DlssDivW) });  // 5 div
            dlssRowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(dlssColW) }); // 6 SL
            // NR column (dev-only): 2 extra columns added below when DevUnlockService.IsUnlocked

            // SR column
            // Disable for DLSS 1.x (not compatible with 2.x+ versions in manifest)
            bool srEnabled = hasDlss && !(card.DlssInstalledVersion?.StartsWith("1.") == true);
            bool srDriverOverride = dlssData?.SrDriverOverride == true;
            var srCol = BuildDlssColumn(N("DLSS Super Resolution"), srEnabled, dlssService.DlssVersions,
                card.DlssInstalledVersion, DlssPresetService.SrPresets,
                presetService.IsSupported && srEnabled ? (dlssData?.SrPreset ?? 0u) : 0u,
                async (version) =>
                {
                    var tc = FindCard(card, capturedName);
                    if (tc?.DlssDetection?.DlssPath == null) return;
                    if (version.StartsWith("Default", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!dlssService.Restore(tc.DlssDetection.DlssPath, tc.InstallPath))
                            await ShowDlssRestoreRefusedAsync(tc.DlssDetection.DlssPath, tc.InstallPath);
                    }
                    else if (version == "Custom") await dlssService.SwapDlssCustomAsync(tc.DlssDetection.DlssPath);
                    else await dlssService.SwapDlssAsync(tc.DlssDetection.DlssPath, version);
                    await Task.Run(() => tc.RefreshDlssVersions(dlssService)); // sync disk I/O — keep off UI thread
                    _window.DispatcherQueue?.TryEnqueue(() => BuildNvidiaProfileSection(tc, tc.GameName));
                },
                (preset) => { _ = Task.Run(() => presetService.SetSrPreset(capturedGameName, capturedInstallPath, preset)); PatchNvSummary(d => d with { SrPreset = preset }); },
                currentRenderScale: presetService.IsSupported && srEnabled ? (dlssData?.SrRenderScale ?? 0u) : 0u,
                onRenderScaleSelected: (pct) => { _ = Task.Run(() => presetService.SetSrRenderScale(capturedGameName, capturedInstallPath, pct)); PatchNvSummary(d => d with { SrRenderScale = pct }); },
                originalVersion: card.DlssDetection?.OriginalDlssVersion,
                driverOverrideActive: srDriverOverride,
                onDriverOverrideToggled: presetService.IsSupported && hasDlss ? async (enable) =>
                {
                    bool ok = await Task.Run(() => presetService.SetSrDriverOverride(capturedGameName, capturedInstallPath, enable));
                    if (ok)
                    {
                        var tc = FindCard(card, capturedName);
                        if (tc != null) tc.CachedSrDriverOverride = enable;
                        PatchNvSummary(d => d with { SrDriverOverride = enable });
                    }
                    return ok;
                } : null);
            Grid.SetColumn(srCol, 0);
            dlssRowGrid.Children.Add(srCol);
            _window.ViewModel.SetLastUiAction($"BuildNvidiaProfileBody:SR done({capturedGameName})");            dlssRowGrid.Children.Add(MakeDlssDivider(1));

            // RR column
            bool rrDriverOverride = dlssData?.RrDriverOverride == true;
            var rrCol = BuildDlssColumn(N("Ray Reconstruction"), hasDlssd, dlssService.DlssdVersions,
                card.DlssdInstalledVersion, DlssPresetService.RrPresets,
                presetService.IsSupported && hasDlssd ? (dlssData?.RrPreset ?? 0u) : 0u,
                async (version) =>
                {
                    var tc = FindCard(card, capturedName);
                    if (tc?.DlssDetection?.DlssdPath == null) return;
                    if (version.StartsWith("Default", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!dlssService.Restore(tc.DlssDetection.DlssdPath, tc.InstallPath))
                            await ShowDlssRestoreRefusedAsync(tc.DlssDetection.DlssdPath, tc.InstallPath);
                    }
                    else if (version == "Custom") await dlssService.SwapDlssCustomAsync(tc.DlssDetection.DlssdPath);
                    else await dlssService.SwapDlssdAsync(tc.DlssDetection.DlssdPath, version);
                    await Task.Run(() => tc.RefreshDlssVersions(dlssService)); // sync disk I/O — keep off UI thread
                    _window.DispatcherQueue?.TryEnqueue(() => BuildNvidiaProfileSection(tc, tc.GameName));
                },
                (preset) => { _ = Task.Run(() => presetService.SetRrPreset(capturedGameName, capturedInstallPath, preset)); PatchNvSummary(d => d with { RrPreset = preset }); },
                currentRenderScale: presetService.IsSupported && hasDlssd ? (dlssData?.RrRenderScale ?? 0u) : 0u,
                onRenderScaleSelected: (pct) => { _ = Task.Run(() => presetService.SetRrRenderScale(capturedGameName, capturedInstallPath, pct)); PatchNvSummary(d => d with { RrRenderScale = pct }); },
                originalVersion: card.DlssDetection?.OriginalDlssdVersion,
                driverOverrideActive: rrDriverOverride,
                onDriverOverrideToggled: presetService.IsSupported && hasDlssd ? async (enable) =>
                {
                    bool ok = await Task.Run(() => presetService.SetRrDriverOverride(capturedGameName, capturedInstallPath, enable));
                    if (ok)
                    {
                        var tc = FindCard(card, capturedName);
                        if (tc != null) tc.CachedRrDriverOverride = enable;
                        PatchNvSummary(d => d with { RrDriverOverride = enable });
                    }
                    return ok;
                } : null);
            Grid.SetColumn(rrCol, 2);
            dlssRowGrid.Children.Add(rrCol);
            _window.ViewModel.SetLastUiAction($"BuildNvidiaProfileBody:RR done({capturedGameName})");            dlssRowGrid.Children.Add(MakeDlssDivider(3));

            // FG column — no v1.x guard (FG can be updated from v1.0.0 to newer versions)
            bool fgEnabled = hasDlssg;
            bool fgDriverOverride = dlssData?.FgDriverOverride == true;
            var fgCol = BuildDlssColumn(N("Frame Generation"), fgEnabled, dlssService.DlssgVersions,
                card.DlssgInstalledVersion, DlssPresetService.FgPresets,
                presetService.IsSupported && fgEnabled ? (dlssData?.FgPreset ?? 0u) : 0u,
                async (version) =>
                {
                    var tc = FindCard(card, capturedName);
                    if (tc?.DlssDetection?.DlssgPath == null) return;
                    if (version.StartsWith("Default", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!dlssService.Restore(tc.DlssDetection.DlssgPath, tc.InstallPath))
                            await ShowDlssRestoreRefusedAsync(tc.DlssDetection.DlssgPath, tc.InstallPath);
                    }
                    else if (version == "Custom") await dlssService.SwapDlssCustomAsync(tc.DlssDetection.DlssgPath);
                    else await dlssService.SwapDlssgAsync(tc.DlssDetection.DlssgPath, version);
                    await Task.Run(() => tc.RefreshDlssVersions(dlssService)); // sync disk I/O — keep off UI thread
                    _window.DispatcherQueue?.TryEnqueue(() => BuildNvidiaProfileSection(tc, tc.GameName));
                },
                (preset) => { _ = Task.Run(() => presetService.SetFgPreset(capturedGameName, capturedInstallPath, preset)); PatchNvSummary(d => d with { FgPreset = preset }); },
                originalVersion: card.DlssDetection?.OriginalDlssgVersion,
                driverOverrideActive: fgDriverOverride,
                onDriverOverrideToggled: presetService.IsSupported && hasDlssg ? async (enable) =>
                {
                    bool ok = await Task.Run(() => presetService.SetFgDriverOverride(capturedGameName, capturedInstallPath, enable));
                    if (ok)
                    {
                        var tc = FindCard(card, capturedName);
                        if (tc != null) tc.CachedFgDriverOverride = enable;
                        PatchNvSummary(d => d with { FgDriverOverride = enable });
                    }
                    return ok;
                } : null);

            // Add Multi Frame Generation button to FG column
            fgCol.Children.Add(new TextBlock { Text = " ", FontSize = 10, Margin = new Thickness(0, 2, 0, 0) });
            var mfgBtn = new Button
            {
                Content = L("Multi Frame Gen"),
                FontSize = 11,
                Height = 32,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Background = UIFactory.Brush(ResourceKeys.AccentBlueBgBrush),
                Foreground = UIFactory.Brush(ResourceKeys.AccentBlueBrush),
                BorderBrush = UIFactory.Brush(ResourceKeys.AccentBlueBorderBrush),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                IsEnabled = fgEnabled && presetService.IsSupported,
                Opacity = (fgEnabled && presetService.IsSupported) ? 1.0 : 0.4,
            };
            ToolTipService.SetToolTip(mfgBtn, L("Configure NVIDIA Multi Frame Generation: mode, frame count multiplier, and dynamic target frame rate. Requires 50 Series GPU."));
            // Disabled buttons show no tooltip — when FG is present but NVAPI isn't available,
            // explain on the "Frame Generation" column label instead (a missing FG DLL is
            // already explained there by BuildDlssColumn).
            if (fgEnabled && !presetService.IsSupported
                && fgCol.Children.Count > 0 && fgCol.Children[0] is TextBlock fgLabel)
                ToolTipService.SetToolTip(fgLabel,
                    L("Multi Frame Gen needs access to NVIDIA driver settings, which isn't available on this PC."));
            mfgBtn.Click += (s, ev) => UIFactory.Safe(async () => {
                var xamlRoot = (s as FrameworkElement)?.XamlRoot ?? _window.Content.XamlRoot;
                await MfgDialog.ShowAsync(
                    presetService,
                    _window.ViewModel.Settings,
                    capturedName,
                    card.InstallPath ?? "",
                    xamlRoot,
                    () => _window.ViewModel.SaveSettingsPublic());
                // Rebuild panel so Restore All button reflects MFG changes
                var refreshCard = FindCard(card, capturedName);
                if (refreshCard != null)
                    _window.DispatcherQueue?.TryEnqueue(() => BuildOverridesPanel(refreshCard));
            });
            fgCol.Children.Add(mfgBtn);

            Grid.SetColumn(fgCol, 4);
            dlssRowGrid.Children.Add(fgCol);
            _window.ViewModel.SetLastUiAction($"BuildNvidiaProfileBody:FG done({capturedGameName})");            dlssRowGrid.Children.Add(MakeDlssDivider(5));

            // NR column — dev-only
            // hasDlssnr is a method parameter
            if (FeatureFlags.DlssNr)
            {
                // Expand the grid to 9 columns: SR, div, RR, div, FG, div, NR, div, SL
                // Recalculate column width for 5 equal columns + 4 dividers, 8 gaps of ColumnSpacing
                double dlssOverhead5 = (5 + 4 - 1) * DlssColSpacing + 4 * DlssDivW;
                double dlssColW5 = containerWidth > dlssOverhead5
                    ? (containerWidth - dlssOverhead5) / 5
                    : 128.0;
                // Resize all existing star columns to the new width
                foreach (var cd in dlssRowGrid.ColumnDefinitions)
                    if (cd.Width.Value > DlssDivW) cd.Width = new GridLength(dlssColW5);
                dlssRowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(DlssDivW) });
                dlssRowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(dlssColW5) });

                // Determine NR installed version — always read from disk for real-time accuracy,
                // falling back to the cached card property if the file can't be read.
                var nrDllPath = card.DlssDetection?.DlssnrPath;
                string? nrInstalledVersion;
                if (hasDlssnr && nrDllPath != null && File.Exists(nrDllPath))
                {
                    nrInstalledVersion = (card.DlssnrIsCustom)
                        ? "Custom"
                        : DlssStreamlineService.FormatVersion(dlssService.GetFileVersion(DlssNrCostScalerService.ResolveRealNrDllPath(nrDllPath)));
                }
                else
                {
                    nrInstalledVersion = (hasDlssnr && card.DlssnrIsCustom) ? "Custom" : card.DlssnrInstalledVersion;
                }

                bool nrDriverOverride = dlssData?.NrDriverOverride == true;
                var nrCol = BuildDlssColumn(N("Neural Rendering"), hasDlssnr, dlssService.DlssnrVersions,
                    nrInstalledVersion, DlssPresetService.NrPresets,
                    presetService.IsSupported && hasDlssnr ? (dlssData?.NrPreset ?? 0u) : 0u,
                    async (version) =>
                    {
                        var tc = FindCard(card, capturedName);
                        if (tc?.DlssDetection?.DlssnrPath == null) return; // no NR DLL in the game: the Neural Rendering section deploys it
                        if (version.StartsWith("Default", StringComparison.OrdinalIgnoreCase))
                        {
                            if (!dlssService.Restore(tc.DlssDetection.DlssnrPath, tc.InstallPath))
                            {
                                // Left alone for another component: keep the NR version choice and the custom marker
                                await ShowDlssRestoreRefusedAsync(tc.DlssDetection.DlssnrPath, tc.InstallPath);
                                _window.DispatcherQueue?.TryEnqueue(() => BuildNvidiaProfileSection(tc, tc.GameName));
                                return;
                            }
                            // Clean up custom marker on restore
                            try { File.Delete(tc.DlssDetection.DlssnrPath + ".rhi_custom"); } catch (Exception ex) { CrashReporter.Log($"[DetailPanelBuilder.BuildNvidiaProfileBody] Failed to delete .rhi_custom marker — {ex.Message}"); }
                        }
                        else if (version == "Custom")
                            await dlssService.SwapDlssCustomAsync(tc.DlssDetection.DlssnrPath);
                        else
                        {
                            await dlssService.SwapDlssnrAsync(tc.DlssDetection.DlssnrPath, version);
                            // Clean up custom marker when switching to a managed version
                            try { File.Delete(tc.DlssDetection.DlssnrPath + ".rhi_custom"); } catch (Exception ex) { CrashReporter.Log($"[DetailPanelBuilder.BuildNvidiaProfileBody] Failed to delete .rhi_custom marker — {ex.Message}"); }
                        }
                        tc.RefreshDlssVersions(dlssService);
                        // Sync the NR section's persisted version selection to match what was just swapped,
                        // so both the DLSS/SL panel and NR section show the same version after a swap.
                        var syncedVersion = version.StartsWith("Default", StringComparison.OrdinalIgnoreCase) ? null : version;
                        _window.ViewModel.SetNrDllVersion(capturedName, syncedVersion, tc.Source ?? "");
                        _window.DispatcherQueue?.TryEnqueue(() =>
                        {
                            BuildNvidiaProfileSection(tc, tc.GameName);
                            // Also rebuild the NR section so its combo reflects the swap immediately
                            BuildOverridesPanel(tc);
                        });
                    },
                    (preset) => { _ = Task.Run(() => presetService.SetNrPreset(capturedGameName, capturedInstallPath, preset)); PatchNvSummary(d => d with { NrPreset = preset }); },
                    originalVersion: card.DlssDetection?.OriginalDlssnrVersion,
                    driverOverrideActive: nrDriverOverride);

                Grid.SetColumn(nrCol, 8);
                dlssRowGrid.Children.Add(nrCol);
                _window.ViewModel.SetLastUiAction($"BuildNvidiaProfileBody:NR done({capturedGameName})");                dlssRowGrid.Children.Add(MakeDlssDivider(7));
            }

            // SL column (no preset)
            // Disable for Streamline v1.x (not compatible with v2.x+ versions in manifest)
            bool slEnabled = hasStreamline && !(card.StreamlineInstalledVersion?.StartsWith("1.") == true);
            // Check if custom Streamline marker exists — override version to "Custom"
            // Only show "Custom" if we can't read a real version from the DLL
            var slVersionFromDll = card.StreamlineInstalledVersion;
            var slInstalledVersion = (hasStreamline && card.StreamlineIsCustom
                && (string.IsNullOrEmpty(slVersionFromDll) || slVersionFromDll == "Unknown"))
                ? "Custom"
                : slVersionFromDll;
            var slCol = BuildDlssColumn("Streamline", slEnabled, dlssService.StreamlineVersions,
                slInstalledVersion, null, 0,
                async (version) =>
                {
                    var tc = FindCard(card, capturedName);
                    if (tc?.DlssDetection?.StreamlineFolder == null) return;
                    if (version.StartsWith("Default", StringComparison.OrdinalIgnoreCase))
                    {
                        if (dlssService.RestoreStreamline(tc.DlssDetection.StreamlineFolder, tc.InstallPath) > 0)
                            await ShowDlssSwapErrorAsync(L("Some Streamline files were left as they are because another RHI component placed or uses them. Uninstall that component to put the game's own files back."));
                    }
                    else if (version == "Custom") await dlssService.SwapStreamlineCustomAsync(tc.DlssDetection.StreamlineFolder);
                    else await dlssService.SwapStreamlineAsync(tc.DlssDetection.StreamlineFolder, version);
                    await Task.Run(() => tc.RefreshDlssVersions(dlssService)); // sync disk I/O — keep off UI thread
                    _window.DispatcherQueue?.TryEnqueue(() => BuildNvidiaProfileSection(tc, tc.GameName));
                },
                null,
                originalVersion: card.DlssDetection?.OriginalStreamlineVersion);

            int slColumn = 6; // after SR, RR, FG, MFG, NR and their spacers

            // Add Restore All button into the SL column (fills the preset slot)
            // Enabled when any backup exists OR any preset is non-default
            bool hasNonDefaultPreset = (presetService.IsSupported && hasDlss  && (dlssData?.SrPreset ?? 0u) != 0)
                || (presetService.IsSupported && hasDlssd && (dlssData?.RrPreset ?? 0u) != 0)
                || (presetService.IsSupported && hasDlssg && (dlssData?.FgPreset ?? 0u) != 0)
                || (FeatureFlags.DlssNr && presetService.IsSupported && card.HasDlssnr && (dlssData?.NrPreset ?? 0u) != 0)
                || (presetService.IsSupported && hasDlss  && (dlssData?.SrRenderScale ?? 0u) != 0)
                || (presetService.IsSupported && hasDlssd && (dlssData?.RrRenderScale ?? 0u) != 0)
                || (presetService.IsSupported && hasDlssg && (dlssData?.MfgMode ?? 0u) != 0)
                || (presetService.IsSupported && ((hasDlss && dlssData?.SrDriverOverride == true)
                    || (hasDlssd && dlssData?.RrDriverOverride == true)
                    || (hasDlssg && dlssData?.FgDriverOverride == true)
                    || (FeatureFlags.DlssNr && card.HasDlssnr && dlssData?.NrDriverOverride == true)));
            bool restoreEnabled = card.HasAnyDlssBackup || hasNonDefaultPreset;
            var dlssRestoreBtn = new Button
            {
                Content = L("Restore DLSS/SL"),
                FontSize = 11,
                Height = 32,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Background = restoreEnabled ? UIFactory.Brush(ResourceKeys.AccentBlueBgBrush) : UIFactory.Brush(ResourceKeys.SurfaceOverlayBrush),
                Foreground = restoreEnabled ? UIFactory.Brush(ResourceKeys.AccentBlueBrush) : UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
                BorderBrush = restoreEnabled ? UIFactory.Brush(ResourceKeys.AccentBlueBorderBrush) : UIFactory.Brush(ResourceKeys.BorderDefaultBrush),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                IsEnabled = restoreEnabled,
            };
            dlssRestoreBtn.Click += (s, ev) =>
            {
                var targetCard = FindCard(card, capturedName);
                if (targetCard?.DlssDetection != null)
                {
                    var tc = targetCard;
                    dlssService.RestoreAll(tc.DlssDetection, tc.InstallPath);
                    _ = Task.Run(() => presetService.ResetDlssOverrides(tc.GameName, tc.InstallPath ?? ""));
                    tc.RefreshDlssVersions(dlssService);
                    _window.DispatcherQueue?.TryEnqueue(() => BuildOverridesPanel(tc));
                }
            };
            // Add spacer label to align buttons with the Preset/RenderScale rows in other columns
            slCol.Children.Add(new TextBlock { Text = " ", FontSize = 10, Margin = new Thickness(0, 2, 0, 0) });

            // Quick Apply button (created below, added here after creation)
            // Spacer + Restore All (added after Quick Apply is created)
            var hasDefaults = HasDlssQuickApplyDefaults();

            var applyBtn = new Button
            {
                Content = L("Quick Apply"),
                FontSize = 11,
                Height = 32,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Background = hasDefaults ? UIFactory.Brush(ResourceKeys.AccentBlueBgBrush) : UIFactory.Brush(ResourceKeys.SurfaceOverlayBrush),
                Foreground = hasDefaults ? UIFactory.Brush(ResourceKeys.AccentBlueBrush) : UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
                BorderBrush = hasDefaults ? UIFactory.Brush(ResourceKeys.AccentBlueBorderBrush) : UIFactory.Brush(ResourceKeys.BorderDefaultBrush),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                IsEnabled = hasDefaults && card.HasAnyDlssStreamline,
            };
            ToolTipService.SetToolTip(applyBtn, L("Apply your configured DLSS/Streamline default versions, presets, and render scales to this game. Downloads versions on-demand if not cached."));
            applyBtn.Click += (s, ev) => UIFactory.Safe(async () =>
            {
                var targetCard = FindCard(card, capturedName);
                if (targetCard == null) return;
                await QuickApplyDlssAsync(targetCard);
            });

            // Add buttons to SL column: Quick Apply first, then spacer, then Restore All at bottom.
            // Each button sits in a transparent Border: WinUI shows no tooltip on a disabled
            // button, so the wrapper carries the "why is this disabled" tooltip instead.
            var applyWrap = new Border { Background = UIFactory.GetBrush("transparent"), Child = applyBtn };
            if (!applyBtn.IsEnabled)
                ToolTipService.SetToolTip(applyWrap, !hasDefaults
                    ? L("Set DLSS defaults in Settings › DLSS / Streamline to use Quick Apply.")
                    : L("This game has no DLSS or Streamline DLLs to apply defaults to."));
            var restoreWrap = new Border { Background = UIFactory.GetBrush("transparent"), Child = dlssRestoreBtn };
            if (!dlssRestoreBtn.IsEnabled)
                ToolTipService.SetToolTip(restoreWrap,
                    L("Nothing to restore: no DLLs have been swapped and no presets or overrides are set for this game."));
            slCol.Children.Add(applyWrap);
            slCol.Children.Add(new TextBlock { Text = " ", FontSize = 10, Margin = new Thickness(0, 2, 0, 0) });
            slCol.Children.Add(restoreWrap);

            // Override column opacity so buttons aren't dimmed by the SL column's 0.4 opacity.
            // Manually dim the SL label and version combo if Streamline isn't present.
            if ((hasDefaults || restoreEnabled) && !slEnabled)
            {
                slCol.Opacity = 1.0;
                // Dim the SL-specific children (label, version sub-label, combo, etc.) but not buttons
                foreach (var child in slCol.Children.OfType<UIElement>())
                {
                    if (child != applyWrap && child != restoreWrap)
                        child.Opacity = 0.4;
                }
            }
            ToolTipService.SetToolTip(dlssRestoreBtn, L("Restore all DLSS and Streamline DLLs to their original game versions and reset presets to Default."));

            Grid.SetColumn(slCol, slColumn);
            dlssRowGrid.Children.Add(slCol);
            _window.ViewModel.SetLastUiAction($"BuildNvidiaProfileBody:SL done({capturedGameName})");

            nvBody.Children.Add(dlssRowGrid);
        }

        CrashReporter.Log($"[BuildNvidiaProfileBody] DLSS grid built for '{card.GameName}'");

        UpdateNvSummary(card, dlssData, targetHeaderRow);
    }

    /// <summary>
    /// (Re)builds the DLSS / Streamline header summary (Classic's collapsed header, Tabs' At a glance
    /// and Spotlight's Tune tile). Called after the section builds and when a preset or render scale changes.
    /// </summary>
    private void UpdateNvSummary(GameCardViewModel card, DlssProfileData? dlssData, StackPanel? headerRow = null)
    {
        var targetHeader = headerRow ?? _nvHeaderRow;
        if (targetHeader != null)
        {
            while (targetHeader.Children.Count > 3)
                targetHeader.Children.RemoveAt(3);

            var nvSummaryEntries = new List<(string, string?)>();

            // Helper: format version + preset + render scale into one string
            static string FormatDlssEntry(string? version, uint preset, (string Name, uint Value)[] presets, uint renderScale)
            {
                var parts = new List<string>();
                if (!string.IsNullOrEmpty(version)) parts.Add(version!);
                if (preset != 0)
                {
                    var name = presets.FirstOrDefault(p => p.Value == preset).Name;
                    if (!string.IsNullOrEmpty(name))
                    {
                        // Show only the letter part — strip " - suffix" (e.g. "M - TF2" → "M")
                        var letter = name.Contains(" - ") ? name.Substring(0, name.IndexOf(" - ")).Trim() : name;
                        parts.Add(letter);
                    }
                }
                if (renderScale != 0) parts.Add($"{renderScale}%");
                return string.Join(" · ", parts);
            }

            if (card.HasDlss)
            {
                var val = card.CachedSrDriverOverride ? L("NV Override")
                    : FormatDlssEntry(card.DlssInstalledVersion, dlssData?.SrPreset ?? 0u, DlssPresetService.SrPresets, dlssData?.SrRenderScale ?? 0u);
                nvSummaryEntries.Add(("SR", val));
            }
            if (card.HasDlssd)
            {
                var val = card.CachedRrDriverOverride ? L("NV Override")
                    : FormatDlssEntry(card.DlssdInstalledVersion, dlssData?.RrPreset ?? 0u, DlssPresetService.RrPresets, dlssData?.RrRenderScale ?? 0u);
                nvSummaryEntries.Add(("RR", val));
            }
            if (card.HasDlssg)
            {
                var val = card.CachedFgDriverOverride ? L("NV Override")
                    : FormatDlssEntry(card.DlssgInstalledVersion, dlssData?.FgPreset ?? 0u, DlssPresetService.FgPresets, 0u);
                nvSummaryEntries.Add(("FG", val));
            }
            if (FeatureFlags.DlssNr && card.HasDlssnr)
            {
                var val = card.CachedNrDriverOverride ? L("NV Override")
                    : FormatDlssEntry(card.DlssnrInstalledVersion, dlssData?.NrPreset ?? 0u, DlssPresetService.NrPresets, 0u);
                nvSummaryEntries.Add(("NR", val));
            }
            if (card.HasStreamline)
                nvSummaryEntries.Add(("SL", card.StreamlineInstalledVersion));

            var nvSummaryTip = L("SR = Super Resolution, RR = Ray Reconstruction, FG = Frame Generation, ")
                + (FeatureFlags.DlssNr && card.HasDlssnr ? L("NR = Neural Rendering, ") : "")
                + L("SL = Streamline.\nEach shows DLL version · preset · render scale.");
            if (nvSummaryEntries.Any(e => e.Item2 == L("NV Override")))
                nvSummaryTip += "\n" + L("NV Override = the NVIDIA driver supplies the DLL.");
            var nvSummaryTb = DetailPanelBuilder.MakeSectionSummaryInlines(nvSummaryEntries, nvSummaryTip);
            if (nvSummaryTb != null)
            {
                var nvCollapsed = Layout.IsCollapsed("NvidiaProfileDlss");
                nvSummaryTb.Visibility = nvCollapsed ? Visibility.Visible : Visibility.Collapsed;
                targetHeader.Children.Add(nvSummaryTb);
            }
            Layout.SummaryChanged(); // Tabs / Spotlight: refresh the tile
        }
    }

    internal bool HasDlssQuickApplyDefaults()
    {
        var s = _window.ViewModel.Settings;
        return !string.IsNullOrEmpty(s.DefaultDlssVersion)
            || !string.IsNullOrEmpty(s.DefaultDlssdVersion)
            || !string.IsNullOrEmpty(s.DefaultDlssgVersion)
            || !string.IsNullOrEmpty(s.DefaultStreamlineVersion)
            || s.DefaultSrPreset != 0
            || s.DefaultRrPreset != 0
            || s.DefaultFgPreset != 0
            || s.DefaultSrRenderScale != 0
            || s.DefaultRrRenderScale != 0
            || s.DefaultSrDriverOverride
            || s.DefaultRrDriverOverride
            || s.DefaultFgDriverOverride
            || (FeatureFlags.DlssNr && (!string.IsNullOrEmpty(s.DefaultDlssnrVersion) || s.DefaultNrPreset != 0));
    }

    /// <summary>
    /// Applies the user's configured DLSS / Streamline defaults (versions, driver overrides, presets, render scales)
    /// to <paramref name="targetCard"/>. Shared by the DLSS section's Quick Apply button and Spotlight's DLSS tile.
    /// </summary>
    internal async Task QuickApplyDlssAsync(GameCardViewModel targetCard)
    {
        if (targetCard.DlssDetection == null) return;

        var settings = _window.ViewModel.Settings;
        var svc = _dlssStreamlineService;
        var pSvc = _dlssPresetService;

        if (!await ConfirmVacAsync(targetCard, _window.Content?.XamlRoot)) return;

        bool srOverride = pSvc.IsSupported && targetCard.HasDlss && pSvc.IsSrDriverOverrideActive(targetCard.GameName, targetCard.InstallPath ?? "");
        bool rrOverride = pSvc.IsSupported && targetCard.HasDlssd && pSvc.IsRrDriverOverrideActive(targetCard.GameName, targetCard.InstallPath ?? "");
        bool fgOverride = pSvc.IsSupported && targetCard.HasDlssg && pSvc.IsFgDriverOverrideActive(targetCard.GameName, targetCard.InstallPath ?? "");
        bool srIsV1 = targetCard.DlssInstalledVersion?.StartsWith("1.") == true;
        bool rrIsV1 = targetCard.DlssdInstalledVersion?.StartsWith("1.") == true;
        bool slIsV1 = targetCard.StreamlineInstalledVersion?.StartsWith("1.") == true;
        var quickApplyPath = targetCard.InstallPath ?? "";

        if (pSvc.IsSupported && settings.DefaultSrDriverOverride && targetCard.HasDlss && !srIsV1)
        {
            if (pSvc.SetSrDriverOverride(targetCard.GameName, quickApplyPath, true))
                srOverride = targetCard.CachedSrDriverOverride = true;
            else
                CrashReporter.Log($"[DetailPanelBuilder.QuickApply] Failed to enable SR driver override for '{targetCard.GameName}'");
        }
        if (pSvc.IsSupported && settings.DefaultRrDriverOverride && targetCard.HasDlssd && !rrIsV1)
        {
            if (pSvc.SetRrDriverOverride(targetCard.GameName, quickApplyPath, true))
                rrOverride = targetCard.CachedRrDriverOverride = true;
            else
                CrashReporter.Log($"[DetailPanelBuilder.QuickApply] Failed to enable RR driver override for '{targetCard.GameName}'");
        }
        if (pSvc.IsSupported && settings.DefaultFgDriverOverride && targetCard.HasDlssg)
        {
            if (pSvc.SetFgDriverOverride(targetCard.GameName, quickApplyPath, true))
                fgOverride = targetCard.CachedFgDriverOverride = true;
            else
                CrashReporter.Log($"[DetailPanelBuilder.QuickApply] Failed to enable FG driver override for '{targetCard.GameName}'");
        }

        if (pSvc.IsSupported && !settings.DefaultSrDriverOverride && srOverride && targetCard.HasDlss && !srIsV1 && !string.IsNullOrEmpty(settings.DefaultDlssVersion))
        {
            if (pSvc.SetSrDriverOverride(targetCard.GameName, quickApplyPath, false))
                srOverride = targetCard.CachedSrDriverOverride = false;
            else
                CrashReporter.Log($"[DetailPanelBuilder.QuickApply] Failed to disable SR driver override for '{targetCard.GameName}'");
        }
        if (pSvc.IsSupported && !settings.DefaultRrDriverOverride && rrOverride && targetCard.HasDlssd && !rrIsV1 && !string.IsNullOrEmpty(settings.DefaultDlssdVersion))
        {
            if (pSvc.SetRrDriverOverride(targetCard.GameName, quickApplyPath, false))
                rrOverride = targetCard.CachedRrDriverOverride = false;
            else
                CrashReporter.Log($"[DetailPanelBuilder.QuickApply] Failed to disable RR driver override for '{targetCard.GameName}'");
        }
        if (pSvc.IsSupported && !settings.DefaultFgDriverOverride && fgOverride && targetCard.HasDlssg && !string.IsNullOrEmpty(settings.DefaultDlssgVersion))
        {
            if (pSvc.SetFgDriverOverride(targetCard.GameName, quickApplyPath, false))
                fgOverride = targetCard.CachedFgDriverOverride = false;
            else
                CrashReporter.Log($"[DetailPanelBuilder.QuickApply] Failed to disable FG driver override for '{targetCard.GameName}'");
        }

        try
        {
            if (!string.IsNullOrEmpty(settings.DefaultDlssVersion) && targetCard.HasDlss && targetCard.DlssDetection.DlssPath != null
                && !srIsV1 && !srOverride)
            {
                if (settings.DefaultDlssVersion.Equals("Custom", StringComparison.OrdinalIgnoreCase))
                    await svc.SwapDlssCustomAsync(targetCard.DlssDetection.DlssPath);
                else
                    await svc.SwapDlssAsync(targetCard.DlssDetection.DlssPath, settings.DefaultDlssVersion);
            }
            if (!string.IsNullOrEmpty(settings.DefaultDlssdVersion) && targetCard.HasDlssd && targetCard.DlssDetection.DlssdPath != null
                && !rrIsV1 && !rrOverride)
            {
                if (settings.DefaultDlssdVersion.Equals("Custom", StringComparison.OrdinalIgnoreCase))
                    await svc.SwapDlssCustomAsync(targetCard.DlssDetection.DlssdPath);
                else
                    await svc.SwapDlssdAsync(targetCard.DlssDetection.DlssdPath, settings.DefaultDlssdVersion);
            }
            if (!string.IsNullOrEmpty(settings.DefaultDlssgVersion) && targetCard.HasDlssg && targetCard.DlssDetection.DlssgPath != null
                && !fgOverride)
            {
                if (settings.DefaultDlssgVersion.Equals("Custom", StringComparison.OrdinalIgnoreCase))
                    await svc.SwapDlssCustomAsync(targetCard.DlssDetection.DlssgPath);
                else
                    await svc.SwapDlssgAsync(targetCard.DlssDetection.DlssgPath, settings.DefaultDlssgVersion);
            }
            if (!string.IsNullOrEmpty(settings.DefaultStreamlineVersion) && targetCard.HasStreamline && targetCard.DlssDetection.StreamlineFolder != null
                && !slIsV1)
            {
                if (settings.DefaultStreamlineVersion.Equals("Custom", StringComparison.OrdinalIgnoreCase))
                    await svc.SwapStreamlineCustomAsync(targetCard.DlssDetection.StreamlineFolder);
                else
                    await svc.SwapStreamlineAsync(targetCard.DlssDetection.StreamlineFolder, settings.DefaultStreamlineVersion);
            }
        }
        catch (DlssSwapException ex)
        {
            CrashReporter.Log($"[DetailPanelBuilder.QuickApply] DLL swap failed for '{targetCard.GameName}' — {ex.Message}");
            await ShowDlssSwapErrorAsync(ex.Message);
        }

        if (settings.DefaultSrPreset != 0 && targetCard.HasDlss && !srIsV1 && !pSvc.SetSrPreset(targetCard.GameName, quickApplyPath, settings.DefaultSrPreset))
            CrashReporter.Log($"[DetailPanelBuilder.QuickApply] Failed to set SR preset for '{targetCard.GameName}'");
        if (settings.DefaultRrPreset != 0 && targetCard.HasDlssd && !rrIsV1 && !pSvc.SetRrPreset(targetCard.GameName, quickApplyPath, settings.DefaultRrPreset))
            CrashReporter.Log($"[DetailPanelBuilder.QuickApply] Failed to set RR preset for '{targetCard.GameName}'");
        if (settings.DefaultFgPreset != 0 && targetCard.HasDlssg && !pSvc.SetFgPreset(targetCard.GameName, quickApplyPath, settings.DefaultFgPreset))
            CrashReporter.Log($"[DetailPanelBuilder.QuickApply] Failed to set FG preset for '{targetCard.GameName}'");

        if (FeatureFlags.DlssNr)
        {
            if (!string.IsNullOrEmpty(settings.DefaultDlssnrVersion) && targetCard.HasDlssnr && targetCard.DlssDetection?.DlssnrPath != null)
            {
                try
                {
                    await svc.SwapDlssnrAsync(targetCard.DlssDetection.DlssnrPath, settings.DefaultDlssnrVersion);
                }
                catch (DlssSwapException ex)
                {
                    CrashReporter.Log($"[DetailPanelBuilder.QuickApply] NR swap failed for '{targetCard.GameName}' — {ex.Message}");
                    await ShowDlssSwapErrorAsync(ex.Message);
                }
            }
            if (settings.DefaultNrPreset != 0 && targetCard.HasDlssnr && !pSvc.SetNrPreset(targetCard.GameName, quickApplyPath, settings.DefaultNrPreset))
                CrashReporter.Log($"[DetailPanelBuilder.QuickApply] Failed to set NR preset for '{targetCard.GameName}'");
        }

        if (settings.DefaultSrRenderScale != 0 && targetCard.HasDlss && !srIsV1 && !pSvc.SetSrRenderScale(targetCard.GameName, quickApplyPath, settings.DefaultSrRenderScale))
            CrashReporter.Log($"[DetailPanelBuilder.QuickApply] Failed to set SR render scale for '{targetCard.GameName}'");
        if (settings.DefaultRrRenderScale != 0 && targetCard.HasDlssd && !rrIsV1 && !pSvc.SetRrRenderScale(targetCard.GameName, quickApplyPath, settings.DefaultRrRenderScale))
            CrashReporter.Log($"[DetailPanelBuilder.QuickApply] Failed to set RR render scale for '{targetCard.GameName}'");

        targetCard.RefreshDlssVersions(svc);
        _window.DispatcherQueue?.TryEnqueue(() => BuildOverridesPanel(targetCard));
    }
}
