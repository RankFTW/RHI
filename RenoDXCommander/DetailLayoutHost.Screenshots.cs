// DetailLayoutHost.Screenshots.cs -- Spotlight's Screenshots panel (the picture button beside the game's title):
// the game's ReShade screenshots as thumbnails, newest first, in the slide-in panel. Click = open in the default
// viewer; right-click = open, set as banner, copy, show in folder, delete (Recycle Bin). Same folder rules as the
// RHI overlay (ScreenshotLibraryService). Choose folder sets a per-game folder (other screenshot tools); Use default
// clears it.
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

internal sealed partial class DetailLayoutHost
{
    internal const string ScreenshotsKey = "Screenshots";
    private const int ShotPage = 30;
    private const double ShotThumbWidth = 240;

    private StackPanel? _shotsRoot;
    private int _shotsSeq;

    /// <summary>The panel's content (OpenPanel). Fills in once the folder has been read (background).</summary>
    private FrameworkElement? BuildScreenshotsPanel()
    {
        if (_window.ViewModel.SelectedGame is not { } card) return null;
        _shotsRoot = new StackPanel { Spacing = 14 };
        LoadScreenshots(card);
        return _shotsRoot;
    }

    /// <summary>(Re)fills <see cref="_shotsRoot"/>: reads the folder in the background, then renders.</summary>
    private void LoadScreenshots(GameCardViewModel card)
    {
        if (_shotsRoot == null) return;
        _shotsRoot.Children.Clear();
        _shotsRoot.Children.Add(MutedText(L("Looking for screenshots…")));
        FillScreenshotsAsync(card, ++_shotsSeq).SafeFireAndForget("DetailLayoutHost.Screenshots");
    }

    private async Task FillScreenshotsAsync(GameCardViewModel card, int seq)
    {
        var found = await ReadShotsAsync(card);
        if (seq == _shotsSeq && _panelKey == ScreenshotsKey) RenderShots(card, found.Folder, found.Shots, found.Custom, found.CustomMissing);
    }

    /// <summary><c>Custom</c> = the folder the user chose for the game; <c>CustomMissing</c> = it's gone.</summary>
    private sealed record GameShots(string? Folder, List<FileInfo> Shots, string? Custom, bool CustomMissing);

    /// <summary>The game's screenshot folder and its pictures, newest first (read in the background). UI thread.</summary>
    private Task<GameShots> ReadShotsAsync(GameCardViewModel card)
    {
        var name = card.GameName;
        var st = _window.ViewModel.Settings;
        var rhiFolder = _window.ViewModel.BuildScreenshotSavePath(name);
        bool perGame = st.PerGameScreenshotFolders;
        var rhiPicturesFolder = _window.ViewModel.BuildRhiPicturesFolder(name);
        bool rhiPicturesPerGame = st.CapturePerGamePicturesFolders;
        bool preferRhi = string.Equals(st.ScreenshotProvider, CaptureProtocol.ProviderRhi, StringComparison.OrdinalIgnoreCase);
        var custom = _window.ViewModel.GetScreenshotFolder(name, card.Source ?? "");
        var installPath = card.InstallPath;
        return Task.Run(() =>
        {
            string? folder = null;
            bool customMissing = false;
            List<FileInfo> shots = new();
            try
            {
                // A chosen folder that's gone is reported, not silently swapped for ReShade's
                customMissing = custom != null && !ScreenshotLibraryService.FolderExists(custom);
                if (!customMissing)
                {
                    string? exe = custom != null || string.IsNullOrEmpty(installPath) ? null
                        : App.Services.GetRequiredService<IPeHeaderService>().FindGameExe(installPath);
                    (folder, shots) = ScreenshotLibraryService.FindWithShots(
                        installPath, rhiFolder, perGame, exe, custom,
                        rhiPicturesFolder, rhiPicturesPerGame, name, preferRhi);
                }
            }
            catch (Exception ex) { CrashReporter.Log($"[DetailLayoutHost.Screenshots] {name}: {ex.Message}"); }
            return new GameShots(folder, shots, custom, customMissing);
        });
    }

