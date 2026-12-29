// DisplayModeItems.cs -- the things a Display mode can swap per game (peak brightness, frame rate caps, keys,
// DLSS settings, HDR / resolution on launch, ...). Each item knows whether it can be used for a game, how to read
// the game's current value and how to write a new one. Values are strings (see each item's comment).
// Read / Write touch game files or the NVIDIA profile, so they run on a background thread (DisplayModeService).
// "Launch" items aren't stored anywhere else: their value for the active mode is used when RHI launches the game.

using System.Globalization;
using RenoDXCommander.Models;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

/// <summary>Item keys (saved in settings.json; never rename).</summary>
public static class DisplayModeItemKeys
{
    public const string RdxPeakNits = "RdxPeakNits";
    public const string NexusPeakNits = "NexusPeakNits";
    public const string RdxGameNits = "RdxGameNits";
    public const string RdxUiNits = "RdxUiNits";
    public const string RtxHdrPeak = "RtxHdrPeak";
    public const string UlTargetFps = "UlTargetFps";
    public const string DcFpsLimit = "DcFpsLimit";
    public const string DriverFpsCap = "DriverFpsCap";
    public const string MfgMode = "MfgMode";
    public const string DlssSrPreset = "DlssSrPreset";
    public const string DlssSrScale = "DlssSrScale";
    public const string DlssRrPreset = "DlssRrPreset";
    public const string DlssRrScale = "DlssRrScale";
    public const string RsPreset = "RsPreset";
    public const string RsOverlayKey = "RsOverlayKey";
    public const string RsScreenshotKey = "RsScreenshotKey";
    public const string RsGamepadNav = "RsGamepadNav";
    public const string UlOsdKey = "UlOsdKey";
    public const string Hdr = "Hdr";
    public const string HdrDisplay = "HdrDisplay";
    public const string Resolution = "Resolution";
    public const string LaunchArgs = "LaunchArgs";
    public const string DisplayLayout = "DisplayLayout";

    /// <summary>Items kept in reshade.ini (protected from ReShade installs / updates and the Settings "write to all" buttons).</summary>
    public static readonly IReadOnlyList<string> ReShadeIniItems = new[] { RdxPeakNits, NexusPeakNits, RdxGameNits, RdxUiNits, RsPreset, RsOverlayKey, RsScreenshotKey, RsGamepadNav };
    /// <summary>Items kept in relimiter.ini.</summary>
    public static readonly IReadOnlyList<string> ReLimiterItems = new[] { UlTargetFps, UlOsdKey };
}

/// <summary>How an item's value is edited.</summary>
public enum DisplayModeValueKind { Number, Decimal, Choice, Text, ReShadeKey, ReLimiterKey }

/// <summary>What a mode item needs to know about one game. Built on the UI thread, used on a background thread.</summary>
public sealed class DisplayModeContext
{
    public string GameName { get; init; } = "";
    public string Store { get; init; } = "";
    public string InstallPath { get; init; } = "";
    public bool HasRenoDx { get; init; }
    public bool IsRtxHdrEnabled { get; init; }
    public DlssPresetService? Nvidia { get; init; }
    internal Func<DisplayModeContext, bool>? OwnsNexusBridge { get; init; }

    public string ReShadeIni => Path.Combine(InstallPath, "reshade.ini");

    private string? _addonDir;
    /// <summary>Where ReLimiter / Display Commander keep their ini (AddonPath in reshade.ini).</summary>
    public string AddonDir => _addonDir ??= string.IsNullOrEmpty(InstallPath) ? "" : ModInstallService.GetAddonDeployPath(InstallPath);
    public string ReLimiterIni => Path.Combine(AddonDir, "relimiter.ini");
    public string DcIni => Path.Combine(AddonDir, "DisplayCommander.ini");

    public string Key => GameKey.From(GameName, Store).ToKey();
    public bool NvidiaReady => Nvidia?.IsSupported == true;
    // An uninitialised driver does not prove a previously used profile has gone away.
    internal bool NvidiaAbsent { get; init; } = GpuInfoService.Cached is { Count: 0 } && !GpuInfoService.QueryFailed;
}

