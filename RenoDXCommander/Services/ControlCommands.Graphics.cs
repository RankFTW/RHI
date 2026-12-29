using System.Text.Json;
using System.Text.Json.Nodes;
using RenoDXCommander.Models;

namespace RenoDXCommander.Services;

public static partial class ControlCommands
{
    internal static string? GraphicsFolderBlock(string folder, IEnumerable<string> otherFolders)
    {
        if (!Path.IsPathFullyQualified(folder) || Path.GetPathRoot(folder)?.StartsWith(@"\\", StringComparison.Ordinal) == true
            || !DxvkService.IsValidDeploymentPath(folder)
            || XboxPaths.IsWindowsApps(folder) || !Directory.Exists(folder)
            || Path.GetPathRoot(folder) == Path.TrimEndingDirectorySeparator(folder)
            || File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint))
            return "Choose a local game folder outside protected directories.";
        return otherFolders.Any(p => !string.IsNullOrWhiteSpace(p) && InstallFolderMover.SamePath(p, folder))
            ? "This folder is shared with another game. Manage its converters in RHI." : null;
    }

    internal static string GraphicsExe(string folder, string name, GraphicsApiType api, bool x86)
    {
        string? path = FileHelper.SafeCombine(folder, name);
        if (path == null || !File.Exists(path) || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)
            || CustomGameExeScorer.IsNeverGameExe(name) || PeHeaderService.IsRhiToolExe(name))
            throw new InvalidOperationException("Choose a local game executable from the game's install folder.");
        var machine = new PeHeaderService().DetectArchitecture(path);
        if (machine != (x86 ? MachineType.I386 : MachineType.x64))
            throw new InvalidOperationException("Game bitness and executable do not match. Check the selected game and overrides.");
        if (api == GraphicsApiType.DirectX8 && !GraphicsApiDetector.DetectLegacyDlls(path).Contains("d3d8.dll"))
            throw new InvalidOperationException("The selected game does not import Direct3D 8.");
        return path;
    }

    internal static JsonObject LegacyGraphicsDetails(string exe, LegacyGraphicsInstall install) => new()
    {
        ["route"] = install.Route.ToString().ToLowerInvariant(),
        ["api"] = install.OriginalApi switch
        {
            GraphicsApiType.DirectDraw => "ddraw", GraphicsApiType.Glide => "glide",
            GraphicsApiType.DirectX8 => "dx8", GraphicsApiType.DirectX9 => "dx9",
            _ => throw new InvalidOperationException("Unexpected legacy graphics API."),
        },
        ["exe"] = Path.GetFileName(exe),
        ["bits"] = install.Is64Bit ? 64 : 32,
        ["version"] = install.Version,
        ["borderless"] = install.ForceBorderless,
        ["files"] = new JsonArray(install.Files.Select(name => (JsonNode)name).ToArray()),
    };

    // Check each receipt independently so a damaged installation doesn't mask a different owner.
    // Bridge verification also checks the selected executable, converter and launch configuration.
    internal static JsonObject GraphicsStatus(string folder, DxvkInstalledRecord? record, bool x86)
    {
        JsonObject Inspect(Func<JsonObject?> read)
        {
            try { return read() ?? new JsonObject { ["state"] = "absent" }; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException
                or JsonException or InvalidOperationException or ArgumentException or BadImageFormatException)
            {
                return new JsonObject { ["state"] = "invalid", ["error"] = e.Message };
            }
        }

        return new JsonObject
        {
            ["legacy"] = Inspect(() =>
            {
                if (DgVoodooService.HasPendingLegacy(folder)) return new JsonObject { ["state"] = "interrupted" };
                if (DgVoodooService.VerifiedLegacy(folder) is not { } entry)
                    return DgVoodooService.OwnsD3D9(folder) ? new JsonObject { ["state"] = "dgvoodoo-component" } : null;
                var result = LegacyGraphicsDetails(entry.ExePath, entry.Install);
                result["state"] = "verified";
                return result;
            }),
            ["dxvk"] = Inspect(() =>
            {
                if (record == null)
                {
                    if (DxvkService.HasInstallInFolder(folder)) return new JsonObject { ["state"] = "unresolved-owner" };
                    return DxvkService.DetectDx8Pair(folder, null) == null ? null : new JsonObject { ["state"] = "unmanaged-pair" };
                }
                var dx8 = DxvkService.RecordOwnsD3d8(record);
                var verified = dx8 && VerifiedDx8Pair(folder, record, x86);
                var pipeline = verified ? DxvkService.ReadDx8Pipeline(folder, record, x86) : null;
                return new JsonObject
                {
                    ["state"] = !dx8 ? "component-record" : verified ? "verified" : "invalid",
                    ["recordedVersion"] = record.DxvkVersion,
                    ["files"] = new JsonArray(record.InstalledDlls.Concat(record.PluginFolderDlls).Select(name => (JsonNode)name).ToArray()),
                    ["pairVerified"] = verified,
                    ["pipeline"] = pipeline?.ReduceStutter switch { true => "reduce-stutter", false => "auto", _ => null },
                    ["pipelineError"] = pipeline?.Error,
                };
            }),
            ["bridge"] = Inspect(() =>
            {
                if (!NrNexusBridgeInstall.HasLayout(folder)) return null;
                if (NrNexusBridgeInstall.LaunchProfile(folder) is not { } profile)
                    return new JsonObject { ["state"] = "incomplete" };
                var target = NrNexusBridgeInstall.InstalledTarget(folder);
                // LaunchProfile already verified both DLLs and the customer's borrowed proxy.
                var hosts = NrNexusBridgeInstall.HostStatus(folder, verify: false);
                return new JsonObject
                {
                    ["state"] = "verified", ["exe"] = Path.GetFileName(profile.ExePath),
                    ["bits"] = profile.Bits, ["renderer"] = target.Renderer.ToString(),
                    ["rendererModule"] = target.SourceModule, ["proxy"] = target.Proxy,
                    ["gameHost"] = hosts.Game, ["carrierHost"] = hosts.Carrier,
                    ["frontend"] = target.Front, ["proxyLibrary"] = target.ProxyLibrary,
                    ["earlyLoad"] = target.Early, ["vulkanWsi"] = target.Wsi,
                };
            }),
        };
    }

    internal static bool VerifiedDx8Pair(string folder, DxvkInstalledRecord? record, bool x86)
        => DxvkService.VerifiedDx8Pair(folder, record, x86);
}
