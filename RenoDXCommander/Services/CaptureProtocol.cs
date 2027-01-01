// CaptureProtocol.cs — JSON protocol models and pure helpers shared between CaptureService and tests.
// Matches docs/specs/rhi-capture/protocol-and-handoff.md (v1).

using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace RenoDXCommander.Services;

public static class CaptureProtocol
{
    public const int ProtocolVersion = 1;
    public const string HelperExeName = "RHI.Capture.exe";

    public const string CodecHevc = "hevc";
    public const string CodecAv1  = "av1";
    public const string CodecH264 = "h264";

    public const string HdrAuto    = "auto";
    public const string HdrTonemap = "tonemap";
    public const string HdrSdr     = "sdr";

    public const string TargetAuto    = "auto";
    public const string TargetDesktop = "desktop";

    public const string MethodAuto = "auto";
    public const string MethodWgc = "wgc";
    public const string MethodDxgi = "dxgi";
    internal static IReadOnlyList<string> Methods { get; } = [MethodAuto, MethodWgc, MethodDxgi];

    public const string CornerTopLeft     = "TopLeft";
    public const string CornerTopRight    = "TopRight";
    public const string CornerBottomLeft  = "BottomLeft";
    public const string CornerBottomRight = "BottomRight";

    public const string AudioAac128 = "aac128";
    public const string AudioAac192 = "aac192";
    public const string AudioFlac   = "flac";

    public const string AudioChannelsStereo   = "stereo";
    public const string AudioChannelsSurround = "surround";

    public const string RangeLimited = "limited";
    public const string RangeFull    = "full";

    public const string ProviderReShade = "ReShade";
    public const string ProviderRhi     = "RHI";

    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>Per-user pipe short name: RHI_Capture_&lt;CurrentUserSID&gt;.</summary>
    public static string PipeNameForCurrentUser()
    {
        try
        {
            var sid = WindowsIdentity.GetCurrent().User?.Value;
            if (!string.IsNullOrWhiteSpace(sid)) return "RHI_Capture_" + sid;
        }
        catch { /* fallback below */ }
        return "RHI_Capture_" + Environment.UserName;
    }

    /// <summary>
    /// Sanitizes a game name for use as a subfolder and filename prefix.
    /// Strips invalid filename characters (matching <see cref="AuxInstallService.SanitizeDirectoryName"/>)
    /// so ReShade and RHI Pictures/Videos use identical per-game folder names.
    /// </summary>
    public static string SanitizeName(string? gameName)
    {
        if (string.IsNullOrWhiteSpace(gameName)) return "Desktop";
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(gameName.Trim().Where(c => !invalid.Contains(c)).ToArray()).Trim('.', ' ');
        return cleaned.Length > 0 ? cleaned : "Desktop";
    }