/// <summary>One swappable thing.</summary>
public sealed class DisplayModeItem
{
    public required string Key { get; init; }
    public required string Label { get; init; }
    public required string Group { get; init; }
    public required string Help { get; init; }
    public DisplayModeValueKind Kind { get; init; }
    public string? Unit { get; init; }
    /// <summary>True: used when RHI launches the game (HDR, resolution, ...), nothing is written when switching.</summary>
    public bool AtLaunch { get; init; }
    /// <summary>(label, value) pairs for Choice items.</summary>
    public Func<IReadOnlyList<(string Label, string Value)>>? Choices { get; init; }
    /// <summary>Choice items only: an FPS value that isn't in the list is accepted too (MinCustomFps-MaxCustomFps).</summary>
    public bool CustomFps { get; init; }
    /// <summary>Null when the item can be used for the game, else a short reason ("ReLimiter isn't installed").</summary>
    public Func<DisplayModeContext, string?> Unavailable { get; init; } = _ => null;
    /// <summary>The game's current value, or null when it has none / it can't be read.</summary>
    public Func<DisplayModeContext, string?> Read { get; init; } = _ => null;
    /// <summary>Writes a value; returns null on success, else an error message.</summary>
    public Func<DisplayModeContext, string, string?> Write { get; init; } = (_, _) => null;
    /// <summary>Lowest / highest accepted value for Number / Decimal items.</summary>
    public double Min { get; init; }
    public double Max { get; init; } = double.MaxValue;
    /// <summary>0 is accepted and means off / no limit.</summary>
    public bool AllowZero { get; init; }

    /// <summary>A value as shown to the user ("700 nits", "F12", "On", ...).</summary>
    public string Format(string? value)
    {
        if (value == null) return L("Not set");
        switch (Kind)
        {
            case DisplayModeValueKind.Choice:
                var c = Choices?.Invoke().FirstOrDefault(x => x.Value.Equals(value, StringComparison.OrdinalIgnoreCase));
                if (c is { Label: not null } hit) return hit.Label;
                return CustomFps && uint.TryParse(value, out var fps) ? L("{0} FPS", fps) : value;
            case DisplayModeValueKind.ReShadeKey:
                return HotkeyManager.FormatHotkeyDisplay(value);
            case DisplayModeValueKind.Text:
                return value.Length == 0 ? L("None") : value;
            case DisplayModeValueKind.Number:
            case DisplayModeValueKind.Decimal:
                if (Key is DisplayModeItemKeys.UlTargetFps && IsZero(value)) return L("Auto VRR"); // ReLimiter 4.0.4+: no Off
                if (Key is DisplayModeItemKeys.DcFpsLimit && IsZero(value)) return L("Off");
                if (Key is DisplayModeItemKeys.NexusPeakNits && IsZero(value)) return L("Auto");
                return Unit == null ? value : $"{value} {L(Unit)}";
            default:
                return value;
        }
    }

    /// <summary>Checks and normalises a typed value; returns null when it isn't valid.</summary>
    public string? Normalize(string? text)
    {
        var t = (text ?? "").Trim();
        switch (Kind)
        {
            case DisplayModeValueKind.Number:
                if (!int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i)) return null;
                if (i == 0) return AllowZero ? "0" : null;
                if (i < Min || i > Max) return null;
                return i.ToString(CultureInfo.InvariantCulture);
            case DisplayModeValueKind.Decimal:
                if (!double.TryParse(t.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return null;
                if (d == 0) return AllowZero ? "0" : null;
                if (d < Min || d > Max) return null;
                return Math.Round(d, 3).ToString("0.###", CultureInfo.InvariantCulture);
            default:
                return t;
        }
    }

    private static bool IsZero(string v) => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && d == 0;
}

/// <summary>All items, in the order they're listed.</summary>
public static class DisplayModeItems
{
    public static readonly string GroupHdr = N("HDR and brightness");
    public static readonly string GroupFrameRate = N("Frame rate");
    public static readonly string GroupImage = N("Image");
    public static readonly string GroupControls = N("Controls");
    public static readonly string GroupLaunch = N("When RHI launches the game");

    public static IReadOnlyList<string> Groups { get; } = new[] { GroupHdr, GroupFrameRate, GroupImage, GroupControls, GroupLaunch };

