// ShaderPackService.cs — Class declaration, constructor, path constants, pack definitions, enums, and ShaderPack record

using RenoDXCommander.Models;

namespace RenoDXCommander.Services;

/// <summary>
/// Downloads, extracts and deploys HDR ReShade shader packs from multiple sources.
///
/// All packs are merged into a single shared staging tree:
///   %LocalAppData%\RenoDXCommander\reshade\Shaders\
///   %LocalAppData%\RenoDXCommander\reshade\Textures\
///
/// Each pack's extracted files are tracked individually. If a pack's cache zip is
/// deleted — or extracted files are missing from the staging folder — the pack is
/// re-downloaded and re-extracted on the next launch.
///
/// Source types:
///   GhRelease — GitHub Releases API, picks first matching asset extension
///   DirectUrl — Any static URL; versioned by ETag / Last-Modified header
/// </summary>
public partial class ShaderPackService : IShaderPackService
{
    private readonly HttpClient _http;
    private readonly IGitHubReleaseClient _releases;

    public ShaderPackService(HttpClient http, IGitHubReleaseClient releases)
    {
        _http = http;
        _releases = releases;
    }
    // ── Public path constants (used by AuxInstallService) ─────────────────────────
    public static readonly string ShadersDir = Path.Combine(AuxInstallService.RsStagingDir, "Shaders");
    public static readonly string TexturesDir = Path.Combine(AuxInstallService.RsStagingDir, "Textures");

    // User-defined custom shaders — placed by the user, never auto-downloaded
    public const string CustomShaderSentinel = "__custom__";
    /// <summary>Virtual pack ID for individual custom shader file selection in the picker.</summary>
    public const string CustomFilePackId = "__custom_files__";
    public static readonly string CustomDir = Path.Combine(AuxInstallService.RsStagingDir, "Custom");
    public static readonly string CustomShadersDir = Path.Combine(CustomDir, "Shaders");
    public static readonly string CustomTexturesDir = Path.Combine(CustomDir, "Textures");

    /// <summary>
    /// Returns all shader and texture files from the Custom folder as relative paths
    /// suitable for display in the picker (e.g. "Shaders/MyShader.fx", "Textures/LUT.png").
    /// Returns an empty list if the Custom folder doesn't exist or is empty.
    /// </summary>
    public static IReadOnlyList<string> GetCustomPackFiles()
    {
        var files = new List<string>();
        try
        {
            if (Directory.Exists(CustomShadersDir))
                foreach (var f in Directory.EnumerateFiles(CustomShadersDir, "*", SearchOption.AllDirectories))
                    files.Add(Path.Combine("Shaders", Path.GetRelativePath(CustomShadersDir, f)));
            if (Directory.Exists(CustomTexturesDir))
                foreach (var f in Directory.EnumerateFiles(CustomTexturesDir, "*", SearchOption.AllDirectories))
                    files.Add(Path.Combine("Textures", Path.GetRelativePath(CustomTexturesDir, f)));
        }
        catch (Exception ex) { CrashReporter.Log($"[ShaderPackService.GetCustomPackFiles] Failed — {ex.Message}"); }
        return files;
    }

    /// <summary>Returns true when the Custom shader folder contains at least one file.</summary>
    public static bool CustomPackHasFiles() => GetCustomPackFiles().Count > 0;

    /// <summary>Virtual folder name used for root-level files directly inside Custom\Shaders or Custom\Textures.</summary>
    public const string CustomGeneralFolderName = "General";

