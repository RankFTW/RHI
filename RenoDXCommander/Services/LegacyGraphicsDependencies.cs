using System.Text;
using RenoDXCommander.Models;
using API = RenoDXCommander.Models.GraphicsApiType;

namespace RenoDXCommander.Services;

public partial class DgVoodooService
{
    // A prepared, verified package is reusable by both the Extras installer and a plugin dependency.
    internal async Task<string> PrepareLegacyArchiveAsync(string exe, API api, LegacyGraphicsRoute route,
        CancellationToken token = default)
    {
        var install = await Task.Run(() => PreviewLegacy(exe, api, route), token).ConfigureAwait(false);
        var package = route == LegacyGraphicsRoute.D3D8To9 ? D3D8To9 : DgPackages[0];
        string cached = route == LegacyGraphicsRoute.D3D8To9
            ? RhiPaths.Combine("dgvoodoo", $"d3d8to9_{package.Version}.dll")
            : GetCachedZipPath(package.Version);
        var bytes = await PackageBytesAsync(package, File.Exists(cached) ? cached : null, token).ConfigureAwait(false);
        // Check the exact requested archive members and architecture before changing the game.
        _ = Payload(install, bytes);
        if (!File.Exists(cached))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(cached)!);
            var scratch = cached + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                WriteNew(scratch, bytes);
                File.Move(scratch, cached);
            }
            catch (IOException) when (Matches(cached, package.Digest)) { }
            finally { File.Delete(scratch); }
        }
        return cached;
    }

    private static string? ConfigValue(string config, string section, string key)
    {
        string? result = null;
        bool active = false;
        foreach (string line in File.ReadLines(config))
        {
            string text = line.Trim();
            if (text.StartsWith('[') && text.EndsWith(']'))
                active = text[1..^1].Equals(section, StringComparison.OrdinalIgnoreCase);
            if (!active) continue;
            int equals = text.IndexOf('=');
            if (equals <= 0 || !text[..equals].Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) continue;
            if (result != null) throw new InvalidDataException("Ambiguous graphics wrapper configuration.");
            result = text[(equals + 1)..].Trim();
        }
        return result;
    }

    // A foreign but known official converter can be borrowed, without creating an ownership receipt.
    // Its current config is pinned by the Bridge receipt instead of being rewritten.
    internal static LegacyGraphicsInstall? VerifiedBorrowedLegacy(string exe, API api)
    {
        if (api is not (API.DirectDraw or API.DirectX8 or API.DirectX9 or API.Glide)) return null;
        string directory = GameFolder(Path.GetDirectoryName(exe)!);
        if (HasLegacyInstall(directory)) return null;
        string config = GameFile(directory, ConfFile);
        if (api == API.DirectX8 && !File.Exists(config) && Matches(GameFile(directory, "D3D8.dll"), D3D8To9.Digest))
            return Identify(exe, api, LegacyGraphicsRoute.D3D8To9, false);
        if (!File.Exists(config) || new FileInfo(config).Length > 1024 * 1024) return null;
        string? output = ConfigValue(config, "General", "OutputAPI");
        if ((api != API.Glide && !string.Equals(ConfigValue(config, "DirectX", "DisableAndPassThru"), "false", StringComparison.OrdinalIgnoreCase))
            || output == null) return null;
        var route = output.StartsWith("d3d11_fl", StringComparison.OrdinalIgnoreCase) ? LegacyGraphicsRoute.DgVoodoo11
            : output.StartsWith("d3d12_fl", StringComparison.OrdinalIgnoreCase) ? LegacyGraphicsRoute.DgVoodoo12 : (LegacyGraphicsRoute?)null;
        if (route == null) return null;
        var plan = Identify(exe, api, route.Value, false);
        return plan.Files.Where(name => name != ConfFile)
            .All(name => Matches(GameFile(directory, name), ExpectedHash(plan, name))) ? plan : null;
    }
}