    private static IReadOnlyList<DisplayModeItem>? _all;
    public static IReadOnlyList<DisplayModeItem> All => _all ??= Build();

    public static DisplayModeItem? Get(string key) => All.FirstOrDefault(i => i.Key.Equals(key, StringComparison.OrdinalIgnoreCase));

    // ── Reasons ───────────────────────────────────────────────────────────────

    private static readonly string NoReShadeIni = N("ReShade isn't installed (no reshade.ini)");
    private static readonly string NoRenoDx = N("No RenoDX mod installed");
    private static readonly string NoReLimiter = N("ReLimiter isn't installed (no relimiter.ini)");
    private static readonly string NoDc = N("Display Commander isn't installed (no DisplayCommander.ini)");
    private static readonly string NoNvidia = N("Needs an NVIDIA GPU and driver");

    private static string? NeedReShade(DisplayModeContext c) => File.Exists(c.ReShadeIni) ? null : NoReShadeIni;
    // Keep() can restore an item without calling Unavailable first. Resolve the
    // owning card again on each write, including those from a stored mode.
    private static bool NexusTargetMatches(DisplayModeContext c) =>
        !NrNexusBridgeInstall.HasLayout(c.InstallPath) || c.OwnsNexusBridge?.Invoke(c) == true;
    private static string? NeedRenoDx(DisplayModeContext c) => !c.HasRenoDx ? NoRenoDx : NeedReShade(c);
    private static string? NeedReLimiter(DisplayModeContext c) => File.Exists(c.ReLimiterIni) ? null : NoReLimiter;
    private static string? NeedDc(DisplayModeContext c) => File.Exists(c.DcIni) ? null : NoDc;
    private static string? NeedNvidia(DisplayModeContext c) => c.NvidiaReady ? null : NoNvidia;

    internal static bool DriverUnavailable(DisplayModeContext ctx, string key) =>
        !ctx.NvidiaReady && !ctx.NvidiaAbsent && key switch
        {
            DisplayModeItemKeys.DriverFpsCap or DisplayModeItemKeys.MfgMode or DisplayModeItemKeys.DlssSrPreset
                or DisplayModeItemKeys.DlssSrScale or DisplayModeItemKeys.DlssRrPreset or DisplayModeItemKeys.DlssRrScale => true,
            DisplayModeItemKeys.RtxHdrPeak => ctx.IsRtxHdrEnabled,
            _ => false,
        };

    private static IReadOnlyList<DisplayModeItem> Build() => new List<DisplayModeItem>
    {
        // ── HDR and brightness ────────────────────────────────────────────────
        RdxNits(DisplayModeItemKeys.RdxPeakNits, "toneMapPeakNits", N("Peak brightness (RenoDX)"),
            N("RenoDX's peak brightness. Set it to your display's peak: TVs and monitors are often very different. Saved as toneMapPeakNits in every [renodx-preset] section of reshade.ini.")),
        new()
        {
            Key = DisplayModeItemKeys.NexusPeakNits, Label = N("Peak brightness (NR Nexus)"), Group = GroupHdr,
            Kind = DisplayModeValueKind.Number, Unit = "nits", Min = 400, Max = 4000, AllowZero = true,
            Help = N("NR Nexus HDR peak brightness. 0 uses the game's display; a manual peak set in NR Nexus takes precedence."),
            Unavailable = c => !NrNexusService.IsInstalledIn(c.InstallPath) ? N("NR Nexus isn't installed")
                : !NexusTargetMatches(c) ? N("Check the installed NR Nexus Bridge files.")
                : NrNexusService.HasPeakNitsConfig(c.InstallPath) ? null : NoReShadeIni,
            Read = c => NexusTargetMatches(c) ? NrNexusService.ReadRhiPeakNits(c.InstallPath) : null,
            Write = (c, v) => NexusTargetMatches(c) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var nits)
                && NrNexusService.WriteRhiPeakNits(c.InstallPath, nits) ? null : N("Couldn't write NR Nexus peak brightness"),
        },
        RdxNits(DisplayModeItemKeys.RdxGameNits, "toneMapGameNits", N("Game brightness (RenoDX)"),
            N("RenoDX's game (paper white) brightness. A darker room usually wants a lower value. Saved as toneMapGameNits in every [renodx-preset] section of reshade.ini.")),
        RdxNits(DisplayModeItemKeys.RdxUiNits, "toneMapUINits", N("UI brightness (RenoDX)"),
            N("RenoDX's brightness for menus and the HUD. Saved as toneMapUINits in every [renodx-preset] section of reshade.ini.")),
        new()
        {
            Key = DisplayModeItemKeys.RtxHdrPeak, Label = N("RTX HDR peak brightness"), Group = GroupHdr, Kind = DisplayModeValueKind.Number,
            Unit = N("nits"), Min = 100, Max = 10000,
            Help = N("Peak brightness for NVIDIA RTX HDR (NVIDIA driver profile). Only for games with RTX HDR turned on in the RenoDX ⚙."),
            Unavailable = c => !c.IsRtxHdrEnabled ? N("RTX HDR isn't on for this game") : NeedNvidia(c),
            Read = c =>
            {
                uint v = c.Nvidia!.GetRtxHdrPeakBrightness(c.GameName, c.InstallPath);
                return v > 0 ? v.ToString(CultureInfo.InvariantCulture) : null;
            },
            Write = (c, v) => uint.TryParse(v, out var n) && c.Nvidia!.SetRtxHdrPeakBrightness(c.GameName, c.InstallPath, n)
                ? null : N("Couldn't write the NVIDIA profile"),
        },

