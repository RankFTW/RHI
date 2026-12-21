// DisplayLayoutService.cs -- which displays are on and how (duplicate / extend / one display only), for "Display layout
// on launch": RHI switches the layout before a game starts (e.g. from Duplicate, where Windows blocks HDR, to the HDR
// display only) and puts the exact layout from before back when the game closes.
//
// Choice values (per game, Settings default and display modes):
//   "Off"            don't change the layout
//   "Extend"         extend all displays (Win+P Extend)
//   "Clone"          duplicate all displays (Win+P Duplicate)
//   "Only|<path>"    only this display (its monitor device path, which stays the same across reboots)
//   "Primary|<path>" every display stays on, this one becomes the main display (moved to the desktop's top-left;
//                    issue #242: games that always open on the main display)
//   "Saved|<id>"     a layout the user saved in Settings (DisplayLayoutStore)
// Layout changes are saved to Windows' display database: a temporary layout doesn't last, because turning HDR on
// makes Windows re-apply the saved one (seen Dec 2026). A restart mid-game is covered by RHI reverting the launch
// session at its next start. Saved layouts keep adapter and monitor device paths beside the raw CCD data, because adapter LUIDs
// change on every boot; Remap() fits them to the current IDs before applying. All calls block: use Task.Run.

using System.Runtime.InteropServices;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

/// <summary>A display layout as Windows had it (raw CCD paths and modes plus what's needed to re-apply it after a reboot).</summary>
public sealed class DisplayLayoutSnapshot
{
    public string Paths { get; set; } = "";
    public string Modes { get; set; } = "";
    /// <summary>Monitor device path of each path's display.</summary>
    public List<string> PathMonitors { get; set; } = new();
    public List<string> PathTargetAdapters { get; set; } = new();
    public List<string> PathSourceAdapters { get; set; } = new();
    public List<string> ModeAdapters { get; set; } = new();
    /// <summary>"Duplicate: LG TV + DELL U2720Q", "LG TV only", ...</summary>
    public string Summary { get; set; } = "";
    /// <summary>Which displays show the same picture, e.g. "a+b|c" (positions and resolutions not included).</summary>
    public string Signature { get; set; } = "";
}

/// <summary>A layout saved in Settings › Display › Display layouts.</summary>
public sealed class SavedDisplayLayout
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "";
    public DateTime SavedUtc { get; set; } = DateTime.UtcNow;
    public DisplayLayoutSnapshot Layout { get; set; } = new();
}

/// <summary>A connected display.</summary>
public sealed record DisplayLayoutMonitor(string DevicePath, string Name, bool Active);

/// <summary>Result of a layout change. <see cref="Changed"/> = Windows' layout was changed (so it needs putting back).</summary>
public readonly record struct DisplayLayoutResult(bool Changed, string? Error)
{
    public static DisplayLayoutResult Unchanged => new(false, null);
}

public static partial class DisplayLayoutService
{
    public const string Off = "Off";
    public const string Extend = "Extend";
    public const string Clone = "Clone";
    public const string OnlyPrefix = "Only|";
    public const string PrimaryPrefix = "Primary|";
    public const string SavedPrefix = "Saved|";

    /// <summary>True when the value changes the layout (not empty / "Off").</summary>
    public static bool IsActive(string? value) =>
        !string.IsNullOrWhiteSpace(value) && !value.Equals(Off, StringComparison.OrdinalIgnoreCase);

    // ── Reading ───────────────────────────────────────────────────────────────

