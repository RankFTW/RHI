// SwitchTransitionWindow.cs -- Full-screen hardware-alpha phase-in / phase-out curtain for
// Quick Switch and Resume. Uses WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE so it
// animates smoothly at DWM refresh rate and NEVER steals keyboard/controller focus from the game.
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics;
using Windows.UI;
using RenoDXCommander.Services;

namespace RenoDXCommander.Overlay;

internal sealed class SwitchTransitionWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOOLWINDOW  = 0x00000080L;
    private const long WS_EX_TOPMOST     = 0x00000008L;
    private const long WS_EX_TRANSPARENT = 0x00000020L;
    private const long WS_EX_LAYERED     = 0x00080000L;
    private const long WS_EX_NOACTIVATE  = 0x08000000L;
    private const uint LWA_ALPHA = 0x00000002;
    private const int SW_HIDE = 0;
    private const int SW_SHOWNOACTIVATE = 4;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_SHOWWINDOW = 0x0040;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint crKey, byte bAlpha, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    private readonly IntPtr _hwnd;
    private readonly Image _heroImage;
    private readonly TextBlock _kickerText;
    private readonly TextBlock _titleText;
    private readonly ProgressBar _progressBar;
    private bool _allowDestroy;
    private bool _visible;

    internal SwitchTransitionWindow()
    {
        Title = "RHI Switch Transition";
        _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);

        var presenter = OverlappedPresenter.Create();
        presenter.SetBorderAndTitleBar(false, false);
        presenter.IsResizable = false;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;
        presenter.IsAlwaysOnTop = true;
        AppWindow.SetPresenter(presenter);
        AppWindow.IsShownInSwitchers = false;

        // Make layered, click-through, non-activating, and hidden from Alt+Tab
        long ex = GetWindowLongPtr(_hwnd, GWL_EXSTYLE).ToInt64();
        ex |= WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST;
        SetWindowLongPtr(_hwnd, GWL_EXSTYLE, new IntPtr(ex));
        SetLayeredWindowAttributes(_hwnd, 0, 0, LWA_ALPHA);

        // Visual tree: deep dark backdrop + dimmed hero art + cinematic vignette + centered title & bar
        var root = new Grid
        {
            Background = new SolidColorBrush(Color.FromArgb(0xFF, 0x08, 0x0B, 0x12)),
        };

        _heroImage = new Image
        {
            Stretch = Stretch.UniformToFill,
            Opacity = 0.36,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
        };
        root.Children.Add(_heroImage);

        // Vertical cinematic vignette so artwork blends into dark edges and text pops cleanly
        var vignette = new Grid
        {
            Background = new LinearGradientBrush
            {
                StartPoint = new Windows.Foundation.Point(0.5, 0),
                EndPoint = new Windows.Foundation.Point(0.5, 1),
                GradientStops =
                {
                    new GradientStop { Color = Color.FromArgb(0xE0, 0x08, 0x0B, 0x12), Offset = 0.0 },
                    new GradientStop { Color = Color.FromArgb(0x78, 0x08, 0x0B, 0x12), Offset = 0.42 },
                    new GradientStop { Color = Color.FromArgb(0x98, 0x08, 0x0B, 0x12), Offset = 0.68 },
                    new GradientStop { Color = Color.FromArgb(0xF2, 0x08, 0x0B, 0x12), Offset = 1.0 },
                },
            },
        };
        root.Children.Add(vignette);

        var center = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = 12,
            MaxWidth = 960,
            Padding = new Thickness(40, 0, 40, 0),
        };

        _kickerText = new TextBlock
        {
            FontSize = 13,
            CharacterSpacing = 200,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0x7E, 0xA8, 0xFF)),
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        center.Children.Add(_kickerText);

        _titleText = new TextBlock
        {
            FontSize = 44,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0xF4, 0xF7, 0xFC)),
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        center.Children.Add(_titleText);

        _progressBar = new ProgressBar
        {
            IsIndeterminate = true,
            Width = 220,
            Height = 3,
            Margin = new Thickness(0, 10, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0x4F, 0x8C, 0xFF)),
            Background = new SolidColorBrush(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF)),
        };
        center.Children.Add(_progressBar);

        root.Children.Add(center);
        Content = root;

        Closed += (_, e) =>
        {
            if (_allowDestroy) return;
            e.Handled = true;
            HideImmediate();
        };
    }

    internal async Task FadeInAsync(IntPtr referenceHwnd, string gameName, string kickerText, string? heroImagePath, int durationMs = 170)
    {
        try
        {
            _kickerText.Text = kickerText.ToUpperInvariant();
            _titleText.Text = gameName;
            _progressBar.IsIndeterminate = true;

            if (!string.IsNullOrEmpty(heroImagePath) && File.Exists(heroImagePath))
            {
                try
                {
                    _heroImage.Source = new BitmapImage
                    {
                        DecodePixelWidth = 1920,
                        UriSource = new Uri(heroImagePath),
                    };
                    _heroImage.Visibility = Visibility.Visible;
                }
                catch (Exception)
                {
                    _heroImage.Source = null;
                    _heroImage.Visibility = Visibility.Collapsed;
                }
            }
            else
            {
                _heroImage.Source = null;
                _heroImage.Visibility = Visibility.Collapsed;
            }

            // Cover the full monitor of the reference window (or primary monitor)
            var info = new OverlayNative.MONITORINFO { cbSize = Marshal.SizeOf<OverlayNative.MONITORINFO>() };
            var monitor = OverlayNative.MonitorFromWindow(referenceHwnd, OverlayNative.MONITOR_DEFAULTTONEAREST);
            if (monitor != IntPtr.Zero && OverlayNative.GetMonitorInfo(monitor, ref info))
            {
                var r = info.rcMonitor;
                AppWindow.MoveAndResize(new RectInt32(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top));
            }

            SetLayeredWindowAttributes(_hwnd, 0, 0, LWA_ALPHA);
            SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
            ShowWindow(_hwnd, SW_SHOWNOACTIVATE);
            _visible = true;

            await AnimateAlphaAsync(0, 255, durationMs, easeOut: true);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[SwitchTransitionWindow.FadeInAsync] Failed — {ex.Message}");
        }
    }

    internal async Task FadeOutAsync(int durationMs = 240)
    {
        if (!_visible) return;
        try
        {
            await AnimateAlphaAsync(255, 0, durationMs, easeOut: false);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[SwitchTransitionWindow.FadeOutAsync] Failed — {ex.Message}");
        }
        finally
        {
            HideImmediate();
        }
    }

    internal void HideImmediate()
    {
        _visible = false;
        _progressBar.IsIndeterminate = false;
        try
        {
            SetLayeredWindowAttributes(_hwnd, 0, 0, LWA_ALPHA);
            ShowWindow(_hwnd, SW_HIDE);
        }
        catch (Exception) { /* window already torn down */ }
    }

    internal void Destroy()
    {
        _allowDestroy = true;
        HideImmediate();
        try { Close(); } catch (Exception) { /* already closed */ }
    }

    private async Task AnimateAlphaAsync(byte from, byte to, int durationMs, bool easeOut)
    {
        var sw = Stopwatch.StartNew();
        while (true)
        {
            double t = Math.Clamp(sw.Elapsed.TotalMilliseconds / Math.Max(1, durationMs), 0.0, 1.0);
            double eased = easeOut
                ? 1.0 - Math.Pow(1.0 - t, 3.0)                                // cubic ease-out
                : t < 0.5 ? 4.0 * t * t * t : 1.0 - Math.Pow(-2.0 * t + 2.0, 3.0) / 2.0; // cubic ease-in-out
            byte alpha = (byte)Math.Clamp((int)Math.Round(from + (to - from) * eased), 0, 255);
            SetLayeredWindowAttributes(_hwnd, 0, alpha, LWA_ALPHA);
            if (t >= 1.0) break;
            await Task.Delay(8);
        }
    }
}
