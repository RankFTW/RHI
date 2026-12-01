// DisplayLayoutStore.cs -- display layouts saved in Settings › Display › Display layouts, kept in
// %LocalAppData%\RHI\display_layouts.json (their raw Windows data is too big for the settings file). Written straight
// away on save / rename / delete. Thread-safe.
using System.Text.Json;

namespace RenoDXCommander.Services;

public sealed class DisplayLayoutStore
{
    public static DisplayLayoutStore Default { get; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RHI", "display_layouts.json"));

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string _path;
    private readonly object _lock = new();
    private List<SavedDisplayLayout>? _layouts;

    public DisplayLayoutStore(string path) => _path = path;

    /// <summary>Saved layouts, in the order they were saved.</summary>
    public IReadOnlyList<SavedDisplayLayout> GetAll()
    {
        lock (_lock) return Load().ToList();
    }

    public SavedDisplayLayout? Get(string id)
    {
        lock (_lock) return Load().FirstOrDefault(l => l.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
    }

    public SavedDisplayLayout Add(string name, DisplayLayoutSnapshot layout)
    {
        var saved = new SavedDisplayLayout { Name = name.Trim(), Layout = layout };
        lock (_lock)
        {
            var list = Load();
            while (list.Any(l => l.Id == saved.Id)) saved.Id = Guid.NewGuid().ToString("N")[..8];
            list.Add(saved);
            Save();
        }
        return saved;
    }

    public void Rename(string id, string name)
    {
        lock (_lock)
        {
            var l = Load().FirstOrDefault(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (l == null || string.IsNullOrWhiteSpace(name)) return;
            l.Name = name.Trim();
            Save();
        }
    }

    public void Delete(string id)
    {
        lock (_lock) { if (Load().RemoveAll(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) > 0) Save(); }
    }

    private List<SavedDisplayLayout> Load()
    {
        if (_layouts != null) return _layouts;
        _layouts = new();
        try
        {
            if (File.Exists(_path))
                _layouts = JsonSerializer.Deserialize<List<SavedDisplayLayout>>(File.ReadAllText(_path)) ?? new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            CrashReporter.Log($"[DisplayLayoutStore.Load] Couldn't read '{_path}' — {ex.Message}");
        }
        return _layouts;
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_layouts ?? new(), JsonOptions));
            File.Move(tmp, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[DisplayLayoutStore.Save] Couldn't write '{_path}' — {ex.Message}");
        }
    }
}
