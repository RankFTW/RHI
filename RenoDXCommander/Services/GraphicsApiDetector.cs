using System.Collections.Concurrent;
using System.Reflection.PortableExecutable;
using System.Security;
using System.Text;
using System.Text.Json;
using RenoDXCommander.Models;

namespace RenoDXCommander.Services;

/// <summary>
/// Detects the graphics API used by a game executable by reading its PE import table.
/// </summary>
public static partial class GraphicsApiDetector
{
    internal const int ScannerVersion = 5; // also invalidates the per-game cache
    private const int ImportReadSize = 65536;  // 64KB — large enough for import tables in big UE4/UE5 executables

    // ── API detection cache ───────────────────────────────────────────────────────
    private static readonly ConcurrentDictionary<string, HashSet<GraphicsApiType>> _apiCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly JsonSerializerOptions s_compactJson = new() { WriteIndented = false };
    private static int _cacheLoaded;
    private static readonly object _cacheLoadLock = new();

    private static string CacheFilePath => RhiPaths.Combine("api_cache.json");

    /// <summary>
    /// Builds a cache key that includes the file's last write time so stale entries
    /// are automatically invalidated when games update.
    /// </summary>
    private static string MakeCacheKey(string filePath, DateTime lastWriteUtc)
        => $"{filePath}|{lastWriteUtc.Ticks}|v{ScannerVersion}";

    /// <summary>
    /// Loads the API detection cache from disk once if not already loaded (thread-safe).
    /// </summary>
    public static void EnsureCacheLoaded()
    {
        if (Volatile.Read(ref _cacheLoaded) != 0) return;
        lock (_cacheLoadLock)
        {
            if (_cacheLoaded != 0) return;
            LoadCacheCore();
            Volatile.Write(ref _cacheLoaded, 1);
        }
    }

    /// <summary>
    /// Loads the API detection cache from disk into memory.
    /// </summary>
    public static void LoadCache()
    {
        lock (_cacheLoadLock)
        {
            LoadCacheCore();
            Volatile.Write(ref _cacheLoaded, 1);
        }
    }

    private static void LoadCacheCore()
    {
        try
        {
            var path = CacheFilePath;
            if (!File.Exists(path)) return;

            var json = File.ReadAllText(path);
            var dict = JsonSerializer.Deserialize<Dictionary<string, List<string>>>(json);
            if (dict == null) return;

            foreach (var (key, apiNames) in dict)
            {
                if (!key.EndsWith($"|v{ScannerVersion}", StringComparison.Ordinal)) continue;
                var apis = new HashSet<GraphicsApiType>();
                foreach (var name in apiNames)
                {
                    if (Enum.TryParse<GraphicsApiType>(name, out var api))
                        apis.Add(api);
                }
                _apiCache[key] = apis;
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[GraphicsApiDetector.LoadCache] Failed to load cache — {ex.Message}");
        }
    }

    /// <summary>
    /// Persists the in-memory API detection cache to disk.
    /// Call after card building completes.
    /// </summary>
    public static void SaveCache()
    {
        try
        {
            var dir = Path.GetDirectoryName(CacheFilePath)!;
            Directory.CreateDirectory(dir);

            var dict = new Dictionary<string, List<string>>(_apiCache.Count, StringComparer.OrdinalIgnoreCase);
            foreach (var (key, apis) in _apiCache)
                dict[key] = apis.Select(a => a.ToString()).ToList();

            var json = JsonSerializer.Serialize(dict, s_compactJson);
            File.WriteAllText(CacheFilePath, json);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[GraphicsApiDetector.SaveCache] Failed to save cache — {ex.Message}");
        }
    }

    /// <summary>
    /// Clears the in-memory API detection cache. Called on full refresh.
    /// </summary>
    public static void ClearCache()
    {
        _apiCache.Clear();
        Volatile.Write(ref _cacheLoaded, 1);
    }

    /// <summary>Full refresh of one game: forgets what was read from the .exe files in its folder.</summary>
    public static void ForgetFolder(string folder)
    {
        var prefix = folder.Replace('/', '\\').TrimEnd('\\') + "\\";
        foreach (var key in _apiCache.Keys)
            if (key.Replace('/', '\\').StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) _apiCache.TryRemove(key, out _);
    }

    private static readonly Dictionary<string, GraphicsApiType> DllMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ddraw.dll"]     = GraphicsApiType.DirectDraw,
        ["d3dim.dll"]     = GraphicsApiType.DirectDraw,
        ["d3dimm.dll"]    = GraphicsApiType.DirectDraw,
        ["d3dim700.dll"]  = GraphicsApiType.DirectDraw,
        ["glide.dll"]     = GraphicsApiType.Glide,
        ["glide2x.dll"]   = GraphicsApiType.Glide,
        ["glide3x.dll"]   = GraphicsApiType.Glide,
        ["d3d8.dll"]      = GraphicsApiType.DirectX8,
        ["d3d9.dll"]      = GraphicsApiType.DirectX9,
        ["d3d10.dll"]     = GraphicsApiType.DirectX10,
        ["d3d10_1.dll"]   = GraphicsApiType.DirectX10,
        ["d3d11.dll"]     = GraphicsApiType.DirectX11,
        ["d3d12.dll"]     = GraphicsApiType.DirectX12,
        ["vulkan-1.dll"]  = GraphicsApiType.Vulkan,
        ["opengl32.dll"]  = GraphicsApiType.OpenGL,
    };

