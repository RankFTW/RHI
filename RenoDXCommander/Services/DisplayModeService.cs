// DisplayModeService.cs -- switches a game between Display modes, and turns its mode off. For every item the game
// swaps: remember the game's current value as its value for the mode it's leaving (or, coming from Off, as its
// value from before modes), then write its value for the new mode: its own, else the mode's default, else its
// normal value (the global setting, else its value from before modes). Turning off writes the normal values.
// Launch items (HDR, resolution, ...) aren't written: their value is used when RHI launches the game.
// File and NVIDIA work only: call it from a background thread. One switch at a time (a game's files mustn't be
// written by two switches at once).

using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

public sealed class DisplayModeService
{
    private readonly DisplayModeStore _store;
    private readonly object _gate = new();

    public DisplayModeService(DisplayModeStore store) => _store = store;

    public DisplayModeStore Store => _store;

    /// <summary>
    /// The global setting for an item (game, item key) -> value, or null when there's none (most items).
    /// Set by MainViewModel from Settings (peak brightness, ReShade keys, ReLimiter cap / OSD key, NVIDIA FPS limit).
    /// </summary>
    public Func<DisplayModeContext, string, string?>? GlobalValue { get; set; }
    internal Func<DisplayModeContext, bool>? OwnsNexusBridge { get; init; }

    /// <summary>What happened to one item.</summary>
    public sealed record ItemResult(DisplayModeItem Item, bool Written, string? Value, string? Problem);

    /// <summary>Result of one switch.</summary>
    public sealed record SwitchResult(string GameName, string ModeName, IReadOnlyList<ItemResult> Items, bool TurnedOff = false, bool RestoreFailed = false)
    {
        public IEnumerable<ItemResult> Failures => Items.Where(i => i.Problem != null && !i.Written && i.Value != null);
        public bool Completed => !Failures.Any();
        public int WrittenCount => Items.Count(i => i.Written);
        public IEnumerable<ItemResult> Problems => Items.Where(i => i.Problem != null);

        /// <summary>One line for the status bar / a toast.</summary>
        public string Summary
        {
            get
            {
                if (RestoreFailed)
                    return L("{0}: couldn't restore {1}. Try turning the mode off again.", GameName,
                        string.Join(", ", Failures.Select(i => i.Item.Label)));
                var written = Items.Where(i => i.Written && !i.Item.AtLaunch).ToList();
                var launch = Items.Where(i => i.Item.AtLaunch && i.Value != null).ToList();
                var parts = new List<string>();
                if (written.Count > 0)
                    parts.Add(string.Join(", ", written.Select(i => $"{i.Item.Label} {i.Item.Format(i.Value)}")));
                if (launch.Count > 0)
                    parts.Add(L("on launch: {0}", string.Join(", ", launch.Select(i => $"{i.Item.Label} {i.Item.Format(i.Value)}"))));
                var text = TurnedOff ? L("{0}: display mode off, using global settings", GameName) : L("{0}: {1} mode", GameName, ModeName);
                if (parts.Count > 0) text += ". " + string.Join("; ", parts);
                else text += ". " + (TurnedOff ? L("Nothing to change.") : L("Nothing to change (no values set for this mode yet)."));
                var failed = Failures.ToList();
                if (failed.Count > 0) text += ". " + L("Couldn't set: {0}", string.Join(", ", failed.Select(i => i.Item.Label)));
                return text;
            }
        }
    }

