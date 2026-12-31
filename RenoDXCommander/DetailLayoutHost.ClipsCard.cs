// DetailLayoutHost.ClipsCard.cs — Spotlight's Clips card (DetailLayoutHost.Cards.cs):
// lists saved gameplay recordings and Instant Replays (.mp4) for the selected game from
// <CaptureOutputFolder>\<SanitizedGameName>\. Click to play, right-click to open folder / delete.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

internal sealed partial class DetailLayoutHost
{
    internal const string ClipsKey = SpotlightPageLayout.Clips;

    private StackPanel? _clipsCardList;
    private TextBlock? _clipsCardCount;
    private int _clipsCardSeq;

    private UIElement BuildClipsCard()
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        _clipsCardCount = new TextBlock
        {
            FontSize = 12,
            Foreground = TabsTheme.B(TabsTheme.TextMuted),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var openBtn = new Button { Content = L("Open folder") };
        TabsTheme.Apply(openBtn, TabsTheme.IconButton, height: 26, fontSize: 11);
        openBtn.Click += (_, _) =>
        {
            var card = _window.ViewModel.SelectedGame;
            var rootDir = string.IsNullOrWhiteSpace(_window.ViewModel.Settings.CaptureOutputFolder)
                ? CaptureProtocol.DefaultOutputFolder()
                : _window.ViewModel.Settings.CaptureOutputFolder;
            var dir = card != null ? Path.Combine(rootDir, CaptureProtocol.SanitizeName(card.GameName)) : rootDir;
            try
            {
                Directory.CreateDirectory(dir);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dir) { UseShellExecute = true });
            }
            catch (Exception ex) { CrashReporter.Log($"[DetailLayoutHost.ClipsCard] Open folder failed — {ex.Message}"); }
        };

        root.Children.Add(MakeCardHead(ClipsKey, _clipsCardCount, openBtn));

        _clipsCardList = new StackPanel { Spacing = 6, Padding = new Thickness(16, 0, 16, 14) };
        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = _clipsCardList,
        };
        _cardScrolls[ClipsKey] = scroll;
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);
        return root;
    }

    private void DropClipsCard()
    {
        _clipsCardList = null;
        _clipsCardCount = null;
        _clipsCardSeq++;
    }

    internal void RefreshClipsCard()
    {
        if (_clipsCardList == null || !CardShown(ClipsKey)) return;
        var card = _window.ViewModel.SelectedGame;
        if (card == null) return;
        int seq = ++_clipsCardSeq;
        FillClipsCardAsync(card, seq).SafeFireAndForget("DetailLayoutHost.ClipsCard");
    }

    private async Task FillClipsCardAsync(GameCardViewModel card, int seq)
    {
        var rootDir = string.IsNullOrWhiteSpace(_window.ViewModel.Settings.CaptureOutputFolder)
            ? CaptureProtocol.DefaultOutputFolder()
            : _window.ViewModel.Settings.CaptureOutputFolder;
        var dir = Path.Combine(rootDir, CaptureProtocol.SanitizeName(card.GameName));

        var files = await Task.Run(() =>
        {
            try
            {
                CaptureProtocol.MergeLegacyUnderscoreFolder(rootDir, card.GameName);
                if (!Directory.Exists(dir)) return new List<FileInfo>();
                return new DirectoryInfo(dir)
                    .EnumerateFiles("*.mp4", SearchOption.TopDirectoryOnly)
                    .OrderByDescending(f => f.LastWriteTimeUtc)
                    .Take(40)
                    .ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new List<FileInfo>();
            }
        });

        _window.DispatcherQueue?.TryEnqueue(() =>
        {
            if (seq != _clipsCardSeq || _clipsCardList == null) return;
            _clipsCardList.Children.Clear();
            if (_clipsCardCount != null)
                _clipsCardCount.Text = files.Count == 0 ? "" : Plural(files.Count, "1 clip", "{0} clips");

            if (files.Count == 0)
            {
                _clipsCardList.Children.Add(new TextBlock
                {
                    Text = L("No clips saved for this game yet. Press {0} to record or {1} to save an Instant Replay.",
                        HotkeyManager.FormatHotkeyDisplay(_window.ViewModel.Settings.CaptureRecordHotkey),
                        HotkeyManager.FormatHotkeyDisplay(_window.ViewModel.Settings.CaptureReplaySaveHotkey)),
                    FontSize = 12,
                    Foreground = TabsTheme.B(TabsTheme.TextMuted),
                    TextWrapping = TextWrapping.Wrap,
                });
                return;
            }

            foreach (var fi in files)
            {
                var path = fi.FullName;
                var sizeMb = fi.Length / (1024.0 * 1024.0);
                bool isReplay = fi.Name.Contains("_Replay_", StringComparison.OrdinalIgnoreCase);

                var row = new Grid { ColumnSpacing = 10 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var info = new StackPanel { Spacing = 2 };
                info.Children.Add(new TextBlock
                {
                    Text = fi.Name,
                    FontSize = 12,
                    Foreground = TabsTheme.B(TabsTheme.TextPrimary),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                });
                var sizeText = sizeMb >= 1024.0 ? $"{sizeMb / 1024.0:0.00} GB" : $"{sizeMb:0.0} MB";
                info.Children.Add(new TextBlock
                {
                    Text = $"{fi.LastWriteTime:g} · {sizeText}" + (isReplay ? " · " + L("Replay") : ""),
                    FontSize = 11,
                    Foreground = TabsTheme.B(TabsTheme.TextMuted),
                });
                row.Children.Add(info);

                var btn = new Button
                {
                    Content = row,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(10, 8, 10, 8),
                    CornerRadius = new CornerRadius(8),
                    Background = TabsTheme.B(TabsTheme.PanelBg),
                    BorderBrush = TabsTheme.B(TabsTheme.CardBorder),
                    BorderThickness = new Thickness(1),
                };
                btn.Click += (_, _) =>
                {
                    try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); }
                    catch (Exception ex) { CrashReporter.Log($"[DetailLayoutHost.ClipsCard] Play failed — {ex.Message}"); }
                };

                var menu = new MenuFlyout();
                var openItem = new MenuFlyoutItem { Text = L("Show in folder") };
                openItem.Click += (_, _) =>
                {
                    try { System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{path}\""); }
                    catch (Exception ex) { CrashReporter.Log($"[DetailLayoutHost.ClipsCard] Explorer failed — {ex.Message}"); }
                };
                var delItem = new MenuFlyoutItem { Text = L("Delete") };
                delItem.Click += (_, _) =>
                {
                    try
                    {
                        File.Delete(path);
                        RefreshClipsCard();
                    }
                    catch (Exception ex) { CrashReporter.Log($"[DetailLayoutHost.ClipsCard] Delete failed — {ex.Message}"); }
                };
                menu.Items.Add(openItem);
                menu.Items.Add(delItem);
                btn.ContextFlyout = menu;

                _clipsCardList.Children.Add(btn);
            }
        });
    }
}