        // ── Frame rate ────────────────────────────────────────────────────────
        new()
        {
            Key = DisplayModeItemKeys.UlTargetFps, Label = N("ReLimiter frame rate cap"), Group = GroupFrameRate, Kind = DisplayModeValueKind.Number,
            Unit = "FPS", Min = 20, Max = 1000, AllowZero = true,
            Help = N("target_fps in the game's relimiter.ini. 0 = off."),
            Unavailable = NeedReLimiter,
            // No relimiter.ini = no value (not "off"); a file without target_fps = off
            Read = c => !File.Exists(c.ReLimiterIni) ? null
                : Dlssg20_30Service.ReadIniValue(c.ReLimiterIni, "FrameLimiter", "target_fps") is { } v
                && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n.ToString(CultureInfo.InvariantCulture) : "0",
            Write = (c, v) =>
            {
                if (!int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) return N("Not a number");
                AuxInstallService.ApplyUlTargetFps(c.ReLimiterIni, n);
                foreach (var extra in ReLimiterExtraInis(c)) AuxInstallService.ApplyUlTargetFps(extra, n);
                return null;
            },
        },
        new()
        {
            Key = DisplayModeItemKeys.DcFpsLimit, Label = N("Display Commander FPS limit"), Group = GroupFrameRate, Kind = DisplayModeValueKind.Decimal,
            Unit = "FPS", Min = 20, Max = 1000, AllowZero = true,
            Help = N("fps_limit in the game's DisplayCommander.ini. 0 = no limit. Decimals allowed (e.g. 117.5)."),
            Unavailable = NeedDc,
            Read = c => !File.Exists(c.DcIni) ? null
                : Dlssg20_30Service.ReadIniValue(c.DcIni, "DisplayCommander", "fps_limit") is { } v
                && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
                ? Math.Round(d, 3).ToString("0.###", CultureInfo.InvariantCulture) : "0",
            Write = (c, v) => { Dlssg20_30Service.WriteIniValue(c.DcIni, "DisplayCommander", "fps_limit", v); return null; },
        },
        new()
        {
            Key = DisplayModeItemKeys.DriverFpsCap, Label = N("NVIDIA driver FPS limit"), Group = GroupFrameRate, Kind = DisplayModeValueKind.Choice,
            Help = N("The driver's Max Frame Rate for this game (NVIDIA profile). Follow global = no value of its own."),
            Choices = DriverFpsChoices,
            Unavailable = NeedNvidia,
            Read = c => c.Nvidia!.GetPerGameFpsLimit(c.GameName, c.InstallPath) is uint v ? v.ToString(CultureInfo.InvariantCulture) : "global",
            Write = (c, v) =>
            {
                bool ok = v == "global"
                    ? c.Nvidia!.ClearPerGameFpsLimit(c.GameName, c.InstallPath)
                    : uint.TryParse(v, out var n) && c.Nvidia!.SetPerGameFpsLimit(c.GameName, c.InstallPath, n);
                return ok ? null : N("Couldn't write the NVIDIA profile");
            },
        },
        new()
        {
            Key = DisplayModeItemKeys.MfgMode, Label = N("DLSS frame generation"), Group = GroupFrameRate, Kind = DisplayModeValueKind.Choice,
            Help = N("The driver's frame generation override for this game: off, a fixed multiplier (e.g. 2x for a 120 Hz TV, 4x for a 240 Hz monitor) or dynamic."),
            Choices = () => MfgChoices,
            Unavailable = NeedNvidia,
            Read = c =>
            {
                uint mode = c.Nvidia!.GetMfgMode(c.GameName, c.InstallPath);
                if (mode == 2) return "fixed:" + c.Nvidia.GetMfgGenerationFactor(c.GameName, c.InstallPath).ToString(CultureInfo.InvariantCulture);
                if (mode == 4) return "dynamic";
                return "off";
            },
            Write = (c, v) =>
            {
                var n = c.Nvidia!;
                if (v == "dynamic")
                {
                    n.SetMfgMode(c.GameName, c.InstallPath, 4);
                    n.SetMfgGenerationFactor(c.GameName, c.InstallPath, 0);
                    return null;
                }
                if (v.StartsWith("fixed:", StringComparison.Ordinal) && uint.TryParse(v[6..], out var f) && f is >= 1 and <= 5)
                {
                    n.SetMfgMode(c.GameName, c.InstallPath, 2);
                    n.SetMfgGenerationFactor(c.GameName, c.InstallPath, f);
                    n.DeleteMfgDynamicMaxCount(c.GameName, c.InstallPath);
                    n.DeleteMfgDynamicTargetFps(c.GameName, c.InstallPath);
                    return null;
                }
                n.SetMfgMode(c.GameName, c.InstallPath, 0);
                n.SetMfgGenerationFactor(c.GameName, c.InstallPath, 0);
                n.DeleteMfgDynamicMaxCount(c.GameName, c.InstallPath);
                n.DeleteMfgDynamicTargetFps(c.GameName, c.InstallPath);
                return null;
            },
        },

