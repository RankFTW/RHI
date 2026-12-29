using RenoDXCommander.Models;
using API = RenoDXCommander.Models.GraphicsApiType;

namespace RenoDXCommander.Services;

// Capability declarations are independent of the install UI and the plugin's package service.
// A converter ID selects a registered implementation, not an executable or URL from the manifest.
internal sealed record GraphicsConverterCapability(string Id, LegacyGraphicsRoute? LegacyRoute, API Output,
    IReadOnlySet<API> SourceApis, IReadOnlySet<int> Bits);
internal sealed record GraphicsPluginCapability(string Id, IReadOnlySet<API> DirectApis,
    IReadOnlySet<API> BridgeApis, IReadOnlySet<int> BridgeBits, IReadOnlyList<string> ConverterIds,
    IReadOnlySet<int> DirectBits, bool BridgeConvertedApis = false)
{
    internal bool Accepts(API api, int bits) =>
        (DirectBits.Contains(bits) && DirectApis.Contains(api)) || (BridgeBits.Contains(bits) && BridgeApis.Contains(api));
    internal bool RequiresBridge(API api, int bits, bool converted = false) =>
        (converted && BridgeConvertedApis) || !(DirectBits.Contains(bits) && DirectApis.Contains(api));
}
internal enum GraphicsDependencyAction { Direct, Reuse, Install }
internal sealed record GraphicsDependencyPlan(string Plugin, string Exe, API Original, API Effective, int Bits,
    GraphicsDependencyAction Action, GraphicsConverterCapability? Converter, bool Bridge,
    IReadOnlyList<GraphicsConverterCapability> Alternatives)
{
    internal string Route => Converter?.Id ?? "native";
}
internal static class GraphicsDependencyPlanner
{
    static HashSet<T> Set<T>(params T[] values) => values.ToHashSet();

    // DX8 defaults to dgVoodoo2/DX11: no extra per-launch Vulkan environment;
    // d3d8to9 and the matching DXVK pair remain alternatives.
    internal static readonly GraphicsConverterCapability[] Routes =
    [
        new("dgvoodoo-dx11", LegacyGraphicsRoute.DgVoodoo11, API.DirectX11, Set(API.DirectDraw, API.DirectX8), Set(32)),
        new("dgvoodoo-glide-dx11", LegacyGraphicsRoute.DgVoodoo11, API.DirectX11, Set(API.Glide), Set(32, 64)),
        new("d3d8to9", LegacyGraphicsRoute.D3D8To9, API.DirectX9, Set(API.DirectX8), Set(32)),
        new("dxvk-dx8", null, API.Vulkan, Set(API.DirectX8), Set(32, 64)),
        new("dgvoodoo-dx12", LegacyGraphicsRoute.DgVoodoo12, API.DirectX12, Set(API.DirectDraw, API.DirectX8), Set(32)),
        new("dgvoodoo-glide-dx12", LegacyGraphicsRoute.DgVoodoo12, API.DirectX12, Set(API.Glide), Set(32, 64)),
        new("dgvoodoo-dx9-dx11", LegacyGraphicsRoute.DgVoodoo11, API.DirectX11, Set(API.DirectX9), Set(32, 64)),
        new("dgvoodoo-dx9-dx12", LegacyGraphicsRoute.DgVoodoo12, API.DirectX12, Set(API.DirectX9), Set(32, 64)),
    ];
    internal static readonly GraphicsPluginCapability Nexus = new("NrNexus",
        Set(API.DirectX11, API.DirectX12, API.Vulkan),
        Set(API.DirectX9, API.DirectX10, API.DirectX11, API.DirectX12, API.Vulkan, API.OpenGL),
        Set(32, 64), Routes.Select(r => r.Id).ToArray(), Set(64), BridgeConvertedApis: true);

    internal static GraphicsConverterCapability? FindLegacy(API api, LegacyGraphicsRoute route, int bits) =>
        Routes.FirstOrDefault(r => r.LegacyRoute == route && r.SourceApis.Contains(api) && r.Bits.Contains(bits));

    internal static GraphicsDependencyPlan Plan(GraphicsPluginCapability plugin, string exe, API original,
        int bits, GraphicsConverterCapability? existing = null, string? choice = null, API? observedOutput = null)
    {
        if (original == API.Unknown || bits is not (32 or 64))
            throw new InvalidOperationException("Choose the game's original graphics API and a readable x86 or x64 executable.");
        var options = Routes.Where(r => plugin.ConverterIds.Contains(r.Id, StringComparer.OrdinalIgnoreCase)
            && r.SourceApis.Contains(original) && r.Bits.Contains(bits) && plugin.Accepts(r.Output, bits)).ToArray();
        if (existing != null || observedOutput != null)
        {
            API effective = observedOutput ?? existing!.Output;
            if (!plugin.Accepts(effective, bits) || (existing != null && !options.Contains(existing)))
                throw new InvalidOperationException("The existing graphics wrapper is not supported by this plugin.");
            if (choice != null && !string.Equals(choice, existing?.Id, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Remove the existing graphics wrapper before changing routes.");
            return new(plugin.Id, exe, original, effective, bits, GraphicsDependencyAction.Reuse, existing,
                plugin.RequiresBridge(effective, bits, converted: existing != null), options);
        }
        if (choice == null && plugin.Accepts(original, bits) || choice == "native" && plugin.Accepts(original, bits))
            return new(plugin.Id, exe, original, original, bits, GraphicsDependencyAction.Direct, null,
                plugin.RequiresBridge(original, bits), options);
        var route = choice == null ? options.FirstOrDefault() :
            options.FirstOrDefault(r => r.Id.Equals(choice, StringComparison.OrdinalIgnoreCase));
        if (route == null) throw new InvalidOperationException("No supported graphics conversion for the selected game and plugin.");
        return new(plugin.Id, exe, original, route.Output, bits, GraphicsDependencyAction.Install, route, plugin.RequiresBridge(route.Output, bits, converted: true), options);
    }

    // Both production and independent test capability declarations use this same dispatch.
    internal static Task ExecuteAsync(GraphicsDependencyPlan plan, Func<GraphicsConverterCapability, Task> install) =>
        plan.Action == GraphicsDependencyAction.Install ? install(plan.Converter!) : Task.CompletedTask;
}
