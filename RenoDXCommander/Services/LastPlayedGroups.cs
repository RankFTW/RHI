// LastPlayedGroups.cs -- the headings in Spotlight's games list when it's sorted by Last played
// (MainWindow.SpotlightGroups.cs): which group a game belongs in, and the list split into those groups.

namespace RenoDXCommander.Services;

/// <summary>When a game was last played, newest first.</summary>
internal enum LastPlayedGroup { Today, Week, Month, Earlier, Never }

internal static class LastPlayedGroups
{
    /// <summary>
    /// The group for a last played time (UTC). Today is the calendar day here; the week and the month are the last
    /// 7 and 30 days, so a Monday or the 1st doesn't empty them.
    /// </summary>
    internal static LastPlayedGroup For(DateTime? playedUtc, DateTime nowLocal)
    {
        if (playedUtc is not { } utc) return LastPlayedGroup.Never;
        int daysAgo = (nowLocal.Date - utc.ToLocalTime().Date).Days;
        return daysAgo <= 0 ? LastPlayedGroup.Today
             : daysAgo < 7 ? LastPlayedGroup.Week
             : daysAgo < 30 ? LastPlayedGroup.Month
             : LastPlayedGroup.Earlier;
    }

    /// <summary>The items by group, newest group first, without the empty ones. Order within a group is kept.</summary>
    internal static List<(LastPlayedGroup Group, List<T> Items)> Split<T>(IEnumerable<T> items, Func<T, DateTime?> playedUtc, DateTime nowLocal) =>
        items.GroupBy(i => For(playedUtc(i), nowLocal)).OrderBy(g => g.Key).Select(g => (g.Key, g.ToList())).ToList();
}
