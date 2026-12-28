// DetailLayoutHost.GameSettings.cs -- Game settings (the cog beside the game's title): per-game versions of
// Settings-page options that the Tune this game sections don't cover. Spotlight = a built side panel, like
// Screenshots; Tabs = in place under the header (CogDialog host); Classic+ = a dialog (Settings button in the header).
// Rows are label + one-line description + control (AddGameSettingRow); add new settings there.
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

internal sealed partial class DetailLayoutHost
{
    internal const string GameSettingsKey = "GameSettings";

    /// <summary>The panel's content (OpenPanel).</summary>
    private FrameworkElement? BuildGameSettingsPanel()
    {
        if (_window.ViewModel.SelectedGame is not { } card) return null;
        var root = new StackPanel { Spacing = 14 };
        root.Children.Add(MutedText(L("Settings that apply to this game only.")));

        foreach (var (title, rows) in BuildGameSettingsGroups(card, openDisplayModes: null, runAfterClose: null))
            root.Children.Add(TabsTheme.TitledCard(title, rows));
        return root;
    }

    /// <summary>
    /// Tabs and Classic+: the same settings as a cog (in place under the header in Tabs, a dialog in Classic+).
    /// Display modes opens its own dialog, so the cog closes first (only one dialog can be open).
    /// </summary>
    internal async Task ShowGameSettingsCogAsync(XamlRoot? xamlRoot)
    {
        if (_window.ViewModel.SelectedGame is not { } card || xamlRoot == null) return;
        bool openDisplayModes = false;
        Func<Task>? afterClose = null;
        var cog = new CogDialog(L("Game"), xamlRoot);
        cog.AddIntro(L("Settings that apply to this game only."));
        foreach (var (title, rows) in BuildGameSettingsGroups(card, () => { openDisplayModes = true; cog.Hide(); },
                     action => { afterClose = action; cog.Hide(); }))
        {
            cog.AddSection(title);
            cog.AddContent(rows);
        }
        await cog.ShowAsync();
        if (openDisplayModes) await _window.ShowDisplayModeGameDialogAsync(card);
        if (afterClose != null) await afterClose();
    }

    /// <summary>
    /// The settings in groups (a titled card each in Spotlight, a section each in the cog). New rows go in the matching group.
    /// <paramref name="runAfterClose"/>: the cog closes and then runs the action (for steps that open their own dialog);
    /// null = run it straight away (Spotlight's panel).
    /// </summary>
    private List<(string Title, StackPanel Rows)> BuildGameSettingsGroups(GameCardViewModel card, Action? openDisplayModes,
        Action<Func<Task>>? runAfterClose)
    {
        StackPanel Group() => new() { Spacing = 16 };

        var game = Group();
        AddIdentityRows(game, card);          // name, bitness, Graphics API

        var launching = Group();
        AddInstallFolderRow(launching, card, runAfterClose);
        AddLaunchRows(launching, card);
        AddDisplayLayoutRow(launching, card);
        var gamma = new ComboBox { MinWidth = 155 };
        gamma.Items.Add(L("Automatic"));
        gamma.Items.Add(L("Always apply"));
        gamma.Items.Add(L("Never apply"));
        var vm = _window.ViewModel;
        gamma.SelectedIndex = vm.GetGammaOverride(card.GameName, card.Source ?? "") switch { "Always" => 1, "Never" => 2, _ => 0 };
        gamma.SelectionChanged += (_, _) =>
        {
            if (gamma.SelectedIndex >= 0)
                vm.SetGammaOverride(card.GameName, gamma.SelectedIndex switch { 1 => "Always", 2 => "Never", _ => "Auto" }, card.Source ?? "");
        };
        AddGameSettingRow(launching, L("SDR gamma correction"),
            L("While this game is in front, override automatic HDR detection on monitors with correction enabled."), gamma);
        AddSteamUpdateBlockRow(launching, card);

        var overlay = Group();
        AddOverlayRow(overlay, card);
        AddDisplayModeRow(overlay, card, openDisplayModes);

        var controller = Group();
        AddGyro4AllRow(controller, card);

        var reset = Group();
        AddResetRow(reset, card);

        return new()
        {
            (L("Game"), game),
            (L("Launching"), launching),
            (L("Overlay and display"), overlay),
            (L("Controller"), controller),
            (L("Reset"), reset),
        };
    }

