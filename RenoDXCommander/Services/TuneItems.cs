// TuneItems.cs -- the NVIDIA profile settings a Tune preset can set: DLSS presets, DLSS render scales and every
// per-game driver setting on a game's page (Driver Settings section). Each is a DisplayModeItem (Choice) so the same
// Read / Write code is used to apply a value and to put the game's old value back when the game is untuned.
// Items shared with Display modes (SR / RR preset and scale, FPS limit) are taken from DisplayModeItems.

using System.Globalization;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

/// <summary>Keys of Tune's NVIDIA items. Never rename: stored in settings.json.</summary>
public static class TuneItemKeys
{
    public const string SrPreset = DisplayModeItemKeys.DlssSrPreset;
    public const string RrPreset = DisplayModeItemKeys.DlssRrPreset;
    public const string FgPreset = "DlssFgPreset";
    public const string SrScale = DisplayModeItemKeys.DlssSrScale;
    public const string RrScale = DisplayModeItemKeys.DlssRrScale;
    public const string MfgMode = "DlssMfgMode";
    public const string MfgFrameCount = "DlssMfgFrameCount";
    public const string MfgDynamicMaxCount = "DlssMfgDynamicMaxCount";
    public const string MfgDynamicTargetFps = "DlssMfgDynamicTargetFps";

    public const string VSync = "DrvVSync";
    public const string TearControl = "DrvTearControl";
    public const string LowLatency = "DrvLowLatency";
    public const string SmoothMotion = "DrvSmoothMotion";
    public const string SmoothMotionApis = "DrvSmoothMotionApis";
    public const string FlipPacing = "DrvFlipPacing";
    public const string PowerMode = "DrvPowerMode";
    public const string GSync = "DrvGSync";
    public const string FpsLimit = DisplayModeItemKeys.DriverFpsCap;
    public const string ReBar = "DrvReBar";
    public const string ReBarMode = "DrvReBarMode";
    public const string ReBarSize = "DrvReBarSize";
    public const string LodBias = "DrvLodBias";
    public const string Aniso = "DrvAniso";
    public const string TextureQuality = "DrvTextureQuality";

    /// <summary>DLSS items: only applied when the game has that DLSS component.</summary>
    public static readonly IReadOnlyList<string> DlssItems = new[]
        { SrPreset, RrPreset, FgPreset, SrScale, RrScale, MfgMode, MfgFrameCount, MfgDynamicMaxCount, MfgDynamicTargetFps };

    public static bool IsDriverSetting(string key) => !DlssItems.Contains(key, StringComparer.OrdinalIgnoreCase);
}

public static class TuneItems
{
    public static readonly string GroupDlssPresets = N("DLSS presets");
    public static readonly string GroupDlssScale = N("DLSS render scale");
    public static readonly string GroupMfg = N("Multi Frame Generation (RTX 50)");
    public static readonly string GroupDriver = N("Driver settings");

    private static readonly string WriteFailed = N("Couldn't write the NVIDIA profile");

    private static IReadOnlyList<DisplayModeItem>? _all;

    /// <summary>All items in the order the editor lists them.</summary>
    public static IReadOnlyList<DisplayModeItem> All => _all ??= Build();

    public static DisplayModeItem? Get(string key) => All.FirstOrDefault(i => i.Key.Equals(key, StringComparison.OrdinalIgnoreCase));

    /// <summary>Undo value for a driver setting the game had no value of its own for: undo clears it (follows global).</summary>
    public const string FollowGlobal = "global";

    // Driver settings whose Read returns a value even when the game has none of its own (GetPreset gives 0 for
    // "not set"), so undo would write that value instead of going back to the global setting.
    private static readonly Dictionary<string, uint[]> OwnIds = new(StringComparer.OrdinalIgnoreCase)
    {
        [TuneItemKeys.VSync] = DlssPresetService.OwnSettingIds.VSync,
        [TuneItemKeys.TearControl] = DlssPresetService.OwnSettingIds.TearControl,
        [TuneItemKeys.LowLatency] = DlssPresetService.OwnSettingIds.LowLatency,
        [TuneItemKeys.SmoothMotion] = DlssPresetService.OwnSettingIds.SmoothMotion,
        [TuneItemKeys.SmoothMotionApis] = DlssPresetService.OwnSettingIds.SmoothMotionApis,
        [TuneItemKeys.FlipPacing] = DlssPresetService.OwnSettingIds.FlipPacing,
        [TuneItemKeys.PowerMode] = DlssPresetService.OwnSettingIds.PowerMode,
    };

