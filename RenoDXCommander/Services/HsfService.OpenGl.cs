// HsfService.OpenGl.cs: which HSF builds run in OpenGL games. HSF 0.12 and older don't; the first release after it does
// (experimental: ReShade as opengl32.dll, 32-bit and 64-bit, windowed or borderless). The add-on file itself is asked,
// because test builds have no useful version number. The newest release's number is only used before it's downloaded.

namespace RenoDXCommander.Services;

public partial class HsfService
{
    /// <summary>The last HSF release without OpenGL support.</summary>
    private static readonly Version LastReleaseWithoutOpenGl = new(0, 12);

    /// <summary>The OpenGL function HSF shares its pictures through: in every add-on with the OpenGL bridge, in none without.</summary>
    private static readonly byte[] s_openGlMarker = System.Text.Encoding.ASCII.GetBytes("glImportMemoryWin32HandleEXT");

    private static readonly Dictionary<(string Path, byte[] Marker), (long Size, DateTime Time, bool Has)> s_addonTextCache = new();

    private static readonly TimeSpan OpenGlCheckInterval = TimeSpan.FromHours(1);
    private DateTime _lastOpenGlCheckUtc = DateTime.MinValue;

    /// <summary>A release with this number runs in OpenGL games (newer than 0.12).</summary>
    internal static bool ReleaseHasOpenGl(string? version)
    {
        var digits = new string((version ?? "").TakeWhile(c => char.IsDigit(c) || c == '.').ToArray()).Trim('.');
        if (!Version.TryParse(digits.Contains('.') ? digits : digits + ".0", out var v)) return false;
        // "0.12.0" is 0.12: an absent part counts as 0
        return new Version(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision))
             > new Version(LastReleaseWithoutOpenGl.Major, LastReleaseWithoutOpenGl.Minor, 0, 0);
    }

    /// <summary>The HSF add-on of this bitness in <paramref name="dir"/> (staging or a dropped test build) runs in OpenGL games.</summary>
    internal static bool FolderHasOpenGl(string dir, bool is32Bit) =>
        AddonContains(Path.Combine(dir, AddonFileFor(is32Bit)), s_openGlMarker);

    /// <summary>The release RHI has downloaded runs in OpenGL games.</summary>
    public static bool StagedHasOpenGl(bool is32Bit) => FolderHasOpenGl(StagingDir, is32Bit);

    /// <summary>RHI has, or can download, an HSF release that runs in OpenGL games.</summary>
    public bool OpenGlAvailable(bool is32Bit) => StagedHasOpenGl(is32Bit) || ReleaseHasOpenGl(LatestVersion);

    /// <summary>
    /// Looks whether a release with OpenGL support is out, at most once an hour (RHI otherwise only checks for HSF when a
    /// game uses it). True when there is one now and there wasn't before.
    /// </summary>
    public async Task<bool> CheckForOpenGlAsync(bool is32Bit)
    {
        if (OpenGlAvailable(is32Bit)) return false;
        if (DateTime.UtcNow - _lastOpenGlCheckUtc < OpenGlCheckInterval) return false;
        _lastOpenGlCheckUtc = DateTime.UtcNow;
        await CheckForUpdateAsync().ConfigureAwait(false);
        return OpenGlAvailable(is32Bit);
    }

    /// <summary>The file has this text in it. Cached by size + date.</summary>
    private static bool AddonContains(string path, byte[] marker)
    {
        try
        {
            var fi = new FileInfo(path);
            if (!fi.Exists) return false;
            var key = (path.ToLowerInvariant(), marker);
            lock (s_addonTextCache)
                if (s_addonTextCache.TryGetValue(key, out var c) && c.Size == fi.Length && c.Time == fi.LastWriteTimeUtc) return c.Has;
            bool has = File.ReadAllBytes(path).AsSpan().IndexOf(marker) >= 0;
            lock (s_addonTextCache) s_addonTextCache[key] = (fi.Length, fi.LastWriteTimeUtc, has);
            return has;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}
