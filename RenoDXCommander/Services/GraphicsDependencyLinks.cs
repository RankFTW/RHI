using System.Text.Json;
using System.Security.Cryptography;
using RenoDXCommander.Models;
using API = RenoDXCommander.Models.GraphicsApiType;

namespace RenoDXCommander.Services;

// Records the dependency edge, not the converter's files. The converter service owns
// its own transaction and receipt. A pending edge is written before that service runs.
internal sealed record GraphicsDependencyLink(string Plugin, string Executable, API Original, string Route,
    int Bits, bool Created, bool Pending, Dictionary<string, string>? Files = null);
internal static class GraphicsDependencyLinks
{
    internal const string Name = ".rhi-graphics-dependencies.json";
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    private static string PathIn(string folder)
    {
        string path = Path.Combine(folder, Name);
        if (File.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("The graphics dependency record is a linked file.");
        return path;
    }

    internal static GraphicsDependencyLink[] Read(string folder)
    {
        string path = PathIn(folder);
        if (!File.Exists(path)) return [];
        var links = JsonSerializer.Deserialize<GraphicsDependencyLink[]>(File.ReadAllText(path), Options)
            ?? throw new InvalidDataException("Invalid graphics dependency record.");
        if (links.Any(link => string.IsNullOrWhiteSpace(link.Plugin) || link.Executable != Path.GetFileName(link.Executable)
            || link.Bits is not (32 or 64) || link.Files?.Any(pair => FileHelper.SafeCombine(folder, pair.Key) == null || pair.Value.Length != 64) == true || !GraphicsDependencyPlanner.Routes.Any(route =>
                route.Id == link.Route && route.SourceApis.Contains(link.Original) && route.Bits.Contains(link.Bits))))
            throw new InvalidDataException("Invalid graphics dependency record.");
        return links;
    }

    internal static bool HasPending(string folder) => Read(folder).Any(link => link.Pending);

    internal static void Put(string folder, GraphicsDependencyLink link)
    {
        var entries = Read(folder).Where(old => old.Plugin != link.Plugin).Append(link).ToArray();
        Save(folder, entries);
    }

    internal static void Forget(string folder, string plugin)
    {
        var links = Read(folder);
        var removed = links.FirstOrDefault(link => link.Plugin == plugin);
        var remaining = links.Where(link => link.Plugin != plugin).ToArray();
        if (removed?.Created == true)
        {
            int share = Array.FindIndex(remaining, e => e.Route == removed.Route);
            if (share >= 0) remaining[share] = remaining[share] with { Created = true, Files = removed.Files };
        }
        Save(folder, remaining);
    }

    internal static bool Matches(string folder, GraphicsDependencyLink link)
    {
        if (link.Files == null || link.Files.Count == 0) return false;
        return link.Files.All(pair =>
        {
            var path = FileHelper.SafeCombine(folder, pair.Key);
            if (path == null || !File.Exists(path) || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) return false;
            using var stream = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(stream)).Equals(pair.Value, StringComparison.OrdinalIgnoreCase);
        });
    }

    internal static bool MayRemove(string folder, GraphicsDependencyLink link)
    {
        if (!link.Created || Read(folder).Any(other => other.Plugin != link.Plugin && other.Route == link.Route)) return false;
        var manifest = RhiInstallManifest.Read(folder, out var status);
        if (status is not (RhiInstallManifest.ReadStatus.Ok or RhiInstallManifest.ReadStatus.Missing)) return false;
        if (manifest == null) return true;
        // Only another owner of the converter's actual files makes this a shared dependency.
        // During rollback the pending edge may not yet contain final hashes.
        IEnumerable<string> files = link.Files?.Keys.AsEnumerable() ?? (link.Route == "dxvk-dx8"
            ? new[] { "d3d8.dll", "d3d9.dll", "dxvk.conf" }
            : link.Route == "d3d8to9" ? new[] { "d3d8.dll" } : link.Original switch
            {
                API.DirectDraw => new[] { "DDraw.dll", "D3DImm.dll", "dgVoodoo.conf" },
                API.DirectX8 => new[] { "D3D8.dll", "dgVoodoo.conf" },
                API.DirectX9 => new[] { "D3D9.dll", "dgVoodoo.conf" },
                API.Glide => new[] { "Glide.dll", "Glide2x.dll", "Glide3x.dll", "dgVoodoo.conf" },
                _ => Array.Empty<string>()
            });
        var owned = files.Select(p => p.Replace('\\', '/')).ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool Contains(string path) => owned.Contains(path.Replace('\\', '/'));
        bool Other(string plugin) => !plugin.Equals(link.Plugin, StringComparison.OrdinalIgnoreCase);
        return !manifest.Files.Any(Contains) && !manifest.Components.Any(pair => Other(pair.Key) && pair.Value.Files.Any(Contains))
            && !manifest.SharedFiles.Any(pair => Contains(pair.Key) && pair.Value.Any(Other));
    }

    private static void Save(string folder, GraphicsDependencyLink[] links)
    {
        string path = PathIn(folder);
        if (links.Length == 0) { File.Delete(path); return; }
        var tx = new NrNexusInstallTransaction(CrashReporter.Log);
        try { tx.WriteBytes(path, JsonSerializer.SerializeToUtf8Bytes(links, Options)); }
        catch { tx.Rollback(); throw; }
        tx.Commit();
    }
}
