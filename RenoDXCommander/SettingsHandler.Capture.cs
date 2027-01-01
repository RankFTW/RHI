// SettingsHandler.Capture.cs — Capture & Instant Replay card inside Settings › Overlay, Quick Switch & Achievements.
// Built in C# (XAML constraint). Controls RHI.Capture.exe settings, codec/HDR/FPS/bitrate, output folder, and hotkeys.

using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public partial class SettingsHandler
{
    private ComboBox? _captureEnabledCombo;
    private ComboBox? _captureTargetCombo;
    private ComboBox? _captureMethodCombo;
    private ComboBox? _captureReplayCombo;
    private ComboBox? _captureReplayOnlyInGameCombo;
    private ComboBox? _captureReplayDurationCombo;
    private ComboBox? _captureCodecCombo;
    private ComboBox? _captureHdrCombo;
    private ComboBox? _captureRangeCombo;
    private ComboBox? _captureFpsCombo;
    private ComboBox? _captureResCombo;
    private ComboBox? _captureBitrateCombo;
    private ComboBox? _captureMaxSizeCombo;
    private Grid? _captureCustomMaxSizeRow;
    private TextBox? _captureCustomMaxSizeBox;
    private ComboBox? _captureAudioCombo;
    private ComboBox? _captureAudioQualityCombo;
    private ComboBox? _captureAudioChannelsCombo;
    private ComboBox? _captureMicCombo;
    private ComboBox? _captureSeparateMicCombo;
    private ComboBox? _captureCursorCombo;
    private ComboBox? _captureReplayIndCombo;
    private ComboBox? _captureRecordIndCombo;
    private ComboBox? _captureIndCornerCombo;
    private ComboBox? _captureSoundCombo;
    private ComboBox? _captureSaveSnipCombo;
    private ComboBox? _captureScreenshotProviderCombo;
    private ComboBox? _capturePerGamePicturesCombo;
    private TextBox? _captureRecordHotkeyBox;
    private TextBox? _captureReplayHotkeyBox;
    private TextBox? _captureToggleReplayHotkeyBox;
    private TextBox? _captureOverlayHotkeyBox;
    private TextBox? _captureRegionRecordHotkeyBox;
    private TextBox? _captureSnipImageHotkeyBox;
    private TextBox? _captureScreenshotHotkeyBox;
    private TextBlock? _captureFolderText;
    private Button? _captureResetFolderBtn;
    private TextBlock? _capturePicturesFolderText;
    private Button? _captureResetPicturesFolderBtn;
    private TextBlock? _captureStatusText;

    internal static string[] CaptureMethodLabels => [L("Auto"), "Windows Graphics Capture", "DXGI Desktop Duplication"];
    internal static string CaptureMethodTip => L("Auto uses Windows Graphics Capture. DXGI Desktop Duplication records a full monitor or region. RHI switches to Windows Graphics Capture for windows, cursor capture or unsupported HDR formats.");

    private static readonly int[] CaptureReplayDurations = { 15, 30, 60, 120, 300 };
    private static readonly int[] CaptureFpsChoices = { 30, 60, 120 };
    private static readonly int[] CaptureResChoices = { 0, 1440, 1080 };
    private static readonly int[] CaptureBitrateChoices = { 20, 40, 60, 80, 100 };
    private static readonly int[] CaptureMaxSizeChoices = { 0, 10, 25, 50, 99, 250, 500 };
    private static readonly string[] CaptureCornerChoices =
    {
        CaptureProtocol.CornerTopLeft,
        CaptureProtocol.CornerTopRight,
        CaptureProtocol.CornerBottomLeft,
        CaptureProtocol.CornerBottomRight,
    };
    private static readonly string[] CaptureAudioQualityChoices =
    {
        CaptureProtocol.AudioAac128,
        CaptureProtocol.AudioAac192,
        CaptureProtocol.AudioFlac,
    };

    private void AddCaptureCard(StackPanel section)
    {
        var st = ViewModel.Settings;
        var card = new Border { Style = FindStyle("SettingsCardStyle") };
        var body = new StackPanel { Spacing = 12 };
        card.Child = body;

        var head = new StackPanel { Spacing = 3 };
        head.Children.Add(new TextBlock { Text = L("Capture & Instant Replay (experimental)"), Style = FindStyle("SettingsCardTitleStyle") });
        head.Children.Add(new TextBlock
        {
            Text = L("Native zero-copy gameplay recording and Instant Replay using your GPU's hardware encoder (NVENC / AMF / QSV) — no NVIDIA App needed, anti-cheat safe, with 10-bit HDR10 support."),
            Style = FindStyle("SettingsCardDescStyle"),
            TextWrapping = TextWrapping.Wrap,
        });
        body.Children.Add(head);

        var columns = new Grid();
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var left = new StackPanel { Spacing = 9, Margin = new Thickness(0, 0, 20, 0), VerticalAlignment = VerticalAlignment.Top };
        var divider = new Border { Width = 1, Background = UIFactory.Brush(ResourceKeys.BorderDefaultBrush) };
        var right = new StackPanel { Spacing = 9, Margin = new Thickness(20, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top };
        Grid.SetColumn(divider, 1);
        Grid.SetColumn(right, 2);
        columns.Children.Add(left);
        columns.Children.Add(divider);
        columns.Children.Add(right);

        ComboBox MakeCombo(IEnumerable<string> items, int selectedIdx, Action<int> onChanged, string name, string? tooltip = null)
        {
            var cb = new ComboBox { Style = FindStyle("SettingsComboStyle") };
            foreach (var item in items) cb.Items.Add(new ComboBoxItem { Content = item });
            cb.SelectedIndex = Math.Clamp(selectedIdx, 0, Math.Max(0, cb.Items.Count - 1));
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(cb, name);
            if (!string.IsNullOrEmpty(tooltip)) ToolTipService.SetToolTip(cb, tooltip);
            cb.SelectionChanged += (_, _) =>
            {
                if (cb.SelectedIndex < 0) return;
                onChanged(cb.SelectedIndex);
            };
            return cb;
        }

        Grid AddTip(Grid row, string tip)
        {
            ToolTipService.SetToolTip(row, tip);
            return row;
        }

        void AddGroupHeader(StackPanel col, string title, bool isFirst = false)
        {
            if (!isFirst)
            {
                col.Children.Add(new Border
                {
                    Height = 1,
                    Background = UIFactory.Brush(ResourceKeys.BorderDefaultBrush),
                    Margin = new Thickness(0, 6, 0, 2),
                });
            }
            col.Children.Add(new TextBlock
            {
                Text = title.ToUpperInvariant(),
                FontSize = 11,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                CharacterSpacing = 80,
                Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush),
                Margin = new Thickness(0, isFirst ? 0 : 2, 0, 2),
            });
        }

        // ── Left column: General & Instant Replay + Video & Quality ──────────────
        AddGroupHeader(left, L("General & Instant Replay"), isFirst: true);

        var enabledTip = L("Turns on RHI's built-in hardware recorder and global capture hotkeys. Both capture methods work without DLL injection or the NVIDIA App.");
        var enabledRow = AddTip(MakeSettingRow(L("Gameplay capture"), out var enabledCell), enabledTip);
        _captureEnabledCombo = MakeCombo(new[] { L("Off"), L("On") }, st.CaptureEnabled ? 1 : 0, i =>
        {
            bool on = i == 1;
            if (on == st.CaptureEnabled) return;
            st.CaptureEnabled = on;
            ViewModel.SaveSettingsPublic();
            _window.ApplyCaptureSettings();
            UpdateCaptureStatus();
        }, L("Gameplay capture"), enabledTip);
        enabledCell.Child = _captureEnabledCombo;
        left.Children.Add(enabledRow);

        var targetTip = L("Auto records the active game window when one is in front, or the desktop otherwise. Desktop always records the full monitor (SDR or 10-bit HDR10).");
        var targetRow = AddTip(MakeSettingRow(L("Capture target"), out var targetCell), targetTip);
        _captureTargetCombo = MakeCombo(
            new[] { L("Auto (game / desktop)"), L("Desktop (full monitor)") },
            string.Equals(st.CaptureTarget, CaptureProtocol.TargetDesktop, StringComparison.OrdinalIgnoreCase) ? 1 : 0,
            i =>
            {
                st.CaptureTarget = i == 1 ? CaptureProtocol.TargetDesktop : CaptureProtocol.TargetAuto;
                ViewModel.SaveSettingsPublic();
            }, L("Capture target"), targetTip);
        targetCell.Child = _captureTargetCombo;
        left.Children.Add(targetRow);

        var methodRow = AddTip(MakeSettingRow(L("Capture method"), out var methodCell), CaptureMethodTip);
        _captureMethodCombo = MakeCombo(CaptureMethodLabels, CaptureProtocol.MethodIndex(st.CaptureMethod),
            i =>
            {
                var method = CaptureProtocol.Methods[i];
                if (st.CaptureMethod == method) return;
                st.CaptureMethod = method;
                ViewModel.SaveSettingsPublic();
                _window.ScheduleCaptureReplayRestart();
            }, L("Capture method"), CaptureMethodTip);
        methodCell.Child = _captureMethodCombo;
        left.Children.Add(methodRow);

        var replayTip = L("Continuously keeps the last N seconds of gameplay in a rolling RAM buffer so you can press the Save replay hotkey at any time to save a clip without disk thrashing.");
        var replayRow = AddTip(MakeSettingRow(L("Instant Replay"), out var replayCell), replayTip);
        _captureReplayCombo = MakeCombo(new[] { L("Off"), L("On") }, st.CaptureReplayEnabled ? 1 : 0, i =>
        {
            bool on = i == 1;
            if (on == st.CaptureReplayEnabled) return;
            st.CaptureReplayEnabled = on;
            if (on && !st.CaptureEnabled)
            {
                st.CaptureEnabled = true;
                if (_captureEnabledCombo != null) _captureEnabledCombo.SelectedIndex = 1;
            }
            ViewModel.SaveSettingsPublic();
            _window.ApplyCaptureSettings();
            UpdateCaptureStatus();
        }, L("Instant Replay"), replayTip);
        replayCell.Child = _captureReplayCombo;
        left.Children.Add(replayRow);

        var onlyInGameTip = L("When On, Instant Replay automatically arms when a tracked game starts and disarms when it closes, keeping your GPU encoder completely idle on the desktop.");
        var onlyInGameRow = AddTip(MakeSettingRow(L("Arm replay only in games"), out var onlyInGameCell), onlyInGameTip);
        _captureReplayOnlyInGameCombo = MakeCombo(new[] { L("Off"), L("On") }, st.CaptureReplayOnlyInGame ? 1 : 0, i =>
        {
            bool on = i == 1;
            if (on == st.CaptureReplayOnlyInGame) return;
            st.CaptureReplayOnlyInGame = on;
            ViewModel.SaveSettingsPublic();
            _window.ApplyCaptureSettings();
        }, L("Arm replay only in games"), onlyInGameTip);
        onlyInGameCell.Child = _captureReplayOnlyInGameCombo;
        left.Children.Add(onlyInGameRow);

        var durTip = L("How far back Instant Replay keeps in RAM. Longer durations use more RAM (see the estimate at the bottom of this card).");
        var durRow = AddTip(MakeSettingRow(L("Replay length"), out var durCell), durTip);
        int durIdx = Math.Max(0, Array.IndexOf(CaptureReplayDurations, st.CaptureReplaySeconds));
        _captureReplayDurationCombo = MakeCombo(
            new[] { L("15 seconds"), L("30 seconds"), L("1 minute"), L("2 minutes"), L("5 minutes") }, durIdx, i =>
            {
                st.CaptureReplaySeconds = CaptureReplayDurations[i];
                ViewModel.SaveSettingsPublic();
                _window.ScheduleCaptureReplayRestart();
                UpdateCaptureStatus();
            }, L("Replay length"), durTip);
        durCell.Child = _captureReplayDurationCombo;
        left.Children.Add(durRow);

        var snipDiskTip = L("When On, snipped images are saved to your RHI Pictures folder and copied to the clipboard. When Off, snipped images go straight to the clipboard without saving a file to disk.");
        var snipDiskRow = AddTip(MakeSettingRow(L("Save snipped images to disk"), out var snipDiskCell), snipDiskTip);
        _captureSaveSnipCombo = MakeCombo(new[] { L("Off (clipboard only)"), L("On") }, st.CaptureSaveSnipToDisk ? 1 : 0, i =>
        {
            st.CaptureSaveSnipToDisk = i == 1;
            ViewModel.SaveSettingsPublic();
        }, L("Save snipped images to disk"), snipDiskTip);
        snipDiskCell.Child = _captureSaveSnipCombo;
        left.Children.Add(snipDiskRow);

        var shotProvTip = L("Choose whether ReShade or RHI is your main screenshot tool. Choosing RHI unbinds ReShade's screenshot key (KeyScreenshot=0,0,0,0) in non-locked games so you can bind Print Screen or any key to RHI without taking duplicate screenshots. Spotlight and the overlay merge RHI Pictures and ReShade screenshots newest-first.");
        var shotProvRow = AddTip(MakeSettingRow(L("Main screenshot tool"), out var shotProvCell), shotProvTip);
        _captureScreenshotProviderCombo = MakeCombo(
            new[] { "ReShade", "RHI" },
            string.Equals(st.ScreenshotProvider, CaptureProtocol.ProviderRhi, StringComparison.OrdinalIgnoreCase) ? 1 : 0,
            i =>
            {
                var next = i == 1 ? CaptureProtocol.ProviderRhi : CaptureProtocol.ProviderReShade;
                if (string.Equals(st.ScreenshotProvider, next, StringComparison.OrdinalIgnoreCase)) return;
                st.ScreenshotProvider = next;
                ViewModel.SaveSettingsPublic();
                SyncReShadeScreenshotProviderAsync(next).SafeFireAndForget("SettingsHandler.Capture.SyncScreenshotProvider");
            }, L("Main screenshot tool"), shotProvTip);
        shotProvCell.Child = _captureScreenshotProviderCombo;
        left.Children.Add(shotProvRow);

        var perGamePicTip = L("When On, RHI saves each game's screenshots and image snips in its own subfolder inside RHI Pictures (e.g. Pictures\\RHI Pictures\\Game Name\\).");
        var perGamePicRow = AddTip(MakeSettingRow(L("Per-game picture folders"), out var perGamePicCell), perGamePicTip);
        _capturePerGamePicturesCombo = MakeCombo(new[] { L("Off"), L("On") }, st.CapturePerGamePicturesFolders ? 1 : 0, i =>
        {
            st.CapturePerGamePicturesFolders = i == 1;
            ViewModel.SaveSettingsPublic();
        }, L("Per-game picture folders"), perGamePicTip);
        perGamePicCell.Child = _capturePerGamePicturesCombo;
        left.Children.Add(perGamePicRow);

        AddGroupHeader(left, L("Video & Quality"));

        var codecTip = L("Hardware video encoder. HEVC (H.265) is recommended for 10-bit HDR10 and wide compatibility. AV1 offers smaller files on RTX 40/50, RX 7000+ and Arc. H.264 is SDR only.");
        var codecRow = AddTip(MakeSettingRow(L("Video codec"), out var codecCell), codecTip);
        int codecIdx = st.CaptureCodec switch { CaptureProtocol.CodecAv1 => 1, CaptureProtocol.CodecH264 => 2, _ => 0 };
        _captureCodecCombo = MakeCombo(new[] { "HEVC (H.265)", "AV1", "H.264" }, codecIdx, i =>
        {
            st.CaptureCodec = i switch { 1 => CaptureProtocol.CodecAv1, 2 => CaptureProtocol.CodecH264, _ => CaptureProtocol.CodecHevc };
            ViewModel.SaveSettingsPublic();
            _window.ScheduleCaptureReplayRestart();
        }, L("Video codec"), codecTip);
        codecCell.Child = _captureCodecCombo;
        left.Children.Add(codecRow);

        var hdrTip = L("Auto (10-bit HDR10): records native 10-bit BT.2020 PQ HDR10 when Windows HDR is active and SDR otherwise. Tonemap to SDR: converts HDR games to standard SDR clips for easy sharing. SDR only: forces 8-bit SDR capture.");
        var hdrRow = AddTip(MakeSettingRow(L("HDR recording"), out var hdrCell), hdrTip);
        int hdrIdx = st.CaptureHdrMode switch { CaptureProtocol.HdrTonemap => 1, CaptureProtocol.HdrSdr => 2, _ => 0 };
        _captureHdrCombo = MakeCombo(new[] { L("Auto (10-bit HDR10)"), L("Tonemap to SDR"), L("SDR only") }, hdrIdx, i =>
        {
            st.CaptureHdrMode = i switch { 1 => CaptureProtocol.HdrTonemap, 2 => CaptureProtocol.HdrSdr, _ => CaptureProtocol.HdrAuto };
            ViewModel.SaveSettingsPublic();
            _window.ScheduleCaptureReplayRestart();
        }, L("HDR recording"), hdrTip);
        hdrCell.Child = _captureHdrCombo;
        left.Children.Add(hdrRow);

        var rangeTip = L("Limited (standard): TV/broadcast range (16–235 / 64–940) — best compatibility with YouTube, Discord, browsers and TVs. Full: uses the entire 0–255 / 0–1023 range for extra precision in DaVinci Resolve, Premiere, mpv and madVR.");
        var rangeRow = AddTip(MakeSettingRow(L("Colour range"), out var rangeCell), rangeTip);
        _captureRangeCombo = MakeCombo(
            new[] { L("Limited (standard)"), L("Full") },
            string.Equals(st.CaptureColorRange, CaptureProtocol.RangeFull, StringComparison.OrdinalIgnoreCase) ? 1 : 0,
            i =>
            {
                if (i == 1 && !st.CaptureFullRangeWarned)
                {
                    ConfirmFullColorRangeAsync().SafeFireAndForget("SettingsHandler.Capture.ConfirmFullColorRange");
                    return;
                }
                st.CaptureColorRange = i == 1 ? CaptureProtocol.RangeFull : CaptureProtocol.RangeLimited;
                ViewModel.SaveSettingsPublic();
                _window.ScheduleCaptureReplayRestart();
            }, L("Colour range"), rangeTip);
        rangeCell.Child = _captureRangeCombo;
        left.Children.Add(rangeRow);

        var fpsTip = L("Target recording frame rate. 60 fps is the best balance of smoothness and file size; 120 fps uses more encoder bandwidth and bitrate.");
        var fpsRow = AddTip(MakeSettingRow(L("Frame rate"), out var fpsCell), fpsTip);
        int fpsIdx = Math.Max(0, Array.IndexOf(CaptureFpsChoices, st.CaptureFps));
        _captureFpsCombo = MakeCombo(new[] { "30 fps", "60 fps", "120 fps" }, fpsIdx, i =>
        {
            st.CaptureFps = CaptureFpsChoices[i];
            ViewModel.SaveSettingsPublic();
            _window.ScheduleCaptureReplayRestart();
        }, L("Frame rate"), fpsTip);
        fpsCell.Child = _captureFpsCombo;
        left.Children.Add(fpsRow);

        var resTip = L("Native records at the game or monitor's full resolution. 1440p and 1080p downscale on the GPU during capture to save disk space and RAM.");
        var resRow = AddTip(MakeSettingRow(L("Resolution"), out var resCell), resTip);
        int resIdx = Math.Max(0, Array.IndexOf(CaptureResChoices, st.CaptureMaxHeight));
        _captureResCombo = MakeCombo(new[] { L("Native"), "1440p", "1080p" }, resIdx, i =>
        {
            st.CaptureMaxHeight = CaptureResChoices[i];
            ViewModel.SaveSettingsPublic();
            _window.ScheduleCaptureReplayRestart();
        }, L("Resolution"), resTip);
        resCell.Child = _captureResCombo;
        left.Children.Add(resRow);

        var brTip = L("Target video bitrate. Higher bitrates look sharper in fast motion and 4K HDR, but produce larger files and use more Instant Replay RAM.");
        var brRow = AddTip(MakeSettingRow(L("Bitrate"), out var brCell), brTip);
        int brIdx = Math.Max(0, Array.IndexOf(CaptureBitrateChoices, st.CaptureBitrateMbps));
        _captureBitrateCombo = MakeCombo(new[] { "20 Mbps", "40 Mbps", "60 Mbps", "80 Mbps", "100 Mbps" }, brIdx, i =>
        {
            st.CaptureBitrateMbps = CaptureBitrateChoices[i];
            ViewModel.SaveSettingsPublic();
            _window.ScheduleCaptureReplayRestart();
            UpdateCaptureStatus();
        }, L("Bitrate"), brTip);
        brCell.Child = _captureBitrateCombo;
        left.Children.Add(brRow);

        var maxSizeTip = L("Caps saved MP4 size (e.g. 99 MB for Discord or web uploads). Instant Replay trims the oldest frames to stay under the cap; manual recording stops cleanly at the cap.");
        var maxSizeRow = AddTip(MakeSettingRow(L("Max file size"), out var maxSizeCell), maxSizeTip);
        int presetIdx = Array.IndexOf(CaptureMaxSizeChoices, st.CaptureMaxFileSizeMb);
        bool isCustomMaxSize = presetIdx < 0 && st.CaptureMaxFileSizeMb > 0;
        int maxSizeIdx = isCustomMaxSize ? CaptureMaxSizeChoices.Length : Math.Max(0, presetIdx);

        var customMaxRow = AddTip(MakeSettingRow(L("Custom max size (MB)"), out var customMaxCell), maxSizeTip);
        _captureCustomMaxSizeRow = customMaxRow;
        customMaxRow.Visibility = isCustomMaxSize ? Visibility.Visible : Visibility.Collapsed;
        var customMaxBox = new TextBox
        {
            Text = (st.CaptureMaxFileSizeMb > 0 ? st.CaptureMaxFileSizeMb : 100).ToString(System.Globalization.CultureInfo.InvariantCulture),
            PlaceholderText = "100",
            FontSize = 12,
            MinWidth = 140,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(customMaxBox, L("Custom max size (MB)"));
        void CommitCustomMaxSize()
        {
            if (int.TryParse(customMaxBox.Text.Trim(), out int mb) && mb > 0)
            {
                mb = Math.Clamp(mb, 1, 102400);
                customMaxBox.Text = mb.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (st.CaptureMaxFileSizeMb != mb)
                {
                    st.CaptureMaxFileSizeMb = mb;
                    ViewModel.SaveSettingsPublic();
                    _window.ScheduleCaptureReplayRestart();
                    UpdateCaptureStatus();
                }
            }
        }
        customMaxBox.LostFocus += (_, _) => CommitCustomMaxSize();
        customMaxBox.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Enter)
            {
                e.Handled = true;
                CommitCustomMaxSize();
            }
        };
        _captureCustomMaxSizeBox = customMaxBox;
        customMaxCell.Child = customMaxBox;

        _captureMaxSizeCombo = MakeCombo(
            new[] { L("Unlimited"), "10 MB", "25 MB", "50 MB", "99 MB", "250 MB", "500 MB", L("Custom") }, maxSizeIdx, i =>
            {
                bool custom = i >= CaptureMaxSizeChoices.Length;
                customMaxRow.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;
                if (custom)
                {
                    CommitCustomMaxSize();
                }
                else
                {
                    st.CaptureMaxFileSizeMb = CaptureMaxSizeChoices[i];
                    ViewModel.SaveSettingsPublic();
                    _window.ScheduleCaptureReplayRestart();
                    UpdateCaptureStatus();
                }
            }, L("Max file size"), maxSizeTip);
        maxSizeCell.Child = _captureMaxSizeCombo;
        left.Children.Add(maxSizeRow);
        left.Children.Add(customMaxRow);

        // ── Right column: Audio + Indicators & Cursor + Hotkeys ──────────────────
        AddGroupHeader(right, L("Audio"), isFirst: true);

        var audTip = L("Captures game and Windows system audio via WASAPI loopback (48 kHz stereo, with automatic 5.1/7.1 downmix).");
        var audRow = AddTip(MakeSettingRow(L("System audio"), out var audCell), audTip);
        _captureAudioCombo = MakeCombo(new[] { L("Off"), L("On") }, st.CaptureAudioEnabled ? 1 : 0, i =>
        {
            st.CaptureAudioEnabled = i == 1;
            ViewModel.SaveSettingsPublic();
            _window.ScheduleCaptureReplayRestart();
        }, L("System audio"), audTip);
        audCell.Child = _captureAudioCombo;
        right.Children.Add(audRow);

        var audQualTip = L("192 kbps (AAC) is the highest built-in Windows AAC bitrate and plays everywhere (Discord, browsers, phones). 128 kbps (AAC) makes slightly smaller files. Lossless (FLAC) records bit-perfect 48 kHz audio for video editors and VLC.");
        var audQualRow = AddTip(MakeSettingRow(L("Audio quality"), out var audQualCell), audQualTip);
        int audQualIdx = Math.Max(0, Array.IndexOf(CaptureAudioQualityChoices, CaptureProtocol.NormalizeAudioQuality(st.CaptureAudioQuality)));
        _captureAudioQualityCombo = MakeCombo(
            new[] { L("128 kbps (AAC)"), L("192 kbps (AAC)"), L("Lossless (FLAC)") }, audQualIdx, i =>
            {
                st.CaptureAudioQuality = CaptureAudioQualityChoices[i];
                ViewModel.SaveSettingsPublic();
                _window.ScheduleCaptureReplayRestart();
            }, L("Audio quality"), audQualTip);
        audQualCell.Child = _captureAudioQualityCombo;
        right.Children.Add(audQualRow);

        var audChTip = L("Stereo (downmix) mixes 5.1/7.1 down to stereo for best compatibility everywhere (Discord, browsers, headphones). Surround keeps native 5.1 on AAC/FLAC and native 7.1 on Lossless FLAC (7.1 folds to 5.1 on AAC; stereo devices always record stereo).");
        var audChRow = AddTip(MakeSettingRow(L("Audio channels"), out var audChCell), audChTip);
        _captureAudioChannelsCombo = MakeCombo(
            new[] { L("Stereo (downmix)"), L("Surround (keep 5.1 / 7.1)") },
            string.Equals(st.CaptureAudioChannels, CaptureProtocol.AudioChannelsSurround, StringComparison.OrdinalIgnoreCase) ? 1 : 0,
            i =>
            {
                st.CaptureAudioChannels = i == 1 ? CaptureProtocol.AudioChannelsSurround : CaptureProtocol.AudioChannelsStereo;
                ViewModel.SaveSettingsPublic();
                _window.ScheduleCaptureReplayRestart();
            }, L("Audio channels"), audChTip);
        audChCell.Child = _captureAudioChannelsCombo;
        right.Children.Add(audChRow);

        var micTip = L("Also captures your default Windows microphone alongside game audio.");
        var micRow = AddTip(MakeSettingRow(L("Microphone"), out var micCell), micTip);
        _captureMicCombo = MakeCombo(new[] { L("Off"), L("On") }, st.CaptureMicEnabled ? 1 : 0, i =>
        {
            st.CaptureMicEnabled = i == 1;
            ViewModel.SaveSettingsPublic();
            _window.ScheduleCaptureReplayRestart();
        }, L("Microphone"), micTip);
        micCell.Child = _captureMicCombo;
        right.Children.Add(micRow);

        var sepMicTip = L("When On, saves your microphone on a second audio track in the MP4 so you can adjust or mute it separately in a video editor. When Off, mixes mic into the main audio track.");
        var sepMicRow = AddTip(MakeSettingRow(L("Separate mic audio track"), out var sepMicCell), sepMicTip);
        _captureSeparateMicCombo = MakeCombo(new[] { L("Off"), L("On") }, st.CaptureSeparateMicTrack ? 1 : 0, i =>
        {
            st.CaptureSeparateMicTrack = i == 1;
            ViewModel.SaveSettingsPublic();
            _window.ScheduleCaptureReplayRestart();
        }, L("Separate mic audio track"), sepMicTip);
        sepMicCell.Child = _captureSeparateMicCombo;
        right.Children.Add(sepMicRow);

        var sndTip = L("Plays a short ding sound when a screenshot snip, snipped video, or Instant Replay finishes saving, and when Instant Replay is toggled on.");
        var sndRow = AddTip(MakeSettingRow(L("Snip / clip sound"), out var sndCell), sndTip);
        _captureSoundCombo = MakeCombo(new[] { L("Off"), L("On") }, st.CaptureSoundEnabled ? 1 : 0, i =>
        {
            st.CaptureSoundEnabled = i == 1;
            ViewModel.SaveSettingsPublic();
        }, L("Snip / clip sound"), sndTip);
        sndCell.Child = _captureSoundCombo;
        right.Children.Add(sndRow);

        AddGroupHeader(right, L("Indicators & Cursor"));

        var repIndTip = L("Shows a small green dot in the chosen screen corner while Instant Replay is armed (excluded from recordings and never steals game focus). Off by default because on-screen overlays can prevent Hardware Independent Flip (MPO) in some games.");
        var repIndRow = AddTip(MakeSettingRow(L("Instant Replay indicator"), out var repIndCell), repIndTip);
        _captureReplayIndCombo = MakeCombo(new[] { L("Off"), L("On") }, st.CaptureReplayIndicator ? 1 : 0, i =>
        {
            st.CaptureReplayIndicator = i == 1;
            ViewModel.SaveSettingsPublic();
            _window.UpdateCaptureIndicator();
        }, L("Instant Replay indicator"), repIndTip);
        repIndCell.Child = _captureReplayIndCombo;
        right.Children.Add(repIndRow);

        var recIndTip = L("Shows a small red dot in the chosen screen corner while recording (excluded from recordings and never steals game focus). Off by default because on-screen overlays can prevent Hardware Independent Flip (MPO) in some games.");
        var recIndRow = AddTip(MakeSettingRow(L("Recording indicator"), out var recIndCell), recIndTip);
        _captureRecordIndCombo = MakeCombo(new[] { L("Off"), L("On") }, st.CaptureRecordIndicator ? 1 : 0, i =>
        {
            st.CaptureRecordIndicator = i == 1;
            ViewModel.SaveSettingsPublic();
            _window.UpdateCaptureIndicator();
        }, L("Recording indicator"), recIndTip);
        recIndCell.Child = _captureRecordIndCombo;
        right.Children.Add(recIndRow);

        var cornerTip = L("Which corner of the screen shows the Instant Replay (green) and Recording (red) indicator dots.");
        var cornerRow = AddTip(MakeSettingRow(L("Indicator corner"), out var cornerCell), cornerTip);
        int cornerIdx = Math.Max(0, Array.IndexOf(CaptureCornerChoices, CaptureProtocol.NormalizeCorner(st.CaptureIndicatorCorner)));
        _captureIndCornerCombo = MakeCombo(
            new[] { L("Top left"), L("Top right"), L("Bottom left"), L("Bottom right") }, cornerIdx, i =>
            {
                st.CaptureIndicatorCorner = CaptureCornerChoices[i];
                ViewModel.SaveSettingsPublic();
                _window.UpdateCaptureIndicator();
            }, L("Indicator corner"), cornerTip);
        cornerCell.Child = _captureIndCornerCombo;
        right.Children.Add(cornerRow);

        var curTip = L("When On, the Windows mouse pointer is included in recorded video.");
        var curRow = AddTip(MakeSettingRow(L("Include mouse cursor"), out var curCell), curTip);
        _captureCursorCombo = MakeCombo(new[] { L("Off"), L("On") }, st.CaptureIncludeCursor ? 1 : 0, i =>
        {
            st.CaptureIncludeCursor = i == 1;
            ViewModel.SaveSettingsPublic();
            _window.ScheduleCaptureReplayRestart();
        }, L("Include mouse cursor"), curTip);
        curCell.Child = _captureCursorCombo;
        right.Children.Add(curRow);

        AddGroupHeader(right, L("Hotkeys"));

        static string FormatCaptureHotkey(string val) =>
            string.IsNullOrWhiteSpace(val) || string.Equals(val, ViewModels.SettingsViewModel.UnboundHotkey, StringComparison.OrdinalIgnoreCase)
                ? L("None")
                : HotkeyManager.FormatHotkeyDisplay(val);

        TextBox MakeCaptureHotkeyBox(string initial, string defaultVal, string name, string tip, Action<string> save)
        {
            var box = new TextBox
            {
                Text = FormatCaptureHotkey(initial),
                IsReadOnly = true,
                FontSize = 12,
                MinWidth = 140,
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, name);
            ToolTipService.SetToolTip(box, tip + " " + L("Press Esc to unbind (None), or Backspace to reset to default."));
            box.PreviewKeyDown += (s, e) =>
            {
                var key = e.Key;
                if (key == Windows.System.VirtualKey.Escape)
                {
                    e.Handled = true;
                    save(ViewModels.SettingsViewModel.UnboundHotkey);
                    box.Text = L("None");
                    _window.ApplyCaptureSettings();
                    UpdateCaptureStatus();
                    return;
                }
                if (key == Windows.System.VirtualKey.Back)
                {
                    e.Handled = true;
                    save(defaultVal);
                    box.Text = FormatCaptureHotkey(defaultVal);
                    _window.ApplyCaptureSettings();
                    UpdateCaptureStatus();
                    return;
                }
                if (IsModifierKey(key) || IsHotkeyBoxPassThroughKey(key)) return;
                e.Handled = true;
                bool shift = IsKeyDown(Windows.System.VirtualKey.Shift);
                bool ctrl = IsKeyDown(Windows.System.VirtualKey.Control);
                bool alt = IsKeyDown(Windows.System.VirtualKey.Menu);
                int vk = (int)key;
                // Allow Ctrl/Alt combos, Shift+F-keys, or standalone non-typing keys (F1–F24, PageUp/Down, Home/End, Insert/Delete, Pause, PrintScreen, ScrollLock, Numpad)
                bool standaloneAllowed = (vk >= 112 && vk <= 135) // F1–F24
                    || (vk >= 96 && vk <= 111)                    // Numpad 0–9 and Numpad operators
                    || vk is 19 or 33 or 34 or 35 or 36 or 44 or 45 or 46 or 145; // Pause, PgUp, PgDn, End, Home, PrtSc, Ins, Del, ScrLk
                if (!ctrl && !alt && !(shift && vk >= 112 && vk <= 135) && !(standaloneAllowed && !shift)) return;
                var val = HotkeyManager.BuildHotkeyString(vk, shift, ctrl, alt);
                save(val);
                box.Text = FormatCaptureHotkey(val);
                _window.ApplyCaptureSettings();
                UpdateCaptureStatus();
            };
            return box;
        }

        var ovKeyTip = L("Click here and press a key with Ctrl, Alt, or Shift+F-key. Opens the Recording & Instant Replay flyout directly over your game without opening the full RHI Overlay (default: Alt + Z).");
        var ovKeyRow = AddTip(MakeSettingRow(L("Recording menu hotkey"), out var ovKeyCell), ovKeyTip);
        _captureOverlayHotkeyBox = MakeCaptureHotkeyBox(st.CaptureOverlayHotkey, ViewModels.SettingsViewModel.DefaultCaptureOverlayHotkey, L("Recording menu hotkey"), ovKeyTip, v =>
        {
            st.CaptureOverlayHotkey = v;
            ViewModel.SaveSettingsPublic();
        });
        ovKeyCell.Child = _captureOverlayHotkeyBox;
        right.Children.Add(ovKeyRow);

        var recKeyTip = L("Click here and press a key with Ctrl, Alt, or Shift+F-key. Starts or stops manual gameplay recording.");
        var recKeyRow = AddTip(MakeSettingRow(L("Record hotkey"), out var recKeyCell), recKeyTip);
        _captureRecordHotkeyBox = MakeCaptureHotkeyBox(st.CaptureRecordHotkey, ViewModels.SettingsViewModel.DefaultCaptureRecordHotkey, L("Record hotkey"), recKeyTip, v =>
        {
            st.CaptureRecordHotkey = v;
            ViewModel.SaveSettingsPublic();
        });
        recKeyCell.Child = _captureRecordHotkeyBox;
        right.Children.Add(recKeyRow);

        var repKeyTip = L("Click here and press a key with Ctrl, Alt, or Shift+F-key. Saves the rolling Instant Replay buffer to an MP4 clip.");
        var repKeyRow = AddTip(MakeSettingRow(L("Save replay hotkey"), out var repKeyCell), repKeyTip);
        _captureReplayHotkeyBox = MakeCaptureHotkeyBox(st.CaptureReplaySaveHotkey, ViewModels.SettingsViewModel.DefaultCaptureReplaySaveHotkey, L("Save replay hotkey"), repKeyTip, v =>
        {
            st.CaptureReplaySaveHotkey = v;
            ViewModel.SaveSettingsPublic();
        });
        repKeyCell.Child = _captureReplayHotkeyBox;
        right.Children.Add(repKeyRow);

        var togRepKeyTip = L("Click here and press a key with Ctrl, Alt, or Shift+F-key. Arms or stops Instant Replay on the fly (chimes when toggled on if sound is enabled).");
        var togRepKeyRow = AddTip(MakeSettingRow(L("Toggle replay hotkey"), out var togRepKeyCell), togRepKeyTip);
        _captureToggleReplayHotkeyBox = MakeCaptureHotkeyBox(st.CaptureToggleReplayHotkey, ViewModels.SettingsViewModel.DefaultCaptureToggleReplayHotkey, L("Toggle replay hotkey"), togRepKeyTip, v =>
        {
            st.CaptureToggleReplayHotkey = v;
            ViewModel.SaveSettingsPublic();
        });
        togRepKeyCell.Child = _captureToggleReplayHotkeyBox;
        right.Children.Add(togRepKeyRow);

        var regKeyTip = L("Click here and press a key with Ctrl, Alt, or Shift+F-key. Drag a box on the desktop or a game window to record just that region; saves to your folder and copies to clipboard when stopped.");
        var regKeyRow = AddTip(MakeSettingRow(L("Record region hotkey"), out var regKeyCell), regKeyTip);
        _captureRegionRecordHotkeyBox = MakeCaptureHotkeyBox(st.CaptureRegionRecordHotkey, ViewModels.SettingsViewModel.DefaultCaptureRegionRecordHotkey, L("Record region hotkey"), regKeyTip, v =>
        {
            st.CaptureRegionRecordHotkey = v;
            ViewModel.SaveSettingsPublic();
        });
        regKeyCell.Child = _captureRegionRecordHotkeyBox;
        right.Children.Add(regKeyRow);

        var snipKeyTip = L("Click here and press a key with Ctrl, Alt, or Shift+F-key. Drag a box on the desktop or a game window to save an HDR PNG (or SDR PNG) and copy it straight to the clipboard.");
        var snipKeyRow = AddTip(MakeSettingRow(L("Snip image hotkey"), out var snipKeyCell), snipKeyTip);
        _captureSnipImageHotkeyBox = MakeCaptureHotkeyBox(st.CaptureSnipImageHotkey, ViewModels.SettingsViewModel.DefaultCaptureSnipImageHotkey, L("Snip image hotkey"), snipKeyTip, v =>
        {
            st.CaptureSnipImageHotkey = v;
            ViewModel.SaveSettingsPublic();
        });
        snipKeyCell.Child = _captureSnipImageHotkeyBox;
        right.Children.Add(snipKeyRow);

        var shotKeyTip = L("Click here and press a key with Ctrl, Alt, or Shift+F-key. Instantly captures a full-window or full-monitor HDR PNG (or SDR PNG), saves it to your Screenshots folder, and copies it to the clipboard (default: Alt + F1).");
        var shotKeyRow = AddTip(MakeSettingRow(L("Screenshot hotkey"), out var shotKeyCell), shotKeyTip);
        _captureScreenshotHotkeyBox = MakeCaptureHotkeyBox(st.CaptureScreenshotHotkey, ViewModels.SettingsViewModel.DefaultCaptureScreenshotHotkey, L("Screenshot hotkey"), shotKeyTip, v =>
        {
            st.CaptureScreenshotHotkey = v;
            ViewModel.SaveSettingsPublic();
        });
        shotKeyCell.Child = _captureScreenshotHotkeyBox;
        right.Children.Add(shotKeyRow);

        body.Children.Add(columns);

        // Output folder & quick actions
        var folderSection = new StackPanel { Spacing = 6 };
        var folderBar = new Controls.WrapPanel { HorizontalSpacing = 8, VerticalSpacing = 6 };
        _captureFolderText = new TextBlock
        {
            Text = EffectiveCaptureFolder(),
            Style = FindStyle("SettingsHelpStyle"),
            IsTextSelectionEnabled = true,
            TextWrapping = TextWrapping.Wrap,
        };

        var chooseFolderBtn = new Button { Content = L("Choose folder..."), FontSize = 12, Padding = new Thickness(10, 4, 10, 4) };
        ToolTipService.SetToolTip(chooseFolderBtn, L("Pick where RHI saves recorded clips, Instant Replays and HDR snips."));
        chooseFolderBtn.Click += (_, _) => ChooseCaptureFolderAsync().SafeFireAndForget("SettingsHandler.Capture.ChooseFolder");
        folderBar.Children.Add(chooseFolderBtn);

        _captureResetFolderBtn = new Button
        {
            Content = L("Use default"),
            FontSize = 12,
            Padding = new Thickness(10, 4, 10, 4),
            Visibility = string.IsNullOrWhiteSpace(st.CaptureOutputFolder) ? Visibility.Collapsed : Visibility.Visible,
        };
        ToolTipService.SetToolTip(_captureResetFolderBtn, L("Reset back to the default Videos\\RHI folder."));
        _captureResetFolderBtn.Click += (_, _) => ApplyCaptureFolderChangeAsync("").SafeFireAndForget("SettingsHandler.Capture.ResetFolder");
        folderBar.Children.Add(_captureResetFolderBtn);

        var openFolderBtn = new Button { Content = L("Open folder"), FontSize = 12, Padding = new Thickness(10, 4, 10, 4) };
        ToolTipService.SetToolTip(openFolderBtn, L("Opens the folder where RHI saves recorded clips and Instant Replays (organised in a subfolder per game)."));
        openFolderBtn.Click += (_, _) =>
        {
            var dir = EffectiveCaptureFolder();
            try
            {
                Directory.CreateDirectory(dir);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dir) { UseShellExecute = true });
            }
            catch (Exception ex) { CrashReporter.Log($"[SettingsHandler.Capture] Open folder failed — {ex.Message}"); }
        };
        folderBar.Children.Add(openFolderBtn);

        var snipNowBtn = new Button { Content = L("Snip image"), FontSize = 12, Padding = new Thickness(10, 4, 10, 4) };
        ToolTipService.SetToolTip(snipNowBtn, L("Drag a box on the desktop or a game window to save an HDR PNG and copy it to the clipboard."));
        snipNowBtn.Click += (_, _) => _window.SnipScreenshotAsync().SafeFireAndForget("SettingsHandler.Capture.SnipImage");
        folderBar.Children.Add(snipNowBtn);

        var recRegionBtn = new Button { Content = L("Record region"), FontSize = 12, Padding = new Thickness(10, 4, 10, 4) };
        ToolTipService.SetToolTip(recRegionBtn, L("Drag a box on the desktop or a game window to record just that region."));
        recRegionBtn.Click += (_, _) => _window.StartRegionRecordingAsync().SafeFireAndForget("SettingsHandler.Capture.RecordRegion");
        folderBar.Children.Add(recRegionBtn);

        folderSection.Children.Add(folderBar);
        folderSection.Children.Add(_captureFolderText);

        // Pictures folder bar (Pictures\RHI Pictures)
        var picBar = new Controls.WrapPanel { HorizontalSpacing = 8, VerticalSpacing = 6, Margin = new Thickness(0, 6, 0, 0) };
        _capturePicturesFolderText = new TextBlock
        {
            Text = EffectiveCapturePicturesFolder(),
            Style = FindStyle("SettingsHelpStyle"),
            IsTextSelectionEnabled = true,
            TextWrapping = TextWrapping.Wrap,
        };

        var choosePicBtn = new Button { Content = L("Choose pictures folder..."), FontSize = 12, Padding = new Thickness(10, 4, 10, 4) };
        ToolTipService.SetToolTip(choosePicBtn, L("Pick where RHI saves screenshots and image snips (default: Pictures\\RHI Pictures)."));
        choosePicBtn.Click += (_, _) => ChooseCapturePicturesFolderAsync().SafeFireAndForget("SettingsHandler.Capture.ChoosePicturesFolder");
        picBar.Children.Add(choosePicBtn);

        _captureResetPicturesFolderBtn = new Button
        {
            Content = L("Use default"),
            FontSize = 12,
            Padding = new Thickness(10, 4, 10, 4),
            Visibility = string.IsNullOrWhiteSpace(st.CapturePicturesFolder) ? Visibility.Collapsed : Visibility.Visible,
        };
        ToolTipService.SetToolTip(_captureResetPicturesFolderBtn, L("Reset back to the default Pictures\\RHI Pictures folder."));
        _captureResetPicturesFolderBtn.Click += (_, _) => ApplyCapturePicturesFolderChangeAsync("").SafeFireAndForget("SettingsHandler.Capture.ResetPicturesFolder");
        picBar.Children.Add(_captureResetPicturesFolderBtn);

        var openPicBtn = new Button { Content = L("Open pictures folder"), FontSize = 12, Padding = new Thickness(10, 4, 10, 4) };
        ToolTipService.SetToolTip(openPicBtn, L("Opens the folder where RHI saves screenshots and image snips."));
        openPicBtn.Click += (_, _) =>
        {
            var dir = EffectiveCapturePicturesFolder();
            try
            {
                Directory.CreateDirectory(dir);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dir) { UseShellExecute = true });
            }
            catch (Exception ex) { CrashReporter.Log($"[SettingsHandler.Capture] Open pictures folder failed — {ex.Message}"); }
        };
        picBar.Children.Add(openPicBtn);

        folderSection.Children.Add(picBar);
        folderSection.Children.Add(_capturePicturesFolderText);
        body.Children.Add(folderSection);

        _captureStatusText = new TextBlock { Style = FindStyle("SettingsHelpStyle"), TextWrapping = TextWrapping.Wrap };
        body.Children.Add(_captureStatusText);

        section.Children.Add(card);
        UpdateCaptureStatus();
        ProbeCaptureCapabilitiesAsync();
    }

    private void ProbeCaptureCapabilitiesAsync()
    {
        var cap = App.Services.GetRequiredService<ICaptureService>();
        if (!cap.IsHelperAvailable || cap.Capabilities != null) return;
        _ = Task.Run(async () =>
        {
            var caps = await cap.ProbeCapabilitiesAsync().ConfigureAwait(false);
            if (caps != null)
                _window.DispatcherQueue?.TryEnqueue(UpdateCaptureStatus);
        });
    }

    private string EffectiveCaptureFolder() =>
        string.IsNullOrWhiteSpace(ViewModel.Settings.CaptureOutputFolder)
            ? CaptureProtocol.DefaultOutputFolder()
            : ViewModel.Settings.CaptureOutputFolder;

    private string EffectiveCapturePicturesFolder() =>
        string.IsNullOrWhiteSpace(ViewModel.Settings.CapturePicturesFolder)
            ? CaptureProtocol.DefaultPicturesFolder()
            : ViewModel.Settings.CapturePicturesFolder;

    private async Task SyncReShadeScreenshotProviderAsync(string provider)
    {
        var (written, skipped) = await ViewModel.SyncReShadeScreenshotHotkeyToAllAsync();
        bool isRhi = string.Equals(provider, CaptureProtocol.ProviderRhi, StringComparison.OrdinalIgnoreCase);
        var msg = isRhi
            ? (written > 0
                ? L("Main screenshot tool set to RHI. ReShade screenshot key unbound in {0} game(s).", written)
                : L("Main screenshot tool set to RHI. Bind your preferred key to Screenshot hotkey below."))
            : (written > 0
                ? L("Main screenshot tool set to ReShade. Restored ReShade screenshot key in {0} game(s).", written)
                : L("Main screenshot tool set to ReShade."));
        if (skipped > 0) msg += " " + L("({0} skipped — running or locked)", skipped);
        _window.ShowStatusBarMessage(msg, TimeSpan.FromSeconds(8));

        if (!isRhi) return;
        await OfferMoveReShadeScreenshotsAsync();
    }

    private async Task ConfirmFullColorRangeAsync()
    {
        var st = ViewModel.Settings;
        if (_window.Content?.XamlRoot is not { } xamlRoot)
        {
            st.CaptureColorRange = CaptureProtocol.RangeFull;
            ViewModel.SaveSettingsPublic();
            _window.ScheduleCaptureReplayRestart();
            return;
        }

        var dlg = new ContentDialog
        {
            Title = L("Full colour range warning"),
            Content = new TextBlock
            {
                Text = L("Limited (standard) is the official standard for both SDR and 10-bit HDR10 and gives accurate black levels everywhere (Discord, YouTube, browsers, phones, and standard video players).\n\nHardware encoders can still tag Full-range streams as Limited, which crushes dark greys to pure black in most players. Only use Full if you specifically need it for DaVinci Resolve, Premiere, mpv, or madVR."),
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 440,
            },
            PrimaryButtonText = L("Use Limited (recommended)"),
            SecondaryButtonText = L("Keep Full"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = xamlRoot,
            RequestedTheme = ElementTheme.Dark,
        };

        var result = await DialogService.ShowSafeAsync(dlg);
        if (result == ContentDialogResult.Secondary)
        {
            st.CaptureFullRangeWarned = true;
            st.CaptureColorRange = CaptureProtocol.RangeFull;
            ViewModel.SaveSettingsPublic();
            _window.ScheduleCaptureReplayRestart();
        }
        else
        {
            st.CaptureColorRange = CaptureProtocol.RangeLimited;
            if (_captureRangeCombo != null)
                _captureRangeCombo.SelectedIndex = 0;
            ViewModel.SaveSettingsPublic();
        }
    }

    private async Task OfferMoveReShadeScreenshotsAsync()
    {
        var rsRoot = ViewModel.Settings.ScreenshotPath;
        if (string.IsNullOrWhiteSpace(rsRoot) || !Directory.Exists(rsRoot)) return;

        var oldDir = Path.GetFullPath(rsRoot).TrimEnd('\\', '/');
        var newDir = Path.GetFullPath(EffectiveCapturePicturesFolder()).TrimEnd('\\', '/');
        if (string.Equals(oldDir, newDir, StringComparison.OrdinalIgnoreCase)
            || newDir.StartsWith(oldDir + "\\", StringComparison.OrdinalIgnoreCase))
            return;

        var existingFiles = await Task.Run(() =>
        {
            try
            {
                return Directory.EnumerateFiles(oldDir, "*.*", SearchOption.AllDirectories)
                    .Where(f => ScreenshotLibraryService.Extensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
                    .ToArray();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                CrashReporter.Log($"[SettingsHandler.Capture] Scan ReShade screenshots failed — {ex.Message}");
                return Array.Empty<string>();
            }
        });
        if (existingFiles.Length == 0 || _window.Content?.XamlRoot is not { } xamlRoot) return;

        var dlg = new ContentDialog
        {
            Title = L("Move existing ReShade screenshots?"),
            Content = new TextBlock
            {
                Text = L("Found {0} screenshot(s) in your ReShade folder:\n{1}\n\nMove them into RHI Pictures?\n{2}", existingFiles.Length, oldDir, newDir),
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 440,
            },
            PrimaryButtonText = L("Move files"),
            SecondaryButtonText = L("Keep in ReShade folder"),
            DefaultButton = ContentDialogButton.Secondary,
            XamlRoot = xamlRoot,
            RequestedTheme = ElementTheme.Dark,
        };
        if (await DialogService.ShowSafeAsync(dlg) != ContentDialogResult.Primary) return;

        var (moved, failed) = await Task.Run(() => MoveCaptureFiles(oldDir, newDir, existingFiles));
        CrashReporter.Log($"[SettingsHandler.Capture] Moved {moved} ReShade screenshot(s) from '{oldDir}' to '{newDir}' (failed={failed})");
        var moveMsg = failed > 0
            ? L("Moved {0} file(s) ({1} skipped — may be in use or already exist).", moved, failed)
            : L("Moved {0} file(s) to {1}", moved, newDir);
        _window.ShowStatusBarMessage(moveMsg, TimeSpan.FromSeconds(8));
    }

    private async Task ChooseCapturePicturesFolderAsync()
    {
        var current = EffectiveCapturePicturesFolder();
        var picked = await _window.PickFolderAsync(Directory.Exists(current) ? current : null);
        if (string.IsNullOrWhiteSpace(picked)) return;
        await ApplyCapturePicturesFolderChangeAsync(picked);
    }

    private async Task ApplyCapturePicturesFolderChangeAsync(string newSettingValue)
    {
        var oldDir = Path.GetFullPath(EffectiveCapturePicturesFolder()).TrimEnd('\\', '/');
        var newDir = Path.GetFullPath(string.IsNullOrWhiteSpace(newSettingValue)
            ? CaptureProtocol.DefaultPicturesFolder()
            : newSettingValue).TrimEnd('\\', '/');

        if (string.Equals(oldDir, newDir, StringComparison.OrdinalIgnoreCase))
        {
            ViewModel.Settings.CapturePicturesFolder = newSettingValue;
            ViewModel.SaveSettingsPublic();
            RefreshCaptureCard();
            return;
        }

        bool nested = newDir.StartsWith(oldDir + "\\", StringComparison.OrdinalIgnoreCase);
        var existingFiles = nested ? Array.Empty<string>() : await Task.Run(() =>
        {
            try
            {
                if (!Directory.Exists(oldDir)) return Array.Empty<string>();
                return Directory.EnumerateFiles(oldDir, "*.*", SearchOption.AllDirectories)
                    .Where(f => f.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                             || f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
                             || f.EndsWith(".jxr", StringComparison.OrdinalIgnoreCase))
                    .ToArray();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                CrashReporter.Log($"[SettingsHandler.Capture] Scan old pictures folder failed — {ex.Message}");
                return Array.Empty<string>();
            }
        });

        bool moveFiles = false;
        if (existingFiles.Length > 0 && _window.Content?.XamlRoot is { } xamlRoot)
        {
            var dlg = new ContentDialog
            {
                Title = L("Move existing screenshots?"),
                Content = new TextBlock
                {
                    Text = L("Found {0} file(s) in:\n{1}\n\nMove them to the new folder?\n{2}", existingFiles.Length, oldDir, newDir),
                    TextWrapping = TextWrapping.Wrap,
                    MaxWidth = 440,
                },
                PrimaryButtonText = L("Move files"),
                SecondaryButtonText = L("Keep in old folder"),
                CloseButtonText = L("Cancel"),
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = xamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };
            var res = await DialogService.ShowSafeAsync(dlg);
            if (res == ContentDialogResult.None) return;
            moveFiles = res == ContentDialogResult.Primary;
        }

        if (moveFiles)
        {
            var (moved, failed) = await Task.Run(() => MoveCaptureFiles(oldDir, newDir, existingFiles));
            CrashReporter.Log($"[SettingsHandler.Capture] Moved {moved} picture(s) from '{oldDir}' to '{newDir}' (failed={failed})");
            var msg = failed > 0
                ? L("Moved {0} file(s) ({1} skipped — may be in use or already exist).", moved, failed)
                : L("Moved {0} file(s) to {1}", moved, newDir);
            _window.ShowStatusBarMessage(msg, TimeSpan.FromSeconds(8));
        }

        ViewModel.Settings.CapturePicturesFolder = newSettingValue;
        ViewModel.SaveSettingsPublic();
        RefreshCaptureCard();
    }

    private async Task ChooseCaptureFolderAsync()
    {
        var current = EffectiveCaptureFolder();
        var picked = await _window.PickFolderAsync(Directory.Exists(current) ? current : null);
        if (string.IsNullOrWhiteSpace(picked)) return;
        await ApplyCaptureFolderChangeAsync(picked);
    }

    private async Task ApplyCaptureFolderChangeAsync(string newSettingValue)
    {
        var oldDir = Path.GetFullPath(EffectiveCaptureFolder()).TrimEnd('\\', '/');
        var newDir = Path.GetFullPath(string.IsNullOrWhiteSpace(newSettingValue)
            ? CaptureProtocol.DefaultOutputFolder()
            : newSettingValue).TrimEnd('\\', '/');

        if (string.Equals(oldDir, newDir, StringComparison.OrdinalIgnoreCase))
        {
            ViewModel.Settings.CaptureOutputFolder = newSettingValue;
            ViewModel.SaveSettingsPublic();
            RefreshCaptureCard();
            return;
        }

        // Prevent moving a folder into itself
        bool nested = newDir.StartsWith(oldDir + "\\", StringComparison.OrdinalIgnoreCase);

        var existingFiles = nested ? Array.Empty<string>() : await Task.Run(() =>
        {
            try
            {
                if (!Directory.Exists(oldDir)) return Array.Empty<string>();
                return Directory.EnumerateFiles(oldDir, "*.*", SearchOption.AllDirectories)
                    .Where(f => f.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)
                             || f.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                    .ToArray();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                CrashReporter.Log($"[SettingsHandler.Capture] Scan old folder failed — {ex.Message}");
                return Array.Empty<string>();
            }
        });

        bool moveFiles = false;
        if (existingFiles.Length > 0 && _window.Content?.XamlRoot is { } xamlRoot)
        {
            var dlg = new ContentDialog
            {
                Title = L("Move existing recordings?"),
                Content = new TextBlock
                {
                    Text = L("Found {0} file(s) in:\n{1}\n\nMove them to the new folder?\n{2}", existingFiles.Length, oldDir, newDir),
                    TextWrapping = TextWrapping.Wrap,
                    MaxWidth = 440,
                },
                PrimaryButtonText = L("Move files"),
                SecondaryButtonText = L("Keep in old folder"),
                CloseButtonText = L("Cancel"),
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = xamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };
            var res = await DialogService.ShowSafeAsync(dlg);
            if (res == ContentDialogResult.None) return;
            moveFiles = res == ContentDialogResult.Primary;
        }

        if (moveFiles)
        {
            var (moved, failed) = await Task.Run(() => MoveCaptureFiles(oldDir, newDir, existingFiles));
            CrashReporter.Log($"[SettingsHandler.Capture] Moved {moved} file(s) from '{oldDir}' to '{newDir}' (failed={failed})");
            var msg = failed > 0
                ? L("Moved {0} file(s) ({1} skipped — may be in use or already exist).", moved, failed)
                : L("Moved {0} file(s) to {1}", moved, newDir);
            _window.ShowStatusBarMessage(msg, TimeSpan.FromSeconds(8));
        }

        ViewModel.Settings.CaptureOutputFolder = newSettingValue;
        ViewModel.SaveSettingsPublic();
        RefreshCaptureCard();
    }

    private static (int Moved, int Failed) MoveCaptureFiles(string oldDir, string newDir, string[] files)
    {
        int moved = 0, failed = 0;
        Directory.CreateDirectory(newDir);
        foreach (var src in files)
        {
            try
            {
                var rel = Path.GetRelativePath(oldDir, src);
                var dst = FileHelper.SafeCombine(newDir, rel);
                if (dst == null || File.Exists(dst)) { failed++; continue; }
                var dstParent = Path.GetDirectoryName(dst);
                if (!string.IsNullOrEmpty(dstParent)) Directory.CreateDirectory(dstParent);
                try
                {
                    File.Move(src, dst);
                }
                catch (IOException)
                {
                    // Cross-volume move fallback
                    File.Copy(src, dst, overwrite: false);
                    File.Delete(src);
                }
                moved++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                CrashReporter.Log($"[SettingsHandler.Capture.Move] '{src}' failed — {ex.Message}");
                failed++;
            }
        }
        // Clean up now-empty subfolders under oldDir (never delete oldDir itself if anything remains)
        try
        {
            foreach (var sub in Directory.EnumerateDirectories(oldDir, "*", SearchOption.AllDirectories)
                .OrderByDescending(d => d.Length))
            {
                if (!Directory.EnumerateFileSystemEntries(sub).Any())
                    Directory.Delete(sub);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return (moved, failed);
    }

    private void RefreshCaptureCard()
    {
        if (_captureEnabledCombo == null) return;
        var st = ViewModel.Settings;
        _captureEnabledCombo.SelectedIndex = st.CaptureEnabled ? 1 : 0;
        if (_captureReplayCombo != null) _captureReplayCombo.SelectedIndex = st.CaptureReplayEnabled ? 1 : 0;
        if (_captureReplayOnlyInGameCombo != null) _captureReplayOnlyInGameCombo.SelectedIndex = st.CaptureReplayOnlyInGame ? 1 : 0;
        if (_captureFolderText != null) _captureFolderText.Text = EffectiveCaptureFolder();
        if (_captureResetFolderBtn != null) _captureResetFolderBtn.Visibility = string.IsNullOrWhiteSpace(st.CaptureOutputFolder) ? Visibility.Collapsed : Visibility.Visible;
        if (_capturePicturesFolderText != null) _capturePicturesFolderText.Text = EffectiveCapturePicturesFolder();
        if (_captureResetPicturesFolderBtn != null) _captureResetPicturesFolderBtn.Visibility = string.IsNullOrWhiteSpace(st.CapturePicturesFolder) ? Visibility.Collapsed : Visibility.Visible;
        if (_captureScreenshotProviderCombo != null) _captureScreenshotProviderCombo.SelectedIndex = string.Equals(st.ScreenshotProvider, CaptureProtocol.ProviderRhi, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        if (_capturePerGamePicturesCombo != null) _capturePerGamePicturesCombo.SelectedIndex = st.CapturePerGamePicturesFolders ? 1 : 0;
        static string FmtKey(string val) =>
            string.IsNullOrWhiteSpace(val) || string.Equals(val, ViewModels.SettingsViewModel.UnboundHotkey, StringComparison.OrdinalIgnoreCase)
                ? L("None")
                : HotkeyManager.FormatHotkeyDisplay(val);
        if (_captureRecordHotkeyBox != null) _captureRecordHotkeyBox.Text = FmtKey(st.CaptureRecordHotkey);
        if (_captureReplayHotkeyBox != null) _captureReplayHotkeyBox.Text = FmtKey(st.CaptureReplaySaveHotkey);
        if (_captureToggleReplayHotkeyBox != null) _captureToggleReplayHotkeyBox.Text = FmtKey(st.CaptureToggleReplayHotkey);
        if (_captureOverlayHotkeyBox != null) _captureOverlayHotkeyBox.Text = FmtKey(st.CaptureOverlayHotkey);
        if (_captureRegionRecordHotkeyBox != null) _captureRegionRecordHotkeyBox.Text = FmtKey(st.CaptureRegionRecordHotkey);
        if (_captureSnipImageHotkeyBox != null) _captureSnipImageHotkeyBox.Text = FmtKey(st.CaptureSnipImageHotkey);
        if (_captureScreenshotHotkeyBox != null) _captureScreenshotHotkeyBox.Text = FmtKey(st.CaptureScreenshotHotkey);
        if (_captureMethodCombo != null) _captureMethodCombo.SelectedIndex = CaptureProtocol.MethodIndex(st.CaptureMethod);
        if (_captureTargetCombo != null) _captureTargetCombo.SelectedIndex = string.Equals(st.CaptureTarget, CaptureProtocol.TargetDesktop, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        if (_captureReplayIndCombo != null) _captureReplayIndCombo.SelectedIndex = st.CaptureReplayIndicator ? 1 : 0;
        if (_captureRecordIndCombo != null) _captureRecordIndCombo.SelectedIndex = st.CaptureRecordIndicator ? 1 : 0;
        if (_captureIndCornerCombo != null) _captureIndCornerCombo.SelectedIndex = Math.Max(0, Array.IndexOf(CaptureCornerChoices, CaptureProtocol.NormalizeCorner(st.CaptureIndicatorCorner)));
        if (_captureSoundCombo != null) _captureSoundCombo.SelectedIndex = st.CaptureSoundEnabled ? 1 : 0;
        if (_captureRangeCombo != null) _captureRangeCombo.SelectedIndex = string.Equals(st.CaptureColorRange, CaptureProtocol.RangeFull, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        if (_captureAudioQualityCombo != null) _captureAudioQualityCombo.SelectedIndex = Math.Max(0, Array.IndexOf(CaptureAudioQualityChoices, CaptureProtocol.NormalizeAudioQuality(st.CaptureAudioQuality)));
        if (_captureAudioChannelsCombo != null) _captureAudioChannelsCombo.SelectedIndex = string.Equals(st.CaptureAudioChannels, CaptureProtocol.AudioChannelsSurround, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        if (_captureSaveSnipCombo != null) _captureSaveSnipCombo.SelectedIndex = st.CaptureSaveSnipToDisk ? 1 : 0;
        if (_captureMaxSizeCombo != null)
        {
            int pIdx = Array.IndexOf(CaptureMaxSizeChoices, st.CaptureMaxFileSizeMb);
            bool isCustom = pIdx < 0 && st.CaptureMaxFileSizeMb > 0;
            _captureMaxSizeCombo.SelectedIndex = isCustom ? CaptureMaxSizeChoices.Length : Math.Max(0, pIdx);
            if (_captureCustomMaxSizeRow != null)
                _captureCustomMaxSizeRow.Visibility = isCustom ? Visibility.Visible : Visibility.Collapsed;
            if (_captureCustomMaxSizeBox != null && st.CaptureMaxFileSizeMb > 0)
                _captureCustomMaxSizeBox.Text = st.CaptureMaxFileSizeMb.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        UpdateCaptureStatus();
    }

    private void UpdateCaptureStatus()
    {
        if (_captureStatusText == null) return;
        var st = ViewModel.Settings;
        var cap = App.Services.GetRequiredService<ICaptureService>();
        int ramMb = CaptureProtocol.EstimateReplayRamMb(st.CaptureReplaySeconds, st.CaptureBitrateMbps, st.CaptureMaxFileSizeMb);
        if (!cap.IsHelperAvailable)
        {
            _captureStatusText.Text = L("RHI.Capture.exe isn't bundled yet. Estimated Instant Replay buffer: ~{0} MB RAM.", ramMb);
            _captureStatusText.Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush);
            return;
        }
        if (cap.Capabilities is { Codecs.Count: 0 } noEnc)
        {
            _captureStatusText.Text = L("No hardware video encoder found on {0} — video recording requires NVENC, AMD AMF, or Intel QSV (image snips still work).",
                string.IsNullOrWhiteSpace(noEnc.GpuName) ? L("this GPU") : noEnc.GpuName);
            _captureStatusText.Foreground = UIFactory.Brush(ResourceKeys.AccentAmberBrush);
            return;
        }
        var capInfo = cap.Capabilities is { } c
            ? $" · {c.GpuName} ({string.Join("/", c.Codecs.Select(x => x.ToUpperInvariant()))}{(c.Hdr10Supported ? ", HDR10" : "")})"
            : "";
        if (!st.CaptureEnabled)
        {
            _captureStatusText.Text = L("Off. Estimated Instant Replay buffer when enabled: ~{0} MB RAM.", ramMb) + capInfo;
            _captureStatusText.Foreground = UIFactory.Brush(ResourceKeys.TextTertiaryBrush);
            return;
        }
        static string FmtStatusKey(string val) =>
            string.IsNullOrWhiteSpace(val) || string.Equals(val, ViewModels.SettingsViewModel.UnboundHotkey, StringComparison.OrdinalIgnoreCase)
                ? L("None")
                : HotkeyManager.FormatHotkeyDisplay(val);
        string capTrimNote = "";
        if (st.CaptureMaxFileSizeMb > 0)
        {
            int maxSecAtBitrate = (int)Math.Floor(st.CaptureMaxFileSizeMb * 8.0 / Math.Max(1, st.CaptureBitrateMbps));
            if (maxSecAtBitrate < st.CaptureReplaySeconds)
                capTrimNote = " · " + L("Note: {0} MB cap trims {1}s replay to ~{2}s at {3} Mbps",
                    st.CaptureMaxFileSizeMb, st.CaptureReplaySeconds, Math.Max(1, maxSecAtBitrate), st.CaptureBitrateMbps);
        }
        _captureStatusText.Text = L("Ready. Menu: {0} · Record: {1} · Save replay: {2} · Estimated replay buffer: ~{3} MB RAM.",
            FmtStatusKey(st.CaptureOverlayHotkey),
            FmtStatusKey(st.CaptureRecordHotkey),
            FmtStatusKey(st.CaptureReplaySaveHotkey),
            ramMb) + capInfo + capTrimNote;
        _captureStatusText.Foreground = UIFactory.Brush(ResourceKeys.AccentGreenBrush);
    }
}