    private static bool IsLegacy(GraphicsApiType api) =>
        api is GraphicsApiType.DirectDraw or GraphicsApiType.Glide or GraphicsApiType.DirectX8;

    // The numeric enum values are persisted elsewhere, not a ranking. DirectDraw can be
    // an auxiliary import for e.g. video playback in a D3D8 game.
    private static readonly GraphicsApiType[] Priority =
    [
        GraphicsApiType.DirectX12, GraphicsApiType.Vulkan, GraphicsApiType.DirectX11,
        GraphicsApiType.DirectX10, GraphicsApiType.OpenGL, GraphicsApiType.DirectX9,
        GraphicsApiType.DirectX8, GraphicsApiType.Glide, GraphicsApiType.DirectDraw,
    ];

    internal static GraphicsApiType PreferredApi(IReadOnlySet<GraphicsApiType> apis) =>
        Priority.FirstOrDefault(apis.Contains);

    private sealed class Imports
    {
        public readonly HashSet<GraphicsApiType> Regular = [];
        public readonly HashSet<GraphicsApiType> All = [];
        public readonly HashSet<string> LegacyDlls = new(StringComparer.OrdinalIgnoreCase);
        public bool HasDxgi, ImportsDxvkD3D9, HasDInput8;
        public string? XInput;
        public bool Engine, Core, IsDll;
        public int Bits;
        public GraphicsApiType? UnrealSelection;

        public GraphicsApiType Primary
        {
            get
            {
                if (UnrealSelection.HasValue) return UnrealSelection.Value;
                // DX10+ games can delay-load another renderer (e.g. DX11 with optional
                // DX12). Older imports may just support a launcher or video playback.
                var direct = PreferredApi(Regular);
                return direct is GraphicsApiType.DirectX10 or GraphicsApiType.DirectX11 or GraphicsApiType.DirectX12 or GraphicsApiType.Vulkan
                    ? direct : PreferredApi(All);
            }
        }
    }

    /// <summary>Default API from the game's imports, distinct from optional renderers.</summary>
    public static GraphicsApiType Detect(string exePath) => ReadImports(exePath)?.Primary ?? GraphicsApiType.Unknown;

