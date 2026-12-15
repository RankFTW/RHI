using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public partial class SettingsHandler
{
    // ── Nexus Mods (personal API key) ─────────────────────────────────────────

    private const string NexusApiKeysPageUrl = "https://next.nexusmods.com/settings/api-keys";

    /// <summary>
    /// Refreshes the Nexus status text and button states based on current settings.
    /// Called on settings page open and after connect/disconnect.
    /// </summary>
    public void RefreshNexusStatus()
    {
        var key       = ViewModel.Settings.NexusApiKey;
        var username  = ViewModel.Settings.NexusUsername;
        var isPremium = ViewModel.Settings.NexusIsPremium;

        bool connected = !string.IsNullOrEmpty(key) && !string.IsNullOrEmpty(username);

        if (connected)
        {
            var tier = isPremium ? L("Premium") : L("Free");
            _window.NexusStatusText.Text = L("Connected as {0} ({1})", username, tier);
            _window.NexusStatusText.Foreground = UIFactory.Brush(
                isPremium ? ResourceKeys.AccentGreenBrush : ResourceKeys.TextSecondaryBrush);
            _window.NexusDisconnectRow.Visibility = Microsoft.UI.Xaml.Visibility.Visible;
            _window.NexusConnectBtn.Content = L("Change key");
        }
        else
        {
            _window.NexusStatusText.Text = L("Not connected");
            _window.NexusStatusText.Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush);
            _window.NexusDisconnectRow.Visibility = Microsoft.UI.Xaml.Visibility.Collapsed;
            _window.NexusConnectBtn.Content = L("Add key");
        }

        // NXM handler status
        bool nxmRegistered = NxmProtocolHandler.IsRegistered();
        _window.NxmStatusText.Text = nxmRegistered ? L("RHI is the active nxm:// handler") : L("Not registered");
        _window.NxmStatusText.Foreground = UIFactory.Brush(
            nxmRegistered ? ResourceKeys.AccentGreenBrush : ResourceKeys.TextSecondaryBrush);
        _window.NxmRegisterBtn.Content = nxmRegistered ? L("Unregister") : L("Register");
    }

    public async void NexusConnectBtn_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        try
        {
            var nexusDl = App.Services.GetRequiredService<NexusDownloadService>();

            var panel = new StackPanel { Spacing = 10, MinWidth = 400 };
            panel.Children.Add(new TextBlock
            {
                Text = L("Paste your personal API key from Nexus Mods (at the bottom of the API Keys page). Premium accounts download RenoDX and Luma mods directly inside RHI; free accounts jump straight to the file download page."),
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12,
                Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
            });

            var linkBtn = new HyperlinkButton
            {
                Content = L("Open Nexus Mods API Keys page"),
                NavigateUri = new Uri(NexusApiKeysPageUrl),
                Padding = new Thickness(0),
            };
            panel.Children.Add(linkBtn);

            var keyBox = new PasswordBox
            {
                PlaceholderText = L("Paste your personal API key..."),
                Password = ViewModel.Settings.NexusApiKey ?? "",
            };
            panel.Children.Add(keyBox);

            var dialog = new ContentDialog
            {
                Title = L("Nexus Mods API Key"),
                Content = panel,
                PrimaryButtonText = L("Save"),
                CloseButtonText = L("Cancel"),
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = _window.Content.XamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };

            var result = await DialogService.ShowSafeAsync(dialog);
            if (result != ContentDialogResult.Primary) return;

            var enteredKey = keyBox.Password?.Trim() ?? "";
            if (string.IsNullOrEmpty(enteredKey))
            {
                _window.NexusStatusText.Text = L("Please enter an API key.");
                _window.NexusStatusText.Foreground = UIFactory.Brush(ResourceKeys.AccentRedBrush);
                return;
            }

            _window.NexusConnectBtn.IsEnabled = false;
            _window.NexusStatusText.Text = L("Validating API key...");
            _window.NexusStatusText.Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush);

            NexusUserInfo? info = null;
            try { info = await Task.Run(() => nexusDl.ValidateApiKeyAsync(enteredKey)); }
            catch (Exception ex) { CrashReporter.Log($"[SettingsHandler.NexusConnectBtn_Click] Validate failed — {ex.Message}"); }

            _window.NexusConnectBtn.IsEnabled = true;

            if (info == null)
            {
                _window.NexusStatusText.Text = L("API key was rejected by Nexus Mods. Check the key and try again.");
                _window.NexusStatusText.Foreground = UIFactory.Brush(ResourceKeys.AccentRedBrush);
                return;
            }

            ViewModel.Settings.NexusApiKey    = enteredKey;
            ViewModel.Settings.NexusIsPremium = info.IsPremium;
            ViewModel.Settings.NexusUsername  = info.Name;
            ViewModel.SaveSettingsPublic();

            RefreshNexusStatus();
            CrashReporter.Log($"[SettingsHandler.NexusConnectBtn_Click] Connected with personal API key as {info.Name} (Premium={info.IsPremium})");
        }
        catch (Exception unhandledEx)
        {
            _window.NexusConnectBtn.IsEnabled = true;
            CrashReporter.Log($"[SettingsHandler.NexusConnectBtn_Click] Unhandled error — {unhandledEx.Message}\n{unhandledEx.StackTrace}");
        }
    }

    public void NexusDisconnectBtn_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        ViewModel.Settings.NexusApiKey    = "";
        ViewModel.Settings.NexusIsPremium = false;
        ViewModel.Settings.NexusUsername  = "";
        ViewModel.SaveSettingsPublic();
        RefreshNexusStatus();
        CrashReporter.Log("[SettingsHandler.NexusDisconnectBtn_Click] Disconnected from Nexus Mods");
    }

    public async void NxmRegisterBtn_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        try
        {
            bool currentlyRegistered = NxmProtocolHandler.IsRegistered();

            if (currentlyRegistered)
            {
                NxmProtocolHandler.UnregisterProtocolHandler();
                CrashReporter.Log("[SettingsHandler.NxmRegisterBtn_Click] Unregistered nxm:// handler");
            }
            else
            {
                // Warn if another app already owns the handler
                if (NxmProtocolHandler.AnyHandlerRegistered())
                {
                    var result = await DialogService.ShowSafeAsync(new ContentDialog
                    {
                        Title = L("NXM Protocol Handler"),
                        Content = L("Another application (e.g. Vortex or MO2) is already registered as the nxm:// handler. Registering RHI will replace it. Continue?"),
                        PrimaryButtonText = L("Register RHI"),
                        CloseButtonText = L("Cancel"),
                        XamlRoot = _window.Content.XamlRoot,
                        RequestedTheme = Microsoft.UI.Xaml.ElementTheme.Dark,
                    });
                    if (result != ContentDialogResult.Primary) return;
                }

                try
                {
                    NxmProtocolHandler.RegisterProtocolHandler();
                    CrashReporter.Log("[SettingsHandler.NxmRegisterBtn_Click] Registered nxm:// handler");
                }
                catch (Exception ex)
                {
                    await DialogService.ShowSafeAsync(new ContentDialog
                    {
                        Title = L("NXM Registration Failed"),
                        Content = L("Could not register the nxm:// handler: {0}", ex.Message),
                        CloseButtonText = L("OK"),
                        XamlRoot = _window.Content.XamlRoot,
                        RequestedTheme = Microsoft.UI.Xaml.ElementTheme.Dark,
                    });
                    return;
                }
            }

            RefreshNexusStatus();
        }
        catch (Exception unhandledEx)
        {
            CrashReporter.Log($"[SettingsHandler.NxmRegisterBtn_Click] Unhandled error — {unhandledEx.Message}\n{unhandledEx.StackTrace}");
        }
    }

    // ── GitHub OAuth ──────────────────────────────────────────────────────────

    public void RefreshGitHubStatus()
    {
        // If the token was cleared at startup due to 401, make sure the in-memory values are also cleared
        if (App._gitHubTokenExpiredOnStartup)
        {
            ViewModel.Settings.GitHubOAuthToken = "";
            ViewModel.Settings.GitHubUsername   = "";
        }

        var token    = ViewModel.Settings.GitHubOAuthToken;
        var username = ViewModel.Settings.GitHubUsername;
        bool connected = !string.IsNullOrEmpty(token);

        // Check if a PAT file is active
        var patPath = RhiPaths.Combine("github_api.txt");
        bool hasPat = System.IO.File.Exists(patPath);

        // Update the PAT status text to show file state
        if (hasPat && GitHubTokenHandler.TokenRejected)
        {
            _window.GitHubPatStatusText.Text = GitHubPatRejectedText;
            _window.GitHubPatStatusText.Foreground = UIFactory.Brush(ResourceKeys.AccentAmberDimBrush);
            _window.GitHubPatStatusText.Visibility = Microsoft.UI.Xaml.Visibility.Visible;
        }
        else if (hasPat && GitHubPatStatusShowsRejection())
        {
            // A rejection shown earlier is out of date once the token works again
            _window.GitHubPatStatusText.Visibility = Microsoft.UI.Xaml.Visibility.Collapsed;
        }
        // Otherwise leave it: the status line above already says "Using PAT · 5,000 req/hr", so this line
        // only shows a message a button just set (saved, cleared, errors)

        if (App._gitHubTokenExpiredOnStartup)
        {
            _window.GitHubStatusText.Text       = L("GitHub sign-in expired. Add a token below to restore the 5,000 req/hr limit.");
            _window.GitHubStatusText.Foreground = UIFactory.Brush(ResourceKeys.AccentAmberDimBrush);
            _window.GitHubDisconnectRow.Visibility = Microsoft.UI.Xaml.Visibility.Collapsed;
        }
        else if (connected)
        {
            var display = string.IsNullOrEmpty(username) ? "GitHub" : $"@{username}";
            // Sign-in was removed; existing sessions keep working until signed out
            _window.GitHubStatusText.Text       = L("Signed in as {0} · 5,000 req/hr. Sign-in is no longer offered: sign out and add a token instead.", display);
            _window.GitHubStatusText.Foreground = UIFactory.Brush(ResourceKeys.AccentGreenBrush);
            _window.GitHubDisconnectRow.Visibility = Microsoft.UI.Xaml.Visibility.Visible;
        }
        else
        {
            _window.GitHubStatusText.Text       = hasPat ? L("Using PAT · 5,000 req/hr") : L("Not connected · 60 req/hr");
            _window.GitHubStatusText.Foreground = hasPat ? UIFactory.Brush(ResourceKeys.AccentGreenBrush) : UIFactory.Brush(ResourceKeys.TextTertiaryBrush);
            _window.GitHubDisconnectRow.Visibility = Microsoft.UI.Xaml.Visibility.Collapsed;
        }
    }

    private static string GitHubPatRejectedText =>
        L("GitHub rejected this token (expired or revoked), so RHI isn't using it. Generate a new one and save it here.");

    private bool GitHubPatStatusShowsRejection() =>
        _window.GitHubPatStatusText.Visibility == Microsoft.UI.Xaml.Visibility.Visible
        && _window.GitHubPatStatusText.Text == GitHubPatRejectedText;

    public void GitHubDisconnectBtn_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        var http = App.Services.GetRequiredService<HttpClient>();

        ViewModel.Settings.GitHubOAuthToken = "";
        ViewModel.Settings.GitHubUsername   = "";
        ViewModel.SaveSettingsPublic();

        // Clear token from DevUnlockService and HttpClient
        // Reset the DevUnlockService cache so it re-reads from disk (may find a file-based token)
        DevUnlockService.ResetTokenCache();
        var fileToken = DevUnlockService.GitHubApiToken; // re-reads github_api.txt / unlock.txt
        GitHubAuthService.ApplyTokenToHttpClient(http, fileToken);

        CrashReporter.Log("[SettingsHandler.GitHubDisconnectBtn_Click] GitHub OAuth token removed");
        RefreshGitHubStatus();
    }

    public async void GitHubPatSaveBtn_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        try
        {
            var pat = _window.GitHubPatBox.Text?.Trim() ?? "";
            if (string.IsNullOrEmpty(pat))
            {
                _window.GitHubPatStatusText.Text = L("Please enter a token first.");
                _window.GitHubPatStatusText.Foreground = UIFactory.Brush(ResourceKeys.AccentRedBrush);
                _window.GitHubPatStatusText.Visibility = Microsoft.UI.Xaml.Visibility.Visible;
                return;
            }

            // Basic format check
            if (!pat.StartsWith("ghp_", StringComparison.OrdinalIgnoreCase) &&
                !pat.StartsWith("github_pat_", StringComparison.OrdinalIgnoreCase))
            {
                _window.GitHubPatStatusText.Text = L("Token should start with ghp_ or github_pat_");
                _window.GitHubPatStatusText.Foreground = UIFactory.Brush(ResourceKeys.AccentAmberDimBrush);
                _window.GitHubPatStatusText.Visibility = Microsoft.UI.Xaml.Visibility.Visible;
            }

            _window.GitHubPatSaveBtn.IsEnabled = false;
            _window.GitHubPatSaveBtn.Content = L("Validating...");

            // Validate, save to github_api.txt and apply (shared with the first-run screen)
            var (ok, username, error) = await GitHubTokenSetup.ValidateAndSaveAsync(App.Services.GetRequiredService<HttpClient>(), pat);

            _window.GitHubPatSaveBtn.IsEnabled = true;
            _window.GitHubPatSaveBtn.Content = L("Save");

            if (!ok)
            {
                _window.GitHubPatStatusText.Text = error ?? L("Token validation failed — check the token and try again.");
                _window.GitHubPatStatusText.Foreground = UIFactory.Brush(ResourceKeys.AccentRedBrush);
                _window.GitHubPatStatusText.Visibility = Microsoft.UI.Xaml.Visibility.Visible;
                return;
            }

            ViewModel.RestartPeriodicUpdateCheckTimer(); // checks every hour with a token, 4 h without

            _window.GitHubPatBox.Text = "";
            _window.GitHubPatStatusText.Text = username != null
                ? L("PAT saved — authenticated as @{0}", username)
                : L("PAT saved and applied.");
            _window.GitHubPatStatusText.Foreground = UIFactory.Brush(ResourceKeys.AccentGreenBrush);
            _window.GitHubPatStatusText.Visibility = Microsoft.UI.Xaml.Visibility.Visible;

            CrashReporter.Log($"[SettingsHandler.GitHubPatSave] PAT saved to github_api.txt (user={username ?? "unknown"})");
            RefreshGitHubStatus();
        }
        catch (Exception unhandledEx)
        {
            CrashReporter.Log($"[SettingsHandler.GitHubPatSaveBtn_Click] Unhandled error — {unhandledEx.Message}\n{unhandledEx.StackTrace}");
        }
    }

    public void GitHubPatClearBtn_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        try
        {
            var path = RhiPaths.Combine("github_api.txt");
            if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
        }
        catch (Exception ex)
        {
            _window.GitHubPatStatusText.Text = L("Failed to clear: {0}", ex.Message);
            _window.GitHubPatStatusText.Foreground = UIFactory.Brush(ResourceKeys.AccentRedBrush);
            _window.GitHubPatStatusText.Visibility = Microsoft.UI.Xaml.Visibility.Visible;
            return;
        }

        // Revert HttpClient to OAuth token if present, else unauthenticated
        DevUnlockService.ResetTokenCache();
        var http = App.Services.GetRequiredService<HttpClient>();
        var oauthToken = ViewModel.Settings.GitHubOAuthToken;
        GitHubAuthService.ApplyTokenToHttpClient(http, string.IsNullOrEmpty(oauthToken) ? null : oauthToken);
        ViewModel.RestartPeriodicUpdateCheckTimer(); // checks every hour with a token, 4 h without

        _window.GitHubPatBox.Text = "";
        _window.GitHubPatStatusText.Text = L("PAT cleared.");
        _window.GitHubPatStatusText.Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush);
        _window.GitHubPatStatusText.Visibility = Microsoft.UI.Xaml.Visibility.Visible;

        CrashReporter.Log("[SettingsHandler.GitHubPatClear] github_api.txt removed");
        RefreshGitHubStatus();
    }
}