    /// <summary>
    /// Switches the game to <paramref name="targetModeId"/>. Switching to the mode it's already in re-applies that
    /// mode's values (after remembering nothing, since nothing is being left).
    /// </summary>
    public SwitchResult Switch(DisplayModeContext ctx, string targetModeId)
    {
        lock (_gate)
        {
            var key = ctx.Key;
            // Finish any interrupted restoration before capturing values for a new mode.
            if (_store.PendingRestore(key) != null)
            {
                var restore = TurnOff(ctx);
                if (!restore.TurnedOff) return restore;
            }
            var from = _store.ActiveModeId(key); // null = Off
            bool leaving = from == null || !from.Equals(targetModeId, StringComparison.OrdinalIgnoreCase);
            var results = new List<ItemResult>();
            var entries = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

            foreach (var itemKey in _store.ItemsFor(key))
            {
                var item = DisplayModeItems.Get(itemKey);
                if (item == null) continue;

                if (item.AtLaunch)
                {
                    results.Add(new ItemResult(item, false, _store.Effective(key, targetModeId, item.Key), null));
                    continue;
                }

                string? reason = Try(() => item.Unavailable(ctx), item, "check");
                if (reason != null)
                {
                    entries[item.Key] = null; // not readable in this mode: nothing to remember when leaving it
                    results.Add(new ItemResult(item, false, null, reason));
                    continue;
                }

                var current = Try(() => item.Read(ctx), item, "read");
                if (leaving && current != null) RememberLeaving(key, from, item, current);

                // The mode's value, else the game's normal value (a mode only needs what differs)
                var value = _store.Effective(key, targetModeId, item.Key);
                bool normal = value == null;
                value ??= NormalValue(ctx, item);
                if (value == null || (normal && value.Equals(current, StringComparison.Ordinal)))
                {
                    entries[item.Key] = current; // nothing to write
                    results.Add(new ItemResult(item, false, null, null));
                    continue;
                }
                var error = WriteItem(ctx, item, value);
                entries[item.Key] = error == null ? Try(() => item.Read(ctx), item, "read") ?? value : current;
                results.Add(new ItemResult(item, error == null, value, error));
            }

            _store.SetActive(key, targetModeId, Folders(ctx));
            _store.SetEntries(key, entries);
            var modeName = _store.NameOf(targetModeId) ?? targetModeId;
            CrashReporter.Log($"[DisplayModeService.Switch] '{key}' {_store.NameOf(from) ?? "Off"} → {modeName}: "
                + string.Join(", ", results.Select(r => $"{r.Item.Key}={(r.Written ? r.Value : r.Problem ?? "-")}")));
            return new SwitchResult(ctx.GameName, modeName, results);
        }
    }

    /// <summary>
    /// Turns the game's mode off: remembers its values for the mode it's leaving, then writes its normal values
    /// (the global setting, else what it had before it entered a mode). Launch items aren't written: the HDR /
    /// Resolution buttons and the game's own launch options apply again. Already off = nothing to do.
    /// </summary>
    public SwitchResult TurnOff(DisplayModeContext ctx)
    {
        lock (_gate)
        {
            var key = ctx.Key;
            var from = _store.ActiveModeId(key);
            var results = new List<ItemResult>();
            if (from == null) return new SwitchResult(ctx.GameName, "Off", results, TurnedOff: true);

            var pending = _store.PendingRestore(key);
            var failed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            IEnumerable<string> targets = pending != null ? pending.Keys : _store.ItemsFor(key);
            foreach (var itemKey in targets)
            {
                var item = DisplayModeItems.Get(itemKey);
                if (item == null || item.AtLaunch) continue;
                bool checkFailed = false;
                string? reason;
                try { reason = item.Unavailable(ctx); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                    or ArgumentException or NotSupportedException or System.Runtime.InteropServices.COMException)
                {
                    reason = ex.Message;
                    checkFailed = true;
                }
                if (reason != null)
                {
                    // An uninstalled component needs no restore. Preserve a known original on a transient failure.
                    string? retry = null;
                    if (checkFailed || DisplayModeItems.DriverUnavailable(ctx, item.Key))
                    {
                        retry = pending?[itemKey] ?? _store.OriginalValue(key, itemKey);
                        if (retry != null) failed[itemKey] = retry;
                    }
                    results.Add(new ItemResult(item, false, retry, reason));
                    continue;
                }
                var current = Try(() => item.Read(ctx), item, "read");
                if (pending == null && current != null) RememberLeaving(key, from, item, current);

                // A write may span multiple files. Even if the first now matches, a retry must finish the others.
                var value = NormalValue(ctx, item) ?? pending?[itemKey];
                if (value == null || (pending == null && value.Equals(current, StringComparison.Ordinal)))
                {
                    results.Add(new ItemResult(item, false, null, null)); // no normal value, or it already has it
                    continue;
                }
                var error = WriteItem(ctx, item, value);
                if (error != null) failed[itemKey] = value;
                results.Add(new ItemResult(item, error == null, value, error));
            }

            if (failed.Count == 0) _store.SetOff(key);
            else _store.RetainFailedRestores(key, failed);
            CrashReporter.Log($"[DisplayModeService.TurnOff] '{key}' {_store.NameOf(from)} → Off, {failed.Count} pending: "
                + string.Join(", ", results.Select(r => $"{r.Item.Key}={(r.Written ? r.Value : r.Problem ?? "-")}")));
            return new SwitchResult(ctx.GameName, "Off", results, TurnedOff: failed.Count == 0, RestoreFailed: failed.Count != 0);
        }
    }