        // ── Image ─────────────────────────────────────────────────────────────
        new()
        {
            Key = DisplayModeItemKeys.DlssSrPreset, Label = N("DLSS Super Resolution preset"), Group = GroupImage, Kind = DisplayModeValueKind.Choice,
            Help = N("The driver's DLSS SR preset override for this game (NVIDIA profile)."),
            Choices = () => DlssPresetService.SrPresets.Select(p => (L(p.Name), p.Value.ToString(CultureInfo.InvariantCulture))).ToList(),
            Unavailable = NeedNvidia,
            Read = c => c.Nvidia!.GetSrPreset(c.GameName, c.InstallPath).ToString(CultureInfo.InvariantCulture),
            Write = (c, v) => uint.TryParse(v, out var p) && c.Nvidia!.SetSrPreset(c.GameName, c.InstallPath, p) ? null : N("Couldn't write the NVIDIA profile"),
        },
        new()
        {
            Key = DisplayModeItemKeys.DlssSrScale, Label = N("DLSS Super Resolution render scale"), Group = GroupImage, Kind = DisplayModeValueKind.Choice,
            Help = N("The driver's DLSS SR render scale override, e.g. Performance on a 4K TV and Quality on a 1440p monitor."),
            Choices = () => DlssPresetService.RenderScaleOptions.Where(o => o.Value != 0xFFFFFFFF)
                .Select(o => (L(o.Name), o.Value.ToString(CultureInfo.InvariantCulture))).ToList(),
            Unavailable = NeedNvidia,
            Read = c => c.Nvidia!.GetSrRenderScale(c.GameName, c.InstallPath).ToString(CultureInfo.InvariantCulture),
            Write = (c, v) => uint.TryParse(v, out var p) && c.Nvidia!.SetSrRenderScale(c.GameName, c.InstallPath, p) ? null : N("Couldn't write the NVIDIA profile"),
        },
        new()
        {
            Key = DisplayModeItemKeys.DlssRrPreset, Label = N("DLSS Ray Reconstruction preset"), Group = GroupImage, Kind = DisplayModeValueKind.Choice,
            Help = N("The driver's DLSS Ray Reconstruction preset override for this game (NVIDIA profile). Used in games with ray reconstruction."),
            Choices = () => DlssPresetService.RrPresets.Select(p => (L(p.Name), p.Value.ToString(CultureInfo.InvariantCulture))).ToList(),
            Unavailable = NeedNvidia,
            Read = c => c.Nvidia!.GetRrPreset(c.GameName, c.InstallPath).ToString(CultureInfo.InvariantCulture),
            Write = (c, v) => uint.TryParse(v, out var p) && c.Nvidia!.SetRrPreset(c.GameName, c.InstallPath, p) ? null : N("Couldn't write the NVIDIA profile"),
        },
        new()
        {
            Key = DisplayModeItemKeys.DlssRrScale, Label = N("DLSS Ray Reconstruction render scale"), Group = GroupImage, Kind = DisplayModeValueKind.Choice,
            Help = N("The driver's DLSS Ray Reconstruction render scale override. Used instead of the Super Resolution one while ray reconstruction is on."),
            Choices = () => DlssPresetService.RenderScaleOptions.Where(o => o.Value != 0xFFFFFFFF)
                .Select(o => (L(o.Name), o.Value.ToString(CultureInfo.InvariantCulture))).ToList(),
            Unavailable = NeedNvidia,
            Read = c => c.Nvidia!.GetRrRenderScale(c.GameName, c.InstallPath).ToString(CultureInfo.InvariantCulture),
            Write = (c, v) => uint.TryParse(v, out var p) && c.Nvidia!.SetRrRenderScale(c.GameName, c.InstallPath, p) ? null : N("Couldn't write the NVIDIA profile"),
        },
        new()
        {
            Key = DisplayModeItemKeys.RsPreset, Label = N("ReShade preset"), Group = GroupImage, Kind = DisplayModeValueKind.Text,
            Help = N("The ReShade preset file the game loads (PresetPath in reshade.ini), e.g. a sharper preset for the TV. A name like TV.ini is relative to the game folder."),
            Unavailable = NeedReShade,
            Read = c => Dlssg20_30Service.ReadIniValue(c.ReShadeIni, "GENERAL", "PresetPath"),
            Write = (c, v) =>
            {
                if (v.Length == 0) return N("Enter a preset file name");
                Dlssg20_30Service.WriteIniValue(c.ReShadeIni, "GENERAL", "PresetPath", v);
                return null;
            },
        },