    /// <summary>Connected displays, on ones first. Two displays with the same name get " (2)" etc. Empty on failure.</summary>
    public static List<DisplayLayoutMonitor> GetMonitors()
    {
        var result = new List<DisplayLayoutMonitor>();
        try
        {
            var all = Query(QDC_ALL_PATHS);
            var active = Query(QDC_ONLY_ACTIVE_PATHS);
            if (all == null) return result;
            var activeTargets = new HashSet<(long, uint)>(
                (active?.Paths ?? Array.Empty<PATH_INFO>()).Select(p => (p.targetInfo.adapterId.Value, p.targetInfo.id)));
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var nameCount = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in all.Value.Paths)
            {
                if (p.targetInfo.targetAvailable == 0) continue;
                var (path, name) = TargetName(p.targetInfo.adapterId, p.targetInfo.id);
                if (path.Length == 0 || !seen.Add(path)) continue;
                if (name.Length == 0) name = "Display";
                int n = nameCount.TryGetValue(name, out var c) ? c + 1 : 1;
                nameCount[name] = n;
                result.Add(new DisplayLayoutMonitor(path, n > 1 ? $"{name} ({n})" : name,
                    activeTargets.Contains((p.targetInfo.adapterId.Value, p.targetInfo.id))));
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException)
        {
            CrashReporter.Log($"[DisplayLayoutService.GetMonitors] Failed — {ex.Message}");
        }
        return result.OrderByDescending(m => m.Active).ToList();
    }

    /// <summary>The current layout, to put back later or save. Null on failure.</summary>
    public static DisplayLayoutSnapshot? Capture()
    {
        try
        {
            var q = Query(QDC_ONLY_ACTIVE_PATHS);
            if (q == null || q.Value.Paths.Length == 0) return null;
            var (paths, modes) = q.Value;
            var adapters = new Dictionary<long, string>();
            var names = GetMonitors().ToDictionary(m => m.DevicePath, m => m.Name, StringComparer.OrdinalIgnoreCase);
            var snap = new DisplayLayoutSnapshot
            {
                Paths = Convert.ToBase64String(ToBytes(paths)),
                Modes = Convert.ToBase64String(ToBytes(modes)),
            };
            foreach (var p in paths)
            {
                snap.PathMonitors.Add(TargetName(p.targetInfo.adapterId, p.targetInfo.id).DevicePath);
                snap.PathTargetAdapters.Add(AdapterPath(p.targetInfo.adapterId, adapters));
                snap.PathSourceAdapters.Add(AdapterPath(p.sourceInfo.adapterId, adapters));
            }
            foreach (var m in modes) snap.ModeAdapters.Add(AdapterPath(m.adapterId, adapters));
            var groups = Groups(paths, snap.PathMonitors);
            snap.Signature = SignatureOf(groups);
            snap.Summary = Describe(groups.Select(g => g.Select(d => names.TryGetValue(d, out var n) ? n : "Display").ToList()).ToList());
            return snap;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException)
        {
            CrashReporter.Log($"[DisplayLayoutService.Capture] Failed — {ex.Message}");
            return null;
        }
    }

    /// <summary>Displays grouped by the picture they show (one group = duplicated displays), by monitor device path.</summary>
    private static List<List<string>> Groups(PATH_INFO[] paths, List<string> monitors) =>
        paths.Select((p, i) => (Source: (p.sourceInfo.adapterId.Value, p.sourceInfo.id), Monitor: monitors[i]))
             .GroupBy(x => x.Source)
             .Select(g => g.Select(x => x.Monitor).ToList())
             .ToList();

    internal static string SignatureOf(IEnumerable<IEnumerable<string>> groups) =>
        string.Join("|", groups.Select(g => string.Join("+", g.Select(s => s.ToLowerInvariant()).OrderBy(s => s, StringComparer.Ordinal)))
                               .OrderBy(s => s, StringComparer.Ordinal));

    /// <summary>"LG TV only", "Duplicate: A + B", "Extend: A, B", "Extend: A + B, C" (A and B duplicated).</summary>
    internal static string Describe(List<List<string>> groups)
    {
        if (groups.Count == 0) return "No displays";
        if (groups.Count == 1 && groups[0].Count == 1) return $"{groups[0][0]} only";
        if (groups.Count == 1) return "Duplicate: " + string.Join(" + ", groups[0]);
        return "Extend: " + string.Join(", ", groups.Select(g => string.Join(" + ", g)));
    }

