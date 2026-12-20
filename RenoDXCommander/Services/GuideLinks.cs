// GuideLinks.cs — where Help > Guide goes: the Detailed Guide in RHI's language when someone has translated it.

namespace RenoDXCommander.Services;

internal static class GuideLinks
{
    private const string DocsUrl = "https://github.com/RankFTW/RHI/blob/main/docs/";

    /// <summary>Languages with a translated guide in docs/guide/&lt;code&gt;.md (a test compares this with the folder).</summary>
    internal static readonly IReadOnlyList<string> Translated = ["fr"];

    /// <summary>The guide for a language code; the English one when there's no translation.</summary>
    internal static string UrlFor(string language)
    {
        var code = Translated.FirstOrDefault(c => c.Equals(language, StringComparison.OrdinalIgnoreCase));
        return DocsUrl + (code == null ? "DETAILED_GUIDE.md" : $"guide/{code}.md");
    }
}
