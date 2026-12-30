// DetailPanelBuilder.Overrides.DriverSettings.cs — Driver Settings section (independent panel).

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public partial class DetailPanelBuilder
{
    // Used by BuildNvidiaProfileBody to update the DLSS collapsed summary (still needed)
    private StackPanel? _nvHeaderRow;

    // Separate header row reference for the Driver Settings section summary
    private StackPanel? _driverHeaderRow;

    // Snapshot of all NVAPI values needed to build the driver profile section — fetched off the UI thread.
    private sealed record DriverProfileData(
        uint VSyncMode, uint? GlobalVSyncMode,
        uint VSyncTearControl,
        uint LowLatencyMode,
        uint SmoothMotionEnable,
        uint SmoothMotionApis,
        uint SmoothMotionFlipPacingFs,
        uint PowerManagementMode,
        bool PerGameGSyncEnabled,
        ulong ReBarSizeLimit,
        uint ReBarEnableMode,
        uint ReBarMode,
        ulong GlobalReBarSizeLimit,
        uint GlobalReBarEnableMode,
        uint? PerGameFpsLimit, uint GlobalFpsLimit,
        bool IsAdmin,
        int? LodBias = null, uint AnisoLevel = 0, uint? TextureQuality = null,
        int? GlobalLodBias = null, uint GlobalAnisoLevel = 0, uint? GlobalTextureQuality = null,
        uint? PerGameBackgroundFpsLimit = null, uint GlobalBackgroundFpsLimit = 0,
        uint? PerGameVulkanPresentMethod = null, uint GlobalVulkanPresentMethod = 0x00000002);

    private const string DriverSummaryTag = "DriverSummary";   // collapsed-only header summary

    /// <summary>
    /// Footer line under the driver settings: "Driver 617.42 · ✓ Running as admin — …".
    /// The driver version is shown here when expanded; when collapsed it's in the header summary.
    /// </summary>
    private TextBlock MakeDriverFooterText(bool elevated, Thickness margin)
    {
        var tb = new TextBlock
        {
            FontSize          = 10,
            TextWrapping      = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
            Margin            = margin,
        };
        var driverVer = _dlssPresetService.DriverVersionString;
        if (!string.IsNullOrEmpty(driverVer))
            tb.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run
            {
                Text       = L("Driver {0}", driverVer) + "  ·  ",
                Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush),
            });
        tb.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run
        {
            Text = elevated
                ? L("✓ Running as admin — all driver profile settings are writable.")
                : L("⚠ Admin rights required to write driver profile settings. Enable Admin Mode in Settings or restart as admin."),
            Foreground = UIFactory.Brush(elevated ? ResourceKeys.TextTertiaryBrush : ResourceKeys.AccentAmberDimBrush),
        });
        return tb;
    }

    private void BuildDriverProfileSection(GameCardViewModel card, string capturedName)
    {
        // ══════════════════════════════════════════════════════════════════════
        // Driver Settings — independent collapsible section
        // VSync, Low Latency, Smooth Motion, Power/G-Sync, ReBAR
        // ══════════════════════════════════════════════════════════════════════

        _window.NvidiaProfileDriverPanel.Children.Clear();
        _driverSummaryData = null;
        _driverUpdateSlot = null;
        _lastDriverUpdateState = null;

        const string driverSectionKey = "NvidiaProfileDriver";
        bool driverCollapsed = Layout.IsCollapsed(driverSectionKey);

        // Driver version goes in the collapsed summary, not the title, so the
        // title matches the other sections.
        var driverVer = _dlssPresetService.DriverVersionString;
        var driverHeaderText = L("Driver Settings");

        var driverArrow = new TextBlock
        {
            Text              = driverCollapsed ? "▶" : "▼",
            FontSize          = 10,
            Foreground        = UIFactory.Brush(ResourceKeys.TextTertiaryBrush),
            VerticalAlignment = VerticalAlignment.Center,
            Margin            = new Thickness(0, 0, 6, 0),
        };
        var driverTitle = new TextBlock
        {
            Text              = driverHeaderText,
            FontSize          = 13,
            FontWeight        = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground        = UIFactory.Brush(ResourceKeys.TextPrimaryBrush),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var driverHeaderRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 0 };
        ToolTipService.SetToolTip(driverArrow, SectionHeaderTooltip);
        ToolTipService.SetToolTip(driverTitle, SectionHeaderTooltip);
        driverHeaderRow.Children.Add(MakeDragHandle(_window.NvidiaProfileDriverContainer));
        driverHeaderRow.Children.Add(driverArrow);
        driverHeaderRow.Children.Add(driverTitle);
        _window.NvidiaProfileDriverPanel.Children.Add(driverHeaderRow);
        Layout.RegisterHeader(driverSectionKey, driverHeaderRow);

        var driverBody = new StackPanel { Spacing = 6, Visibility = driverCollapsed ? Visibility.Collapsed : Visibility.Visible };
        _window.NvidiaProfileDriverPanel.Children.Add(driverBody);

        driverHeaderRow.PointerEntered += (s, e) => driverTitle.Foreground = UIFactory.Brush(ResourceKeys.AccentTealBrush);
        driverHeaderRow.PointerExited  += (s, e) => driverTitle.Foreground = UIFactory.Brush(ResourceKeys.TextPrimaryBrush);
        var driverHandCursor  = HandCursor;
        var driverArrowCursor = ArrowCursor;
        var driverCursorProp  = DetailPanelBuilder.CursorProp;
        driverHeaderRow.PointerEntered += (s, e) => driverCursorProp?.SetValue(driverHeaderRow, driverHandCursor);
        driverHeaderRow.PointerExited  += (s, e) => driverCursorProp?.SetValue(driverHeaderRow, driverArrowCursor);

        driverHeaderRow.PointerPressed += (s, e) =>
        {
            bool nowCollapsed = driverBody.Visibility == Visibility.Visible;
            driverBody.Visibility = nowCollapsed ? Visibility.Collapsed : Visibility.Visible;
            driverArrow.Text = nowCollapsed ? "▶" : "▼";
            // Summary shows only while collapsed
            if (_driverHeaderRow != null)
                foreach (var child in _driverHeaderRow.Children)
                    if (child is TextBlock { Tag: DriverSummaryTag } tb)
                        tb.Visibility = nowCollapsed ? Visibility.Visible : Visibility.Collapsed;
            Layout.SetCollapsed(driverSectionKey, nowCollapsed);
        };

        _driverHeaderRow = driverHeaderRow;
        _driverFallbackVer = driverVer;
        _driverFallbackBody = driverBody;

        if (!_dlssPresetService.IsSupported)
        {
            // No profile data to read: the summary is just the driver version
            if (!string.IsNullOrEmpty(driverVer)
                && DetailPanelBuilder.MakeSectionSummaryInlines(new[] { (L("Driver"), (string?)DriverSummaryVersion(driverVer)) },
                    L("NVIDIA driver version.")) is { } verTb)
            {
                verTb.Tag = DriverSummaryTag;
                verTb.Visibility = driverCollapsed ? Visibility.Visible : Visibility.Collapsed;
                driverHeaderRow.Children.Add(verTb);
            }

            bool elevated = VulkanLayerService.IsRunningAsAdmin();
            driverBody.Children.Add(CreateDriverUpdateSlot());
            driverBody.Children.Add(MakeDriverFooterText(elevated, new Thickness(0, 4, 0, 0)));
            return;
        }

        var gameName    = card.GameName;
        var installPath = card.InstallPath ?? "";
        var gameSource  = card.Source ?? "";
        var targetCard  = card;
        var svc         = _dlssPresetService;

        // Dedicated container for the driver grid — swapped atomically by TryEnqueue
        var driverContainer = new StackPanel();
        driverBody.Children.Add(driverContainer);

        var scanToken = _panelScanCts.Token;
        _ = Task.Run(async () =>
        {
            if (_window.ViewModel.SelectedGame?.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase) != true
                || _window.ViewModel.SelectedGame?.Source != gameSource)
                return;

            CrashReporter.Log($"[BuildDriverProfileSection] Waiting for semaphore: '{gameName}'");
            try { await _panelScanSemaphore.WaitAsync(scanToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { CrashReporter.Log($"[BuildDriverProfileSection] Semaphore cancelled: '{gameName}'"); return; }
            CrashReporter.Log($"[BuildDriverProfileSection] Semaphore acquired, reading NVAPI: '{gameName}'");
            DriverProfileData? data = null;
            try
            {
                using var scanCts = new CancellationTokenSource(TimeSpan.FromSeconds(4));
                var scanCt = scanCts.Token;
                var nvapiTask = Task.Run(() =>
                {
                    svc.PrimeProfileCache(gameName, installPath, scanCt);
                    var b = svc.ReadGameDriverProfileBatch(gameName, installPath);
                    return new DriverProfileData(
                        VSyncMode:                 b.VSyncMode,
                        GlobalVSyncMode:           b.GlobalVSyncMode,
                        VSyncTearControl:          b.VSyncTearControl,
                        LowLatencyMode:            b.LowLatencyMode,
                        SmoothMotionEnable:        b.SmoothMotionEnable,
                        SmoothMotionApis:          b.SmoothMotionApis,
                        SmoothMotionFlipPacingFs:  b.SmoothMotionFlipPacingFs,
                        PowerManagementMode:       b.PowerManagementMode,
                        PerGameGSyncEnabled:       b.PerGameGSyncEnabled,
                        ReBarSizeLimit:            b.ReBarSizeLimit,
                        ReBarEnableMode:           b.ReBarEnableMode,
                        ReBarMode:                 b.ReBarMode,
                        GlobalReBarSizeLimit:      b.GlobalReBarSizeLimit,
                        GlobalReBarEnableMode:     b.GlobalReBarEnableMode,
                        PerGameFpsLimit:           b.PerGameFpsLimit,
                        GlobalFpsLimit:            b.GlobalFpsLimit,
                        IsAdmin:                   VulkanLayerService.IsRunningAsAdmin(),
                        LodBias:                   b.LodBias,
                        AnisoLevel:                b.AnisoLevel,
                        TextureQuality:            b.TextureQuality,
                        GlobalLodBias:             b.GlobalLodBias,
                        GlobalAnisoLevel:          b.GlobalAnisoLevel,
                        GlobalTextureQuality:      b.GlobalTextureQuality,
                        PerGameBackgroundFpsLimit: b.PerGameBackgroundFpsLimit,
                        GlobalBackgroundFpsLimit:  b.GlobalBackgroundFpsLimit,
                        PerGameVulkanPresentMethod: b.PerGameVulkanPresentMethod,
                        GlobalVulkanPresentMethod: b.GlobalVulkanPresentMethod);
                }, scanCt);
                using var delayCts = new CancellationTokenSource();
                var delayTask = Task.Delay(5000, delayCts.Token);
                var completed = await Task.WhenAny(nvapiTask, delayTask).ConfigureAwait(false);
                delayCts.Cancel();
                if (completed == nvapiTask)
                    data = await nvapiTask.ConfigureAwait(false);
                else
                    CrashReporter.Log($"[BuildDriverProfileSection] NVAPI reads timed out for '{gameName}' — using defaults");
            }
            finally
            {
                CrashReporter.Log($"[BuildDriverProfileSection] Semaphore releasing: '{gameName}'");
                _panelScanSemaphore.Release();
            }

            _window.DispatcherQueue?.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (scanToken.IsCancellationRequested) return;
                if (_window.SettingsPanel.Visibility == Microsoft.UI.Xaml.Visibility.Visible)
                {
                    _window.MarkLayoutRebuildPending();
                    CrashReporter.Log($"[BuildDriverProfileSectionWithData] Skipped AddToTree for '{gameName}' — Settings panel is open (rebuild deferred)");
                    return;
                }
                if (DialogService.IsDialogOpen)
                {
                    CrashReporter.Log($"[BuildDriverProfileSectionWithData] Skipped AddToTree for '{gameName}' — dialog is open");
                    RebuildDriverProfileAfterDialog(targetCard, scanToken);
                    return;
                }
                var currentCard = _window.ViewModel.SelectedGame;
                if (currentCard == null || !currentCard.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase)
                    || currentCard.Source != gameSource)
                    return;

                _window.ViewModel.SetLastUiAction($"BuildDriverProfileSectionWithData({gameName})");
                var sw = System.Diagnostics.Stopwatch.StartNew();
                if (data == null) return;
                var availW = driverContainer.ActualWidth > 0 ? driverContainer.ActualWidth : _window.NvidiaProfileDriverPanel.ActualWidth;
                var tempDriver = new StackPanel();
                BuildDriverProfileSectionWithData(targetCard, capturedName, svc, tempDriver, data, availW);
                sw.Stop();
                if (sw.ElapsedMilliseconds > 50)
                    CrashReporter.Log($"[BuildDriverProfileSectionWithData] SLOW build: '{gameName}' took {sw.ElapsedMilliseconds}ms");
                _window.ViewModel.SetLastUiAction($"BuildDriverProfileSectionWithData:AddToTree({gameName})");
                var sw2 = System.Diagnostics.Stopwatch.StartNew();
                driverContainer.Children.Clear();
                driverContainer.Children.Add(tempDriver);
                sw2.Stop();
                if (sw2.ElapsedMilliseconds > 50)
                    CrashReporter.Log($"[BuildDriverProfileSectionWithData] SLOW AddToTree: '{gameName}' took {sw2.ElapsedMilliseconds}ms on UI thread");

                // Update collapsed summary — appended at index 3 of driverHeaderRow
                if (data != null)
                {
                    _driverSummaryData = data;
                    _driverSummaryVer = driverVer;
                    _driverSummaryBody = driverBody;
                    UpdateDriverSummary();
                }
            });
        });
    }

    // Last values shown in the Driver Settings summary, so a change made in the panel can update it
    private DriverProfileData? _driverSummaryData;
    private string? _driverSummaryVer;
    private StackPanel? _driverSummaryBody;

    /// <summary>Applies a setting change made in the panel to the summary values and redraws the summary.</summary>
    private void PatchDriverSummary(Func<DriverProfileData, DriverProfileData> change)
    {
        if (_driverSummaryData == null) return;
        _driverSummaryData = change(_driverSummaryData);
        UpdateDriverSummary();
    }

    /// <summary>
    /// (Re)builds the Driver Settings header summary from <see cref="_driverSummaryData"/>. The same
    /// summary feeds Classic's collapsed header, Tabs' At a glance and Spotlight's Tune tile.
    /// </summary>
    private void UpdateDriverSummary()
    {
        var data = _driverSummaryData;
        if (_driverHeaderRow == null) return;
        if (data == null)
        {
            if (string.IsNullOrEmpty(_driverFallbackVer)) return;
            try
            {
                for (int i = _driverHeaderRow.Children.Count - 1; i >= 3; i--)
                    if (_driverHeaderRow.Children[i] is TextBlock { Tag: DriverSummaryTag })
                        _driverHeaderRow.Children.RemoveAt(i);
                if (DetailPanelBuilder.MakeSectionSummaryInlines(
                        new[] { (L("Driver"), (string?)DriverSummaryVersion(_driverFallbackVer)) },
                        L("NVIDIA driver version.")) is { } verTb)
                {
                    verTb.Tag = DriverSummaryTag;
                    verTb.Visibility = _driverFallbackBody?.Visibility == Visibility.Collapsed ? Visibility.Visible : Visibility.Collapsed;
                    _driverHeaderRow.Children.Add(verTb);
                    Layout.SummaryChanged();
                }
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[DetailPanelBuilder.UpdateDriverSummary] {ex.Message}");
            }
            return;
        }
        try
        {
            for (int i = _driverHeaderRow.Children.Count - 1; i >= 3; i--)
                if (_driverHeaderRow.Children[i] is TextBlock { Tag: DriverSummaryTag })
                    _driverHeaderRow.Children.RemoveAt(i);

            var vsyncName = L(DlssPresetService.VSyncModeOptions
                .FirstOrDefault(o => o.Value == data.VSyncMode).Name ?? "Default");
            var smoothName = data.SmoothMotionEnable != 0 ? L("On") : null;
            // ReBarEnableMode: 0=Off, 1=Auto (default), 2=On
            var rebarName = data.ReBarEnableMode == 2 ? L("On")
                          : data.ReBarEnableMode == 0 ? L("Off")
                          : null; // Auto = default, omit from summary

            var summaryEntries = new System.Collections.Generic.List<(string, string?)>();
            if (!string.IsNullOrEmpty(_driverSummaryVer))
                summaryEntries.Add((L("Driver"), DriverSummaryVersion(_driverSummaryVer)));
            summaryEntries.Add((L("VSync"), vsyncName));
            if (smoothName != null)
                summaryEntries.Add((L("Smooth"), smoothName));
            if (rebarName != null)
                summaryEntries.Add((L("ReBAR"), rebarName));
            if (!data.PerGameGSyncEnabled)
                summaryEntries.Add((L("G-Sync"), L("Off")));
            if (data.PerGameFpsLimit is uint capFps)
                summaryEntries.Add((L("FPS Limit"), capFps == 0 ? L("Off") : $"{capFps}"));
            if (data.PerGameBackgroundFpsLimit is uint bgCapFps)
                summaryEntries.Add((L("BG FPS"), bgCapFps == 0 ? L("Off") : $"{bgCapFps}"));
            if (data.LodBias is int lod)
                summaryEntries.Add((L("LOD Bias"), DlssPresetService.FormatLodBias(lod)));
            if (data.AnisoLevel != 0)
                summaryEntries.Add((L("AF"), $"{data.AnisoLevel}x"));
            var summaryTb = DetailPanelBuilder.MakeSectionSummaryInlines(summaryEntries,
                L("NVIDIA driver version and this game's driver profile settings.\n"
                + "VSync is always shown. Smooth (Smooth Motion), ReBAR, G-Sync, FPS Limit, LOD Bias and AF (anisotropic filtering) appear only when they differ from the default."));
            if (summaryTb != null)
            {
                summaryTb.Tag = DriverSummaryTag;
                summaryTb.Visibility = _driverSummaryBody?.Visibility == Visibility.Collapsed ? Visibility.Visible : Visibility.Collapsed;
                _driverHeaderRow.Children.Add(summaryTb);
                Layout.SummaryChanged(); // Tabs / Spotlight: refresh the tile
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DetailPanelBuilder.UpdateDriverSummary] {ex.Message}");
        }
    }

    private bool _driverRebuildPending;

    private void RebuildDriverProfileAfterDialog(GameCardViewModel card, CancellationToken scanToken)
    {
        if (_driverRebuildPending) return;
        _driverRebuildPending = true;
        var lifetime = _window.LifetimeToken;
        _ = Task.Run(async () =>
        {
            try
            {
                while (DialogService.IsDialogOpen && !lifetime.IsCancellationRequested)
                    await Task.Delay(300, scanToken).ConfigureAwait(false);
                await Task.Delay(150, scanToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { _driverRebuildPending = false; return; }
            if (lifetime.IsCancellationRequested || scanToken.IsCancellationRequested) { _driverRebuildPending = false; return; }
            _window.DispatcherQueue?.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                _driverRebuildPending = false;
                if (scanToken.IsCancellationRequested || DialogService.IsDialogOpen) return;
                if (!ReferenceEquals(_window.ViewModel.SelectedGame, card)) return;
                CrashReporter.Log($"[DetailPanelBuilder.RebuildDriverProfileAfterDialog] Rebuilding for '{card.GameName}'");
                BuildDriverProfileSection(card, card.GameName);
            });
        });
    }

    private void BuildDriverProfileSectionWithData(GameCardViewModel card, string capturedName,
        DlssPresetService nvidiaPresetService, StackPanel? nvBody, DriverProfileData d,
        double containerWidth = 0)
    {
        // ══════════════════════════════════════════════════════════════════════
        // Driver Settings — VSync, Latency, Smooth Motion, Power/CPU, ReBAR
        // ══════════════════════════════════════════════════════════════════════
        if (nvidiaPresetService.IsSupported)
        {
            bool isAdmin = d.IsAdmin;

            var nvidiaGrid = new Grid { ColumnSpacing = 12, Opacity = isAdmin ? 1.0 : 0.4, IsHitTestVisible = isAdmin };
            // Use fixed-pixel column widths to avoid the WinUI infinite layout loop.
            // Star columns inside a StackPanel inside ScrollViewer cause an infinite measurement cycle.
            // We compute equal column widths from the container width: 5 columns + 4 x 1px dividers
            // (five across, like DLSS / Streamline).
            // Fall back to 200px per column if container width isn't available yet.
            const double DividerWidth = 1.0;
            const int DividerCount   = 4;
            const int ColCount       = 5;
            const double ColSpacing  = 12.0; // nvidiaGrid.ColumnSpacing
            // Total width consumed: ColumnSpacing between all 9 columns (8 gaps) + 4 divider columns
            double overhead = (ColCount + DividerCount - 1) * ColSpacing + DividerCount * DividerWidth;
            double colW = containerWidth > overhead
                ? (containerWidth - overhead) / ColCount
                : 200.0;

            nvidiaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(colW) });
            nvidiaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(DividerWidth) });
            nvidiaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(colW) });
            nvidiaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(DividerWidth) });
            nvidiaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(colW) });
            nvidiaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(DividerWidth) });
            nvidiaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(colW) });
            nvidiaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(DividerWidth) });
            nvidiaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(colW) });

            var installPathSafe = card.InstallPath ?? "";

            // ── Column 0: VSync ──
            var vsyncCol = new StackPanel { Spacing = 4 };
            var vsyncLabel = new TextBlock { Text = L("VSync and latency"), FontSize = 11, Foreground = UIFactory.Brush(ResourceKeys.TextPrimaryBrush) };
            ToolTipService.SetToolTip(vsyncLabel, L("Vertical Sync settings — controls how the driver synchronizes frame rendering with your display's refresh rate."));
            vsyncCol.Children.Add(vsyncLabel);

            // VSync Mode
            {
                vsyncCol.Children.Add(new TextBlock { Text = L("Mode"), FontSize = 10, Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush), Margin = new Thickness(0, 2, 0, 0) });
                var options = DlssPresetService.VSyncModeOptions;
                uint current = d.VSyncMode;
                var globalVSync = d.GlobalVSyncMode;

                var itemsList = new List<string>();
                if (globalVSync.HasValue)
                {
                    var globalName = L(options.FirstOrDefault(o => o.Value == globalVSync.Value).Name ?? "App Controlled");
                    itemsList.Add(L("Global ({0})", globalName));
                }
                itemsList.AddRange(options.Select(o => L(o.Name)));
                var items = itemsList.ToArray();

                // Determine selected index
                int idx;
                if (globalVSync.HasValue)
                {
                    bool perGameMatchesGlobal = current == globalVSync.Value;
                    var perGameIdx = Array.FindIndex(options, o => o.Value == current);
                    idx = perGameMatchesGlobal ? 0 : (perGameIdx >= 0 ? perGameIdx + 1 : 0);
                }
                else
                {
                    idx = Array.FindIndex(options, o => o.Value == current);
                    if (idx < 0) idx = 0;
                }

                var combo = new ComboBox
                {
                    ItemsSource = items,
                    SelectedIndex = idx,
                    FontSize = 11,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    CornerRadius = new CornerRadius(6),
                    MaxDropDownHeight = 300,
                };
                ToolTipService.SetToolTip(combo, globalVSync.HasValue
                    ? L("Global = inherit from global setting. App Controlled: let the game decide. Force Off: disables VSync. Force On: locks to refresh rate. Fast Sync: renders freely, displays latest complete frame.")
                    : L("VSync Mode — App Controlled: let the game decide. Force Off: disables VSync entirely. Force On: locks to refresh rate. Fast Sync: renders freely, displays latest complete frame."));
                var init = true;
                combo.SelectionChanged += (s, ev) =>
                {
                    if (init) return;
                    int i = combo.SelectedIndex;
                    if (i < 0 || i >= items.Length) return;
                    if (globalVSync.HasValue && i == 0) // the "Global (...)" item
                    {
                        // Inherit from global — remove the game's own value
                        var valueToWrite = globalVSync ?? options[0].Value;
                        _ = Task.Run(() => nvidiaPresetService.ClearOwnSettings(capturedName, installPathSafe, DlssPresetService.OwnSettingIds.VSync));
                        PatchDriverSummary(d => d with { VSyncMode = valueToWrite });
                    }
                    else
                    {
                        int optIdx = globalVSync.HasValue ? i - 1 : i;
                        if (optIdx >= 0 && optIdx < options.Length)
                        {
                            var valueToWrite = options[optIdx].Value;
                            _ = Task.Run(() => nvidiaPresetService.SetVSyncMode(capturedName, installPathSafe, valueToWrite));
                            PatchDriverSummary(d => d with { VSyncMode = valueToWrite });
                        }
                    }
                };
                vsyncCol.Children.Add(combo);
                init = false;
            }

            // VSync Tear Control
            {
                vsyncCol.Children.Add(new TextBlock { Text = L("Tear Control"), FontSize = 10, Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush), Margin = new Thickness(0, 2, 0, 0) });
                var options = DlssPresetService.VSyncTearControlOptions;
                uint current = d.VSyncTearControl;
                var items = options.Select(o => L(o.Name)).ToArray();
                int idx = Array.FindIndex(options, o => o.Value == current);
                if (idx < 0) idx = 0;
                var combo = new ComboBox
                {
                    ItemsSource = items,
                    SelectedIndex = idx,
                    FontSize = 11,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    CornerRadius = new CornerRadius(6),
                    MaxDropDownHeight = 300,
                };
                ToolTipService.SetToolTip(combo, L("VSync Tear Control — Standard: normal VSync behavior. Adaptive: VSync on when FPS ≥ refresh rate, off when below (reduces stuttering at low FPS)."));
                var init = true;
                combo.SelectionChanged += (s, ev) =>
                {
                    if (init) return;
                    int i = combo.SelectedIndex;
                    if (i < 0 || i >= options.Length) return;
                    var valueToWrite = options[i].Value;
                    _ = Task.Run(() => nvidiaPresetService.SetVSyncTearControl(capturedName, installPathSafe, valueToWrite));
                };
                vsyncCol.Children.Add(combo);
                init = false;
            }

            // Low Latency Mode (in VSync column)
            {
                var lowLatencyLabel = new TextBlock { Text = L("Low Latency"), FontSize = 10, Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush), Margin = new Thickness(0, 2, 0, 0) };
                vsyncCol.Children.Add(lowLatencyLabel);
                var options = DlssPresetService.LowLatencyModeOptions;
                uint current = d.LowLatencyMode;
                var items = options.Select(o => L(o.Name)).ToArray();
                int idx = Array.FindIndex(options, o => o.Value == current);
                if (idx < 0) idx = 0;
                // Locked to Ultra while Smooth Motion is enabled — must turn off Smooth Motion first
                bool smoothOn = d.SmoothMotionEnable != 0;
                bool latencyLocked = smoothOn;
                // The combo is disabled while locked and disabled controls show no tooltip,
                // so the reason goes on the visible label above it.
                if (latencyLocked)
                    ToolTipService.SetToolTip(lowLatencyLabel,
                        L("Low Latency is locked to Ultra while Smooth Motion is on. Turn Smooth Motion Off to change this."));
                var combo2 = new ComboBox
                {
                    ItemsSource = items,
                    SelectedIndex = idx,
                    FontSize = 11,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    CornerRadius = new CornerRadius(6),
                    MaxDropDownHeight = 300,
                    IsEnabled = !latencyLocked,
                    Opacity = latencyLocked ? 0.4 : 1.0,
                };
                ToolTipService.SetToolTip(combo2, latencyLocked
                    ? L("Low Latency is locked to Ultra while Smooth Motion is enabled. Turn off Smooth Motion to change this setting.")
                    : L("Low Latency Mode — Off: game controls frame queue. On: limits pre-rendered frames to 1 (lower latency). Ultra: just-in-time frame submission (lowest latency, may reduce FPS slightly)."));
                var init2 = true;
                combo2.SelectionChanged += (s, ev) =>
                {
                    if (init2) return;
                    int i = combo2.SelectedIndex;
                    if (i < 0 || i >= options.Length) return;
                    var valueToWrite = options[i].Value;
                    _ = Task.Run(() => nvidiaPresetService.SetLowLatencyMode(capturedName, installPathSafe, valueToWrite));
                };
                vsyncCol.Children.Add(combo2);
                init2 = false;
            }

            Grid.SetColumn(vsyncCol, 0);
            nvidiaGrid.Children.Add(vsyncCol);
            nvidiaGrid.Children.Add(MakeDlssDivider(1));
            _window.ViewModel.SetLastUiAction($"BuildDriverProfileSectionWithData:VSync done({capturedName})");

            // ── Column 4: Smooth Motion ──
            var smoothCol = new StackPanel { Spacing = 4 };
            var smoothLabel = new TextBlock { Text = L("Smooth Motion"), FontSize = 11, Foreground = UIFactory.Brush(ResourceKeys.TextPrimaryBrush) };
            ToolTipService.SetToolTip(smoothLabel, L("NVIDIA Smooth Motion — driver-level frame generation. Adds interpolated frames for smoother visuals. RTX 40 Series+ required."));
            smoothCol.Children.Add(smoothLabel);

            // Enable
            bool smoothMotionEnabled;
            {
                smoothCol.Children.Add(new TextBlock { Text = L("Enable"), FontSize = 10, Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush), Margin = new Thickness(0, 2, 0, 0) });
                var options = DlssPresetService.SmoothMotionEnableOptions;
                uint current = d.SmoothMotionEnable;
                smoothMotionEnabled = current != 0;
                var items = options.Select(o => L(o.Name)).ToArray();
                int idx = Array.FindIndex(options, o => o.Value == current);
                if (idx < 0) idx = 0;
                var combo = new ComboBox
                {
                    ItemsSource = items,
                    SelectedIndex = idx,
                    FontSize = 11,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    CornerRadius = new CornerRadius(6),
                    MaxDropDownHeight = 300,
                };
                ToolTipService.SetToolTip(combo, L("Smooth Motion Enable — Off: disabled. On: enables driver-level frame generation (RTX 40 Series+ only)."));
                var init = true;
                combo.SelectionChanged += (s, ev) =>
                {
                    if (init) return;
                    int i = combo.SelectedIndex;
                    if (i < 0 || i >= options.Length) return;
                    var selectedValue = options[i].Value;
                    bool enabling = selectedValue != 0;
                    PatchDriverSummary(d => d with { SmoothMotionEnable = selectedValue });
                    const uint LowLatencyOff   = 0x00000000;
                    const uint LowLatencyUltra = 0x00000002;
                    _ = Task.Run(() =>
                    {
                        nvidiaPresetService.SetSmoothMotionEnable(capturedName, installPathSafe, selectedValue);
                        // Cascade: set APIs to All when enabling, None when disabling
                        nvidiaPresetService.SetSmoothMotionApis(capturedName, installPathSafe, enabling ? 0x00000007u : 0x00000000u);
                        // Cascade Low Latency: Ultra when enabling, restore previous value when disabling
                        uint? savedLatency = null;
                        if (enabling)
                        {
                            uint prevLatency = nvidiaPresetService.GetLowLatencyMode(capturedName, installPathSafe);
                            savedLatency = prevLatency != LowLatencyUltra ? prevLatency : (uint?)null;
                            nvidiaPresetService.SetLowLatencyMode(capturedName, installPathSafe, LowLatencyUltra);
                        }
                        else
                        {
                            uint restoreValue = card.PreSmoothMotionLowLatency ?? LowLatencyOff;
                            nvidiaPresetService.SetLowLatencyMode(capturedName, installPathSafe, restoreValue);
                        }
                        // Marshal card state mutation back to UI thread
                        _window.DispatcherQueue?.TryEnqueue(() =>
                        {
                            card.PreSmoothMotionLowLatency = enabling ? savedLatency : null;
                        });
                    });
                    // Rebuild only the driver profile section — Smooth Motion affects the Low Latency
                    // row's enabled state and the APIs combo. Rebuilding the full panel is unnecessary.
                    _window.DispatcherQueue?.TryEnqueue(() => BuildDriverProfileSection(card, card.GameName));
                };
                smoothCol.Children.Add(combo);
                init = false;
            }

            // APIs
            {
                var apisLabel = new TextBlock { Text = L("Allowed APIs"), FontSize = 10, Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush), Margin = new Thickness(0, 2, 0, 0) };
                if (!smoothMotionEnabled)
                    ToolTipService.SetToolTip(apisLabel, L("Turn Smooth Motion On to change this."));
                smoothCol.Children.Add(apisLabel);
                var options = DlssPresetService.SmoothMotionApisOptions;
                uint current = d.SmoothMotionApis;
                var items = options.Select(o => L(o.Name)).ToArray();
                int idx = Array.FindIndex(options, o => o.Value == current);
                if (idx < 0) idx = 0;
                var combo = new ComboBox
                {
                    ItemsSource = items,
                    SelectedIndex = idx,
                    FontSize = 11,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    CornerRadius = new CornerRadius(6),
                    MaxDropDownHeight = 300,
                    IsEnabled = smoothMotionEnabled,
                    Opacity = smoothMotionEnabled ? 1.0 : 0.4,
                };
                ToolTipService.SetToolTip(combo, L("Smooth Motion APIs — which graphics APIs Smooth Motion is allowed to hook. None = disabled for all APIs."));
                var init = true;
                combo.SelectionChanged += (s, ev) =>
                {
                    if (init) return;
                    int i = combo.SelectedIndex;
                    if (i < 0 || i >= options.Length) return;
                    var valueToWrite = options[i].Value;
                    _ = Task.Run(() => nvidiaPresetService.SetSmoothMotionApis(capturedName, installPathSafe, valueToWrite));
                };
                smoothCol.Children.Add(combo);
                init = false;
            }

            // Flip Pacing (combined — sets both Fullscreen and Windowed together)
            {
                var flipPacingLabel = new TextBlock { Text = L("Flip Pacing"), FontSize = 10, Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush), Margin = new Thickness(0, 2, 0, 0) };
                if (!smoothMotionEnabled)
                    ToolTipService.SetToolTip(flipPacingLabel, L("Turn Smooth Motion On to change this."));
                smoothCol.Children.Add(flipPacingLabel);
                var options = DlssPresetService.SmoothMotionFlipPacingFsOptions;
                uint current = d.SmoothMotionFlipPacingFs;
                var items = options.Select(o => L(o.Name)).ToArray();
                int idx = Array.FindIndex(options, o => o.Value == current);
                if (idx < 0) idx = 0;
                var combo = new ComboBox
                {
                    ItemsSource = items,
                    SelectedIndex = idx,
                    FontSize = 11,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    CornerRadius = new CornerRadius(6),
                    MaxDropDownHeight = 300,
                    IsEnabled = smoothMotionEnabled,
                    Opacity = smoothMotionEnabled ? 1.0 : 0.4,
                };
                ToolTipService.SetToolTip(combo, L("Flip Pacing — Off: prioritize lower latency. On: prioritize smoother frame pacing. Sets both fullscreen and windowed modes together."));
                var init = true;
                combo.SelectionChanged += (s, ev) =>
                {
                    if (init) return;
                    int i = combo.SelectedIndex;
                    if (i < 0 || i >= options.Length) return;
                    var fsValue = options[i].Value;
                    // Also set windowed pacing to the same value (use 0x00000001 for "On" instead of 0xFFFFFFFF)
                    var winValue = fsValue == 0xFFFFFFFF ? 0x00000001u : fsValue;
                    _ = Task.Run(() =>
                    {
                        nvidiaPresetService.SetSmoothMotionFlipPacingFs(capturedName, installPathSafe, fsValue);
                        nvidiaPresetService.SetSmoothMotionFlipPacingWin(capturedName, installPathSafe, winValue);
                    });
                };
                smoothCol.Children.Add(combo);
                init = false;
            }

            Grid.SetColumn(smoothCol, 4);
            nvidiaGrid.Children.Add(smoothCol);
            nvidiaGrid.Children.Add(MakeDlssDivider(5));
            _window.ViewModel.SetLastUiAction($"BuildDriverProfileSectionWithData:SmoothMotion done({capturedName})");

            // ── Column 6: Other (Power, G-Sync, FPS Limit) ──
            var powerCol = new StackPanel { Spacing = 4 };
            var powerLabel = new TextBlock { Text = L("Power, G-Sync and FPS"), FontSize = 11, Foreground = UIFactory.Brush(ResourceKeys.TextPrimaryBrush) };
            ToolTipService.SetToolTip(powerLabel, L("Power management, G-Sync control and the driver frame rate limit for this game."));
            powerCol.Children.Add(powerLabel);

            // Power Management Mode
            {
                powerCol.Children.Add(new TextBlock { Text = L("Power Mode"), FontSize = 10, Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush), Margin = new Thickness(0, 2, 0, 0) });
                var options = DlssPresetService.PowerManagementOptions;
                uint current = d.PowerManagementMode;
                var items = options.Select(o => L(o.Name)).ToArray();
                int idx = Array.FindIndex(options, o => o.Value == current);
                if (idx < 0) idx = 0;
                var combo = new ComboBox
                {
                    ItemsSource = items,
                    SelectedIndex = idx,
                    FontSize = 11,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    CornerRadius = new CornerRadius(6),
                    MaxDropDownHeight = 300,
                };
                ToolTipService.SetToolTip(combo, L("Power Management — Adaptive: GPU clocks down at idle. Maximum: locks GPU to highest clocks. Optimal: balanced (NVIDIA recommended)."));
                var init = true;
                combo.SelectionChanged += (s, ev) =>
                {
                    if (init) return;
                    int i = combo.SelectedIndex;
                    if (i < 0 || i >= options.Length) return;
                    var valueToWrite = options[i].Value;
                    _ = Task.Run(() => nvidiaPresetService.SetPowerManagementMode(capturedName, installPathSafe, valueToWrite));
                };
                powerCol.Children.Add(combo);
                init = false;
            }

            // G-Sync per-game toggle
            {
                powerCol.Children.Add(new TextBlock { Text = L("G-Sync"), FontSize = 10, Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush), Margin = new Thickness(0, 2, 0, 0) });
                bool gsyncEnabled = d.PerGameGSyncEnabled;
                var gsyncCombo = new ComboBox
                {
                    ItemsSource = new[] { L("Enabled"), L("Disabled") },
                    SelectedIndex = gsyncEnabled ? 0 : 1,
                    FontSize = 11,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    CornerRadius = new CornerRadius(6),
                    MaxDropDownHeight = 300,
                };
                ToolTipService.SetToolTip(gsyncCombo, L("Per-game G-Sync control. Disabled forces G-Sync off for this game regardless of global setting."));
                var gsyncInit = true;
                gsyncCombo.SelectionChanged += (s, ev) =>
                {
                    if (gsyncInit) return;
                    bool enabled = gsyncCombo.SelectedIndex == 0;
                    _ = Task.Run(() => nvidiaPresetService.SetPerGameGSyncEnabled(capturedName, installPathSafe, enabled));
                    if (_driverSummaryData != null)
                    {
                        _driverSummaryData = _driverSummaryData with { PerGameGSyncEnabled = enabled };
                        UpdateDriverSummary();
                    }
                };
                powerCol.Children.Add(gsyncCombo);
                gsyncInit = false;
            }

            // Per-game FPS limit (FPS Limiter V3). "Global" removes the game's own value so it follows the Settings page limit.
            {
                powerCol.Children.Add(new TextBlock { Text = L("FPS Limit"), FontSize = 10, Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush), Margin = new Thickness(0, 2, 0, 0) });
                var presets = DlssPresetService.FpsLimiterPresets;
                var globalFps = d.GlobalFpsLimit;
                var globalItem = globalFps == 0 ? L("Global (Off)") : L("Global ({0} FPS)", globalFps);

                // Builds the item list; a custom per-game value gets its own entry just above "Custom..."
                (string[] Items, int Index) BuildFpsItems(uint? perGame)
                {
                    var list = new List<string> { globalItem };
                    list.AddRange(presets.Select(o => L(o.Name)));
                    if (perGame == null) return (list.ToArray(), 0);
                    int presetIdx = Array.FindIndex(presets, o => o.Value == perGame.Value && o.Value != uint.MaxValue);
                    if (presetIdx >= 0) return (list.ToArray(), presetIdx + 1);
                    list.Insert(list.Count - 1, L("{0} FPS (Custom)", perGame.Value));
                    return (list.ToArray(), list.Count - 2);
                }

                uint? currentFps = d.PerGameFpsLimit;
                var (fpsItems, fpsIdx) = BuildFpsItems(currentFps);
                var fpsCombo = new ComboBox
                {
                    ItemsSource = fpsItems,
                    SelectedIndex = fpsIdx,
                    FontSize = 11,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    CornerRadius = new CornerRadius(6),
                    MaxDropDownHeight = 300,
                };
                bool hasFrameLimiter = card.UlStatus is GameStatus.Installed or GameStatus.UpdateAvailable
                                    || card.DcStatus is GameStatus.Installed or GameStatus.UpdateAvailable;
                var fpsTip = L("NVIDIA driver frame rate limit for this game only. Global follows the limit set on the Settings page. Off turns the driver limit off for this game even when a global limit is set.");
                if (hasFrameLimiter)
                    fpsTip += "\n\n" + L("ReLimiter or Display Commander is installed for this game, so RHI set the driver limit to Off. Using both limiters at once can cause stutter.");
                ToolTipService.SetToolTip(fpsCombo, fpsTip);

                var fpsInit = true;
                fpsCombo.SelectionChanged += (s, ev) => UIFactory.Safe(async () => {
                    if (fpsInit) return;
                    try
                    {
                        var items = (string[])fpsCombo.ItemsSource;
                        int i = fpsCombo.SelectedIndex;
                        if (i < 0 || i >= items.Length) return;
                        var selected = items[i];

                        if (i == 0)
                        {
                            currentFps = null;
                            _ = Task.Run(() => nvidiaPresetService.ClearPerGameFpsLimit(capturedName, installPathSafe));
                            PatchDriverSummary(d => d with { PerGameFpsLimit = null });
                            return;
                        }
                        // Items show the preset names translated; the existing custom value
                        // ("{0} FPS (Custom)") matches none of them, so re-selecting it changes nothing
                        int presetIdx = Array.FindIndex(presets, o => L(o.Name) == selected);
                        if (presetIdx < 0) return;
                        if (presets[presetIdx].Value != uint.MaxValue)
                        {
                            var value = presets[presetIdx].Value;
                            currentFps = value;
                            _ = Task.Run(() => nvidiaPresetService.SetPerGameFpsLimit(capturedName, installPathSafe, value));
                            PatchDriverSummary(d => d with { PerGameFpsLimit = value });
                            return;
                        }

                        // "Custom..." — ask for a value
                        var textBox = new TextBox { PlaceholderText = "20-1000", FontSize = 13 };
                        var dialog = new ContentDialog
                        {
                            Title = L("Custom FPS Limit"),
                            Content = textBox,
                            PrimaryButtonText = L("Set"),
                            CloseButtonText = L("Cancel"),
                            XamlRoot = fpsCombo.XamlRoot ?? _window.Content.XamlRoot,
                            RequestedTheme = ElementTheme.Dark,
                        };
                        var result = await DialogService.ShowSafeAsync(dialog);
                        uint? newFps = null;
                        if (result == ContentDialogResult.Primary && uint.TryParse(textBox.Text.Trim(), out var fps) && fps >= 20 && fps <= 1000)
                            newFps = fps;

                        if (newFps is uint chosen)
                        {
                            currentFps = chosen;
                            _ = Task.Run(() => nvidiaPresetService.SetPerGameFpsLimit(capturedName, installPathSafe, chosen));
                            PatchDriverSummary(d => d with { PerGameFpsLimit = chosen });
                        }
                        // Rebuild the list (adds the custom entry, or reverts the selection on cancel)
                        var (newItems, newIdx) = BuildFpsItems(currentFps);
                        fpsInit = true;
                        fpsCombo.ItemsSource = newItems;
                        fpsCombo.SelectedIndex = newIdx;
                        fpsInit = false;
                    }
                    catch (Exception ex)
                    {
                        fpsInit = false;
                        CrashReporter.Log($"[DetailPanelBuilder.FpsLimitCombo] Error for '{capturedName}' — {ex.Message}");
                    }
                });
                // Put the FPS Limit combo and the Background FPS cog side by side
                uint? currentBgFps = d.PerGameBackgroundFpsLimit;
                uint globalBgFps = d.GlobalBackgroundFpsLimit;

                string BgFpsTooltip(uint? perGame, uint globalVal) => perGame switch
                {
                    null => L("Background FPS Limit: Global ({0})", globalVal == 0 ? L("Off") : L("{0} FPS", globalVal)),
                    0    => L("Background FPS Limit: Off (game override)"),
                    var v => L("Background FPS Limit: {0} FPS (game override)", v),
                };

                var bgFpsCog = CogDialog.MakeCogButton(BgFpsTooltip(currentBgFps, globalBgFps));
                bgFpsCog.Height = 32;
                bgFpsCog.MinWidth = 32;
                bgFpsCog.Padding = new Thickness(6, 0, 6, 0);
                bgFpsCog.VerticalAlignment = VerticalAlignment.Stretch;
                if (currentBgFps.HasValue)
                    bgFpsCog.Foreground = UIFactory.Brush(ResourceKeys.AccentBlueBrush);

                bgFpsCog.Click += async (_, _) =>
                {
                    try
                    {
                        var xr = bgFpsCog.XamlRoot ?? _window.Content.XamlRoot;
                        if (xr == null) return;
                        await SettingsHandler.ShowBackgroundFpsDialogAsync(
                            xr,
                            nvidiaPresetService,
                            capturedName,
                            installPathSafe,
                            onChanged: newVal =>
                            {
                                currentBgFps = newVal;
                                globalBgFps = nvidiaPresetService.GetGlobalBackgroundFpsLimit();
                                ToolTipService.SetToolTip(bgFpsCog, BgFpsTooltip(currentBgFps, globalBgFps));
                                bgFpsCog.Foreground = UIFactory.Brush(currentBgFps.HasValue
                                    ? ResourceKeys.AccentBlueBrush
                                    : ResourceKeys.TextSecondaryBrush);
                                PatchDriverSummary(snap => snap with
                                {
                                    PerGameBackgroundFpsLimit = currentBgFps,
                                    GlobalBackgroundFpsLimit = globalBgFps,
                                });
                            });
                    }
                    catch (Exception ex)
                    {
                        CrashReporter.Log($"[DetailPanelBuilder.BackgroundFpsCog] Error for '{capturedName}' — {ex.Message}");
                    }
                };

                var fpsRow = new Grid { ColumnSpacing = 4 };
                fpsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                fpsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                Grid.SetColumn(fpsCombo, 0);
                Grid.SetColumn(bgFpsCog, 1);
                fpsRow.Children.Add(fpsCombo);
                fpsRow.Children.Add(bgFpsCog);
                powerCol.Children.Add(fpsRow);
                fpsInit = false;
            }

            // Vulkan/OpenGL Present Method (per-game override or follow Global) — only shown on Vulkan/OpenGL/DXVK games
            bool showPresentMethod = card.DxvkEnabled
                || card.GraphicsApi is GraphicsApiType.Vulkan or GraphicsApiType.OpenGL
                || card.DetectedApis.Contains(GraphicsApiType.Vulkan)
                || card.DetectedApis.Contains(GraphicsApiType.OpenGL);
            if (showPresentMethod)
            {
                powerCol.Children.Add(new TextBlock
                {
                    Text = L("Vulkan/OpenGL Present Method"),
                    FontSize = 10,
                    Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush),
                    Margin = new Thickness(0, 2, 0, 0),
                    TextWrapping = TextWrapping.Wrap,
                });
                var pmOpts = DlssPresetService.VulkanPresentMethodOptions;
                var globalPmName = pmOpts.FirstOrDefault(o => o.Value == d.GlobalVulkanPresentMethod).Name ?? "Auto";
                var pmItems = new List<string> { L("Global ({0})", L(globalPmName)) };
                pmItems.AddRange(pmOpts.Select(o => L(o.Name)));
                int pmIdx = d.PerGameVulkanPresentMethod is { } ownPm
                    ? Array.FindIndex(pmOpts, o => o.Value == ownPm) + 1
                    : 0;
                if (pmIdx < 0) pmIdx = 0;

                var pmCombo = new ComboBox
                {
                    ItemsSource = pmItems,
                    SelectedIndex = pmIdx,
                    FontSize = 11,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    CornerRadius = new CornerRadius(6),
                    MaxDropDownHeight = 300,
                };
                ToolTipService.SetToolTip(pmCombo, L("Controls how Vulkan and OpenGL games present frames on NVIDIA GPUs. Prefer layered on DXGI Swapchain lets fullscreen Vulkan/OpenGL games run borderless with Windows HDR and overlays without exclusive fullscreen issues. Auto is the driver default."));
                var pmInit = true;
                pmCombo.SelectionChanged += (s, ev) =>
                {
                    if (pmInit) return;
                    int i = pmCombo.SelectedIndex;
                    if (i == 0)
                    {
                        _ = Task.Run(() => nvidiaPresetService.ClearPerGameVulkanPresentMethod(capturedName, installPathSafe));
                        PatchDriverSummary(snap => snap with { PerGameVulkanPresentMethod = null });
                    }
                    else if (i >= 1 && i <= pmOpts.Length)
                    {
                        uint val = pmOpts[i - 1].Value;
                        _ = Task.Run(() => nvidiaPresetService.SetVulkanPresentMethod(capturedName, installPathSafe, val));
                        PatchDriverSummary(snap => snap with { PerGameVulkanPresentMethod = val });
                    }
                };
                powerCol.Children.Add(pmCombo);
                pmInit = false;
            }

            // Restore Profile Defaults button — sits in the footer row under this column
            var restoreProfileBtn = new Button
            {
                Content = L("Restore Defaults"),
                FontSize = 11,
                Height = 32,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Background = UIFactory.Brush(ResourceKeys.AccentBlueBgBrush),
                Foreground = UIFactory.Brush(ResourceKeys.AccentBlueBrush),
                BorderBrush = UIFactory.Brush(ResourceKeys.AccentBlueBorderBrush),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                IsEnabled = nvidiaPresetService.IsSupported,
            };
            ToolTipService.SetToolTip(restoreProfileBtn,
                L("Restore this game's NVIDIA driver profile to factory defaults. Removes all custom settings (presets, render scale, MFG, driver overrides). This action is irreversible."));
            restoreProfileBtn.Click += (s, ev) => UIFactory.Safe(async () => {
                var xamlRoot = (s as FrameworkElement)?.XamlRoot ?? _window.Content.XamlRoot;
                var warningDialog = new ContentDialog
                {
                    Title = L("Restore driver settings?"),
                    Content = new TextBlock
                    {
                        Text = L("This will restore driver settings for {0} back to the factory default and restore DLSS/Streamline DLLs to their original versions. This action is irreversible.", capturedName),
                        TextWrapping = TextWrapping.Wrap,
                        FontSize = 13,
                    },
                    PrimaryButtonText = L("Restore"),
                    CloseButtonText = L("Cancel"),
                    XamlRoot = xamlRoot,
                    RequestedTheme = ElementTheme.Dark,
                };

                var result = await DialogService.ShowSafeAsync(warningDialog);
                if (result != ContentDialogResult.Primary) return;

                var success = nvidiaPresetService.RestoreProfileDefaults(capturedName, installPathSafe);
                if (success)
                {
                    var refreshCard = FindCard(card, capturedName);
                    if (refreshCard != null)
                    {
                        // Also restore DLSS/Streamline DLLs to originals
                        if (refreshCard.DlssDetection != null)
                        {
                            var dlssSvc = _dlssStreamlineService;
                            try { dlssSvc.RestoreAll(refreshCard.DlssDetection, refreshCard.InstallPath); }
                            catch (DlssSwapException ex)
                            {
                                _window.ShowStatusBarMessage(L(ex.Message), TimeSpan.FromSeconds(10));
                                return;
                            }
                            refreshCard.RefreshDlssVersions(dlssSvc);
                        }
                        _window.DispatcherQueue?.TryEnqueue(() => BuildOverridesPanel(refreshCard));
                    }
                }
            });

            Grid.SetColumn(powerCol, 8); // last, after Texture Filtering
            nvidiaGrid.Children.Add(powerCol);
            _window.ViewModel.SetLastUiAction($"BuildDriverProfileSectionWithData:Power done({capturedName})");

            // ── Column 8: ReBAR ──
            var rebarCol = new StackPanel { Spacing = 4 };
            var rebarLabel = new TextBlock { Text = L("ReBAR"), FontSize = 11, Foreground = UIFactory.Brush(ResourceKeys.TextPrimaryBrush) };
            ToolTipService.SetToolTip(rebarLabel, L("Resizable BAR — allows the CPU to access full GPU VRAM at once. Can improve performance by 5-10% in some titles. RTX 30+ and BIOS support required."));
            rebarCol.Children.Add(rebarLabel);

            bool rebarEnabled = false; // set inside Enable block below
            ulong rebarSizeLimit = d.ReBarSizeLimit;

            // Enable — Auto / Off / On using new 0x000BFA21 setting; "(Default)" marks the one in Settings › Driver Defaults
            {
                rebarCol.Children.Add(new TextBlock { Text = L("Enable"), FontSize = 10, Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush), Margin = new Thickness(0, 2, 0, 0) });

                uint rebarEnableMode = d.ReBarEnableMode;
                // 0=Off→index 1, 1=Auto→index 0, 2=On→index 2
                int enableIdx = rebarEnableMode == 0 ? 1 : rebarEnableMode == 2 ? 2 : 0;

                uint globalEnable = d.GlobalReBarEnableMode;
                var rebarEnableCombo = new ComboBox
                {
                    ItemsSource = new[]
                    {
                        globalEnable is 0 or 2 ? L("Auto") : L("Auto (Default)"),
                        globalEnable == 0 ? L("Off (Default)") : L("Off"),
                        globalEnable == 2 ? L("On (Default)") : L("On"),
                    },
                    SelectedIndex = enableIdx,
                    FontSize = 11,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    CornerRadius = new CornerRadius(6),
                    MaxDropDownHeight = 300,
                };
                ToolTipService.SetToolTip(rebarEnableCombo, L("Auto = driver decides. On = force-enable ReBAR. Off = force-disable ReBAR."));
                var rebarComboInit = true;
                rebarEnableCombo.SelectionChanged += (s, ev) =>
                {
                    if (rebarComboInit) return;
                    // index 0=Auto(1), 1=Off(0), 2=On(2)
                    uint mode = rebarEnableCombo.SelectedIndex switch { 1 => 0u, 2 => 2u, _ => 1u };
                    _ = Task.Run(() => nvidiaPresetService.SetReBarEnableMode(capturedName, installPathSafe, mode));
                    // Rebuild only the driver profile section — ReBAR Enable affects whether the
                    // ReBAR Size combo is enabled. Rebuilding the full panel is unnecessary.
                    _window.DispatcherQueue?.TryEnqueue(() => BuildDriverProfileSection(card, card.GameName));
                };
                rebarCol.Children.Add(rebarEnableCombo);
                rebarComboInit = false;

                // Derive enabled state for Mode/Size combos: only On enables them, Auto and Off grey them
                rebarEnabled = rebarEnableMode == 2;
            }

            // Mode
            {
                var rebarModeLabel = new TextBlock { Text = L("Mode"), FontSize = 10, Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush), Margin = new Thickness(0, 2, 0, 0) };
                if (!rebarEnabled)
                    ToolTipService.SetToolTip(rebarModeLabel, L("Set ReBAR Enable to On to change this."));
                rebarCol.Children.Add(rebarModeLabel);
                uint rebarMode = d.ReBarMode;
                var modeItems = DlssPresetService.ReBarModes.Select(m => L(m.Name)).ToList();

                // Select current effective mode: per-game value, or default to Standard (index 0)
                int modeIdx = Array.FindIndex(DlssPresetService.ReBarModes, m => m.Value == rebarMode);
                if (modeIdx < 0) modeIdx = 0;

                var rebarModeCombo = new ComboBox
                {
                    ItemsSource = modeItems,
                    SelectedIndex = modeIdx,
                    FontSize = 11,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    CornerRadius = new CornerRadius(6),
                    MaxDropDownHeight = 300,
                    IsEnabled = rebarEnabled,
                    Opacity = rebarEnabled ? 1.0 : 0.4,
                };
                ToolTipService.SetToolTip(rebarModeCombo, L("Standard = conservative. Optimized = aggressive driver scheduling (used by NVIDIA-whitelisted titles)."));
                var modeComboInit = true;
                rebarModeCombo.SelectionChanged += (s, ev) =>
                {
                    if (modeComboInit) return;
                    int idx = rebarModeCombo.SelectedIndex;
                    if (idx < 0) return;
                    uint newMode = DlssPresetService.ReBarModes[idx].Value;
                    _ = Task.Run(() => nvidiaPresetService.SetReBarMode(capturedName, installPathSafe, newMode));
                };
                rebarCol.Children.Add(rebarModeCombo);
                modeComboInit = false;
            }

            // Size Limit — always shows actual size values (no Global option)
            {
                var rebarSizeLabel = new TextBlock { Text = L("Size Limit"), FontSize = 10, Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush), Margin = new Thickness(0, 2, 0, 0) };
                if (!rebarEnabled)
                    ToolTipService.SetToolTip(rebarSizeLabel, L("Set ReBAR Enable to On to change this."));
                rebarCol.Children.Add(rebarSizeLabel);

                var sizeItems = new List<string>();
                var sizeValues = new List<ulong>();
                foreach (var sl in DlssPresetService.ReBarSizeLimits)
                {
                    sizeItems.Add(L(sl.Name)); // picked by index (sizeValues)
                    sizeValues.Add(sl.Value);
                }

                // Select the current effective size: per-game override, or global, or 1GB default
                ulong globalSize = d.GlobalReBarSizeLimit;
                ulong effectiveSize = rebarSizeLimit != 0 ? rebarSizeLimit : (globalSize != 0 ? globalSize : 0x0000000040000000);
                int sizeIdx;
                var matchIdx = sizeValues.IndexOf(effectiveSize);
                sizeIdx = matchIdx >= 0 ? matchIdx : 1; // Default: 1GB (index 1)

                var rebarSizeCombo = new ComboBox
                {
                    ItemsSource = sizeItems,
                    SelectedIndex = sizeIdx,
                    FontSize = 11,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    CornerRadius = new CornerRadius(6),
                    MaxDropDownHeight = 300,
                    IsEnabled = rebarEnabled,
                    Opacity = rebarEnabled ? 1.0 : 0.4,
                };
                ToolTipService.SetToolTip(rebarSizeCombo, L("1GB is optimal for most games. Decrease to 512MB if experiencing ReBAR-related stutters."));
                var sizeComboInit = true;
                rebarSizeCombo.SelectionChanged += (s, ev) =>
                {
                    if (sizeComboInit) return;
                    int idx = rebarSizeCombo.SelectedIndex;
                    if (idx < 0) return;
                    ulong newSize = sizeValues[idx];
                    _ = Task.Run(() => nvidiaPresetService.SetReBarSizeLimit(capturedName, installPathSafe, newSize));
                };
                rebarCol.Children.Add(rebarSizeCombo);
                sizeComboInit = false;
            }

            Grid.SetColumn(rebarCol, 2);
            nvidiaGrid.Children.Add(rebarCol);
            nvidiaGrid.Children.Add(MakeDlssDivider(3));

            // ── Column 6: Texture Filtering (LOD bias, anisotropic filtering, quality) ──
            nvidiaGrid.Children.Add(MakeDlssDivider(7));
            var textureCol = BuildTextureFilteringColumn(d, nvidiaPresetService, capturedName, installPathSafe);
            Grid.SetColumn(textureCol, 6);
            nvidiaGrid.Children.Add(textureCol);
            _window.ViewModel.SetLastUiAction($"BuildDriverProfileSectionWithData:ReBAR done({capturedName})");

            // Defer adding the fully-built driver grid to the visual tree so WinUI can
            // finish any queued layout work from the DLSS columns above before committing
            // another large grid. Prevents the UI freeze seen on games with all five
            // DLSS components (S.T.A.L.K.E.R. 2 and similar).
            var targetPanel = nvBody ?? _window.NvidiaProfileDriverPanel;
            var isElevatedCapture = d.IsAdmin;
            restoreProfileBtn.IsEnabled = isElevatedCapture && nvidiaPresetService.IsSupported;
            restoreProfileBtn.Opacity = isElevatedCapture ? 1.0 : 0.4;
            // Footer row: admin notice on the left, Restore Defaults under the Other column (fixed widths, see above)
            double gridW = ColCount * colW + overhead;
            var footerGrid = new Grid { ColumnSpacing = ColSpacing, Margin = new Thickness(0, 8, 0, 0) };
            footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0, gridW - colW - ColSpacing)) });
            footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(colW) });
            Grid.SetColumn(restoreProfileBtn, 1);
            footerGrid.Children.Add(restoreProfileBtn);
            _window.ViewModel.SetLastUiAction($"BuildDriverProfileSectionWithData:AddToTree({capturedName})");
            var enqueued = _window.DispatcherQueue?.TryEnqueue(
                Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                () =>
                {
                    // Guard: user navigated away between the outer callback and this deferred grid addition.
                    if (_window.ViewModel.SelectedGame != card) return;
                    _window.ViewModel.SetLastUiAction($"BuildDriverProfileSectionWithData:AddingGrid({capturedName})");
                    var updateSlot = CreateDriverUpdateSlot();
                    // Footer (admin notice + Restore Defaults) goes after the grid so it stays at the bottom
                    footerGrid.Children.Add(MakeDriverFooterText(isElevatedCapture, new Thickness(0)));
                    if (Layout.IsTabs)
                    {
                        // Tabs (mockup A): the same controls as one card, arranged before it's shown
                        footerGrid.Children.Add(updateSlot); // Tabs moves DriverUpdateRowTag between the columns and footer
                        targetPanel.Children.Add(Layout.ArrangeDriver(nvidiaGrid, footerGrid, _dlssPresetService.DriverVersionString));
                    }
                    else
                    {
                        targetPanel.Children.Add(updateSlot);
                        targetPanel.Children.Add(nvidiaGrid);
                        _window.ViewModel.SetLastUiAction($"BuildDriverProfileSectionWithData:AddingNotice({capturedName})");
                        targetPanel.Children.Add(footerGrid);
                    }
                    _window.ViewModel.SetLastUiAction($"BuildDriverProfileSectionWithData:Done({capturedName})");
                });
            CrashReporter.Log($"[BuildDriverProfileSectionWithData] TryEnqueue(Low) for grid add returned {enqueued?.ToString() ?? "null (no dispatcher)"} for '{capturedName}'");
        }
        // Admin notice is now added inside the deferred TryEnqueue above when nvidiaPresetService.IsSupported.
        // When not supported we still need to add it immediately.
        if (!nvidiaPresetService.IsSupported)
        {
            bool isElevated = d.IsAdmin;
            (nvBody ?? _window.NvidiaProfileDriverPanel).Children.Add(MakeDriverFooterText(isElevated, new Thickness(0, 8, 0, 0)));
        }
    }
}

// v2.7.7 fix: cancel Task.Delay on NVAPI completion to prevent thread pool starvation
