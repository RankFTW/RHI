using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Package = RenoDXCommander.Services.NrNexusPackage;

namespace RenoDXCommander.Services;

/// <summary>Pairs the opt-in Bridge with an existing, verified Full/Core stage.
/// The kit is data only. Neither the PowerShell installers nor any DLL is executed.</summary>
internal sealed class NrNexusBridgePackage(HttpClient http, string data, Action<string> log)
{
    internal sealed record FileEntry(string FullPath, long Bytes, string Sha256, byte[]? Embedded = null);
    internal sealed record Verified(string Directory, string Version, string Source, IReadOnlyDictionary<string, FileEntry> Files,
        int Schema = 1);

    private sealed record Manifest(int Schema, string Version, string Tag, string Source, string FullSha256, string CoreSha256,
        Package.PayloadFile[] Files);
    private sealed record Receipt(string Archive, string Sha256, string ManifestSha256);
    private sealed record HashRow(string Path, string Sha256);

    private const string KitManifest = "Bridge/PAYLOAD.json";
    private const string CacheReceipt = "rhi-bridge.json";
    private const string Effect = "reshade-shaders/Shaders/NR Nexus.fx";
    private const string HeadersLicense = "licenses/Vulkan-Headers/Apache-2.0.txt";
    private const long MaxKitBytes = 128L * 1024 * 1024;
    private static readonly string[] Kit =
    [
        "Bridge/Manage.ps1", "Bridge/Inspect.ps1", "Bridge/nexus-carrier.exe",
        "Bridge/renodx-dlss5-bridge.addon32", "Bridge/renodx-dlss5-bridge.addon64",
        "Bridge/ReShade32.dll", "Bridge/ReShade32.json", "Bridge/SOURCE32.json",
        "Vulkan/GameFiles.ps1", "Vulkan/Compatibility.ini", "Vulkan/ReShade64.json", "Vulkan/PAYLOAD.json", "dxgi.dll",
    ];
    internal const string OfficialLock = "Bridge/reshade-official.lock.json";
    private static readonly string[] Companions =
    [
        OfficialLock, "Bridge/nexus-wgl32.dll", "Bridge/nexus-wgl64.dll",
        "Bridge/DX10/x86/nexus-dx10.dll", "Bridge/DX10/x64/nexus-dx10.dll",
        "Bridge/VulkanWSI/x86/nexus-vulkan-wsi32.dll", "Bridge/VulkanWSI/x86/nexus-vulkan-wsi32.json",
        "Bridge/VulkanWSI/x64/nexus-vulkan-wsi64.dll", "Bridge/VulkanWSI/x64/nexus-vulkan-wsi64.json",
    ];
    private static readonly string[] Required =
    [
        "licenses/LICENSE", "licenses/THIRD_PARTY_NOTICES.md", "licenses/ReShade/SOURCE.json",
        "licenses/ReShade/LICENSE.md", "licenses/ReShade/Runtime/ReShade-LICENSE.md",
        "licenses/RenoDX/LICENSE", "licenses/NVIDIA-DLSS/LICENSE.txt", HeadersLicense, Effect,
        NrNexusService.Addon64, "NR-Nexus/VERSION.txt", "NR-Nexus/DEPENDENCIES.json",
        "NR-Nexus/nexus-temporal.dll", "NR-Nexus/nvngx_dlssnr.dll", "NR-Nexus/licenses/RenoFX/LICENSE",
        "NR-Nexus/licenses/temporal/NVIDIA-VFG/Notice.txt",
    ];
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        AllowDuplicateProperties = false,
    };
    private readonly Package _package = new(http, data, log);

    private static T Read<T>(string path) where T : class
    {
        using var input = File.OpenRead(path);
        if (input.Length is <= 0 or > 4 * 1024 * 1024) throw new InvalidDataException("Invalid Nexus metadata length.");
        try { return JsonSerializer.Deserialize<T>(input, Json) ?? throw new InvalidDataException("Empty Nexus metadata."); }
        catch (JsonException ex) { throw new InvalidDataException($"Invalid Nexus metadata: {Path.GetFileName(path)}.", ex); }
    }

    private static bool Digest(string? value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);
    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    private static string Hash(string path)
    {
        using var input = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(input));
    }

    internal static void CheckRelative(string path, bool gameFile = false)
    {
        if (string.IsNullOrEmpty(path) || path.Length > 512 ||
            !Regex.IsMatch(path, gameFile ? @"\A[\p{L}\p{M}\p{N}_. ()/-]+\z" : @"\A[A-Za-z0-9_. /-]+\z") ||
            path.Split('/').Any(s => s.Length == 0 || s.EndsWith('.') || s.EndsWith(' ') ||
                Regex.IsMatch(s, @"^(?:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)))
            throw new InvalidDataException($"Invalid Nexus package path: {path}.");
    }

    private static string Inside(string root, string relative)
    {
        CheckRelative(relative);
        var full = FileHelper.SafeCombine(root, relative) ?? throw new InvalidDataException($"Invalid package path: {relative}.");
        // Refuse existing links anywhere below the caller-selected root. Extraction
        // happens only in a newly-created work directory.
        for (var current = full; current != null && !Same(current, Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)));
            current = Path.GetDirectoryName(current))
            if ((File.Exists(current) || Directory.Exists(current)) && File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException($"Linked Nexus staging path: {relative}.");
        return full;
    }

    internal static void CheckZip(ZipArchive zip, bool kit)
    {
        long remaining = kit ? MaxKitBytes : 8L * 1024 * 1024 * 1024;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (zip.Entries.Count is 0 or > 4096) throw new InvalidDataException("Invalid Nexus archive file count.");
        foreach (var entry in zip.Entries)
        {
            CheckRelative(entry.FullName);
            if (!names.Add(entry.FullName) || entry.Length <= 0 || entry.Length > remaining ||
                ((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000 ||
                (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0 ||
                (kit && entry.FullName != KitManifest && !KitPath(entry.FullName)))
                throw new InvalidDataException($"Invalid or duplicate package file: {entry.FullName}.");
            remaining -= entry.Length;
        }
    }

    private static bool KitPath(string path) => Kit.Contains(path, StringComparer.Ordinal) || Companions.Contains(path, StringComparer.Ordinal) ||
        Regex.IsMatch(path, @"\Alicenses/(?:[A-Za-z0-9][A-Za-z0-9_.-]*/)*(?:LICENSE|[A-Za-z0-9][A-Za-z0-9_.-]*\.(?:md|txt|mit|json))\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) && path.StartsWith("licenses/", StringComparison.Ordinal);

    private static string ReadFullKey(string sourceDir)
    {
        var receipt = Read<Package.PayloadReceipt>(Inside(sourceDir, "rhi-payload.json"));
        if (!Digest(receipt.Full?.Sha256) || !Digest(receipt.Core?.Sha256))
            throw new InvalidDataException("Refresh the NR Nexus Full/Core stage before installing the Bridge.");
        return receipt.Full!.Sha256.ToUpperInvariant();
    }

    private string CacheFor(string sourceDir) => Inside(data, "nr-nexus-bridge/" + ReadFullKey(sourceDir));

    internal Verified VerifyCached(string sourceDir) => Verify(CacheFor(sourceDir), sourceDir);

    internal Verified? TryVerifyCached(string sourceDir)
    {
        var cache = CacheFor(sourceDir);
        if (!Directory.Exists(cache)) return null;
        try { return Verify(cache, sourceDir); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or InvalidDataException)
        {
            log($"[NR Nexus Bridge] Cached kit needs repair: {ex.Message}");
            return null;
        }
    }

    // A damaged receipt can be recovered only if the original manifest still
    // matches the verified download. An intact receipt for another kit wins.
    private void CheckRepairTarget(string cache, string name, string hash, string? manifestHash = null)
    {
        string path = Inside(cache, CacheReceipt);
        string manifest = Inside(cache, KitManifest);
        Receipt? prior = null;
        if (File.Exists(path))
        {
            try { prior = Read<Receipt>(path); }
            catch (InvalidDataException ex) { log($"[NR Nexus Bridge] Checking original manifest after receipt failure: {ex.Message}"); }
        }
        if (prior != null && !string.IsNullOrEmpty(prior.Archive) && Digest(prior.Sha256))
        {
            if (prior.Archive != name || !Same(prior.Sha256, hash))
                throw new InvalidDataException("A different Bridge already exists for this exact Nexus build.");
            // When the old inventory is intact, detect unrelated files before
            // downloading. Always check again against the verified replacement.
            if (manifestHash == null && File.Exists(manifest) && Same(Hash(manifest), prior.ManifestSha256))
            {
                var rows = Read<Manifest>(manifest).Files;
                if (rows is not { Length: > 0 and < 4096 } || rows.Any(r => r == null || string.IsNullOrEmpty(r.Path) || !KitPath(r.Path)))
                    throw new InvalidDataException("Invalid Bridge cache inventory.");
                CheckKitContents(cache, cache, KitInventory(rows.Select(r => r.Path)));
            }
            return;
        }
        if (!File.Exists(manifest) || (manifestHash != null && !Same(Hash(manifest), manifestHash)))
            throw new InvalidDataException("Cannot identify the existing Bridge cache.");
    }

    private static HashSet<string> KitInventory(IEnumerable<string> files) =>
        files.Append(KitManifest).Append(CacheReceipt).ToHashSet(StringComparer.Ordinal);

    internal async Task<Verified> StageAsync(GitHubAsset bridge, string sourceDir,
        IProgress<(string message, double percent)>? progress = null)
    {
        var version = Read<Package.PayloadReceipt>(Inside(sourceDir, "rhi-payload.json")).Version;
        if (string.IsNullOrEmpty(version) || !Regex.IsMatch(version, @"\A\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?\z") ||
            !Regex.IsMatch(bridge.Name, @"\ABridge-Nexus-v" + Regex.Escape(version) + @"-[0-9a-f]{8}\.zip\z") ||
            bridge.Url != $"https://github.com/williamstosh/DLSS5-NR-Nexus/releases/download/v{version}/{bridge.Name}" ||
            bridge.Size is <= 0 or > MaxKitBytes || !Digest(bridge.Sha256))
            throw new InvalidDataException("Invalid official NR Nexus Bridge asset.");
        var cache = CacheFor(sourceDir);
        if (Directory.Exists(cache))
        {
            CheckRepairTarget(cache, bridge.Name, bridge.Sha256!);
            if (TryVerifyCached(sourceDir) is { } cached) return cached;
        }

        // A broken base cannot be repaired by downloading the Bridge.
        Package.ReadVerifiedReceipt(sourceDir, version);
        var work = NewWork();
        try
        {
            var path = Path.Combine(work, bridge.Name);
            await _package.DownloadBridgeAsync(bridge, path, progress).ConfigureAwait(false);
            return StageKit(path, sourceDir, work, bridge.Sha256);
        }
        finally { Cleanup(work); }
    }

    private string NewWork() => Directory.CreateDirectory(Path.Combine(data, "nr-nexus-bridge-stage-" + Guid.NewGuid().ToString("N"))).FullName;
    private void Cleanup(string work)
    {
        try { Directory.Delete(work, true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { log($"[NR Nexus Bridge] {ex.Message}"); }
    }

    internal Verified StageLocal(string bridgeZip, string sourceDir)
    {
        var work = NewWork();
        try { return StageKit(bridgeZip, sourceDir, work, null); }
        finally { Cleanup(work); }
    }

    /// <summary>Offline import never downloads a dependency, overwrites an existing stage
    /// or executes a bundled installer. A Core import needs verified cached objects.</summary>
    internal Verified StageLocal(string bridgeZip, string packageZip, string manifestPath, string sourceDir)
    {
        var work = NewWork();
        try
        {
            var index = Read<Package.Index>(manifestPath);
            var target = Path.GetFullPath(sourceDir);
            bool exists = Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any();
            var output = exists ? target : Directory.CreateDirectory(Path.Combine(work, "payload")).FullName;
            _package.ImportBridgeBase(index, packageZip, output, exists);
            var kit = StageKit(bridgeZip, output, work, null);
            if (exists) return kit;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            if (Directory.Exists(target)) Directory.Delete(target, false);
            Directory.Move(output, target);
            return Relocate(kit, output, target);
        }
        finally { Cleanup(work); }
    }

    private static Verified Relocate(Verified kit, string from, string to)
    {
        string prefix = Path.TrimEndingDirectorySeparator(Path.GetFullPath(from)) + Path.DirectorySeparatorChar;
        var files = kit.Files.ToDictionary(p => p.Key, p => p.Value.FullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? p.Value with { FullPath = Path.Combine(to, p.Value.FullPath[prefix.Length..]) } : p.Value, StringComparer.Ordinal);
        return kit with { Directory = Same(kit.Directory, from) ? to : kit.Directory, Files = new ReadOnlyDictionary<string, FileEntry>(files) };
    }

    private Verified StageKit(string path, string sourceDir, string work, string? expected)
    {
        bool online = expected != null;
        string name = Path.GetFileName(path);
        if (expected == null && File.Exists(path + ".sha256"))
        {
            var checksum = File.ReadAllText(path + ".sha256").TrimEnd('\r', '\n');
            if (checksum.Length != 66 + name.Length || checksum[64..] != "  " + name || !Digest(checksum[..64]))
                throw new InvalidDataException("Invalid Nexus Bridge checksum file.");
            expected = checksum[..64];
        }
        using var stream = File.OpenRead(path);
        if (stream.Length is <= 0 or > MaxKitBytes) throw new InvalidDataException("Invalid Bridge ZIP length.");
        string hash = Convert.ToHexString(SHA256.HashData(stream));
        if (expected != null && !Same(expected, hash)) throw new InvalidDataException("Bridge ZIP hash mismatch.");
        var cache = CacheFor(sourceDir);
        if (!online && Directory.Exists(cache))
        {
            var prior = Read<Receipt>(Inside(cache, CacheReceipt));
            if (prior.Archive != name || !Same(prior.Sha256, hash))
                throw new InvalidDataException("A different Bridge already exists for this exact Nexus build.");
            return Verify(cache, sourceDir);
        }
        stream.Position = 0;
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        CheckZip(zip, true);
        if (zip.GetEntry(KitManifest) == null) throw new InvalidDataException("Missing Bridge manifest.");
        var root = Directory.CreateDirectory(Path.Combine(work, "kit")).FullName;
        foreach (var entry in zip.Entries)
        {
            var output = Inside(root, entry.FullName);
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            entry.ExtractToFile(output);
        }
        var receipt = new Receipt(name, hash, Hash(Inside(root, KitManifest)));
        File.WriteAllText(Inside(root, CacheReceipt), JsonSerializer.Serialize(receipt, Json));
        var result = Verify(root, sourceDir);
        Directory.CreateDirectory(Path.GetDirectoryName(cache)!);
        if (online && Directory.Exists(cache))
        {
            CheckRepairTarget(cache, name, hash, receipt.ManifestSha256);
            CheckKitContents(cache, cache, KitInventory(result.Files.Keys.Where(KitPath)));

            // The previous cache stays outside work: a failed rollback must
            // never let the caller's finally delete the last installed copy.
            string previous = cache + ".old-" + Guid.NewGuid().ToString("N");
            Directory.Move(cache, previous);
            try { Directory.Move(root, cache); }
            catch (Exception failure)
            {
                try { Directory.Move(previous, cache); }
                catch (Exception rollback)
                { throw new AggregateException($"Bridge cache rollback failed. Previous kit retained in {previous}.", failure, rollback); }
                throw;
            }
            Cleanup(previous);
        }
        else Directory.Move(root, cache);
        return Relocate(result, root, cache);
    }

    internal static Verified Verify(string bridgeDir, string sourceDir)
    {
        bridgeDir = Path.GetFullPath(bridgeDir);
        sourceDir = Path.GetFullPath(sourceDir);
        var cached = Read<Receipt>(Inside(bridgeDir, CacheReceipt));
        string manifestPath = Inside(bridgeDir, KitManifest);
        if (!Digest(cached.Sha256) || !Same(Hash(manifestPath), cached.ManifestSha256))
            throw new InvalidDataException("The staged Bridge manifest changed.");
        var kit = Read<Manifest>(manifestPath);
        bool local = kit.Tag == "unpublished";
        if (kit.Schema is not (1 or 2) || kit.Files is not { Length: > 0 and < 4096 } ||
            string.IsNullOrEmpty(kit.Source) || !Regex.IsMatch(kit.Source, @"\A[0-9a-f]{40}\z") ||
            string.IsNullOrEmpty(kit.Version) || !Regex.IsMatch(kit.Version, @"\A\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?\z") ||
            (!local && kit.Tag != "v" + kit.Version) || !Digest(kit.FullSha256) || !Digest(kit.CoreSha256) ||
            cached.Archive != $"Bridge-Nexus-v{kit.Version}-{kit.Source[..8]}{(local ? "-local-dev" : "")}.zip")
            throw new InvalidDataException("Invalid Bridge package identity.");

        var files = new Dictionary<string, FileEntry>(StringComparer.Ordinal);
        var expected = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { KitManifest, CacheReceipt };
        foreach (var row in kit.Files)
        {
            if (row == null || string.IsNullOrEmpty(row.Path) || !KitPath(row.Path) || !expected.Add(row.Path) ||
                !Digest(row.Sha256) || row.Bytes is <= 0 or > MaxKitBytes)
                throw new InvalidDataException("Invalid Bridge file list.");
            string full = Inside(bridgeDir, row.Path);
            if (!File.Exists(full) || new FileInfo(full).Length != row.Bytes || !Same(Hash(full), row.Sha256))
                throw new InvalidDataException($"Missing or changed Bridge file: {row.Path}.");
            files.Add(row.Path, new(full, row.Bytes, row.Sha256));
        }
        CheckKitContents(bridgeDir, bridgeDir, expected);
        if (expected.Count != 0 || !Kit.All(files.ContainsKey) || Companions.Any(p => files.ContainsKey(p) != (kit.Schema == 2)))
            throw new InvalidDataException("Incomplete or mismatched Bridge kit.");
        if (kit.Schema == 2)
        {
            NrNexusBridgeHosts.CheckLock(files[OfficialLock]);
            foreach (var bits in new[] { 32, 64 })
            {
                var arch = bits == 32 ? "x86" : "x64";
                var path = files[$"Bridge/VulkanWSI/{arch}/nexus-vulkan-wsi{bits}.json"].FullPath;
                var doc = Read<LayerManifest>(path);
                if (doc.Format != "1.2.1" || doc.Layers.ValueKind != JsonValueKind.Undefined ||
                    doc.Layer is not { Name: NrNexusBridgeLaunch.WsiName, Type: "GLOBAL" } layer ||
                    layer.Library != $@".\nexus-vulkan-wsi{bits}.dll" || layer.Arch != bits.ToString() ||
                    layer.Components.ValueKind != JsonValueKind.Undefined ||
                    layer.Disable.ValueKind != JsonValueKind.Undefined || layer.Enable.ValueKind != JsonValueKind.Undefined)
                    throw new InvalidDataException("Invalid Nexus Vulkan WSI layer.");
            }
        }

        // The x64 stage remaps top-level licenses into NR-Nexus/licenses. Those notices
        // are also shipped in the kit. Native NR-Nexus/licenses entries stay in place.
        var receipt = Package.ReadVerifiedReceipt(sourceDir, kit.Version);
        if (receipt.Version != kit.Version || receipt.Full == null || receipt.Core == null ||
            !Same(receipt.Full.Sha256, kit.FullSha256) || !Same(receipt.Core.Sha256, kit.CoreSha256) ||
            receipt.Core.Name != $"RHI-Nexus-v{kit.Version}-core.zip" || receipt.Core.Bytes <= 0 || receipt.Full.Bytes <= 0 ||
            !Regex.IsMatch(receipt.Full.Name, @"\ANR-Nexus-v" + Regex.Escape(kit.Version) +
                @"-[0-9a-f]{8,40}" + (local ? "-local-dev" : "") + @"-windows-x64\.zip\z"))
            throw new InvalidDataException("Bridge and Nexus Full/Core archive identities differ.");

        var payload = new Dictionary<string, string>(StringComparer.Ordinal);
        var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in Read<HashRow[]>(files["Vulkan/PAYLOAD.json"].FullPath))
        {
            if (row == null || string.IsNullOrEmpty(row.Path) || !Digest(row.Sha256) ||
                !(row.Path is Effect or NrNexusService.Addon64 || row.Path.StartsWith("NR-Nexus/", StringComparison.Ordinal)) ||
                !targets.Add(row.Path))
                throw new InvalidDataException("Invalid x64 payload list.");
            payload.Add(row.Path, row.Sha256);
        }
        var notices = files.Keys.Where(p => p.StartsWith("licenses/", StringComparison.Ordinal) && p != HeadersLicense)
            .ToHashSet(StringComparer.Ordinal);
        foreach (var row in receipt.Files)
        {
            string full = Inside(sourceDir, row.Path);
            if (payload.Remove(row.Path, out var digest))
            {
                if (row.Bytes <= 0 || !Same(row.Sha256, digest)) throw new InvalidDataException($"Incorrect x64 payload: {row.Path}.");
                files.Add(row.Path, new(full, row.Bytes, row.Sha256));
            }
            else
            {
                string rel = row.Path.StartsWith("NR-Nexus/licenses/", StringComparison.Ordinal) ? row.Path["NR-Nexus/".Length..] : "";
                if (!notices.Remove(rel) || !Same(files[rel].Sha256, row.Sha256) || files[rel].Bytes != row.Bytes)
                    throw new InvalidDataException($"Unexpected x64 file or license mismatch: {row.Path}.");
            }
        }
        if (payload.Count != 0 || notices.Count != 0 || !Required.All(files.ContainsKey))
            throw new InvalidDataException("Incomplete x64 payload or notices.");
        var lines = File.ReadLines(files["NR-Nexus/VERSION.txt"].FullPath).Take(3);
        if (!lines.SequenceEqual([$"Version: {kit.Version}", $"Tag: {kit.Tag}", $"Source: {kit.Source}"]))
            throw new InvalidDataException("Bridge and Nexus x64 were built from different sources.");
        CheckHosts(files, kit.Schema);
        foreach (var (name, file) in files)
            if (Path.GetExtension(name).ToLowerInvariant() is ".dll" or ".exe" or ".addon32" or ".addon64")
                CheckImage(name, file.FullPath, kit.Version, kit.Schema == 1);
        return new(bridgeDir, kit.Version, kit.Source, new ReadOnlyDictionary<string, FileEntry>(files), kit.Schema);
    }

    private static void CheckKitContents(string root, string dir, HashSet<string> expected)
    {
        if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Linked Bridge directory.");
        foreach (var path in Directory.EnumerateFileSystemEntries(dir))
        {
            var rel = Path.GetRelativePath(root, path).Replace('\\', '/');
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException($"Linked Bridge entry: {rel}.");
            if (Directory.Exists(path))
            {
                if (!expected.Any(p => p.StartsWith(rel + "/", StringComparison.Ordinal)))
                    throw new InvalidDataException($"Unexpected Bridge directory: {rel}.");
                CheckKitContents(root, path, expected);
            }
            else if (!expected.Remove(rel)) throw new InvalidDataException($"Unexpected Bridge file: {rel}.");
        }
    }

    private sealed record LayerManifest(LayerInfo Layer, JsonElement Layers,
        [property: System.Text.Json.Serialization.JsonPropertyName("file_format_version")] string Format);
    private sealed record LayerInfo(string Name, string Type,
        [property: System.Text.Json.Serialization.JsonPropertyName("library_path")] string Library,
        [property: System.Text.Json.Serialization.JsonPropertyName("library_arch")] string Arch,
        [property: System.Text.Json.Serialization.JsonPropertyName("component_layers")] JsonElement Components,
        [property: System.Text.Json.Serialization.JsonPropertyName("disable_environment")] JsonElement Disable,
        [property: System.Text.Json.Serialization.JsonPropertyName("enable_environment")] JsonElement Enable);

    // A manual install can use a stock full add-on host or the older integrated
    // build. Match the actual PE and exports without loading or acquiring it.
    internal static bool IsInstalledHost(string path, int bits)
    {
        var name = bits == 32 ? "Bridge/ReShade32.dll" : "dxgi.dll";
        foreach (var integrated in new[] { false, true })
        {
            try { CheckImage(name, path, "", integrated); return true; }
            catch (InvalidDataException) { }
        }
        return false;
    }

    internal static int? GameInputImageBits(string name) => name switch
    {
        "NR-Nexus/gameinput/x86/GameInputRedist.dll" or "NR-Nexus/gameinput/x86/GameInputRawInputProxy.exe" => 32,
        "NR-Nexus/gameinput/x64/GameInputRedist.dll" or "NR-Nexus/gameinput/x64/GameInputRawInputProxy.exe" => 64,
        _ => null,
    };

    private static void CheckImage(string name, string path, string version, bool integratedHost)
    {
        bool x86 = name is "Bridge/ReShade32.dll" or "Bridge/renodx-dlss5-bridge.addon32" or "Bridge/nexus-wgl32.dll"
            || name.StartsWith("Bridge/DX10/x86/", StringComparison.Ordinal) || name.StartsWith("Bridge/VulkanWSI/x86/", StringComparison.Ordinal)
            || GameInputImageBits(name) == 32;
        bool dll = !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
        using var stream = File.OpenRead(path);
        try
        {
            using var pe = new PEReader(stream);
            var h = pe.PEHeaders;
            if (h.CoffHeader.Machine != (x86 ? Machine.I386 : Machine.Amd64) ||
                h.PEHeader?.Magic != (x86 ? PEMagic.PE32 : PEMagic.PE32Plus) ||
                h.IsDll != dll || (h.CoffHeader.Characteristics & Characteristics.ExecutableImage) == 0 ||
                h.SectionHeaders.Length is 0 or > 96)
                throw new InvalidDataException($"Wrong Nexus image architecture or type: {name}.");
            bool companion = Companions.Contains(name, StringComparer.Ordinal);
            if (name is "Bridge/ReShade32.dll" or "dxgi.dll" || companion) CheckExports(pe, name, integratedHost);
            if (companion || name is NrNexusService.Addon64 or "Bridge/renodx-dlss5-bridge.addon32" or "Bridge/renodx-dlss5-bridge.addon64" or "Bridge/nexus-carrier.exe")
            {
                // Win32 version APIs can return empty metadata past MAX_PATH even
                // when File.OpenRead above succeeds. The cache includes a full SHA-256.
                var full = stream.Name;
                if (full.Length >= 260 && !full.StartsWith(@"\\?\", StringComparison.Ordinal)
                    && !full.StartsWith(@"\\.\", StringComparison.Ordinal))
                    full = full.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + full[2..] : @"\\?\" + full;
                var info = FileVersionInfo.GetVersionInfo(full);
                if (info.IsDebug || info.FileVersion != version || info.ProductVersion != version ||
                    info.OriginalFilename != Path.GetFileName(name) || info.ProductName != "NR Nexus")
                    throw new InvalidDataException($"Wrong Nexus build or file version: {name}.");
            }
        }
        catch (Exception ex) when (ex is BadImageFormatException or ArgumentException or OverflowException)
        {
            throw new InvalidDataException($"Invalid PE file: {name}.", ex);
        }
    }

    private static void CheckExports(PEReader pe, string file, bool integratedHost)
    {
        // The normal upstream host can have the same ReShade version. Check the
        // callable exports and bridge-v6 implementation markers without loading it.
        var directory = pe.PEHeaders.PEHeader!.ExportTableDirectory;
        var table = pe.GetSectionData(directory.RelativeVirtualAddress).GetReader(0, 40);
        table.Offset = 20;
        int nFunctions = table.ReadInt32(), count = table.ReadInt32();
        if (count is <= 0 or > 65536 || nFunctions is <= 0 or > 65536)
            throw new InvalidDataException("Invalid ReShade export directory.");
        var functions = pe.GetSectionData(table.ReadInt32()).GetReader(0, 4 * nFunctions);
        var names = pe.GetSectionData(table.ReadInt32()).GetReader(0, 4 * count);
        var ordinals = pe.GetSectionData(table.ReadInt32()).GetReader(0, 2 * count);
        bool host = file is "Bridge/ReShade32.dll" or "dxgi.dll";
        HashSet<string> required = Path.GetFileName(file) switch
        {
            "nexus-wgl32.dll" or "nexus-wgl64.dll" => ["NexusWglControlV1", "NexusWglDelegateV1", "wglSwapBuffers"],
            "nexus-dx10.dll" => ["CreateDXGIFactory", "CreateDXGIFactory1", "DXGID3D10CreateDevice"],
            "nexus-vulkan-wsi32.dll" or "nexus-vulkan-wsi64.dll" => ["vkNegotiateLoaderLayerInterfaceVersion", "NRNexusVulkanWsiV1"],
            _ when !integratedHost => ["ReShadeRegisterAddon", "ReShadeRegisterEvent", "ReShadeGetImGuiFunctionTable",
                "CreateDXGIFactory", "D3D10CreateDevice", "wglSwapBuffers", "vkNegotiateLoaderLayerInterfaceVersion"],
            _ => ["ReShadeNexusVirtualFullscreenV1", "ReShadeNexusReadVirtualFullscreenV1",
                "ReShadeNexusSetFullscreenPolicyV1", "ReShadeNexusSelectFullscreenV1", "ReShadeNexusDelegateWglSwap"],
        };
        for (int i = 0; i < count; i++)
        {
            var name = pe.GetSectionData(names.ReadInt32()).GetReader();
            int index = ordinals.ReadUInt16();
            int length = name.IndexOf(0);
            if (length is <= 0 or > 256) continue;
            var export = name.ReadUTF8(length);
            if (host && !integratedHost && export.StartsWith("ReShadeNexus", StringComparison.Ordinal))
                throw new InvalidDataException("Mixed integrated and standalone Bridge components.");
            if (!required.Remove(export)) continue;
            functions.Offset = 4 * index;
            int rva = functions.ReadInt32();
            if (rva <= 0 || (rva >= directory.RelativeVirtualAddress && rva < (long)directory.RelativeVirtualAddress + directory.Size)
                || pe.GetSectionData(rva).Length == 0) throw new InvalidDataException("Invalid or forwarded Nexus export.");
        }
        if (required.Count != 0) throw new InvalidDataException($"Missing required exports in {file}.");
        if (!host || !integratedHost) return;
        var data = pe.GetSectionData(".rdata").GetContent().AsSpan();
        if (data.IndexOf("NR-VK-FSE/1 create"u8) < 0 || data.IndexOf("NR-WGL-FSE/2 policy="u8) < 0 ||
            data.IndexOf("NR-DXVK-FSE/1 policy="u8) < 0 || data.IndexOf("NR-D3D9-EX/2"u8) < 0 ||
            data.IndexOf("NR-WGL-PFD/1"u8) < 0 || data.IndexOf("NR-WGL-FSE/1 policy="u8) >= 0)
            throw new InvalidDataException("Missing ReShade Bridge fullscreen support.");
    }

    private sealed record HostManifest(string Path, string SourcePath, string Sha256);
    private sealed record Host(string Schema, string SourceTag, string SourceRevision, string SourceTree,
        string BuildLockSha256, string NoticeLockSha256, string Architecture, string Configuration, int FullAddonLevel, int AddonApi,
        string Dll, string FileVersion, string ProductVersion, long DllBytes, string DllSha256, HostManifest VulkanManifest,
        HashRow[] Notices, JsonElement Compatibility, JsonElement BridgeHdr);

    private static void CheckHosts(Dictionary<string, FileEntry> files, int schema)
    {
        static string? RuleName(JsonElement obj, string? key = null)
        {
            if (key != null && (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(key, out obj))) return null;
            return obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty("rule", out var rule) && rule.ValueKind == JsonValueKind.String
                ? rule.GetString() : null;
        }
        Host ReadHost(int bits)
        {
            var info = Read<Host>(files[bits == 32 ? "Bridge/SOURCE32.json" : "licenses/ReShade/SOURCE.json"].FullPath);
            var image = files[bits == 32 ? "Bridge/ReShade32.dll" : "dxgi.dll"];
            var layer = files[bits == 32 ? "Bridge/ReShade32.json" : "Vulkan/ReShade64.json"];
            if (schema == 2 && (info.SourceTag != "v6.9.1" || info.AddonApi != 21 ||
                info.SourceRevision != "564c6c1b0c5fe5861ce3adc3ce8573ef9ecd492a" ||
                info.SourceTree != "ecf9b280689bbd757b57fb303791cd16d4a3165d" ||
                info.Compatibility.ValueKind != JsonValueKind.Undefined || info.BridgeHdr.ValueKind != JsonValueKind.Undefined))
                throw new InvalidDataException("The standalone Bridge requires unmodified ReShade 6.9.1.");
            if (info.Schema != "nr-nexus-reshade-source/1" || info.Architecture != (bits == 32 ? "x86" : "x64") ||
                info.Configuration != "Release" || info.FullAddonLevel != 2 || info.AddonApi < 18 || info.Dll != "dxgi.dll" ||
                !Regex.IsMatch(info.SourceRevision ?? "", @"\A[0-9a-f]{40}\z") || !Regex.IsMatch(info.SourceTree ?? "", @"\A[0-9a-f]{40}\z") ||
                !Digest(info.BuildLockSha256) || !Digest(info.NoticeLockSha256) || !Regex.IsMatch(info.SourceTag ?? "", @"\Av\d+\.\d+\.\d+\z") ||
                info.FileVersion != info.SourceTag![1..] + ".1" || info.ProductVersion != info.SourceTag[1..] + " UNOFFICIAL" ||
                info.DllBytes != image.Bytes || !Same(info.DllSha256, image.Sha256) ||
                info.VulkanManifest?.Path != $"Vulkan/ReShade{bits}.json" || info.VulkanManifest.SourcePath != $"setup/ReShade{bits}.json" ||
                !Same(info.VulkanManifest.Sha256, layer.Sha256) || info.Notices is not { Length: > 0 } ||
                (schema == 1 && (RuleName(info.Compatibility) != "d3d10-system-compiler/1" || RuleName(info.BridgeHdr) != "bridge-hdr-metadata/6" ||
                !info.BridgeHdr.TryGetProperty("metadataRule", out var metadata) || metadata.GetString() != "bridge-hdr-metadata/2" ||
                RuleName(info.BridgeHdr, "fullscreen") != "bridge-fullscreen/3" ||
                RuleName(info.BridgeHdr, "vulkanFullscreen") != "bridge-vulkan-fullscreen/1" ||
                RuleName(info.BridgeHdr, "wglFullscreen") != "bridge-wgl-fullscreen/3")))
                throw new InvalidDataException($"Invalid {bits}-bit ReShade Bridge receipt.");
            var notices = files.Keys.Where(n => n.StartsWith("licenses/ReShade/Runtime/", StringComparison.Ordinal)).ToHashSet(StringComparer.Ordinal);
            foreach (var notice in info.Notices)
                if (notice == null || !notices.Remove(notice.Path) || !Same(files[notice.Path].Sha256, notice.Sha256))
                    throw new InvalidDataException("Invalid ReShade notice.");
            if (notices.Count > 0) throw new InvalidDataException("Incomplete ReShade notice list.");
            using var doc = JsonDocument.Parse(File.ReadAllBytes(layer.FullPath), new() { AllowDuplicateProperties = false });
            var vk = doc.RootElement.GetProperty("layer");
            if (vk.GetProperty("name").GetString() != "VK_LAYER_reshade" || vk.GetProperty("library_path").GetString() != $@".\ReShade{bits}.dll")
                throw new InvalidDataException("Invalid ReShade Vulkan layer.");
            return info;
        }
        try
        {
            var x86 = ReadHost(32);
            var x64 = ReadHost(64);
            var equivalent = File.ReadAllText(files["Vulkan/ReShade64.json"].FullPath)
                .Replace("ReShade64.dll", "ReShade32.dll").Replace("64-bit", "32-bit");
            if (x86.SourceTag != x64.SourceTag || x86.SourceRevision != x64.SourceRevision || x86.SourceTree != x64.SourceTree ||
                x86.AddonApi != x64.AddonApi || !Same(x86.BuildLockSha256, x64.BuildLockSha256) || !Same(x86.NoticeLockSha256, x64.NoticeLockSha256) ||
                RuleName(x86.BridgeHdr) != RuleName(x64.BridgeHdr) || equivalent != File.ReadAllText(files["Bridge/ReShade32.json"].FullPath))
                throw new InvalidDataException("Different ReShade x86/x64 builds.");
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new InvalidDataException("Invalid ReShade host metadata.", ex);
        }
    }
}

// Share the native installer's downloader, per-object hash cache, extractor and
// receipt writer. The offline path deliberately never calls Obtain or Stage.
internal sealed partial class NrNexusPackage
{
    internal Task DownloadBridgeAsync(GitHubAsset asset, string path, IProgress<(string message, double percent)>? progress)
        => Download(asset.Url, path, asset.Size, asset.Sha256, asset.Name, progress);

    internal void ImportBridgeBase(Index index, string archive, string output, bool reuse)
    {
        if (index.Full == null || index.Core == null || string.IsNullOrEmpty(index.Version))
            throw new InvalidDataException("Missing Full/Core archive identities.");
        CheckIndex(index, new(index.Version, null, new(index.Full.Name, ""), new(index.Core.Name, "")));
        bool core = Path.GetFileName(archive) == index.Core.Name;
        var asset = core ? index.Core : index.Full;
        using var input = File.OpenRead(archive);
        if (Path.GetFileName(archive) != asset.Name || input.Length != asset.Bytes ||
            !Same(Convert.ToHexString(SHA256.HashData(input)), asset.Sha256))
            throw new InvalidDataException("Wrong Nexus Full/Core archive.");
        input.Position = 0;
        using (var zip = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true))
        {
            NrNexusBridgePackage.CheckZip(zip, false);
            var entries = zip.Entries.Where(e => core || IsPayload(e.FullName) || IsNotice(e.FullName))
                .ToDictionary(e => e.FullName, StringComparer.Ordinal);
            foreach (var file in index.Files)
            {
                NrNexusBridgePackage.CheckRelative(file.Path);
                NrNexusBridgePackage.CheckRelative(file.Destination);
                if (core && file.Source != null)
                {
                    if (!reuse && !FindLocal(file, output))
                        throw new InvalidDataException($"Missing cached Core dependency: {file.Path}.");
                    continue;
                }
                if (!entries.Remove(file.Path, out var item) || item.Length != file.Bytes)
                    throw new InvalidDataException($"Invalid Nexus package member: {file.Path}.");
            }
            if (entries.Count != 0) throw new InvalidDataException("Unexpected Nexus package files.");
        }
        if (reuse)
        {
            var receipt = ReadVerifiedReceipt(output, index.Version);
            if (!Same(receipt.Full?.Sha256, index.Full.Sha256) || !Same(receipt.Core?.Sha256, index.Core.Sha256))
                throw new InvalidDataException("The existing Nexus stage belongs to a different build.");
            return;
        }

        // Keep the verified archive open without write or delete sharing until
        // the extractor has verified each staged member against the same index.
        Extract(archive, output, index, core);
        SaveReceipt(output, index.Version, index);
        File.WriteAllText(Path.Combine(output, "version.txt"), index.Version);
    }
}