    /// <summary>True when the item is a driver setting the game currently has no value of its own for.</summary>
    public static bool FollowsGlobal(string key, DisplayModeContext c)
        => OwnIds.TryGetValue(key, out var ids) && c.Nvidia?.IsSupported == true
           && !c.Nvidia.HasOwnSetting(c.GameName, c.InstallPath, ids[0]);

    /// <summary>Writes an undo value: FollowGlobal clears the game's own value, anything else goes through Write.</summary>
    public static string? WriteUndo(DisplayModeItem item, DisplayModeContext c, string value)
    {
        // Games tuned before FollowGlobal existed stored 0 ("not set") for VSync / tear control: 0 isn't a value of either
        bool unsetBefore = value.Equals(FollowGlobal, StringComparison.OrdinalIgnoreCase)
            || (value == "0" && (item.Key == TuneItemKeys.VSync || item.Key == TuneItemKeys.TearControl));
        if (!unsetBefore || !OwnIds.TryGetValue(item.Key, out var ids))
            return item.Write(c, value);
        return c.Nvidia!.ClearOwnSettings(c.GameName, c.InstallPath, ids) ? null : WriteFailed;
    }

    public static string GroupOf(string key) => key switch
    {
        TuneItemKeys.SrPreset or TuneItemKeys.RrPreset or TuneItemKeys.FgPreset => GroupDlssPresets,
        TuneItemKeys.SrScale or TuneItemKeys.RrScale => GroupDlssScale,
        TuneItemKeys.MfgMode or TuneItemKeys.MfgFrameCount or TuneItemKeys.MfgDynamicMaxCount or TuneItemKeys.MfgDynamicTargetFps => GroupMfg,
        _ => GroupDriver,
    };

    private static string S(uint v) => v.ToString(CultureInfo.InvariantCulture);
    private static string? NeedNvidia(DisplayModeContext c) => c.NvidiaReady ? null : N("No NVIDIA graphics card / driver found");

    private static IReadOnlyList<(string, string)> Opts((string Name, uint Value)[] list)
        => list.Select(o => (L(o.Name), S(o.Value))).ToList();

    private static DisplayModeItem Copy(string key, string label, string group,
        Func<IReadOnlyList<(string, string)>>? choices = null, bool customFps = false)
    {
        var src = DisplayModeItems.Get(key) ?? throw new InvalidOperationException($"Display mode item {key} missing");
        return new DisplayModeItem
        {
            Key = src.Key, Label = label, Group = group, Help = src.Help, Kind = DisplayModeValueKind.Choice,
            Choices = choices ?? src.Choices, CustomFps = customFps, Unavailable = src.Unavailable, Read = src.Read, Write = src.Write,
        };
    }

    /// <summary>A uint driver setting with a fixed option list.</summary>
    private static DisplayModeItem Uint(string key, string label, string help, (string Name, uint Value)[] options,
        Func<DlssPresetService, string, string, uint> get, Func<DlssPresetService, string, string, uint, bool> set) => new()
    {
        Key = key, Label = label, Group = GroupDriver, Help = help, Kind = DisplayModeValueKind.Choice,
        Choices = () => Opts(options),
        Unavailable = NeedNvidia,
        Read = c => S(get(c.Nvidia!, c.GameName, c.InstallPath)),
        Write = (c, v) => uint.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
                          && set(c.Nvidia!, c.GameName, c.InstallPath, n) ? null : WriteFailed,
    };

