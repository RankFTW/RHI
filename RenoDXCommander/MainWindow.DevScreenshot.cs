// MainWindow.DevScreenshot.cs -- developer-only screenshot hook (needs unlock.txt).
// Lets tooling capture the window when RHI runs in Admin Mode (a normal process can't capture an
// elevated window). Write %LocalAppData%\RHI\rhi_screenshot_requested with lines:
//   <output .png path>
//   tab=<Tabs layout tab key>      (optional, e.g. Overview, Extras, NvidiaProfileDlss)
//   target=detail                  (optional: render the whole game page instead of the window)
//   target=popup                   (optional: render the open dialog / flyout instead of the window)
//   page=settings[:Section]        (optional: open the Settings page, e.g. page=settings:Display)
//   open=displaymodes              (optional: open the selected game's Display mode dialog)
//   open=displaymodesinfo          (optional: open the Display modes card's "i" dialog: switching modes from a script)
//   open=urticog                   (optional: open the selected game's URTI ⚙)
//   open=framewarpcog              (optional: open the selected game's FrameWarp ⚙)
//   open=rscog | oscog             (optional: open the selected game's ReShade / OptiScaler ⚙; use layout=Classic for a dialog)
//   open=gamerefresh | gamerefreshrun  (optional: Shift + Refresh's question for the selected game | run it without asking)
//   open=rsini                     (optional: the ReShade ⚙'s Select ReShade.ini picker for the selected game)
//   close=dialogs                  (optional: close open dialogs first)
//   open=updates                  (optional: open the Component Updates window and render that instead)
//   open=patchnotes                (optional: What's New; with target=popup, then close=dialogs)
//   open=setup                     (optional: open a preview of the first-run window; capture it from the screen)
//   backup=<folder>                (optional: make a backup in that folder now)
//   reviewbackup=<.rhibackup path> (optional: open the restore review for that backup; nothing is restored)
//   dmswitch=<mode name>           (optional: switch the selected game's display mode)
//   target=popupcontent / settings (optional: a dialog's whole scrolling body / the whole Settings column)
// Checked by the same 2 s timer as the installer shutdown signal.

