using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using RenoDXCommander.Models;
using RHI.ManifestEditor.Json;

namespace RHI.ManifestEditor.Services;

internal static class ModCatalogue
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static RecommendedMod Read(JsonDoc doc, JNode node) =>
        JsonSerializer.Deserialize<RecommendedMod>(doc.Raw(node), Options)
            ?? throw new JsonException("Expected a mod object.");

    public static List<Issue> Check(JsonDoc doc)
    {
        List<Issue> issues = [];
        if (doc.Root.Members == null)
            return [new(Severity.Error, "Expected a JSON object keyed by game name.")];
        var duplicates = new List<string>();
        JsonParser.Parse(doc.Text, duplicates);
        foreach (var key in duplicates) issues.Add(new(Severity.Error, $"Duplicate key {key}."));
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in doc.Root.Members)
        {
            var game = entry.Key;
            if (string.IsNullOrWhiteSpace(game) || !names.Add(Checks.NormalizeKey(game)))
                issues.Add(new(Severity.Error, $"Missing or duplicate game name \"{game}\"."));
            if (entry.Value.Items == null)
            {
                issues.Add(new(Severity.Error, $"{game} needs a list of mods."));
                continue;
            }
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in entry.Value.Items)
            {
                try
                {
                    var mod = Read(doc, item);
                    if (mod.Validate() is string error)
                        issues.Add(new(Severity.Error, $"{game} / {mod.Name} — {error}", game));
                    else if (!ids.Add(mod.Id))
                        issues.Add(new(Severity.Error, $"{game} has two mods with ID {mod.Id}.", game));
                }
                catch (JsonException ex)
                {
                    issues.Add(new(Severity.Error, $"{game} — {ex.Message}", game));
                }
            }
        }
        return issues;
    }

    public static void Write(JsonDoc doc, string game, int? index, RecommendedMod mod)
    {
        var node = JsonSerializer.SerializeToNode(mod, Options)!.AsObject();
        var defaults = JsonSerializer.SerializeToNode(new RecommendedMod(), Options)!.AsObject();
        foreach (var (key, value) in defaults)
            if (key != "source" && JsonNode.DeepEquals(node[key], value)) node.Remove(key);
        doc.EditItem(game, index, node);
    }
}
