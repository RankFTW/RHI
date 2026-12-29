using Microsoft.Win32;
using System.ComponentModel;
using System.Diagnostics;
using System.IO.Enumeration;
using System.Runtime.InteropServices;
using Api = RenoDXCommander.Models.GraphicsApiType;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

/// <summary>Only a direct launch of the installed game can inherit the local layer and DPI option.
/// Never change the environment of RHI, the store client or the machine.</summary>
internal static class NrNexusBridgeLaunch
{
    private const string ExtraLayers = "VK_ADD_IMPLICIT_LAYER_PATH";
    internal const string WsiName = "VK_LAYER_NR_Nexus_WSI";
    private const string ExtraExplicit = "VK_ADD_LAYER_PATH";
    private const string EnableLayers = "VK_LOADER_LAYERS_ENABLE";
    private const string Compatibility = "__COMPAT_LAYER";
    private const string DpiFlag = "HIGHDPIAWARE";

    internal static bool NeedsEnvironment(NrNexusLaunchProfile? profile) =>
        profile is { LayerDirectory: not null } or { DpiAware: true };

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern IntPtr CommandLineToArgvW(string commandLine, out int count);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);

    private static string[] ArgumentTokens(string? args)
    {
        if (string.IsNullOrWhiteSpace(args)) return [];
        // Windows parses argv[0] differently. Supply the missing executable so even
        // the first user argument follows the normal backslash and quote rules.
        var argv = CommandLineToArgvW("game.exe " + args, out int count);
        if (argv == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            var tokens = new string[count - 1];
            for (int i = 1; i < count; i++)
                tokens[i - 1] = Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, i * IntPtr.Size))!.ToLowerInvariant();
            return tokens;
        }
        finally { LocalFree(argv); }
    }

    private static IEnumerable<(string Flag, string? Module)> RendererSwitches(string? args)
    {
        var tokens = ArgumentTokens(args);
        for (int i = 0; i < tokens.Length; i++)
        {
            var token = tokens[i];
            if (token is "-vulkan" or "-novulkan" or "-dx9" or "-d3d9" or "-dx11" or "-d3d11" or "-gl" or "-opengl")
                yield return (token, null);
            else if (token == "-shaderapi" || token.StartsWith("-shaderapi=", StringComparison.Ordinal))
            {
                var value = token == "-shaderapi" ? tokens.ElementAtOrDefault(i + 1) : token["-shaderapi=".Length..];
                var flag = Path.GetFileName(value) switch
                {
                    "shaderapivk" or "shaderapivk.dll" => "-vulkan",
                    "shaderapidx9" or "shaderapidx9.dll" => "-dx9",
                    "shaderapidx11" or "shaderapidx11.dll" or "rendersystemdx11" or "rendersystemdx11.dll" => "-dx11",
                    _ => "-shaderapi",
                };
                yield return (flag, value);
            }
        }
    }

    internal static bool RequestsVulkan(string? args) =>
        RendererSwitches(args).Any(arg => arg.Flag == "-vulkan");

    // A bare renderer name uses the engine's search path. An explicit path must
    // resolve to the verified module, including the precise bin directory.
    private static bool SameRenderer(string value, string? module, string? workingDirectory)
    {
        if (!value.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) value += ".dll";
        if (Path.GetFileName(value) == value)
            return module == null || value.Equals(Path.GetFileName(module), StringComparison.OrdinalIgnoreCase);
        if (module == null) return false;
        try
        {
            if (!Path.IsPathFullyQualified(value))
            {
                if (string.IsNullOrEmpty(workingDirectory) || !Path.IsPathFullyQualified(workingDirectory)) return false;
                value = Path.GetFullPath(value, workingDirectory);
            }
            return Path.GetFullPath(value).Equals(Path.GetFullPath(module), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    // Validate only Source renderers identified by their module chain. Never append switches.
    internal static void CheckSourceArguments(Api installed, string? args, string? module, string? workingDirectory)
    {
        foreach (var (flag, requested) in RendererSwitches(args))
        {
            bool matches = flag switch
            {
                "-vulkan" => installed == Api.Vulkan,
                "-novulkan" => installed != Api.Vulkan,
                "-dx9" or "-d3d9" => installed == Api.DirectX9,
                "-dx11" or "-d3d11" => installed == Api.DirectX11,
                _ => false,
            };
            if (!matches || (requested != null && !SameRenderer(requested, module, workingDirectory)))
                throw new InvalidOperationException($"{L("Launch arguments")} ({flag}) ≠ NR Nexus Bridge ({GraphicsApiDetector.GetLabel(installed)})");
        }
    }

    internal static void CheckLayerDirectory(string directory, int bits, bool installing = false, bool wsi = false)
    {
        if (installing && !Path.Exists(directory)) return;
        var stem = wsi ? $"nexus-vulkan-wsi{bits}" : $"ReShade{bits}";
        var remaining = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { stem + ".dll", stem + ".json" };
        bool valid = Directory.Exists(directory) && !File.GetAttributes(directory).HasFlag(FileAttributes.ReparsePoint)
            && Directory.EnumerateFileSystemEntries(directory).All(p =>
                (File.GetAttributes(p) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == 0
                && remaining.Remove(Path.GetFileName(p)));
        if (!valid || (!installing && remaining.Count != 0))
            throw new InvalidDataException(wsi
                ? L("The NR Nexus Vulkan WSI folder must contain only the matching DLL and JSON file. Repair the installation before launching.")
                : L("The local NR Nexus Vulkan folder must contain only the matching ReShade DLL and JSON file. Repair the installation before launching."));
    }

    // Keep RHI's normal priority. A store launch must not silently become a direct EXE launch.
    internal static ProcessStartInfo? DirectTarget(string? installPath, string? userExe, string? manifestExe,
        bool viaStore, string? arguments, string? sourceExe = null)
    {
        ProcessStartInfo Start(string file, string? folder)
        {
            if (sourceExe != null && !GraphicsApiDetector.IsSourceGameExe(file))
                throw new InvalidOperationException(L("Choose the game executable in the installation folder."));
            return new(file) { WorkingDirectory = folder ?? "", Arguments = arguments ?? "", UseShellExecute = true };
        }

        if (File.Exists(userExe)) return Start(userExe, Path.GetDirectoryName(userExe));
        if (string.IsNullOrEmpty(installPath)) return null;
        var configured = FileHelper.SafeCombine(installPath, manifestExe);
        if (File.Exists(configured)) return Start(configured, installPath);
        if (viaStore || !Directory.Exists(installPath)) return null;
        var game = sourceExe ?? CustomGameExeScorer.FindLargestGameExe(installPath);
        return game == null ? null : Start(game, installPath);
    }

    private static bool InstalledExe(ProcessStartInfo start, NrNexusLaunchProfile profile) =>
        Path.IsPathFullyQualified(start.FileName)
        && Path.GetFullPath(start.FileName).Equals(Path.GetFullPath(profile.ExePath), StringComparison.OrdinalIgnoreCase);

    internal static (ProcessStartInfo? Start, NrNexusLaunchProfile? Profile) TargetForCard(
        string? installPath, string? userExe, string? manifestExe, bool viaStore, string? arguments,
        NrNexusLaunchProfile? profile, string? bindingError, string? detectedRoot = null)
    {
        var source = profile is { SourceRenderer: true } ? profile.ExePath : null;
        if (profile != null && bindingError != null)
        {
            // A sibling card can use its own explicit target or store. Do not guess a shared
            // folder's EXE or carry another game's renderer checks, layer paths and DPI policy.
            var other = DirectTarget(installPath, userExe, manifestExe, true, arguments, source);
            if (other == null ? viaStore : !InstalledExe(other, profile)) return (other, null);
            throw new InvalidOperationException(bindingError);
        }
        // Without a Bridge receipt (also in safe mode), a renderer folder is
        // not necessarily the EXE folder. Keep explicit local targets first.
        if (profile == null && !File.Exists(userExe) && !string.IsNullOrEmpty(installPath)
            && !string.IsNullOrEmpty(detectedRoot) && GraphicsApiDetector.SourceParent(installPath) is { } root
            && RecordRename.SamePath(root, detectedRoot) && GraphicsApiDetector.HasSourceModule(installPath))
        {
            var local = FileHelper.SafeCombine(installPath, manifestExe);
            if (File.Exists(local)) return (DirectTarget(installPath, null, manifestExe, viaStore, arguments, local), null);
            var configured = FileHelper.SafeCombine(root, manifestExe);
            var exe = File.Exists(configured) ? configured : viaStore ? null
                : GraphicsApiDetector.UniqueSourceExecutable(root, installPath);
            if (exe == null) return (null, null);
            if (RecordRename.SamePath(installPath, Path.GetDirectoryName(exe)))
                return (DirectTarget(installPath, null, Path.GetFileName(exe), viaStore, arguments, exe), null);
            if (RecordRename.SamePath(root, Path.GetDirectoryName(exe)) && GraphicsApiDetector.LoadsSourceRenderer(exe, installPath))
                return (DirectTarget(root, null, manifestExe, viaStore, arguments, exe), null);
            return (null, null);
        }
        var folder = profile == null ? installPath : Path.GetDirectoryName(profile.ExePath);
        return (DirectTarget(folder, userExe, manifestExe, viaStore, arguments, source), profile);
    }

    internal static IEnumerable<string> CompatibilityFlags(string exe)
    {
        const string layers = @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers";
        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        foreach (var view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
        {
            using var root = RegistryKey.OpenBaseKey(hive, view);
            using var key = root.OpenSubKey(layers, writable: false);
            if (key?.GetValue(exe, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is string flags)
                yield return flags;
        }
    }

    private static bool Disabled(string? filters, bool wsi) =>
        filters?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Any(f => f.Equals("~all~", StringComparison.OrdinalIgnoreCase)
                   || f.Equals("~implicit~", StringComparison.OrdinalIgnoreCase)
                   || (wsi && (f.Equals("~explicit~", StringComparison.OrdinalIgnoreCase)
                       || FileSystemName.MatchesSimpleExpression(f, WsiName, ignoreCase: true)))
                   || FileSystemName.MatchesSimpleExpression(f, VulkanLayerService.LayerName, ignoreCase: true)) == true;

    // LaunchProfile already verifies the game image and installed hashes. This final check covers
    // the actual launch target, extra manifests and inherited environment, all private to this child.
    internal static string? Apply(ProcessStartInfo? start, NrNexusLaunchProfile profile, bool elevated,
        IEnumerable<string> compatibility, string? storeArguments = null)
    {
        if (profile.SourceRenderer)
            CheckSourceArguments(profile.BuiltInDxvk ? Api.Vulkan : profile.SourceApi, start?.Arguments ?? storeArguments,
                profile.SourceModule, start?.WorkingDirectory is { Length: > 0 } dir ? dir : Path.GetDirectoryName(profile.ExePath));
        if (!NeedsEnvironment(profile))
        {
            // An external store launcher can still start the game. A different game in
            // the same folder, however, cannot be treated as this Source installation.
            if (profile.SourceRenderer && start != null
                && !string.Equals(Path.GetFileName(start.FileName), Path.GetFileName(profile.ExePath), StringComparison.OrdinalIgnoreCase)
                && string.Equals(Path.GetDirectoryName(start.FileName), Path.GetDirectoryName(profile.ExePath), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(L("The selected executable differs from the installed NR Nexus Bridge target."));
            return null;
        }
        if (start == null || !InstalledExe(start, profile))
            throw new InvalidOperationException(L("The local NR Nexus launch options require the installed game EXE. If the game supports direct launch, select {0} as its Launch executable. Store links and other launchers cannot pass these options reliably.", profile.ExePath));

        var env = start.Environment;
        string? Read(string name) => env.TryGetValue(name, out var value) ? value : null;
        var inherited = Read(Compatibility);
        static IEnumerable<string> Flags(string? text) =>
            text?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) ?? [];
        var flags = compatibility.Append(inherited).SelectMany(Flags).ToArray();
        if (profile.DpiAware && flags.Any(f => f.Contains("DPI", StringComparison.OrdinalIgnoreCase)
                && !f.Equals(DpiFlag, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException(L("The NR Nexus high DPI option conflicts with existing Windows DPI compatibility settings. Disable the option or review the game's compatibility settings."));

        string? expected = null;
        string? paths = null;
        if (profile.LayerDirectory is { } directory)
        {
            if (elevated || flags.Contains("RUNASADMIN", StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException(L("The Vulkan loader ignores local layer paths when elevated. Start RHI and the game without administrator privileges."));
            if (profile.Bits is not (32 or 64) || !Path.IsPathFullyQualified(directory) || directory.Contains(';'))
                throw new InvalidDataException(L("The local NR Nexus Vulkan layer path or architecture is invalid."));
            var dll = $"ReShade{profile.Bits}.dll";
            CheckLayerDirectory(directory, profile.Bits);

            foreach (string name in new[] { "VK_IMPLICIT_LAYER_PATH", VulkanLayerService.StockOffSwitch,
                         "RESHADE_BASE_PATH_OVERRIDE", "RESHADE_DISABLE_GRAPHICS_HOOK" })
                if (!string.IsNullOrEmpty(Read(name)))
                    throw new InvalidOperationException(L("The existing {0} setting conflicts with the local NR Nexus Vulkan layer. Review it before launching.", name));
            if (Disabled(Read("VK_LOADER_LAYERS_DISABLE"), profile.WsiDirectory != null))
                throw new InvalidOperationException(L("The existing {0} setting conflicts with the local NR Nexus Vulkan layer. Review it before launching.", "VK_LOADER_LAYERS_DISABLE"));
            if (profile.WsiDirectory is { } wsi)
            {
                if (!string.IsNullOrEmpty(Read("VK_LAYER_PATH")))
                    throw new InvalidOperationException(L("The existing {0} setting conflicts with the local NR Nexus Vulkan layer. Review it before launching.", "VK_LAYER_PATH"));
                if (!Path.IsPathFullyQualified(wsi) || wsi.Contains(';'))
                    throw new InvalidDataException(L("The local NR Nexus Vulkan layer path or architecture is invalid."));
                CheckLayerDirectory(wsi, profile.Bits, wsi: true);
            }

            expected = Path.Combine(directory, dll);
            var extra = Read(ExtraLayers);
            paths = string.IsNullOrEmpty(extra) ? directory : directory + ";" + extra;
        }

        start.UseShellExecute = false;
        if (paths != null) env[ExtraLayers] = paths;
        if (paths != null && profile.WsiDirectory is { } explicitPath)
        {
            var existing = Read(ExtraExplicit);
            env[ExtraExplicit] = string.IsNullOrEmpty(existing) ? explicitPath : explicitPath + ";" + existing;
            var enabled = Read(EnableLayers);
            if (enabled?.Split(',').Contains(WsiName, StringComparer.Ordinal) != true)
                env[EnableLayers] = string.IsNullOrEmpty(enabled) ? WsiName : enabled + "," + WsiName;
        }
        if (profile.DpiAware && !Flags(inherited).Contains(DpiFlag, StringComparer.OrdinalIgnoreCase))
            env[Compatibility] = string.IsNullOrWhiteSpace(inherited) ? DpiFlag : inherited.TrimEnd() + " " + DpiFlag;
        return expected;
    }

    internal enum LayerStatus { Unconfirmed, Local, Other }

    internal static LayerStatus Identify(string expected, IEnumerable<string> modules, string? wsi = null)
    {
        bool found = false, foundWsi = wsi == null;
        foreach (var path in modules)
        {
            string name = Path.GetFileName(path);
            bool source = name.Equals(Path.GetFileName(expected), StringComparison.OrdinalIgnoreCase);
            if (!source && !name.Equals(Path.GetFileName(wsi), StringComparison.OrdinalIgnoreCase)) continue;
            if (!Path.GetFullPath(path).Equals(Path.GetFullPath(source ? expected : wsi!), StringComparison.OrdinalIgnoreCase))
                return LayerStatus.Other;
            if (source) found = true;
            else foundWsi = true;
        }
        return found && foundWsi ? LayerStatus.Local : LayerStatus.Unconfirmed;
    }

    // Do not borrow the launch monitor's Process object for polling. The launcher may exit or
    // hand off to another process; never count a different process as a successful local load.
    internal static async Task<LayerStatus> ObserveAsync(Process started, string expected, CancellationToken token, string? wsi = null)
    {
        var id = started.Id;
        var time = started.StartTime;
        using var child = Process.GetProcessById(id);
        if (child.StartTime != time) return LayerStatus.Unconfirmed;
        for (int attempt = 0; attempt < 30; attempt++)
        {
            await Task.Delay(1000, token).ConfigureAwait(false);
            child.Refresh();
            if (child.HasExited) break;
            var status = Identify(expected, child.Modules.Cast<ProcessModule>().Select(m => m.FileName), wsi);
            if (status != LayerStatus.Unconfirmed) return status;
        }
        return LayerStatus.Unconfirmed;
    }
}
