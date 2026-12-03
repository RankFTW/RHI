// SettingsHandler.ZeroHook.cs -- "ZeroHook" card in Settings › Tools & Maintenance (after Backup and restore).
// ZeroHook is a system-wide third-party tool opened from the top bar (MainWindow.ZeroHook.cs). The card has:
// left = Show in top bar (default on) and Automatic updates (off by default: ZeroHook updates itself);
// right = installed version + Open / Update now / GitHub page / Remove, and the old ZeroHook.exe Auto-Run note.
// Built in C# (XAML constraint), inserted the first time Settings opens and refreshed on each open.

using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public partial class SettingsHandler
{
    private Border? _zeroHookCard;
    private TextBlock? _zeroHookVersionText;
    private TextBlock? _zeroHookStatus;
    private TextBlock? _zeroHookLegacyNote;
    private Button? _zeroHookOpenBtn;
    private Button? _zeroHookUpdateBtn;
    private Button? _zeroHookRemoveBtn;
    private bool _zeroHookCardFailed;
    private bool _zeroHookBusy;

    private static IZeroHookService ZeroHookSvc => App.Services.GetRequiredService<IZeroHookService>();

    private void EnsureZeroHookCard()
    {
        if (_zeroHookCard != null) { RefreshZeroHookCard(); return; }
        if (_zeroHookCardFailed) return;
        try
        {
            StackPanel? section = null;
            foreach (var child in _window.SettingsCardsPanel.Children)
                if (child is StackPanel sp && sp.Tag is string t && t == "Section:Tools") { section = sp; break; }
            if (section == null)
            {
                _zeroHookCardFailed = true;
                CrashReporter.Log("[SettingsHandler.EnsureZeroHookCard] Tools section not found — card not added");
                return;
            }

            var card = new Border { Style = FindStyle("SettingsCardStyle") };
            var body = new StackPanel { Spacing = 10 };
            card.Child = body;
            body.Children.Add(MakeCardHead("ZeroHook",
                L("GS's tool, recommended by RHI, that stops overlays and background bloat hooking into your games. Open it from the top bar."),
                L("ZeroHook stops overlays (Steam, Discord, NVIDIA and AMD capture, RTSS and others) and background bloat from hooking "
                  + "into your games, and shows which DLLs a running game has loaded. RHI downloads it from GS's GitHub release, checks "
                  + "it against the release's checksum and opens it as administrator. What you block applies to the whole PC, and "
                  + "ZeroHook's Restore buttons undo it. Blocking NVIDIA's capture also turns off the NVIDIA overlay features that need "
                  + "it, such as Instant Replay and RTX HDR.")));

            body.Children.Add(MakeTwoColumns(out var left, out var right));

            left.Children.Add(MakeZeroHookOnOffRow(L("Show in top bar"), ViewModel.Settings.ShowZeroHookInTopBar,
                L("Show ZeroHook in the top bar, after Shaders & Addons."),
                on =>
                {
                    ViewModel.Settings.ShowZeroHookInTopBar = on;
                    _window.RefreshZeroHookNavItem();
                }, "ShowInTopBar"));
            left.Children.Add(MakeZeroHookOnOffRow(L("Automatic updates"), ViewModel.Settings.ZeroHookAutoUpdate,
                L("ZeroHook updates itself. Turn this on to have RHI also download each new release when it starts and every 4 hours."),
                on => ViewModel.Settings.ZeroHookAutoUpdate = on, "AutomaticUpdates"));

            // Installed version
            var verRow = new Grid { ColumnSpacing = 10 };
            verRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            verRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = 210 });
            verRow.Children.Add(new TextBlock { Text = L("Installed version"), Style = FindStyle("SettingsLabelStyle"), VerticalAlignment = VerticalAlignment.Center });
            _zeroHookVersionText = new TextBlock { Style = FindStyle("SettingsLabelStyle"), VerticalAlignment = VerticalAlignment.Center, IsTextSelectionEnabled = true };
            Grid.SetColumn(_zeroHookVersionText, 1);
            verRow.Children.Add(_zeroHookVersionText);
            right.Children.Add(verRow);

            var buttons = new WrapPanel { HorizontalSpacing = 8, VerticalSpacing = 8 };
            _zeroHookOpenBtn = MakeSgdbButton(L("Open"), "SettingsPrimaryButtonStyle", "SettingsButtonBlueBrush",
                L("Open ZeroHook as administrator (downloads it first if needed). Its blocks apply to the whole PC; undo them with its Restore buttons."));
            _zeroHookOpenBtn.Click += async (s, e) => await RunZeroHookActionAsync("Open", async () =>
            {
                await _window.DownloadAndOpenZeroHookAsync(_zeroHookOpenBtn.XamlRoot);
            });
            buttons.Children.Add(_zeroHookOpenBtn);

            _zeroHookUpdateBtn = MakeSgdbButton(L("Update now"), "SettingsButtonStyle", ResourceKeys.SettingsLabelBrush,
                L("Download ZeroHook's latest release now, if it's newer than the downloaded copy."));
            _zeroHookUpdateBtn.Click += async (s, e) => await RunZeroHookActionAsync("Update", UpdateZeroHookNowAsync);
            buttons.Children.Add(_zeroHookUpdateBtn);

            var gitHubBtn = MakeSgdbButton(L("GitHub page"), "SettingsButtonStyle", ResourceKeys.SettingsLabelBrush,
                L("Open ZeroHook's GitHub page"));
            gitHubBtn.Click += (s, e) => _ = Windows.System.Launcher.LaunchUriAsync(new Uri(ZeroHookService.RepoUrl));
            buttons.Children.Add(gitHubBtn);

            _zeroHookRemoveBtn = MakeSgdbButton(L("Remove"), "SettingsDangerButtonStyle", ResourceKeys.AccentRedBrush,
                L("Delete the ZeroHook that RHI downloaded. Its Auto-Run runs ZeroHook's own copy and keeps going: "
                  + "turn it off and undo its blocks in ZeroHook first if you want them gone too."));
            _zeroHookRemoveBtn.Click += async (s, e) => await RunZeroHookActionAsync("Remove", RemoveZeroHookAsync);
            buttons.Children.Add(_zeroHookRemoveBtn);
            right.Children.Add(buttons);

            _zeroHookLegacyNote = new TextBlock
            {
                Text = L("Auto-Run is still using the old ZeroHook.exe, which RHI no longer updates. Open ZeroHook and turn "
                     + "Auto-Run off and on again to switch it to the new version."),
                Style = FindStyle("SettingsNoteStyle"),
                Foreground = UIFactory.Brush(ResourceKeys.AccentAmberBrush),
                TextWrapping = TextWrapping.Wrap,
                Visibility = Visibility.Collapsed,
            };
            right.Children.Add(_zeroHookLegacyNote);

            _zeroHookStatus = new TextBlock
            {
                Style = FindStyle("SettingsNoteStyle"),
                TextWrapping = TextWrapping.Wrap,
                Visibility = Visibility.Collapsed,
            };
            right.Children.Add(_zeroHookStatus);

            // After Backup and restore (else after the Game library card, else right after the heading)
            int at = 1;
            for (int i = 0; i < section.Children.Count; i++)
                if (section.Children[i] is Border { Child: Panel p }
                    && ((_backupStatus != null && ContainsDeep(p, _backupStatus))
                        || (_customFoldersList != null && p.Children.Contains(_customFoldersList))))
                    at = i + 1;
            section.Children.Insert(Math.Min(at, section.Children.Count), card);
            _zeroHookCard = card;
            RefreshZeroHookCard();
        }
        catch (Exception ex)
        {
            _zeroHookCardFailed = true;
            CrashReporter.Log($"[SettingsHandler.EnsureZeroHookCard] Failed — {ex.Message}");
        }
    }

    /// <summary>True when <paramref name="target"/> is somewhere inside <paramref name="panel"/> (cards nest columns).</summary>
    private static bool ContainsDeep(Panel panel, UIElement target)
    {
        foreach (var c in panel.Children)
        {
            if (ReferenceEquals(c, target)) return true;
            if (c is Panel inner && ContainsDeep(inner, target)) return true;
            if (c is Border { Child: Panel bp } && ContainsDeep(bp, target)) return true;
        }
        return false;
    }

    private Grid MakeZeroHookOnOffRow(string label, bool value, string tooltip, Action<bool> set, string logName)
    {
        var row = new Grid { ColumnSpacing = 10 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = 210 });
        row.Children.Add(new TextBlock { Text = label, Style = FindStyle("SettingsLabelStyle"), VerticalAlignment = VerticalAlignment.Center });
        var combo = new ComboBox { Style = FindStyle("SettingsComboStyle") };
        combo.Items.Add(new ComboBoxItem { Content = L("Off") });
        combo.Items.Add(new ComboBoxItem { Content = L("On") });
        combo.SelectedIndex = value ? 1 : 0;
        ToolTipService.SetToolTip(combo, tooltip);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(combo, label);
        combo.SelectionChanged += (s, e) =>
        {
            try
            {
                if (combo.SelectedIndex < 0) return;
                bool on = combo.SelectedIndex == 1;
                set(on);
                ViewModel.SaveSettingsPublic();
                CrashReporter.Log($"[SettingsHandler.ZeroHook] {logName}: {(on ? "On" : "Off")}");
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
            {
                CrashReporter.Log($"[SettingsHandler.ZeroHook] {logName} failed — {ex.Message}");
            }
        };
        Grid.SetColumn(combo, 1);
        row.Children.Add(combo);
        return row;
    }

    private void RefreshZeroHookCard()
    {
        if (_zeroHookCard == null) return;
        try
        {
            var svc = ZeroHookSvc;
            bool downloaded = svc.IsDownloaded;
            bool pulled = FeatureFlags.IsExperimentalHidden(FeatureFlags.ExperimentalZeroHook);
            string? version = downloaded ? svc.InstalledVersion : null;
            if (_zeroHookVersionText != null)
            {
                _zeroHookVersionText.Text = svc.IsUpdating ? L("Updating...")
                    : !downloaded ? L("Not downloaded")
                    : version != null ? "v" + version : L("Downloaded");
                ToolTipService.SetToolTip(_zeroHookVersionText, downloaded ? L("Downloaded to {0}.", svc.ScriptPath) : null);
            }
            if (_zeroHookOpenBtn != null)
            {
                _zeroHookOpenBtn.Visibility = pulled ? Visibility.Collapsed : Visibility.Visible;
                _zeroHookOpenBtn.Content = downloaded ? L("Open") : L("Download and open");
            }
            if (_zeroHookUpdateBtn != null) _zeroHookUpdateBtn.Visibility = svc.HasScript && !pulled ? Visibility.Visible : Visibility.Collapsed;
            if (_zeroHookRemoveBtn != null) _zeroHookRemoveBtn.Visibility = downloaded ? Visibility.Visible : Visibility.Collapsed;
            if (_zeroHookLegacyNote != null)
            {
                _zeroHookLegacyNote.Visibility = svc.HasLegacyExe && svc.LegacyAutoRunInUse == true ? Visibility.Visible : Visibility.Collapsed;
                if (svc.HasLegacyExe && svc.LegacyAutoRunInUse == null) _ = RecheckZeroHookLegacyAsync(svc);
            }
            if (pulled && _zeroHookStatus != null)
                SetZeroHookStatus(L("ZeroHook has been taken out of RHI for now. You can still remove the downloaded copy."), error: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            CrashReporter.Log($"[SettingsHandler.RefreshZeroHookCard] Failed — {ex.Message}");
        }
    }

    /// <summary>Checks the old exe's Auto-Run off the UI thread, then refreshes the card.</summary>
    private async Task RecheckZeroHookLegacyAsync(IZeroHookService svc)
    {
        try
        {
            await svc.CheckLegacyExeAsync("SettingsHandler.ZeroHook");
            if (_window.LifetimeToken.IsCancellationRequested) return;
            _window.DispatcherQueue?.TryEnqueue(() =>
            {
                if (_zeroHookLegacyNote != null)
                    _zeroHookLegacyNote.Visibility = svc.HasLegacyExe && svc.LegacyAutoRunInUse == true ? Visibility.Visible : Visibility.Collapsed;
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            CrashReporter.Log($"[SettingsHandler.ZeroHook] Old exe check failed — {ex.Message}");
        }
    }

    /// <summary>Runs a button action one at a time, logging failures, then refreshes the card.</summary>
    private async Task RunZeroHookActionAsync(string name, Func<Task> action)
    {
        if (_zeroHookBusy) return;
        _zeroHookBusy = true;
        try { await action(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                      or HttpRequestException or TaskCanceledException or System.Runtime.InteropServices.COMException)
        {
            CrashReporter.Log($"[SettingsHandler.ZeroHook] {name} failed — {ex.Message}");
            SetZeroHookStatus(L("Something went wrong. See the log for details."), error: true);
        }
        finally
        {
            _zeroHookBusy = false;
            RefreshZeroHookCard();
        }
    }

    private async Task UpdateZeroHookNowAsync()
    {
        var svc = ZeroHookSvc;
        SetZeroHookStatus(L("Checking for a new ZeroHook release..."), error: false);
        var before = svc.InstalledVersion;
        await svc.UpdateIfNewerAsync("SettingsHandler.ZeroHook");
        var after = svc.InstalledVersion;
        if (!string.Equals(before, after, StringComparison.OrdinalIgnoreCase))
            SetZeroHookStatus(L("Updated ZeroHook to v{0}.", after), error: false);
        else if (svc.LatestVersion == null)
            SetZeroHookStatus(L("Couldn't check ZeroHook's latest release on GitHub. Try again later."), error: true);
        else if (string.Equals(svc.LatestVersion, after, StringComparison.OrdinalIgnoreCase))
            SetZeroHookStatus(L("ZeroHook v{0} is the latest version.", after), error: false);
        else
            SetZeroHookStatus(L("Couldn't update ZeroHook to v{0}. Try again later.", svc.LatestVersion), error: true);
    }

    private async Task RemoveZeroHookAsync()
    {
        var xamlRoot = _zeroHookRemoveBtn?.XamlRoot ?? _window.Content.XamlRoot;
        var confirm = new ContentDialog
        {
            Title = L("Remove ZeroHook?"),
            Content = new TextBlock
            {
                Text = L("This deletes the ZeroHook that RHI downloaded. It doesn't undo what ZeroHook blocked, and its Auto-Run "
                     + "keeps running ZeroHook's own copy: use its Restore buttons and turn Auto-Run off there first if you "
                     + "want those gone too."),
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
        var refusal = await Task.Run(() => ZeroHookSvc.Remove());
        if (refusal != null)
        {
            SetZeroHookStatus(refusal, error: true);
            return;
        }
        CrashReporter.Log("[SettingsHandler.ZeroHook] Removed");
        SetZeroHookStatus(L("Removed ZeroHook."), error: false);
    }

    private void SetZeroHookStatus(string text, bool error)
    {
        if (_zeroHookStatus == null) return;
        _zeroHookStatus.Text = text;
        _zeroHookStatus.Foreground = UIFactory.Brush(error ? ResourceKeys.AccentRedBrush : ResourceKeys.TextSecondaryBrush);
        _zeroHookStatus.Visibility = Visibility.Visible;
    }
}