    /// <summary>Reloads the panel and the card after the game's screenshot folder changed, if they still show that game.</summary>
    private void ReloadScreenshots(GameCardViewModel card)
    {
        RefreshScreenshotsCard(force: true);
        if (_shotsRoot != null && _panelKey == ScreenshotsKey && ReferenceEquals(_window.ViewModel.SelectedGame, card))
            LoadScreenshots(card);
    }

    private async Task ChooseScreenshotFolderAsync(GameCardViewModel card, string? startAt)
    {
        try
        {
            var picked = await _window.PickFolderAsync(startAt);
            if (string.IsNullOrEmpty(picked)) return;
            _window.ViewModel.SetScreenshotFolder(card.GameName, picked, card.Source ?? "");
            ReloadScreenshots(card);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DetailLayoutHost.ScreenshotsChooseFolder] {card.GameName}: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void UseDefaultScreenshotFolder(GameCardViewModel card)
    {
        try
        {
            _window.ViewModel.SetScreenshotFolder(card.GameName, null, card.Source ?? "");
            ReloadScreenshots(card);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DetailLayoutHost.ScreenshotsUseDefault] {card.GameName}: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void ReturnScreenshotsPanel()
    {
        _shotsSeq++;      // drop a load still running
        _shotsRoot = null;
    }

    private static bool SameFolder(string? a, string? b)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
        try { return Path.GetFullPath(a).TrimEnd('\\').Equals(Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    private static TextBlock MutedText(string text) => new()
    {
        Text = text,
        FontSize = 13,
        TextWrapping = TextWrapping.Wrap,
        Foreground = TabsTheme.B(TabsTheme.TextMuted),
    };

    private void RenderShots(GameCardViewModel card, string? folder, List<FileInfo> shots, string? custom, bool customMissing)
    {
        if (_shotsRoot == null) return;
        _shotsRoot.Children.Clear();
        bool usingCustom = custom != null && !customMissing && folder != null && SameFolder(folder, custom);

        // Summary card: how many, where, Open folder / Choose folder / Use default
        var head = new StackPanel { Spacing = 8 };
        head.Children.Add(new TextBlock
        {
            Text = folder == null ? L("No screenshots yet")
                 : shots.Count == 0 ? L("No screenshots yet")
                 : Plural(shots.Count, "1 screenshot", "{0} screenshots"),
            FontSize = 14,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = TabsTheme.B(TabsTheme.TextPrimary),
        });
        if (customMissing)
            head.Children.Add(MutedText(L("Your folder for this game wasn't found: {0}", custom)));
        else if (folder != null)
        {
            if (usingCustom) head.Children.Add(MutedText(L("Your folder for this game")));
            head.Children.Add(MutedText(folder));
        }

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Left };
        Button AddButton(string text, string? tip, Action click)
        {
            var b = new Button { Content = text };
            TabsTheme.Apply(b, TabsTheme.IconButton, height: 34, fontSize: 12);
            if (tip != null) ToolTipService.SetToolTip(b, tip);
            b.Click += (_, _) => click();
            buttons.Children.Add(b);
            return b;
        }
        if (folder != null) AddButton(L("Open folder"), null, () => ShowInExplorer(folder, select: null));
        AddButton(L("Choose folder…"),
            L("Pick the folder your screenshot tool saves to for this game (Steam, NVIDIA App, Game Bar…). RHI shows every picture in it."),
            () => _ = ChooseScreenshotFolderAsync(card, customMissing ? card.InstallPath : folder ?? card.InstallPath));
        if (custom != null)
            AddButton(L("Use default"), L("Go back to ReShade's screenshot folder"), () => UseDefaultScreenshotFolder(card));
        head.Children.Add(buttons);

        string otherTool = L("Screenshots from another tool (Steam, NVIDIA App, Game Bar…) show up here once you pick its folder with Choose folder.");
        if (customMissing)
            head.Children.Add(MutedText(L("Choose the folder again, or use Use default to go back to ReShade's screenshot folder.")));
        else if (shots.Count == 0)
            head.Children.Add(MutedText(usingCustom
                ? L("No pictures in this folder yet. Screenshots saved to it show up here.")
                : folder == null
                ? L("Take a screenshot in the game with ReShade's screenshot key (Print Screen by default), or set a folder in Settings › ReShade › Screenshot folder.") + " " + otherTool
                : L("Take one in the game with ReShade's screenshot key (Print Screen by default).") + " " + otherTool));
        else
            head.Children.Add(MutedText(L("Click a screenshot to open it. Right-click for more: set it as the banner, copy it or delete it.")));
        _shotsRoot.Children.Add(TabsTheme.MakeCard(head, 16));
        if (shots.Count == 0) return;

        var grid = new Controls.AutoFitGrid { MinColumnWidth = ShotThumbWidth, ColumnSpacing = 10, RowSpacing = 10, StretchFewItems = false };
        _shotsRoot.Children.Add(grid);
        AddShotThumbs(card, grid, shots, 0);
    }

    /// <summary>Height / width of the game's monitor: screenshots have its shape.</summary>
    private double ScreenAspect()
    {
        try
        {
            var area = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(_window.AppWindow.Id, Microsoft.UI.Windowing.DisplayAreaFallback.Nearest);
            var b = area.OuterBounds;
            if (b.Width > 0 && b.Height > 0) return (double)b.Height / b.Width;
        }
        catch (Exception ex) when (ex is ArgumentException or System.Runtime.InteropServices.COMException)
        {
            CrashReporter.Log($"[DetailLayoutHost.ScreenAspect] {ex.Message}");
        }
        return 9.0 / 16;
    }

    private void AddShotThumbs(GameCardViewModel card, Controls.AutoFitGrid grid, List<FileInfo> shots, int start)
    {
        double aspect = ScreenAspect();
        int decode = (int)Math.Ceiling(440 * Math.Max(1, grid.XamlRoot?.RasterizationScale ?? 1));
        int end = Math.Min(shots.Count, start + ShotPage);
        for (int i = start; i < end; i++)
            grid.Children.Add(MakeShotThumb(card, shots[i], aspect, decode));

        // "Show more" after the grid, replaced each time
        if (_shotsRoot!.Children.LastOrDefault() is Button { Tag: "ShotsMore" } old) _shotsRoot.Children.Remove(old);
        if (end < shots.Count)
        {
            var more = new Button { Content = L("Show more ({0} left)", shots.Count - end), Tag = "ShotsMore", HorizontalAlignment = HorizontalAlignment.Left };
            TabsTheme.Apply(more, TabsTheme.IconButton, height: 36, fontSize: 13);
            more.Click += (_, _) => AddShotThumbs(card, grid, shots, end);
            _shotsRoot.Children.Add(more);
        }
    }

    private static async Task LoadShotThumbAsync(Image image, TextBlock fallback, string path, int width)
    {
        try
        {
            if (!await ThumbnailLoader.LoadAsync(image, path, width)) fallback.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            fallback.Visibility = Visibility.Visible;
            CrashReporter.Log($"[DetailLayoutHost.LoadShotThumbAsync] {ex.GetType().Name}: {ex.Message}");
        }
    }

    private Button MakeShotThumb(GameCardViewModel card, FileInfo file, double aspect, int decode, double width = ShotThumbWidth)
    {
        var image = new Image { Stretch = Stretch.UniformToFill };
        var fallback = new TextBlock
        {
            Text = L("{0} screenshot", Path.GetExtension(file.Name).ToUpperInvariant().TrimStart('.')),
            FontSize = 12,
            Foreground = TabsTheme.B(TabsTheme.TextMuted),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed,
        };
        // Scaled decode: a BitmapImage kept every full-size screenshot file in memory (~15 MB each)
        _ = LoadShotThumbAsync(image, fallback, file.FullName, decode);

        var cell = new Grid { Height = Math.Round(width * aspect), Background = TabsTheme.B("#1A2130") };
        cell.SizeChanged += (_, e) =>
        {
            double h = Math.Round(e.NewSize.Width * aspect);
            if (e.NewSize.Width > 0 && Math.Abs(cell.Height - h) > 0.5) cell.Height = h;
        };
        cell.Children.Add(image);
        cell.Children.Add(fallback);

        var btn = new Button
        {
            Content = cell,
            Padding = new Thickness(0),
            BorderThickness = new Thickness(1),
            BorderBrush = TabsTheme.B(TabsTheme.CardBorder),
            CornerRadius = new CornerRadius(8),
            Background = TabsTheme.B("#1A2130"),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
        };
        ToolTipService.SetToolTip(btn, $"{file.Name}\n{file.LastWriteTime:g}\n" + L("Click to open, right-click for more"));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(btn, L("Screenshot {0:g}", file.LastWriteTime));
        btn.Click += (_, _) => OpenShotFile(file.FullName);
        btn.ContextFlyout = MakeShotMenu(card, file, btn);
        return btn;
    }

    private MenuFlyout MakeShotMenu(GameCardViewModel card, FileInfo file, Button thumb)
    {
        var menu = new MenuFlyout();
        void Add(string text, Action action, bool enabled = true)
        {
            var item = new MenuFlyoutItem { Text = text, IsEnabled = enabled };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        Add(L("Open"), () => OpenShotFile(file.FullName));
        // HDR .jxr screenshots can't be shown as the banner
        bool bannerOk = !file.Extension.Equals(".jxr", StringComparison.OrdinalIgnoreCase);
        Add(bannerOk ? L("Set as banner") : L("Set as banner (not for .jxr)"), () => _ = _window.SetBannerFromFileAsync(card, file.FullName), bannerOk);
        Add(L("Copy to clipboard"), () => _ = CopyShotAsync(file.FullName));
        Add(L("Show in folder"), () => ShowInExplorer(file.DirectoryName ?? "", select: file.FullName));
        menu.Items.Add(new MenuFlyoutSeparator());
        Add(L("Delete (to the Recycle Bin)"), () =>
        {
            bool ok;
            try { ok = Overlay.OverlayNative.RecycleFile(file.FullName); }
            catch (Exception ex) { CrashReporter.Log($"[DetailLayoutHost.DeleteShot] {ex.Message}"); ok = false; }
            CrashReporter.Log($"[DetailLayoutHost.DeleteShot] {(ok ? "Moved to the Recycle Bin" : "Couldn't delete")}: {file.Name}");
            if (ok && thumb.Parent is Panel p) p.Children.Remove(thumb);
            else if (!ok) _window.ShowStatusBarMessage(L("Couldn't delete {0}", file.Name), TimeSpan.FromSeconds(6));
        });
        return menu;
    }

    private static void OpenShotFile(string path)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            CrashReporter.Log($"[DetailLayoutHost.OpenShotFile] {ex.Message}");
        }
    }

    private static void ShowInExplorer(string folder, string? select)
    {
        if (string.IsNullOrEmpty(folder)) return;
        try
        {
            var args = select != null ? $"/select,\"{select}\"" : $"\"{folder}\"";
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", args) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            CrashReporter.Log($"[DetailLayoutHost.ShowInExplorer] {ex.Message}");
        }
    }

    private async Task CopyShotAsync(string path)
    {
        try
        {
            var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
            var data = new Windows.ApplicationModel.DataTransfer.DataPackage();
            data.SetBitmap(Windows.Storage.Streams.RandomAccessStreamReference.CreateFromFile(file));
            data.SetStorageItems(new[] { file });
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(data);
            Windows.ApplicationModel.DataTransfer.Clipboard.Flush();
            _window.ShowStatusBarMessage(L("Copied {0}", Path.GetFileName(path)), TimeSpan.FromSeconds(4));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or ArgumentException)
        {
            CrashReporter.Log($"[DetailLayoutHost.CopyShot] {ex.Message}");
            _window.ShowStatusBarMessage(L("Couldn't copy the screenshot"), TimeSpan.FromSeconds(6));
        }
    }
}
