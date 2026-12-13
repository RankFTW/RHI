using System.Text.Json;

namespace RenoDXCommander.Models;

/// <summary>
/// One rename of one game, and which saved "GameName|Store" keys follow it. Only the renamed copy's keys move:
/// the same game from another store keeps its name and its settings.
/// </summary>
/// <param name="Store">The renamed copy's store; null = every store (the game has no card to tell).</param>
/// <param name="OtherCopy">Another listed copy still uses the old name: what both share (keys without a store) is copied, not moved.</param>
/// <param name="SameStoreCopy">That other copy is from the same store, so it shares the "GameName|Store" keys too.</param>
public sealed record GameRename(string OldName, string NewName, string? Store = null, bool OtherCopy = false, bool SameStoreCopy = false)
{
    /// <summary>Whether a saved key follows the rename, its new key, and whether the old one stays for the other copy.</summary>
    public bool TryMap(string key, out string newKey, out bool keepOld)
    {
        newKey = key;
        keepOld = false;
        var parsed = GameKey.Parse(key);
        if (!parsed.MatchesName(OldName)) return false;
        if (parsed.Store.Length == 0) keepOld = OtherCopy; // legacy key: read for every store
        else if (Store == null) keepOld = false;
        else if (parsed.Store.Equals(Store, StringComparison.OrdinalIgnoreCase)) keepOld = SameStoreCopy;
        else return false;
        newKey = new GameKey(NewName, parsed.Store).ToKey();
        return true;
    }

    /// <summary>Moves a "GameName|Store" set's keys. True when anything changed.</summary>
    public bool MoveKeys(HashSet<string> set)
    {
        bool changed = false;
        foreach (var key in set.ToList())
        {
            if (!TryMap(key, out var newKey, out bool keepOld)) continue;
            if (!keepOld) set.Remove(key);
            set.Add(newKey);
            changed = true;
        }
        return changed;
    }

    /// <summary>Moves a "GameName|Store" dictionary's entries. True when anything changed.</summary>
    public bool MoveKeys<T>(Dictionary<string, T> dict)
    {
        bool changed = false;
        foreach (var key in dict.Keys.ToList())
        {
            if (!TryMap(key, out var newKey, out bool keepOld)) continue;
            var value = dict[key];
            if (keepOld) value = Copy(value); else dict.Remove(key);
            dict[newKey] = value;
            changed = true;
        }
        return changed;
    }

    /// <summary>Same for a set keyed by name only (shared by every store's copy).</summary>
    public void MoveName(HashSet<string> set)
    {
        if (!set.Contains(OldName)) return;
        if (!OtherCopy) set.Remove(OldName);
        set.Add(NewName);
    }

    /// <summary>Same for a dictionary keyed by name only (shared by every store's copy).</summary>
    public void MoveName<T>(Dictionary<string, T> dict)
    {
        if (!dict.TryGetValue(OldName, out var value)) return;
        if (OtherCopy) value = Copy(value); else dict.Remove(OldName);
        dict[NewName] = value;
    }

    // Both copies get their own lists / objects. Everything here is saved as JSON anyway.
    private static T Copy<T>(T value) =>
        value is null or string or ValueType ? value : JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value))!;
}
