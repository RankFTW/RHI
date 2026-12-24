// MainWindow.Console.Builder.cs -- cascading click-to-build command bar for the in-app Console drawer
// plus the multi-step "replace <from> <to>" bulk command (uninstall <from> across all games that have it,
// then install <to> on those same games).

using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    private ComboBox? _cbAction;
    private ComboBox? _cbArg1;
    private ComboBox? _cbArg2;
    private ComboBox? _cbTarget;
    private bool _cbUpdating;

    private static readonly string[] BuilderActions =
    [
        "install", "uninstall", "replace", "update",
        "status", "driver-settings", "dlss", "settings",
        "check-updates", "list", "refresh", "driver-status",
        "tune", "shaders", "display-mode",
    ];

    private static readonly string[] BuilderComponents =
    [
        "reshade", "renodx", "luma", "relimiter", "display-commander",
        "optiscaler", "dxvk", "hsf", "rtx-encore", "universal-mfg",
        "mfg-unlock", "dlssg-2030", "nr-nexus", "unity-upscaler-bridge",
        "hdr-bridge", "bfi-presenter", "asi-loader", "dgvoodoo2",
    ];

    private static readonly string[] BuilderDriverSettings =
    [
        "(read current)", "--fps", "--vsync", "--low-latency", "--power",
        "--present-method", "--bg-fps", "--smooth-motion", "--reset --force",
    ];

    private static readonly string[] BuilderGlobalSettings =
    [
        "--global-present-method dxgi", "--global-present-method auto", "--global-present-method native",
        "--global-dxvk-as-native standard", "--global-dxvk-as-native alternative", "--global-dxvk-as-native off",
        "--global-bg-fps 30", "--global-bg-fps 60", "--global-bg-fps off",
        "--reshade-banner hidden", "--reshade-banner shown",
        "--beta on", "--beta off",
    ];

    private FrameworkElement BuildConsoleCommandBuilderBar()
    {
        var bar = new Border
        {
            Padding = new Thickness(12, 5, 12, 5),
            Background = UIFactory.Brush(ResourceKeys.SurfaceHeaderBrush),
            BorderBrush = UIFactory.Brush(ResourceKeys.BorderSubtleBrush),
            BorderThickness = new Thickness(0, 1, 0, 0),
        };

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
        };

        row.Children.Add(new TextBlock
        {
            Text = L("Command:"),
            FontSize = 11,
            Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 2, 0),
        });

        ComboBox MakeCombo(string placeholder, double minW, double maxW) => new()
        {
            PlaceholderText = placeholder,
            FontSize = 11.5,
            Height = 28,
            MinHeight = 28,
            MinWidth = minW,
            MaxWidth = maxW,
            CornerRadius = new CornerRadius(5),
            MaxDropDownHeight = 320,
            VerticalAlignment = VerticalAlignment.Center,
        };

        _cbAction = MakeCombo(L("Action..."), 125, 160);
        _cbAction.ItemsSource = BuilderActions;
        _cbAction.SelectionChanged += (_, _) => OnBuilderActionChanged();
        row.Children.Add(_cbAction);

        _cbArg1 = MakeCombo(L("Component..."), 145, 200);
        _cbArg1.Visibility = Visibility.Collapsed;
        _cbArg1.SelectionChanged += (_, _) => OnBuilderArg1Changed();
        row.Children.Add(_cbArg1);

        _cbArg2 = MakeCombo(L("Value..."), 145, 220);
        _cbArg2.Visibility = Visibility.Collapsed;
        _cbArg2.SelectionChanged += (_, _) => SyncBuilderToInput();
        row.Children.Add(_cbArg2);

        _cbTarget = MakeCombo(L("Target..."), 160, 280);
        _cbTarget.Visibility = Visibility.Collapsed;
        _cbTarget.SelectionChanged += (_, _) => SyncBuilderToInput();
        row.Children.Add(_cbTarget);

        bar.Child = row;
        return bar;
    }

    private void RefreshBuilderTargets(bool includeAllGames)
    {
        if (_cbTarget == null) return;
        var prev = _cbTarget.SelectedItem as string;
        var items = new List<string>();
        var selectedName = ViewModel.SelectedGame?.GameName;
        items.Add(!string.IsNullOrEmpty(selectedName)
            ? $"Selected: {selectedName}"
            : L("Selected game"));
        if (includeAllGames)
            items.Add("All games (--all)");
        foreach (var name in ViewModel.AllCards.Select(c => c.GameName).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
            items.Add(name);

        _cbTarget.ItemsSource = items;
        if (prev != null && items.Contains(prev))
            _cbTarget.SelectedItem = prev;
        else
            _cbTarget.SelectedIndex = 0;
    }

    private void OnBuilderActionChanged()
    {
        if (_cbUpdating || _cbAction == null || _cbArg1 == null || _cbArg2 == null || _cbTarget == null) return;
        _cbUpdating = true;
        try
        {
            var action = _cbAction.SelectedItem as string;
            _cbArg1.Visibility = Visibility.Collapsed;
            _cbArg2.Visibility = Visibility.Collapsed;
            _cbTarget.Visibility = Visibility.Collapsed;
            _cbArg1.ItemsSource = null;
            _cbArg2.ItemsSource = null;

            switch (action)
            {
                case "install":
                case "uninstall":
                    _cbArg1.PlaceholderText = L("Component...");
                    _cbArg1.ItemsSource = BuilderComponents;
                    _cbArg1.SelectedIndex = 0;
                    _cbArg1.Visibility = Visibility.Visible;
                    RefreshBuilderTargets(includeAllGames: true);
                    _cbTarget.Visibility = Visibility.Visible;
                    break;

                case "replace":
                    _cbArg1.PlaceholderText = L("From...");
                    _cbArg1.ItemsSource = BuilderComponents;
                    _cbArg1.SelectedItem = "relimiter";
                    _cbArg1.Visibility = Visibility.Visible;
                    _cbArg2.PlaceholderText = L("To...");
                    _cbArg2.ItemsSource = BuilderComponents;
                    _cbArg2.SelectedItem = "display-commander";
                    _cbArg2.Visibility = Visibility.Visible;
                    break;

                case "update":
                    _cbArg1.PlaceholderText = L("Component...");
                    _cbArg1.ItemsSource = BuilderComponents;
                    _cbArg1.SelectedIndex = 0;
                    _cbArg1.Visibility = Visibility.Visible;
                    RefreshBuilderTargets(includeAllGames: false);
                    _cbTarget.Visibility = Visibility.Visible;
                    break;

                case "status":
                    RefreshBuilderTargets(includeAllGames: false);
                    _cbTarget.Visibility = Visibility.Visible;
                    break;

                case "driver-settings":
                    _cbArg1.PlaceholderText = L("Setting...");
                    _cbArg1.ItemsSource = BuilderDriverSettings;
                    _cbArg1.SelectedIndex = 0;
                    _cbArg1.Visibility = Visibility.Visible;
                    RefreshBuilderTargets(includeAllGames: false);
                    _cbTarget.Visibility = Visibility.Visible;
                    break;

                case "dlss":
                    _cbArg1.PlaceholderText = L("Sub-action...");
                    _cbArg1.ItemsSource = new[] { "status", "quick-apply", "restore", "versions" };
                    _cbArg1.SelectedIndex = 0;
                    _cbArg1.Visibility = Visibility.Visible;
                    RefreshBuilderTargets(includeAllGames: false);
                    _cbTarget.Visibility = Visibility.Visible;
                    break;

                case "settings":
                    _cbArg1.PlaceholderText = L("Sub-action...");
                    _cbArg1.ItemsSource = new[] { "get", "set" };
                    _cbArg1.SelectedIndex = 0;
                    _cbArg1.Visibility = Visibility.Visible;
                    break;

                case "tune":
                    _cbArg1.PlaceholderText = L("Sub-action...");
                    _cbArg1.ItemsSource = new[] { "presets" };
                    _cbArg1.SelectedIndex = 0;
                    _cbArg1.Visibility = Visibility.Visible;
                    break;

                case "shaders":
                    _cbArg1.PlaceholderText = L("Sub-action...");
                    _cbArg1.ItemsSource = new[] { "list", "deploy" };
                    _cbArg1.SelectedIndex = 0;
                    _cbArg1.Visibility = Visibility.Visible;
                    break;

                case "display-mode":
                    _cbArg1.PlaceholderText = L("Sub-action...");
                    _cbArg1.ItemsSource = new[] { "list" };
                    _cbArg1.SelectedIndex = 0;
                    _cbArg1.Visibility = Visibility.Visible;
                    break;
            }
        }
        finally
        {
            _cbUpdating = false;
        }
        SyncBuilderToInput();
    }

    private void OnBuilderArg1Changed()
    {
        if (_cbUpdating || _cbAction == null || _cbArg1 == null || _cbArg2 == null || _cbTarget == null) return;
        _cbUpdating = true;
        try
        {
            var action = _cbAction.SelectedItem as string;
            var arg1 = _cbArg1.SelectedItem as string;

            if (action == "driver-settings")
            {
                string[]? vals = arg1 switch
                {
                    "--fps"            => ["off", "60", "90", "120", "144", "165", "240"],
                    "--vsync"          => ["global", "App Controlled", "Force Off", "Force On", "Fast Sync"],
                    "--low-latency"    => ["Off", "On", "Ultra"],
                    "--power"          => ["Optimal Performance", "Adaptive", "Maximum Performance"],
                    "--present-method" => ["global", "auto", "native", "dxgi"],
                    "--bg-fps"         => ["global", "off", "20", "30", "60"],
                    "--smooth-motion"  => ["Off", "On"],
                    _                  => null,
                };
                if (vals != null)
                {
                    _cbArg2.PlaceholderText = L("Value...");
                    _cbArg2.ItemsSource = vals;
                    _cbArg2.SelectedIndex = 0;
                    _cbArg2.Visibility = Visibility.Visible;
                }
                else
                {
                    _cbArg2.Visibility = Visibility.Collapsed;
                    _cbArg2.ItemsSource = null;
                }
            }
            else if (action == "dlss")
            {
                _cbTarget.Visibility = arg1 == "versions" ? Visibility.Collapsed : Visibility.Visible;
            }
            else if (action == "settings")
            {
                if (arg1 == "set")
                {
                    _cbArg2.PlaceholderText = L("Option...");
                    _cbArg2.ItemsSource = BuilderGlobalSettings;
                    _cbArg2.SelectedIndex = 0;
                    _cbArg2.Visibility = Visibility.Visible;
                }
                else
                {
                    _cbArg2.Visibility = Visibility.Collapsed;
                    _cbArg2.ItemsSource = null;
                }
            }
            else if (action == "shaders")
            {
                if (arg1 == "deploy")
                {
                    RefreshBuilderTargets(includeAllGames: false);
                    _cbTarget.Visibility = Visibility.Visible;
                }
                else
                {
                    _cbTarget.Visibility = Visibility.Collapsed;
                }
            }
        }
        finally
        {
            _cbUpdating = false;
        }
        SyncBuilderToInput();
    }

    private void SyncBuilderToInput()
    {
        if (_cbUpdating || _cbAction == null || _consoleInputBox == null) return;
        var action = _cbAction.SelectedItem as string;
        if (string.IsNullOrEmpty(action)) return;

        var arg1 = _cbArg1?.Visibility == Visibility.Visible ? _cbArg1.SelectedItem as string : null;
        var arg2 = _cbArg2?.Visibility == Visibility.Visible ? _cbArg2.SelectedItem as string : null;
        var rawTarget = _cbTarget?.Visibility == Visibility.Visible ? _cbTarget.SelectedItem as string : null;

        bool isAll = rawTarget == "All games (--all)";
        string? game = null;
        if (!isAll && !string.IsNullOrEmpty(rawTarget))
        {
            game = rawTarget.StartsWith("Selected: ", StringComparison.Ordinal)
                ? rawTarget["Selected: ".Length..]
                : rawTarget == L("Selected game")
                    ? ViewModel.SelectedGame?.GameName
                    : rawTarget;
        }

        string Quote(string s) => s.Contains(' ') ? $"\"{s}\"" : s;
        string QuotedGame() => string.IsNullOrEmpty(game) ? "\"<game>\"" : $"\"{game}\"";

        string cmd = action switch
        {
            "install" or "uninstall" when isAll && !string.IsNullOrEmpty(arg1)
                => $"bulk-{action} {arg1} --all",
            "install" or "uninstall" or "update" when !string.IsNullOrEmpty(arg1)
                => $"{action} {arg1} {QuotedGame()}",
            "replace" when !string.IsNullOrEmpty(arg1) && !string.IsNullOrEmpty(arg2)
                => $"replace {arg1} {arg2}",
            "status" => $"status {QuotedGame()}",
            "driver-settings" when arg1 == "(read current)" || string.IsNullOrEmpty(arg1)
                => $"driver-settings {QuotedGame()}",
            "driver-settings" when arg1 == "--reset --force"
                => $"driver-settings {QuotedGame()} --reset --force",
            "driver-settings" when !string.IsNullOrEmpty(arg2)
                => $"driver-settings {QuotedGame()} {arg1} {Quote(arg2)}",
            "dlss" when arg1 == "versions" => "dlss versions",
            "dlss" when !string.IsNullOrEmpty(arg1) => $"dlss {arg1} {QuotedGame()}",
            "settings" when arg1 == "set" && !string.IsNullOrEmpty(arg2) => $"settings set {arg2}",
            "settings" => "settings get",
            "shaders" when arg1 == "deploy" => $"shaders deploy {QuotedGame()}",
            "shaders" => "shaders list",
            "tune" => "tune presets",
            "display-mode" => "display-mode list",
            _ => action,
        };

        _consoleInputBox.Text = cmd;
    }

    /// <summary>
    /// Uninstalls <paramref name="fromComp"/> from every game that currently has it installed,
    /// then installs <paramref name="toComp"/> on those same games.
    /// </summary>
    private async Task ExecuteConsoleReplaceAsync(string fromComp, string toComp)
    {
        if (ControlTargets.Find(fromComp) is not { } fromTarget)
        {
            AddConsoleEntryInternal($"Unknown component '{fromComp}'.", ConsoleEntryKind.Error, appendToUi: true);
            return;
        }
        if (ControlTargets.Find(toComp) is not { } toTarget)
        {
            AddConsoleEntryInternal($"Unknown component '{toComp}'.", ConsoleEntryKind.Error, appendToUi: true);
            return;
        }

        var installedGames = ViewModel.AllCards
            .Where(c => IsComponentInstalled(c, fromTarget.AppId))
            .Select(c => c.GameName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (installedGames.Count == 0)
        {
            AddConsoleEntryInternal($"No games currently have {fromTarget.Name} installed.", ConsoleEntryKind.Warning, appendToUi: true);
            return;
        }

        AddConsoleEntryInternal($"Found {installedGames.Count} game(s) with {fromTarget.Name}. Uninstalling {fromTarget.Name}...", ConsoleEntryKind.Output, appendToUi: true);
        UpdateConsoleCount();
        ScrollConsoleToBottom();

        var gamesArg = string.Join(";", installedGames);
        var unReq = new ControlRequest(ControlPipe.ProtocolVersion, "bulk-uninstall",
            Component: fromTarget.Name, Options: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["games"] = gamesArg });
        var unReply = await RunControlRequestAsync(unReq);
        if (!unReply.Ok)
        {
            AddConsoleEntryInternal($"[{unReply.Error?.Code ?? "error"}] {unReply.Error?.Message}", ConsoleEntryKind.Error, appendToUi: true);
            return;
        }

        var succeededNames = new List<string>();
        if (unReply.Result is JsonObject unObj && unObj["results"] is JsonArray unArr)
        {
            foreach (var item in unArr.OfType<JsonObject>())
            {
                var st = item["status"]?.GetValue<string>();
                var gn = item["game"]?.GetValue<string>();
                if (!string.IsNullOrEmpty(gn) && st is "uninstalled" or "changed" or "ok")
                    succeededNames.Add(gn);
            }
        }
        if (succeededNames.Count == 0)
            succeededNames.AddRange(installedGames);

        AddConsoleEntryInternal($"Uninstalled {fromTarget.Name} from {succeededNames.Count} game(s). Installing {toTarget.Name}...", ConsoleEntryKind.Output, appendToUi: true);
        UpdateConsoleCount();
        ScrollConsoleToBottom();

        var inReq = new ControlRequest(ControlPipe.ProtocolVersion, "bulk-install",
            Component: toTarget.Name, Options: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["games"] = string.Join(";", succeededNames) });
        var inReply = await RunControlRequestAsync(inReq);
        if (!inReply.Ok)
        {
            AddConsoleEntryInternal($"[{inReply.Error?.Code ?? "error"}] {inReply.Error?.Message}", ConsoleEntryKind.Error, appendToUi: true);
            return;
        }
        if (inReply.Result != null)
        {
            var json = inReply.Result.ToJsonString(ConsoleJsonOpts);
            foreach (var line in json.Split('\n'))
                AddConsoleEntryInternal(line.TrimEnd('\r'), ConsoleEntryKind.Output, appendToUi: true);
        }
    }
}
