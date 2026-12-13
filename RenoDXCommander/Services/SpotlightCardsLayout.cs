namespace RenoDXCommander.Services;

/// <summary>Which of Spotlight's always-visible cards (achievements…) are on show. Where they go is SpotlightPageLayout.</summary>
public static class SpotlightCardsLayout
{
    /// <summary>The cards that are shown, as saved ("Achievements,HowLongToBeat").</summary>
    public static List<string> Parse(string? saved) =>
        (saved ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}
