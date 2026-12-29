// Managed per-game API conversions. The standard DX9 version picker and Tune presets stay separate.
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public partial class DetailPanelBuilder
{
    internal static bool IsLegacyInput(GraphicsApiType api) => api is GraphicsApiType.DirectDraw
        or GraphicsApiType.Glide or GraphicsApiType.DirectX8 or GraphicsApiType.DirectX9;

    internal static LegacyGraphicsRoute[] LegacyRoutes(GraphicsApiType api, MachineType machine)
    {
        if (!IsLegacyInput(api) || machine is not (MachineType.I386 or MachineType.x64)) return [];
        if (machine == MachineType.x64 && api is GraphicsApiType.DirectDraw or GraphicsApiType.DirectX8) return [];
        return api == GraphicsApiType.DirectX8
            ? [LegacyGraphicsRoute.DgVoodoo11, LegacyGraphicsRoute.DgVoodoo12, LegacyGraphicsRoute.D3D8To9]
            : [LegacyGraphicsRoute.DgVoodoo11, LegacyGraphicsRoute.DgVoodoo12];
    }

    private static string LegacyPresetConflict()
        => L("A managed graphics converter is installed. Use API Upgrades in Extras to configure or remove it.");

    private static string LegacyRouteLabel(LegacyGraphicsRoute route) => route switch
    {
        LegacyGraphicsRoute.DgVoodoo11 => "dgVoodoo2 → DirectX 11",
        LegacyGraphicsRoute.DgVoodoo12 => "dgVoodoo2 → DirectX 12",
        LegacyGraphicsRoute.D3D8To9 => "d3d8to9 → DirectX 9",
        _ => throw new ArgumentOutOfRangeException(nameof(route)),
    };

    private void BuildLegacyGraphicsRow(GameCardViewModel card, StackPanel body)
    {
        var folder = card.InstallPath ?? "";
        bool installed = !string.IsNullOrEmpty(folder) && DgVoodooService.HasLegacyInstall(folder);
        bool pending = installed && DgVoodooService.HasPendingLegacy(folder);
        var row = new Grid { ColumnSpacing = 8 };
        foreach (var width in new[] { 120, 80, 36, PanelColW(1, 0, 350, _window.ExtrasContainer.ActualWidth), 36, 36 })
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width) });
        var label = new TextBlock
        {
            Text = L("API conversion"), FontSize = 12, TextWrapping = TextWrapping.Wrap,
            Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush), VerticalAlignment = VerticalAlignment.Center,
        };
        row.Children.Add(label);
        var status = new TextBlock
        {
            Text = pending ? L("Interrupted") : installed ? L("Installed") : L("Ready"), FontSize = 12, TextWrapping = TextWrapping.Wrap,
            Foreground = UIFactory.Brush(pending ? ResourceKeys.AccentAmberBrush : installed ? ResourceKeys.AccentGreenBrush : ResourceKeys.TextSecondaryBrush),
            VerticalAlignment = VerticalAlignment.Center, HorizontalTextAlignment = TextAlignment.Center,
        };
        Grid.SetColumn(status, 1);
        row.Children.Add(status);
        var open = CogDialog.StyledButton(installed ? L("Manage") : L("Choose converter"), CogButtonKind.Primary);
        open.HorizontalAlignment = HorizontalAlignment.Stretch;
        Grid.SetColumn(open, 3);
        row.Children.Add(open);
        var settings = CogDialog.MakeCogButton(L("Graphics converter settings"));
        Grid.SetColumn(settings, 4);
        row.Children.Add(settings);
        body.Children.Add(row);

        async void ShowSettings(object sender, RoutedEventArgs args)
        {
            try
            {
                var cog = new CogDialog(L("API conversion"), _window.Content.XamlRoot);
                open.IsEnabled = settings.IsEnabled = false;
                await AddLegacyGraphicsControlsAsync(cog, card);
                if (_window.IsShuttingDown || _currentDetailCard != card) return;
                AddHideExtraSection(cog, ExtraIds.DgVoodoo);
                await cog.ShowAsync();
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[LegacyGraphics] Settings for '{card.GameName}' failed: {ex}");
                _window.ShowStatusBarMessage(L("Couldn't open graphics converter settings: {0}", ex.Message), TimeSpan.FromSeconds(8));
            }
            finally { open.IsEnabled = settings.IsEnabled = true; }
        }
        open.Click += ShowSettings;
        settings.Click += ShowSettings;
    }

    private sealed record LegacyTarget(string Exe, MachineType Machine)
    {
        internal string Label => $"{Path.GetFileName(Exe)} ({(Machine == MachineType.I386 ? "x86" : "x64")})";
    }

    private LegacyTarget[] LegacyTargets(string folder, string preferred)
    {
        var best = _peHeaderService.FindGameExe(folder);
        if (best == null) return [];
        return Directory.EnumerateFiles(folder, "*.exe", SearchOption.TopDirectoryOnly)
            .Where(p => !CustomGameExeScorer.IsNeverGameExe(Path.GetFileName(p)))
            .Select(p => new LegacyTarget(p, _peHeaderService.DetectArchitecture(p)))
            .Where(t => t.Machine is MachineType.I386 or MachineType.x64)
            .OrderByDescending(t => string.Equals(t.Exe, preferred.Replace('/', '\\'), StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(t => string.Equals(t.Exe, best, StringComparison.OrdinalIgnoreCase))
            .ThenBy(t => t.Exe, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private async Task<string?> PickLegacyPackageAsync(bool d3d8)
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(_window);
        return await Task.Run(() =>
        {
            var ofn = new NativeInterop.OpenFileName();
            ofn.structSize = System.Runtime.InteropServices.Marshal.SizeOf(ofn);
            ofn.hwndOwner = hwnd;
            ofn.filter = d3d8 ? "d3d8to9 (d3d8.dll)\0d3d8.dll\0\0" : "dgVoodoo2 (*.zip)\0*.zip\0\0";
            ofn.file = new string('\0', 1024);
            ofn.maxFile = ofn.file.Length;
            ofn.title = L("Choose the original release file");
            ofn.flags = 0x00080000 | 0x00001000 | 0x00000008; // Explorer, file must exist, no directory changes
            return NativeInterop.GetOpenFileName(ref ofn) ? ofn.file.TrimEnd('\0') : null;
        });
    }

    private async Task AddLegacyGraphicsControlsAsync(CogDialog cog, GameCardViewModel card)
    {
        cog.AddSection(L("Graphics converter"));
        var folder = card.InstallPath ?? "";
        if (string.IsNullOrWhiteSpace(folder))
        {
            cog.AddWarning(L("This game has no install folder."));
            return;
        }

        var service = App.Services.GetRequiredService<DgVoodooService>();
        var token = _window.LifetimeToken;
        var preferred = _window.ViewModel.GetLaunchExeOverride(card.GameName);
        LegacyGraphicsInstall? installed = null;
        LegacyTarget[] targets = [];
        bool recover = false;
        try
        {
            installed = await Task.Run(() => DgVoodooService.GetLegacyInstall(folder), token);
            targets = await Task.Run(() => LegacyTargets(folder, preferred), token);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[LegacyGraphics] Couldn't read '{card.GameName}': {ex}");
            cog.AddWarning(L("Couldn't check the game folder: {0}", ex.Message));
            // A pending transaction is validated and recovered only by the service.
            if (token.IsCancellationRequested) return;
            recover = DgVoodooService.HasPendingLegacy(folder);
            if (!recover && installed == null) return;
        }

        var busy = false;
        var closed = false;
        int revision = 0;
        cog.Closed += () => { closed = true; revision++; };
        var inputs = new List<Control>();
        var actions = new List<Button>();
        bool StillCurrent() => !_window.IsShuttingDown && !closed && card == _currentDetailCard
            && string.Equals(card.InstallPath, folder, StringComparison.OrdinalIgnoreCase);

        async Task RunAsync(Func<Task> action, string message)
        {
            if (busy || !StillCurrent()) return;
            busy = true;
            revision++;
            var enabled = inputs.Concat(actions).Where(c => c.IsEnabled).ToArray();
            foreach (var control in enabled) control.IsEnabled = false;
            try
            {
                cog.SetStatus(message);
                await action();
            }
            finally
            {
                busy = false;
                foreach (var control in enabled) control.IsEnabled = true;
            }
        }

        void Completed(string message)
        {
            CrashReporter.Log($"[LegacyGraphics] '{card.GameName}': {message}");
            if (_window.IsShuttingDown) return;
            if (!closed) cog.Hide();
            _window.ShowStatusBarMessage(message, TimeSpan.FromSeconds(6));
            RequestExtrasRebuild(card);
        }

        if (installed != null)
        {
            cog.AddIntro(L("Installed: {0} · {1} · {2}", LegacyRouteLabel(installed.Route), installed.Version,
                installed.Is64Bit ? "x64" : "x86"));
            targets = targets.Where(t => (t.Machine == MachineType.x64) == installed.Is64Bit).ToArray();
        }
        if (installed != null || recover)
        {
            actions.Add(cog.MakeButton(recover ? L("Recover and uninstall") : L("Uninstall"), CogButtonKind.Danger, () => RunAsync(async () =>
            {
                await Task.Run(() => service.RemoveLegacyAsync(folder, token), token);
                Completed(L("Graphics converter removed."));
            }, L("Removing..."))));
        }
        if (targets.Length == 0)
        {
            if (!recover) cog.AddWarning(L("No compatible game executable was found in this folder."));
            if (actions.Count != 0) cog.AddButtons(actions.ToArray());
            return;
        }

        var apis = installed != null ? new[] { installed.OriginalApi }
            : card.DetectedApis.Prepend(card.GraphicsApi).Where(IsLegacyInput).Distinct().ToArray();
        if (apis.Length == 0)
        {
            cog.AddWarning(L("Select the original graphics API in the game settings first."));
            return;
        }
        ComboBox Picker(string title, IList<string> labels)
        {
            var box = CogDialog.MakeCombo(labels, labels.Count > 0 ? 0 : -1, labels.Count > 1);
            AutomationProperties.SetName(box, title);
            cog.AddRow(title, box);
            inputs.Add(box);
            return box;
        }

        var exe = Picker(L("Game executable"), targets.Select(t => t.Label).ToList());
        var api = Picker(L("Original graphics API"), apis.Select(GraphicsApiDetector.GetLabel).ToList());
        var output = Picker(L("Converter and output"), Array.Empty<string>());
        var borderless = Picker(L("Fullscreen mode"), new[] { L("Follow the game"), L("Force borderless fullscreen") });
        borderless.SelectedIndex = installed?.ForceBorderless == true ? 1 : 0;
        var preview = cog.AddNote("");
        var routes = Array.Empty<LegacyGraphicsRoute>();
        bool changing = false;

        async Task ApplyAsync(bool local)
        {
            if (output.SelectedIndex < 0) return;
            var target = targets[exe.SelectedIndex];
            var original = apis[api.SelectedIndex];
            var route = routes[output.SelectedIndex];
            var force = route != LegacyGraphicsRoute.D3D8To9 && borderless.SelectedIndex == 1;
            await RunAsync(async () =>
            {
                string? file = null;
                if (local)
                {
                    file = await PickLegacyPackageAsync(route == LegacyGraphicsRoute.D3D8To9);
                    if (file == null || !StillCurrent()) { cog.ClearStatus(); return; }
                }
                var result = await Task.Run(() => service.InstallLegacyAsync(target.Exe, original, route, force, file, token), token);
                Completed(L("Installed {0} ({1}).", LegacyRouteLabel(result.Route), result.Version));
            }, L("Installing..."));
        }

        var install = cog.MakeButton(installed == null ? L("Download and install") : L("Apply changes"),
            CogButtonKind.Primary, () => ApplyAsync(false));
        var local = cog.MakeButton(L("Use local file..."), CogButtonKind.Secondary, () => ApplyAsync(true));
        actions.InsertRange(0, new[] { install, local });
        cog.AddButtons(actions.ToArray());
        cog.AddNote(L("Use the verified release from GitHub or choose the original dgVoodoo2 ZIP or d3d8to9 DLL. ReShade is managed separately."));

        async Task RefreshAsync()
        {
            if (changing || busy || closed || api.SelectedIndex < 0 || exe.SelectedIndex < 0) return;
            var serial = ++revision;
            install.IsEnabled = local.IsEnabled = false;
            cog.ClearStatus();
            var target = targets[exe.SelectedIndex];
            var original = apis[api.SelectedIndex];
            var choices = LegacyRoutes(original, target.Machine);
            if (!choices.SequenceEqual(routes))
            {
                changing = true;
                var previous = output.SelectedIndex >= 0 ? routes[output.SelectedIndex] : installed?.Route;
                routes = choices;
                output.ItemsSource = routes.Select(LegacyRouteLabel).ToList();
                output.SelectedIndex = routes.Length == 0 ? -1 : Math.Max(0, Array.IndexOf(routes, previous.GetValueOrDefault()));
                output.IsEnabled = routes.Length > 1;
                changing = false;
            }
            borderless.IsEnabled = output.SelectedIndex >= 0 && routes[output.SelectedIndex] != LegacyGraphicsRoute.D3D8To9;
            if (!borderless.IsEnabled && borderless.SelectedIndex != 0)
            {
                changing = true;
                borderless.SelectedIndex = 0;
                changing = false;
            }
            if (output.SelectedIndex < 0)
            {
                preview.Text = L("No converter is available for this API and executable architecture.");
                return;
            }
            var route = routes[output.SelectedIndex];
            var force = borderless.IsEnabled && borderless.SelectedIndex == 1;
            preview.Text = L("Checking files...");
            try
            {
                var plan = await Task.Run(() => DgVoodooService.PreviewLegacy(target.Exe, original, route, force), token);
                if (serial != revision || _window.IsShuttingDown) return;
                preview.Text = L("Version {0} · {1}", plan.Version, string.Join(", ", plan.Files));
                install.IsEnabled = local.IsEnabled = true;
            }
            catch (Exception ex)
            {
                if (serial != revision || _window.IsShuttingDown) return;
                CrashReporter.Log($"[LegacyGraphics] Preview failed: {ex.Message}");
                preview.Text = "";
                cog.SetError(L("Can't install this converter: {0}", ex.Message));
            }
        }

        foreach (var box in new[] { exe, api, output, borderless })
            box.SelectionChanged += (_, _) => _ = RefreshAsync();
        await RefreshAsync();
    }
}