    /// <summary>
    /// Steam games only: makes the game's appmanifest_&lt;appid&gt;.acf read-only so Steam can't update it.
    /// The file's attribute is the state (nothing saved), so the toggle matches the file.
    /// </summary>
    private void AddSteamUpdateBlockRow(StackPanel rows, GameCardViewModel card)
    {
        if (!string.Equals(card.Source, "Steam", StringComparison.OrdinalIgnoreCase)) return;
        var acf = SteamUpdateBlocker.FindAppManifest(card.InstallPath, card.DetectedGame?.SteamAppId);
        if (acf == null) return;

        string baseDesc = L("Makes the game's Steam app manifest read-only so Steam can't update it. "
            + "Steam may show the game as needing an update, and may not launch it until updates are allowed again. Turn off before verifying or uninstalling in Steam.");
        var toggle = new ToggleSwitch
        {
            IsOn = SteamUpdateBlocker.IsBlocked(acf),
            OnContent = L("On"),
            OffContent = L("Off"),
            MinWidth = 0,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(toggle, L("Block Steam updates"));
        var status = new TextBlock
        {
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = TabsTheme.B(TabsTheme.TextSecondary),
            Visibility = Visibility.Collapsed,
        };
        bool reverting = false;
        toggle.Toggled += (s, e) =>
        {
            if (reverting) return;
            var error = SteamUpdateBlocker.SetBlocked(acf, toggle.IsOn);
            if (error == null) { status.Visibility = Visibility.Collapsed; return; }
            reverting = true;
            toggle.IsOn = !toggle.IsOn;
            reverting = false;
            status.Text = L("Couldn't change the app manifest: {0}", error);
            status.Visibility = Visibility.Visible;
        };
        AddGameSettingRow(rows, L("Block Steam updates"), baseDesc, toggle);
        rows.Children.Add(status);
    }

    /// <summary>
    /// Install folder: the folder RHI installs into, with Change (folder picker) and Reset (back to the detected
    /// folder; detected games only). Both may offer to move RHI's installs, which is a dialog, so in the cog they
    /// run after it closes. Moved here from Management (Dec 2026).
    /// </summary>
    private void AddInstallFolderRow(StackPanel rows, GameCardViewModel card, Action<Func<Task>>? runAfterClose)
    {
        var path = new TextBlock
        {
            Text = string.IsNullOrEmpty(card.InstallPath) ? L("Not found") : card.InstallPath,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = TabsTheme.B(TabsTheme.TextPrimary),
        };
        // The handlers read the card from the sender's Tag and the dialog's XamlRoot from the sender
        var changeBtn = new Button { Content = L("Change"), Padding = new Thickness(14, 0, 14, 0), Tag = card };
        TabsTheme.Apply(changeBtn, TabsTheme.BlueButton, height: 32, fontSize: 12);
        ToolTipService.SetToolTip(changeBtn, L("Change the install folder for this game. Use when auto-detection picked the wrong directory."));
        var resetBtn = new Button { Content = L("Reset"), Padding = new Thickness(14, 0, 14, 0), Tag = card };
        TabsTheme.Apply(resetBtn, TabsTheme.DangerButton, height: 32, fontSize: 12);
        ToolTipService.SetToolTip(resetBtn, L("Go back to the install folder RHI detected, if you changed it."));

        void Run(Func<Task> action)
        {
            if (runAfterClose != null) runAfterClose(action);
            else _ = action();
        }
        changeBtn.Click += (s, e) => Run(() => { _window.BrowseFolder_Click(changeBtn, e); return Task.CompletedTask; });
        resetBtn.Click += (s, e) => Run(() => { _window.ResetInstallFolder_Click(resetBtn, e); return Task.CompletedTask; });

        var panel = new StackPanel { Spacing = 8, Width = 280 };
        panel.Children.Add(path);
        var btnRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        btnRow.Children.Add(changeBtn);
        if (!card.IsManuallyAdded) btnRow.Children.Add(resetBtn);
        panel.Children.Add(btnRow);
        AddGameSettingRow(rows, L("Install folder"),
            L("Where RHI installs mods for this game. Change it if RHI picked the wrong folder; Reset goes back to the one it detected."), panel);
    }

    /// <summary>
    /// Launch executable and launch arguments (MainViewModel.LaunchOptions.cs).
    /// Text boxes save on Enter and when focus leaves.
    /// </summary>
    private void AddLaunchRows(StackPanel rows, GameCardViewModel card)
    {
        var vm = _window.ViewModel;
        string name = card.GameName;
        const double boxWidth = 280;

        void Saved() => _window.DetailPanelBuilderInstance.QueueOverridesRebuild(name);

        // ── Launch executable: box + Browse / Reset ──
        var exeBox = new TextBox
        {
            Text = vm.GetLaunchExeOverride(name),
            PlaceholderText = L("Auto-detect (or paste path)"),
            FontSize = 12,
            Width = boxWidth,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(exeBox, L("Launch executable"));
        int exeCheck = 0;
        async Task<bool> SaveExeAsync(bool reset = false)
        {
            int check = ++exeCheck;
            var typed = exeBox.Text.Trim();
            var value = reset ? "" : typed;
            var saved = vm.GetLaunchExeOverride(name);
            var error = await vm.LaunchExeOverrideErrorAsync(card, value);
            // Enter, focus loss and Browse can all arrive before a folder check completes.
            if (check != exeCheck || typed != exeBox.Text.Trim() || saved != vm.GetLaunchExeOverride(name)) return false;
            if (error != null)
            {
                exeBox.Text = saved;
                _window.ShowStatusBarMessage(error, TimeSpan.FromSeconds(10));
                return false;
            }
            if (!MainViewModel.SameLaunchExe(value, saved))
            {
                vm.SetLaunchExeOverride(name, value);
                if (!reset) Saved();
            }
            return true;
        }
        exeBox.LostFocus += (s, e) => UIFactory.Safe(() => SaveExeAsync());
        exeBox.KeyDown += (s, e) => { if (e.Key == Windows.System.VirtualKey.Enter) UIFactory.Safe(() => SaveExeAsync()); };

        var browseBtn = new Button { Content = L("Browse"), Padding = new Thickness(14, 0, 14, 0) };
        TabsTheme.Apply(browseBtn, TabsTheme.BlueButton, height: 32, fontSize: 12);
        browseBtn.Click += async (s, e) =>
        {
            try
            {
                var path = await MainViewModel.BrowseForLaunchExeAsync(WinRT.Interop.WindowNative.GetWindowHandle(_window), card);
                if (string.IsNullOrEmpty(path)) return;
                exeBox.Text = path;
                await SaveExeAsync();
            }
            catch (Exception ex) { CrashReporter.Log($"[DetailLayoutHost.GameSettings] Browse for launch exe failed — {ex.Message}"); }
        };
        var resetBtn = new Button { Content = L("Reset launch options"), Padding = new Thickness(14, 0, 14, 0) };
        TabsTheme.Apply(resetBtn, TabsTheme.DangerButton, height: 32, fontSize: 12);

        var exePanel = new StackPanel { Spacing = 8, Width = boxWidth };
        exePanel.Children.Add(exeBox);
        var btnRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        btnRow.Children.Add(browseBtn);
        btnRow.Children.Add(resetBtn);
        exePanel.Children.Add(btnRow);
        AddGameSettingRow(rows, L("Launch executable"),
            L("The program RHI starts when you launch this game. Leave blank to detect it automatically."), exePanel);

        // ── Launch arguments ──
        var argsBox = new TextBox
        {
            Text = vm.GetLaunchArgsOverride(name),
            PlaceholderText = L("Launch arguments"),
            FontSize = 12,
            Width = boxWidth,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(argsBox, L("Launch arguments"));
        void SaveArgs()
        {
            if (argsBox.Text.Trim() == vm.GetLaunchArgsOverride(name)) return;
            vm.SetLaunchArgsOverride(name, argsBox.Text);
            Saved();
        }
        argsBox.LostFocus += (s, e) => SaveArgs();
        argsBox.KeyDown += (s, e) => { if (e.Key == Windows.System.VirtualKey.Enter) SaveArgs(); };
        string argsDesc = L("Command-line arguments passed to the game when RHI launches it.");
        if (string.Equals(card.Source, "Epic", StringComparison.OrdinalIgnoreCase))
            argsDesc += " " + L("Setting arguments turns off Epic's own launch link; games with Epic's anti-cheat may not start with them.");
        AddGameSettingRow(rows, L("Launch arguments"), argsDesc, argsBox);

        resetBtn.Click += (s, e) => UIFactory.Safe(async () =>
        {
            if (!await SaveExeAsync(reset: true)) return;
            exeBox.Text = "";
            argsBox.Text = "";
            vm.SetLaunchArgsOverride(name, "");
            Saved();
        });
    }

    private void AddOverlayRow(StackPanel rows, GameCardViewModel card)
    {
        var vm = _window.ViewModel;
        string name = card.GameName, store = card.Source ?? "";
        var toggle = new ToggleSwitch
        {
            IsOn = !vm.IsOverlayDisabled(name, store),
            OnContent = L("On"),
            OffContent = L("Off"),
            MinWidth = 0,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(toggle, L("RHI overlay"));
        toggle.Toggled += (s, e) =>
        {
            try
            {
                vm.SetOverlayDisabled(name, !toggle.IsOn, store);
                _window.RefreshOverlayPassthrough();
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[DetailLayoutHost.GameSettings] Overlay toggle for '{name}' failed — {ex.Message}");
            }
        };
        string desc = L("Open the RHI overlay over this game with its hotkey or the controller. When off, the hotkey goes to the game.");
        if (!vm.Settings.RhiOverlayEnabled) desc += " " + L("The overlay is currently off for all games in Settings.");
        AddGameSettingRow(rows, L("RHI overlay"), desc, toggle);
    }

    /// <summary>
    /// Display layout on launch (MainViewModel.DisplayLayout.cs): Follow Settings, Don't change, Extend / Duplicate, one
    /// display, saved layouts. The list is read from Windows off the UI thread, so the box fills a moment later.
    /// </summary>
    private void AddDisplayLayoutRow(StackPanel rows, GameCardViewModel card)
    {
        var vm = _window.ViewModel;
        string name = card.GameName;
        var combo = new ComboBox { MinWidth = 280, MaxWidth = 280, IsEnabled = false, PlaceholderText = L("Reading displays...") };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(combo, L("Display layout on launch"));
        string desc = L("Which displays are on when RHI launches this game (put back when it closes). "
            + "Windows blocks HDR while displays are duplicated: pick one display to use HDR. Layouts are saved in Settings › Display.");
        if (vm.DisplayModeOwns(card, DisplayModeItemKeys.DisplayLayout))
            desc += " " + L("Its {0} display mode sets this now.", vm.ActiveDisplayModeName(card));
        AddGameSettingRow(rows, L("Display layout on launch"), desc, combo);
        _ = FillAsync();

        async Task FillAsync()
        {
            List<DisplayLayoutMonitor> monitors;
            try { monitors = await Task.Run(DisplayLayoutService.GetMonitors); }
            catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.ExternalException)
            {
                CrashReporter.Log($"[DetailLayoutHost.AddDisplayLayoutRow] {ex.Message}");
                monitors = new();
            }
            var saved = DisplayLayoutStore.Default.GetAll();
            var settingsLabel = DisplayLayoutService.Label(vm.Settings.DisplayLayoutDefault, monitors, saved);
            var choices = new List<(string Label, string? Value)>
            {
                (L("Follow Settings ({0})", settingsLabel), null),
                (L("Don't change"), DisplayLayoutService.Off),
            };
            foreach (var c in DisplayLayoutService.Choices(monitors, saved)) choices.Add((c.Label, c.Value));
            var current = vm.GetDisplayLayoutOverride(name);
            if (current != null && !choices.Any(c => string.Equals(c.Value, current, StringComparison.OrdinalIgnoreCase)))
                choices.Add((DisplayLayoutService.Label(current, monitors, saved), current));
            foreach (var c in choices) combo.Items.Add(c.Label);
            combo.SelectedIndex = Math.Max(0, choices.FindIndex(c => string.Equals(c.Value, current, StringComparison.OrdinalIgnoreCase)));
            combo.IsEnabled = true;
            combo.SelectionChanged += (s, e) =>
            {
                if (combo.SelectedIndex < 0 || combo.SelectedIndex >= choices.Count) return;
                vm.SetDisplayLayoutOverride(name, choices[combo.SelectedIndex].Value);
            };
        }
    }

    private void AddDisplayModeRow(StackPanel rows, GameCardViewModel card, Action? openDisplayModes)
    {
        var vm = _window.ViewModel;
        var btn = new Button { Content = L("Choose..."), Padding = new Thickness(14, 0, 14, 0) };
        TabsTheme.Apply(btn, TabsTheme.BlueButton, height: 34, fontSize: 12);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(btn, L("Display mode settings"));
        btn.Click += (s, e) => UIFactory.Safe(async () => {
            if (openDisplayModes != null) { openDisplayModes(); return; } // a cog: it closes, then the dialog opens
            try { await _window.ShowDisplayModeGameDialogAsync(card); }
            catch (Exception ex) when (ex is InvalidOperationException) { CrashReporter.Log($"[DetailLayoutHost.GameSettings] Display modes — {ex.Message}"); }
        });
        string desc = vm.DisplayModesOn
            ? L("What this game swaps between display modes (now {0}), and its values per mode.", vm.ActiveDisplayModeName(card))
            : L("What this game swaps between display modes, and its values per mode. Display modes are off in Settings › Display.");
        AddGameSettingRow(rows, L("Display modes"), desc, btn);
    }

    /// <summary>One setting: label and a one-line description on the left, the control on the right.</summary>
    private static void AddGameSettingRow(StackPanel rows, string label, string description, FrameworkElement control)
    {
        var grid = new Grid { ColumnSpacing = 16 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var text = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 14,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            Foreground = TabsTheme.B(TabsTheme.TextPrimary),
        });
        text.Children.Add(new TextBlock
        {
            Text = description,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = TabsTheme.B(TabsTheme.TextSecondary),
        });
        grid.Children.Add(text);

        control.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(control, 1);
        grid.Children.Add(control);
        rows.Children.Add(grid);
    }
}
