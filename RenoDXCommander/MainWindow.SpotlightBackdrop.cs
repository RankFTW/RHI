// MainWindow.SpotlightBackdrop.cs -- optional full-window background bleed in Spotlight (issue #263):
// extends the selected game's banner artwork behind the entire GameViewPanel with UniformToFill
// (strictly preserving W:H aspect ratio), a soft dark gradient scrim, and translucent card surfaces.
// Configured from Spotlight's layout cog menu (off by default).

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    private Grid? _spotlightBackdrop;
    private Border? _spotlightBackdropImage;
    private ImageBrush? _spotlightBackdropBrush;
    private Border? _spotlightBackdropScrim;
    private ImageSource? _spotlightBackdropSource;

    private void EnsureSpotlightBackdrop()
    {
        if (_spotlightBackdrop != null) return;
        var gv = GameViewPanel;

        _spotlightBackdropBrush = new ImageBrush
        {
            Stretch = Stretch.UniformToFill,
            AlignmentX = AlignmentX.Center,
            AlignmentY = AlignmentY.Center,
        };
        _spotlightBackdropImage = new Border
        {
            Background = _spotlightBackdropBrush,
            Opacity = 0.50,
            IsHitTestVisible = false,
        };

        // Light tint into RHI's themed base colour so the single full-window background stays vivid and readable
        var baseColor = UIFactory.ThemedBrush(Windows.UI.Color.FromArgb(0xFF, 0x0B, 0x0F, 0x17)).Color;
        var scrimBrush = new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0, 0),
            EndPoint = new Windows.Foundation.Point(0, 1),
        };
        scrimBrush.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0x28, baseColor.R, baseColor.G, baseColor.B), Offset = 0.0 });
        scrimBrush.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0x55, baseColor.R, baseColor.G, baseColor.B), Offset = 0.5 });
        scrimBrush.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0x99, baseColor.R, baseColor.G, baseColor.B), Offset = 1.0 });

        _spotlightBackdropScrim = new Border
        {
            Background = scrimBrush,
            IsHitTestVisible = false,
        };

        _spotlightBackdrop = new Grid
        {
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
        };
        _spotlightBackdrop.Children.Add(_spotlightBackdropImage);
        _spotlightBackdrop.Children.Add(_spotlightBackdropScrim);

        if (gv.RowDefinitions.Count > 1) Grid.SetRowSpan(_spotlightBackdrop, gv.RowDefinitions.Count);
        if (gv.ColumnDefinitions.Count > 1) Grid.SetColumnSpan(_spotlightBackdrop, gv.ColumnDefinitions.Count);
        gv.Children.Insert(0, _spotlightBackdrop);
    }

    /// <summary>Updates the full-window backdrop image to match the currently displayed Spotlight hero banner.</summary>
    internal void SetSpotlightBackdropArt(ImageSource? source)
    {
        _spotlightBackdropSource = source;
        if (_spotlightBackdropBrush != null)
            _spotlightBackdropBrush.ImageSource = source;
        if (_spotlightBackdropImage != null)
        {
            bool hasArt = source != null;
            _spotlightBackdropImage.Opacity = hasArt ? Math.Clamp(ViewModel.Settings.SpotlightBackdropOpacity, 10, 85) / 100.0 : 0;
        }
    }

    /// <summary>Shows or hides the Spotlight background (Off / Bleed / Fullscreen) and updates card translucency.</summary>
    internal void ApplySpotlightBackdrop()
    {
        var s = ViewModel.Settings;
        var mode = _spotlightOn ? s.SpotlightBackdropMode : "Off";
        bool active = mode is "Bleed" or "Fullscreen";
        bool fullscreen = mode == "Fullscreen";
        if (active)
        {
            EnsureSpotlightBackdrop();
            if (_spotlightBackdrop != null)
            {
                var gv = GameViewPanel;
                if (gv.RowDefinitions.Count > 1) Grid.SetRowSpan(_spotlightBackdrop, gv.RowDefinitions.Count);
                if (gv.ColumnDefinitions.Count > 1) Grid.SetColumnSpan(_spotlightBackdrop, gv.ColumnDefinitions.Count);
                _spotlightBackdrop.Visibility = Visibility.Visible;
            }
            if (_spotlightBackdropBrush != null)
            {
                _spotlightBackdropBrush.AlignmentY = fullscreen ? AlignmentY.Center : AlignmentY.Top;
                if (_spotlightBackdropBrush.ImageSource != _spotlightBackdropSource)
                    _spotlightBackdropBrush.ImageSource = _spotlightBackdropSource;
            }
            if (_spotlightBackdropScrim != null)
            {
                var baseColor = UIFactory.ThemedBrush(Windows.UI.Color.FromArgb(0xFF, 0x0B, 0x0F, 0x17)).Color;
                var scrimBrush = new LinearGradientBrush
                {
                    StartPoint = new Windows.Foundation.Point(0, 0),
                    EndPoint = new Windows.Foundation.Point(0, 1),
                };
                if (fullscreen)
                {
                    scrimBrush.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0x28, baseColor.R, baseColor.G, baseColor.B), Offset = 0.0 });
                    scrimBrush.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0x55, baseColor.R, baseColor.G, baseColor.B), Offset = 0.5 });
                    scrimBrush.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0x99, baseColor.R, baseColor.G, baseColor.B), Offset = 1.0 });
                }
                else
                {
                    scrimBrush.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0x38, baseColor.R, baseColor.G, baseColor.B), Offset = 0.0 });
                    scrimBrush.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0x88, baseColor.R, baseColor.G, baseColor.B), Offset = 0.45 });
                    scrimBrush.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0xCC, baseColor.R, baseColor.G, baseColor.B), Offset = 1.0 });
                }
                _spotlightBackdropScrim.Background = scrimBrush;
            }
            if (_spotlightBackdropImage != null)
                _spotlightBackdropImage.Opacity = _spotlightBackdropSource != null
                    ? Math.Clamp(s.SpotlightBackdropOpacity, 10, 85) / 100.0
                    : 0;
        }
        else if (_spotlightBackdrop != null)
        {
            _spotlightBackdrop.Visibility = Visibility.Collapsed;
        }

        // Let the backdrop show through behind the detail scroll area and games box
        var transparent = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        if (DetailScrollViewer != null)
            DetailScrollViewer.Background = active ? transparent : null;
        if (_contentColumn != null)
            _contentColumn.Background = active ? transparent : (_tabsChromeOn ? TabsTheme.B(TabsTheme.Page) : null);

        double cardAlpha = Math.Clamp(s.SpotlightCardOpacity, 45, 100) / 100.0;
        if (_pageGamesBox != null)
        {
            bool plain = _spotlightOn && s.SpotlightShelfPlain;
            if (plain)
                _pageGamesBox.Background = transparent;
            else if (active)
                _pageGamesBox.Background = MakeTranslucentSurfaceBrush(0x0E, 0x13, 0x1D, cardAlpha);
            else
                _pageGamesBox.Background = TabsTheme.B(TabsTheme.PanelBg);
        }

        _detailPanelBuilder?.Layout.ApplySpotlightCardTranslucency(active, fullscreen, cardAlpha);
    }

    internal static SolidColorBrush MakeTranslucentSurfaceBrush(byte r, byte g, byte b, double alpha)
    {
        byte a = (byte)Math.Clamp(Math.Round(alpha * 255.0), 0, 255);
        return UIFactory.ThemedBrush(Windows.UI.Color.FromArgb(a, r, g, b));
    }

    /// <summary>Opens the Background Bleed customisation dialog from Spotlight's layout cog.</summary>
    private async Task ShowSpotlightBackdropDialogAsync()
    {
        try
        {
            var xr = Content?.XamlRoot;
            if (xr == null) return;
            var s = ViewModel.Settings;

            var cog = new CogDialog(L("Background"), xr);
            cog.AddSection(L("Spotlight window background"));

            int modeIdx = s.SpotlightBackdropMode switch { "Bleed" => 1, "Fullscreen" => 2, _ => 0 };
            cog.AddCombo(
                L("Background mode"),
                L("Background bleed keeps the top hero banner and softly extends the artwork behind the window. Fullscreen background replaces the entire window background with one continuous image (preserving aspect ratio)."),
                new List<string> { L("Off"), L("Background bleed"), L("Fullscreen background") },
                modeIdx,
                idx =>
                {
                    s.SpotlightBackdropMode = idx switch { 1 => "Bleed", 2 => "Fullscreen", _ => "Off" };
                    ViewModel.SaveSettingsPublic();
                    ApplySpotlightBackdrop();
                });

            static Grid MakePercentSlider(int min, int max, int initial, Action<int> onChanged)
            {
                var label = new TextBlock
                {
                    Text = $"{initial}%",
                    FontSize = 12,
                    Width = 38,
                    TextAlignment = TextAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
                };
                var slider = new Slider
                {
                    Minimum = min,
                    Maximum = max,
                    StepFrequency = 5,
                    Value = initial,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                slider.ValueChanged += (_, e) =>
                {
                    int val = Math.Clamp((int)Math.Round(e.NewValue), min, max);
                    label.Text = $"{val}%";
                    onChanged(val);
                };
                return CogDialog.Inline(slider, label);
            }

            cog.AddRow(
                L("Artwork brightness"),
                MakePercentSlider(10, 85, s.SpotlightBackdropOpacity, val =>
                {
                    s.SpotlightBackdropOpacity = val;
                    ViewModel.SaveSettingsPublic();
                    ApplySpotlightBackdrop();
                }),
                L("How brightly the game's banner shows behind the interface. Lower values keep text and controls easier to read."));

            cog.AddRow(
                L("Card opacity"),
                MakePercentSlider(45, 100, s.SpotlightCardOpacity, val =>
                {
                    s.SpotlightCardOpacity = val;
                    ViewModel.SaveSettingsPublic();
                    ApplySpotlightBackdrop();
                }),
                L("Transparency of Spotlight cards and panels while background bleed is on. Lower values let more artwork show through."));

            await cog.ShowAsync();
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.ShowSpotlightBackdropDialogAsync] Failed — {ex.Message}");
        }
    }
}