    /// <summary>Returns true for the legacy whole-custom ID or any per-folder custom ID.</summary>
    public static bool IsCustomFilePackId(string packId)
        => packId.Equals(CustomFilePackId, StringComparison.OrdinalIgnoreCase)
        || packId.StartsWith(CustomFilePackId + "_", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Returns the first-level folder group for a path relative to Custom\Shaders or Custom\Textures
    /// (e.g. "MyPack\Effect.fx" -> "MyPack", "RootEffect.fx" -> "General").
    /// </summary>
    public static string GetCustomSubPathFolderName(string subRelativePath)
    {
        var normalized = subRelativePath.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
        var sepIdx = normalized.IndexOf(Path.DirectorySeparatorChar);
        return sepIdx > 0 ? normalized[..sepIdx] : CustomGeneralFolderName;
    }

    /// <summary>
    /// Returns the first-level folder group for a path returned by <see cref="GetCustomPackFiles"/>
    /// (prefixed with "Shaders\" or "Textures\").
    /// </summary>
    public static string GetCustomFolderName(string customRelativePath)
    {
        var normalized = customRelativePath.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
        var shadersPrefix = "Shaders" + Path.DirectorySeparatorChar;
        var texturesPrefix = "Textures" + Path.DirectorySeparatorChar;
        if (normalized.StartsWith(shadersPrefix, StringComparison.OrdinalIgnoreCase))
            normalized = normalized[shadersPrefix.Length..];
        else if (normalized.StartsWith(texturesPrefix, StringComparison.OrdinalIgnoreCase))
            normalized = normalized[texturesPrefix.Length..];
        return GetCustomSubPathFolderName(normalized);
    }

    /// <summary>Returns the virtual pack ID for a custom folder name (e.g. "__custom_files___MyPack").</summary>
    public static string GetCustomFolderPackId(string folderName)
        => $"{CustomFilePackId}_{folderName}";

    /// <summary>Returns true when the Custom folder (or the specific custom folder pack ID) contains at least one file.</summary>
    public static bool CustomPackHasFiles(string packId)
    {
        if (packId.Equals(CustomFilePackId, StringComparison.OrdinalIgnoreCase))
            return CustomPackHasFiles();
        if (!IsCustomFilePackId(packId))
            return false;
        return GetCustomPackFiles().Any(f =>
            GetCustomFolderPackId(GetCustomFolderName(f)).Equals(packId, StringComparison.OrdinalIgnoreCase));
    }

    public const string GameReShadeShaders = "reshade-shaders";
    public const string GameReShadeOriginal = "reshade-shaders-original";
    internal const string ManagedMarkerFileName = "Managed by RDXC.txt";
    private const string ManagedMarkerContent = "This folder is managed by RenoDXCommander. Do not edit manually.\n"
                                                  + "Deleting this file will cause RDXC to treat the folder as user-managed.";

    // ── Pack definitions ──────────────────────────────────────────────────────────

    private enum SourceKind { GhRelease, DirectUrl }

    /// <summary>
    /// UI grouping for the shader picker dialog.
    /// Essential — always deployed, shown at the top.
    /// Recommended — suggested packs shown in the second group.
    /// Custom — user-placed files, shown between Recommended and Extra.
    /// Extra — everything else.
    /// </summary>
    public enum PackCategory { Essential, Recommended, Custom, Extra }

    /// <summary>
    /// Shader files that fail to compile and should never be extracted or deployed.
    /// Matched against the filename (leaf) of each archive entry, case-insensitive.
    /// </summary>
    private static readonly HashSet<string> ExcludedShaderFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "BX_XIV_ChromakeyPlus.fx",
        "GrainSpread.fx",
        "NTSCCustom.fx",
        "NTSC_XOT.fx",
    };

    private record ShaderPack(
        string Id,           // unique key — used in settings.json and cache filenames
        string DisplayName,  // shown in progress messages and logs
        SourceKind Kind,
        string Url,          // API url (GhRelease) or direct download url (DirectUrl)
        bool IsMinimum,    // true for packs included in the Lilium/minimum set
        string? AssetExt = null,  // GhRelease: required file extension of the release asset
        string? Description = null, // short description shown in the shader picker dialog
        PackCategory Category = PackCategory.Extra, // UI grouping
        string[]? Requires = null // IDs of packs that must also be selected when this pack is enabled
    );