        // ── Controls ──────────────────────────────────────────────────────────
        new()
        {
            Key = DisplayModeItemKeys.RsOverlayKey, Label = N("ReShade overlay key"), Group = GroupControls, Kind = DisplayModeValueKind.ReShadeKey,
            Help = N("The key that opens the ReShade overlay. Saved to every reshade*.ini in the game folder."),
            Unavailable = NeedReShade,
            Read = c => Dlssg20_30Service.ReadIniValue(c.ReShadeIni, "INPUT", "KeyOverlay"),
            Write = (c, v) => { foreach (var f in ReShadeInis(c)) AuxInstallService.ApplyOverlayHotkey(f, v); return null; },
        },
        new()
        {
            Key = DisplayModeItemKeys.RsScreenshotKey, Label = N("ReShade screenshot key"), Group = GroupControls, Kind = DisplayModeValueKind.ReShadeKey,
            Help = N("The key for a ReShade screenshot (Backspace = none). Saved to every reshade*.ini in the game folder."),
            Unavailable = NeedReShade,
            Read = c => Dlssg20_30Service.ReadIniValue(c.ReShadeIni, "INPUT", "KeyScreenshot"),
            Write = (c, v) => { foreach (var f in ReShadeInis(c)) AuxInstallService.ApplyScreenshotHotkey(f, v); return null; },
        },
        new()
        {
            Key = DisplayModeItemKeys.RsGamepadNav, Label = N("ReShade controller navigation"), Group = GroupControls, Kind = DisplayModeValueKind.Choice,
            Help = N("Lets a controller move around the ReShade overlay (GamepadNavigation in reshade.ini). Handy on the TV."),
            Choices = () => OffOn01,
            Unavailable = NeedReShade,
            Read = c => Dlssg20_30Service.ReadIniValue(c.ReShadeIni, "INPUT", "GamepadNavigation") is { } v ? (v == "1" ? "1" : "0") : "0",
            Write = (c, v) => { foreach (var f in ReShadeInis(c)) Dlssg20_30Service.WriteIniValue(f, "INPUT", "GamepadNavigation", v == "1" ? "1" : "0"); return null; },
        },
        new()
        {
            Key = DisplayModeItemKeys.UlOsdKey, Label = N("ReLimiter OSD key"), Group = GroupControls, Kind = DisplayModeValueKind.ReLimiterKey,
            Help = N("The key that shows ReLimiter's on-screen display (osd_toggle_key in relimiter.ini)."),
            Unavailable = NeedReLimiter,
            Read = c => Dlssg20_30Service.ReadIniValue(c.ReLimiterIni, "FrameLimiter", "osd_toggle_key"),
            Write = (c, v) =>
            {
                AuxInstallService.ApplyUlOsdHotkey(c.ReLimiterIni, v);
                foreach (var extra in ReLimiterExtraInis(c)) AuxInstallService.ApplyUlOsdHotkey(extra, v);
                return null;
            },
        },

