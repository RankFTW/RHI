// ReservedDllNames.cs -- proxy DLL names RHI must never install anything as in a given game, because
// another mod needs them and RHI can't see that mod's file. Cyberpunk 2077: Cyber Engine Tweaks loads
// as version.dll and RED4ext as winmm.dll, and players who use Mod Organizer 2 have them only in MO2's
// virtual file system, so the game folder looks free (reported on Discord, Nov 2026).
// Every DLL name picker, default name and automatic "first free name" choice checks this list.

namespace RenoDXCommander.Services;

public static class ReservedDllNames
{
    private static readonly Dictionary<string, Dictionary<string, string>> ByGame = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Cyberpunk 2077"] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["version.dll"] = "Cyber Engine Tweaks",
            ["winmm.dll"]   = "RED4ext",
        },
    };

    private static readonly IReadOnlyDictionary<string, string> None =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Reserved names for <paramref name="gameName"/> (name → the mod that needs it). Empty for most games.</summary>
    public static IReadOnlyDictionary<string, string> For(string? gameName)
        => !string.IsNullOrEmpty(gameName) && ByGame.TryGetValue(gameName, out var names) ? names : None;

    /// <summary>The mod <paramref name="dllName"/> is reserved for in this game (file name only, any case), or null.</summary>
    public static string? ReservedBy(string? gameName, string? dllName)
    {
        if (string.IsNullOrEmpty(dllName)) return null;
        return For(gameName).TryGetValue(Path.GetFileName(dllName), out var mod) ? mod : null;
    }

    public static bool IsReserved(string? gameName, string? dllName) => ReservedBy(gameName, dllName) != null;

    /// <summary>"version.dll is kept free for Cyber Engine Tweaks in Cyberpunk 2077." for messages and logs.</summary>
    public static string Explain(string? gameName, string dllName)
        => $"{Path.GetFileName(dllName)} is kept free for {ReservedBy(gameName, dllName) ?? "another mod"} in {gameName} "
         + "(it may be installed through Mod Organizer 2, where RHI can't see it).";

    /// <summary><paramref name="names"/> without the ones reserved in this game, order kept.</summary>
    public static IEnumerable<string> Allowed(string? gameName, IEnumerable<string> names)
    {
        var reserved = For(gameName);
        return reserved.Count == 0 ? names : names.Where(n => !reserved.ContainsKey(Path.GetFileName(n)));
    }
}