    // Packs in order of download. IsMinimum=true → included in Minimum mode.
    private static readonly ShaderPack[] DefaultPacks =
    {
        new(
            Id          : "Lilium",
            DisplayName : "Lilium HDR Shaders",
            Kind        : SourceKind.GhRelease,
            Url         : "https://api.github.com/repos/EndlesslyFlowering/ReShade_HDR_shaders/releases/latest",
            IsMinimum   : true,
            AssetExt    : ".7z",
            Description : "HDR tone mapping and inverse tone mapping shaders",
            Category    : PackCategory.Essential
        ),
        new(
            Id          : "CrosireMaster",
            DisplayName : "crosire reshade-shaders (master)",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/crosire/reshade-shaders/archive/refs/heads/master.zip",
            IsMinimum   : true,
            Description : "Official ReShade standard effects — full master branch",
            Category    : PackCategory.Recommended
        ),
        new(
            Id          : "CrosireLegacy",
            DisplayName : "crosire reshade-shaders (legacy)",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/crosire/reshade-shaders/archive/refs/heads/legacy.zip",
            IsMinimum   : false,
            Description : "Legacy ReShade effects (older versions removed from master)",
            Category    : PackCategory.Extra
        ),
        new(
            Id          : "PumboAutoHDR",
            DisplayName : "PumboAutoHDR",
            Kind        : SourceKind.GhRelease,
            Url         : "https://api.github.com/repos/Filoppi/PumboAutoHDR/releases/latest",
            IsMinimum   : false,
            AssetExt    : ".zip",
            Description : "Automatic HDR conversion for SDR games",
            Category    : PackCategory.Recommended
        ),
        new(
            Id          : "SmolbbsoopShaders",
            DisplayName : "smolbbsoop shaders",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/smolbbsoop/smolbbsoopshaders/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "HDR utility shaders and effects",
            Category    : PackCategory.Extra
        ),
        new(
            Id          : "MaxG2DSimpleHDR",
            DisplayName : "MaxG2D Simple HDR Shaders",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/MaxG2D/ReshadeSimpleHDRShaders/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "Simple HDR bloom, lens flare, and tone mapping",
            Category    : PackCategory.Recommended
        ),
        new(
            Id          : "ClshortfuseShaders",
            DisplayName : "clshortfuse ReShade shaders",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/clshortfuse/reshade-shaders/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "HDR and color correction shaders for RenoDX",
            Category    : PackCategory.Recommended
        ),
        new(
            Id          : "PotatoFX",
            DisplayName : "potatoFX (CreepySasquatch)",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/CreepySasquatch/potatoFX/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "Lightweight post-processing effects for low-end hardware",
            Category    : PackCategory.Extra
        ),
        new(
            Id          : "Azen",
            DisplayName : "Azen by Zenteon",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/Zenteon/Azen/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "Zenteon's casual shader collection — experimental effects",
            Requires    : new[] { "SmolbbsoopShaders" }
        ),
        new(
            Id          : "SweetFX",
            DisplayName : "SweetFX by CeeJay.dk",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/CeeJayDK/SweetFX/archive/refs/heads/master.zip",
            IsMinimum   : false,
            Description : "Classic color grading, sharpening, and bloom effects"
        ),
        new(
            Id          : "OtisFX",
            DisplayName : "OtisFX by Otis_Inf",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/FransBouma/OtisFX/archive/refs/heads/master.zip",
            IsMinimum   : false,
            Description : "Cinematic depth of field, light rays, and camera effects"
        ),
        new(
            Id          : "Depth3D",
            DisplayName : "Depth3D by BlueSkyDefender",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/BlueSkyDefender/Depth3D/archive/refs/heads/master.zip",
            IsMinimum   : false,
            Description : "Stereoscopic 3D and depth-based visual effects"
        ),
        new(
            Id          : "DaodanShaders",
            DisplayName : "reshade-shaders by Daodan",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/Daodan317081/reshade-shaders/archive/refs/heads/master.zip",
            IsMinimum   : false,
            Description : "Comic, crosshatch, and artistic style effects"
        ),
        new(
            Id          : "BrussellShaders",
            DisplayName : "Shaders by brussell",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/brussell1/Shaders/archive/refs/heads/master.zip",
            IsMinimum   : false,
            Description : "Halftone, sketch, and stylized rendering effects"
        ),
        new(
            Id          : "FubaxShaders",
            DisplayName : "fubax-shaders by Fubaxiusz",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/Fubaxiusz/fubax-shaders/archive/refs/heads/master.zip",
            IsMinimum   : false,
            Description : "VR-friendly lens distortion and chromatic aberration"
        ),
        new(
            Id          : "qUINT",
            DisplayName : "qUINT by Marty McFly",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/martymcmodding/qUINT/archive/refs/heads/master.zip",
            IsMinimum   : false,
            Description : "MXAO, ADOF, lightroom, and screen-space reflections"
        ),
        new(
            Id          : "AlucardDH",
            DisplayName : "dh-reshade-shaders by AlucardDH",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/AlucardDH/dh-reshade-shaders/archive/refs/heads/master.zip",
            IsMinimum   : false,
            Description : "Ambient occlusion, undither, and color enhancement"
        ),
        new(
            Id          : "WarpFX",
            DisplayName : "Warp-FX by Radegast",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/Radegast-FFXIV/Warp-FX/archive/refs/heads/master.zip",
            IsMinimum   : false,
            Description : "Screen warp, swirl, and distortion effects"
        ),
        new(
            Id          : "Prod80",
            DisplayName : "Color effects by prod80",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/prod80/prod80-ReShade-Repository/archive/refs/heads/master.zip",
            IsMinimum   : false,
            Description : "Professional color grading, curves, and tone tools"
        ),
        new(
            Id          : "CorgiFX",
            DisplayName : "CorgiFX by originalnicodr",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/originalnicodr/CorgiFX/archive/refs/heads/master.zip",
            IsMinimum   : false,
            Description : "Screenshot and virtual photography tools"
        ),
        new(
            Id          : "InsaneShaders",
            DisplayName : "Insane-Shaders by Lord of Lunacy",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/LordOfLunacy/Insane-Shaders/archive/refs/heads/master.zip",
            IsMinimum   : false,
            Description : "Advanced dithering, fog removal, and edge detection"
        ),
        new(
            Id          : "CobraFX",
            DisplayName : "CobraFX by SirCobra",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/LordKobra/CobraFX/archive/refs/heads/master.zip",
            IsMinimum   : false,
            Description : "Gravity, auto-focus, and real-time ray tracing effects"
        ),
        new(
            Id          : "AstrayFX",
            DisplayName : "AstrayFX by BlueSkyDefender",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/BlueSkyDefender/AstrayFX/archive/refs/heads/master.zip",
            IsMinimum   : false,
            Description : "Depth-based fog, haze, and atmospheric effects"
        ),
        new(
            Id          : "CRTRoyale",
            DisplayName : "CRT-Royale-ReShade by akgunter",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/akgunter/crt-royale-reshade/archive/refs/heads/master.zip",
            IsMinimum   : false,
            Description : "CRT monitor simulation with phosphor and scanline emulation"
        ),
        new(
            Id          : "RSRetroArch",
            DisplayName : "RSRetroArch by Matsilagi",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/Matsilagi/RSRetroArch/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "RetroArch shader ports — CRT, LCD, and retro filters"
        ),
        new(
            Id          : "VRToolkit",
            DisplayName : "VRToolkit by retroluxfilm",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/retroluxfilm/reshade-vrtoolkit/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "Sharpening and clarity tools optimized for VR headsets"
        ),
        new(
            Id          : "FGFX",
            DisplayName : "FGFX by AlexTuduran",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/AlexTuduran/FGFX/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "Film grain, multi-LUT, and cinematic post-processing"
        ),
        new(
            Id          : "CShade",
            DisplayName : "CShade by papadanku",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/papadanku/CShade/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "Optical flow, motion blur, and convolution effects"
        ),
        new(
            Id          : "iMMERSE",
            DisplayName : "iMMERSE by Marty McFly",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/martymcmodding/iMMERSE/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "Next-gen RTGI, MXAO, and anti-aliasing suite"
        ),
        new(
            Id          : "VortShaders",
            DisplayName : "vort_Shaders by vortigern11",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/vortigern11/vort_Shaders/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "Sharpening, color correction, and depth effects"
        ),
        new(
            Id          : "BXShade",
            DisplayName : "BX-Shade by BarricadeMKXX",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/liuxd17thu/BX-Shade/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "Bloom, exposure, and color enhancement effects"
        ),
        new(
            Id          : "SHADERDECK",
            DisplayName : "SHADERDECK by TreyM",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/IAmTreyM/SHADERDECK/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "Curated collection of color and lighting effects"
        ),
        new(
            Id          : "METEOR",
            DisplayName : "METEOR by Marty McFly",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/martymcmodding/METEOR/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "Advanced denoiser and image reconstruction"
        ),
        new(
            Id          : "AnnReShade",
            DisplayName : "Ann-ReShade by Anastasia Bouwsma",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/AnastasiaGals/Ann-ReShade/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "Soft bloom, color grading, and ambient light presets"
        ),
        new(
            Id          : "ZenteonFX",
            DisplayName : "ZenteonFX Shaders by Zenteon",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/Zenteon/ZenteonFX/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "Global illumination, SSR, and path tracing effects"
        ),
        new(
            Id          : "GShadeShaders",
            DisplayName : "GShade-Shaders by Marot",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/Mortalitas/GShade-Shaders/archive/refs/heads/master.zip",
            IsMinimum   : false,
            Description : "Large collection of community shaders from GShade"
        ),
        new(
            Id          : "PthoFX",
            DisplayName : "Ptho-FX by PthoEastCoast",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/PthoEastCoast/Ptho-FX/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "Cinematic color grading and film emulation"
        ),
        new(
            Id          : "Anagrama",
            DisplayName : "The Anagrama Collection by nullfractal",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/nullfrctl/reshade-shaders/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "Artistic and experimental visual effects"
        ),
        new(
            Id          : "BarbatosShaders",
            DisplayName : "reshade-shaders by Barbatos",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/BarbatosBachiko/Reshade-Shaders/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "Ambient occlusion, bloom, and color effects"
        ),
        new(
            Id          : "BFBFX",
            DisplayName : "BFBFX by yaboi BFB",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/yplebedev/BFBFX/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "Stylized and artistic post-processing effects"
        ),
        new(
            Id          : "Rendepth",
            DisplayName : "Rendepth by cybereality",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/outmode/rendepth-reshade/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "Depth-based 3D rendering and stereo effects"
        ),
        new(
            Id          : "CropAndResize",
            DisplayName : "Crop and Resize by P0NYSLAYSTATION",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/P0NYSLAYSTATION/Scaling-Shaders/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "Screen cropping, scaling, and aspect ratio tools"
        ),
        new(
            Id          : "FXShaders",
            DisplayName : "FXShaders by luluco250",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/luluco250/FXShaders/archive/refs/heads/master.zip",
            IsMinimum   : false,
            Description : "Bloom, grain, dithering, and utility shader library"
        ),
        new(
            Id          : "LumeniteFX",
            DisplayName : "LumeniteFX by Kaido",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/umar-afzaal/LumeniteFX/archive/refs/heads/mainline.zip",
            IsMinimum   : false,
            Description : "Lighting, bloom, and atmospheric glow effects"
        ),
        new(
            Id          : "NNShaders",
            DisplayName : "NN-Shaders by Sarenya",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/Sarenya/NN-Shaders/archive/refs/heads/master.zip",
            IsMinimum   : false,
            Description : "Neural network-based image processing shaders"
        ),
        new(
            Id          : "QdOledAplFixer",
            DisplayName : "QD-OLED APL Fixer by mspeedo",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/mspeedo/QD-OLED-APL-FIXER/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "HDR brightness boost to compensate for QD-OLED ABL dimming",
            Category    : PackCategory.Recommended
        ),
        new(
            Id          : "GlamaryeFX",
            DisplayName : "Glamarye Fast Effects by rj200",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/rj200/Glamarye_Fast_Effects_for_ReShade/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "Lightweight all-in-one: sharpening, AO, indirect lighting, and color correction in a single pass"
        ),
        new(
            Id          : "LumaBoost",
            DisplayName : "LumaBoost by Valadore",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/Valadore/LumaBoost/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "OLED ABL compensation — dynamically lifts midtones to counteract auto brightness limiting"
        ),
        new(
            Id          : "DLSS5Feeder",
            DisplayName : "DLSS5 Feeder shader",
            Kind        : SourceKind.DirectUrl,
            Url         : "",   // no URL — seeded from the Feeder addon zip by RHI, never downloaded
            IsMinimum   : false,
            Description : "DLSS5_Feed.fx — seeded from the Feeder addon zip by RHI. Not shown in the shader picker.",
            Category    : PackCategory.Extra
        ),
        new(
            Id          : "RenoFXHDRToolkit",
            DisplayName : "RenoFX HDR Toolkit by OopyDoopy",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/clshortfuse/renofx/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "SDR to HDR conversion, tone mapping, and color grading for games without a RenoDX mod",
            Category    : PackCategory.Recommended
        ),
        new(
            Id          : "PotatoFXHdr",
            DisplayName : "potatoFX (PotatoFury)",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/GimleLarpes/potatoFX/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "HDR-compatible ReShade shader collection"
        ),
        new(
            Id          : "JakobShades",
            DisplayName : "Shades by JakobPCoder",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/JakobPCoder/Reshade-Shades/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "Temporal anti-aliasing (TFAA) addon for non-temporal AA methods",
            Requires    : new[] { "iMMERSE" }
        ),
        new(
            Id          : "VerFX",
            DisplayName : "verfx Shaders by vertver",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/vertver/verfx/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "Faithful NTSC and composite video retro filters"
        ),
        new(
            Id          : "UniqFX",
            DisplayName : "UniqFX by dwojtasik",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/dwojtasik/UniqFX/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "Conditional UI mask, demake, depth blur (DoF), and fake bump mapping"
        ),
        new(
            Id          : "NiceGuyShaders",
            DisplayName : "NiceGuy-Shaders by mj-ehsan",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/mj-ehsan/NiceGuy-Shaders/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "NiceGuy Lighting (GI/AO), lamps, screen-space reflections, and color tools"
        ),
        new(
            Id          : "MLUT",
            DisplayName : "MLUT by TheGordinho",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/TheGordinho/MLUT/archive/refs/heads/master.zip",
            IsMinimum   : false,
            Description : "Large collection of Multi-LUT / Super Look Up Tables for color grading"
        ),
        new(
            Id          : "ZNFX",
            DisplayName : "ZN_FX by Zenteon",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/Zenteon/ZN_FX/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "Zentient ReShade shaders — GI, damped ray tracing, and local contrast"
        ),
        new(
            Id          : "QuarkFX",
            DisplayName : "QuarkFX by Zenteon",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/Zenteon/QuarkFX/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "Fast global illumination, continuity, and lighting shaders"
        ),
        new(
            Id          : "LordbeanShaders",
            DisplayName : "reshade-shaders by lordbean",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/lordbean-git/reshade-shaders/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "Quality-focused shaders including ASSMAA, motion blur, and retro effects"
        ),
        new(
            Id          : "GaramondShaders",
            DisplayName : "ReShade-shaders by garamond13",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/garamond13/ReShade-shaders/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "AMD FidelityFX CAS/RCAS/LFGA and general-purpose post-processing"
        ),
        new(
            Id          : "HybredShaders",
            DisplayName : "Hybred-Shaders by xHybred",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/xHybred/Hybred-Shaders/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "Asymmetric sampling AA, edge sharpening, and micro-grain shaders"
        ),
        new(
            Id          : "OccultBox",
            DisplayName : "Occult-Box by dastardlyrat",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/dastardlyrat/Occult-Box/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "Catalog of color correction, stylized lighting, depth diagnostics, and screen-space effects"
        ),
        new(
            Id          : "LXAA",
            DisplayName : "LXAA Anti-Aliasing by grebord",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/grebord/LXAA-Antialiasing-Shader/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "Lightweight anti-aliasing based on Timothy Lottes' Console FXAA v3"
        ),
        new(
            Id          : "RCAS",
            DisplayName : "RCAS by RdenBlaauwen",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/RdenBlaauwen/RCAS-for-ReShade/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "Standalone AMD FidelityFX Robust Contrast Adaptive Sharpening"
        ),
        new(
            Id          : "PSMAA",
            DisplayName : "PSMAA by RdenBlaauwen",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/RdenBlaauwen/PSMAA/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "Progressive Subpixel Morphological Anti-Aliasing (enhanced SMAA 1x)"
        ),
        new(
            Id          : "CRTStandalone",
            DisplayName : "CRT-Standalone by artzox",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/artzox/CRT-Standalone/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "All-in-one CRT simulation combining CRT-Royale, Guest Advanced, Sony Megatron, HDR, and BFI"
        ),
        new(
            Id          : "SonyMegatron",
            DisplayName : "Sony Megatron CRT by MajorPainTheCactus",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/MajorPainTheCactus/SonyMegatron-ReShade/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "HDR Sony Megatron CRT monitor shader ported from RetroArch"
        ),
        new(
            Id          : "Bandither",
            DisplayName : "Bandither by Immorpher",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/Immorpher/Bandither/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "90s-style non-linear color banding and dithering (PS1, Saturn, N64, Voodoo)"
        ),
        new(
            Id          : "CRTDusha",
            DisplayName : "CRT-Dusha by Riskdiver",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/Riskdiver/CRT-Dusha/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "Motion-clarity CRT simulation with Fibonacci phosphor decay, extended BFI, and scanlines"
        ),
        new(
            Id          : "AuthenticGBC",
            DisplayName : "Authentic GBC by PointSampler",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/PointSampler/ReShade-AuthenticGBC/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "Authentic Game Boy Color LCD shader port for ReShade"
        ),
        new(
            Id          : "ReshadeXhair",
            DisplayName : "reshade-xhair by notpeelz",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/notpeelz/reshade-xhair/archive/refs/heads/master.zip",
            IsMinimum   : false,
            Description : "Customizable fullscreen-compatible crosshair overlay shader"
        ),
        new(
            Id          : "BurnInDim",
            DisplayName : "BurnInDim by XgarhontX",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/XgarhontX/BurnInDim/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "OLED burn-in mitigation shader that dims static pixels"
        ),
        new(
            Id          : "AccessibilityShaders",
            DisplayName : "Accessibility Shaders by mertyn",
            Kind        : SourceKind.DirectUrl,
            Url         : "https://github.com/mertyn/reshade-accessibility-shaders/archive/refs/heads/main.zip",
            IsMinimum   : false,
            Description : "Visual accessibility post-processing shaders for 3D games"
        ),
    };