    /// <summary>The kind of choice without the display's device path (for reports): Off / Extend / Clone / Only / Primary / Saved.</summary>
    public static string Kind(string? value)
    {
        if (!IsActive(value)) return Off;
        int bar = value!.IndexOf('|');
        return bar < 0 ? value : value[..bar];
    }

    // ── Choices ───────────────────────────────────────────────────────────────

    /// <summary>The layout choices: Extend, Duplicate, each connected display alone, each as the main display, then saved layouts.</summary>
    public static List<(string Label, string Value)> Choices(List<DisplayLayoutMonitor> monitors, IReadOnlyList<SavedDisplayLayout> saved)
    {
        var list = new List<(string, string)>();
        if (monitors.Count != 1)
        {
            list.Add((L("Extend all displays"), Extend));
            list.Add((L("Duplicate all displays"), Clone));
        }
        foreach (var m in monitors) list.Add((L("Only {0}", m.Name), OnlyPrefix + m.DevicePath));
        if (monitors.Count > 1)
            foreach (var m in monitors) list.Add((L("Main display: {0}", m.Name), PrimaryPrefix + m.DevicePath));
        foreach (var s in saved) list.Add((L("Saved: {0}", s.Name), SavedPrefix + s.Id));
        return list;
    }

    /// <summary>A value as shown to the user. Unknown displays / deleted layouts say so.</summary>
    public static string Label(string? value, List<DisplayLayoutMonitor> monitors, IReadOnlyList<SavedDisplayLayout> saved)
    {
        if (!IsActive(value)) return L("Don't change");
        if (value!.Equals(Extend, StringComparison.OrdinalIgnoreCase)) return L("Extend all displays");
        if (value.Equals(Clone, StringComparison.OrdinalIgnoreCase)) return L("Duplicate all displays");
        if (value.StartsWith(OnlyPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var path = value[OnlyPrefix.Length..];
            var m = monitors.FirstOrDefault(x => x.DevicePath.Equals(path, StringComparison.OrdinalIgnoreCase));
            return m != null ? L("Only {0}", m.Name) : L("Only a display that isn't connected");
        }
        if (value.StartsWith(PrimaryPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var path = value[PrimaryPrefix.Length..];
            var m = monitors.FirstOrDefault(x => x.DevicePath.Equals(path, StringComparison.OrdinalIgnoreCase));
            return m != null ? L("Main display: {0}", m.Name) : L("Main display: a display that isn't connected");
        }
        if (value.StartsWith(SavedPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var s = saved.FirstOrDefault(x => x.Id.Equals(value[SavedPrefix.Length..], StringComparison.OrdinalIgnoreCase));
            return s != null ? L("Saved: {0}", s.Name) : L("A saved layout that was deleted");
        }
        return value;
    }

    // ── Changing ──────────────────────────────────────────────────────────────

    /// <summary>Switches to the chosen layout. Nothing happens when it's already in use.</summary>
    public static DisplayLayoutResult Apply(string value)
    {
        try
        {
            if (!IsActive(value)) return DisplayLayoutResult.Unchanged;
            if (value.Equals(Extend, StringComparison.OrdinalIgnoreCase)) return ApplyTopology(extend: true);
            if (value.Equals(Clone, StringComparison.OrdinalIgnoreCase)) return ApplyTopology(extend: false);
            if (value.StartsWith(OnlyPrefix, StringComparison.OrdinalIgnoreCase)) return ApplyOnly(value[OnlyPrefix.Length..]);
            if (value.StartsWith(PrimaryPrefix, StringComparison.OrdinalIgnoreCase)) return ApplyPrimary(value[PrimaryPrefix.Length..]);
            if (value.StartsWith(SavedPrefix, StringComparison.OrdinalIgnoreCase))
            {
                var saved = DisplayLayoutStore.Default.Get(value[SavedPrefix.Length..]);
                if (saved == null) return new(false, N("the saved layout was deleted"));
                var current = Capture();
                if (current != null && current.Signature == saved.Layout.Signature)
                {
                    CrashReporter.Log($"[DisplayLayoutService.Apply] '{saved.Name}' is already in use");
                    return DisplayLayoutResult.Unchanged;
                }
                return Restore(saved.Layout);
            }
            return new(false, $"unknown layout '{value}'");
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException)
        {
            CrashReporter.Log($"[DisplayLayoutService.Apply] Failed — {ex.Message}");
            return new(false, ex.Message);
        }
    }

    /// <summary>Puts a captured or saved layout back exactly (displays, duplicate groups, positions, resolutions).</summary>
    public static DisplayLayoutResult Restore(DisplayLayoutSnapshot snapshot)
    {
        try
        {
            var fitted = Remap(snapshot, out var why);
            if (fitted == null)
            {
                CrashReporter.Log($"[DisplayLayoutService.Restore] Can't apply '{snapshot.Summary}' — {why}");
                return new(false, why);
            }
            int rc = ApplySupplied(fitted.Value.Paths, fitted.Value.Modes);
            CrashReporter.Log($"[DisplayLayoutService.Restore] '{snapshot.Summary}' → {ErrorText(rc)}");
            return rc == 0 ? new(true, null) : new(false, ErrorText(rc));
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException or FormatException)
        {
            CrashReporter.Log($"[DisplayLayoutService.Restore] Failed — {ex.Message}");
            return new(false, ex.Message);
        }
    }

    /// <summary>Win+P Extend or Duplicate, unless all connected displays already are.</summary>
    private static DisplayLayoutResult ApplyTopology(bool extend)
    {
        string what = extend ? "Extend" : "Duplicate";
        var connected = GetMonitors();
        if (connected.Count < 2) { CrashReporter.Log($"[DisplayLayoutService] {what}: only one display connected — nothing to do"); return DisplayLayoutResult.Unchanged; }
        var current = Capture();
        if (current != null)
        {
            var groups = current.Signature.Split('|');
            int shown = groups.Sum(g => g.Split('+').Length);
            bool already = shown == connected.Count && (extend ? groups.Length == shown : groups.Length == 1);
            if (already) { CrashReporter.Log($"[DisplayLayoutService] {what}: already in use"); return DisplayLayoutResult.Unchanged; }
        }
        int rc = SetDisplayConfig(0, null, 0, null, SDC_APPLY | (extend ? SDC_TOPOLOGY_EXTEND : SDC_TOPOLOGY_CLONE));
        CrashReporter.Log($"[DisplayLayoutService] {what} all displays → {ErrorText(rc)}");
        return rc == 0 ? new(true, null) : new(false, ErrorText(rc));
    }

    /// <summary>
    /// One display on, the rest off. From Duplicate / Extend that display's own path and modes are kept (moved to the
    /// top-left, it's the only one). When it's off, Extend turns it on first.
    /// </summary>
    private static DisplayLayoutResult ApplyOnly(string devicePath)
    {
        var q = Query(QDC_ONLY_ACTIVE_PATHS);
        if (q == null) return new(false, N("couldn't read the current layout"));
        if (!GetMonitors().Any(m => m.DevicePath.Equals(devicePath, StringComparison.OrdinalIgnoreCase)))
            return new(false, N("that display isn't connected"));

        int idx = FindPath(q.Value.Paths, devicePath);
        if (idx >= 0 && q.Value.Paths.Length == 1)
        {
            CrashReporter.Log("[DisplayLayoutService.ApplyOnly] Already the only display");
            return DisplayLayoutResult.Unchanged;
        }

        bool changed = false;
        if (idx < 0)
        {
            int erc = SetDisplayConfig(0, null, 0, null, SDC_APPLY | SDC_TOPOLOGY_EXTEND);
            CrashReporter.Log($"[DisplayLayoutService.ApplyOnly] Display is off — Extend first → {ErrorText(erc)}");
            changed = erc == 0;
            Thread.Sleep(1500);
            q = Query(QDC_ONLY_ACTIVE_PATHS);
            idx = q == null ? -1 : FindPath(q.Value.Paths, devicePath);
            if (idx < 0)
            {
                int arc = ActivateAlone(devicePath);
                CrashReporter.Log($"[DisplayLayoutService.ApplyOnly] Turning the display on by itself → {ErrorText(arc)}");
                return arc == 0 ? new(true, null) : new(changed, ErrorText(arc));
            }
        }

        var (paths, modes) = q!.Value;
        var p = paths[idx];
        var kept = new List<MODE_INFO>();
        uint Take(uint i, bool source)
        {
            if (i == DISPLAYCONFIG_PATH_MODE_IDX_INVALID || i >= modes.Length) return DISPLAYCONFIG_PATH_MODE_IDX_INVALID;
            var m = modes[i];
            if (source) { m.sourceX = 0; m.sourceY = 0; }
            kept.Add(m);
            return (uint)(kept.Count - 1);
        }
        p.sourceInfo.modeInfoIdx = Take(p.sourceInfo.modeInfoIdx, true);
        p.targetInfo.modeInfoIdx = Take(p.targetInfo.modeInfoIdx, false);
        p.flags |= DISPLAYCONFIG_PATH_ACTIVE;

        int rc = ApplySupplied(new[] { p }, kept.ToArray());
        CrashReporter.Log($"[DisplayLayoutService.ApplyOnly] Only this display → {ErrorText(rc)}");
        if (rc != 0) return new(changed, ErrorText(rc));

        // Windows can answer OK and still leave the other displays on (seen Dec 2026, two displays in Extend).
        // Check, then try again with Windows choosing the modes for this one path.
        Thread.Sleep(750);
        int active = ActiveCount();
        CrashReporter.Log($"[DisplayLayoutService.ApplyOnly] Active displays after the change: {active}");
        if (active <= 1) return new(true, null);

        var tp = paths[idx];
        tp.flags |= DISPLAYCONFIG_PATH_ACTIVE;
        tp.sourceInfo.modeInfoIdx = DISPLAYCONFIG_PATH_MODE_IDX_INVALID;
        tp.targetInfo.modeInfoIdx = DISPLAYCONFIG_PATH_MODE_IDX_INVALID;
        int trc = SetDisplayConfig(1, new[] { tp }, 0, null, SDC_APPLY | SDC_TOPOLOGY_SUPPLIED | SDC_ALLOW_PATH_ORDER_CHANGES);
        Thread.Sleep(750);
        active = ActiveCount();
        CrashReporter.Log($"[DisplayLayoutService.ApplyOnly] Retry with Windows' modes → {ErrorText(trc)}, active displays: {active}");
        if (active <= 1) return new(true, null);
        return new(true, N("Windows left the other displays on"));
    }

    /// <summary>
    /// Makes a display the main one and keeps every display on: the whole desktop shifts so that display's top-left
    /// corner is at 0,0 (Windows' main display), so positions relative to each other, resolutions and refresh rates
    /// stay. When it's off, Extend turns it on first.
    /// </summary>
    private static DisplayLayoutResult ApplyPrimary(string devicePath)
    {
        var q = Query(QDC_ONLY_ACTIVE_PATHS);
        if (q == null) return new(false, N("couldn't read the current layout"));
        if (!GetMonitors().Any(m => m.DevicePath.Equals(devicePath, StringComparison.OrdinalIgnoreCase)))
            return new(false, N("that display isn't connected"));

        bool changed = false;
        int idx = FindPath(q.Value.Paths, devicePath);
        if (idx < 0)
        {
            int erc = SetDisplayConfig(0, null, 0, null, SDC_APPLY | SDC_TOPOLOGY_EXTEND);
            CrashReporter.Log($"[DisplayLayoutService.ApplyPrimary] Display is off — Extend first → {ErrorText(erc)}");
            changed = erc == 0;
            Thread.Sleep(1500);
            q = Query(QDC_ONLY_ACTIVE_PATHS);
            idx = q == null ? -1 : FindPath(q.Value.Paths, devicePath);
            if (idx < 0) return new(changed, N("Windows didn't turn that display on"));
        }

        var (paths, modes) = q!.Value;
        uint si = paths[idx].sourceInfo.modeInfoIdx;
        if (si == DISPLAYCONFIG_PATH_MODE_IDX_INVALID || si >= modes.Length || modes[si].infoType != MODE_SOURCE)
            return new(changed, N("couldn't read the current layout"));
        var sources = Enumerable.Range(0, modes.Length).Where(i => modes[i].infoType == MODE_SOURCE).ToList();
        var moved = MoveToOrigin(sources.Select(i => (modes[i].sourceX, modes[i].sourceY)).ToList(), sources.IndexOf((int)si));
        if (moved == null)
        {
            CrashReporter.Log("[DisplayLayoutService.ApplyPrimary] Already the main display");
            return changed ? new(true, null) : DisplayLayoutResult.Unchanged;
        }
        for (int k = 0; k < sources.Count; k++)
        {
            modes[sources[k]].sourceX = moved[k].X;
            modes[sources[k]].sourceY = moved[k].Y;
        }
        int rc = ApplySupplied(paths, modes);
        CrashReporter.Log($"[DisplayLayoutService.ApplyPrimary] Main display moved to 0,0 → {ErrorText(rc)}");
        return rc == 0 ? new(true, null) : new(changed, ErrorText(rc));
    }

    /// <summary>
    /// Desktop positions with <paramref name="main"/> moved to 0,0 and the rest shifted with it (they keep their places
    /// around it). Null when it's already at 0,0.
    /// </summary>
    internal static List<(int X, int Y)>? MoveToOrigin(IReadOnlyList<(int X, int Y)> positions, int main)
    {
        if (main < 0 || main >= positions.Count) return null;
        var (dx, dy) = positions[main];
        if (dx == 0 && dy == 0) return null;
        return positions.Select(p => (p.X - dx, p.Y - dy)).ToList();
    }

    /// <summary>How many displays are on now (-1 when it can't be read).</summary>
    public static int ActiveCount() => Query(QDC_ONLY_ACTIVE_PATHS)?.Paths.Length ?? -1;

    private static int FindPath(PATH_INFO[] paths, string devicePath)
    {
        for (int i = 0; i < paths.Length; i++)
            if (TargetName(paths[i].targetInfo.adapterId, paths[i].targetInfo.id).DevicePath.Equals(devicePath, StringComparison.OrdinalIgnoreCase))
                return i;
        return -1;
    }

    /// <summary>Last resort for a display that's off: its first possible path alone, Windows picks the mode.</summary>
    private static int ActivateAlone(string devicePath)
    {
        var all = Query(QDC_ALL_PATHS);
        if (all == null) return 31;
        foreach (var path in all.Value.Paths)
        {
            if (path.targetInfo.targetAvailable == 0) continue;
            if (!TargetName(path.targetInfo.adapterId, path.targetInfo.id).DevicePath.Equals(devicePath, StringComparison.OrdinalIgnoreCase)) continue;
            var p = path;
            p.flags = DISPLAYCONFIG_PATH_ACTIVE;
            p.sourceInfo.modeInfoIdx = DISPLAYCONFIG_PATH_MODE_IDX_INVALID;
            p.targetInfo.modeInfoIdx = DISPLAYCONFIG_PATH_MODE_IDX_INVALID;
            return SetDisplayConfig(1, new[] { p }, 0, null, SDC_APPLY | SDC_USE_SUPPLIED_DISPLAY_CONFIG | SDC_ALLOW_CHANGES | SDC_SAVE_TO_DATABASE);
        }
        return 1610;
    }

    /// <summary>Checks the layout with Windows first, then applies it and saves it to Windows' display database.</summary>
    private static int ApplySupplied(PATH_INFO[] paths, MODE_INFO[] modes)
    {
        const uint flags = SDC_USE_SUPPLIED_DISPLAY_CONFIG | SDC_ALLOW_CHANGES;
        int rc = SetDisplayConfig((uint)paths.Length, paths, (uint)modes.Length, modes, flags | SDC_VALIDATE);
        if (rc != 0)
        {
            CrashReporter.Log($"[DisplayLayoutService.ApplySupplied] Windows didn't accept the layout — {ErrorText(rc)}");
            return rc;
        }
        return SetDisplayConfig((uint)paths.Length, paths, (uint)modes.Length, modes, flags | SDC_APPLY | SDC_SAVE_TO_DATABASE);
    }

    /// <summary>
    /// Fits a snapshot to the current adapter and display IDs (adapter LUIDs change each boot; a display found by its
    /// monitor device path may also have a new target ID). Null with a reason when a display or adapter is missing.
    /// </summary>
    private static (PATH_INFO[] Paths, MODE_INFO[] Modes)? Remap(DisplayLayoutSnapshot snap, out string why)
    {
        why = "";
        var paths = FromBytes<PATH_INFO>(Convert.FromBase64String(snap.Paths));
        var modes = FromBytes<MODE_INFO>(Convert.FromBase64String(snap.Modes));
        if (paths.Length == 0 || paths.Length != snap.PathMonitors.Count || modes.Length != snap.ModeAdapters.Count)
        {
            why = N("the saved layout is damaged");
            return null;
        }

        var all = Query(QDC_ALL_PATHS);
        if (all == null) { why = N("couldn't read the displays from Windows"); return null; }
        var adapterNames = new Dictionary<long, string>();
        var adapterByPath = new Dictionary<string, LUID>(StringComparer.OrdinalIgnoreCase);
        var targetByMonitor = new Dictionary<string, (LUID Adapter, uint Id)>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in all.Value.Paths)
        {
            foreach (var luid in new[] { p.sourceInfo.adapterId, p.targetInfo.adapterId })
            {
                var ap = AdapterPath(luid, adapterNames);
                if (ap.Length > 0) adapterByPath.TryAdd(ap, luid);
            }
            if (p.targetInfo.targetAvailable == 0) continue;
            var dev = TargetName(p.targetInfo.adapterId, p.targetInfo.id).DevicePath;
            if (dev.Length > 0) targetByMonitor.TryAdd(dev, (p.targetInfo.adapterId, p.targetInfo.id));
        }

        // Old (adapter path, target id) → new target id, for the target modes
        var targetIds = new Dictionary<(string, uint), uint>();
        for (int i = 0; i < paths.Length; i++)
        {
            var monitor = snap.PathMonitors[i];
            if (monitor.Length == 0 || !targetByMonitor.TryGetValue(monitor, out var target))
            {
                why = N("a display in that layout isn't connected");
                return null;
            }
            if (!adapterByPath.TryGetValue(snap.PathSourceAdapters[i], out var srcAdapter))
            {
                why = N("a graphics adapter in that layout wasn't found");
                return null;
            }
            targetIds[(snap.PathTargetAdapters[i].ToLowerInvariant(), paths[i].targetInfo.id)] = target.Id;
            paths[i].targetInfo.adapterId = target.Adapter;
            paths[i].targetInfo.id = target.Id;
            paths[i].sourceInfo.adapterId = srcAdapter;
            paths[i].flags |= DISPLAYCONFIG_PATH_ACTIVE;
        }
        for (int j = 0; j < modes.Length; j++)
        {
            var ap = snap.ModeAdapters[j];
            if (!adapterByPath.TryGetValue(ap, out var luid)) { why = N("a graphics adapter in that layout wasn't found"); return null; }
            if (modes[j].infoType == MODE_TARGET && targetIds.TryGetValue((ap.ToLowerInvariant(), modes[j].id), out var newId))
                modes[j].id = newId;
            modes[j].adapterId = luid;
        }
        return (paths, modes);
    }
}