        // ── When RHI launches the game ────────────────────────────────────────
        new()
        {
            Key = DisplayModeItemKeys.Hdr, Label = N("Windows HDR on launch"), Group = GroupLaunch, Kind = DisplayModeValueKind.Choice, AtLaunch = true,
            Help = N("Turn Windows HDR on when RHI launches the game (off again when it closes). The HDR button on the game page sets this for the current mode."),
            Choices = () => OffOn,
        },
        new()
        {
            Key = DisplayModeItemKeys.HdrDisplay, Label = N("HDR display"), Group = GroupLaunch, Kind = DisplayModeValueKind.Choice, AtLaunch = true,
            Help = N("Which display gets HDR turned on, e.g. the TV in TV mode. Settings = the displays chosen in Settings › Display."),
            Choices = HdrDisplayChoices,
        },
        new()
        {
            Key = DisplayModeItemKeys.Resolution, Label = N("Resolution on launch"), Group = GroupLaunch, Kind = DisplayModeValueKind.Choice, AtLaunch = true,
            Help = N("Switch the desktop resolution when RHI launches the game (put back when it closes). On = the target resolution in Settings › Display."),
            Choices = ResolutionChoices,
        },
        new()
        {
            Key = DisplayModeItemKeys.DisplayLayout, Label = N("Display layout on launch"), Group = GroupLaunch, Kind = DisplayModeValueKind.Choice, AtLaunch = true,
            Help = N("Which displays are on when RHI launches the game, e.g. only the TV in TV mode (put back when it closes). "
                 + "Duplicate blocks HDR in Windows, so switching to one display lets HDR turn on."),
            Choices = DisplayLayoutChoices,
        },
        new()
        {
            Key = DisplayModeItemKeys.LaunchArgs, Label = N("Launch arguments"), Group = GroupLaunch, Kind = DisplayModeValueKind.Text, AtLaunch = true,
            Help = N("Arguments RHI passes to the game in this mode (instead of the ones in the game's ⚙), e.g. -fullscreen."),
        },
    };

    private static DisplayModeItem RdxNits(string key, string iniKey, string label, string help) => new()
    {
        Key = key, Label = label, Group = GroupHdr, Kind = DisplayModeValueKind.Number, Unit = N("nits"), Min = 1, Max = 10000,
        Help = help,
        Unavailable = NeedRenoDx,
        Read = c => ReadRdx(c.ReShadeIni, iniKey),
        Write = (c, v) => WriteRdx(c.ReShadeIni, iniKey, v),
    };

    // Line-by-line edits in both key spellings (Unity mods use "toneMapPeakNits", others "ToneMapPeakNits"): RenoDxPresetIni.
    internal static string? ReadRdx(string iniPath, string iniKey) => RenoDxPresetIni.Read(iniPath, iniKey);

    /// <summary>Writes the value to every [renodx-preset*] section (all spellings), like the RenoDX ⚙.</summary>
    internal static string? WriteRdx(string iniPath, string iniKey, string value)
    {
        if (!File.Exists(iniPath)) return N("reshade.ini wasn't found");
        RenoDxPresetIni.Write(iniPath, iniKey, value);
        return null;
    }

