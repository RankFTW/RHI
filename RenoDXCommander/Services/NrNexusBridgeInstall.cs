using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RenoDXCommander.Models;
using Kit = RenoDXCommander.Services.NrNexusBridgePackage;

namespace RenoDXCommander.Services;

internal sealed record NrNexusLaunchProfile(string ExePath, string? LayerDirectory, int Bits, bool DpiAware,
    string? WsiDirectory = null, bool BuiltInDxvk = false, GraphicsApiType SourceApi = GraphicsApiType.Unknown,
    string? SourceModule = null)
{
    internal bool SourceRenderer => SourceApi != GraphicsApiType.Unknown || BuiltInDxvk;
}

/// <summary>The selected game owns one architecture-matched front end. The x64 host,
/// models and effect stay in the private Carrier directory.</summary>
internal static partial class NrNexusBridgeInstall
{
    internal const string Carrier = "NR-Nexus-Carrier";
    private const string Receipt = Carrier + "/rhi-bridge-install.json";
    private const string Marker = Carrier + "/NR-Nexus/rhi-nr-nexus.txt";
    private const string Component = NrNexusService.Component;
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
    internal sealed record Target(string Executable, GraphicsApiType Original, GraphicsApiType Renderer, int Bits, string? Proxy,
        Dictionary<string, string> Converters, string? AddonDirectory = null, bool Standalone = false, bool BorrowedHost = false,
        bool BuiltInDxvk = false, string? SourceModule = null, bool SourceD3D9Early = false)
    {
        internal string RendererPrefix => (SourceModule ?? Proxy) switch
        {
            string path when path.StartsWith("bin/win64/", StringComparison.Ordinal) => "bin/win64/",
            string path when path.StartsWith("bin/", StringComparison.Ordinal) => "bin/",
            _ => "",
        };
        internal bool UsesBin => RendererPrefix.Length != 0;
        internal bool BinProxy => UsesBin && Proxy != null;
        internal string? BasePath => !BinProxy ? null : RendererPrefix == "bin/win64/" ? "../.." : "..";
        internal string AddonFile(string name) => AddonDirectory == null ? name : AddonDirectory + "/" + name;
        internal string Front => AddonFile(Frontend(Bits));
        internal bool Wsi => Standalone && Renderer == GraphicsApiType.Vulkan;
        internal bool SourceD3D9 => Original == GraphicsApiType.DirectX9 && Renderer == GraphicsApiType.DirectX9
            && Converters.Count == 0 && SourceModule == RendererPrefix + "shaderapidx9.dll";
        internal string? Early => Standalone && (Renderer == GraphicsApiType.OpenGL || SourceD3D9Early ||
            (Wsi && (BuiltInDxvk || Converters.Count != 0)))
            ? $"nexus-wgl{Bits}.dll" : null;
        internal string? ProxyLibrary => !Standalone ? null : Renderer switch
        {
            GraphicsApiType.DirectX10 => "nexus-dx10.dll",
            GraphicsApiType.OpenGL => AddonFile(Early!),
            _ => null,
        };
    }
    private sealed record Record(int Schema, Target Game, string Version, string Revision, Dictionary<string, string> Files,
        bool AddedBasePath = false, IniEdits? Edits = null);
    internal static string Frontend(int bits) => $"renodx-dlss5-bridge.addon{bits}";
    private static string Digest(string path)
    {
        using var input = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(input));
    }

    // Source mods can give a card the renderer folder as its installation path.
    // An existing Bridge belongs to its parent only if its receipt binds that bin.
    internal static string InstalledRoot(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || File.Exists(Path.Combine(folder, Receipt))) return folder;
        if (GraphicsApiDetector.SourceParent(folder) is not { Length: > 0 } parent
            || !File.Exists(Path.Combine(parent, Receipt))) return folder;
        try { return InstallFolderMover.SamePath(folder, Path.Combine(parent, Load(parent).Game.RendererPrefix)) ? parent : folder; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return folder; }
    }

    internal static bool IsPresent(string root) =>
        !string.IsNullOrWhiteSpace(root) && File.Exists(Path.Combine(InstalledRoot(root), Receipt));

    // Also recognise incomplete records. Never let an old manual-install fallback
    // remove the entire directory after the manifest or receipt went missing.
    internal static bool HasLayout(string root) =>
        NrNexusBridgeRecovery.HasPending(root) || IsPresent(root) || File.Exists(Path.Combine(root, Frontend(32))) || File.Exists(Path.Combine(root, Frontend(64)))
        || RhiInstallManifest.GetComponentFiles(root, Component).Any(f => Names.Equals(f.Replace('\\', '/'), Receipt));

    internal static bool IsInstalled(string root)
    {
        if (!IsPresent(root)) return false;
        try
        {
            root = GameRoot(root);
            var record = Load(root);
            if (record.Game.Proxy == null)
                NrNexusBridgeLaunch.CheckLayerDirectory(Inside(GameRoot(root), Carrier + "/Vulkan"), record.Game.Bits);
            if (record.Game.Wsi)
                NrNexusBridgeLaunch.CheckLayerDirectory(Inside(GameRoot(root), Carrier + "/VulkanWSI"), record.Game.Bits, wsi: true);
            // A borrowed proxy is not part of the installation inventory. The user
            // can still remove our files after losing or changing that dependency.
            return Required(record.Game).All(rel => File.Exists(Path.Combine(root, rel)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        { return false; }
    }

    internal static string? ReadVersion(string root)
    {
        if (!IsPresent(root)) return null;
        try { return Load(InstalledRoot(root)).Version; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        { return null; }
    }

    internal static GraphicsApiType ReadApi(string root)
    {
        if (!IsPresent(root)) return GraphicsApiType.Unknown;
        try { return Load(InstalledRoot(root)).Game.Renderer; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        { return GraphicsApiType.Unknown; }
    }

    private static string Inside(string root, string rel)
    {
        Kit.CheckRelative(rel, gameFile: true);
        var target = FileHelper.SafeCombine(root, rel) ?? throw new InvalidDataException("Unsafe NR Nexus path.");
        for (var cur = target; cur != null && !Names.Equals(cur, root); cur = Path.GetDirectoryName(cur))
            if (Path.Exists(cur) && File.GetAttributes(cur).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException($"NR Nexus cannot replace a link: {rel}.");
        return target;
    }

    private static string GameRoot(string path)
    {
        path = InstalledRoot(path);
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (!Path.IsPathFullyQualified(path) || !Directory.Exists(root) || Directory.GetParent(root) == null ||
            root.Split('\\').Contains("WindowsApps", Names) || File.GetAttributes(root).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("Choose the game's actual, writable EXE folder.");
        return root;
    }

    private static string GameExe(string root, string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name != Path.GetFileName(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || Names.Equals(name, "nexus-carrier.exe"))
            throw new InvalidDataException("Invalid game EXE name.");
        string path = FileHelper.SafeCombine(root, name) ?? throw new InvalidDataException("Invalid game EXE path.");
        if (!File.Exists(path) || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            throw new FileNotFoundException("Game EXE missing or linked.", name);
        return path;
    }

    private static string? Proxy(GraphicsApiType renderer) => renderer switch
    {
        GraphicsApiType.Vulkan => null,
        GraphicsApiType.OpenGL => "opengl32.dll",
        GraphicsApiType.DirectX9 => "d3d9.dll",
        GraphicsApiType.DirectX10 or GraphicsApiType.DirectX11 or GraphicsApiType.DirectX12 => "dxgi.dll",
        _ => throw new InvalidDataException("Select the game's graphics API and install a matching graphics wrapper first.")
    };

    private static Target ResolveRenderer(string root, Target target)
    {
        if (target.Converters.Count != 0) return target;
        var source = GraphicsApiDetector.SourceRoute(GameExe(root, target.Executable), target.Renderer);
        if ((target.SourceModule != null && (!Names.Equals(source?.Module, target.SourceModule)
                || (target.Standalone && target.BuiltInDxvk != source?.BuiltInDxvk)))
            || (target.BuiltInDxvk && source?.BuiltInDxvk != true))
            throw new InvalidDataException("The game's rendering modules changed. Check the game files before updating the Bridge.");
        return target with { SourceModule = source?.Module, BuiltInDxvk = source?.BuiltInDxvk == true,
            Proxy = source?.Proxy ?? Proxy(target.Renderer) };
    }

    private static bool ValidRoute(Target target)
    {
        if (target.SourceModule == null)
            return target.Proxy == Proxy(target.Renderer) ||
                (target.Renderer == GraphicsApiType.DirectX9 && target.Proxy == "bin/d3d9.dll"); // older receipt
        if (target.Converters.Count != 0) return false;
        string prefix = target.RendererPrefix;
        if (prefix == "bin/win64/" && target.Bits != 64) return false;
        return target.Renderer switch
        {
            GraphicsApiType.DirectX9 => target.SourceModule == prefix + "shaderapidx9.dll" && target.Proxy == prefix + "d3d9.dll",
            GraphicsApiType.DirectX11 => (target.SourceModule == prefix + "shaderapidx11.dll" || target.SourceModule == prefix + "rendersystemdx11.dll")
                && (target.Proxy == prefix + "d3d11.dll" || target.Proxy == prefix + "dxgi.dll"),
            GraphicsApiType.Vulkan => target.SourceModule == prefix + "shaderapivk.dll" && target.Proxy == null,
            _ => false,
        };
    }

    private static void VerifyMachine(string path, int bits, bool dll)
    {
        using var stream = File.OpenRead(path);
        using var image = new System.Reflection.PortableExecutable.PEReader(stream);
        var header = image.PEHeaders;
        if (header.IsDll != dll || header.PEHeader == null || (int)header.CoffHeader.Machine != (bits == 32 ? 0x14c : 0x8664)
            || (int)header.PEHeader.Magic != (bits == 32 ? 0x10b : 0x20b))
            throw new InvalidDataException($"Wrong file type or architecture for {Path.GetFileName(path)}. Expected {bits}-bit.");
    }

    private static bool ConverterName(string name) => name.ToLowerInvariant() is
        "ddraw.dll" or "d3dim.dll" or "d3dimm.dll" or "d3dim700.dll" or "d3d8.dll" or "d3d9.dll"
        or "d3d10.dll" or "d3d10_1.dll" or "d3d10core.dll" or "d3d11.dll" or "dxgi.dll"
        or "glide.dll" or "glide2x.dll" or "glide3x.dll" or "dgvoodoo.conf";

    internal static Target Select(string installPath, string? gameExe, GraphicsApiType api, bool is32Bit, DxvkInstalledRecord? dxvk)
    {
        var root = GameRoot(installPath);
        var prior = IsPresent(root) ? Load(root).Game : null;
        var legacy = DgVoodooService.VerifiedLegacy(root);
        string? candidate = gameExe ?? (prior != null ? GameExe(root, prior.Executable)
            : legacy?.ExePath ?? (dxvk == null && GraphicsApiDetector.HasSourceRenderers(root)
                ? GraphicsApiDetector.UniqueSourceExecutable(root) : new PeHeaderService().FindGameExe(root)));
        if (string.IsNullOrWhiteSpace(candidate) || !Names.Equals(Path.GetDirectoryName(Path.GetFullPath(candidate)), root))
            throw new InvalidDataException("Select the actual game EXE in this folder.");
        string name = Path.GetFileName(candidate);
        var exe = GameExe(root, name);
        int bits = is32Bit ? 32 : 64;
        VerifyMachine(exe, bits, false);
        if (prior != null && (!Names.Equals(name, prior.Executable) || prior.Bits != bits))
            throw new InvalidDataException("Remove the existing NR Nexus Bridge before changing the target game.");

        var converters = new Dictionary<string, string>(Names);
        var renderer = api;
        void Remember(string rel)
        {
            if (!ConverterName(rel)) throw new InvalidDataException($"Unsupported graphics wrapper file: {rel}.");
            string path = Inside(root, rel);
            if (rel.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) VerifyMachine(path, bits, true);
            converters.Add(rel, Digest(path));
        }

        if (legacy is { } selected)
        {
            if (dxvk != null || !Names.Equals(exe, selected.ExePath) || selected.Install.Is64Bit != (bits == 64))
                throw new InvalidDataException("The graphics wrapper belongs to a different EXE or conflicts with DXVK.");
            api = selected.Install.OriginalApi;
            renderer = selected.Install.Route switch
            {
                LegacyGraphicsRoute.DgVoodoo11 => GraphicsApiType.DirectX11,
                LegacyGraphicsRoute.DgVoodoo12 => GraphicsApiType.DirectX12,
                LegacyGraphicsRoute.D3D8To9 => GraphicsApiType.DirectX9,
                _ => throw new InvalidDataException("Unknown legacy renderer.")
            };
            foreach (string file in selected.Install.Files) Remember(file);
        }
        else if (dxvk == null && DgVoodooService.VerifiedBorrowedLegacy(exe, api) is { } borrowed)
        {
            renderer = borrowed.Route switch
            {
                LegacyGraphicsRoute.DgVoodoo11 => GraphicsApiType.DirectX11,
                LegacyGraphicsRoute.DgVoodoo12 => GraphicsApiType.DirectX12,
                LegacyGraphicsRoute.D3D8To9 => GraphicsApiType.DirectX9,
                _ => throw new InvalidDataException("Unknown legacy renderer.")
            };
            foreach (string file in borrowed.Files) Remember(file);
        }
        else if (dxvk != null)
        {
            if (!Names.Equals(Path.TrimEndingDirectorySeparator(dxvk.InstallPath), root) || dxvk.InOptiScalerPlugins ||
                dxvk.InstalledDlls is not { Count: > 0 } || dxvk.IsProxyMode)
                throw new InvalidDataException("Check the installed DXVK route before selecting Vulkan.");
            if (api == GraphicsApiType.DirectX8 || dxvk.InstalledDlls.Contains("d3d8.dll", Names))
            {
                if (DxvkService.DetectDx8Pair(root, dxvk) == null)
                    throw new InvalidDataException("Repair the matching DXVK d3d8.dll and d3d9.dll pair first.");
                api = GraphicsApiType.DirectX8;
            }
            foreach (var file in dxvk.InstalledDlls) Remember(file);
            renderer = GraphicsApiType.Vulkan;
        }
        return ResolveRenderer(root, new(name, api, renderer, bits, Proxy(renderer), converters));
    }

    private static IEnumerable<string> Required(Target t)
    {
        yield return t.Front;
        yield return Carrier + "/nexus-carrier.exe";
        yield return Carrier + "/dxgi.dll";
        yield return Carrier + "/" + NrNexusService.Addon64;
        yield return Carrier + "/NR-Nexus/nexus-temporal.dll";
        yield return Carrier + "/NR-Nexus/nvngx_dlssnr.dll";
        yield return Marker;
        if (t.Proxy != null && !t.BorrowedHost) yield return t.Proxy;
        if (t.Proxy == null)
        {
            yield return $"{Carrier}/Vulkan/ReShade{t.Bits}.dll";
            yield return $"{Carrier}/Vulkan/ReShade{t.Bits}.json";
        }
        if (t.Early != null) yield return t.AddonFile(t.Early);
        if (t.Renderer == GraphicsApiType.DirectX10 && t.ProxyLibrary != null) yield return t.ProxyLibrary;
        if (t.Wsi)
        {
            yield return $"{Carrier}/VulkanWSI/nexus-vulkan-wsi{t.Bits}.dll";
            yield return $"{Carrier}/VulkanWSI/nexus-vulkan-wsi{t.Bits}.json";
        }
    }

    private static bool Allowed(string path, Target t) =>
        Required(t).Contains(path, Names) || path.StartsWith(Carrier + "/NR-Nexus/", StringComparison.Ordinal)
        || path.StartsWith(Carrier + "/licenses/", StringComparison.Ordinal)
        || path == Carrier + "/reshade-shaders/Shaders/NR Nexus.fx";

    private static Record Load(string root)
    {
        string from = Inside(root, Receipt);
        if (!File.Exists(from) || new FileInfo(from).Length > 2 * 1024 * 1024)
            throw new InvalidDataException("Missing or oversized NR Nexus Bridge record.");
        Record? record;
        try { record = JsonSerializer.Deserialize<Record>(File.ReadAllText(from)); }
        catch (JsonException ex) { throw new InvalidDataException("Unreadable NR Nexus Bridge record.", ex); }
        if (record?.Schema is not (1 or 2) || record.Game is not { Bits: 32 or 64, Converters: not null } target ||
            string.IsNullOrWhiteSpace(target.Executable) || target.Executable != Path.GetFileName(target.Executable) ||
            !target.Executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
            !ValidRoute(target) ||
            (target.Standalone != (record.Schema == 2)) ||
            (record.Schema == 1 && (target.BorrowedHost || target.AddonDirectory != null || record.Edits != null)) ||
            (target.BorrowedHost && (!target.Standalone || target.Proxy == null)) ||
            (target.BuiltInDxvk && (!target.Wsi || target.Converters.Count != 0)) ||
            (target.SourceD3D9Early && (!target.Standalone || !target.SourceD3D9 || record.Edits?.Early != true)) ||
            (target.AddonDirectory != null && AddonDirectory(target.AddonDirectory) != target.AddonDirectory) ||
            (record.Edits?.Proxy == true && target.ProxyLibrary == null) || (record.Edits?.Early == true && target.Early == null) ||
            string.IsNullOrWhiteSpace(record.Version) || record.Revision is not { Length: 40 } || !record.Revision.All(Uri.IsHexDigit) ||
            (record.AddedBasePath && !target.BinProxy) ||
            record.Files is not { Count: > 0 and < 8192 } || !Required(target).All(record.Files.ContainsKey))
            throw new InvalidDataException("Invalid NR Nexus Bridge installation record.");
        var known = new HashSet<string>(Names);
        foreach (var (path, digest) in record.Files.Concat(target.Converters))
        {
            Kit.CheckRelative(path, gameFile: true);
            if (!(record.Files.ContainsKey(path) ? Allowed(path, target) : ConverterName(path)) ||
                !known.Add(path) || digest is not { Length: 64 } || !digest.All(Uri.IsHexDigit))
                throw new InvalidDataException("Invalid file in the NR Nexus Bridge installation record.");
        }
        return record;
    }

    internal static int ReadBits(string root)
    {
        if (!IsPresent(root)) return 0;
        try { return Load(InstalledRoot(root)).Game.Bits; }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { return 0; }
    }

    private static void VerifyOwned(string root, Record? prior, IEnumerable<string>? planned = null)
    {
        var manifest = RhiInstallManifest.Read(root, out var status);
        if (status is RhiInstallManifest.ReadStatus.Unreadable or RhiInstallManifest.ReadStatus.Corrupt)
            throw new IOException("Restore the RHI install manifest before changing NR Nexus.");
        var tracked = RhiInstallManifest.GetComponentFiles(root, Component).Select(p => p.Replace('\\', '/')).ToHashSet(Names);
        if (prior == null ? tracked.Count != 0 : !tracked.SetEquals(prior.Files.Keys.Append(Receipt)))
            throw new IOException("NR Nexus ownership has changed. Check the existing install first.");
        if (planned != null) tracked.UnionWith(planned);
        if (manifest != null && manifest.Components.Any(c => !Names.Equals(c.Key, Component) &&
                c.Value.Files.Any(p => tracked.Contains(p.Replace('\\', '/')))))
            throw new IOException("Another component claims an installed NR Nexus file.");
        if (prior == null) return;
        foreach (var (rel, expected) in prior.Files)
        {
            string path = Inside(root, rel);
            if (File.Exists(path) && !Names.Equals(Digest(path), expected))
                throw new IOException($"An installed file was changed. RHI kept it in place: {rel}.");
        }
    }

    private static void VerifyGame(string root, Target game)
    {
        var exe = GameExe(root, game.Executable);
        VerifyMachine(exe, game.Bits, false);
        if ((game.SourceModule != null || game.BuiltInDxvk) && ResolveRenderer(root, game).Proxy != game.Proxy)
            throw new InvalidDataException("The graphics proxy no longer matches the game's rendering module.");
        if (game.AddonDirectory != null && Path.Exists(Inside(root, game.AddonFile(Carrier))))
            throw new IOException("A different Carrier folder is present in the game's ReShade add-on directory.");
        if (game.BorrowedHost && NrNexusBridgeHosts.Existing(Inside(root, game.Proxy!), game.Bits) == null)
            throw new InvalidDataException("The existing official ReShade DLL changed. Restore it or remove the Bridge.");
        foreach (var (name, hash) in game.Converters)
        {
            if (!ConverterName(name) || !Names.Equals(hash, Digest(Inside(root, name))))
                throw new InvalidDataException($"The graphics wrapper was changed. Check {name} and reinstall the Bridge.");
        }
    }

    internal static NrNexusLaunchProfile? LaunchProfile(string installPath)
    {
        if (!IsPresent(installPath)) return null;
        string root = GameRoot(installPath);
        var record = Load(root);
        var game = record.Game;
        VerifyGame(root, game);
        foreach (var rel in Required(game))
            if (!Names.Equals(Digest(Inside(root, rel)), record.Files[rel]))
                throw new InvalidDataException($"Repair the Bridge before launch. File changed: {rel}.");
        CheckConfig(root, game, installed: true);
        string? layer = game.Proxy == null ? Inside(root, Carrier + "/Vulkan") : null;
        if (layer != null) NrNexusBridgeLaunch.CheckLayerDirectory(layer, game.Bits);
        string? wsi = game.Wsi ? Inside(root, Carrier + "/VulkanWSI") : null;
        if (wsi != null) NrNexusBridgeLaunch.CheckLayerDirectory(wsi, game.Bits, wsi: true);
        var exe = GameExe(root, game.Executable);
        var module = game.SourceModule;
        if (module == null && (game.BinProxy || game.BuiltInDxvk))
            module = GraphicsApiDetector.SourceRoute(exe, game.Renderer)?.Module; // Older receipt
        return new(exe, layer, game.Bits,
            NrNexusService.ReadLocalSection(root).GetValueOrDefault("NRBridgeDpiAware") == "1", wsi, game.BuiltInDxvk,
            module != null || game.BinProxy || game.BuiltInDxvk ? game.Renderer : GraphicsApiType.Unknown,
            module == null ? null : Inside(root, module));
    }

    private static string? IniValue(string path, string section, string name)
    {
        if (!File.Exists(path)) return null;
        bool active = false, foundSection = false;
        string? value = null;
        bool managed = section is "ADDON" or "PROXY" or "INSTALL";
        foreach (var line in File.ReadLines(path))
        {
            var t = line.Trim();
            if (t.StartsWith('[') && t.EndsWith(']'))
            {
                active = Names.Equals(t[1..^1].Trim(), section);
                if (active && managed && foundSection)
                    throw new InvalidDataException($"Duplicate ReShade section [{section}].");
                foundSection |= active;
            }
            else if (active && t.IndexOf('=') is > 0 and var i && Names.Equals(t[..i].Trim(), name))
            {
                if (value != null) throw new InvalidDataException($"Duplicate ReShade setting [{section}] {name}.");
                value = t[(i + 1)..].Trim();
                if (!managed) break;
            }
        }
        return value;
    }

    private static void CheckConfig(string root, Target target, bool installed)
    {
        foreach (var rel in new[] { "ReShade.ini", Carrier + "/ReShade.ini" })
        {
            var path = Inside(root, rel);
            var isGame = rel == "ReShade.ini";
            var addon = isGame ? Frontend(target.Bits) : NrNexusService.Addon64;
            string? basePath = IniValue(path, "INSTALL", "BasePath")?.Replace('\\', '/');
            string? addonPath = AddonDirectory(IniValue(path, "ADDON", "AddonPath"));
            string? disabled = IniValue(path, "ADDON", "DisabledAddons");
            string? expectedBase = isGame ? target.BasePath : null;
            if ((installed && !File.Exists(path)) || (!string.IsNullOrEmpty(basePath) && basePath != expectedBase)
                || (installed && expectedBase != null && basePath != expectedBase) || !Names.Equals(addonPath, isGame ? target.AddonDirectory : null)
                || disabled?.Split(',').Any(x => x.Trim().StartsWith("NR Nexus", StringComparison.OrdinalIgnoreCase)
                    || x.Trim().EndsWith("@" + addon, StringComparison.OrdinalIgnoreCase)) == true
                || (isGame && IniValue(path, "NR-Nexus-Bridge", "Enabled") == "0"))
                throw new InvalidDataException($"Check the add-on path, BasePath and enabled add-ons in {rel}.");
            if (installed && isGame) CheckHostConfig(path, target);
        }
    }

    private static Dictionary<string, Kit.FileEntry> Layout(Kit.Verified kit, string root, Record? prior, ref Target target)
    {
        var result = new Dictionary<string, Kit.FileEntry>(Names);
        foreach (var (path, file) in kit.Files)
            if (path.StartsWith("NR-Nexus/", StringComparison.Ordinal) || path.StartsWith("licenses/", StringComparison.Ordinal) ||
                path is "dxgi.dll" or NrNexusService.Addon64 or "reshade-shaders/Shaders/NR Nexus.fx")
                result.Add(Carrier + "/" + path, file);
        result.Add(Carrier + "/nexus-carrier.exe", kit.Files["Bridge/nexus-carrier.exe"]);
        result.Add(Carrier + "/licenses/ReShade/SOURCE32.json", kit.Files["Bridge/SOURCE32.json"]);
        var host = SelectHosts(kit, root, prior, result, ref target);
        result.Add(target.Front, kit.Files["Bridge/" + Frontend(target.Bits)]);
        if (target.Proxy != null && !target.BorrowedHost) result.Add(target.Proxy, host);
        if (target.Proxy == null)
        {
            result.Add($"{Carrier}/Vulkan/ReShade{target.Bits}.dll", host);
            var official = NrNexusBridgeHosts.Official(host.Sha256, target.Bits);
            var layer = official ? NrNexusBridgeHosts.Cached(target.Bits, json: true) : null;
            result.Add($"{Carrier}/Vulkan/ReShade{target.Bits}.json",
                layer ?? kit.Files[target.Bits == 32 ? "Bridge/ReShade32.json" : "Vulkan/ReShade64.json"]);
        }
        if (Required(target).Except([Marker]).Any(name => !result.ContainsKey(name)))
            throw new InvalidDataException("Incomplete NR Nexus Bridge package.");
        return result;
    }

    private static void Transaction(string root, Action<string> log, Action<NrNexusInstallTransaction> apply)
    {
        var gate = DgVoodooService.LegacyFolderLock(root);
        gate.Wait();
        try
        {
            NrNexusBridgeRecovery.Recover(root);
            var tx = new NrNexusInstallTransaction(log, root);
            try { apply(tx); }
            catch (Exception failure)
            {
                try { tx.Rollback(); }
                catch (Exception rollback)
                { throw new AggregateException("NR Nexus Bridge rollback failed.", failure, rollback); }
                throw;
            }
            tx.Commit();
        }
        finally { gate.Release(); }
    }

    internal static void RecoverPending(string installPath)
    {
        string root = GameRoot(installPath);
        var gate = DgVoodooService.LegacyFolderLock(root);
        gate.Wait();
        try { NrNexusBridgeRecovery.Recover(root); }
        finally { gate.Release(); }
    }

    internal static Target InstalledTarget(string installPath) => Load(GameRoot(installPath)).Game;

    private static void CheckCollisions(string root, Target game, Record? prior, IEnumerable<string> incoming)
    {
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RESHADE_BASE_PATH_OVERRIDE")))
            throw new IOException("ReShade's base directory override conflicts with the private Carrier.");
        string[] roots = ["dxgi.dll", "d3d8.dll", "d3d9.dll", "d3d10.dll", "d3d10_1.dll", "d3d10core.dll",
            "d3d11.dll", "d3d12.dll", "opengl32.dll", "ddraw.dll", "dinput8.dll", "glide.dll", "glide2x.dll",
            "glide3x.dll", "ReShade.dll", "ReShade32.dll", "ReShade64.dll", "GShade.ini",
            "nexus-dx10.dll", "nexus-wgl32.dll", "nexus-wgl64.dll",
            "renodx-dlss5.addon32", NrNexusService.Addon64, Frontend(32), Frontend(64), "NR-Nexus"];
        var check = new HashSet<string>(roots, Names);
        if (game.UsesBin)
            check.UnionWith(roots.Concat(["ReShade.ini"]).Select(name => game.RendererPrefix + name));
        string folder = Inside(root, Carrier);
        if (game.Proxy == null)
            NrNexusBridgeLaunch.CheckLayerDirectory(Inside(root, Carrier + "/Vulkan"), game.Bits, installing: true);
        if (game.Wsi)
            NrNexusBridgeLaunch.CheckLayerDirectory(Inside(root, Carrier + "/VulkanWSI"), game.Bits, installing: true, wsi: true);
        if (game.AddonDirectory != null)
            check.UnionWith(new[] { Frontend(32), Frontend(64), NrNexusService.Addon64, "renodx-dlss5.addon32",
                "nexus-wgl32.dll", "nexus-wgl64.dll", "nexus-dx10.dll" }.Select(game.AddonFile));
        if (Directory.Exists(folder))
            foreach (string file in Directory.EnumerateFiles(folder))
                if (new[] { ".dll", ".exe", ".addon", ".addon32", ".addon64" }.Contains(Path.GetExtension(file), Names))
                    check.Add(Carrier + "/" + Path.GetFileName(file));
        check.UnionWith(incoming);
        check.ExceptWith(game.Converters.Keys);
        if (game.BorrowedHost) check.Remove(game.Proxy!);
        if (prior != null) check.ExceptWith(prior.Files.Keys.Append(Receipt));
        foreach (var rel in check)
            if (Path.Exists(Inside(root, rel)))
                throw new IOException($"An existing graphics component or untracked file is in the way: {rel}.");
    }

    private static void WriteLines(NrNexusInstallTransaction tx, string path, List<string> lines)
    {
        string prefix = "", separator = "\r\n";
        bool finalBreak = true;
        if (File.Exists(path))
        {
            string original;
            try { original = new UTF8Encoding(false, true).GetString(File.ReadAllBytes(path)); }
            catch (DecoderFallbackException e) { throw new InvalidDataException("Expected a UTF-8 ReShade configuration.", e); }
            if (original.Contains('\0')) throw new InvalidDataException("Expected a UTF-8 ReShade configuration.");
            if (original.StartsWith('\uFEFF')) prefix = "\uFEFF";
            if (original.Contains('\n') && !original.Contains("\r\n")) separator = "\n";
            finalBreak = original.Length == 0 || original.EndsWith('\n');
        }
        tx.WriteText(path, prefix + string.Join(separator, lines) + (finalBreak ? separator : ""));
    }

    private static bool IsSourceSetting(string key) =>
        Names.Equals(key, "NRFullscreenMode") || Names.Equals(key, "NRBridgeDpiAware") ||
        Names.Equals(key, "NRBridgeUpgradeD3D9");

    private static bool Configure(string root, Target game, Record? old, NrNexusInstallTransaction tx, out IniEdits? edits)
    {
        CheckConfig(root, game, installed: false);
        var file = Inside(root, "ReShade.ini");
        bool baseAdded = old?.AddedBasePath ?? false;
        var changes = File.Exists(file) ? File.ReadAllLines(file).ToList() : ["[ADDON]"];
        bool save = !File.Exists(file);
        edits = ConfigureHost(file, game, old, changes, ref save);
        if (game.BasePath is { } expectedBase && string.IsNullOrEmpty(IniValue(file, "INSTALL", "BasePath")))
        {
            NrNexusService.EditSection(changes, "BasePath", expectedBase, "INSTALL");
            save = baseAdded = true;
        }
        if (IniValue(file, NrNexusService.IniSection, "NRFullscreenMode") == null)
        {
            // Early display hooks need the source preference before the add-on starts.
            // Keep a legacy window-only request distinct from forced borderless.
            var legacy = IniValue(file, "NR-Nexus-Bridge", "SourceBorderless");
            if (legacy == "1" || (legacy == null && old == null && game.Converters.ContainsKey("dgVoodoo.conf")
                && IniValue(file, "NR-Nexus-Bridge", "SourceWindowed") == null
                && DgVoodooService.GetLegacyInstall(root) is { ForceBorderless: true }))
            {
                NrNexusService.EditSection(changes, "NRFullscreenMode", "1");
                save = true;
            }
        }
        if (save) WriteLines(tx, file, changes);

        var output = Inside(root, Carrier + "/ReShade.ini");
        // The game INI only seeds a new Carrier. The active display mode or
        // global brightness policy is reapplied by RHI after a successful install.
        if (!File.Exists(output))
        {
            List<string> seed = ["[GENERAL]", @"EffectSearchPaths=.\reshade-shaders\Shaders\**", "", "[ADDON]"];
            foreach (var (key, value) in NrNexusService.ReadLocalSection(root))
                if (!IsSourceSetting(key) && (!Names.Equals(key, NrNexusService.RhiPeakNitsKey)
                    || NrNexusService.ValidRhiPeakNits(value) != null))
                    NrNexusService.EditSection(seed, key, value);
            WriteLines(tx, output, seed);
        }
        CheckConfig(root, game, installed: true);
        return baseAdded;
    }

    internal static Dictionary<string, string> ReadConfig(string root)
    {
        root = InstalledRoot(root);
        var settings = NrNexusService.ReadLocalSection(Path.Combine(root, Carrier));
        var game = NrNexusService.ReadLocalSection(root);
        foreach (string key in new[] { "NRFullscreenMode", "NRBridgeDpiAware" })
        {
            settings.Remove(key);
            if (game.TryGetValue(key, out var value)) settings[key] = value;
        }
        var ini = Path.Combine(root, "ReShade.ini");
        if (!settings.ContainsKey("NRFullscreenMode") && IniValue(ini, "NR-Nexus-Bridge", "SourceBorderless") == "1")
            settings["NRFullscreenMode"] = "1";
        settings["NRBridgeUpgradeD3D9"] = IniValue(ini, "NR-Nexus-Bridge", "UpgradeD3D9") ?? "0";
        return settings;
    }

    internal static void WriteConfig(string installPath, IReadOnlyDictionary<string, string?> values, Action<string> log)
    {
        string root = GameRoot(installPath);
        Transaction(root, log, tx =>
        {
            var record = Load(root);
            var game = record.Game;
            CheckConfig(root, game, installed: true);
            var src = Inside(root, "ReShade.ini");
            var dst = Inside(root, Carrier + "/ReShade.ini");
            List<string>? front = null, back = null;
            foreach (var (key, value) in values)
            {
                if (string.IsNullOrWhiteSpace(key) || key.IndexOfAny(['\r', '\n', '=', '[', ']']) >= 0 ||
                    value?.IndexOfAny(['\r', '\n']) >= 0 || (IsSourceSetting(key) && value != null && !NrNexusFg.ValidChoice(value,
                        Names.Equals(key, NrNexusFg.Fullscreen) ? NrNexusFg.FullscreenMaximum(record.Version) : 1)))
                    throw new InvalidDataException("Invalid NR Nexus Bridge setting.");
                if (IsSourceSetting(key) || Names.Equals(key, NrNexusService.RhiPeakNitsKey))
                {
                    front ??= File.ReadAllLines(src).ToList();
                    if (Names.Equals(key, "NRBridgeUpgradeD3D9"))
                    {
                        if (game.Renderer != GraphicsApiType.DirectX9) throw new InvalidDataException("D3D9Ex requires DirectX 9.");
                        NrNexusService.EditSection(front, "UpgradeD3D9", value, "NR-Nexus-Bridge");
                    }
                    else NrNexusService.EditSection(front, key, value);
                }
                if (!IsSourceSetting(key))
                {
                    back ??= File.ReadAllLines(dst).ToList();
                    NrNexusService.EditSection(back, key, value);
                }
            }
            if (front != null) WriteLines(tx, src, front);
            if (back != null) WriteLines(tx, dst, back);
        });
    }

    private static void VerifyOutput(string path, string destination, Target game)
    {
        if (destination == game.Proxy || destination == game.Front || destination == game.ProxyLibrary ||
            (game.Early != null && destination == game.AddonFile(game.Early)) ||
            destination == $"{Carrier}/Vulkan/ReShade{game.Bits}.dll" || destination == $"{Carrier}/VulkanWSI/nexus-vulkan-wsi{game.Bits}.dll")
            VerifyMachine(path, game.Bits, true);
        else if (destination == Carrier + "/nexus-carrier.exe")
            VerifyMachine(path, 64, false);
        else if (destination.StartsWith(Carrier + "/", StringComparison.Ordinal) &&
                 Kit.GameInputImageBits(destination[(Carrier.Length + 1)..]) is int gameInputBits)
            VerifyMachine(path, gameInputBits, destination.EndsWith(".dll", StringComparison.OrdinalIgnoreCase));
        else if (destination.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
                 destination.EndsWith(".addon64", StringComparison.OrdinalIgnoreCase))
            VerifyMachine(path, 64, true);
    }

    internal static void Install(string installPath, Target game, Kit.Verified kit, string? nrSource,
        string? pinned, string? srSource, Action<string> log)
    {
        string root = GameRoot(installPath);
        if (pinned != null && !Names.Equals(kit.Version, pinned))
            throw new InvalidDataException("The selected version does not match the verified Bridge package.");
        if (IniValue(kit.Files["Vulkan/Compatibility.ini"].FullPath, game.Executable, "Banned") == "1")
            throw new InvalidOperationException("This executable is listed as incompatible with ReShade.");
        static void Override(Dictionary<string, Kit.FileEntry> desired, string file, string? source)
        {
            if (string.IsNullOrEmpty(source)) return;
            VerifyMachine(source, 64, true);
            desired[Carrier + "/NR-Nexus/" + file] = new(source, new FileInfo(source).Length, Digest(source));
        }
        Transaction(root, log, tx =>
        {
            var prior = IsPresent(root) ? Load(root) : null;
            game = ResolveRenderer(root, game);
            if (prior != null && (!Names.Equals(prior.Game.Executable, game.Executable) || prior.Game.Bits != game.Bits ||
                prior.Game.Proxy != game.Proxy || prior.Game.Original != game.Original || prior.Game.Renderer != game.Renderer))
                throw new IOException("Remove the previous Bridge before changing graphics routes.");
            var desired = Layout(kit, root, prior, ref game);
            Override(desired, NrNexusService.NrDllName, nrSource);
            Override(desired, NrNexusService.SrDllName, srSource);
            VerifyGame(root, game);
            var planned = desired.Keys.Append(Marker).Append(Receipt).ToArray();
            VerifyOwned(root, prior, planned);
            CheckCollisions(root, game, prior, planned);
            var addedBase = Configure(root, game, prior, tx, out var edits);
            var hashes = new Dictionary<string, string>(Names);
            foreach (var (path, input) in desired)
            {
                if (!Allowed(path, game)) throw new InvalidDataException($"Unexpected Bridge destination: {path}.");
                string destination = Inside(root, path);
                if (prior == null || !prior.Files.TryGetValue(path, out var previous) || !Names.Equals(previous, input.Sha256)
                    || !File.Exists(destination))
                {
                    if (input.Embedded != null) tx.WriteBytes(destination, input.Embedded);
                    else tx.Copy(input.FullPath, destination);
                }
                if (new FileInfo(destination).Length != input.Bytes || !Names.Equals(input.Sha256, Digest(destination)))
                    throw new IOException($"NR Nexus file did not match its package: {path}.");
                VerifyOutput(destination, path, game);
                hashes.Add(path, input.Sha256);
            }
            if (prior != null)
                foreach (string obsolete in prior.Files.Keys.Except(planned, Names))
                    tx.Remove(Inside(root, obsolete));
            var marker = Inside(root, Marker);
            tx.WriteMarker(marker, kit.Version, pinned);
            hashes.Add(Marker, Digest(marker));
            VerifyGame(root, game);
            var record = new Record(kit.Schema, game, kit.Version, kit.Source, hashes, addedBase, edits);
            tx.WriteText(Inside(root, Receipt), JsonSerializer.Serialize(record));
            _ = Load(root);
            RhiInstallManifest.UpdateForBridge(root, tx, manifest =>
            {
                manifest ??= new RhiInstallManifest { Component = "RHI" };
                manifest.Components[Component] = new RhiComponentRecord { Files = planned.Select(s => s.Replace('/', '\\')).ToList() };
                return manifest;
            });
        });
    }

    internal static void ReplaceRuntime(string installPath, string source, string fileName, Action<string> log)
    {
        if (fileName is not (NrNexusService.NrDllName or NrNexusService.SrDllName))
            throw new ArgumentException("Unsupported model DLL.", nameof(fileName));
        VerifyMachine(source, 64, true);
        string root = GameRoot(installPath);
        string hash = Digest(source);
        Transaction(root, log, tx =>
        {
            var current = Load(root);
            VerifyOwned(root, current);
            var rel = Carrier + "/NR-Nexus/" + fileName;
            if (!current.Files.ContainsKey(rel)) throw new IOException($"The Bridge does not own {fileName}.");
            var path = Inside(root, rel);
            tx.Copy(source, path);
            if (!Names.Equals(Digest(path), hash)) throw new IOException($"Incorrect content after replacing {fileName}.");
            current.Files[rel] = hash;
            tx.WriteText(Inside(root, Receipt), JsonSerializer.Serialize(current));
        });
    }

    internal static void Uninstall(string installPath, Action<string> log)
    {
        string root = GameRoot(installPath);
        Transaction(root, log, tx =>
        {
            var record = Load(root);
            VerifyOwned(root, record);
            var ini = Inside(root, "ReShade.ini");
            if (File.Exists(ini) && (record.AddedBasePath || record.Edits != null))
            {
                var lines = File.ReadAllLines(ini).ToList();
                bool changed = RemoveHostSettings(ini, record, lines);
                if (record.AddedBasePath && IniValue(ini, "INSTALL", "BasePath")?.Replace('\\', '/') == record.Game.BasePath)
                {
                    NrNexusService.EditSection(lines, "BasePath", null, "INSTALL");
                    changed = true;
                }
                if (changed) WriteLines(tx, ini, lines);
            }
            foreach (var rel in record.Files.Keys.Append(Receipt))
                tx.Remove(Inside(root, rel));
            RhiInstallManifest.UpdateForBridge(root, tx, m =>
            {
                if (m == null || !m.Components.Remove(Component))
                    throw new IOException("NR Nexus ownership changed during removal.");
                return m;
            }, deleteIfEmpty: true);
        });
    }
}
