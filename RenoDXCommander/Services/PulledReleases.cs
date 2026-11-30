// PulledReleases.cs -- update checks never move a component to an older release on their own.
// When an author pulls a release (deletes it, or turns it into a pre-release), GitHub's "latest" goes back to the
// one before; comparing with "different" then "updated" games to the older build (FrameWarp 2.5.0 -> 2.4.0,
// 29 Nov 2026). Each update check asks Holds(component, current, latest) before treating latest as an update:
// when latest is older, the component stays where it is and the pull is listed in Component Updates
// (UpdateLogWindow) with Roll back / Keep. Roll back lets the next check go to the older release (MainViewModel
// runs the periodic update pass straight away); Keep hides the notice until the author's latest changes.
// Decisions persist in %LocalAppData%\RHI\pulled_releases.json. User decision 30 Nov 2026: ask first, all components.

using System.Text.Json;

namespace RenoDXCommander.Services;

/// <summary>A release the author pulled: <see cref="Current"/> is what RHI has, <see cref="Latest"/> the older one GitHub now calls latest.</summary>
internal sealed record PulledRelease(string Component, string Current, string Latest, DateTime DetectedUtc);

internal static class PulledReleases
{
    private sealed class Decision
    {
        public string Kind { get; set; } = "";     // "RollBack" | "Keep"
        public string Current { get; set; } = "";
        public string Latest { get; set; } = "";
    }

    private static readonly object Gate = new();
    private static readonly Dictionary<string, PulledRelease> ActiveByName = new(StringComparer.OrdinalIgnoreCase);
    private static Dictionary<string, Decision>? _decisions;

    /// <summary>Where decisions are saved; null keeps them in memory only (tests).</summary>
    internal static string? StorePath { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RHI", "pulled_releases.json");

    /// <summary>The list changed (a pull found, rolled back, kept or gone). Raised outside the lock, any thread.</summary>
    public static event Action? Changed;

    /// <summary>A pull RHI hasn't told the user about yet (for a status bar notice). Any thread.</summary>
    public static event Action<PulledRelease>? Detected;

    /// <summary>The user chose Roll back: run an update pass so the older release goes in. Any thread.</summary>
    public static event Action<PulledRelease>? RollBackRequested;

    /// <summary>Pulls waiting for the user's answer, newest first.</summary>
    public static IReadOnlyList<PulledRelease> Active
    {
        get { lock (Gate) return ActiveByName.Values.OrderByDescending(p => p.DetectedUtc).ToList(); }
    }

    /// <summary>
    /// True when the update check must NOT move <paramref name="component"/> from <paramref name="current"/> to
    /// <paramref name="latest"/>: latest is older and the user hasn't chosen Roll back to it. Cheap; safe to call
    /// from a HasUpdate getter. Unknown order (hashes, dates vs versions) never holds.
    /// </summary>
    public static bool Holds(string component, string? current, string? latest)
    {
        if (string.IsNullOrWhiteSpace(current) || string.IsNullOrWhiteSpace(latest)) return false;
        current = current.Trim();
        latest = latest.Trim();
        bool older = ReleaseVersions.IsOlder(latest, current);
        PulledRelease? found = null;
        bool changed = false;
        lock (Gate)
        {
            var decisions = LoadLocked();
            if (!older)
            {
                // Latest caught up or moved on: any notice or decision for this component is finished
                changed = ActiveByName.Remove(component);
                if (decisions.Remove(component)) { SaveLocked(); changed = true; }
            }
            else if (decisions.TryGetValue(component, out var d)
                     && d.Latest.Equals(latest, StringComparison.OrdinalIgnoreCase)
                     && d.Current.Equals(current, StringComparison.OrdinalIgnoreCase))
            {
                if (d.Kind == "RollBack") return false;   // the user asked for the older release
                return true;                              // Keep: stay, no notice
            }
            else if (!ActiveByName.TryGetValue(component, out var a)
                     || !a.Latest.Equals(latest, StringComparison.OrdinalIgnoreCase)
                     || !a.Current.Equals(current, StringComparison.OrdinalIgnoreCase))
            {
                found = new PulledRelease(component, current, latest, DateTime.UtcNow);
                ActiveByName[component] = found;
                changed = true;
            }
        }
        if (found != null)
        {
            CrashReporter.Log($"[PulledReleases] {component}: the author's latest is {latest}, older than {current} — staying on {current} until the user decides");
            Raise(() => Detected?.Invoke(found));
        }
        if (changed) Raise(() => Changed?.Invoke());
        return older;
    }

    /// <summary>The user chose Roll back: the next update check goes to the author's latest.</summary>
    public static void RollBack(string component) => Decide(component, "RollBack");

    /// <summary>The user chose Keep: stay on the current release, no notice until the author's latest changes.</summary>
    public static void Keep(string component) => Decide(component, "Keep");

    private static void Decide(string component, string kind)
    {
        PulledRelease? p;
        lock (Gate)
        {
            if (!ActiveByName.Remove(component, out p)) return;
            LoadLocked()[component] = new Decision { Kind = kind, Current = p.Current, Latest = p.Latest };
            SaveLocked();
        }
        CrashReporter.Log($"[PulledReleases] {component}: {kind} ({p.Current} → {p.Latest})");
        Raise(() => Changed?.Invoke());
        if (kind == "RollBack") Raise(() => RollBackRequested?.Invoke(p));
    }

    private static void Raise(Action a)
    {
        try { a(); }
        catch (Exception ex) { CrashReporter.Log($"[PulledReleases] Event handler failed — {ex.Message}"); }
    }

    private static Dictionary<string, Decision> LoadLocked()
    {
        if (_decisions != null) return _decisions;
        _decisions = new Dictionary<string, Decision>(StringComparer.OrdinalIgnoreCase);
        var path = StorePath;
        if (path == null || !File.Exists(path)) return _decisions;
        try
        {
            var loaded = JsonSerializer.Deserialize<Dictionary<string, Decision>>(File.ReadAllText(path));
            if (loaded != null)
                foreach (var (k, v) in loaded) _decisions[k] = v;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[PulledReleases] Couldn't read {path} — {ex.Message}");
        }
        return _decisions;
    }

    private static void SaveLocked()
    {
        var path = StorePath;
        if (path == null || _decisions == null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_decisions));
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[PulledReleases] Couldn't save {path} — {ex.Message}");
        }
    }

    /// <summary>Tests: forget everything (memory only).</summary>
    internal static void ResetForTests()
    {
        lock (Gate) { ActiveByName.Clear(); _decisions = null; }
        StorePath = null;
    }
}
