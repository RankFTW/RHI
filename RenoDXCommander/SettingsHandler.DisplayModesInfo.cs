// SettingsHandler.DisplayModesInfo.cs -- the "i" beside the Display modes card title (like the DLDSR card's): explains
// switching modes from a script or shortcut (RHI.exe --display-mode, DisplayModeCommand.cs), with ready-made PowerShell
// lines that use this RHI's path and the user's own mode names, each with a Copy button.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public partial class SettingsHandler
{
    /// <summary>The round "i" button (look copied from DldsrInfoBtn in MainWindow.xaml).</summary>
    private Button MakeDisplayModesInfoButton()
    {
        var btn = new Button
        {
            Content = "i",
            Width = 20, Height = 20, MinWidth = 0, MinHeight = 0, Padding = new Thickness(0),
            CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), FontSize = 11,
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderBrush = UIFactory.Brush(ResourceKeys.AccentBlueBorderBrush),
            Foreground = UIFactory.Brush("SettingsButtonBlueBrush"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        ToolTipService.SetToolTip(btn, L("Switch display modes from a script or shortcut"));
        btn.Click += async (s, e) =>
        {
            try { await ShowDisplayModesInfoAsync(); }
            catch (Exception ex) { CrashReporter.Log($"[SettingsHandler.DisplayModesInfo] {ex.Message}\n{ex.StackTrace}"); }
        };
        return btn;
    }

    /// <summary>Dev screenshot hook (open=displaymodesinfo).</summary>
    internal Task ShowDisplayModesInfoForDevAsync() => ShowDisplayModesInfoAsync();

    private async Task ShowDisplayModesInfoAsync()
    {
        var exe = Environment.ProcessPath ?? "RHI.exe";
        var modes = ViewModel.DisplayModeStore.Modes.Select(m => m.Name).ToList();
        var mode = modes.FirstOrDefault() ?? "TV";
        var game = ViewModel.SelectedGame?.GameName ?? ViewModel.AllCards.FirstOrDefault(c => !c.IsHidden)?.GameName ?? "Game Name";

        string Line(string args) => $"(Start-Process \"{exe}\" -ArgumentList {args} -Wait -PassThru).ExitCode";
        static string Q(string v) => $"'\"{v.Replace("'", "''")}\"'";

        var content = new StackPanel { Spacing = 12, MaxWidth = 620 };
        void Heading(string text) => content.Children.Add(new TextBlock
        {
            Text = text, FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = UIFactory.Brush(ResourceKeys.AccentTealBrush), Margin = new Thickness(0, 4, 0, 0),
        });
        void Para(string text) => content.Children.Add(new TextBlock
        {
            Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap,
            Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
        });
        void Command(string label, string line)
        {
            content.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = UIFactory.Brush(ResourceKeys.TextPrimaryBrush) });
            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var box = new TextBox
            {
                Text = line, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, FontSize = 11,
                FontFamily = new FontFamily("Cascadia Mono, Consolas"),
            };
            row.Children.Add(box);
            var copy = new Button { Content = L("Copy"), Style = FindStyle("SettingsButtonStyle"), VerticalAlignment = VerticalAlignment.Top };
            copy.Click += (s, e) =>
            {
                var dp = new Windows.ApplicationModel.DataTransfer.DataPackage();
                dp.SetText(line);
                Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(dp);
                copy.Content = L("Copied");
            };
            Grid.SetColumn(copy, 1);
            row.Children.Add(copy);
            content.Children.Add(row);
        }

        Para(L("RHI can switch display modes without you opening it, so a script, a shortcut or a tool that moves your desktop "
           + "to the TV can switch every game at the same time. It does exactly what Switch all games does, or one game with --game. "
           + "If RHI isn't open it starts first (add --minimized to keep it in the tray) and switches once its game list has loaded."));
        if (!ViewModel.DisplayModesOn)
            Para(L("Display modes are turned off at the moment: turn them on above first, or the command returns 2."));

        Heading(L("Copy into PowerShell"));
        Para(L("Each line prints a number when it's done: 0 means it worked."));
        Command(L("Every game to {0}:", mode), Line($"'--display-mode',{Q(mode)}"));
        Command(L("Only {0} to {1}:", game, mode), Line($"'--display-mode',{Q(mode)},'--game',{Q(game)}"));
        Command(L("Every game back to normal (display modes off):"), Line("'--display-mode','\"Off\"'"));
        if (modes.Count > 1) Para(L("Your modes: {0}. Put any of them in place of {1}, exactly as named here.", string.Join(", ", modes), mode));

        Heading(L("Command line (shortcuts, Task Scheduler, other tools)"));
        Para($"\"{exe}\" --display-mode \"{mode}\" [--game \"<name in RHI's game list>\"] [--minimized] [--quiet]\n"
           + L("\"Off\" turns display modes off. --quiet stops RHI printing its result line in the console (the exit code still "
           + "says how it went). Names are matched ignoring case. RHI is a Windows app, so a plain call in PowerShell "
           + "doesn't wait for it: use Start-Process ... -Wait -PassThru as above, or start /wait in a .bat file, to get the result."));

        Heading(L("Results (exit code)"));
        Para(L("0  Switched\n"
           + "1  No mode name given\n"
           + "2  Display modes are turned off in Settings\n"
           + "3  There's no mode with that name\n"
           + "4  There's no game with that name\n"
           + "5  Some games were running and were skipped (close them and run it again)\n"
           + "6  Something went wrong (RHI's status bar and log say what)\n"
           + "7  RHI didn't answer"));

        var dialog = new ContentDialog
        {
            Title = L("Display modes from a script"),
            Content = new ScrollViewer
            {
                Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                MaxHeight = 560, Padding = new Thickness(0, 0, 16, 0),
            },
            CloseButtonText = L("Got it"),
            XamlRoot = _window.Content.XamlRoot,
        };
        dialog.Resources["ContentDialogMaxWidth"] = 720.0;
        await DialogService.ShowSafeAsync(dialog);
    }
}
