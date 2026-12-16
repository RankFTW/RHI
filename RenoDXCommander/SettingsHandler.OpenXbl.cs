// SettingsHandler.OpenXbl.cs -- the OpenXBL key under the Xbox switch in Settings › Overlay & Achievements ›
// Achievements: the user's own free xbl.io API key, used for Xbox achievements the Xbox app no longer keeps
// on this PC. Same pattern as the SteamGridDB key (SettingsHandler.SteamGridDb.cs): checked before saving,
// kept in %LocalAppData%\RHI\openxbl_api.txt (OpenXblService), never in settings.json.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public partial class SettingsHandler
{
    private TextBox? _xblKeyBox;
    private TextBlock? _xblStatus;
    private Button? _xblSaveBtn;
    private Button? _xblClearBtn;
    private bool _xblValidating;

    /// <summary>Adds the OpenXBL key row, its status line and buttons to the Xbox column.</summary>
    private void AddOpenXblRows(StackPanel col)
    {
        var row = new Grid { ColumnSpacing = 10 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = 210 });
        row.Children.Add(new TextBlock
        {
            Text = L("OpenXBL key"),
            Style = FindStyle("SettingsLabelStyle"),
            VerticalAlignment = VerticalAlignment.Center,
        });
        var inner = new Grid { ColumnSpacing = 6 };
        inner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        inner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _xblKeyBox = new TextBox { Style = FindStyle("SettingsTextBoxStyle"), IsSpellCheckEnabled = false };
        ToolTipService.SetToolTip(_xblKeyBox,
            L("Optional. The Xbox app no longer keeps achievements on this PC for newer games. With your own free "
            + "OpenXBL API key RHI reads them from your Xbox account instead.\n"
            + "Paste the key, then press Enter or Save. The saved key isn't shown again; paste a new one to replace it."));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_xblKeyBox, L("OpenXBL API key"));
        _xblKeyBox.KeyDown += (s, e) =>
        {
            if (e.Key != Windows.System.VirtualKey.Enter) return;
            e.Handled = true;
            _ = SaveOpenXblKeyAsync(fromButton: false);
        };
        _xblKeyBox.LostFocus += (s, e) => _ = SaveOpenXblKeyAsync(fromButton: false);
        inner.Children.Add(_xblKeyBox);
        _xblSaveBtn = MakeSgdbButton(L("Save"), "SettingsButtonStyle", ResourceKeys.SettingsLabelBrush, L("Check the key with OpenXBL and save it."));
        _xblSaveBtn.Click += (s, e) => _ = SaveOpenXblKeyAsync(fromButton: true);
        Grid.SetColumn(_xblSaveBtn, 1);
        inner.Children.Add(_xblSaveBtn);
        Grid.SetColumn(inner, 1);
        row.Children.Add(inner);
        col.Children.Add(row);

        _xblStatus = new TextBlock { Style = FindStyle("SettingsNoteStyle"), TextWrapping = TextWrapping.Wrap };
        col.Children.Add(_xblStatus);

        var buttons = new WrapPanel { HorizontalSpacing = 8, VerticalSpacing = 8 };
        var link = new HyperlinkButton
        {
            Content = L("Get a free API key"),
            NavigateUri = new Uri(OpenXblService.ApiKeyPage),
            FontSize = 12,
            MinHeight = 30,
            Padding = new Thickness(12, 5, 12, 5),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Background = UIFactory.Brush(ResourceKeys.SurfaceOverlayBrush),
            BorderBrush = UIFactory.Brush(ResourceKeys.BorderStrongBrush),
            Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
        };
        ToolTipService.SetToolTip(link, L("Opens xbl.io. Sign in with your Xbox account, then copy your personal API key and paste it above. "
            + "The key is yours alone: don't share it."));
        buttons.Children.Add(link);
        _xblClearBtn = MakeSgdbButton(L("Remove"), "SettingsDangerButtonStyle", ResourceKeys.AccentRedBrush, L("Remove the saved OpenXBL key."));
        _xblClearBtn.Click += (s, e) =>
        {
            OpenXblService.ClearKey();
            if (_xblKeyBox != null) _xblKeyBox.Text = "";
            RefreshOpenXblStatus();
            SetXblStatus(L("Key removed."), ResourceKeys.TextTertiaryBrush);
            _window.AchievementsSettingChanged();
        };
        buttons.Children.Add(_xblClearBtn);
        col.Children.Add(buttons);
        RefreshOpenXblStatus();
    }

    private void SetXblStatus(string text, string brushKey)
    {
        if (_xblStatus == null) return;
        _xblStatus.Text = text;
        _xblStatus.Foreground = UIFactory.Brush(brushKey);
        _xblStatus.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RefreshOpenXblStatus()
    {
        if (_xblKeyBox == null) return;
        var key = OpenXblService.ApiKey;
        _xblKeyBox.PlaceholderText = key == null ? L("Paste your key") : L("Saved (ends in {0})", Tail(key));
        if (_xblClearBtn != null) _xblClearBtn.Visibility = key == null ? Visibility.Collapsed : Visibility.Visible;
        if (_xblValidating) return;
        if (key == null) SetXblStatus(L("No key saved. Xbox achievements come only from the Xbox app's data on this PC."), ResourceKeys.TextTertiaryBrush);
        else if (OpenXblService.Gamertag is { } tag) SetXblStatus(L("Key saved for {0}. Xbox achievements are read from your Xbox account.", tag), ResourceKeys.AccentGreenBrush);
        else SetXblStatus(L("Key saved. Xbox achievements are read from your Xbox account."), ResourceKeys.AccentGreenBrush);
    }

    /// <summary>Checks the typed key with OpenXBL and saves it (Enter, leaving the box, or Save).</summary>
    private async Task SaveOpenXblKeyAsync(bool fromButton)
    {
        if (_xblKeyBox == null || _xblValidating) return;
        try
        {
            var typed = _xblKeyBox.Text?.Trim() ?? "";
            if (typed.Length == 0)
            {
                if (fromButton) SetXblStatus(L("Paste a key first."), ResourceKeys.AccentAmberDimBrush);
                return;
            }
            if (string.Equals(typed, OpenXblService.ApiKey, StringComparison.Ordinal))
            {
                _xblKeyBox.Text = "";
                RefreshOpenXblStatus();
                return;
            }

            _xblValidating = true;
            if (_xblSaveBtn != null) { _xblSaveBtn.IsEnabled = false; _xblSaveBtn.Content = L("Checking..."); }
            SetXblStatus(L("Checking the key with OpenXBL..."), ResourceKeys.TextTertiaryBrush);
            var token = _window.LifetimeToken;
            var (status, gamertag) = await Task.Run(() => OpenXblService.ValidateKeyAsync(typed, token));
            if (_window.IsShuttingDown) return;
            _xblValidating = false;

            switch (status)
            {
                case OpenXblService.Status.Ok:
                    if (OpenXblService.SaveKey(typed, gamertag) is { } err)
                    {
                        SetXblStatus(L("Couldn't save the key: {0}", err), ResourceKeys.AccentRedBrush);
                        return;
                    }
                    _xblKeyBox.Text = "";
                    RefreshOpenXblStatus();
                    _window.AchievementsSettingChanged();
                    break;
                case OpenXblService.Status.BadKey:
                    SetXblStatus(L("OpenXBL didn't accept this key. Check you copied all of it."), ResourceKeys.AccentRedBrush);
                    break;
                case OpenXblService.Status.RateLimited:
                    SetXblStatus(L("OpenXBL's hourly request limit is used up. Try again later."), ResourceKeys.AccentAmberDimBrush);
                    break;
                case OpenXblService.Status.Offline:
                    SetXblStatus(L("Couldn't reach OpenXBL to check the key. Check your connection and try again."), ResourceKeys.AccentAmberDimBrush);
                    break;
                default:
                    SetXblStatus(L("OpenXBL sent an unexpected reply. Try again later."), ResourceKeys.AccentAmberDimBrush);
                    break;
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[SettingsHandler.SaveOpenXblKeyAsync] {ex.GetType().Name}: {ex.Message}");
            SetXblStatus(L("Couldn't check the key."), ResourceKeys.AccentRedBrush);
        }
        finally
        {
            _xblValidating = false;
            if (_xblSaveBtn != null && !_window.IsShuttingDown) { _xblSaveBtn.IsEnabled = true; _xblSaveBtn.Content = L("Save"); }
        }
    }
}
