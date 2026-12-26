using System.Diagnostics;
using Api = RenoDXCommander.Models.GraphicsApiType;

namespace RenoDXCommander.Services;

public static partial class GraphicsApiDetector
{
    // Source's executable can be a thin launcher. Follow the selected renderer
    // rather than inferring a path from the title, the store or the EXE name.
    internal sealed record SourceRenderer(string Module, string? Proxy, bool BuiltInDxvk)
    {
        internal string DirectoryIn(string root) => Path.GetDirectoryName(Path.Combine(root, Module))!;
        internal bool MatchesFolder(string root, string folder) => InstallFolderMover.SamePath(root, folder)
            || InstallFolderMover.SamePath(DirectoryIn(root), folder);
    }

    private static readonly string[] SourcePrefixes = ["", "bin/", "bin/win64/"];

    internal static bool SourceProxyPath(string relative)
    {
        var path = relative.Replace('\\', '/').ToLowerInvariant();
        return SourcePrefixes.Any(prefix => path.StartsWith(prefix, StringComparison.Ordinal)
            && path[prefix.Length..] is "d3d9.dll" or "d3d11.dll" or "dxgi.dll");
    }

    internal static string? SourceParent(string folder)
    {
        var path = Path.TrimEndingDirectorySeparator(folder);
        if (Path.GetFileName(path).Equals("win64", StringComparison.OrdinalIgnoreCase))
            path = Path.GetDirectoryName(path) ?? "";
        return Path.GetFileName(path).Equals("bin", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(path) : null;
    }

    private static bool LinkedSourceDirectory(string root, string prefix) =>
        File.GetAttributes(Path.Combine(root, prefix)).HasFlag(FileAttributes.ReparsePoint)
        || (prefix == "bin/win64/" && File.GetAttributes(Path.Combine(root, "bin")).HasFlag(FileAttributes.ReparsePoint));

    internal static bool HasSourceModule(string folder) =>
        File.Exists(Path.Combine(folder, "shaderapidx9.dll")) ||
        File.Exists(Path.Combine(folder, "shaderapidx11.dll")) ||
        File.Exists(Path.Combine(folder, "rendersystemdx11.dll")) ||
        File.Exists(Path.Combine(folder, "shaderapivk.dll"));

    internal static bool IsSourceGameExe(string path)
    {
        var name = Path.GetFileName(path);
        return !CustomGameExeScorer.IsNeverGameExe(name)
            && name.ToLowerInvariant() is not ("vbsp.exe" or "vrad.exe" or "vvis.exe" or "studiomdl.exe" or "vconsole.exe"
                or "vpk.exe" or "vtex.exe" or "hammer.exe" or "hlmv.exe" or "hlfaceposer.exe" or "srcds.exe" or "bspzip.exe");
    }

    internal static bool HasSourceRenderers(string root) => SourcePrefixes.Any(p =>
        HasSourceModule(Path.Combine(root, p)) && !LinkedSourceDirectory(root, p));

    internal static IEnumerable<string> SourceExecutables(string root, string? rendererFolder = null)
    {
        bool nested = rendererFolder != null && SourceParent(rendererFolder) is { } parent
            && InstallFolderMover.SamePath(root, parent) && HasSourceModule(rendererFolder);
        bool win64 = nested && InstallFolderMover.SamePath(Path.Combine(root, "bin/win64"), rendererFolder!);
        IEnumerable<string> In(string path) =>
            Directory.EnumerateFiles(path, "*.exe", SearchOption.TopDirectoryOnly).Where(IsSourceGameExe)
                .Where(p => !File.GetAttributes(p).HasFlag(FileAttributes.ReparsePoint)
                    && ReadImports(p) is { IsDll: false, Bits: 32 or 64 } image && (!win64 || image.Bits == 64));
        var candidates = In(root);
        if (nested && !LinkedSourceDirectory(root, win64 ? "bin/win64/" : "bin/"))
            candidates = candidates.Concat(In(rendererFolder!));
        return candidates;
    }

    internal static string? UniqueSourceExecutable(string root, string? rendererFolder = null)
    {
        var candidates = SourceExecutables(root, rendererFolder).Take(2).ToArray();
        return candidates.Length == 1 ? candidates[0] : null;
    }

    internal static bool LoadsSourceRenderer(string exe, string folder)
    {
        if (Path.GetDirectoryName(exe) is not { } root || File.GetAttributes(exe).HasFlag(FileAttributes.ReparsePoint))
            return false;
        foreach (var api in new[] { Api.DirectX11, Api.DirectX9, Api.Vulkan })
        {
            try
            {
                if (SourceRoute(exe, api) is { } route && RecordRename.SamePath(route.DirectoryIn(root), folder))
                    return true;
            }
            catch (InvalidDataException) { } // An invalid optional renderer does not rule out the others.
        }
        return false;
    }

    // Identify the renderer independently of installed components. The caller
    // needs that evidence even when it must restore a cached card to the EXE root.
    internal static string? NativeSourceFolder(string root)
    {
        var bin = Path.Combine(root, "bin");
        static bool HasDx11(string dir) => File.Exists(Path.Combine(dir, "shaderapidx11.dll"))
            || File.Exists(Path.Combine(dir, "rendersystemdx11.dll"));
        if (!Directory.Exists(bin) || !(HasDx11(bin) || HasDx11(Path.Combine(bin, "win64")))) return null;
        try
        {
            if (UniqueSourceExecutable(root) is not { } exe || ReadImports(exe) is not { Bits: 64 } image
                || image.Regular.Any(api => api != Api.DirectX11)
                || SourceRoute(exe, Api.DirectX11) is not { } route) return null;
            var folder = route.DirectoryIn(root);
            if (InstallFolderMover.SamePath(folder, root) || UniqueSourceExecutable(root, folder) == null
                || SourceRoute(exe, Api.DirectX9)?.MatchesFolder(root, folder) == false
                || SourceRoute(exe, Api.Vulkan)?.MatchesFolder(root, folder) == false) return null;
            return folder;
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return null; // Ambiguous or unreadable renderer. Leave the detected folder alone.
        }
    }

    internal static SourceRenderer? SourceRoute(string exe, Api api)
    {
        if (api is not (Api.DirectX9 or Api.DirectX11 or Api.Vulkan)
            || Path.GetDirectoryName(exe) is not { Length: > 0 } root) return null;
        return FindSourceRenderer(root, api, 0, exe);
    }

    // A DX11 renderer can import only d3d11.dll. The API badge alone would
    // incorrectly switch that proxy back to dxgi.dll on the next refresh.
    internal static string? SourceDx11Host(string folder)
    {
        if (!File.Exists(Path.Combine(folder, "shaderapidx11.dll"))
            && !File.Exists(Path.Combine(folder, "rendersystemdx11.dll"))) return null;
        var root = SourceParent(folder) ?? folder;
        var route = FindSourceRenderer(root, Api.DirectX11, 64, null);
        return route?.Proxy != null && RecordRename.SamePath(route.DirectoryIn(root), folder)
            ? Path.GetFileName(route.Proxy) : null;
    }

    // A manual installation has no RHI receipt identifying a particular EXE.
    // Reuse the same module/import checks with the installed front end's bitness.
    internal static IEnumerable<string> InstalledSourceProxies(string root, string folder, int bits)
    {
        foreach (var api in new[] { Api.DirectX9, Api.DirectX11 })
        {
            SourceRenderer? route;
            try { route = FindSourceRenderer(root, api, bits, null); }
            catch (InvalidDataException) { continue; } // Missing or mismatched optional renderer
            if (route?.Proxy != null && RecordRename.SamePath(route.DirectoryIn(root), folder))
                yield return route.Proxy;
        }
    }

    private static SourceRenderer? FindSourceRenderer(string root, Api api, int bits, string? exe)
    {
        string[] names = api switch
        {
            Api.DirectX9 => ["shaderapidx9.dll"],
            Api.DirectX11 => ["shaderapidx11.dll", "rendersystemdx11.dll"],
            _ => ["shaderapivk.dll"],
        };
        SourceRenderer? result = null;
        bool candidate = false;
        foreach (string prefix in SourcePrefixes)
        foreach (string name in names)
        {
            var relative = prefix + name;
            var path = Path.Combine(root, relative);
            var runtime = Path.Combine(root, prefix + "dxvk_d3d9.dll");
            var present = File.Exists(path);
            if (!present && !(api == Api.Vulkan && File.Exists(runtime))) continue;
            if (bits == 0)
            {
                if (exe == null || !IsSourceGameExe(exe) || ReadImports(exe) is not { IsDll: false, Bits: 32 or 64 } image)
                    throw new InvalidDataException("Select the game EXE for this renderer.");
                bits = image.Bits;
            }
            if (prefix == "bin/win64/" && bits != 64) continue;
            candidate = true;
            if (!present || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)
                || LinkedSourceDirectory(root, prefix)
                || ReadImports(path) is not { IsDll: true } module || module.Bits != bits) continue;
            string? proxy;
            bool builtin = api == Api.Vulkan && module.ImportsDxvkD3D9;
            if (builtin)
            {
                if (!File.Exists(runtime)
                    || File.GetAttributes(runtime).HasFlag(FileAttributes.ReparsePoint)
                    || ReadImports(runtime) is not { IsDll: true } dxvk || dxvk.Bits != bits
                    || !dxvk.Regular.Contains(Api.Vulkan)) continue;
                var version = FileVersionInfo.GetVersionInfo(runtime);
                if (version.ProductName != "DXVK" || version.FileDescription != "Direct3D 9 Runtime") continue;
                proxy = null;
            }
            else if (api == Api.Vulkan)
            {
                if (!module.Regular.Contains(Api.Vulkan)) continue;
                proxy = null;
            }
            else
            {
                if (!module.All.Contains(api)) continue;
                proxy = prefix + (api == Api.DirectX9 ? "d3d9.dll" : module.HasDxgi ? "dxgi.dll" : "d3d11.dll");
            }
            if (result != null)
                throw new InvalidDataException($"Multiple matching renderers for {api}. Check {result.Module} and {relative}.");
            result = new(relative, proxy, builtin);
        }
        if (candidate && result == null)
            throw new InvalidDataException($"No matching {api} renderer. Check the game modules and their architecture.");
        if (result is { BuiltInDxvk: true })
        {
            // The loader may resolve this import from the EXE directory before the renderer's directory.
            foreach (string prefix in SourcePrefixes)
            {
                if (prefix + "shaderapivk.dll" == result.Module || (prefix == "bin/win64/" && bits != 64)) continue;
                var other = Path.Combine(root, prefix + "dxvk_d3d9.dll");
                if (File.Exists(other) && (File.GetAttributes(other).HasFlag(FileAttributes.ReparsePoint)
                    || LinkedSourceDirectory(root, prefix) || ReadImports(other) is { IsDll: true } image && image.Bits == bits))
                    throw new InvalidDataException("Multiple possible dxvk_d3d9.dll locations. Check the game folder and bin.");
            }
        }
        return result;
    }
}