    private static IReadOnlyList<DisplayModeItem> Build()
    {
        var list = new List<DisplayModeItem>
        {
            // ── DLSS presets ──
            Copy(TuneItemKeys.SrPreset, N("Super Resolution preset"), GroupDlssPresets),
            Copy(TuneItemKeys.RrPreset, N("Ray Reconstruction preset"), GroupDlssPresets),
            new()
            {
                Key = TuneItemKeys.FgPreset, Label = N("Frame Generation preset"), Group = GroupDlssPresets, Kind = DisplayModeValueKind.Choice,
                Help = N("The driver's DLSS Frame Generation preset override for this game (NVIDIA profile)."),
                Choices = () => Opts(DlssPresetService.FgPresets),
                Unavailable = NeedNvidia,
                Read = c => S(c.Nvidia!.GetFgPreset(c.GameName, c.InstallPath)),
                Write = (c, v) => uint.TryParse(v, out var p) && c.Nvidia!.SetFgPreset(c.GameName, c.InstallPath, p) ? null : WriteFailed,
            },
            // ── DLSS render scale ──
            Copy(TuneItemKeys.SrScale, N("Super Resolution render scale"), GroupDlssScale),
            Copy(TuneItemKeys.RrScale, N("Ray Reconstruction render scale"), GroupDlssScale),

            // ── Multi Frame Generation (RTX 50) ──
            new()
            {
                Key = TuneItemKeys.MfgMode, Label = N("FG Mode"), Group = GroupMfg, Kind = DisplayModeValueKind.Choice,
                Help = N("NVIDIA Multi Frame Generation mode for this game (Default, Fixed, or Dynamic). Requires RTX 50 series."),
                Choices = () => Opts(DlssPresetService.MfgModeOptions),
                Unavailable = NeedNvidia,
                Read = c => S(c.Nvidia!.GetMfgMode(c.GameName, c.InstallPath)),
                Write = (c, v) => uint.TryParse(v, out var n) && c.Nvidia!.SetMfgMode(c.GameName, c.InstallPath, n) ? null : WriteFailed,
            },
            new()
            {
                Key = TuneItemKeys.MfgFrameCount, Label = N("Frame Count (Fixed)"), Group = GroupMfg, Kind = DisplayModeValueKind.Choice,
                Help = N("Fixed Multi Frame Generation multiplier (App-controlled, 2x to 6x). Used when FG Mode is Fixed."),
                Choices = () => new List<(string, string)>
                {
                    (L("App-controlled"), "0"),
                    ("2x", "1"), ("3x", "2"), ("4x", "3"), ("5x", "4"), ("6x", "5"),
                },
                Unavailable = NeedNvidia,
                Read = c => S(c.Nvidia!.GetMfgGenerationFactor(c.GameName, c.InstallPath)),
                Write = (c, v) => uint.TryParse(v, out var n) && c.Nvidia!.SetMfgGenerationFactor(c.GameName, c.InstallPath, n) ? null : WriteFailed,
            },
            new()
            {
                Key = TuneItemKeys.MfgDynamicMaxCount, Label = N("Dynamic Max Frame Count"), Group = GroupMfg, Kind = DisplayModeValueKind.Choice,
                Help = N("Maximum frame count multiplier when FG Mode is Dynamic (Follow Global, or 3x to 6x)."),
                Choices = () => new List<(string, string)>
                {
                    (L("Follow Global"), "0"),
                    ("3x", "2"), ("4x", "3"), ("5x", "4"), ("6x", "5"),
                },
                Unavailable = NeedNvidia,
                Read = c => S(c.Nvidia!.GetMfgDynamicMaxCount(c.GameName, c.InstallPath)),
                Write = (c, v) =>
                {
                    if (!uint.TryParse(v, out var n)) return WriteFailed;
                    bool ok = n == 0
                        ? c.Nvidia!.DeleteMfgDynamicMaxCount(c.GameName, c.InstallPath)
                        : c.Nvidia!.SetMfgDynamicMaxCount(c.GameName, c.InstallPath, n);
                    return ok ? null : WriteFailed;
                },
            },
            new()
            {
                Key = TuneItemKeys.MfgDynamicTargetFps, Label = N("Dynamic Target Frame Rate"), Group = GroupMfg, Kind = DisplayModeValueKind.Choice,
                Help = N("Target FPS when FG Mode is Dynamic (Follow Global, Max Refresh Rate, or a fixed FPS target)."),
                CustomFps = true,
                Choices = () => new List<(string, string)> { (L("Follow Global"), "0"), (L("Max Refresh Rate"), S(0x01000000u)) }
                    .Concat(DlssPresetService.MfgTargetFpsCaps.Select(o => (L(o.Label), S(o.Fps)))).ToList(),
                Unavailable = NeedNvidia,
                Read = c => S(c.Nvidia!.GetMfgDynamicTargetFps(c.GameName, c.InstallPath)),
                Write = (c, v) =>
                {
                    if (!uint.TryParse(v, out var n)) return WriteFailed;
                    bool ok = n == 0
                        ? c.Nvidia!.DeleteMfgDynamicTargetFps(c.GameName, c.InstallPath)
                        : c.Nvidia!.SetMfgDynamicTargetFps(c.GameName, c.InstallPath, n);
                    return ok ? null : WriteFailed;
                },
            },

            // ── Driver settings (Driver Settings section, same order) ──
            Uint(TuneItemKeys.VSync, N("VSync"), N("The driver's vertical sync mode for this game."),
                DlssPresetService.VSyncModeOptions, (n, g, p) => n.GetVSyncMode(g, p), (n, g, p, v) => n.SetVSyncMode(g, p, v)),
            Uint(TuneItemKeys.TearControl, N("Tear control"), N("Standard or Adaptive VSync."),
                DlssPresetService.VSyncTearControlOptions, (n, g, p) => n.GetVSyncTearControl(g, p), (n, g, p, v) => n.SetVSyncTearControl(g, p, v)),
            Uint(TuneItemKeys.LowLatency, N("Low latency"), N("NVIDIA Low Latency Mode (Off, On or Ultra). ReLimiter turns it off when it installs."),
                DlssPresetService.LowLatencyModeOptions, (n, g, p) => n.GetLowLatencyMode(g, p), (n, g, p, v) => n.SetLowLatencyMode(g, p, v)),
            new()
            {
                Key = TuneItemKeys.SmoothMotion, Label = N("Smooth Motion"), Group = GroupDriver, Kind = DisplayModeValueKind.Choice,
                Help = N("NVIDIA Smooth Motion (driver frame generation, RTX 40 series and newer). On also allows it for every API, as the game page does."),
                Choices = () => Opts(DlssPresetService.SmoothMotionEnableOptions),
                Unavailable = NeedNvidia,
                Read = c => S(c.Nvidia!.GetSmoothMotionEnable(c.GameName, c.InstallPath)),
                Write = (c, v) =>
                {
                    if (!uint.TryParse(v, out var n)) return WriteFailed;
                    var nv = c.Nvidia!;
                    bool ok = nv.SetSmoothMotionEnable(c.GameName, c.InstallPath, n);
                    // The game page sets the allowed APIs with the switch (All when on, None when off)
                    if (ok && n != 0 && nv.GetSmoothMotionApis(c.GameName, c.InstallPath) == 0)
                        nv.SetSmoothMotionApis(c.GameName, c.InstallPath, 7u);
                    else if (ok && n == 0)
                        nv.SetSmoothMotionApis(c.GameName, c.InstallPath, 0u);
                    return ok ? null : WriteFailed;
                },
            },
            Uint(TuneItemKeys.SmoothMotionApis, N("Smooth Motion APIs"), N("Which graphics APIs Smooth Motion works in."),
                DlssPresetService.SmoothMotionApisOptions, (n, g, p) => n.GetSmoothMotionApis(g, p), (n, g, p, v) => n.SetSmoothMotionApis(g, p, v)),
            Uint(TuneItemKeys.FlipPacing, N("Smooth Motion flip pacing"), N("Smooth Motion's flip pacing (On favours smoothness, Off latency)."),
                DlssPresetService.SmoothMotionFlipPacingFsOptions, (n, g, p) => n.GetSmoothMotionFlipPacingFs(g, p),
                (n, g, p, v) => n.SetSmoothMotionFlipPacingFs(g, p, v) & n.SetSmoothMotionFlipPacingWin(g, p, v == 0xFFFFFFFF ? 1u : v)),
            Uint(TuneItemKeys.PowerMode, N("Power mode"), N("The driver's power management mode for this game."),
                DlssPresetService.PowerManagementOptions, (n, g, p) => n.GetPowerManagementMode(g, p), (n, g, p, v) => n.SetPowerManagementMode(g, p, v)),
            new()
            {
                Key = TuneItemKeys.GSync, Label = N("G-SYNC"), Group = GroupDriver, Kind = DisplayModeValueKind.Choice,
                Help = N("G-SYNC on (the driver's normal setting) or off for this game."),
                Choices = () => new List<(string, string)> { (L("Enabled"), "1"), (L("Disabled"), "0") },
                Unavailable = NeedNvidia,
                Read = c => c.Nvidia!.GetPerGameGSyncEnabled(c.GameName, c.InstallPath) ? "1" : "0",
                Write = (c, v) => c.Nvidia!.SetPerGameGSyncEnabled(c.GameName, c.InstallPath, v != "0") ? null : WriteFailed,
            },
            // The game page's list, not Display modes' plain FPS values
            Copy(TuneItemKeys.FpsLimit, N("FPS limit"), GroupDriver,
                () => Opts(DlssPresetService.FpsLimiterPresets.Where(o => o.Value != uint.MaxValue).ToArray())
                    .Prepend((L("Follow global"), "global")).ToList(), customFps: true),
            new()
            {
                Key = TuneItemKeys.ReBar, Label = N("ReBAR"), Group = GroupDriver, Kind = DisplayModeValueKind.Choice,
                Help = N("Resizable BAR for this game. Can ask for administrator rights."),
                Choices = () => new List<(string, string)> { (L("Auto (Default)"), "1"), (L("Off"), "0"), (L("On"), "2") },
                Unavailable = NeedNvidia,
                Read = c => S(c.Nvidia!.GetReBarEnableMode(c.GameName, c.InstallPath)),
                Write = (c, v) => uint.TryParse(v, out var n) && c.Nvidia!.SetReBarEnableMode(c.GameName, c.InstallPath, n) ? null : WriteFailed,
            },
            Uint(TuneItemKeys.ReBarMode, N("ReBAR mode"), N("Standard or Optimized (with ReBAR On)."),
                DlssPresetService.ReBarModes, (n, g, p) => n.GetReBarMode(g, p), (n, g, p, v) => n.SetReBarMode(g, p, v)),
            new()
            {
                Key = TuneItemKeys.ReBarSize, Label = N("ReBAR size limit"), Group = GroupDriver, Kind = DisplayModeValueKind.Choice,
                Help = N("ReBAR's size limit (with ReBAR On)."),
                Choices = () => DlssPresetService.ReBarSizeLimits.Select(o => (L(o.Name), o.Value.ToString(CultureInfo.InvariantCulture))).ToList(),
                Unavailable = NeedNvidia,
                Read = c => c.Nvidia!.GetReBarSizeLimit(c.GameName, c.InstallPath).ToString(CultureInfo.InvariantCulture),
                Write = (c, v) => ulong.TryParse(v, out var n) && c.Nvidia!.SetReBarSizeLimit(c.GameName, c.InstallPath, n) ? null : WriteFailed,
            },
            new()
            {
                Key = TuneItemKeys.LodBias, Label = N("LOD bias"), Group = GroupDriver, Kind = DisplayModeValueKind.Choice,
                Help = N("Texture LOD bias for this game (DirectX)."),
                Choices = () => DlssPresetService.LodBiasOptions
                    .Select(o => (L(o.Name), o.Eighths?.ToString(CultureInfo.InvariantCulture) ?? "default")).ToList(),
                Unavailable = NeedNvidia,
                Read = c => c.Nvidia!.GetLodBias(c.GameName, c.InstallPath)?.ToString(CultureInfo.InvariantCulture) ?? "default",
                Write = (c, v) =>
                {
                    int? e = v == "default" ? null : int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;
                    if (v != "default" && e == null) return WriteFailed;
                    return c.Nvidia!.SetLodBias(c.GameName, c.InstallPath, e) ? null : WriteFailed;
                },
            },
            Uint(TuneItemKeys.Aniso, N("Anisotropic filtering"), N("The driver's anisotropic filtering for this game."),
                DlssPresetService.AnisoOptions.Select(o => (L(o.Name), o.Level)).ToArray(),
                (n, g, p) => n.GetAnisoLevel(g, p), (n, g, p, v) => n.SetAnisoLevel(g, p, v)),
            new()
            {
                Key = TuneItemKeys.TextureQuality, Label = N("Texture filtering quality"), Group = GroupDriver, Kind = DisplayModeValueKind.Choice,
                Help = N("The driver's texture filtering quality for this game."),
                Choices = () => DlssPresetService.TextureQualityOptions
                    .Select(o => (L(o.Name), o.Value?.ToString(CultureInfo.InvariantCulture) ?? "default")).ToList(),
                Unavailable = NeedNvidia,
                Read = c => c.Nvidia!.GetTextureQuality(c.GameName, c.InstallPath)?.ToString(CultureInfo.InvariantCulture) ?? "default",
                Write = (c, v) =>
                {
                    uint? q = v == "default" ? null : uint.TryParse(v, out var n) ? n : null;
                    if (v != "default" && q == null) return WriteFailed;
                    return c.Nvidia!.SetTextureQuality(c.GameName, c.InstallPath, q) ? null : WriteFailed;
                },
            },
        };
        return list;
    }
}
