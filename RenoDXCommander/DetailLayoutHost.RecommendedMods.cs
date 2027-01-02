using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

internal sealed partial class DetailLayoutHost
{
    private const string ModsKey = "RecommendedMods";
    private Border? _recommendations;
    private RecommendedMod[] _mods = [];
    private GameCardViewModel? _modsCard;
    private string? _modsFolder;
    private MainLayout _modsLayout;
    internal Func<Border, TextBlock>? ModDragHandle { get; set; }

    internal void RefreshRecommendations(bool force = false)
    {
        var card = _window.ViewModel.SelectedGame;
        var mods = card == null ? [] : _window.RecommendedMods.ForGame(card.GameName);
        if (card == null || mods.Length == 0)
        {
            if (_recommendations == null) return;
            if (IsInPanel(ModsKey)) ClosePanel();
            SectionsPanel.Children.Remove(_recommendations);
            _classicChrome.Remove(_recommendations);
            _headers.Remove(ModsKey);
            _recommendations = null;
            _modsCard = null;
            _mods = [];
            return;
        }
        if (!force && _modsCard == card && _mods == mods && _modsLayout == Layout && string.Equals(_modsFolder, card.InstallPath, StringComparison.OrdinalIgnoreCase)) return;
        _modsCard = card;
        _modsFolder = card.InstallPath;
        _mods = mods;
        _modsLayout = Layout;
        if (_recommendations == null)
        {
            _recommendations = new Border
            {
                Background = UIFactory.Brush(ResourceKeys.SurfaceComponentTableBrush),
                BorderBrush = UIFactory.Brush(ResourceKeys.BorderDefaultBrush),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(14, 12, 14, 12)
            };
            SectionsPanel.Children.Add(_recommendations);
        }
        // In Tabs and Spotlight the unpadded outer frame would clip the cards' own rounded borders.
        _recommendations.CornerRadius = new CornerRadius(IsTabs ? 0 : 12);
        var stack = new StackPanel { Spacing = 10 };
        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        if (ModDragHandle != null) header.Children.Add(ModDragHandle(_recommendations));
        var title = ModText(GetTitle(ModsKey), true);
        var body = new StackPanel { Spacing = 10 };
        void Collapse(bool collapsed)
        {
            body.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
            title.Text = (collapsed ? "▶  " : "▼  ") + GetTitle(ModsKey);
        }
        Collapse(IsCollapsed(ModsKey));
        title.Tapped += (_, _) =>
        {
            SetCollapsed(ModsKey, !IsCollapsed(ModsKey));
            Collapse(IsCollapsed(ModsKey));
        };
        header.Children.Add(title);
        RegisterHeader(ModsKey, header);
        stack.Children.Add(header);
        stack.Children.Add(body);
        _recommendations.Child = stack;
        ShowSection(ModsKey);
        LockSections();
        foreach (var mod in mods) AddModCard(body, card, mod);
    }

    private static TextBlock ModText(string text, bool heading = false) => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap, FontSize = heading ? 15 : 13,
        FontWeight = heading ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
        Foreground = UIFactory.Brush(heading ? ResourceKeys.TextPrimaryBrush : ResourceKeys.TextSecondaryBrush)
    };

    private void AddModCard(StackPanel body, GameCardViewModel card, RecommendedMod mod)
    {
        var box = new StackPanel { Spacing = 7 };
        body.Children.Add(new Border
        {
            Background = UIFactory.Brush(ResourceKeys.SurfaceComponentTableBrush),
            BorderBrush = UIFactory.Brush(ResourceKeys.BorderDefaultBrush),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
            Padding = new Thickness(15), Child = box
        });
        box.Children.Add(ModText(mod.Name, true));
        foreach (var text in new[] { mod.Author, mod.Description, mod.Warning, mod.Instructions })
            if (text.Length != 0) box.Children.Add(ModText(text, text == mod.Warning));
        var state = ModText(mod.Version);
        box.Children.Add(state);
        var actions = new Controls.WrapPanel { HorizontalSpacing = 8, VerticalSpacing = 6 };
        box.Children.Add(actions);
        actions.Children.Add(new HyperlinkButton { Content = L("Mod page"), NavigateUri = new Uri(mod.Url) });
        if (mod.Source == "Nexus" && !_window.RecommendedMods.CanInstall(mod))
        {
            var download = new HyperlinkButton { Content = L("Download") };
            actions.Children.Add(download);
            download.Click += async (_, _) =>
            {
                try
                {
                    download.IsEnabled = false;
                    var page = await _window.RecommendedMods.BrowserPageAsync(mod, _window.LifetimeToken);
                    if (!_window.IsShuttingDown && _modsCard == card)
                        await Windows.System.Launcher.LaunchUriAsync(new Uri(page));
                }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[RecommendedMods.Browser] {ex.Message}");
                    state.Text = L("Download failed.");
                }
                finally { download.IsEnabled = true; }
            };
        }
        else if (mod.Source != "Nexus" && mod.DownloadUrl.Length != 0)
            actions.Children.Add(new HyperlinkButton { Content = L("Download"), NavigateUri = new Uri(mod.DownloadUrl) });

        void AddAction(string action, string label)
        {
            var button = new Button { Content = label };
            actions.Children.Add(button);
            button.Click += async (_, _) =>
            {
                try
                {
                    button.IsEnabled = false;
                    await _window.ChangeRecommendationAsync(card, mod, action, label);
                }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[RecommendedMods.Action] {ex}");
                    var msg = L("Could not change {0}. Check the game folder and download link. {1}", mod.Name, ex.Message);
                    state.Text = msg;
                    if (!_window.IsShuttingDown)
                    {
                        await DialogService.ShowSafeAsync(new ContentDialog
                        {
                            XamlRoot = _window.Content.XamlRoot,
                            Title = mod.Name,
                            Content = new TextBlock { Text = msg, TextWrapping = TextWrapping.Wrap },
                            CloseButtonText = L("OK"),
                        });
                    }
                }
                finally { button.IsEnabled = true; }
            };
        }
        async Task ShowStateAsync()
        {
            var token = _window.LifetimeToken;
            var folder = card.InstallPath;
            try
            {
                var installed = await Task.Run(() => _window.RecommendedMods.Installed(folder, mod.Id), token);
                if (token.IsCancellationRequested || _modsCard != card) return;
                if (installed != null)
                {
                    state.Text = (L("Installed") + " " + installed.Version).Trim();
                    AddAction("uninstall", L("Uninstall"));
                }
                if (!_window.RecommendedMods.CanInstall(mod)) return;
                if (installed == null)
                {
                    AddAction("install", L("Install"));
                    return;
                }
                var latest = await Task.Run(() => _window.RecommendedMods.ResolveAsync(mod, token), token);
                if (token.IsCancellationRequested || _modsCard != card) return;
                if (latest.Updates(installed))
                {
                    state.Text += "  →  " + latest.Version;
                    if (latest.NexusFileId is int fileId && latest.Version == installed.Version)
                        state.Text += $" (#{fileId})";
                    AddAction("update", L("Update"));
                }
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[RecommendedMods.Status] {ex.Message}");
                if (!token.IsCancellationRequested) state.Text += " " + L("Version check failed.");
            }
        }
        _ = ShowStateAsync();
    }
}
