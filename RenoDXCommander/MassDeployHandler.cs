using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

/// <summary>
/// Handles mass INI deployment and preset installation across all games.
/// Extracted from SettingsHandler to isolate the deployment concern.
/// </summary>
public class MassDeployHandler
{
    private readonly MainWindow _window;
    private readonly IOptiScalerService _optiScalerService;

    public MassDeployHandler(MainWindow window)
    {
        _window = window;
        _optiScalerService = App.Services.GetRequiredService<IOptiScalerService>();
    }

    internal static bool Eligible(GameCardViewModel card, GameStatus status, bool preset = false) =>
        status is GameStatus.Installed or GameStatus.UpdateAvailable
        && !string.IsNullOrWhiteSpace(card.InstallPath) && (preset || !card.IsHidden);

    internal static bool EligibleForRsIni(GameCardViewModel card, Func<string, string, bool> keepUpdated) =>
        Eligible(card, card.RsStatus) && keepUpdated(card.GameName, card.Source ?? "");

    internal sealed record PresetBatch(List<(GameCardViewModel Card, List<string> Paths)> Copied, int Full, int Failed)
    {
        internal int Partial => Copied.Count - Full;

        internal async Task ApplyShadersAsync(Func<GameCardViewModel, IEnumerable<string>, Task> apply)
        {
            foreach (var (card, paths) in Copied)
            {
                try { await apply(card, paths); }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[MassPresetInstall] Shader install failed for '{card.GameName}' — {ex.Message}");
                }
            }
        }
    }

    internal static PresetBatch CopyBatch(IEnumerable<GameCardViewModel> cards, IReadOnlyList<string> presets)
    {
        var copied = new List<(GameCardViewModel, List<string>)>();
        int full = 0, failed = 0;
        foreach (var card in cards)
        {
            var paths = PresetPopupHelper.CopyPresets(presets, card.InstallPath);
            if (paths.Count == 0) { failed++; continue; }
            if (paths.Count == presets.Count) full++;
            copied.Add((card, paths));
        }
        return new(copied, full, failed);
    }

    public async void MassDeployRsIni_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            // Hidden games are left alone; games whose reshade.ini is locked (Keep reshade.ini updated off) are skipped
            var vm = _window.ViewModel;
            var eligible = vm.AllCards.Where(c => EligibleForRsIni(c, vm.GetKeepRsIniUpdated)).ToList();
            var confirmDialog = new ContentDialog
            {
                Title = L("Confirm Mass Deployment"),
                Content = L("This will deploy ReShade.ini to {0} game(s) with ReShade installed (hidden games and games with Keep reshade.ini updated off are skipped).\n\nCustom hotkey and screenshot path settings are preserved.\n\nContinue?", eligible.Count),
                PrimaryButtonText = L("Deploy"),
                CloseButtonText = L("Cancel"),
                XamlRoot = _window.Content.XamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };
            if (await DialogService.ShowSafeAsync(confirmDialog) != ContentDialogResult.Primary) return;

            int count = 0, skippedBridges = 0;
            var overlayHotkey = _window.ViewModel.Settings.OverlayHotkey;
            var screenshotHotkey = _window.ViewModel.Settings.ScreenshotHotkey;
        
            await Task.Run(() =>
            {
                foreach (var card in eligible)
                {
                    try
                    {
                        var gameName = card.GameName;
                        var installPath = card.InstallPath;
                        if (AuxInstallService.HasBridgeReShade(installPath))
                        {
                            skippedBridges++;
                            continue;
                        }
                        var actualScreenshotPath = _window.BuildScreenshotSavePath(gameName);
                        AuxInstallService.RedeployReShadeIni(installPath, gameName, card.RequiresVulkanInstall,
                            actualScreenshotPath, overlayHotkey, screenshotHotkey);
                        count++;
                    }
                    catch (Exception ex)
                    {
                        CrashReporter.Log($"[MassDeployRsIni] Failed for '{card.GameName}' — {ex.Message}");
                    }
                }
            });
            CrashReporter.Log($"[MassDeployRsIni] Deployed reshade.ini to {count} game(s)");
            await ShowDeployResult("ReShade.ini", count, skippedBridges);
        }
        catch (Exception unhandledEx)
        {
            CrashReporter.Log($"[MassDeployHandler.MassDeployRsIni_Click] Unhandled error — {unhandledEx.Message}\n{unhandledEx.StackTrace}");
        }
    }

    public async void MassDeployUlIni_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var eligible = _window.ViewModel.AllCards.Where(c => Eligible(c, c.UlStatus)).ToList();
            var confirmDialog = new ContentDialog
            {
                Title = L("Confirm Mass Deployment"),
                Content = L("This will deploy relimiter.ini to {0} game(s) with ReLimiter installed.\n\nContinue?", eligible.Count),
                PrimaryButtonText = L("Deploy"),
                CloseButtonText = L("Cancel"),
                XamlRoot = _window.Content.XamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };
            if (await DialogService.ShowSafeAsync(confirmDialog) != ContentDialogResult.Primary) return;

            int count = 0;
            await Task.Run(() =>
            {
                foreach (var card in eligible)
                {
                    try
                    {
                        AuxInstallService.CopyUlIni(card.InstallPath, MainViewModel.UlInstalledMajor(card));
                        count++;
                    }
                    catch (Exception ex)
                    {
                        CrashReporter.Log($"[MassDeployUlIni] Failed for '{card.GameName}' — {ex.Message}");
                    }
                }
            });
            CrashReporter.Log($"[MassDeployUlIni] Deployed relimiter.ini to {count} game(s)");
            await ShowDeployResult("relimiter.ini", count);
        }
        catch (Exception unhandledEx)
        {
            CrashReporter.Log($"[MassDeployHandler.MassDeployUlIni_Click] Unhandled error — {unhandledEx.Message}\n{unhandledEx.StackTrace}");
        }
    }

    public async void MassDeployDcIni_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var eligible = _window.ViewModel.AllCards.Where(c => Eligible(c, c.DcStatus)).ToList();
            var confirmDialog = new ContentDialog
            {
                Title = L("Confirm Mass Deployment"),
                Content = L("This will deploy DisplayCommander.ini to {0} game(s) with Display Commander installed.\n\nContinue?", eligible.Count),
                PrimaryButtonText = L("Deploy"),
                CloseButtonText = L("Cancel"),
                XamlRoot = _window.Content.XamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };
            if (await DialogService.ShowSafeAsync(confirmDialog) != ContentDialogResult.Primary) return;

            int count = 0;
            await Task.Run(() =>
            {
                foreach (var card in eligible)
                {
                    try
                    {
                        AuxInstallService.CopyDcIni(card.InstallPath);
                        count++;
                    }
                    catch (Exception ex)
                    {
                        CrashReporter.Log($"[MassDeployDcIni] Failed for '{card.GameName}' — {ex.Message}");
                    }
                }
            });
            CrashReporter.Log($"[MassDeployDcIni] Deployed DisplayCommander.ini to {count} game(s)");
            await ShowDeployResult("DisplayCommander.ini", count);
        }
        catch (Exception unhandledEx)
        {
            CrashReporter.Log($"[MassDeployHandler.MassDeployDcIni_Click] Unhandled error — {unhandledEx.Message}\n{unhandledEx.StackTrace}");
        }
    }

    public async void MassDeployOsIni_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            int count = 0;
            var sourceIni = Services.OptiScalerService.OsIniPath;
            if (!File.Exists(sourceIni))
            {
                CrashReporter.Log("[MassDeployOsIni] No OptiScaler.ini found in INIs folder — aborting");
                await ShowDeployResult("OptiScaler.ini", 0);
                return;
            }

            var eligible = _window.ViewModel.AllCards.Where(c => Eligible(c, c.OsStatus)).ToList();
            var confirmDialog = new ContentDialog
            {
                Title = L("Confirm Mass Deployment"),
                Content = L("This will deploy OptiScaler.ini to {0} game(s) with OptiScaler installed.\n\nContinue?", eligible.Count),
                PrimaryButtonText = L("Deploy"),
                CloseButtonText = L("Cancel"),
                XamlRoot = _window.Content.XamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };
            if (await DialogService.ShowSafeAsync(confirmDialog) != ContentDialogResult.Primary) return;

            var osHotkey = _window.ViewModel.Settings.OsHotkey;
            var osGpuType = _window.ViewModel.Settings.OsGpuType;
            var osDlssInputs = _window.ViewModel.Settings.OsDlssInputs;
            await Task.Run(() =>
            {
                foreach (var card in eligible)
                {
                    try
                    {
                        _optiScalerService.CopyIniToGame(card, osHotkey, osGpuType, osDlssInputs);
                        count++;
                    }
                    catch (Exception ex)
                    {
                        CrashReporter.Log($"[MassDeployOsIni] Failed for '{card.GameName}' — {ex.Message}");
                    }
                }
            });
            CrashReporter.Log($"[MassDeployOsIni] Deployed OptiScaler.ini to {count} game(s)");
            await ShowDeployResult("OptiScaler.ini", count);
        }
        catch (Exception unhandledEx)
        {
            CrashReporter.Log($"[MassDeployHandler.MassDeployOsIni_Click] Unhandled error — {unhandledEx.Message}\n{unhandledEx.StackTrace}");
        }
    }

    private async Task ShowDeployResult(string iniName, int count, int skippedBridges = 0)
    {
        var message = count > 0 || skippedBridges > 0
            ? "✅ " + L("Deployed {0} to {1} game(s).", iniName, count)
            : L("No games found with the corresponding component installed.");
        if (skippedBridges > 0)
            message += "\n" + L("Skipped games using NR Nexus Bridge: {0}.", skippedBridges);
        var dialog = new ContentDialog
        {
            Title = L("Mass INI Deployment"),
            Content = message,
            CloseButtonText = L("OK"),
            XamlRoot = _window.Content.XamlRoot,
            RequestedTheme = ElementTheme.Dark,
        };
        await DialogService.ShowSafeAsync(dialog);
    }

    public async Task MassPresetInstall_ClickAsync(XamlRoot xamlRoot)
    {
        // ── 1. Show preset picker ────────────────────────────────────────────
        var selectedPresets = await PresetPopupHelper.ShowAsync(xamlRoot);
        if (selectedPresets == null || selectedPresets.Count == 0) return;

        // ── 2. Show game picker — list all games with ReShade installed ──────
        var rsGames = _window.ViewModel.AllCards
            .Where(c => Eligible(c, c.RsStatus, preset: true))
            .OrderBy(c => c.GameName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (rsGames.Count == 0)
        {
            var noGamesDialog = new ContentDialog
            {
                Title = L("No Games Available"),
                Content = L("No games with ReShade installed were found. Install ReShade on at least one game first."),
                CloseButtonText = L("OK"),
                XamlRoot = xamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };
            await DialogService.ShowSafeAsync(noGamesDialog);
            return;
        }

        var gamePanel = new StackPanel { Spacing = 4 };
        var gameCheckBoxes = new List<(GameCardViewModel Card, CheckBox Box)>();

        // Select All / Deselect All buttons
        var selectAllBtn = new Button
        {
            Content = L("Select All"),
            FontSize = 11,
            Padding = new Thickness(8, 4, 8, 4),
            Margin = new Thickness(0, 0, 8, 8),
        };
        var deselectAllBtn = new Button
        {
            Content = L("Deselect All"),
            FontSize = 11,
            Padding = new Thickness(8, 4, 8, 4),
            Margin = new Thickness(0, 0, 0, 8),
        };
        var btnRow = new StackPanel { Orientation = Orientation.Horizontal };
        btnRow.Children.Add(selectAllBtn);
        btnRow.Children.Add(deselectAllBtn);
        gamePanel.Children.Add(btnRow);

        var duplicates = rsGames.GroupBy(c => c.GameName, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var card in rsGames)
        {
            var cb = new CheckBox
            {
                Content = duplicates.Contains(card.GameName)
                    ? $"{card.GameName} ({(string.IsNullOrWhiteSpace(card.Source) ? card.InstallPath : card.Source)})"
                    : card.GameName,
                IsChecked = false,
                FontSize = 12,
                Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
                Margin = new Thickness(0, 2, 0, 2),
            };
            gameCheckBoxes.Add((card, cb));
            gamePanel.Children.Add(cb);
        }

        selectAllBtn.Click += (s, ev) => { foreach (var (_, cb) in gameCheckBoxes) cb.IsChecked = true; };
        deselectAllBtn.Click += (s, ev) => { foreach (var (_, cb) in gameCheckBoxes) cb.IsChecked = false; };

        var gameScrollViewer = new ScrollViewer
        {
            Content = gamePanel,
            MaxHeight = 400,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };

        var gameDialog = new ContentDialog
        {
            Title = L("Select Games — {0}", string.Join(", ", selectedPresets)),
            Content = gameScrollViewer,
            PrimaryButtonText = L("Deploy"),
            IsPrimaryButtonEnabled = false,
            CloseButtonText = L("Cancel"),
            XamlRoot = xamlRoot,
            RequestedTheme = ElementTheme.Dark,
            MinWidth = 500,
        };

        // Enable Deploy only when at least one game is ticked
        foreach (var (_, box) in gameCheckBoxes)
        {
            box.Checked += (s, ev) => gameDialog.IsPrimaryButtonEnabled = gameCheckBoxes.Any(cb => cb.Box.IsChecked == true);
            box.Unchecked += (s, ev) => gameDialog.IsPrimaryButtonEnabled = gameCheckBoxes.Any(cb => cb.Box.IsChecked == true);
        }

        var gameResult = await DialogService.ShowSafeAsync(gameDialog);
        if (gameResult != ContentDialogResult.Primary) return;

        // ── 3. Deploy presets to selected games ──────────────────────────────
        var selectedGames = gameCheckBoxes
            .Where(cb => cb.Box.IsChecked == true)
            .Select(cb => cb.Card)
            .ToList();

        if (selectedGames.Count == 0) return;
        var batch = await Task.Run(() => CopyBatch(selectedGames, selectedPresets));
        CrashReporter.Log($"[MassPresetInstall] Full={batch.Full}, partial={batch.Partial}, failed={batch.Failed}");
        var summary = L("Games with all presets copied: {0}\nGames with some presets copied: {1}\nGames with no presets copied: {2}",
            batch.Full, batch.Partial, batch.Failed);
        bool offerShaders = batch.Copied.Count > 0;
        var shaderDialog = new ContentDialog
        {
            Title = offerShaders ? L("Install Shaders?") : L("Preset deployment failed"),
            Content = offerShaders ? summary + "\n\n" + L("Install shaders for the presets that were copied?") : summary,
            PrimaryButtonText = offerShaders ? L("Yes") : "",
            CloseButtonText = offerShaders ? L("No") : L("OK"),
            XamlRoot = xamlRoot,
            RequestedTheme = ElementTheme.Dark,
        };

        var shaderResult = await DialogService.ShowSafeAsync(shaderDialog);
        if (shaderResult == ContentDialogResult.Primary)
        {
            var requirements = _window.ViewModel.NewPresetBatch();
            var failures = new List<string>();
            await batch.ApplyShadersAsync(async (card, paths) =>
            {
                var result = await _window.ViewModel.ApplyPresetShadersAsync(card, paths, requirements);
                if (!result.Completed) failures.Add($"{card.GameName} ({card.Source}) — {result.FormatIncompleteReason()}");
            });
            if (failures.Count > 0)
                await DialogService.ShowSafeAsync(new ContentDialog
                {
                    Title = L("Shader deployment failed: {0}", failures.Count),
                    Content = string.Join(Environment.NewLine, failures.Take(10)),
                    CloseButtonText = L("OK"),
                    XamlRoot = xamlRoot,
                    RequestedTheme = ElementTheme.Dark,
                });

            // Rebuild overrides panel if the currently selected game was one of the targets
            if (_window.ViewModel.SelectedGame is { } selectedCard
                && batch.Copied.Any(result => result.Card == selectedCard))
            {
                _window.BuildOverridesPanel(selectedCard);
            }
        }
    }
}