    /// <summary>Shared by Switch all and mode deletion. Count only fully applied games.</summary>
    internal (int Switched, int Failed) SwitchMany(IReadOnlyList<DisplayModeContext> targets, string? modeId,
        IProgress<(string msg, double pct)>? progress = null, CancellationToken ct = default)
    {
        string modeName = _store.NameOf(modeId) ?? modeId ?? "Off";
        int done = 0, failed = 0;
        for (int i = 0; i < targets.Count; i++)
        {
            if (ct.IsCancellationRequested) break;
            var ctx = targets[i];
            if (modeId != null && _store.ItemsFor(ctx.Key).Count == 0 && _store.PendingRestore(ctx.Key) == null) continue;
            progress?.Report((modeId == null ? L("Turning off: {0}", ctx.GameName) : L("{0} mode: {1}", modeName, ctx.GameName),
                (double)i / targets.Count * 100));
            try
            {
                if (!Directory.Exists(ctx.InstallPath)) { failed++; continue; }
                var result = modeId == null ? TurnOff(ctx) : Switch(ctx, modeId);
                if (result.Completed) done++;
                else failed++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                failed++;
                CrashReporter.Log($"[DisplayModeService.SwitchMany] '{ctx.GameName}' — {ex.Message}");
            }
        }
        return (done, failed);
    }

    /// <summary>
    /// Before a new value is written: keeps the game's current value. Coming from Off it's the value from before modes.
    /// Leaving a mode it's kept for that mode only when it's the game's own: a change made while in that mode
    /// (e.g. in game). A value it still has from before (the mode had none) isn't that mode's, so it isn't copied in.
    /// No entry recorded (an item added to the list while in the mode, or a game switched before entries existed):
    /// it's the game's normal value.
    /// </summary>
    private void RememberLeaving(string key, string? from, DisplayModeItem item, string current)
    {
        if (from == null)
        {
            _store.SetOriginal(key, item.Key, current);
            return;
        }
        // An item that wasn't recorded on entry (it started being swapped while in the mode) is the game's normal value
        if (!_store.TryGetEntry(key, item.Key, out _) && _store.OriginalValue(key, item.Key) == null)
            _store.SetOriginal(key, item.Key, current);
    }

