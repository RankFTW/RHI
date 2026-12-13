// ReShadeStartupBanner.cs — Settings › ReShade › Startup banner (Shown / Hidden): the text ReShade shows at the top
// of the screen when a game starts. ReShade 6.9 hides it when reshade.ini has [OVERLAY] TutorialProgress=5; 4 is
// "tutorial finished" (what RHI's templates write), 0-3 are tutorial steps. Older versions still show the banner with 5.
using System.Text.RegularExpressions;

namespace RenoDXCommander.Services;

public static class ReShadeStartupBanner
{
    private const string Key = "TutorialProgress";
    internal const int TutorialDone = 4;
    internal const int BannerHidden = 5;

    private static readonly Regex SectionLine = new(@"^[ \t]*\[(?<name>[^\]\r\n]+)\][ \t]*\r?$", RegexOptions.Multiline | RegexOptions.CultureInvariant);
    private static readonly Regex KeyLine = new(@"^(?<key>[ \t]*TutorialProgress[ \t]*=)(?<value>[^\r\n]*)", RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// The ini text with the banner hidden or shown. Shown only undoes a hidden banner: a tutorial someone is
    /// part way through is left alone. Everything else in the file stays as it is.
    /// </summary>
    public static string SetInText(string text, bool hidden)
    {
        Match? overlay = null, next = null;
        foreach (Match m in SectionLine.Matches(text))
        {
            if (overlay != null) { next = m; break; }
            if (m.Groups["name"].Value.Trim().Equals("OVERLAY", StringComparison.OrdinalIgnoreCase)) overlay = m;
        }
        var eol = text.Contains("\r\n") || !text.Contains('\n') ? "\r\n" : "\n";
        if (overlay == null)
        {
            if (!hidden) return text;
            var gap = text.Length == 0 ? "" : text.EndsWith('\n') ? eol : eol + eol;
            return $"{text}{gap}[OVERLAY]{eol}{Key}={BannerHidden}{eol}";
        }

        int start = overlay.Index + overlay.Length, end = next?.Index ?? text.Length;
        var key = KeyLine.Match(text, start, end - start);
        if (key.Success)
        {
            var value = key.Groups["value"];
            bool isHidden = int.TryParse(value.Value.Trim(), out var v) && v >= BannerHidden;
            if (isHidden == hidden) return text;
            return text[..value.Index] + (hidden ? BannerHidden : TutorialDone) + text[(value.Index + value.Length)..];
        }
        if (!hidden) return text;
        // Right under the section line
        var header = text[..start].TrimEnd('\r');
        return $"{header}{eol}{Key}={BannerHidden}{text[header.Length..]}";
    }
}

public partial class AuxInstallService
{
    /// <summary>True = hide ReShade's startup banner in every game (Settings › ReShade). Set at startup.</summary>
    public static Func<bool>? StartupBannerHiddenResolver { get; set; }

    /// <summary>After a template write. The templates show the banner, so there's only something to do when it's hidden.</summary>
    internal static void ApplyStartupBannerToGame(string gameDir)
    {
        if (StartupBannerHiddenResolver?.Invoke() == true) WriteStartupBanner(gameDir, hidden: true);
    }

    /// <summary>Writes the setting into reshade.ini and ReShadeN.ini in <paramref name="gameDir"/> (never presets). Returns files changed.</summary>
    public static int WriteStartupBanner(string gameDir, bool hidden)
    {
        int changed = 0;
        foreach (var ini in ReShadeConfigFiles(gameDir))
        {
            try
            {
                var text = File.ReadAllText(ini);
                var updated = ReShadeStartupBanner.SetInText(text, hidden);
                if (updated == text) continue;
                File.WriteAllText(ini, updated);
                changed++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                CrashReporter.Log($"[AuxInstallService.WriteStartupBanner] Failed for '{ini}' — {ex.Message}");
            }
        }
        if (changed > 0)
            CrashReporter.Log($"[AuxInstallService.WriteStartupBanner] Startup banner {(hidden ? "hidden" : "shown")} in {changed} file(s) in '{gameDir}'");
        return changed;
    }
}
