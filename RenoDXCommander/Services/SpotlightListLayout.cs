namespace RenoDXCommander.Services;

/// <summary>Where Spotlight's games list sits around the game page (saved by name).</summary>
public enum SpotlightListPosition { Top, Bottom, Left, Right }

/// <summary>Where the game page sits in the space beside a games list on the left or right (saved by name).</summary>
public enum SpotlightPageAlign { Center, Left, Right }

/// <summary>
/// The sums behind Spotlight's games list at the side (MainWindow.SpotlightSideList.cs): the list is always a
/// whole number of columns wide, the covers never change size, and the game page keeps a minimum width.
/// </summary>
public static class SpotlightListLayout
{
    public const int DefaultColumns = 3, MaxColumns = 20;

    /// <summary>Space left and right of the covers. The right side is wider for the scroll bar.</summary>
    public const double PadLeft = 14, PadRight = 18;

    /// <summary>The search box, the view switch and the counts need this much room.</summary>
    public const double MinListWidth = 290;

    /// <summary>The game page keeps at least this much room beside the list.</summary>
    public const double MinPageWidth = 720;

    /// <summary>The list's width for that many columns; <paramref name="slot"/> is a cover plus its side margins.</summary>
    public static double WidthFor(int columns, double slot) =>
        Math.Max(MinListWidth, Math.Ceiling(columns * slot + PadLeft + PadRight));

    /// <summary>The most columns that leave the page its minimum width (at least 1).</summary>
    public static int MaxColumnsFor(double available, double slot, double minPage = MinPageWidth) =>
        slot <= 0 || available <= 0 ? MaxColumns
        : Math.Clamp((int)Math.Floor((available - minPage - PadLeft - PadRight) / slot), 1, MaxColumns);

    /// <summary>The fewest columns worth showing: as many as fit in the narrowest list.</summary>
    public static int MinColumnsFor(double slot) =>
        slot <= 0 ? 1 : Math.Clamp((int)Math.Floor((MinListWidth - PadLeft - PadRight) / slot), 1, MaxColumns);

    /// <summary>The columns to show: the saved number, as far as this window has room for it.</summary>
    public static int ColumnsFor(int wanted, double available, double slot, double minPage = MinPageWidth)
    {
        int max = MaxColumnsFor(available, slot, minPage);
        return Math.Clamp(wanted, Math.Min(MinColumnsFor(slot), max), max);
    }

    /// <summary>The column count nearest to a dragged list width (before the window's limits).</summary>
    public static int ColumnsAt(double width, double slot) =>
        slot <= 0 ? DefaultColumns
        : Math.Clamp((int)Math.Round((width - PadLeft - PadRight) / slot, MidpointRounding.AwayFromZero), 1, MaxColumns);

    /// <summary>
    /// The cover a controller moves to in the grid, or null when there's none that way (the edge of the grid).
    /// Down from the last full row goes to the last cover when the row below is shorter.
    /// </summary>
    public static int? Step(int index, int count, int columns, int dx, int dy)
    {
        if (count <= 0 || columns <= 0) return null;
        if (index < 0) return 0;
        if (dx != 0)
        {
            int col = index % columns + dx;
            int next = index + dx;
            return col < 0 || col >= columns || next < 0 || next >= count ? null : next;
        }
        int target = index + dy * columns;
        if (target < 0) return null;
        if (target < count) return target;
        return index / columns < (count - 1) / columns ? count - 1 : null;
    }

    /// <summary>The saved position; settings from before the side positions only have "covers at the bottom".</summary>
    public static SpotlightListPosition ParsePosition(string? saved, bool oldAtBottom) =>
        Enum.TryParse<SpotlightListPosition>(saved, true, out var p) && Enum.IsDefined(p) ? p
        : oldAtBottom ? SpotlightListPosition.Bottom : SpotlightListPosition.Top;

    public static SpotlightPageAlign ParseAlign(string? saved) =>
        Enum.TryParse<SpotlightPageAlign>(saved, true, out var a) && Enum.IsDefined(a) ? a : SpotlightPageAlign.Center;
}
