using System.Collections.Concurrent;
using System.Text.Json;
using RenoDXCommander.Models;

namespace RenoDXCommander.Services;

public partial class DgVoodooService
{
    private const string ReceiptFile = ".rhi-legacy-graphics.json";
    private const string PendingFolder = ".rhi-legacy-graphics.pending";
    private static readonly string[] GlideNames = ["Glide.dll", "Glide2x.dll", "Glide3x.dll"];
    private static readonly string[] Proxies =
        ["D3D8.dll", "D3D9.dll", "DDraw.dll", "D3DImm.dll", .. GlideNames, ConfFile, "dxvk.conf", "dxgi.dll", "d3d11.dll"];
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> FolderLocks = new(StringComparer.OrdinalIgnoreCase);

    // Shared with DXVK. An install cannot check the folder while another route is publishing files.
    internal static SemaphoreSlim LegacyFolderLock(string installPath) =>
        FolderLocks.GetOrAdd(Path.TrimEndingDirectorySeparator(Path.GetFullPath(installPath)), _ => new SemaphoreSlim(1, 1));

    private sealed record Receipt(int Schema, string Executable, LegacyGraphicsInstall Install,
        Dictionary<string, string> Hashes);

    public static bool HasPendingLegacy(string installPath) =>
        !string.IsNullOrWhiteSpace(installPath) && Path.Exists(Path.Combine(installPath, PendingFolder));

    public static bool HasLegacyInstall(string installPath) =>
        !string.IsNullOrWhiteSpace(installPath)
        && (Path.Exists(Path.Combine(installPath, ReceiptFile)) || Path.Exists(Path.Combine(installPath, PendingFolder)));

    public static LegacyGraphicsInstall? GetLegacyInstall(string installPath)
    {
        if (!HasLegacyInstall(installPath)) return null;
        if (Path.Exists(Path.Combine(installPath, PendingFolder)))
            throw new InvalidOperationException("An interrupted graphics wrapper transaction requires recovery.");
        return ReadReceipt(installPath)?.Install;
    }

    // File deployment must revalidate the actual game and installed bytes.
    // GetLegacyInstall is intentionally metadata-only for the library UI.
    internal static (string ExePath, LegacyGraphicsInstall Install)? VerifiedLegacy(string installPath)
    {
        if (!HasLegacyInstall(installPath)) return null;
        string directory = GameFolder(installPath);
        if (HasPendingLegacy(directory))
            throw new InvalidOperationException("An interrupted graphics wrapper transaction requires recovery.");
        var record = ReadReceipt(directory);
        if (record == null) return null;
        var install = record.Install;
        string exe = GameFile(directory, record.Executable);
        using var game = File.OpenRead(exe);
        var observed = Identify(exe, install.OriginalApi, install.Route, install.ForceBorderless);
        if (observed.Is64Bit != install.Is64Bit || !observed.Files.SequenceEqual(install.Files))
            throw new InvalidOperationException("The current executable no longer matches the graphics wrapper.");
        CheckFiles(directory, record);
        RequireBytes(GameFile(directory, ReceiptFile), Digest(JsonSerializer.SerializeToUtf8Bytes(record)));
        if (HasPendingLegacy(directory))
            throw new InvalidOperationException("The graphics wrapper is being changed.");
        return (exe, install);
    }