    // Active packs — starts as DefaultPacks, may be overridden by manifest
    private ShaderPack[] _packs = DefaultPacks;
    private string[] _manifestPackIds = Array.Empty<string>();

    // ── AvailablePacks ───────────────────────────────────────────────────────────

    /// <summary>
    /// Exposes pack metadata for the picker UI — returns every known pack's Id and DisplayName.
    /// </summary>
    public IReadOnlyList<(string Id, string DisplayName, PackCategory Category)> AvailablePacks { get; private set; } =
        DefaultPacks.OrderBy(p => p.Category).ThenBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
             .Select(p => (p.Id, p.DisplayName, p.Category)).ToList().AsReadOnly();

    /// <summary>
    /// Returns the short description for a pack, or null if none is set.
    /// </summary>
    public string? GetPackDescription(string packId) =>
        _packs.FirstOrDefault(p => p.Id == packId)?.Description;

    /// <summary>
    /// Returns the repository webpage URL (GitHub / GitLab) for a pack, or null if none can be derived.
    /// </summary>
    public string? GetPackRepoUrl(string packId) =>
        DeriveRepoUrl(_packs.FirstOrDefault(p => p.Id == packId)?.Url);

    /// <summary>
    /// Derives a browsable repository URL from a pack's download or GitHub Releases API URL.
    /// </summary>
    internal static string? DeriveRepoUrl(string? downloadUrl)
    {
        if (string.IsNullOrWhiteSpace(downloadUrl)
            || !Uri.TryCreate(downloadUrl, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps)
            return null;

        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);

        if (uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) && segments.Length >= 2)
            return $"https://github.com/{segments[0]}/{segments[1]}";

