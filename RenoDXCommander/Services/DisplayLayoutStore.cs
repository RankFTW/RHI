// DisplayLayoutStore.cs -- display layouts saved in Settings › Display › Display layouts, kept in
// %LocalAppData%\RHI\display_layouts.json (their raw Windows data is too big for the settings file). Written straight
// away on save / rename / delete. Thread-safe.

namespace RenoDXCommander.Services;

public sealed class DisplayLayoutStore
{
    public static DisplayLayoutStore Default { get; } = new(RhiPaths.Combine("display_layouts.json"));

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

    /// <summary>The saved list. While the file can't be read it's empty and not remembered, so the next call tries again.</summary>
    private List<SavedDisplayLayout> Load()
    {
        if (_layouts != null) return _layouts;
        var list = SafeJsonFile.ReadList<SavedDisplayLayout>(_path, out var status);
        if (status != SafeJsonFile.LoadStatus.Unreadable) _layouts = list;
        return list;
    }

    private void Save()
    {
        if (_layouts == null) return; // the file couldn't be read: leave it alone
        SafeJsonFile.Write(_path, _layouts, "DisplayLayoutStore.Save", SafeJsonFile.Indented);
    }
}
