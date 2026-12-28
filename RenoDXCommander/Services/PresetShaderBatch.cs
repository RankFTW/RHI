using System.Text.Json;

namespace RenoDXCommander.Services;

/// <summary>Shared only by the sequential targets of one preset deployment.</summary>
internal sealed class PresetShaderBatch(IShaderPackService service, ICrashReporter log)
{
    internal List<string> Problems { get; } = new();
    private object? _catalogue;
    private readonly Dictionary<string, string?> _inventory = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyList<string>> _files = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyList<string>> _resolved = new(StringComparer.Ordinal);

    // Read the successful destination files. A preset with the same filename may have different
    // techniques in another folder, especially after a partial deployment or a user edit.
    internal Task<IReadOnlyList<string>> ResolveAsync(string[] paths) =>
        Task.Run(async () =>
        {
            Problems.Clear();
            var effects = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var names = new List<string>();
            foreach (var path in paths)
            {
                try
                {
                    var content = File.ReadAllText(path);
                    names.Add(Path.GetFileName(path));
                    foreach (var line in content.Split('\n'))
                    {
                        var trimmed = line.Trim();
                        if (trimmed.StartsWith("Techniques=", StringComparison.OrdinalIgnoreCase)
                            || trimmed.StartsWith("Techniques =", StringComparison.OrdinalIgnoreCase))
                            effects.UnionWith(TechniquesParser.ExtractFxFiles(trimmed[(trimmed.IndexOf('=') + 1)..]));
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    Problems.Add($"{Path.GetFileName(path)}: {ex.Message}");
                    log.Log($"[PresetShaderBatch] Could not read '{path}' — {ex.Message}");
                }
            }
            if (effects.Count == 0) return (IReadOnlyList<string>)Array.Empty<string>();

            RefreshIndex();
            var missing = _inventory.Keys.Where(id => !_files.ContainsKey(id)).ToArray();
            if (missing.Length > 0)
            {
                await service.EnsurePacksAsync(missing).ConfigureAwait(false);
                RefreshIndex();
            }

            var key = string.Join('\0', names) + "\0\0" + string.Join('\0', effects);
            if (_resolved.TryGetValue(key, out var cached)) return cached;
            var (matches, unresolved) = ShaderResolver.Resolve(effects, _files);
            foreach (var file in unresolved)
                log.Log($"[PresetShaderBatch] Unresolved shader: {file}");
            Problems.AddRange(unresolved);
            if (Problems.Count > 0) return Array.Empty<string>();
            return _resolved[key] = matches.Count == 0
                ? Array.Empty<string>() : service.ExpandPackDependencies(matches).ToArray();
        });

    private void RefreshIndex()
    {
        var catalogue = service.AvailablePacks;
        if (!ReferenceEquals(_catalogue, catalogue))
        {
            _catalogue = catalogue;
            _files.Clear();
            _inventory.Clear();
            _resolved.Clear();
        }

        // Saving one game's selection can replace the settings snapshot without changing any pack.
        var settings = SettingsFile.Snapshot();
        foreach (var (id, _, _) in catalogue)
        {
            var json = settings.GetValueOrDefault($"ShaderPack_{id}_Files");
            if (_inventory.TryGetValue(id, out var previous) && previous == json) continue;
            _resolved.Clear();
            _inventory[id] = json;
            _files.Remove(id);
            if (string.IsNullOrEmpty(json)) continue;
            try
            {
                if (JsonSerializer.Deserialize<List<string>>(json) is { } files) _files[id] = files;
            }
            catch (JsonException ex)
            {
                log.Log($"[PresetShaderBatch] Invalid file list for '{id}' — {ex.Message}");
            }
        }
    }
}
