// ReleaseVersions.cs -- orders two release names ("v2.5.0", "2.4.0", "FrameWarp-2.5.0", "20260813",
// "0.9.8-beta2") so update checks can tell newer from older. Used by PulledReleases: an update check must never
// move a component to an older release on its own (an author pulling a release makes GitHub's "latest" go back).

using System.Text.RegularExpressions;

namespace RenoDXCommander.Services;

internal static class ReleaseVersions
{
    // Optional text prefix ("v", "FrameWarp-", "Release "), a dotted number, optional suffix after a separator
    private static readonly Regex Shape = new(
        @"^[A-Za-z][A-Za-z _\-]*?(?=\d)|^(?=\d)", RegexOptions.CultureInvariant);
    private static readonly Regex Number = new(
        @"^(\d+(?:\.\d+)*)(?:[-+_ ](.*))?$", RegexOptions.CultureInvariant);

    /// <summary>
    /// Compares two release names: negative = <paramref name="a"/> is older, 0 = the same release, positive =
    /// newer, null = can't tell (a hash, a name without a number, or two different pre-release suffixes).
    /// </summary>
    public static int? Compare(string? a, string? b)
    {
        if (!TryParse(a, out var pa, out var sa) || !TryParse(b, out var pb, out var sb)) return null;
        int n = Math.Max(pa.Length, pb.Length);
        for (int i = 0; i < n; i++)
        {
            long x = i < pa.Length ? pa[i] : 0, y = i < pb.Length ? pb[i] : 0;
            if (x != y) return x < y ? -1 : 1;
        }
        // Same numbers: the plain release is newer than its pre-release ("2.5.0" > "2.5.0-beta1")
        if (sa.Length == 0 && sb.Length == 0) return 0;
        if (sa.Length == 0) return 1;
        if (sb.Length == 0) return -1;
        return string.Equals(sa, sb, StringComparison.OrdinalIgnoreCase) ? 0 : null;
    }

    /// <summary>True only when <paramref name="candidate"/> is known to be older than <paramref name="current"/>.</summary>
    public static bool IsOlder(string? candidate, string? current) => Compare(candidate, current) is < 0;

    internal static bool TryParse(string? s, out long[] parts, out string suffix)
    {
        parts = Array.Empty<long>();
        suffix = "";
        if (string.IsNullOrWhiteSpace(s)) return false;
        var t = s.Trim();
        var prefix = Shape.Match(t);
        if (!prefix.Success) return false;
        var m = Number.Match(t[prefix.Length..]);
        if (!m.Success) return false;
        var nums = m.Groups[1].Value.Split('.');
        parts = new long[nums.Length];
        for (int i = 0; i < nums.Length; i++)
            if (!long.TryParse(nums[i], System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out parts[i]))
                return false;
        suffix = m.Groups[2].Success ? m.Groups[2].Value.Trim() : "";
        return true;
    }
}
