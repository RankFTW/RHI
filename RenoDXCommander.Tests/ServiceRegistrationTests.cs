using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>
/// Every service the app resolves by type must be registered in App.xaml.cs. A missing one only fails
/// when that code runs (IAddonPackService broke switching an installed Feeder to Latest).
/// </summary>
public class ServiceRegistrationTests
{
    private static string AppFolder([CallerFilePath] string thisFile = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "RenoDXCommander"));

    [Fact]
    public void EveryResolvedServiceIsRegistered()
    {
        var app = AppFolder();
        var registered = Regex.Matches(File.ReadAllText(Path.Combine(app, "App.xaml.cs")), @"\.Add(?:Singleton|Transient|Scoped)<([\w.]+)")
            .Select(m => ShortName(m.Groups[1].Value)).ToHashSet();

        var sep = Path.DirectorySeparatorChar;
        var missing = new SortedSet<string>();
        int resolved = 0;
        foreach (var file in Directory.EnumerateFiles(app, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{sep}obj{sep}") || file.Contains($"{sep}bin{sep}")) continue;
            foreach (Match m in Regex.Matches(File.ReadAllText(file), @"\.Get(?:Required)?Service<([\w.]+)>\("))
            {
                resolved++;
                var type = ShortName(m.Groups[1].Value);
                if (!registered.Contains(type)) missing.Add($"{type} ({Path.GetFileName(file)})");
            }
        }

        Assert.True(resolved > 50, $"Only {resolved} lookups found: the search no longer matches the code");
        Assert.Empty(missing);
    }

    private static string ShortName(string type) => type[(type.LastIndexOf('.') + 1)..];
}
