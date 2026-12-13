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
    public void Manifest_LoadsAndNormalizes()
    {
        var m = JsonSerializer.Deserialize<RemoteManifest>(ReadRepoFile("manifest.json"), ManifestService.JsonOptions)!;
        ManifestService.Normalize(m); // throws on names that differ only by case

        Assert.True(m.Version > 0);
        Assert.NotEmpty(m.Blacklist!);
        Assert.NotEmpty(m.WikiNameOverrides!);
        Assert.NotEmpty(m.GameNotes!);
        Assert.NotEmpty(m.Languages!);
    }

    [Fact]
    public void Manifest_HasNoFieldsRhiDoesntKnow() =>
        LoadStrict<RemoteManifest>(ReadRepoFile("manifest.json"), ManifestService.JsonOptions);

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