    private static string GameFolder(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string dir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (!Directory.Exists(dir) || XboxPaths.IsWindowsApps(dir)
            || (File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidOperationException("Expected a local game directory outside WindowsApps.");
        return dir;
    }

    private static string GameFile(string directory, string name)
    {
        string path = FileHelper.SafeCombine(directory, name) ?? throw new InvalidOperationException("Invalid graphics wrapper path.");
        if (Path.Exists(path) && (File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            throw new InvalidOperationException($"Refusing to modify a folder or redirected file: {name}.");
        return path;
    }

    private static LegacyGraphicsInstall Plan(GraphicsApiType api, LegacyGraphicsRoute route, bool x64,
        bool forceBorderless, IReadOnlySet<string> imports)
    {
        if (route == LegacyGraphicsRoute.D3D8To9)
        {
            if (api != GraphicsApiType.DirectX8 || x64 || forceBorderless)
                throw new InvalidOperationException("d3d8to9 requires an x86 Direct3D 8 game and does not configure fullscreen.");
            return new(api, route, D3D8To9Version, false, false, ["D3D8.dll"]);
        }
        if (route is not (LegacyGraphicsRoute.DgVoodoo11 or LegacyGraphicsRoute.DgVoodoo12))
            throw new InvalidOperationException("Unknown graphics wrapper.");
        string[] files = api switch
        {
            GraphicsApiType.DirectX8 when !x64 => ["D3D8.dll"],
            GraphicsApiType.DirectX9 => ["D3D9.dll"],
            GraphicsApiType.DirectDraw when !x64 => ["DDraw.dll", "D3DImm.dll"],
            GraphicsApiType.Glide => GlideNames.Where(imports.Contains).ToArray(),
            _ => throw new InvalidOperationException("This API and architecture are not present in the official dgVoodoo2 package."),
        };
        if (files.Length == 0) throw new InvalidOperationException("No supported Glide DLL import was found.");
        return new(api, route, CurrentDg, x64, forceBorderless, [.. files, ConfFile]);
    }

    private static LegacyGraphicsInstall Identify(string exePath, GraphicsApiType api, LegacyGraphicsRoute route, bool borderless)
    {
        if (!Path.IsPathFullyQualified(exePath) || !Path.GetExtension(exePath).Equals(".exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Select the game's executable.");
        string directory = GameFolder(Path.GetDirectoryName(exePath)!);
        string name = Path.GetFileName(exePath);
        if (PeHeaderService.IsRhiToolExe(name)) throw new InvalidOperationException("Select the game, not a helper.");
        using var stream = File.OpenRead(GameFile(directory, name));
        bool x64 = Is64BitImage(stream, dll: false);
        var imports = GraphicsApiDetector.DetectLegacyDlls(exePath);
        bool matches = api switch
        {
            GraphicsApiType.DirectX8 => imports.Contains("d3d8.dll"),
            GraphicsApiType.DirectX9 => GraphicsApiDetector.DetectAllApis(exePath).Contains(api),
            GraphicsApiType.DirectDraw => imports.Overlaps(["ddraw.dll", "d3dim.dll", "d3dim700.dll", "d3dimm.dll"]),
            GraphicsApiType.Glide => imports.Overlaps(GlideNames),
            _ => false,
        };
        if (!matches) throw new InvalidOperationException("The selected executable does not import the requested graphics API.");
        return Plan(api, route, x64, borderless, imports);
    }

    private static Receipt MakeReceipt(string exePath, LegacyGraphicsInstall install) =>
        new(1, Path.GetFileName(exePath), install, install.Files.ToDictionary(name => name, name => ExpectedHash(install, name)));

    private static void Validate(Receipt record)
    {
        if (record.Schema != 1 || string.IsNullOrWhiteSpace(record.Executable)
            || Path.GetFileName(record.Executable) != record.Executable
            || !record.Executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            || record.Install?.Files == null || record.Hashes == null)
            throw new InvalidOperationException("Invalid graphics wrapper installation record.");
        var install = record.Install;
        var plan = Plan(install.OriginalApi, install.Route, install.Is64Bit, install.ForceBorderless,
            new HashSet<string>(install.Files, StringComparer.OrdinalIgnoreCase));
        if (plan.Version != install.Version || !plan.Files.SequenceEqual(install.Files)
            || record.Hashes.Count != plan.Files.Length
            || plan.Files.Any(name => !record.Hashes.TryGetValue(name, out string? digest) || !KnownHash(plan, name, digest)))
            throw new InvalidOperationException("Unknown or modified graphics wrapper installation record.");
    }

    private static T ReadMetadata<T>(string directory, string name) where T : class
    {
        string path = GameFile(directory, name);
        if (new FileInfo(path).Length > 32768) throw new InvalidOperationException("Invalid graphics wrapper record size.");
        byte[] bytes = File.ReadAllBytes(path);
        try
        {
            var value = JsonSerializer.Deserialize<T>(bytes);
            if (value == null || !bytes.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(value)))
                throw new InvalidOperationException("Modified graphics wrapper record.");
            return value;
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException("Invalid graphics wrapper record.", ex);
        }
    }

    private static Receipt? ReadReceipt(string directory)
    {
        if (!File.Exists(GameFile(directory, ReceiptFile))) return null;
        var receipt = ReadMetadata<Receipt>(directory, ReceiptFile);
        Validate(receipt);
        return receipt;
    }

    private static void CheckFiles(string directory, Receipt record)
    {
        foreach (var (name, hash) in record.Hashes)
        {
            string file = GameFile(directory, name);
            if (CustomDllService.IsCustomDllFile(directory, name) || !Matches(file, hash))
                throw new InvalidOperationException($"The installed file {name} is missing, modified or owned by another component.");
        }
    }

    // A Bridge receipt binds the converter hashes. Even a partial installation
    // can still contain its front end, so do not rely on IsInstalled alone.
    private static void RequireNoBridge(string directory)
    {
        if (NrNexusBridgeInstall.HasLayout(directory))
            throw new InvalidOperationException("Remove NR Nexus Bridge before changing the graphics converter.");
    }

    private static void CheckInstall(string directory, Receipt next, Receipt? old)
    {
        RequireNoBridge(directory);
        if (HasPendingLegacy(directory))
            throw new InvalidOperationException("An interrupted graphics wrapper transaction requires recovery.");
        if (old != null)
        {
            CheckFiles(directory, old);
            if (!old.Executable.Equals(next.Executable, StringComparison.OrdinalIgnoreCase)
                || old.Install.Is64Bit != next.Install.Is64Bit || !old.Install.Files.SequenceEqual(next.Install.Files))
                throw new InvalidOperationException("Remove the existing wrapper before switching games or graphics routes.");
        }
        if (DxvkService.HasInstallInFolder(directory))
            throw new InvalidOperationException("Remove DXVK before installing another graphics wrapper.");
        foreach (string name in Proxies)
        {
            if (old?.Hashes.ContainsKey(name) == true) continue;
            var file = GameFile(directory, name);
            bool target = next.Hashes.ContainsKey(name);
            if (target && (Path.Exists(file + ".original") || CustomDllService.IsCustomDllFile(directory, name)))
                throw new InvalidOperationException($"{name} is already reserved or has a backup.");
            if (!File.Exists(file)) continue;
            bool output = next.Install.Route == LegacyGraphicsRoute.D3D8To9 ? name == "D3D9.dll"
                : name == "dxgi.dll" || (next.Install.Route == LegacyGraphicsRoute.DgVoodoo11 && name == "d3d11.dll");
            if (output && AuxInstallService.IsReShadeFileStrict(file))
            {
                using var dll = File.OpenRead(file);
                if (Is64BitImage(dll, dll: true) == next.Install.Is64Bit) continue;
            }
            throw new InvalidOperationException($"An existing {name} conflicts with the selected graphics wrapper.");
        }
    }

    public static LegacyGraphicsInstall PreviewLegacy(string exePath, GraphicsApiType originalApi, LegacyGraphicsRoute route,
        bool forceBorderless = false)
    {
        var install = Identify(exePath, originalApi, route, forceBorderless);
        string directory = Path.GetDirectoryName(exePath)!;
        CheckInstall(directory, MakeReceipt(exePath, install), ReadReceipt(directory));
        return install;
    }

    public async Task<LegacyGraphicsInstall> InstallLegacyAsync(string exePath, GraphicsApiType originalApi,
        LegacyGraphicsRoute route, bool forceBorderless = false, string? archivePath = null, CancellationToken cancellationToken = default, bool dependencyInstall = false)
    {
        var install = await Task.Run(() => PreviewLegacy(exePath, originalApi, route, forceBorderless), cancellationToken)
            .ConfigureAwait(false);
        string directory = Path.GetDirectoryName(exePath)!;
        var next = MakeReceipt(exePath, install);
        var package = route == LegacyGraphicsRoute.D3D8To9 ? D3D8To9 : DgPackages[0];
        if (archivePath == null && package != D3D8To9 && File.Exists(GetCachedZipPath(package.Version)))
            archivePath = GetCachedZipPath(package.Version);
        var bytes = await PackageBytesAsync(package, archivePath, cancellationToken).ConfigureAwait(false);
        var gate = LegacyFolderLock(directory);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await Task.Run(() =>
            {
                using var game = File.OpenRead(exePath);
                var observed = Identify(exePath, originalApi, route, forceBorderless);
                if (observed.Is64Bit != install.Is64Bit || !observed.Files.SequenceEqual(install.Files))
                    throw new InvalidOperationException("The selected game changed before deployment.");
                if (!dependencyInstall && GraphicsDependencyLinks.HasPending(directory))
                    throw new InvalidOperationException("Finish the pending graphics dependency installation first.");
                var prior = ReadReceipt(directory);
                CheckInstall(directory, next, prior);
                var payload = Payload(install, bytes);
                Transact(directory, prior, next, payload, cancellationToken);
                CrashReporter.Log($"[DgVoodooService.InstallLegacyAsync] {originalApi} -> {route} {install.Version} in '{directory}'");
            }, cancellationToken).ConfigureAwait(false);
            return install;
        }
        finally { gate.Release(); }
    }

    public Task RemoveLegacyAsync(string installPath, CancellationToken cancellationToken = default)
        => RemoveLegacyAsync(installPath, cancellationToken, expectedRoute: null, requireRecovery: false);

    // A control request names a specific route or an interrupted transaction. Recheck
    // that choice after waiting for a concurrent UI operation on the same folder.
    internal async Task RemoveLegacyAsync(string installPath, CancellationToken cancellationToken,
        LegacyGraphicsRoute? expectedRoute, bool requireRecovery, bool dependencyInstall = false)
    {
        var gate = LegacyFolderLock(installPath);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await Task.Run(() =>
            {
                string directory = GameFolder(installPath);
                bool pending = HasPendingLegacy(directory);
                if (requireRecovery && !pending || expectedRoute != null && pending)
                    throw new InvalidOperationException("The graphics transaction changed. Check its status before retrying.");
                if (!HasLegacyInstall(directory) && expectedRoute == null) return;
                RequireNoBridge(directory);
                if (!dependencyInstall && GraphicsDependencyLinks.HasPending(directory))
                    throw new InvalidOperationException("Finish the pending graphics dependency installation first.");
                if (pending) Recover(directory);
                var installed = ReadReceipt(directory);
                if (expectedRoute != null && installed?.Install.Route != expectedRoute)
                    throw new InvalidOperationException("The installed graphics route changed. Check its status before retrying.");
                if (installed == null) return;
                CheckFiles(directory, installed);
                Transact(directory, installed, null, [], cancellationToken);
                CrashReporter.Log($"[DgVoodooService.RemoveLegacyAsync] Removed {installed.Install.Route} from '{directory}'");
            }, cancellationToken).ConfigureAwait(false);
        }
        finally { gate.Release(); }
    }
}