    /// <summary>reshade.ini and ReShadeN.ini in the game folder (keys go in all of them, like the ReShade ⚙); never ReShadePreset.ini.</summary>
    private static IEnumerable<string> ReShadeInis(DisplayModeContext c) =>
        AuxInstallService.ReShadeConfigFiles(c.InstallPath).ToList();

    /// <summary>RE Framework games also keep a relimiter.ini in _storage_ (same as the Settings "write to all" button).</summary>
    private static IEnumerable<string> ReLimiterExtraInis(DisplayModeContext c)
    {
        if (string.IsNullOrEmpty(c.InstallPath)) yield break;
        var storage = Path.Combine(c.InstallPath, "_storage_", "relimiter.ini");
        if (File.Exists(storage)) yield return storage;
    }

    // ── Choice lists ──────────────────────────────────────────────────────────

    private static IReadOnlyList<(string, string)> OffOn => new[] { (L("Off"), "Off"), (L("On"), "On") };
    private static IReadOnlyList<(string, string)> OffOn01 => new[] { (L("Off"), "0"), (L("On"), "1") };

    private static IReadOnlyList<(string, string)> MfgChoices => new[]
    {
        (L("Off"), "off"), ("2x", "fixed:1"), ("3x", "fixed:2"), ("4x", "fixed:3"), ("5x", "fixed:4"), ("6x", "fixed:5"), (L("Dynamic"), "dynamic"),
    };

    private static IReadOnlyList<(string, string)> DriverFpsChoices()
    {
        var list = new List<(string, string)> { (L("Follow global"), "global"), (L("Off"), "0") };
        foreach (var fps in new uint[] { 30, 40, 48, 50, 58, 60, 72, 90, 97, 100, 116, 117, 120, 138, 141, 144, 157, 160, 165, 175, 196, 200, 224, 225, 240, 280, 300, 360, 480 })
            list.Add((L("{0} FPS", fps), fps.ToString(CultureInfo.InvariantCulture)));
        return list;
    }

    private static IReadOnlyList<(string, string)>? _resolutions;
    private static IReadOnlyList<(string, string)> ResolutionChoices()
    {
        if (_resolutions != null) return _resolutions;
        var list = new List<(string, string)> { (L("Off"), "Off"), (L("On (Settings target)"), "On") };
        try
        {
            foreach (var r in ResolutionToggleService.GetSupportedResolutions().OrderByDescending(r => r.Width).ThenByDescending(r => r.Height).ThenByDescending(r => r.RefreshRate))
                list.Add((r.Label, r.Key));
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or DllNotFoundException)
        {
            CrashReporter.Log($"[DisplayModeItems.ResolutionChoices] {ex.Message}");
        }
        return _resolutions = list;
    }

    private static IReadOnlyList<(string, string)>? _layouts;
    /// <summary>Saved layouts changed: the next list is read again.</summary>
    public static void ResetDisplayLayoutChoices() => _layouts = null;
    private static DateTime _layoutsRead;
    /// <summary>Don't change, Extend / Duplicate, each display alone, saved layouts. Re-read at most every 10 seconds.</summary>
    private static IReadOnlyList<(string, string)> DisplayLayoutChoices()
    {
        if (_layouts != null && DateTime.UtcNow - _layoutsRead < TimeSpan.FromSeconds(10)) return _layouts;
        var list = new List<(string, string)> { (L("Don't change"), DisplayLayoutService.Off) };
        list.AddRange(DisplayLayoutService.Choices(DisplayLayoutService.GetMonitors(), DisplayLayoutStore.Default.GetAll()));
        _layoutsRead = DateTime.UtcNow;
        return _layouts = list;
    }

    private static IReadOnlyList<(string, string)> HdrDisplayChoices()
    {
        var list = new List<(string, string)> { (L("Settings"), "default") };
        try
        {
            foreach (var d in HdrToggleService.GetAllDisplays().Where(d => d.HdrSupported))
                list.Add((d.Name, d.TargetId.ToString(CultureInfo.InvariantCulture)));
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or DllNotFoundException)
        {
            CrashReporter.Log($"[DisplayModeItems.HdrDisplayChoices] {ex.Message}");
        }
        return list;
    }
}
