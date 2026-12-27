using RenoDXCommander.Models;

namespace RenoDXCommander.ViewModels;

public partial class MainViewModel
{
    private IReadOnlyDictionary<string, string>? _legacyReShadeDefaults;
    private ReShadeChannels Channels => new(_reShadeChannelOverrides, _updateAllExcludedReShade, _legacyReShadeDefaults);

    private void LoadReShadeDefaults(RemoteManifest? manifest)
    {
        if (manifest == null) return;
        _legacyReShadeDefaults = manifest.LegacyReShadeVersions;
        if (Channels.RemoveOldDefaults()) SaveNameMappings();
    }

    internal readonly record struct ReShadeChannels(Dictionary<string, string> Overrides,
        HashSet<string> Exclusions, IReadOnlyDictionary<string, string>? Defaults)
    {
        // Older builds wrote manifest defaults as an empty-store override plus exclusion.
        // Keep ambiguous records as fallbacks, including choices made before composite keys.
        internal bool RemoveOldDefaults()
        {
            if (Defaults == null) return false;
            bool changed = false;
            foreach (var (name, version) in Defaults)
            {
                var key = GameKey.From(name, "").ToKey();
                if (!Overrides.ContainsKey(name) && Overrides.GetValueOrDefault(key) == version && Exclusions.Remove(key))
                    changed |= Overrides.Remove(key);
            }
            return changed;
        }

        private string? Inherited(string name) =>
            Overrides.GetValueOrDefault(GameKey.From(name, "").ToKey())
            ?? Overrides.GetValueOrDefault(name) ?? Defaults?.GetValueOrDefault(name);

        internal string? Get(GameKey game) => Overrides.GetValueOrDefault(game.ToKey()) ?? Inherited(game.Name);

        private static bool Pinned(string? value) => IsLegacyVersion(value)
            || string.Equals(value, "Custom", StringComparison.OrdinalIgnoreCase);

        internal bool Excluded(GameKey game) => Exclusions.Contains(game.ToKey())
            || (!Overrides.ContainsKey(game.ToKey()) && (Pinned(Inherited(game.Name))
                || Exclusions.Contains(game.Name) || Exclusions.Contains(GameKey.From(game.Name, "").ToKey())));

        internal void SetExcluded(GameKey game, bool excluded)
        {
            if (excluded) Exclusions.Add(game.ToKey());
            else
            {
                Exclusions.Remove(game.ToKey());
                // An explicit inclusion needs an exact record to shadow inherited exclusions.
                if (Excluded(game)) Overrides[game.ToKey()] = Get(game) ?? "Stable";
            }
        }

        internal void Set(GameKey game, string? value)
        {
            bool wasPinned = Pinned(Get(game));
            bool excluded = Excluded(game);
            if (string.IsNullOrEmpty(value))
                value = Inherited(game.Name) == null ? null : "Stable";
            if (value == null) Overrides.Remove(game.ToKey());
            else Overrides[game.ToKey()] = value;
            SetExcluded(game, wasPinned == Pinned(value) ? excluded : Pinned(value));
        }
    }
}