    // A d3d8.dll proxy can be a D3D8-to-9 converter without version metadata.
    // Match actual DLL imports, not arbitrary files with the same name.
    internal static bool ImportsDx9AsDll(string path) =>
        ReadImports(path) is { IsDll: true } imports && imports.Regular.Contains(GraphicsApiType.DirectX9);

    /// <summary>All imported graphics APIs and verified renderer choices. A literal DLL name is insufficient.</summary>
    public static HashSet<GraphicsApiType> DetectAllApis(string exePath)
    {
        if (string.IsNullOrEmpty(exePath)) return [];
        EnsureCacheLoaded();
        try
        {
            var key = MakeCacheKey(exePath, File.GetLastWriteTimeUtc(exePath));
            if (_apiCache.TryGetValue(key, out var cached)) return new(cached);
            var imports = ReadImports(exePath);
            if (imports == null) return [];
            // UE1/2 can switch drivers or change the INI without touching the executable.
            if (imports.IsDll || !imports.Engine || !imports.Core) _apiCache[key] = imports.All;
            return new(imports.All);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or ArgumentException)
        {
            CrashReporter.Log($"[GraphicsApiDetector.DetectAllApis] '{exePath}': {ex.Message}");
            return [];
        }
    }

    internal static string? ImportedXInput(string exe) =>
        ReadImports(exe) is { } imp ? (imp.XInput ?? (imp.HasDInput8 ? "dinput8.dll" : null)) : null;

