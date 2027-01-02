using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>
/// Loads the repo's own manifest.json and dlss_manifest.json the way RHI does. If RHI can't read a pushed
/// manifest it silently keeps using its cached copy, so a mistake has to be caught here.
/// Fields RHI doesn't know fail too (a misspelled name does nothing in the app); names starting with "_" are comments.
/// </summary>
public class RealManifestTests
{
    [Fact]
    public void RecommendedMods_Loads() => RecommendedModsService.Parse(ReadRepoFile("recommended-mods.json"));

    [Theory]
    [InlineData("manifest.json")]
    [InlineData("manifest-v2.json")]
    public void Manifest_LoadsAndNormalizes(string fileName)
    {
        var m = JsonSerializer.Deserialize<RemoteManifest>(ReadRepoFile(fileName), ManifestService.JsonOptions)!;
        ManifestService.Normalize(m); // throws on names that differ only by case

        Assert.True(m.Version > 0);
        Assert.NotEmpty(m.Blacklist!);
        Assert.NotEmpty(m.WikiNameOverrides!);
        Assert.NotEmpty(m.GameNotes!);
        Assert.NotEmpty(m.Languages!);
    }

    [Theory]
    [InlineData("manifest.json")]
    [InlineData("manifest-v2.json")]
    public void Manifest_HasNoFieldsRhiDoesntKnow(string fileName) =>
        LoadStrict<RemoteManifest>(ReadRepoFile(fileName), ManifestService.JsonOptions);

    [Fact]
    public void DlssManifest_LoadsWithUsableEntries()
    {
        var m = LoadStrict<DlssManifestData>(ReadRepoFile("dlss_manifest.json"), DlssStreamlineService.s_caseInsensitiveJson);
        var required = new[] { ("dlss", m.Dlss), ("dlssd", m.Dlssd), ("dlssg", m.Dlssg), ("dlssnr", m.Dlssnr), ("streamline", m.Streamline) };
        foreach (var (name, list) in required)
            Assert.True(list is { Count: > 0 }, $"{name} is missing or empty");

        var optional = new[] { ("dlssDev", m.DlssDev), ("dlssdDev", m.DlssdDev), ("dlssgDev", m.DlssgDev), ("dlssnrDev", m.DlssnrDev), ("streamlineDev", m.StreamlineDev) };
        foreach (var (name, list) in required.Concat(optional))
        {
            foreach (var e in list ?? new())
            {
                Assert.False(string.IsNullOrWhiteSpace(e.Version), $"{name}: entry without a version ({e.Url})");
                Assert.True(Uri.TryCreate(e.Url, UriKind.Absolute, out var u) && u.Scheme == "https", $"{name} {e.Version}: bad URL '{e.Url}'");
            }
            var twice = (list ?? new()).GroupBy(e => e.Version).Where(g => g.Count() > 1).Select(g => g.Key);
            Assert.True(!twice.Any(), $"{name}: listed twice: {string.Join(", ", twice)}");
        }
    }

    [Theory] // the checks above do catch these
    [InlineData("""{ "dxvkBlacklst": ["Game"] }""", "dxvkBlacklst")]                       // misspelled field
    [InlineData("""{ "gameNotes": { "Game": { "note": "x" } } }""", "note")]               // misspelled field inside an entry
    [InlineData("""{ "blacklist": "Game" }""", "blacklist")]                               // text instead of a list
    [InlineData("""{ "steamAppIdOverrides": { "Game": "abc" } }""", "steamAppIdOverrides")] // text instead of a number
    public void Mistakes_AreCaught_AndNamed(string json, string expectedInMessage)
    {
        var ex = Assert.Throws<JsonException>(() => LoadStrict<RemoteManifest>(json, ManifestService.JsonOptions));
        Assert.Contains(expectedInMessage, ex.Message);
    }

    [Fact]
    public void CommentFields_AreAllowed() =>
        LoadStrict<RemoteManifest>("""{ "_comment": "x", "gameNotes": { "Game": { "_why": "y", "notes": "z" } } }""", ManifestService.JsonOptions);

    [Theory]
    [InlineData("Assassin's Creed® Origins", "Assassin's Creed Origins")]
    [InlineData("WILD HEARTS™", "wild hearts")]
    [InlineData("Dragon Quest VII Reimagined", "DRAGON QUEST VII Reimagined")]
    [InlineData("Baldur’s Gate 3", "Baldur's Gate 3")]
    [InlineData("Alfred Hitchcock – Vertigo", "Alfred Hitchcock - Vertigo")]
    public void ManifestKeyComparer_FoldsTrademarksPunctuationAndCase(string a, string b)
    {
        var cmp = ManifestService.ManifestKeyComparer.Instance;
        Assert.True(cmp.Equals(a, b));
        Assert.Equal(cmp.GetHashCode(a), cmp.GetHashCode(b));
    }

    private static T LoadStrict<T>(string json, JsonSerializerOptions appOptions)
    {
        var node = JsonNode.Parse(json)!;
        RemoveComments(node);
        return node.Deserialize<T>(new JsonSerializerOptions(appOptions) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow })!;
    }

    private static void RemoveComments(JsonNode? node)
    {
        if (node is JsonObject obj)
        {
            foreach (var key in obj.Select(p => p.Key).Where(k => k.StartsWith('_')).ToList()) obj.Remove(key);
            foreach (var (_, value) in obj) RemoveComments(value);
        }
        else if (node is JsonArray array)
            foreach (var value in array) RemoveComments(value);
    }

    private static string ReadRepoFile(string name)
    {
        var dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "RenoDXCommander", "RenoDXCommander.csproj"))) dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine(dir!, name));
    }
}
