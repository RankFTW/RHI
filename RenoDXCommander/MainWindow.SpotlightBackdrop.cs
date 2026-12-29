// MainWindow.SpotlightBackdrop.cs -- optional full-window background bleed in Spotlight (issue #263):
// extends the selected game's banner artwork behind the entire GameViewPanel with UniformToFill
// (strictly preserving W:H aspect ratio), a soft dark gradient scrim, and translucent card surfaces.
// Configured from Spotlight's layout cog menu (off by default).

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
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
    private ImageSource? _spotlightCustomBackdropSource;
    private string? _spotlightCustomBackdropLoadedPath;

    private void EnsureSpotlightBackdrop()
    {
        if (_spotlightBackdrop != null) return;
        var hostGrid = Content as Grid ?? GameViewPanel;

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

        if (ReferenceEquals(hostGrid, Content))
        {
            Grid.SetRow(_spotlightBackdrop, 1);
            Grid.SetRowSpan(_spotlightBackdrop, 1);
        }
        else if (hostGrid.RowDefinitions.Count > 1)
        {
            Grid.SetRowSpan(_spotlightBackdrop, hostGrid.RowDefinitions.Count);
        }
        if (hostGrid.ColumnDefinitions.Count > 1) Grid.SetColumnSpan(_spotlightBackdrop, hostGrid.ColumnDefinitions.Count);
        hostGrid.Children.Insert(0, _spotlightBackdrop);
    }

    /// <summary>Creates a normalized RelativeTransform for an ImageBrush from pan/zoom values, or null when default.</summary>
    internal static Transform? CreateImageBrushTransform(double panX, double panY, double zoom)
    {
        zoom = Math.Clamp(zoom, 1.0, 3.0);
        double maxPan = 0.5 * zoom;
        panX = Math.Clamp(panX, -maxPan, maxPan);
        panY = Math.Clamp(panY, -maxPan, maxPan);
        if (Math.Abs(panX) < 0.0005 && Math.Abs(panY) < 0.0005 && Math.Abs(zoom - 1.0) < 0.0005)
            return null;
        return new CompositeTransform
        {
            CenterX = 0.5,
            CenterY = 0.5,
            ScaleX = zoom,
            ScaleY = zoom,
            TranslateX = panX,
            TranslateY = panY,
        };
    }

    /// <summary>Applies the saved pan/zoom transform to the full-window Spotlight backdrop brush.</summary>
    internal void ApplySpotlightBackdropTransform()
    {
        if (_spotlightBackdropBrush == null) return;
        var s = ViewModel.Settings;
        bool isCustom = string.Equals(s.SpotlightBackdropMode, "Custom", StringComparison.OrdinalIgnoreCase);
        var artKey = ViewModel.SelectedGame is { } card ? ArtKey(card) : null;
        var (panX, panY, zoom) = s.GetSpotlightArtTransform(artKey, isCustom);
        _spotlightBackdropBrush.RelativeTransform = CreateImageBrushTransform(panX, panY, zoom);
    }

    /// <summary>Updates the full-window backdrop image to match the currently displayed Spotlight hero banner.</summary>
    internal void SetSpotlightBackdropArt(ImageSource? source)
    {
        _spotlightBackdropSource = source;
        if (string.Equals(ViewModel.Settings.SpotlightBackdropMode, "Custom", StringComparison.OrdinalIgnoreCase))
            return;
        if (_spotlightBackdropBrush != null)
            _spotlightBackdropBrush.ImageSource = source;
        ApplySpotlightBackdropTransform();
        if (_spotlightBackdropImage != null)
        {
            bool hasArt = source != null;
            _spotlightBackdropImage.Opacity = hasArt ? Math.Clamp(ViewModel.Settings.SpotlightBackdropOpacity, 10, 85) / 100.0 : 0;
        }
    }

    private ImageSource? ResolveCustomBackdropSource(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            _spotlightCustomBackdropSource = null;
            _spotlightCustomBackdropLoadedPath = null;
            return null;
        }
        if (_spotlightCustomBackdropSource != null
            && string.Equals(_spotlightCustomBackdropLoadedPath, path, StringComparison.OrdinalIgnoreCase))
            return _spotlightCustomBackdropSource;
        try
        {
            var bmp = new BitmapImage(new Uri(path))
            {
                DecodePixelWidth = 1920,
                CreateOptions = BitmapCreateOptions.IgnoreImageCache,
            };
            _spotlightCustomBackdropSource = bmp;
            _spotlightCustomBackdropLoadedPath = path;
            return bmp;
        }
        catch (Exception ex) when (ex is UriFormatException or IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[MainWindow.ResolveCustomBackdropSource] '{path}': {ex.Message}");
            _spotlightCustomBackdropSource = null;
            _spotlightCustomBackdropLoadedPath = null;
            return null;
        }
    }

    /// <summary>Opens a Win32 file picker to choose a custom Spotlight background image.</summary>
    internal async Task<bool> PickSpotlightCustomBackgroundAsync()
    {
        try
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            var title = L("Choose Spotlight background image");
            var file = await Task.Run(() =>
            {
                var ofn = new NativeInterop.OpenFileName();
                ofn.structSize = System.Runtime.InteropServices.Marshal.SizeOf(ofn);
                ofn.hwndOwner = hwnd;
                ofn.filter = "Images (*.jpg;*.jpeg;*.png;*.webp;*.bmp)\0*.jpg;*.jpeg;*.png;*.webp;*.bmp\0All Files (*.*)\0*.*\0";
                ofn.file = new string(new char[260]);
                ofn.maxFile = ofn.file.Length;
                ofn.title = title;
                ofn.flags = 0x00080000 | 0x00001000; // OFN_EXPLORER | OFN_FILEMUSTEXIST
                return NativeInterop.GetOpenFileName(ref ofn) ? ofn.file.TrimEnd('\0') : null;
            });
            if (string.IsNullOrEmpty(file)) return false;

            _spotlightCustomBackdropSource = null;
            _spotlightCustomBackdropLoadedPath = null;
            ViewModel.Settings.SpotlightBackdropCustomPath = file;
            ViewModel.Settings.SpotlightBackdropMode = "Custom";
            ViewModel.SaveSettingsPublic();
            ApplySpotlightBackdrop();
            CrashReporter.Log($"[MainWindow.PickSpotlightCustomBackgroundAsync] Set custom background '{file}'");
            return true;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.PickSpotlightCustomBackgroundAsync] Failed — {ex.Message}");
            return false;
        }
    }

    /// <summary>Shows or hides the Spotlight background (Off / Bleed / Fullscreen / Custom) and updates card translucency.</summary>
    internal void ApplySpotlightBackdrop()
    {
        var s = ViewModel.Settings;
        bool onGameView = ViewModel.CurrentPage == AppPage.GameView && SettingsPanel.Visibility != Visibility.Visible;
        var mode = (_spotlightOn && onGameView) ? s.SpotlightBackdropMode : "Off";
        bool active = mode is "Bleed" or "Fullscreen" or "Custom";
        bool fullscreen = mode == "Fullscreen";
        bool custom = mode == "Custom";
        bool transparentBars = active && s.SpotlightTransparentBars;
        ImageSource? activeSource = custom
            ? ResolveCustomBackdropSource(s.SpotlightBackdropCustomPath)
            : _spotlightBackdropSource;
        if (active)
        {
            EnsureSpotlightBackdrop();
            if (_spotlightBackdrop != null)
            {
                if (_spotlightBackdrop.Parent is Grid hostGrid)
                {
                    if (ReferenceEquals(hostGrid, Content))
                    {
                        Grid.SetRow(_spotlightBackdrop, transparentBars ? 0 : 1);
                        Grid.SetRowSpan(_spotlightBackdrop, transparentBars ? Math.Max(1, hostGrid.RowDefinitions.Count) : 1);
                    }
                    else if (hostGrid.RowDefinitions.Count > 1)
                    {
                        Grid.SetRowSpan(_spotlightBackdrop, hostGrid.RowDefinitions.Count);
                    }
                    if (hostGrid.ColumnDefinitions.Count > 1)
                        Grid.SetColumnSpan(_spotlightBackdrop, hostGrid.ColumnDefinitions.Count);
                }
                _spotlightBackdrop.Visibility = Visibility.Visible;
            }
            if (_spotlightBackdropBrush != null)
            {
                _spotlightBackdropBrush.AlignmentY = (fullscreen || custom) ? AlignmentY.Center : AlignmentY.Top;
                if (_spotlightBackdropBrush.ImageSource != activeSource)
                    _spotlightBackdropBrush.ImageSource = activeSource;
            }
            ApplySpotlightBackdropTransform();
            if (_spotlightBackdropScrim != null)
            {
                var baseColor = UIFactory.ThemedBrush(Windows.UI.Color.FromArgb(0xFF, 0x0B, 0x0F, 0x17)).Color;
                var scrimBrush = new LinearGradientBrush
                {
                    StartPoint = new Windows.Foundation.Point(0, 0),
                    EndPoint = new Windows.Foundation.Point(0, 1),
                };
                if (fullscreen || custom)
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
                _spotlightBackdropImage.Opacity = activeSource != null
                    ? Math.Clamp(s.SpotlightBackdropOpacity, 10, 85) / 100.0
                    : 0;
        }
        else if (_spotlightBackdrop != null)
        {
            _spotlightBackdrop.Visibility = Visibility.Collapsed;
        }

        // Let the backdrop show through behind GameViewPanel, the detail scroll area, games box, and optional top/bottom bars
        var transparent = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        if (GameViewPanel != null)
            GameViewPanel.Background = active ? transparent : UIFactory.Brush(ResourceKeys.SurfaceBaseBrush);
        if (DetailScrollViewer != null)
            DetailScrollViewer.Background = transparent; // Keep empty margins hit-testable for wheel scrolling in every layout.
        if (_contentColumn != null)
            _contentColumn.Background = active ? transparent : (_tabsChromeOn ? TabsTheme.B(TabsTheme.Page) : null);

        double cardAlpha = Math.Clamp(s.SpotlightCardOpacity, 45, 100) / 100.0;
        double barAlpha = Math.Clamp(cardAlpha, 0.50, 0.92);
        if (_xamlTopBar != null)
        {
            if (transparentBars)
                _xamlTopBar.Background = MakeTranslucentSurfaceBrush(0x0E, 0x13, 0x1D, barAlpha);
            else if (_tabsChromeBuilt)
                _xamlTopBar.Background = TabsTheme.B(TabsTheme.PanelBg);
        }
        if (_footer != null)
        {
            if (transparentBars)
                _footer.Background = MakeTranslucentSurfaceBrush(0x0E, 0x13, 0x1D, barAlpha);
            else if (_tabsChromeOn)
                _footer.Background = TabsTheme.B(TabsTheme.PanelBg);
            else if (_footerClassic is { } fc)
                _footer.Background = fc.Bg;
        }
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

        bool hideHeroArt = fullscreen || (custom && s.SpotlightBackdropCustomHideHero);
        _detailPanelBuilder?.Layout.ApplySpotlightCardTranslucency(active, hideHeroArt, cardAlpha, s.SpotlightTransparentSidePanels);
    }

    internal static SolidColorBrush MakeTranslucentSurfaceBrush(byte r, byte g, byte b, double alpha)
    {
        byte a = (byte)Math.Clamp(Math.Round(alpha * 255.0), 0, 255);
        return UIFactory.ThemedBrush(Windows.UI.Color.FromArgb(a, r, g, b));
    }

    /// <summary>Opens the consolidated Spotlight Settings dialog (Layout &amp; display + Background &amp; transparency).</summary>
    private async Task ShowSpotlightBackdropDialogAsync()
    {
        try
        {
            var xr = Content?.XamlRoot;
            if (xr == null) return;
            var s = ViewModel.Settings;

            var cog = new CogDialog(L("Spotlight"), xr);

            // ── Section 1: Layout & display ──────────────────────────────────
            cog.AddSection(L("Layout & display"));

            var listPosValues = new[]
            {
                SpotlightListPosition.Top,
                SpotlightListPosition.Bottom,
                SpotlightListPosition.Left,
                SpotlightListPosition.Right,
                SpotlightListPosition.Page,
            };
            int listPosIdx = Array.IndexOf(listPosValues, s.SpotlightListPosition);
            if (listPosIdx < 0) listPosIdx = 0;
            cog.AddCombo(
                L("Games list"),
                L("Where the games cover strip sits relative to the game page."),
                new List<string>
                {
                    L("Above the game page"),
                    L("Below the game page"),
                    L("Left of the game page"),
                    L("Right of the game page"),
                    L("On the page (movable)"),
                },
                listPosIdx,
                idx => SetListPosition(listPosValues[idx]));

            var pageAlignValues = new[] { SpotlightPageAlign.Center, SpotlightPageAlign.Left, SpotlightPageAlign.Right };
            int alignIdx = Array.IndexOf(pageAlignValues, s.SpotlightPageAlign);
            if (alignIdx < 0) alignIdx = 0;
            cog.AddCombo(
                L("Game page alignment"),
                L("Horizontal alignment of the game page when the games list is on the left or right."),
                new List<string> { L("Centred"), L("On the left"), L("On the right") },
                alignIdx,
                idx => SetPageAlign(pageAlignValues[idx]));

            var coverScales = new[] { CoverScaleSmall, 1.0, CoverScaleLarge };
            int coverIdx = Math.Abs(CoverScale - CoverScaleSmall) < 0.05 ? 0
                         : Math.Abs(CoverScale - CoverScaleLarge) < 0.05 ? 2 : 1;
            cog.AddCombo(
                L("Cover size"),
                L("Size of game cover tiles in the Spotlight strip or list."),
                new List<string> { L("Small"), L("Medium (default)"), L("Large") },
                coverIdx,
                idx => SetCoverScale(coverScales[idx]));

            cog.AddCombo(
                L("Slide-out panel"),
                L("Which side of the window Spotlight's slide-over panels open from."),
                new List<string> { L("From the left"), L("From the right") },
                s.SpotlightPanelLeft ? 0 : 1,
                idx =>
                {
                    s.SpotlightPanelLeft = idx == 0;
                    ViewModel.SaveSettingsPublic();
                    CrashReporter.Log($"[MainWindow.PanelSide] Slide-out panel: {(s.SpotlightPanelLeft ? "left" : "right")}");
                    _detailPanelBuilder.Layout.ApplyPanelSide();
                });

            cog.AddCombo(
                L("Transparent games list"),
                L("The games list blends into the page background instead of drawing its own panel box."),
                new List<string> { L("Off"), L("On") },
                s.SpotlightShelfPlain ? 1 : 0,
                idx =>
                {
                    s.SpotlightShelfPlain = idx == 1;
                    ViewModel.SaveSettingsPublic();
                    ApplySidebarColours();
                    ApplySpotlightBackdrop();
                });

            cog.AddCombo(
                L("Hide scrollbars"),
                L("Hides visible scrollbars in the main game view, cards and slide-over panels while keeping mouse-wheel and touch scrolling active. Settings keeps its scrollbar visible."),
                new List<string> { L("Off"), L("On") },
                s.HideMainScrollbars ? 1 : 0,
                idx =>
                {
                    s.HideMainScrollbars = idx == 1;
                    ViewModel.SaveSettingsPublic();
                    ApplyHideScrollbars();
                });

            // ── Section 2: Background & transparency ─────────────────────────
            cog.AddSection(L("Background & transparency"));

            int modeIdx = s.SpotlightBackdropMode switch { "Bleed" => 1, "Fullscreen" => 2, "Custom" => 3, _ => 0 };
            cog.AddCombo(
                L("Background mode"),
                L("Background bleed keeps the top hero banner and softly extends the game's artwork behind the window. Fullscreen background replaces the entire window background with the game's artwork. Custom image uses a static image file of your choice."),
                new List<string> { L("Off"), L("Background bleed"), L("Fullscreen background"), L("Custom image") },
                modeIdx,
                idx =>
                {
                    s.SpotlightBackdropMode = idx switch { 1 => "Bleed", 2 => "Fullscreen", 3 => "Custom", _ => "Off" };
                    ViewModel.SaveSettingsPublic();
                    ApplySpotlightBackdrop();
                });

            var customPathLabel = new TextBlock
            {
                Text = !string.IsNullOrWhiteSpace(s.SpotlightBackdropCustomPath) && File.Exists(s.SpotlightBackdropCustomPath)
                    ? Path.GetFileName(s.SpotlightBackdropCustomPath)
                    : L("None chosen"),
                FontSize = 12,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
            };
            var chooseBtn = cog.MakeButton(L("Choose image..."), CogButtonKind.Secondary, async () =>
            {
                if (await PickSpotlightCustomBackgroundAsync())
                    customPathLabel.Text = Path.GetFileName(s.SpotlightBackdropCustomPath);
            });
            cog.AddRow(
                L("Custom image"),
                CogDialog.Inline(customPathLabel, chooseBtn),
                L("Pick any JPG, PNG, WebP, or BMP image from your PC to use as Spotlight's background."));

            cog.AddCombo(
                L("Hide hero banner art"),
                L("When using a custom background image, hide the game's banner artwork inside the top hero card (keeps the card outline)."),
                new List<string> { L("Off"), L("On") },
                s.SpotlightBackdropCustomHideHero ? 1 : 0,
                idx =>
                {
                    s.SpotlightBackdropCustomHideHero = idx == 1;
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

            cog.AddCombo(
                L("Transparent top & bottom bars"),
                L("Extends the Spotlight background artwork behind the top toolbar and bottom status bar with a tinted semi-transparent surface."),
                new List<string> { L("Off"), L("On") },
                s.SpotlightTransparentBars ? 1 : 0,
                idx =>
                {
                    s.SpotlightTransparentBars = idx == 1;
                    ViewModel.SaveSettingsPublic();
                    ApplySpotlightBackdrop();
                });

            cog.AddCombo(
                L("Transparent side panels"),
                L("Applies a translucent dark-glass surface to Spotlight slide-over panels (Neural Rendering, DLSS / Streamline, Driver Settings) so the page shows subtly underneath."),
                new List<string> { L("Off"), L("On") },
                s.SpotlightTransparentSidePanels ? 1 : 0,
                idx =>
                {
                    s.SpotlightTransparentSidePanels = idx == 1;
                    ViewModel.SaveSettingsPublic();
                    ApplySpotlightBackdrop();
                });

            await cog.ShowAsync();
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.ShowSpotlightBackdropDialogAsync] Failed — {ex.Message}");
        }
    }
}