    private static Imports? ReadImports(string path)
    {
        if (string.IsNullOrEmpty(path) || PeHeaderService.IsRhiToolExe(path)) return null;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var pe = new PEReader(stream);
            var headers = pe.PEHeaders;
            var image = headers.PEHeader;
            if (image == null) return null;
            var imports = new Imports
            {
                IsDll = headers.IsDll,
                Bits = (headers.CoffHeader.Machine, image.Magic) switch
                {
                    (Machine.I386, PEMagic.PE32) => 32,
                    (Machine.Amd64, PEMagic.PE32Plus) => 64,
                    _ => 0,
                },
            };
            ReadDirectory(stream, headers, image.ImportTableDirectory, false, imports);
            ReadDirectory(stream, headers, image.DelayImportTableDirectory, true, imports);
            // Only infer DX12 after both directories. DX10/10.1/11/12 games import DXGI too,
            // while DX12 games may also carry legacy imports (e.g. d3d9/ddraw in launchers or middleware).
            if (imports.HasDxgi && !imports.All.Any(api => api is GraphicsApiType.DirectX10 or GraphicsApiType.DirectX11 or GraphicsApiType.DirectX12))
                imports.All.Add(GraphicsApiType.DirectX12);
            if (imports is { Engine: true, Core: true, IsDll: false, Bits: > 0 } && imports.All.Count == 0
                && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                ReadUnrealRenderers(path, imports);
            return imports;
        }
        catch (BadImageFormatException) { return null; } // not a Windows PE
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or ArgumentException or OverflowException)
        {
            CrashReporter.Log($"[GraphicsApiDetector.ReadImports] '{path}': {ex.Message}");
            return null;
        }
    }

    // Only read bytes backed by file data. A PE section's virtual tail may be zero-filled
    // at load time and must not be read as the following section's descriptors or strings.
    private static int Available(FileStream stream, PEHeaders headers, int rva)
    {
        int index = headers.GetContainingSectionIndex(rva);
        if (index < 0) return 0;
        var section = headers.SectionHeaders[index];
        long offset = (long)rva - section.VirtualAddress;
        long pos = section.PointerToRawData + offset;
        if (offset < 0 || offset >= section.SizeOfRawData || pos < 0 || pos >= stream.Length) return 0;
        stream.Position = pos;
        return (int)Math.Min(section.SizeOfRawData - offset, stream.Length - pos);
    }

    private static void ReadDirectory(FileStream stream, PEHeaders headers, DirectoryEntry directory, bool delay, Imports imports)
    {
        if (directory.RelativeVirtualAddress <= 0) return;
        int available = Available(stream, headers, directory.RelativeVirtualAddress);
        if (directory.Size > 0) available = Math.Min(available, directory.Size);
        int stride = delay ? 32 : 20;
        if (available < stride) return;
        var table = new byte[Math.Min(available, ImportReadSize)];
        stream.ReadExactly(table);
        Span<byte> name = stackalloc byte[256];
        for (int i = 0; i + stride <= table.Length; i += stride)
        {
            uint addr = BitConverter.ToUInt32(table, i + (delay ? 4 : 12));
            if (addr == 0) break;
            // Old PE32 linkers wrote VAs, newer ones set dlattrRva and write RVAs.
            if (delay && (table[i] & 1) == 0 && addr >= headers.PEHeader!.ImageBase)
                addr -= (uint)headers.PEHeader!.ImageBase;
            if (addr > int.MaxValue) continue;
            int count = Math.Min(name.Length, Available(stream, headers, (int)addr));
            if (count == 0) continue;
            stream.ReadExactly(name[..count]);
            int end = name[..count].IndexOf((byte)0);
            if (end <= 0) continue;
            var dll = Encoding.ASCII.GetString(name[..end]);
            if (imports.XInput == null && dll.StartsWith("xinput", StringComparison.OrdinalIgnoreCase))
                imports.XInput = AntiDeadzoneService.Names.FirstOrDefault(n => n.Equals(dll, StringComparison.OrdinalIgnoreCase));
            if (dll.Equals("dinput8.dll", StringComparison.OrdinalIgnoreCase)) imports.HasDInput8 = true;
            if (!delay && dll.Equals("dxgi.dll", StringComparison.OrdinalIgnoreCase)) imports.HasDxgi = true;
            if (!delay && dll.Equals("dxvk_d3d9.dll", StringComparison.OrdinalIgnoreCase)) imports.ImportsDxvkD3D9 = true;
            if (!delay && dll.Equals("engine.dll", StringComparison.OrdinalIgnoreCase)) imports.Engine = true;
            if (!delay && dll.Equals("core.dll", StringComparison.OrdinalIgnoreCase)) imports.Core = true;
            if (!DllMap.TryGetValue(dll, out var api)) continue;
            if (!delay) imports.Regular.Add(api);
            imports.All.Add(api);
            if (IsLegacy(api)) imports.LegacyDlls.Add(dll.ToLowerInvariant());
        }
    }

    // UE1/2 picks a device at startup, so ranking the APIs of every installed
    // driver can select a renderer the game never uses (including in software mode).
    private static readonly (string Class, string Module, GraphicsApiType Api)[] UnrealDrivers =
    [
        ("GlideDrv.GlideRenderDevice", "GlideDrv.dll", GraphicsApiType.Glide),
        ("D3DDrv.D3DRenderDevice", "D3DDrv.dll", GraphicsApiType.DirectDraw),
        ("D3D8Drv.D3D8RenderDevice", "D3D8Drv.dll", GraphicsApiType.DirectX8),
        ("D3D9Drv.D3D9RenderDevice", "D3D9Drv.dll", GraphicsApiType.DirectX9),
        ("OpenGLDrv.OpenGLRenderDevice", "OpenGLDrv.dll", GraphicsApiType.OpenGL),
    ];

    internal static (GraphicsApiType Primary, HashSet<GraphicsApiType> All)? UnrealGame(string folder)
    {
        if (string.IsNullOrEmpty(folder) || !File.Exists(Path.Combine(folder, "Engine.dll"))
            || !File.Exists(Path.Combine(folder, "Core.dll"))) return null;
        var exe = new PeHeaderService().FindGameExe(folder);
        if (exe == null || ReadImports(exe) is not { UnrealSelection: not null } imports) return null;
        return (imports.Primary, imports.All);
    }

    private static string? UnrealDevice(string ini)
    {
        if (!File.Exists(ini)) return null;
        using var stream = new FileStream(ini, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (stream.Length > 512 * 1024) return null;
        using var reader = new StreamReader(stream);
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string section = "";
        while (reader.ReadLine() is { } raw)
        {
            var line = raw.Trim();
            if (line.StartsWith('[')) { section = line.ToLowerInvariant(); continue; }
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            var key = line[..eq].Trim().ToLowerInvariant();
            if (!(section == "[engine.engine]" && key is "gamerenderdevice" or "windowedrenderdevice" or "renderdevice")
                && !(section == "[windrv.windowsclient]" && key == "startupfullscreen")) continue;
            var value = line[(eq + 1)..].Trim().Trim('"');
            if (!values.TryAdd(key, value) && !values[key].Equals(value, StringComparison.OrdinalIgnoreCase)) return null;
        }
        // RenderDevice can be a stale default even if it names a real, installed driver.
        var game = values.GetValueOrDefault("gamerenderdevice");
        var window = values.GetValueOrDefault("windowedrenderdevice");
        if (game == null && window == null) return values.GetValueOrDefault("renderdevice");
        if (window == null || string.Equals(game, window, StringComparison.OrdinalIgnoreCase)) return game;
        if (bool.TryParse(values.GetValueOrDefault("startupfullscreen"), out bool full)) return full ? game : window;
        return null;
    }

    private static void ReadUnrealRenderers(string exe, Imports game)
    {
        string folder = Path.GetDirectoryName(exe) ?? "";
        string? device = null;
        try { device = UnrealDevice(Path.ChangeExtension(exe, ".ini")); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            // A temporarily locked INI must not let the generic DLL fallback pick a driver.
            CrashReporter.Log($"[GraphicsApiDetector] Unreal renderer configuration unavailable: {ex.Message}");
        }
        if (device == null && !UnrealDrivers.Any(driver => File.Exists(Path.Combine(folder, driver.Module)))) return;
        game.UnrealSelection = GraphicsApiType.Unknown;
        foreach (var (driver, name, expected) in UnrealDrivers)
        {
            string path = Path.Combine(folder, name);
            if (!File.Exists(path) || ReadImports(path) is not { IsDll: true, Engine: true, Core: true } module
                || module.Bits != game.Bits) continue;
            bool selected = driver.Equals(device, StringComparison.OrdinalIgnoreCase);
            var api = module.Primary;
            // UE2 uses the same D3DDrv class with D3D8 in some titles.
            if (expected == GraphicsApiType.DirectDraw && api == GraphicsApiType.Unknown && selected && UsesDirectDraw7(path))
            {
                api = GraphicsApiType.DirectDraw;
                module.LegacyDlls.Add("ddraw.dll");
            }
            if (api != expected && !(expected == GraphicsApiType.DirectDraw && api is GraphicsApiType.DirectX8 or GraphicsApiType.DirectX9))
                continue;
            game.All.Add(api);
            if (!selected) continue;
            game.UnrealSelection = api;
            foreach (var dll in module.LegacyDlls)
                if (DllMap[dll] == api) game.LegacyDlls.Add(dll);
        }
    }

    // An early D3DDrv can resolve DirectDrawCreateEx dynamically. Require both
    // binary COM interface IDs (Windows SDK ddraw.h/d3d.h) and the factory name in
    // mapped PE data. A DLL string, diagnostic text or overlay alone cannot qualify.
    private static bool UsesDirectDraw7(string module)
    {
        using var stream = File.OpenRead(module);
        using var pe = new PEReader(stream);
        var draw = new Guid("15e65ec0-3b9c-11d2-b92f-00609797ea5b").ToByteArray();
        var d3d = new Guid("f5049e77-4861-11d2-a407-00a0c90629a8").ToByteArray();
        bool hasDraw = false, hasD3D = false, factory = false;
        int budget = 4 * 1024 * 1024;
        foreach (var section in pe.PEHeaders.SectionHeaders)
        {
            if (section.Name is not (".data" or ".rdata") || section.SizeOfRawData <= 0) continue;
            if (section.SizeOfRawData > budget) return false;
            budget -= section.SizeOfRawData;
            var bytes = pe.GetSectionData(section.VirtualAddress).GetContent().AsSpan();
            hasDraw |= bytes.IndexOf(draw) >= 0;
            hasD3D |= bytes.IndexOf(d3d) >= 0;
            factory |= bytes.IndexOf("\0DirectDrawCreateEx\0"u8) >= 0;
        }
        return hasDraw && hasD3D && factory;
    }

    // Specific engine modules may be the game's only graphics entry point (GoldSrc's
    // software renderer, Unreal drivers, Turok's Video_3DFx). Never scan the wrapper itself.
    internal static bool IsRendererModule(string name) =>
        name.ToLowerInvariant() is "sw.dll" or "hw.dll" or "glidedrv.dll" or "d3ddrv.dll" or "d3d8drv.dll" or "opengldrv.dll"
            or "render.dll" or "renderer.dll" or "ref_gl.dll" or "ref_soft.dll"
        || name.StartsWith("video_", StringComparison.OrdinalIgnoreCase);

    internal static IEnumerable<string> RendererModules(string folder) =>
        Directory.EnumerateFiles(folder, "*.dll", SearchOption.TopDirectoryOnly)
            .Where(path => IsRendererModule(Path.GetFileName(path)));

    /// <summary>
    /// Exact legacy DLLs from imports or an independently verified selected UE renderer.
    /// Directory fallback for other engines also includes their known renderer modules.
    /// </summary>
    internal static IReadOnlySet<string> DetectLegacyDlls(string path) => LegacyEvidence(path, hints: false);

    /// <summary>Optional dynamic-loader clues only. Never use strings alone to select a wrapper.</summary>
    internal static IReadOnlySet<string> DetectLegacyHints(string path) => LegacyEvidence(path, hints: true);

    private static HashSet<string> LegacyEvidence(string path, bool hints)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool Add(string file)
        {
            var imports = ReadImports(file);
            if (imports == null) return false;
            if (!hints) result.UnionWith(imports.LegacyDlls);
            else ReadLegacyHints(file, imports.LegacyDlls, result);
            return imports.UnrealSelection.HasValue;
        }
        try
        {
            if (File.Exists(path)) Add(path);
            else if (Directory.Exists(path) && !PeHeaderService.IsNexusCarrierFolder(path))
            {
                if (new PeHeaderService().FindGameExe(path) is { } exe && Add(exe) && !hints) return result;
                foreach (var module in RendererModules(path)) Add(module);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            CrashReporter.Log($"[GraphicsApiDetector.LegacyEvidence] '{path}': {ex.Message}");
        }
        return result;
    }

    // This bounded probe is opt-in, never part of a library scan. Look for whole
    // NUL-terminated LoadLibrary arguments, including wide strings across chunk edges.
    private static void ReadLegacyHints(string file, HashSet<string> imports, HashSet<string> result)
    {
        var names = DllMap.Where(pair => IsLegacy(pair.Value) && !imports.Contains(pair.Key)).Select(pair => pair.Key).ToArray();
        if (names.Length == 0) return;
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        const int overlap = 32;
        var bytes = new byte[ImportReadSize + overlap];
        int remaining = (int)Math.Min(stream.Length, 16 * 1024 * 1024);
        int keep = 0;
        while (remaining > 0)
        {
            int read = Math.Min(ImportReadSize, remaining);
            stream.ReadExactly(bytes.AsSpan(keep, read));
            int size = keep + read;
            var ascii = Encoding.Latin1.GetString(bytes, 0, size);
            var wide = Encoding.Unicode.GetString(bytes, 0, size & ~1);
            foreach (var dll in names)
            {
                if (result.Contains(dll)) continue;
                var pattern = "\0" + dll + "\0";
                if (ascii.Contains(pattern, StringComparison.OrdinalIgnoreCase) ||
                    wide.Contains(pattern, StringComparison.OrdinalIgnoreCase))
                    result.Add(dll);
            }
            keep = Math.Min(size, overlap);
            bytes.AsSpan(size - keep, keep).CopyTo(bytes);
            remaining -= read;
        }
    }

    /// <summary>
    /// Returns true if the API set contains both a DirectX API (DirectX8–12) and Vulkan,
    /// indicating a dual-API game.
    /// </summary>
    public static bool IsDualApi(HashSet<GraphicsApiType> apis)
    {
        if (apis == null || !apis.Contains(GraphicsApiType.Vulkan))
            return false;

        return apis.Contains(GraphicsApiType.DirectX8) ||
               apis.Contains(GraphicsApiType.DirectX9) ||
               apis.Contains(GraphicsApiType.DirectX10) ||
               apis.Contains(GraphicsApiType.DirectX11) ||
               apis.Contains(GraphicsApiType.DirectX12);
    }

    /// <summary>
    /// Returns the short display label for a <see cref="GraphicsApiType"/> value.
    /// </summary>
    public static string GetLabel(GraphicsApiType api) => api switch
    {
        GraphicsApiType.DirectDraw => "DirectDraw",
        GraphicsApiType.Glide     => "Glide",
        GraphicsApiType.DirectX8  => "DX8",
        GraphicsApiType.DirectX9  => "DX9",
        GraphicsApiType.DirectX10 => "DX10",
        GraphicsApiType.DirectX11 => "DX11",
        GraphicsApiType.DirectX12 => "DX12",
        GraphicsApiType.Vulkan    => "VLK",
        GraphicsApiType.OpenGL    => "OGL",
        _                         => "",
    };

    /// <summary>
    /// Builds a display label from a set of detected APIs, filtering out legacy/alternative
    /// APIs when a modern API is present. Valid multi-API combos: DX11/12 + VLK only.
    /// OGL, DX9, DX10, DX8 only appear alone.
    /// </summary>
    public static string GetMultiLabel(HashSet<GraphicsApiType> apis, GraphicsApiType primary)
    {
        if (apis.Count <= 1) return GetLabel(primary);

        var hasDx = apis.Contains(GraphicsApiType.DirectX11) || apis.Contains(GraphicsApiType.DirectX12);
        var hasVlk = apis.Contains(GraphicsApiType.Vulkan);

        // DX11/12 + Vulkan (native dual-API games)
        if (hasDx && hasVlk)
            return "DX11/12 / VLK";

        // Legacy DX (8/9/10) + Vulkan via DXVK — show original API alongside VLK
        if (hasVlk)
        {
            if (apis.Contains(GraphicsApiType.DirectX9))  return "DX9 / VLK";
            if (apis.Contains(GraphicsApiType.DirectX10)) return "DX10 / VLK";
            if (apis.Contains(GraphicsApiType.DirectX8))  return "DX8 / VLK";
        }

        // Otherwise just show the primary
        return GetLabel(primary);
    }

    /// <summary>
    /// Detects the graphics API for a Unity game by reading its boot.config file.
    /// Unity's <c>gfx-device-type</c> setting maps to a graphics API; when absent,
    /// Unity defaults to DirectX 11 on Windows.
    /// </summary>
    /// <param name="installPath">The game's install directory (where the exe lives).</param>
    /// <returns>The detected API, or <see cref="GraphicsApiType.Unknown"/> if no Unity data folder is found.</returns>
    public static GraphicsApiType DetectUnityFromBootConfig(string installPath)
    {
        try
        {
            // Find the _Data folder (e.g. "AI-LIMIT_Data")
            foreach (var dir in Directory.GetDirectories(installPath))
            {
                if (!Path.GetFileName(dir).EndsWith("_Data", StringComparison.OrdinalIgnoreCase))
                    continue;

                var bootConfig = Path.Combine(dir, "boot.config");
                if (!File.Exists(bootConfig))
                {
                    // Old Unity builds (Unity 5 and earlier) don't have boot.config
                    // but the _Data folder is still a definitive Unity signal.
                    // Unity defaults to DX11 on Windows.
                    return GraphicsApiType.DirectX11;
                }

                // Parse key=value lines looking for gfx-device-type
                foreach (var line in File.ReadLines(bootConfig))
                {
                    var trimmed = line.Trim();
                    if (!trimmed.StartsWith("gfx-device-type=", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var valueStr = trimmed.Substring("gfx-device-type=".Length).Trim();
                    if (int.TryParse(valueStr, out int deviceType))
                    {
                        return deviceType switch
                        {
                            2  => GraphicsApiType.DirectX9,
                            17 => GraphicsApiType.DirectX11,
                            18 => GraphicsApiType.DirectX12,
                            21 => GraphicsApiType.Vulkan,
                            4  => GraphicsApiType.OpenGL,
                            _  => GraphicsApiType.DirectX11, // unknown value → Unity default
                        };
                    }
                }

                // boot.config exists but no gfx-device-type → Unity defaults to DX11 on Windows
                return GraphicsApiType.DirectX11;
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[GraphicsApiDetector] Error reading Unity boot.config in '{installPath}': {ex.Message}");
        }

        return GraphicsApiType.Unknown;
    }

    /// <summary>
    /// Parses a graphics API string from the manifest into a <see cref="GraphicsApiType"/>.
    /// Accepts values like "DX8", "DX9", "DX10", "DX11", "DX12", "Vulkan", "OpenGL".
    /// Returns <see cref="GraphicsApiType.Unknown"/> for unrecognized values.
    /// </summary>
    public static GraphicsApiType ParseApiString(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return GraphicsApiType.Unknown;

        return value.Trim().ToUpperInvariant() switch
        {
            "DDRAW" or "DIRECTDRAW" or "D3DIM" or "D3DIMM" or "D3DIM700" => GraphicsApiType.DirectDraw,
            "DX1" or "DX2" or "DX3" or "DX5" or "DX6" or "DX7" => GraphicsApiType.DirectDraw,
            "D3D1" or "D3D2" or "D3D3" or "D3D5" or "D3D6" or "D3D7" => GraphicsApiType.DirectDraw,
            "GLIDE" or "GLIDE2X" or "GLIDE3X" => GraphicsApiType.Glide,
            "DX8" or "D3D8" => GraphicsApiType.DirectX8,
            "DX9"    => GraphicsApiType.DirectX9,
            "DX10"   => GraphicsApiType.DirectX10,
            "DX11"   => GraphicsApiType.DirectX11,
            "DX12"   => GraphicsApiType.DirectX12,
            "VULKAN" => GraphicsApiType.Vulkan,
            "VLK"    => GraphicsApiType.Vulkan,
            "OPENGL" => GraphicsApiType.OpenGL,
            "OGL"    => GraphicsApiType.OpenGL,
            _        => GraphicsApiType.Unknown,
        };
    }
    /// <summary>
    /// Parses a comma-separated list of API tags (e.g. "DX12, VLK") into a set
    /// of GraphicsApiType values. Unknown tokens are silently ignored.
    /// Returns an empty set if the input is null/empty or contains no valid tokens.
    /// </summary>
    public static HashSet<GraphicsApiType> ParseApiStrings(string? value)
    {
        var result = new HashSet<GraphicsApiType>();
        if (string.IsNullOrWhiteSpace(value))
            return result;

        foreach (var token in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var api = ParseApiString(token);
            if (api != GraphicsApiType.Unknown)
                result.Add(api);
        }

        return result;
    }
}
