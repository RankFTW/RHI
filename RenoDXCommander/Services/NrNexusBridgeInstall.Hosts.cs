using RenoDXCommander.Models;
using Kit = RenoDXCommander.Services.NrNexusBridgePackage;
using Hosts = RenoDXCommander.Services.NrNexusBridgeHosts;

namespace RenoDXCommander.Services;

internal static partial class NrNexusBridgeInstall
{
    // The manual installer keeps its receipt outside the game. Only protect the
    // renderer whose host resolves the front end's ReShade.ini back to this root.
    internal static IReadOnlyList<string> ManualSourceProxies(string root)
    {
        const string executable = Carrier + "/nexus-carrier.exe";
        if (!File.Exists(Path.Combine(root, executable))) return [];
        try
        {
            var ini = Inside(root, "ReShade.ini");
            var folder = IniValue(ini, "INSTALL", "BasePath")?.Replace('\\', '/') switch
            {
                ".." => Path.Combine(root, "bin"),
                "../.." => Path.Combine(root, "bin", "win64"),
                _ => null,
            };
            if (folder == null) return [];
            VerifyMachine(Inside(root, executable), 64, false);
            List<string> result = [];
            foreach (var bits in new[] { 32, 64 })
            {
                var front = Inside(root, Frontend(bits));
                if (!File.Exists(front)) continue;
                VerifyMachine(front, bits, true);
                foreach (var rel in GraphicsApiDetector.InstalledSourceProxies(root, folder, bits))
                {
                    var proxy = Inside(root, rel);
                    if (File.Exists(proxy) && Kit.IsInstalledHost(proxy, bits)) result.Add(rel);
                }
            }
            return result;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException
            or BadImageFormatException or ArgumentException) { return []; }
    }

    // A pre-existing official proxy is a dependency. It never enters the
    // Bridge file inventory, even when a different RHI component owns it.
    private static Kit.FileEntry SelectHosts(Kit.Verified kit, string root, Record? prior,
        Dictionary<string, Kit.FileEntry> files, ref Target game)
    {
        var bundled = kit.Files[game.Bits == 32 ? "Bridge/ReShade32.dll" : "dxgi.dll"];
        if (kit.Schema == 1)
        {
            if (prior?.Schema == 2)
                throw new InvalidOperationException("Remove the current Bridge before installing an older host layout.");
            game = game with { BuiltInDxvk = false, SourceD3D9Early = false };
            return bundled;
        }

        var dir = AddonDirectory(IniValue(Inside(root, "ReShade.ini"), "ADDON", "AddonPath"));
        if (prior is { Schema: 2 } && !Names.Equals(dir, prior.Game.AddonDirectory))
            throw new IOException("The ReShade add-on folder changed. Remove the Bridge before moving it.");
        var source = game.Proxy ?? $"{Carrier}/Vulkan/ReShade{game.Bits}.dll";
        var current = Inside(root, source);
        bool owned = prior?.Files.ContainsKey(source) == true;
        var host = Hosts.Existing(current, game.Bits);
        bool borrowed = !owned && game.Proxy != null && host != null;
        if ((prior?.Game.BorrowedHost == true && !borrowed) || (!owned && File.Exists(current) && !borrowed))
            throw new IOException($"The existing {source} is not the expected official full add-on DLL. RHI kept it in place.");
        host ??= Hosts.Cached(game.Bits);
        // Source can change the display mode before the normal D3D9 add-on
        // callback. Record what we deploy so earlier receipts remain removable.
        game = game with { AddonDirectory = dir, BorrowedHost = borrowed, Standalone = true,
            SourceD3D9Early = game.SourceD3D9 };

        const string carrierHost = Carrier + "/dxgi.dll";
        var carrier = prior?.Files.ContainsKey(carrierHost) == true ? Hosts.Existing(Inside(root, carrierHost), 64) : null;
        carrier ??= game.Bits == 64 ? host : Hosts.Cached(64);
        if (carrier != null) files[carrierHost] = carrier;
        files.Add(Carrier + "/licenses/ReShade/reshade-official.lock.json", kit.Files[Kit.OfficialLock]);

        string arch = game.Bits == 32 ? "x86" : "x64";
        if (game.Early is { } wgl)
            files.Add(game.AddonFile(wgl), kit.Files["Bridge/" + wgl]);
        if (game.Renderer == GraphicsApiType.DirectX10 && game.ProxyLibrary != null)
            files.Add(game.ProxyLibrary, kit.Files[$"Bridge/DX10/{arch}/nexus-dx10.dll"]);
        if (game.Wsi)
        {
            foreach (var suffix in new[] { "dll", "json" })
            {
                var name = $"nexus-vulkan-wsi{game.Bits}.{suffix}";
                files.Add($"{Carrier}/VulkanWSI/{name}", kit.Files[$"Bridge/VulkanWSI/{arch}/{name}"]);
            }
        }
        return host ?? bundled;
    }

