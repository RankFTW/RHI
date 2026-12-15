using System.Collections;
using System.Reflection;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>
/// Every per-game collection in <see cref="GameNameService"/> must follow a rename. The test finds the
/// collections by reflection, so a new per-game field that RenameGame doesn't move fails here instead of
/// silently losing the setting when a user renames a game.
/// </summary>
public class RenameGameCoverageTests
{
    private const string OldName = "Old Game";
    private const string NewName = "New Game";
    private const string Store = "Steam";

    /// <summary>
    /// Fields that are deliberately not moved by RenameGame. Only add a field here with a reason:
    /// anything keyed by game name (with or without "|Store") belongs in RenameGame.
    /// </summary>
    private static readonly Dictionary<string, string> NotPerGame = new()
    {
        ["_gameRenames"] = "keyed by install folder, not by name; RenameGame writes the new name into it",
        ["_manifestNameMappingKeys"] = "keys of manifest name mappings (detected names), rebuilt from the manifest",
        ["_originalDetectedNames"] = "keyed by the current name and rebuilt by ApplyGameRenames on every scan",
    };

    private static IEnumerable<FieldInfo> GameCollections() =>
        typeof(GameNameService)
            .GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            .Where(f => IsStringSet(f.FieldType) || IsStringKeyedDict(f.FieldType));

    private static bool IsStringSet(Type t) => t == typeof(HashSet<string>);

    private static bool IsStringKeyedDict(Type t) =>
        t.IsGenericType && t.GetGenericTypeDefinition() == typeof(Dictionary<,>)
        && t.GetGenericArguments()[0] == typeof(string);

    private static object SampleValue(Type t)
    {
        if (t == typeof(string)) return "value";
        if (t == typeof(bool)) return true;
        if (t.IsValueType) return Convert.ChangeType(1, t);
        return Activator.CreateInstance(t)!; // List<string>, Dictionary<string,string>
    }

    /// <summary>Seeds both key shapes: "Old Game|Steam" (composite) and "Old Game" (name-only).</summary>
    private static void Seed(object collection, Type type)
    {
        if (collection is HashSet<string> set)
        {
            set.Add($"{OldName}|{Store}");
            set.Add(OldName);
            set.Add($"Unrelated|{Store}");
            return;
        }
        var dict = (IDictionary)collection;
        var valueType = type.GetGenericArguments()[1];
        dict[$"{OldName}|{Store}"] = SampleValue(valueType);
        dict[OldName] = SampleValue(valueType);
        dict[$"Unrelated|{Store}"] = SampleValue(valueType);
    }

    private static IEnumerable<string> Keys(object collection) =>
        collection is HashSet<string> set ? set : ((IDictionary)collection).Keys.Cast<string>();

    [Fact]
    public void Reflection_FindsThePerGameCollections()
    {
        // Guards the test itself: if the field shapes change and reflection finds nothing, the
        // coverage test below would pass vacuously.
        var names = GameCollections().Select(f => f.Name).ToList();
        Assert.True(names.Count >= 80, $"Only {names.Count} collections found");
        Assert.Contains("_hiddenGames", names);
        Assert.Contains("_perGameShaderSelection", names);
        Assert.Contains("_osIniEdits", names);
        Assert.Contains("_nameMappings", names);
        foreach (var excluded in NotPerGame.Keys)
            Assert.Contains(excluded, names); // a stale exclusion should be removed from the list
    }

    [Fact]
    public void RenameGame_MovesEveryPerGameCollection()
    {
        var aux = InstallFolderMigrationTests.FakeStore.Create<IAuxInstallService>(out _);
        var dll = InstallFolderMigrationTests.FakeStore.Create<IDllOverrideService>(out var dllCalls);
        var svc = new GameNameService(null!, null!, aux, null!);

        var fields = GameCollections().Where(f => !NotPerGame.ContainsKey(f.Name)).ToList();
        foreach (var f in fields)
        {
            var collection = f.GetValue(svc);
            Assert.NotNull(collection);
            Seed(collection!, f.FieldType);
        }

        svc.RenameGame(OldName, NewName, new List<GameCardViewModel>(), new List<DetectedGame>(), dll, Store);

        var notMoved = new List<string>();
        foreach (var f in fields)
        {
            var keys = Keys(f.GetValue(svc)!).ToList();
            bool movedComposite = keys.Contains($"{NewName}|{Store}", StringComparer.OrdinalIgnoreCase)
                && !keys.Contains($"{OldName}|{Store}", StringComparer.OrdinalIgnoreCase);
            bool movedName = keys.Contains(NewName, StringComparer.OrdinalIgnoreCase)
                && !keys.Contains(OldName, StringComparer.OrdinalIgnoreCase);
            if (!movedComposite && !movedName) notMoved.Add(f.Name);
            Assert.Contains($"Unrelated|{Store}", keys, StringComparer.OrdinalIgnoreCase);
        }

        Assert.True(notMoved.Count == 0,
            "GameNameService.RenameGame doesn't move these per-game collections (add rename.MoveKeys / "
            + "rename.MoveName for them, or list them in NotPerGame with a reason): " + string.Join(", ", notMoved));
        Assert.Contains(nameof(IDllOverrideService.MigrateOverride), dllCalls.Calls);
    }
}