    /// <summary>Previous sanitization scheme (replaced invalid chars with '_'). Used to merge legacy folders.</summary>
    internal static string LegacyUnderscoreSanitizeName(string? gameName)
    {
        if (string.IsNullOrWhiteSpace(gameName)) return "Desktop";
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(gameName.Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim('.', ' ');
        return cleaned.Length > 0 ? cleaned : "Desktop";
    }

    /// <summary>
    /// If a legacy underscore-sanitized subfolder (e.g. "Game_ Subtitle") exists alongside the clean
    /// folder ("Game Subtitle"), moves its files into the clean folder and removes the old folder when empty.
    /// </summary>
    public static int MergeLegacyUnderscoreFolder(string? rootFolder, string? gameName)
    {
        if (string.IsNullOrWhiteSpace(rootFolder) || string.IsNullOrWhiteSpace(gameName)) return 0;
        var cleanName = SanitizeName(gameName);
        var legacyName = LegacyUnderscoreSanitizeName(gameName);
        if (string.Equals(cleanName, legacyName, StringComparison.OrdinalIgnoreCase)) return 0;

        var legacyDir = FileHelper.SafeCombine(rootFolder, legacyName);
        var cleanDir = FileHelper.SafeCombine(rootFolder, cleanName);
        if (legacyDir == null || cleanDir == null || !Directory.Exists(legacyDir)) return 0;

        int moved = 0;
        try
        {
            Directory.CreateDirectory(cleanDir);
            foreach (var src in Directory.EnumerateFiles(legacyDir, "*", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    var dst = FileHelper.SafeCombine(cleanDir, Path.GetFileName(src));
                    if (dst == null || File.Exists(dst)) continue;
                    try
                    {
                        File.Move(src, dst);
                    }
                    catch (IOException)
                    {
                        File.Copy(src, dst, overwrite: false);
                        File.Delete(src);
                    }
                    moved++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    CrashReporter.Log($"[CaptureProtocol.MergeLegacyUnderscoreFolder] '{src}' — {ex.Message}");
                }
            }
            if (!Directory.EnumerateFileSystemEntries(legacyDir).Any())
                Directory.Delete(legacyDir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[CaptureProtocol.MergeLegacyUnderscoreFolder] '{legacyDir}' — {ex.Message}");
        }
        if (moved > 0)
            CrashReporter.Log($"[CaptureProtocol.MergeLegacyUnderscoreFolder] Merged {moved} file(s) from '{legacyName}' into '{cleanName}'");
        return moved;
    }

    /// <summary>Default output directory when the user hasn't picked a custom folder: %USERPROFILE%\Videos\RHI.</summary>
    public static string DefaultOutputFolder()
    {
        var videos = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
        if (string.IsNullOrEmpty(videos)) videos = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(videos, "RHI");
    }

    /// <summary>Default pictures directory when the user hasn't picked a custom folder: %USERPROFILE%\Pictures\RHI Pictures.</summary>
    public static string DefaultPicturesFolder()
    {
        var pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        if (string.IsNullOrEmpty(pictures)) pictures = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(pictures, "RHI Pictures");
    }

    /// <summary>Resolves the RHI Pictures folder for a game (with per-game subfolder when enabled).</summary>
    public static string ResolvePicturesFolder(string? rootFolder, string? gameName, bool perGame = true)
    {
        var root = string.IsNullOrWhiteSpace(rootFolder) ? DefaultPicturesFolder() : rootFolder.Trim();
        if (!perGame) return root;
        var safeGame = SanitizeName(gameName);
        return FileHelper.SafeCombine(root, safeGame) ?? Path.Combine(root, safeGame);
    }

    /// <summary>Builds a safe output .mp4 path under <paramref name="rootFolder"/>\&lt;GameName&gt;\.</summary>
    public static string BuildOutputPath(string? rootFolder, string? gameName, bool isReplay, DateTime? timestamp = null, bool isSnip = false)
    {
        var root = string.IsNullOrWhiteSpace(rootFolder) ? DefaultOutputFolder() : rootFolder.Trim();
        var safeGame = SanitizeName(gameName);
        var ts = (timestamp ?? DateTime.Now).ToString("yyyy-MM-dd_HH-mm-ss");
        var suffix = isReplay ? "_Replay_" : isSnip ? "_Snip_" : "_";
        var fileName = $"{safeGame}{suffix}{ts}.mp4";
        return FileHelper.SafeCombine(root, Path.Combine(safeGame, fileName))
            ?? Path.Combine(root, fileName);
    }

    /// <summary>
    /// Builds a safe output .png path under <paramref name="picturesRootFolder"/> (default: Pictures\RHI Pictures),
    /// inside a per-game subfolder when <paramref name="perGame"/> is true.
    /// </summary>
    public static string BuildScreenshotPath(string? picturesRootFolder, string? gameName, bool perGame = true, bool isSnip = false, DateTime? timestamp = null)
    {
        var dir = ResolvePicturesFolder(picturesRootFolder, gameName, perGame);
        var safeGame = SanitizeName(gameName);
        var ts = (timestamp ?? DateTime.Now).ToString("yyyy-MM-dd_HH-mm-ss");
        var fileName = isSnip ? $"{safeGame}_Snip_{ts}.png" : $"{safeGame}_{ts}.png";
        return FileHelper.SafeCombine(dir, fileName) ?? Path.Combine(dir, fileName);
    }

    public static string NormalizeScreenshotProvider(string? provider) =>
        string.Equals((provider ?? "").Trim(), ProviderRhi, StringComparison.OrdinalIgnoreCase)
            ? ProviderRhi
            : ProviderReShade;

    /// <summary>
    /// Extracts the game name prefix from a legacy RHI screenshot/snip filename
    /// (e.g. "Atomic Heart_Snip_2026-12-30_14-24-37.png" → "Atomic Heart").
    /// </summary>
    public static string ParseGameNameFromScreenshotFile(string fileName)
    {
        var stem = Path.GetFileNameWithoutExtension(fileName);
        if (string.IsNullOrWhiteSpace(stem)) return "Desktop";
        int snipIdx = stem.IndexOf("_Snip_", StringComparison.OrdinalIgnoreCase);
        if (snipIdx > 0) return SanitizeName(stem[..snipIdx]);
        // Match trailing "_YYYY-MM-DD_HH-mm-ss" (20 chars)
        if (stem.Length > 20 && stem[^20] == '_' && stem[^15] == '-' && stem[^12] == '-' && stem[^9] == '_')
            return SanitizeName(stem[..^20]);
        return "Desktop";
    }

    /// <summary>
    /// One-time migration: moves old RHI snips from <c>&lt;videosRoot&gt;\Screenshots\</c> into
    /// <c>&lt;picturesRoot&gt;\&lt;GameName&gt;\</c> (or flat when <paramref name="perGame"/> is false)
    /// and removes the empty legacy <c>Screenshots</c> subfolder.
    /// </summary>
    public static (int Moved, int Skipped) MigrateLegacyScreenshots(string? videosRootFolder, string? picturesRootFolder, bool perGame = true)
    {
        var videosRoot = string.IsNullOrWhiteSpace(videosRootFolder) ? DefaultOutputFolder() : videosRootFolder.Trim();
        var legacyDir = Path.Combine(videosRoot, "Screenshots");
        if (!Directory.Exists(legacyDir)) return (0, 0);

        var picRoot = string.IsNullOrWhiteSpace(picturesRootFolder) ? DefaultPicturesFolder() : picturesRootFolder.Trim();
        try
        {
            var fullLegacy = Path.GetFullPath(legacyDir).TrimEnd('\\', '/');
            var fullPic = Path.GetFullPath(picRoot).TrimEnd('\\', '/');
            if (string.Equals(fullLegacy, fullPic, StringComparison.OrdinalIgnoreCase)
                || fullPic.StartsWith(fullLegacy + "\\", StringComparison.OrdinalIgnoreCase))
                return (0, 0);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return (0, 0);
        }

        int moved = 0, skipped = 0;
        try
        {
            foreach (var src in Directory.EnumerateFiles(legacyDir, "*.png", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    var fileName = Path.GetFileName(src);
                    var gameName = ParseGameNameFromScreenshotFile(fileName);
                    var destDir = ResolvePicturesFolder(picRoot, gameName, perGame);
                    var dst = FileHelper.SafeCombine(destDir, fileName);
                    if (dst == null || File.Exists(dst)) { skipped++; continue; }
                    Directory.CreateDirectory(destDir);
                    try
                    {
                        File.Move(src, dst);
                    }
                    catch (IOException)
                    {
                        File.Copy(src, dst, overwrite: false);
                        File.Delete(src);
                    }
                    moved++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    CrashReporter.Log($"[CaptureProtocol.MigrateLegacyScreenshots] '{src}' — {ex.Message}");
                    skipped++;
                }
            }

            if (!Directory.EnumerateFileSystemEntries(legacyDir).Any())
                Directory.Delete(legacyDir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[CaptureProtocol.MigrateLegacyScreenshots] '{legacyDir}' — {ex.Message}");
        }
        if (moved > 0 || skipped > 0)
            CrashReporter.Log($"[CaptureProtocol.MigrateLegacyScreenshots] Moved {moved} legacy screenshot(s) to '{picRoot}' (skipped={skipped})");
        return (moved, skipped);
    }

    // A zero window handle selects full-monitor capture independently of the output folder.
    internal static (string GameName, long Hwnd) ResolveTarget(string? target, string? gameName, long gameHwnd) =>
        string.IsNullOrWhiteSpace(gameName)
            ? ("Desktop", 0L)
            : (gameName, NormalizeTarget(target) == TargetDesktop ? 0L : gameHwnd);

    public static string NormalizeMethod(string? method) =>
        Methods.FirstOrDefault(m => m.Equals(method?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? MethodAuto;

    internal static int MethodIndex(string? method) => NormalizeMethod(method) switch
    {
        MethodWgc => 1,
        MethodDxgi => 2,
        _ => 0,
    };

    public static string NormalizeTarget(string? target) =>
        string.Equals((target ?? "").Trim(), TargetDesktop, StringComparison.OrdinalIgnoreCase)
            ? TargetDesktop
            : TargetAuto;

    public static string NormalizeCorner(string? corner) => (corner ?? "").Trim().ToLowerInvariant() switch
    {
        "topleft" => CornerTopLeft,
        "topright" => CornerTopRight,
        "bottomleft" => CornerBottomLeft,
        _ => CornerBottomRight,
    };

    /// <summary>Rough RAM estimate (in MB) for an Instant Replay ring buffer at the given duration, bitrate, and optional file size cap.</summary>
    public static int EstimateReplayRamMb(int durationSeconds, int bitrateMbps, int maxFileSizeMb = 0)
    {
        if (durationSeconds <= 0 || bitrateMbps <= 0) return 0;
        // Video + ~0.5 Mbps audio + ~15% container/ring overhead
        double mbPerSec = (bitrateMbps + 0.5) / 8.0 * 1.15;
        int est = Math.Max(16, (int)Math.Ceiling(mbPerSec * durationSeconds));
        return maxFileSizeMb > 0 ? Math.Min(est, maxFileSizeMb) : est;
    }

    public static string NormalizeCodec(string? codec) => (codec ?? "").Trim().ToLowerInvariant() switch
    {
        CodecAv1 => CodecAv1,
        CodecH264 => CodecH264,
        _ => CodecHevc,
    };

    public static string NormalizeHdrMode(string? mode) => (mode ?? "").Trim().ToLowerInvariant() switch
    {
        HdrTonemap => HdrTonemap,
        HdrSdr => HdrSdr,
        _ => HdrAuto,
    };

    public static string NormalizeAudioQuality(string? quality) => (quality ?? "").Trim().ToLowerInvariant() switch
    {
        AudioAac128 => AudioAac128,
        AudioFlac => AudioFlac,
        _ => AudioAac192,
    };

    public static (string Codec, int BitrateKbps) ResolveAudioEncoding(string? quality) => NormalizeAudioQuality(quality) switch
    {
        AudioAac128 => ("aac", 128),
        AudioFlac => ("flac", 192),
        _ => ("aac", 192),
    };

    public static string NormalizeAudioChannels(string? channels) =>
        string.Equals((channels ?? "").Trim(), AudioChannelsSurround, StringComparison.OrdinalIgnoreCase)
            ? AudioChannelsSurround
            : AudioChannelsStereo;

    public static string NormalizeColorRange(string? range) =>
        string.Equals((range ?? "").Trim(), RangeFull, StringComparison.OrdinalIgnoreCase)
            ? RangeFull
            : RangeLimited;

    public static string SerializeRequest(string cmd, Action<JsonObject>? populate = null)
    {
        var obj = new JsonObject
        {
            ["v"] = ProtocolVersion,
            ["cmd"] = cmd,
        };
        populate?.Invoke(obj);
        return obj.ToJsonString();
    }
}

public sealed record CaptureCapabilities(
    string GpuVendor,
    string GpuName,
    IReadOnlyList<string> Codecs,
    bool Hdr10Supported,
    bool Av1Hdr10Supported,
    bool WgcBorderlessSupported);

public sealed record CaptureAudioDevice(
    string Id,
    string Name,
    bool IsDefault);

public sealed record CaptureStatus(
    bool Recording,
    bool ReplayArmed,
    string? RecordingPath,
    double RecordingSeconds,
    double ReplayBufferedSeconds,
    long ReplayMemoryBytes,
    bool HdrActive,
    string? ActiveCodec,
    double Fps,
    long DroppedFrames);

public sealed record CaptureStartOptions(
    long Hwnd = 0,
    int MonitorIndex = 0,
    string Codec = CaptureProtocol.CodecHevc,
    string HdrMode = CaptureProtocol.HdrAuto,
    bool FullRange = false,
    int Fps = 60,
    int MaxHeight = 0,
    int BitrateMbps = 40,
    bool IncludeCursor = false,
    bool CaptureAudio = true,
    string AudioCodec = "aac",
    int AudioBitrateKbps = 192,
    bool SurroundAudio = false,
    bool CaptureMic = false,
    string MicDeviceId = "",
    bool SeparateMicTrack = true,
    int ReplaySeconds = 60,
    int MaxMemoryMb = 1024,
    int MaxFileSizeMb = 0,
    int CropX = 0,
    int CropY = 0,
    int CropW = 0,
    int CropH = 0,
    string CaptureMethod = CaptureProtocol.MethodAuto);

public sealed record CaptureScreenshotResult(
    bool Ok,
    string? OutputPath,
    int Width,
    int Height,
    long SizeBytes,
    bool Hdr,
    string? ErrorCode,
    string? Error);

public sealed record CaptureSaveResult(
    bool Ok,
    string? OutputPath,
    double DurationSec,
    long SizeBytes,
    bool Hdr,
    long DroppedFrames,
    string? ErrorCode,
    string? Error)
{
    /// <summary>Optional session diagnostics. Replay metrics cover the entire session, including earlier clips.</summary>
    public JsonObject? Performance { get; init; }
}