using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using RenoDXCommander.Services;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    private bool _devScreenshotBusy;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _padScriptTimer;

    /// <summary>Dev: the first text inside an element (a button's label), for the pad script's log.</summary>
    private static string FirstText(DependencyObject root)
    {
        if (root is TextBlock tb && !string.IsNullOrWhiteSpace(tb.Text)) return tb.Text;
        for (int i = 0; i < Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root); i++)
            if (FirstText(Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i)) is { Length: > 0 } t) return t;
        return "";
    }

    /// <summary>Dev: runs controller actions in order (after <paramref name="startMs"/>), logging where focus lands.</summary>
    private void RunPadScript(List<string> actions, int startMs)
    {
        if (actions.Count == 0) return;
        int next = 0;
        var timer = _padScriptTimer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(Math.Max(600, startMs));
        timer.Tick += (t, _) =>
        {
            timer.Interval = TimeSpan.FromMilliseconds(600);
            if (next >= actions.Count) { timer.Stop(); return; }
            WatchForNewPopup(); // as the controller's poll does between presses
            var action = actions[next++];
            // ScrollDown / ScrollUp: the right stick (one big flick); anything else is a PadAction
            if (action.Equals("ScrollDown", StringComparison.OrdinalIgnoreCase)) PadScroll(400);
            else if (action.Equals("ScrollUp", StringComparison.OrdinalIgnoreCase)) PadScroll(-400);
            else if (Enum.TryParse<PadAction>(action, true, out var pa)) HandlePadAction(pa);
            else return;
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                var f = Content?.XamlRoot is { } xr ? FocusManager.GetFocusedElement(xr) : null;
                string what = f switch
                {
                    ContentControl { Content: string text } cc => $"{cc.GetType().Name} '{text}'",
                    FrameworkElement fe => $"{fe.GetType().Name} '{fe.Name}' tag={fe.Tag} tip={ToolTipService.GetToolTip(fe)} text='{FirstText(fe)}'",
                    null => "nothing",
                    _ => f.GetType().Name,
                };
                string scrolled = "";
                if (action.StartsWith("Scroll", StringComparison.OrdinalIgnoreCase) && Content?.XamlRoot is { } sr
                    && TopPopup(sr, f as DependencyObject) is { } sp && PopupScroller(sp, f as DependencyObject) is { } psv)
                    scrolled = $" (popup scroll {psv.VerticalOffset:0} of {psv.ScrollableHeight:0})";
                _crashReporter.Log($"[MainWindow.DevScreenshot] pad {action} -> focus: {what}{scrolled}");
            });
        };
        timer.Start();
    }
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _devScreenshotTimer;

    private void CheckDevScreenshotRequest()
    {
        try { CheckDevScreenshotRequestCore(); }
        catch (Exception ex)
        {
            // Without this an error left the hook "busy" for the rest of the session
            _devScreenshotBusy = false;
            _crashReporter.Log($"[MainWindow.DevScreenshot] Request failed — {ex.GetType().Name}: {ex.Message} | {ex.StackTrace}");
        }
    }

    private void CheckDevScreenshotRequestCore()
    {
        if (_devScreenshotBusy || !DevUnlockService.IsUnlocked) return;
        var request = RhiPaths.Combine("rhi_screenshot_requested");
        if (!File.Exists(request)) return;

        string[] lines;
        try
        {
            lines = File.ReadAllLines(request);
            File.Delete(request);
        }
        catch (IOException ex) { _crashReporter.Log($"[MainWindow.DevScreenshot] Request unreadable — {ex.Message}"); return; }
        catch (UnauthorizedAccessException ex) { _crashReporter.Log($"[MainWindow.DevScreenshot] Request unreadable — {ex.Message}"); return; }

        var outPath = lines.FirstOrDefault()?.Trim();
        if (string.IsNullOrEmpty(outPath)) return;
        string? Opt(string name) => lines.Skip(1)
            .Select(l => l.Trim())
            .FirstOrDefault(l => l.StartsWith(name + "=", StringComparison.OrdinalIgnoreCase))?[(name.Length + 1)..];

        _devScreenshotBusy = true;
        _crashReporter.Log($"[MainWindow.DevScreenshot] Request: {string.Join(" | ", lines.Skip(1))}");
        int waitMs = 1500;
        if (Opt("layout") is { Length: > 0 } layout
            && Enum.TryParse<MainLayout>(layout, true, out var ml)
            && !string.Equals(ViewModel.Settings.MainLayout, ml.ToString(), StringComparison.Ordinal))
        {
            // Same path as the top bar layout switch
            ViewModel.Settings.MainLayout = ml.ToString();
            ViewModel.SaveSettingsPublic();
            ApplyMainLayout();
            waitMs = 4000;
        }
        // theme=<preset id | Custom | saved>: applies a colour theme live without saving it ("saved" = back to the saved one)
        if (Opt("theme") is { Length: > 0 } theme)
        {
            if (theme.Equals("saved", StringComparison.OrdinalIgnoreCase)) theme = ViewModel.Settings.ColorTheme;
            // Collect first: brushes whose C# wrapper was collected once lost their theme (weak tracking)
            GC.Collect();
            GC.WaitForPendingFinalizers();
            ThemeService.Apply(ThemePresets.Resolve(theme, ViewModel.Settings.CustomThemeColors));
        }
        if (Opt("game") is { Length: > 0 } game)
        {
            // Select a game like a click in the list would (sections build in the background)
            var match = ViewModel.DisplayedGames.FirstOrDefault(c =>
                c.GameName.Equals(game, StringComparison.OrdinalIgnoreCase));
            if (match != null && !ReferenceEquals(GameList.SelectedItem, match))
            {
                GameList.SelectedItem = match;
                GameList.ScrollIntoView(match);
                waitMs = 5000;
            }
        }
        // list=Top|Bottom|Left|Right, align=Center|Left|Right, columns=<n>, cover=<scale>: Spotlight's games list (saved, like the cog)
        if (Enum.TryParse<SpotlightListPosition>(Opt("list"), true, out var lp)) SetListPosition(lp);
        if (Enum.TryParse<SpotlightPageAlign>(Opt("align"), true, out var pal)) SetPageAlign(pal);
        if (double.TryParse(Opt("cover"), System.Globalization.CultureInfo.InvariantCulture, out var cov)) SetCoverScale(cov);
        if (int.TryParse(Opt("columns"), out var cols)) { SetListColumns(cols); ViewModel.SaveSettingsPublic(); }
        // cards=Achievements|none, panelside=left|right: Spotlight's cards and slide-out panel (saved)
        if (Opt("cards") is { Length: > 0 } cards)
            foreach (var key in DetailLayoutHost.CardKeys)
                _detailPanelBuilder.Layout.SetCard(key, SpotlightCardsLayout.Parse(cards).Contains(key, StringComparer.OrdinalIgnoreCase));
        if (Opt("panelside") is { Length: > 0 } side)
        {
            ViewModel.Settings.SpotlightPanelLeft = side.Equals("left", StringComparison.OrdinalIgnoreCase);
            _detailPanelBuilder.Layout.ApplyPanelSide();
        }
        // pagelayout=<saved text>|reset, pagewidth=<n>, editlayout=on|off, editbar=undo|reset|add[:<section>]|hide:<section>, drag=<section>:<x>,<y>[:drop], edge=<section>:left|right:<0-96>, height=<section>:<height>: Spotlight's layout editor (saved)
        if (Opt("pagelayout") is { Length: > 0 } pageLayout)
        {
            ViewModel.Settings.SpotlightPageLayout = pageLayout == "reset" ? "" : pageLayout;
            ViewModel.SaveSettingsPublic();
            UpdateDetailPanelWidth();
        }
        if (double.TryParse(Opt("pagewidth"), out var pageWidth))
        {
            ViewModel.Settings.SpotlightPageWidth = pageWidth;
            ViewModel.SaveSettingsPublic();
            UpdateDetailPanelWidth();
        }
        if (Opt("editlayout") is { Length: > 0 } editLayout)
        {
            _detailPanelBuilder.Layout.SetEditing(editLayout == "on");
            if (Opt("pad") != null) AfterLayout(() => _detailPanelBuilder.Layout.FocusCover(null));
        }
        if (Opt("editbar") is { Length: > 0 } editBar)
            foreach (var action in editBar.Split(','))
                _detailPanelBuilder.Layout.DevBar(action);
        if (Opt("drag")?.Split(':') is { Length: > 1 } dragParts && dragParts[1].Split(',') is [var dragX, var dragY]
            && double.TryParse(dragX, out var dgx) && double.TryParse(dragY, out var dgy))
            AfterLayout(() => AfterLayout(() => _detailPanelBuilder.Layout.DevDrag(dragParts[0], new Windows.Foundation.Point(dgx, dgy), dragParts.Length > 2)));
        if (Opt("edge")?.Split(':') is [var edgeOf, var edgeSide, var edgeTo] && int.TryParse(edgeTo, out int edgeStep))
            AfterLayout(() => AfterLayout(() => _detailPanelBuilder.Layout.DevEdge(edgeOf, edgeSide == "left", edgeStep)));
        if (Opt("height")?.Split(':') is [var heightOf, var heightTo] && int.TryParse(heightTo, out int newHeight))
            AfterLayout(() => AfterLayout(() => _detailPanelBuilder.Layout.DevHeight(heightOf, newHeight)));
        // scale=<part>:<percent>[,<part>:<percent>] or reset: sizes of the window's parts, as Ctrl + mouse wheel sets them
        if (Opt("scale") is { Length: > 0 } scales)
            if (scales == "reset") ResetAllSizes();
            else
                foreach (var one in scales.Split(','))
                    if (one.Split(':') is [var part, var pct] && int.TryParse(pct, out var percent)) SetPartPercent(part, percent);
        // wheel=<x>,<y>,up|down: one step of Ctrl + mouse wheel with the pointer there (window units)
        if (Opt("wheel")?.Split(',') is [var wx, var wy, var wdir] && double.TryParse(wx, out var px) && double.TryParse(wy, out var py))
        {
            var at = new Windows.Foundation.Point(px, py);
            var top = Content is UIElement hitRoot ? VisualTreeHelper.FindElementsInHostCoordinates(at, hitRoot).FirstOrDefault() : null;
            StepPartAt(at, top, wdir == "up");
            _crashReporter.Log($"[MainWindow.DevScreenshot] wheel at {at} on {top?.GetType().Name}: sizes {ViewModel.Settings.SectionScales}, top bar {ViewModel.Settings.TopBarScale}, list {ViewModel.Settings.GameListScale}");
        }
        // size=<w>x<h>: resize the window (pixels); size=max maximises it again
        if (Opt("size") is { Length: > 0 } size && AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter wp)
        {
            var wh = size.Split('x');
            if (size.Equals("max", StringComparison.OrdinalIgnoreCase)) wp.Maximize();
            else if (wh.Length == 2 && int.TryParse(wh[0], out var sw) && int.TryParse(wh[1], out var sh))
            {
                wp.Restore();
                AppWindow.Resize(new Windows.Graphics.SizeInt32(sw, sh));
            }
        }
        // scroll=<px>: scroll the covers (down at the side, sideways in the strip)
        if (double.TryParse(Opt("scroll"), out var scroll) && _shelf != null)
            FindChild<ScrollViewer>(_shelf)?.ChangeView(_shelfIsGrid ? null : scroll, _shelfIsGrid ? scroll : null, null, disableAnimation: true);
        // open=listcog: the games list's cog menu (use target=popup)
        if (string.Equals(Opt("open"), "listcog", StringComparison.OrdinalIgnoreCase)) ShelfPositionBtn_Click(this, new RoutedEventArgs());
        // tab=none closes the Spotlight panel; in Spotlight any other tab opens it
        if (Opt("tab") is { Length: > 0 } tab)
        {
            if (tab.Equals("none", StringComparison.OrdinalIgnoreCase)) _detailPanelBuilder.Layout.ClosePanel();
            else _detailPanelBuilder.Layout.SelectTab(tab);
        }
        // pad=Down,Select,Back: controller actions, one every 600 ms, before the screenshot
        if (Opt("pad") is { Length: > 0 } pad)
        {
            var actions = pad.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            RunPadScript(actions, waitMs);
            waitMs += actions.Count * 600 + 800;
        }
        if (Opt("page") is { Length: > 0 } page && page.StartsWith("settings", StringComparison.OrdinalIgnoreCase))
        {
            _settingsHandler.SettingsButton_Click(this, new RoutedEventArgs());
            var section = page.Contains(':') ? page[(page.IndexOf(':') + 1)..] : null;
            if (!string.IsNullOrEmpty(section)) _settingsHandler.DevJumpToSection(section);
            waitMs = Math.Max(waitMs, 3000);
        }
        // backup=<folder>: make a backup there now (Settings › Backup and restore, Back up now)
        if (Opt("backup") is { Length: > 0 } backupFolder)
        {
            _ = ViewModel.CreateBackupAsync(backupFolder, onlyIfChanged: false, "dev");
            waitMs = Math.Max(waitMs, 15000);
        }
        // reviewbackup=<.rhibackup>: open the restore review for that backup without restoring anything first
        // (shows the dialog only; its plan is in memory, so nothing on disk changes unless Restore is clicked)
        if (Opt("reviewbackup") is { Length: > 0 } reviewPath && File.Exists(reviewPath))
        {
            var m = BackupArchive.ReadManifest(reviewPath);
            _ = ShowRestoreReviewAsync(new RestorePlan { BackupCreatedUtc = m.CreatedUtc, RhiVersion = m.RhiVersion, HasNvidia = m.HasNvidia, Games = m.Games });
            waitMs = Math.Max(waitMs, 2000);
        }
        // open=setup: show the first-run window (no callbacks, so its buttons do nothing) to look at its design.
        // It's a separate window: capture it from the screen, not with this hook's render.
        if (string.Equals(Opt("open"), "setup", StringComparison.OrdinalIgnoreCase))
        {
            var setup = new SetupWindow();
            // Topmost: Windows may not bring it forward, and an elevated RHI can't be raised or captured from outside
            if (setup.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter op) op.IsAlwaysOnTop = true;
            setup.Activate();
        }
        if (string.Equals(Opt("open"), "patchnotes", StringComparison.OrdinalIgnoreCase)) PatchNotesLink_Click(this, new RoutedEventArgs());
        bool updatesWindow = string.Equals(Opt("open"), "updates", StringComparison.OrdinalIgnoreCase);
        if (updatesWindow)
        {
            UpdateLogButton_Click(this, new RoutedEventArgs());
            waitMs = Math.Max(waitMs, 2000);
        }
        // close=dialogs: hide open dialogs first (one left open by an earlier open=...)
        if (string.Equals(Opt("close"), "dialogs", StringComparison.OrdinalIgnoreCase) && Content?.XamlRoot is { } cr)
            foreach (var p in Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(cr))
                if (p.Child is ContentDialog cd) cd.Hide();
        // dmswitch=<mode name>: switch the selected game's display mode (same path as its mode button)
        if (Opt("dmswitch") is { Length: > 0 } dmName && ViewModel.SelectedGame is { } dmGame
            && ViewModel.DisplayModeStore.Modes.FirstOrDefault(m => m.Name.Equals(dmName, StringComparison.OrdinalIgnoreCase)) is { } dmMode)
        {
            _ = SwitchDisplayModeFromUiAsync(dmGame, dmMode.Id);
            waitMs = Math.Max(waitMs, 3000);
        }
        if (string.Equals(Opt("open"), "displaymodes", StringComparison.OrdinalIgnoreCase) && ViewModel.SelectedGame is { } dmCard)
        {
            _ = ShowDisplayModeGameDialogAsync(dmCard);
            waitMs = Math.Max(waitMs, 3000);
        }
        if (string.Equals(Opt("open"), "displaymodesinfo", StringComparison.OrdinalIgnoreCase))
        {
            _ = _settingsHandler.ShowDisplayModesInfoForDevAsync();
            waitMs = Math.Max(waitMs, 2500);
        }
        if (string.Equals(Opt("open"), "urticog", StringComparison.OrdinalIgnoreCase) && ViewModel.SelectedGame is { } urtiCard)
        {
            _ = _detailPanelBuilder.ShowUrtiSettingsAsync(urtiCard);
            waitMs = Math.Max(waitMs, 3000);
        }
        if (string.Equals(Opt("open"), "unitybridgecog", StringComparison.OrdinalIgnoreCase) && ViewModel.SelectedGame is { } ubCard)
        {
            _ = _detailPanelBuilder.ShowUnityBridgeSettingsAsync(ubCard);
            waitMs = Math.Max(waitMs, 3000);
        }
        if (string.Equals(Opt("open"), "framewarpcog", StringComparison.OrdinalIgnoreCase) && ViewModel.SelectedGame is { } fwCard)
        {
            _ = _detailPanelBuilder.ShowFrameWarpSettingsAsync(fwCard);
            waitMs = Math.Max(waitMs, 3500);
        }
        if (string.Equals(Opt("open"), "reflex2warpcog", StringComparison.OrdinalIgnoreCase) && ViewModel.SelectedGame is { } r2wCard)
        {
            _ = _detailPanelBuilder.ShowReflex2WarpSettingsAsync(r2wCard);
            waitMs = Math.Max(waitMs, 3500);
        }
        if (string.Equals(Opt("open"), "tunepreset", StringComparison.OrdinalIgnoreCase))
        {
            _ = _settingsHandler.ShowTunePresetEditorAsync(TunePresetStore.BuiltInId);
            waitMs = Math.Max(waitMs, 2500);
        }
        if (ViewModel.SelectedGame is { } cogCard
            && (string.Equals(Opt("open"), "rscog", StringComparison.OrdinalIgnoreCase)
                || string.Equals(Opt("open"), "oscog", StringComparison.OrdinalIgnoreCase)))
        {
            var stand = new Button { Tag = cogCard }; // the handlers read the card from the sender's Tag
            if (string.Equals(Opt("open"), "rscog", StringComparison.OrdinalIgnoreCase)) RsCogButton_Click(stand, new RoutedEventArgs());
            else OsCogButton_Click(stand, new RoutedEventArgs());
            waitMs = Math.Max(waitMs, 3000);
        }
        if (Opt("hideextras") is { } hideIds) _detailPanelBuilder.PreviewHiddenExtras(hideIds, Opt("showhidden") != null);
        // The "Global + Select" pickers; close=dialogs leaves the game as it was
        if (ViewModel.SelectedGame is { } pickCard && Opt("open") is { } picker
            && (picker.Equals("shaderpick", StringComparison.OrdinalIgnoreCase) || picker.Equals("addonpick", StringComparison.OrdinalIgnoreCase)))
        {
            _ = picker.Equals("shaderpick", StringComparison.OrdinalIgnoreCase)
                ? _detailPanelBuilder.ApplyShaderModeAsync(pickCard, pickCard.GameName, ReShadeModes.GlobalSelectLabel)
                : _detailPanelBuilder.ApplyAddonModeAsync(pickCard, pickCard.GameName, ReShadeModes.GlobalSelectLabel);
            waitMs = Math.Max(waitMs, 4000);
        }
        if (string.Equals(Opt("open"), "gamerefresh", StringComparison.OrdinalIgnoreCase)) _ = AskFullRefreshGameAsync(ViewModel.SelectedGame);
        if (string.Equals(Opt("open"), "gamerefreshrun", StringComparison.OrdinalIgnoreCase) && ViewModel.SelectedGame is { } refreshCard)
        {
            _ = FullRefreshGameWithSelectionAsync(refreshCard).ContinueWith(t => CrashReporter.Log(t.IsFaulted
                ? $"[DevScreenshot] gamerefreshrun failed: {t.Exception?.GetBaseException().Message}"
                : $"[DevScreenshot] gamerefreshrun: {t.Result.Problem ?? "ok"}; gone: {string.Join(", ", t.Result.Gone)}; found: {string.Join(", ", t.Result.Found)}"), TaskScheduler.Default);
        }
        // console=<RHI.Cli command> (or console=1) opens the Console drawer and runs it; consolefilter=<text>
        if (Opt("console") is { } consoleCommand)
        {
            if (!_consoleOpen) ToggleConsoleDrawer();
            if (consoleCommand != "1") ExecuteConsoleCommandAsync(consoleCommand).SafeFireAndForget("DevScreenshot.Console");
            if (Opt("consolefilter") is { } consoleFilter && _consoleFilterBox != null) _consoleFilterBox.Text = consoleFilter;
            waitMs = Math.Max(waitMs, 2500);
        }
        if (string.Equals(Opt("open"), "rsini", StringComparison.OrdinalIgnoreCase) && ViewModel.SelectedGame is { } iniCard)
        {
            _ = PickReShadeIniAsync(iniCard);
            waitMs = Math.Max(waitMs, 2000);
        }
        if (int.TryParse(Opt("wait"), out var w) && w > 0) waitMs = w;
        bool detail = string.Equals(Opt("target"), "detail", StringComparison.OrdinalIgnoreCase);
        bool popupContent = string.Equals(Opt("target"), "popupcontent", StringComparison.OrdinalIgnoreCase);
        bool popup = popupContent || string.Equals(Opt("target"), "popup", StringComparison.OrdinalIgnoreCase);
        bool settingsColumn = string.Equals(Opt("target"), "settings", StringComparison.OrdinalIgnoreCase);

        // Give layout (and any background section build) a moment before rendering
        // Kept in a field: a timer only held by a local can be garbage-collected before it fires
        var delay = _devScreenshotTimer = DispatcherQueue.CreateTimer();
        delay.Interval = TimeSpan.FromMilliseconds(waitMs);
        delay.IsRepeating = false;
        delay.Tick += async (t, _) =>
        {
            try
            {
                UIElement? target = detail ? DetailPanel : Content;
                if (target == null) return;
                if (popup && Content?.XamlRoot is { } pr)
                {
                    // The dialog itself, not its dim layer (a separate popup)
                    var popups = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(pr);
                    var pick = popups.FirstOrDefault(p => p.Child is ContentDialog)
                            ?? popups.LastOrDefault(p => p.Child is FrameworkElement { ActualWidth: > 0 } and not Microsoft.UI.Xaml.Shapes.Rectangle);
                    if (pick?.Child is { } popupChild) target = popupChild;
                    // popupcontent: the dialog's whole scrolling body, not just what fits on screen
                    if (popupContent)
                    {
                        // A cog dialog's body is the StackPanel CogDialog makes BodyWidth wide
                        if (FindDescendant<StackPanel>(target, sp => sp.Width == CogDialog.BodyWidth) is { } body) target = body;
                    }
                }
                if (settingsColumn) target = SettingsCardsPanel;
                if (updatesWindow) target = _updateLogWindow?.Content ?? target;
                var rtb = new RenderTargetBitmap();
                _crashReporter.Log("[MainWindow.DevScreenshot] Rendering");
                await rtb.RenderAsync(target);
                var pixels = (await rtb.GetPixelsAsync()).ToArray();
                using var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
                var encoder = await Windows.Graphics.Imaging.BitmapEncoder.CreateAsync(
                    Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId, stream);
                encoder.SetPixelData(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8,
                    Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied,
                    (uint)rtb.PixelWidth, (uint)rtb.PixelHeight, 96, 96, pixels);
                await encoder.FlushAsync();
                stream.Seek(0);
                var bytes = new byte[stream.Size];
                await stream.AsStreamForRead().ReadExactlyAsync(bytes);
                await File.WriteAllBytesAsync(outPath, bytes);
                if (_spotlightOn && _shelf != null)
                    _crashReporter.Log($"[MainWindow.DevScreenshot] List {ViewModel.Settings.SpotlightListPosition}, {_sideColumns} columns (saved {ViewModel.Settings.SpotlightListColumns}), list {_sidebar?.ActualWidth:0} wide, page {DetailScrollViewer.ActualWidth:0}, content {DetailPanel.ActualWidth:0}, {_shelfTiles.Count} tiles, selected {_shelf.SelectedIndex}");
                _crashReporter.Log($"[MainWindow.DevScreenshot] Saved {rtb.PixelWidth}x{rtb.PixelHeight} to {outPath}");
            }
            catch (Exception ex)
            {
                _crashReporter.Log($"[MainWindow.DevScreenshot] Failed — {ex.Message}");
            }
            finally { _devScreenshotBusy = false; }
        };
        delay.Start();
    }

    private static T? FindDescendant<T>(DependencyObject root, Func<T, bool>? match = null) where T : DependencyObject
    {
        int n = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
        {
            var c = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i);
            if (c is T t && (match == null || match(t))) return t;
            if (FindDescendant(c, match) is { } found) return found;
        }
        return null;
    }
}