    /// <summary>The game's normal value for an item: the global setting, else its value from before modes. Null = none.</summary>
    public string? NormalValue(DisplayModeContext ctx, DisplayModeItem item)
    {
        if (item.AtLaunch) return null;
        string? global = null;
        try { global = GlobalValue?.Invoke(ctx, item.Key); }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            CrashReporter.Log($"[DisplayModeService.NormalValue] {item.Key} — {ex.Message}");
        }
        return global ?? _store.OriginalValue(ctx.Key, item.Key);
    }

    /// <summary>What the game gets for an item in a mode: its own value, else the mode default, else its normal value.</summary>
    public string? ValueFor(DisplayModeContext ctx, string modeId, DisplayModeItem item)
        => _store.Effective(ctx.Key, modeId, item.Key) ?? NormalValue(ctx, item);

    /// <summary>Writes one value now (an edit to the game's value for its active mode). Null = done, else the problem.</summary>
    public string? ApplyNow(DisplayModeContext ctx, DisplayModeItem item, string value)
    {
        if (item.AtLaunch) return null;
        lock (_gate)
        {
            var reason = Try(() => item.Unavailable(ctx), item, "check");
            if (reason != null) return reason;
            var error = WriteItem(ctx, item, value);
            if (error == null && _store.ActiveModeId(ctx.Key) is { } active)
            {
                _store.SetActive(ctx.Key, active, Folders(ctx));
                _store.SetEntry(ctx.Key, item.Key, Try(() => item.Read(ctx), item, "read") ?? value);
            }
            return error;
        }
    }

    /// <summary>The game's current values (for the per-game dialog). Null entries = no value / not available.</summary>
    public Dictionary<string, string?> ReadCurrent(DisplayModeContext ctx, IEnumerable<DisplayModeItem> items)
    {
        var result = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        lock (_gate)
            foreach (var item in items)
            {
                if (item.AtLaunch || Try(() => item.Unavailable(ctx), item, "check") != null) { result[item.Key] = null; continue; }
                result[item.Key] = Try(() => item.Read(ctx), item, "read");
            }
        return result;
    }

    /// <summary>Null when available, else why not (for the per-game dialog).</summary>
    public static string? Unavailable(DisplayModeContext ctx, DisplayModeItem item)
        => item.AtLaunch ? null : Try(() => item.Unavailable(ctx), item, "check");

    /// <summary>
    /// For writers that push one value to many games (ReShade / ReLimiter installs and updates, the Settings
    /// "write to all games" buttons): if the game in <paramref name="folder"/> is managed by Display modes and swaps
    /// any of <paramref name="itemKeys"/>, reads those values now and returns an action that writes them back
    /// afterwards (or the active mode's value when the file had none, e.g. a fresh ini). Null = nothing to keep.
    /// </summary>
    public Action? Keep(string folder, IReadOnlyList<string> itemKeys)
    {
        var key = _store.FindManagedByFolder(folder);
        if (key == null) return null;
        var items = itemKeys.Where(k => _store.Swaps(key, k)).Select(DisplayModeItems.Get)
            .Where(i => i is { AtLaunch: false }).Cast<DisplayModeItem>().ToList();
        if (items.Count == 0) return null;

        var parsed = Models.GameKey.Parse(key);
        var ctx = new DisplayModeContext
        {
            GameName = parsed.Name,
            Store = parsed.Store,
            InstallPath = InstallFolderOf(key) ?? folder,
            OwnsNexusBridge = OwnsNexusBridge,
            HasRenoDx = true, // reads / writes only; whether to swap was decided when the item was ticked
        };
        var captured = items.Select(i => (Item: i, Value: Try(() => i.Read(ctx), i, "read"))).ToList();
        var mode = _store.ActiveModeId(key);
        if (mode == null) return null;
        CrashReporter.Log($"[DisplayModeService.Keep] '{key}': keeping {string.Join(", ", captured.Select(c => $"{c.Item.Key}={c.Value ?? "(mode value)"}"))}");
        return () =>
        {
            lock (_gate)
                foreach (var (item, value) in captured)
                {
                    var v = value ?? ValueFor(ctx, mode, item);
                    if (v == null) continue;
                    var error = WriteItem(ctx, item, v);
                    if (error != null) CrashReporter.Log($"[DisplayModeService.Keep] '{key}' {item.Key} couldn't be put back — {error}");
                    // A fresh ini (e.g. ReLimiter just installed) now holds the mode's value: that's what it entered with
                    else if (value == null) _store.SetEntry(key, item.Key, v);
                }
        };
    }

    private string? InstallFolderOf(string key)
    {
        var snap = _store.Snapshot();
        return snap.Games.TryGetValue(key, out var st) && st.Folders is { Count: > 0 } ? st.Folders[0] : null;
    }

    private static IEnumerable<string> Folders(DisplayModeContext ctx)
    {
        var list = new List<string>();
        if (!string.IsNullOrEmpty(ctx.InstallPath)) list.Add(ctx.InstallPath);
        try { if (!string.IsNullOrEmpty(ctx.AddonDir)) list.Add(ctx.AddonDir); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { CrashReporter.Log($"[DisplayModeService.Folders] {ex.Message}"); }
        return list;
    }

    private static string? WriteItem(DisplayModeContext ctx, DisplayModeItem item, string value)
    {
        try
        {
            return item.Write(ctx, value);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                       or ArgumentException or NotSupportedException or System.Runtime.InteropServices.COMException)
        {
            CrashReporter.Log($"[DisplayModeService.Write] '{ctx.GameName}' {item.Key}={value} failed — {ex.Message}");
            return ex is UnauthorizedAccessException ? "Access denied" : ex.Message;
        }
    }

    private static string? Try(Func<string?> f, DisplayModeItem item, string what)
    {
        try { return f(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                       or ArgumentException or NotSupportedException or System.Runtime.InteropServices.COMException)
        {
            CrashReporter.Log($"[DisplayModeService] {item.Key} {what} failed — {ex.Message}");
            return what == "check" ? ex.Message : null;
        }
    }
}
