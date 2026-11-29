namespace RenoDXCommander.Services;

/// <summary>
/// Finds the game a control request names. The name must match the one RHI shows (case aside), so a
/// request never acts on a game it only resembles; close names only come back as suggestions.
/// </summary>
public static class ControlGameMatch
{
    public record Result<T>(IReadOnlyList<T> Matches, IReadOnlyList<string> Suggestions);

    public static Result<T> Find<T>(IEnumerable<T> games, Func<T, string> name, Func<T, string> store,
                                    string game, string? storeFilter)
    {
        var all = games.ToList();
        var matches = all.Where(g => name(g).Equals(game.Trim(), StringComparison.OrdinalIgnoreCase)
                                     && (string.IsNullOrWhiteSpace(storeFilter)
                                         || store(g).Equals(storeFilter.Trim(), StringComparison.OrdinalIgnoreCase)))
                         .ToList();
        if (matches.Count > 0) return new Result<T>(matches, []);

        var suggestions = all.Where(g => name(g).Contains(game.Trim(), StringComparison.OrdinalIgnoreCase)
                                         || (name(g).Length > 2 && game.Trim().Contains(name(g), StringComparison.OrdinalIgnoreCase)))
                             .Select(g => $"{name(g)} ({store(g)})")
                             .Distinct(StringComparer.OrdinalIgnoreCase)
                             .Take(5)
                             .ToList();
        return new Result<T>(matches, suggestions);
    }
}
