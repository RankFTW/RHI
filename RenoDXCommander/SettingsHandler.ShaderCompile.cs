// SettingsHandler.ShaderCompile.cs -- Settings › Driver Settings › Driver defaults: "Compile shaders now" row under
// Shader pre-compile (built in C#, XAML constraint). Runs NVIDIA's shader compiler straight away, like the NVIDIA
// App's Shader Cache › Compile now, at the Shader pre-compile level. See NvShaderCompilerService.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public partial class SettingsHandler
{
    private bool _shaderCompileRowAdded;
    private Button? _shaderCompileBtn;
    private TextBlock? _shaderCompileStatus;
    private ProgressBar? _shaderCompileBar;
    private bool _shaderCompileOurs; // RHI started the run being shown

    private void EnsureShaderCompileRow()
    {
        if (_shaderCompileRowAdded) return;
        _shaderCompileRowAdded = true;
        try
        {
            var path = new List<UIElement>();
            bool found = FindPath(_window.SettingsCardsPanel, _window.ShaderPrecompileCombo, path);
            int ci = found ? path.FindLastIndex(e => e is StackPanel) : -1; // the column; the next element is the row
            if (ci < 0 || ci + 1 >= path.Count || path[ci] is not StackPanel column || path[ci + 1] is not FrameworkElement row)
            {
                CrashReporter.Log("[SettingsHandler.EnsureShaderCompileRow] Shader pre-compile row not found, not added");
                return;
            }

            _shaderCompileBtn = new Button { Content = L("Compile now"), Style = FindStyle("SettingsButtonStyle") };
            if (Application.Current.Resources.TryGetValue(ResourceKeys.SettingsLabelBrush, out var v) && v is Brush brush)
            {
                _shaderCompileBtn.Foreground = brush;
                _shaderCompileBtn.Resources["ButtonForegroundPointerOver"] = brush;
                _shaderCompileBtn.Resources["ButtonForegroundPressed"] = brush;
            }
            ToolTipService.SetToolTip(_shaderCompileBtn,
                L("Runs NVIDIA's shader compiler now instead of waiting for the PC to be idle (the NVIDIA App's Compile now). " +
                "It rebuilds the DirectX 12 shaders your games have already saved in the shader cache for the installed driver, so there's less " +
                "stutter the first time you play after a driver update. It can't compile games you haven't played (or after Clear shader cache). Uses the Shader pre-compile level above (Medium when it's Off). " +
                "Takes a few minutes; click again to stop."));
            _shaderCompileBtn.Click += ShaderCompileBtn_Click;

            _shaderCompileStatus = new TextBlock
            {
                Style = FindStyle("SettingsHelpStyle"),
                TextWrapping = TextWrapping.Wrap,
                Visibility = Visibility.Collapsed,
            };

            _shaderCompileBar = new ProgressBar
            {
                Minimum = 0,
                Maximum = 100,
                Margin = new Thickness(0, 2, 0, 0),
                Visibility = Visibility.Collapsed,
            };

            int at = column.Children.IndexOf(row) + 1;
            column.Children.Insert(at, SettingRow(L("Compile shaders now"), _shaderCompileBtn));
            column.Children.Insert(at + 1, _shaderCompileStatus);
            column.Children.Insert(at + 2, _shaderCompileBar);

            if (NvShaderCompilerService.FindCompiler() == null)
            {
                _shaderCompileBtn.IsEnabled = false;
                SetShaderCompileStatus(L("Needs an NVIDIA driver that includes the shader compiler (NvOSC.exe)."));
            }
            else if (NvShaderCompilerService.IsRunning())
            {
                ShowShaderCompileRunning(ours: false);
                _ = WatchOtherShaderCompileAsync();
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or ArgumentException)
        {
            CrashReporter.Log($"[SettingsHandler.EnsureShaderCompileRow] Failed — {ex.Message}");
        }
    }

    private async void ShaderCompileBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_shaderCompileBtn == null) return;

            // Running (ours, the NVIDIA App's or the idle task's): the button stops it
            if (NvShaderCompilerService.IsRunning())
            {
                await Task.Run(NvShaderCompilerService.Stop);
                ShowShaderCompileIdle();
                SetShaderCompileStatus(L("Stopped. Shaders already compiled are kept."));
                return;
            }

            var exe = NvShaderCompilerService.FindCompiler();
            if (exe == null)
            {
                SetShaderCompileStatus(L("NVIDIA's shader compiler (NvOSC.exe) wasn't found in the installed driver."));
                return;
            }

            string resUtil = _window.ShaderPrecompileCombo.SelectedIndex switch
            {
                1 => "MIN",
                3 => "MAX",
                _ => "MED", // Medium, and Off (the NVIDIA App's own Compile now default)
            };

            ShowShaderCompileRunning(ours: true);
            ShaderCompileProgress? last = null;
            var progress = new Progress<ShaderCompileProgress>(p =>
            {
                last = p;
                if (_shaderCompileOurs) ShowShaderCompileProgress(p);
            });
            var started = DateTime.Now;
            int? code = await NvShaderCompilerService.RunAsync(exe, resUtil, _window.LifetimeToken, progress);
            if (_window.IsShuttingDown || !_shaderCompileOurs) return; // stopped with the button: already reported
            ShowShaderCompileIdle();

            var elapsed = DateTime.Now - started;
            string took = elapsed.TotalMinutes < 1 ? L("under a minute") : L("{0:F0} min", elapsed.TotalMinutes);
            if (code == 0 && last is { Total: > 0 }) took += ", " + Plural(last.Total, "1 app", "{0} apps");
            SetShaderCompileStatus(code switch
            {
                null => L("NVIDIA's shader compiler couldn't be started. See the log for details."),
                // It only rebuilds shaders games have already saved in the cache: an empty or fresh cache ends at once
                0 when elapsed.TotalSeconds < 5 => L("Nothing to compile. It rebuilds shaders your games have already saved in the shader cache, " +
                                                   "so it has work to do after you've played games, or after a driver update."),
                0 => L("Done at {0:HH:mm} ({1}).", DateTime.Now, took),
                _ => L("NVIDIA's shader compiler stopped with code {0}. If Shader pre-compile is Off, turn it on and try again.", code),
            });
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[SettingsHandler.ShaderCompileBtn_Click] {ex.Message}");
            ShowShaderCompileIdle();
        }
    }

    private void ShowShaderCompileProgress(ShaderCompileProgress p)
    {
        if (p.Total == 0) return; // no app caches found: keep the moving bar and the general text
        if (_shaderCompileBar != null)
        {
            _shaderCompileBar.IsIndeterminate = p.Fraction == null;
            if (p.Fraction is double f) _shaderCompileBar.Value = f * 100;
        }
        if (p.Done == 0) SetShaderCompileStatus(Plural(p.Total, "Compiling shaders for 1 app...", "Compiling shaders for {0} apps..."));
        else SetShaderCompileStatus(L("Compiling {0} ({1} of {2})", p.CurrentApp ?? L("shaders"), p.Done, p.Total));
    }

    /// <summary>A run RHI didn't start was going when Settings opened: reset the button when it ends.</summary>
    private async Task WatchOtherShaderCompileAsync()
    {
        try
        {
            while (!_window.IsShuttingDown && !_shaderCompileOurs && await Task.Run(NvShaderCompilerService.IsRunning))
                await Task.Delay(3000, _window.LifetimeToken);
            if (!_window.IsShuttingDown && !_shaderCompileOurs) { ShowShaderCompileIdle(); SetShaderCompileStatus(null); }
        }
        catch (OperationCanceledException) { /* RHI closing */ }
    }

    private void ShowShaderCompileRunning(bool ours)
    {
        _shaderCompileOurs = ours;
        if (_shaderCompileBtn != null) _shaderCompileBtn.Content = L("Stop compiling");
        if (_shaderCompileBar != null)
        {
            _shaderCompileBar.IsIndeterminate = true; // until the first progress report (or for good without the log)
            _shaderCompileBar.Value = 0;
            _shaderCompileBar.Visibility = ours ? Visibility.Visible : Visibility.Collapsed;
        }
        SetShaderCompileStatus(ours
            ? L("Compiling shaders. This takes a few minutes and uses some CPU; you can keep using RHI.")
            : L("NVIDIA's shader compiler is already running (started by the NVIDIA App or its idle task)."));
    }

    private void ShowShaderCompileIdle()
    {
        _shaderCompileOurs = false;
        if (_shaderCompileBtn != null) _shaderCompileBtn.Content = L("Compile now");
        if (_shaderCompileBar != null) _shaderCompileBar.Visibility = Visibility.Collapsed;
    }

    private void SetShaderCompileStatus(string? text)
    {
        if (_shaderCompileStatus == null) return;
        _shaderCompileStatus.Text = text ?? "";
        _shaderCompileStatus.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }
}
