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
    private Action? _drawerBuilderRefreshTargets;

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
        var (bar, refresh) = CreateConsoleCommandBuilderBar(() => _consoleInputBox, cardStyle: false);
        _drawerBuilderRefreshTargets = refresh;
        return bar;
    }

    internal (FrameworkElement Bar, Action RefreshTargets) CreateConsoleCommandBuilderBar(Func<TextBox?> getInputBox, bool cardStyle)
    {
        bool updating = false;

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

        var cbAction = MakeCombo(L("Action..."), 125, 160);
        cbAction.ItemsSource = BuilderActions;
        row.Children.Add(cbAction);

        var cbArg1 = MakeCombo(L("Component..."), 145, 200);
        cbArg1.Visibility = Visibility.Collapsed;
        row.Children.Add(cbArg1);

        var cbArg2 = MakeCombo(L("Value..."), 145, 220);
        cbArg2.Visibility = Visibility.Collapsed;
        row.Children.Add(cbArg2);

        var cbTarget = MakeCombo(L("Target..."), 160, 280);
        cbTarget.Visibility = Visibility.Collapsed;
        row.Children.Add(cbTarget);

        void RefreshTargets(bool includeAllGames)
        {
            var prev = cbTarget.SelectedItem as string;
            var items = new List<string>();
            var selectedName = ViewModel.SelectedGame?.GameName;
            items.Add(!string.IsNullOrEmpty(selectedName)
                ? $"Selected: {selectedName}"
                : L("Selected game"));
            if (includeAllGames)
                items.Add("All games (--all)");
            foreach (var name in ViewModel.AllCards.Select(c => c.GameName).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
                items.Add(name);

            cbTarget.ItemsSource = items;
            if (prev != null && !prev.StartsWith("Selected: ", StringComparison.Ordinal) && items.Contains(prev))
                cbTarget.SelectedItem = prev;
            else
                cbTarget.SelectedIndex = 0;
        }

        void SyncToInput()
        {
            var inputBox = getInputBox();
            if (updating || inputBox == null) return;
            var action = cbAction.SelectedItem as string;
            if (string.IsNullOrEmpty(action)) return;

            var arg1 = cbArg1.Visibility == Visibility.Visible ? cbArg1.SelectedItem as string : null;
            var arg2 = cbArg2.Visibility == Visibility.Visible ? cbArg2.SelectedItem as string : null;
            var rawTarget = cbTarget.Visibility == Visibility.Visible ? cbTarget.SelectedItem as string : null;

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

            inputBox.Text = cmd;
        }

        cbAction.SelectionChanged += (_, _) =>
        {
            if (updating) return;
            updating = true;
            try
            {
                var action = cbAction.SelectedItem as string;
                cbArg1.Visibility = Visibility.Collapsed;
                cbArg2.Visibility = Visibility.Collapsed;
                cbTarget.Visibility = Visibility.Collapsed;
                cbArg1.ItemsSource = null;
                cbArg2.ItemsSource = null;

                switch (action)
                {
                    case "install":
                    case "uninstall":
                        cbArg1.PlaceholderText = L("Component...");
                        cbArg1.ItemsSource = BuilderComponents;
                        cbArg1.SelectedIndex = 0;
                        cbArg1.Visibility = Visibility.Visible;
                        RefreshTargets(includeAllGames: true);
                        cbTarget.Visibility = Visibility.Visible;
                        break;

                    case "replace":
                        cbArg1.PlaceholderText = L("From...");
                        cbArg1.ItemsSource = BuilderComponents;
                        cbArg1.SelectedItem = "relimiter";
                        cbArg1.Visibility = Visibility.Visible;
                        cbArg2.PlaceholderText = L("To...");
                        cbArg2.ItemsSource = BuilderComponents;
                        cbArg2.SelectedItem = "display-commander";
                        cbArg2.Visibility = Visibility.Visible;
                        break;

                    case "update":
                        cbArg1.PlaceholderText = L("Component...");
                        cbArg1.ItemsSource = BuilderComponents;
                        cbArg1.SelectedIndex = 0;
                        cbArg1.Visibility = Visibility.Visible;
                        RefreshTargets(includeAllGames: false);
                        cbTarget.Visibility = Visibility.Visible;
                        break;

                    case "status":
                        RefreshTargets(includeAllGames: false);
                        cbTarget.Visibility = Visibility.Visible;
                        break;

                    case "driver-settings":
                        cbArg1.PlaceholderText = L("Setting...");
                        cbArg1.ItemsSource = BuilderDriverSettings;
                        cbArg1.SelectedIndex = 0;
                        cbArg1.Visibility = Visibility.Visible;
                        RefreshTargets(includeAllGames: false);
                        cbTarget.Visibility = Visibility.Visible;
                        break;

                    case "dlss":
                        cbArg1.PlaceholderText = L("Sub-action...");
                        cbArg1.ItemsSource = new[] { "status", "quick-apply", "restore", "versions" };
                        cbArg1.SelectedIndex = 0;
                        cbArg1.Visibility = Visibility.Visible;
                        RefreshTargets(includeAllGames: false);
                        cbTarget.Visibility = Visibility.Visible;
                        break;

                    case "settings":
                        cbArg1.PlaceholderText = L("Sub-action...");
                        cbArg1.ItemsSource = new[] { "get", "set" };
                        cbArg1.SelectedIndex = 0;
                        cbArg1.Visibility = Visibility.Visible;
                        break;

                    case "tune":
                        cbArg1.PlaceholderText = L("Sub-action...");
                        cbArg1.ItemsSource = new[] { "presets" };
                        cbArg1.SelectedIndex = 0;
                        cbArg1.Visibility = Visibility.Visible;
                        break;

                    case "shaders":
                        cbArg1.PlaceholderText = L("Sub-action...");
                        cbArg1.ItemsSource = new[] { "list", "deploy" };
                        cbArg1.SelectedIndex = 0;
                        cbArg1.Visibility = Visibility.Visible;
                        break;

                    case "display-mode":
                        cbArg1.PlaceholderText = L("Sub-action...");
                        cbArg1.ItemsSource = new[] { "list" };
                        cbArg1.SelectedIndex = 0;
                        cbArg1.Visibility = Visibility.Visible;
                        break;
                }
            }
            finally
            {
                updating = false;
            }
            SyncToInput();
        };

        cbArg1.SelectionChanged += (_, _) =>
        {
            if (updating) return;
            updating = true;
            try
            {
                var action = cbAction.SelectedItem as string;
                var arg1 = cbArg1.SelectedItem as string;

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
                        cbArg2.PlaceholderText = L("Value...");
                        cbArg2.ItemsSource = vals;
                        cbArg2.SelectedIndex = 0;
                        cbArg2.Visibility = Visibility.Visible;
                    }
                    else
                    {
                        cbArg2.Visibility = Visibility.Collapsed;
                        cbArg2.ItemsSource = null;
                    }
                }
                else if (action == "dlss")
                {
                    cbTarget.Visibility = arg1 == "versions" ? Visibility.Collapsed : Visibility.Visible;
                }
                else if (action == "settings")
                {
                    if (arg1 == "set")
                    {
                        cbArg2.PlaceholderText = L("Option...");
                        cbArg2.ItemsSource = BuilderGlobalSettings;
                        cbArg2.SelectedIndex = 0;
                        cbArg2.Visibility = Visibility.Visible;
                    }
                    else
                    {
                        cbArg2.Visibility = Visibility.Collapsed;
                        cbArg2.ItemsSource = null;
                    }
                }
                else if (action == "shaders")
                {
                    if (arg1 == "deploy")
                    {
                        RefreshTargets(includeAllGames: false);
                        cbTarget.Visibility = Visibility.Visible;
                    }
                    else
                    {
                        cbTarget.Visibility = Visibility.Collapsed;
                    }
                }
            }
            finally
            {
                updating = false;
            }
            SyncToInput();
        };

        cbArg2.SelectionChanged += (_, _) => SyncToInput();
        cbTarget.SelectionChanged += (_, _) => SyncToInput();

        void RefreshIfVisible()
        {
            if (cbTarget.Visibility != Visibility.Visible) return;
            updating = true;
            try { RefreshTargets(includeAllGames: cbAction.SelectedItem is "install" or "uninstall"); }
            finally { updating = false; }
            SyncToInput();
        }

        if (cardStyle)
        {
            var scroller = new ScrollViewer
            {
                Content = row,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Margin = new Thickness(16, 0, 16, 8),
            };
            return (scroller, RefreshIfVisible);
        }

        var bar = new Border
        {
            Padding = new Thickness(12, 5, 12, 5),
            Background = UIFactory.Brush(ResourceKeys.SurfaceHeaderBrush),
            BorderBrush = UIFactory.Brush(ResourceKeys.BorderSubtleBrush),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Child = row,
        };
        return (bar, RefreshIfVisible);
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
        {
            AddConsoleEntryInternal($"{fromTarget.Name} couldn't be uninstalled from any of them (running, or files in use?). {toTarget.Name} wasn't installed.", ConsoleEntryKind.Error, appendToUi: true);
            return;
        }

        AddConsoleEntryInternal($"Uninstalled {fromTarget.Name} from {succeededNames.Count} game(s). Installing {toTarget.Name}...", ConsoleEntryKind.Output, appendToUi: true);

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
            AppendConsoleEntriesBatch(
                json.Split('\n').Select(line => new ConsoleEntry(line.TrimEnd('\r'), ConsoleEntryKind.Output)).ToList(),
                forceScroll: true);
        }
    }
}