        if (uri.Host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase)
            && segments.Length >= 3
            && segments[0].Equals("repos", StringComparison.OrdinalIgnoreCase))
            return $"https://github.com/{segments[1]}/{segments[2]}";

        if (uri.Host.Equals("gitlab.com", StringComparison.OrdinalIgnoreCase) && segments.Length >= 2)
        {
            var dashIdx = Array.IndexOf(segments, "-");
            var repoSegments = dashIdx >= 2 ? segments[..dashIdx] : segments[..2];
            return $"https://gitlab.com/{string.Join("/", repoSegments)}";
        }

        return null;
    }

    /// <summary>
    /// Returns the IDs of packs that the given pack requires (dependencies).
    /// </summary>
    public string[] GetRequiredPacks(string packId) =>
        _packs.FirstOrDefault(p => p.Id == packId)?.Requires ?? Array.Empty<string>();

    // ── Manifest overrides ────────────────────────────────────────────────────────

    /// <summary>
    /// Merges remote manifest shader pack overrides into the active pack list.
    /// Starts from DefaultPacks, applies additions/modifications/removals, then
    /// rebuilds the AvailablePacks property.
    /// </summary>
    public void ApplyManifestOverrides(RemoteManifest? manifest)
    {
        if (manifest?.ShaderPacks == null || manifest.ShaderPacks.Count == 0)
        {
            _manifestPackIds = Array.Empty<string>();
            _packs = DefaultPacks;
            RebuildAvailablePacks();
            return;
        }

        var merged = new List<ShaderPack>(DefaultPacks);

        foreach (var (id, entry) in manifest.ShaderPacks)
        {
            // disabled → remove from list
            if (entry.Disabled == true)
            {
                merged.RemoveAll(p => p.Id == id);
                continue;
            }

            var existingIdx = merged.FindIndex(p => p.Id == id);
            if (existingIdx >= 0)
            {
                // Override non-null fields on existing pack
                var existing = merged[existingIdx];
                merged[existingIdx] = existing with
                {
                    DisplayName = entry.DisplayName ?? existing.DisplayName,
                    Kind        = TryParseKind(entry.Kind) ?? existing.Kind,
                    Url         = entry.Url ?? existing.Url,
                    IsMinimum   = entry.IsMinimum ?? existing.IsMinimum,
                    AssetExt    = entry.AssetExt ?? existing.AssetExt,
                    Description = entry.Description ?? existing.Description,
                    Category    = TryParseCategory(entry.Category) ?? existing.Category,
                    Requires    = entry.Requires ?? existing.Requires,
                };
            }
            else
            {
                // New pack from manifest — requires at minimum a URL and kind
                if (string.IsNullOrEmpty(entry.Url) || string.IsNullOrEmpty(entry.Kind))
                    continue;

                var kind = TryParseKind(entry.Kind);
                if (kind == null) continue;

                merged.Add(new ShaderPack(
                    Id          : id,
                    DisplayName : entry.DisplayName ?? id,
                    Kind        : kind.Value,
                    Url         : entry.Url,
                    IsMinimum   : entry.IsMinimum ?? false,
                    AssetExt    : entry.AssetExt,
                    Description : entry.Description,
                    Category    : TryParseCategory(entry.Category) ?? PackCategory.Extra,
                    Requires    : entry.Requires
                ));
            }
        }

        _packs = merged.ToArray();
        // Packs the manifest added or changed. The startup update check runs before the manifest
        // is loaded, so it only sees DefaultPacks; these get their own check (EnsureManifestPacksAsync).
        _manifestPackIds = _packs.Where(p => !DefaultPacks.Contains(p)).Select(p => p.Id).ToArray();
        RebuildAvailablePacks();
    }

    private void RebuildAvailablePacks()
    {
        AvailablePacks = _packs
            .OrderBy(p => p.Category)
            .ThenBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
            .Select(p => (p.Id, p.DisplayName, p.Category))
            .ToList()
            .AsReadOnly();
    }

    private static SourceKind? TryParseKind(string? value) =>
        value switch
        {
            "GhRelease" => SourceKind.GhRelease,
            "DirectUrl" => SourceKind.DirectUrl,
            _ => null
        };

    private static PackCategory? TryParseCategory(string? value) =>
        value switch
        {
            "Essential"   => PackCategory.Essential,
            "Recommended" => PackCategory.Recommended,
            "Extra"       => PackCategory.Extra,
            _ => null
        };
}

