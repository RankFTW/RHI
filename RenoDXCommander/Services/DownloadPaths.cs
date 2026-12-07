namespace RenoDXCommander.Services;

/// <summary>
/// Single source of truth for all download subdirectory paths.
/// Replaces the scattered DownloadCacheDir references across services.
/// </summary>
public static class DownloadPaths
{
    public static string Root         => RhiPaths.Combine("downloads");
    public static string Shaders      => Path.Combine(Root, "shaders");
    public static string RenoDX       => Path.Combine(Root, "renodx");
    public static string FrameLimiter => Path.Combine(Root, "framelimiter");
    public static string Misc         => Path.Combine(Root, "misc");
    public static string Luma         => Path.Combine(Root, "luma");
}
