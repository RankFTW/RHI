// SettingsHandler.StarlitObservatory.cs -- "Starlit Observatory" card in Settings › Tools & Maintenance (after ZeroHook).
// Starlit Observatory is a system-wide third-party tool opened from the top bar (MainWindow.StarlitObservatory.cs).
// Left: Show in top bar (default on) and Automatic updates (RHI keeps it up to date).
// Right: installed version + Open / Update now / GitHub page / Remove.

using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public partial class SettingsHandler
{
    private Border? _starlitCard;
    private TextBlock? _starlitVersionText;
    private TextBlock? _starlitStatus;
    private Button? _starlitOpenBtn;
    private Button? _starlitUpdateBtn;
    private Button? _starlitRemoveBtn;
    private bool _starlitCardFailed;
    private bool _starlitBusy;

    private static IStarlitObservatoryService StarlitSvc => App.Services.GetRequiredService<IStarlitObservatoryService>();

    private void EnsureStarlitObservatoryCard()
    {
        if (_starlitCard != null) { RefreshStarlitObservatoryCard(); return; }
        if (_starlitCardFailed) return;
        try
        {
            StackPanel? section = null;
            foreach (var child in _window.SettingsCardsPanel.Children)
                if (child is StackPanel sp && sp.Tag is string t && t == "Section:Tools") { section = sp; break; }
            if (section == null)
            {
                _starlitCardFailed = true;
                CrashReporter.Log("[SettingsHandler.EnsureStarlitObservatoryCard] Tools section not found — card not added");
                return;
            }

            var card = new Border { Style = FindStyle("SettingsCardStyle") };
            var body = new StackPanel { Spacing = 10 };
            card.Child = body;
            body.Children.Add(MakeCardHead("Starlit Observatory",
                L("Kronir10's PC monitor for drive writes (Write Trails), per-app VRAM, drive health, and a desktop widget. Open it from the top bar."),
                L("Starlit Observatory shows what your Windows PC is doing, which apps are writing to your drives, per-app VRAM usage, "
                  + "and drive health records, plus an optional desktop widget (Stargazer). RHI downloads it from GitHub, verifies the "
                  + "archive, and keeps it up to date automatically (closing and reopening it if it's running in the tray).")));

            body.Children.Add(MakeTwoColumns(out var left, out var right));

            left.Children.Add(MakeZeroHookOnOffRow(L("Show in top bar"), ViewModel.Settings.ShowStarlitObservatoryInTopBar,
                L("Show Starlit Observatory in the top bar, next to ZeroHook and Ultra+ Mod Manager."),
                on =>
                {
                    ViewModel.Settings.ShowStarlitObservatoryInTopBar = on;
                    _window.RefreshStarlitObservatoryNavItem();
                }, "StarlitShowInTopBar"));

            var autoRow = new Grid { ColumnSpacing = 10 };
            autoRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            autoRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = 210 });
            autoRow.Children.Add(new TextBlock { Text = L("Automatic updates"), Style = FindStyle("SettingsLabelStyle"), VerticalAlignment = VerticalAlignment.Center });
            var autoText = new TextBlock { Text = L("RHI keeps it up to date"), Style = FindStyle("SettingsLabelStyle"), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            ToolTipService.SetToolTip(autoText,
                L("RHI downloads each new release when it starts and at every update check. If Starlit Observatory is running, RHI closes it, updates it, and reopens it."));
            Grid.SetColumn(autoText, 1);
            autoRow.Children.Add(autoText);
            left.Children.Add(autoRow);

            var verRow = new Grid { ColumnSpacing = 10 };
            verRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            verRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = 210 });
            verRow.Children.Add(new TextBlock { Text = L("Installed version"), Style = FindStyle("SettingsLabelStyle"), VerticalAlignment = VerticalAlignment.Center });
            _starlitVersionText = new TextBlock { Style = FindStyle("SettingsLabelStyle"), VerticalAlignment = VerticalAlignment.Center, IsTextSelectionEnabled = true };
            Grid.SetColumn(_starlitVersionText, 1);
            verRow.Children.Add(_starlitVersionText);
            right.Children.Add(verRow);

            var buttons = new WrapPanel { HorizontalSpacing = 8, VerticalSpacing = 8 };
            _starlitOpenBtn = MakeSgdbButton(L("Open"), "SettingsPrimaryButtonStyle", "SettingsButtonBlueBrush",
                L("Open Starlit Observatory (downloads it first if needed)."));
            _starlitOpenBtn.Click += (s, e) => UIFactory.Safe(async () => await RunStarlitActionAsync("Open", async () =>
            {
                await _window.DownloadAndOpenStarlitObservatoryAsync(_starlitOpenBtn.XamlRoot);
            }));
            buttons.Children.Add(_starlitOpenBtn);

            _starlitUpdateBtn = MakeSgdbButton(L("Update now"), "SettingsButtonStyle", ResourceKeys.SettingsLabelBrush,
                L("Download Starlit Observatory's latest release now, if it's newer than the downloaded copy."));
            _starlitUpdateBtn.Click += (s, e) => UIFactory.Safe(async () => await RunStarlitActionAsync("Update", UpdateStarlitNowAsync));
            buttons.Children.Add(_starlitUpdateBtn);

            var gitHubBtn = MakeSgdbButton(L("GitHub page"), "SettingsButtonStyle", ResourceKeys.SettingsLabelBrush,
                L("Open Starlit Observatory's GitHub page"));
            gitHubBtn.Click += (s, e) => _ = Windows.System.Launcher.LaunchUriAsync(new Uri(StarlitObservatoryService.RepoUrl));
            buttons.Children.Add(gitHubBtn);

            _starlitRemoveBtn = MakeSgdbButton(L("Remove"), "SettingsDangerButtonStyle", ResourceKeys.AccentRedBrush,
                L("Delete the Starlit Observatory files that RHI downloaded. Exit it from the system tray first if it's running."));
            _starlitRemoveBtn.Click += (s, e) => UIFactory.Safe(async () => await RunStarlitActionAsync("Remove", RemoveStarlitAsync));
            buttons.Children.Add(_starlitRemoveBtn);
            right.Children.Add(buttons);

            _starlitStatus = new TextBlock
            {
                Style = FindStyle("SettingsNoteStyle"),
                TextWrapping = TextWrapping.Wrap,
                Visibility = Visibility.Collapsed,
            };
            right.Children.Add(_starlitStatus);

            // Right after ZeroHook (else after Backup and restore / Game library)
            int at = 1;
            for (int i = 0; i < section.Children.Count; i++)
            {
                if (_zeroHookCard != null && ReferenceEquals(section.Children[i], _zeroHookCard))
                {
                    at = i + 1;
                    break;
                }
                if (section.Children[i] is Border { Child: Panel p }
                    && ((_backupStatus != null && ContainsDeep(p, _backupStatus))
                        || (_customFoldersList != null && p.Children.Contains(_customFoldersList))))
                    at = i + 1;
            }
            section.Children.Insert(Math.Min(at, section.Children.Count), card);
            _starlitCard = card;
            RefreshStarlitObservatoryCard();
        }
        catch (Exception ex)
        {
            _starlitCardFailed = true;
            CrashReporter.Log($"[SettingsHandler.EnsureStarlitObservatoryCard] Failed — {ex.Message}");
        }
    }

    private void RefreshStarlitObservatoryCard()
    {
        if (_starlitCard == null) return;
        try
        {
            var svc = StarlitSvc;
            bool downloaded = svc.IsDownloaded;
            bool pulled = FeatureFlags.IsExperimentalHidden(FeatureFlags.ExperimentalStarlitObservatory);
            string? version = downloaded ? svc.InstalledVersion : null;
            if (_starlitVersionText != null)
            {
                _starlitVersionText.Text = svc.IsUpdating ? L("Updating...")
                    : !downloaded ? L("Not downloaded")
                    : version != null ? "v" + version : L("Downloaded");
                ToolTipService.SetToolTip(_starlitVersionText, downloaded ? L("Downloaded to {0}.", svc.ExePath) : null);
            }
            if (_starlitOpenBtn != null)
            {
                _starlitOpenBtn.Visibility = pulled ? Visibility.Collapsed : Visibility.Visible;
                _starlitOpenBtn.Content = downloaded ? L("Open") : L("Download and open");
            }
            if (_starlitUpdateBtn != null) _starlitUpdateBtn.Visibility = downloaded && !pulled ? Visibility.Visible : Visibility.Collapsed;
            if (_starlitRemoveBtn != null) _starlitRemoveBtn.Visibility = downloaded ? Visibility.Visible : Visibility.Collapsed;
            if (pulled && _starlitStatus != null)
                SetStarlitStatus(L("Starlit Observatory has been taken out of RHI for now. You can still remove the downloaded copy."), error: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            CrashReporter.Log($"[SettingsHandler.RefreshStarlitObservatoryCard] Failed — {ex.Message}");
        }
    }

    private async Task RunStarlitActionAsync(string name, Func<Task> action)
    {
        if (_starlitBusy) return;
        _starlitBusy = true;
        try { await action(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                      or HttpRequestException or TaskCanceledException or System.Runtime.InteropServices.COMException)
        {
            CrashReporter.Log($"[SettingsHandler.StarlitObservatory] {name} failed — {ex.Message}");
            SetStarlitStatus(L("Something went wrong. See the log for details."), error: true);
        }
        finally
        {
            _starlitBusy = false;
            RefreshStarlitObservatoryCard();
        }
    }

    private async Task UpdateStarlitNowAsync()
    {
        var svc = StarlitSvc;
        SetStarlitStatus(L("Checking for a new Starlit Observatory release..."), error: false);
        var before = svc.InstalledVersion;
        await svc.UpdateIfNewerAsync("SettingsHandler.StarlitObservatory");
        var after = svc.InstalledVersion;
        if (!string.Equals(before, after, StringComparison.OrdinalIgnoreCase))
            SetStarlitStatus(L("Updated Starlit Observatory to v{0}.", after), error: false);
        else if (svc.LatestVersion == null)
            SetStarlitStatus(L("Couldn't check Starlit Observatory's latest release on GitHub. Try again later."), error: true);
        else if (string.Equals(svc.LatestVersion, after, StringComparison.OrdinalIgnoreCase))
            SetStarlitStatus(L("Starlit Observatory v{0} is the latest version.", after), error: false);
        else
            SetStarlitStatus(L("Couldn't update Starlit Observatory to v{0}. Try again later.", svc.LatestVersion), error: true);
    }

    private async Task RemoveStarlitAsync()
    {
        var xamlRoot = _starlitRemoveBtn?.XamlRoot ?? _window.Content.XamlRoot;
        var confirm = new ContentDialog
        {
            Title = L("Remove Starlit Observatory?"),
            Content = new TextBlock
            {
                Text = L("This deletes the Starlit Observatory files that RHI downloaded. If you turned on its background tracker, turn that off inside Starlit Observatory first."),
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 460,
            },
            PrimaryButtonText = L("Remove"),
            CloseButtonText = L("Cancel"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = xamlRoot,
            RequestedTheme = ElementTheme.Dark,
        };
        if (await DialogService.ShowSafeAsync(confirm) != ContentDialogResult.Primary) return;
        var refusal = await Task.Run(() => StarlitSvc.Remove());
        if (refusal != null)
        {
            SetStarlitStatus(refusal, error: true);
            return;
        }
        CrashReporter.Log("[SettingsHandler.StarlitObservatory] Removed");
        SetStarlitStatus(L("Removed Starlit Observatory."), error: false);
    }

    private void SetStarlitStatus(string text, bool error)
    {
        if (_starlitStatus == null) return;
        _starlitStatus.Text = text;
        _starlitStatus.Foreground = UIFactory.Brush(error ? ResourceKeys.AccentRedBrush : ResourceKeys.TextSecondaryBrush);
        _starlitStatus.Visibility = Visibility.Visible;
    }
}
