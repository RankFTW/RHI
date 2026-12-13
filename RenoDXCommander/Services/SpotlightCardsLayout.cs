namespace RenoDXCommander.Services;

/// <summary>
/// Where Spotlight's always-visible cards (achievements…) go: one or more columns beside the game page, on the side the page
/// isn't aligned to, or under the page's tiles when the window is too narrow (DetailLayoutHost.Cards.cs).
/// </summary>
public static class SpotlightCardsLayout
{
    public const double MinWidth = 300, MaxWidth = 1400;
    /// <summary>The width when the user hasn't dragged it: the space left over, within these.</summary>
    public const double AutoMin = 360, AutoMax = 640;
    /// <summary>Space between the cards and the edge of the area (the page has its own padding on the other side).</summary>
    public const double Edge = 32;

    /// <summary><c>Beside</c> false = under the page's tiles; the other values are then unused (the page has it all).</summary>
    public readonly record struct Placement(bool Beside, bool CardsLeft, double PageX, double PageWidth, double CardsX, double CardsWidth, double Spare);

    public static Placement Arrange(double available, double pageMax, double wantedWidth, SpotlightPageAlign align, double minPage, int columns = 1)
    {
        double room = available - minPage - Edge;
        if (room < MinWidth) return new(false, false, 0, available, 0, 0, 0);
        double width = wantedWidth > 0
            ? Math.Clamp(wantedWidth, MinWidth, MaxWidth * columns)
            : Math.Clamp(available - pageMax - Edge, AutoMin * columns, AutoMax * columns);
        width = Math.Floor(Math.Min(width, room));
        double page = Math.Min(pageMax, available - Edge - width);
        double spare = Math.Max(0, available - page - width - Edge);
        double start = Math.Floor(align switch { SpotlightPageAlign.Left => 0, SpotlightPageAlign.Right => spare, _ => spare / 2 });
        return align == SpotlightPageAlign.Right
            ? new(true, true, start + Edge + width, page, start + Edge, width, spare)
            : new(true, false, start, page, start + page, width, spare);
    }

    /// <summary>The cards that are shown, as saved ("Achievements,HowLongToBeat").</summary>
    public static List<string> Parse(string? saved) =>
        (saved ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}