    internal static string? AddonDirectory(string? setting)
    {
        if (string.IsNullOrWhiteSpace(setting)) return null;
        string value = setting.Replace('\\', '/');
        if (value.StartsWith('/')) throw new InvalidDataException("Use a game-local ReShade AddonPath.");
        value = value.TrimEnd('/');
        while (value.StartsWith("./", StringComparison.Ordinal)) value = value[2..];
        if (value == ".") return null;
        Kit.CheckRelative(value, gameFile: true);
        if (Names.Equals(value.Split('/')[0], Carrier))
            throw new InvalidDataException("The game and Carrier must use separate add-on folders.");
        return value;
    }

    internal static (string Game, string Carrier) HostStatus(string root, bool verify = true)
    {
        root = InstalledRoot(root);
        var record = Load(root);
        var game = record.Game;
        string source = game.Proxy ?? $"{Carrier}/Vulkan/ReShade{game.Bits}.dll";
        string Status(string relative, int bits, bool borrowed = false)
        {
            if (verify)
            {
                try
                {
                    string path = Inside(root, relative);
                    if (borrowed ? Hosts.Existing(path, bits) == null : !Names.Equals(record.Files[relative], Digest(path)))
                        return "unavailable";
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
                { return "unavailable"; }
            }
            return borrowed ? "existing-official" : Hosts.Official(record.Files[relative], bits) ? "official" : "bundled";
        }
        return (Status(source, game.Bits, game.BorrowedHost), Status(Carrier + "/dxgi.dll", 64));
    }

    // Only reversible, known default values are taken over. A third-party
    // proxy and the user's own list of early add-ons stay under user control.
    private sealed record IniEdits(bool Proxy, bool Early, bool Disabled, bool EmptyLibrary, bool EmptyEarly,
        bool EmptyEnabled = false, bool AddedProxy = false, bool AddedAddon = false);

    // ReShade escapes a literal comma in one filename by doubling it.
    private static IEnumerable<string> EarlyEntries(string list) =>
        list.Replace(",,", "\0").Split(',').Select(x => x.Replace("\0", ",,"));

    private static bool InList(string? values, string file) =>
        values != null && EarlyEntries(values).Any(s => Names.Equals(s.Trim(), file));

    private static bool IsEarlyLibrary(string value) =>
        Path.GetFileName(value.Trim()).ToLowerInvariant() is "nexus-wgl32.dll" or "nexus-wgl64.dll";

    private static void CheckHostConfig(string ini, Target game)
    {
        if (game.ProxyLibrary is { } library && (IniValue(ini, "PROXY", "EnableProxyLibrary") != "1" ||
            !Names.Equals(IniValue(ini, "PROXY", "ProxyLibrary")?.Replace('\\', '/'), library)))
            throw new InvalidDataException("Check the game's ReShade proxy library before using NR Nexus.");
        if (game.Early is { } early)
        {
            var entries = EarlyEntries(IniValue(ini, "ADDON", "LoadFromDllMain") ?? "").Where(IsEarlyLibrary);
            if (!entries.Select(s => s.Trim()).SequenceEqual([early], Names)
                || (game.ProxyLibrary == null && IsEarlyLibrary(IniValue(ini, "PROXY", "ProxyLibrary") ?? "")))
                throw new InvalidDataException("Check the game's ReShade LoadFromDllMain entry before using NR Nexus.");
        }
    }

    private static IniEdits? ConfigureHost(string file, Target game, Record? prior, List<string> lines, ref bool save)
    {
        if (prior?.Game.Standalone == true)
        {
            CheckHostConfig(file, prior.Game);
            if (game.Early == prior.Game.Early) return prior.Edits;
            if (prior.Game.Early != null)
                throw new IOException("Remove the previous Bridge before changing the early-load component.");
            // Only the missing early-load entry is added on upgrade.
        }
        if (game.ProxyLibrary == null && game.Early == null) return null;
        bool AddSection(string section)
        {
            if (lines.Any(x => Names.Equals(x.Trim(), section))) return false;
            lines.Add(section);
            return true;
        }
        bool addedProxy = false, addedAddon = false;
        string? enabled = null, proxy = null, list = null;
        if (game.ProxyLibrary is { } library)
        {
            enabled = IniValue(file, "PROXY", "EnableProxyLibrary");
            proxy = IniValue(file, "PROXY", "ProxyLibrary");
            if (enabled is not (null or "" or "0") || !string.IsNullOrEmpty(proxy))
                throw new IOException("Another ReShade proxy is configured. RHI kept its settings in place.");
            addedProxy = AddSection("[PROXY]");
            NrNexusService.EditSection(lines, "EnableProxyLibrary", "1", "PROXY");
            NrNexusService.EditSection(lines, "ProxyLibrary", library.Replace('/', '\\'), "PROXY");
        }
        if (game.Early is { } early)
        {
            list = IniValue(file, "ADDON", "LoadFromDllMain");
            if (list?.Replace(",,", "").EndsWith(',') == true)
                throw new IOException("Ambiguous ReShade LoadFromDllMain list. Check the last entry.");
            if (list != null && EarlyEntries(list).Any(IsEarlyLibrary))
                throw new IOException("An existing ReShade LoadFromDllMain entry already refers to a Nexus WGL component.");
            addedAddon = AddSection("[ADDON]");
            NrNexusService.EditSection(lines, "LoadFromDllMain", string.IsNullOrEmpty(list) ? early : list + "," + early, "ADDON");
        }
        save = true;
        return new(game.ProxyLibrary != null, game.Early != null, enabled == "0", proxy == "", list == "",
            enabled == "", addedProxy, addedAddon);
    }

    private static bool RemoveHostSettings(string file, Record record, List<string> lines)
    {
        if (record.Edits is not { } changes) return false;
        void RemoveEmptySection(string section)
        {
            int index = lines.FindIndex(x => Names.Equals(x.Trim(), section));
            if (index >= 0 && (index == lines.Count - 1 || lines[index + 1].Trim().StartsWith('[')))
                lines.RemoveAt(index);
        }
        bool save = false;
        if (changes.Proxy && Names.Equals(IniValue(file, "PROXY", "ProxyLibrary")?.Replace('\\', '/'), record.Game.ProxyLibrary))
        {
            if (IniValue(file, "PROXY", "EnableProxyLibrary") == "1")
                NrNexusService.EditSection(lines, "EnableProxyLibrary", changes.Disabled ? "0" : changes.EmptyEnabled ? "" : null, "PROXY");
            NrNexusService.EditSection(lines, "ProxyLibrary", changes.EmptyLibrary ? "" : null, "PROXY");
            if (changes.AddedProxy) RemoveEmptySection("[PROXY]");
            save = true;
        }
        if (changes.Early && IniValue(file, "ADDON", "LoadFromDllMain") is { } list &&
            InList(list, record.Game.Early!))
        {
            var other = string.Join(',', EarlyEntries(list).Where(v => !Names.Equals(v.Trim(), record.Game.Early)));
            NrNexusService.EditSection(lines, "LoadFromDllMain", other.Length > 0 || changes.EmptyEarly ? other : null, "ADDON");
            if (changes.AddedAddon) RemoveEmptySection("[ADDON]");
            save = true;
        }
        return save;
    }
}
