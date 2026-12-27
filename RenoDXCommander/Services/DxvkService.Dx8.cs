using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using RenoDXCommander.Models;
using RenoDXCommander.ViewModels;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

public partial class DxvkService
{
    private const string Dx8Receipt = "rhi-dx8.sha256";
    private const string RsBackup = "d3d9.dll.reshade_backup";
    private static readonly string[] Dx8Names = ["d3d8.dll", "d3d9.dll"];

    // DXVK v3.2.1 dxvk.conf: True uses GPL where supported and skips optimized
    // background pipelines. Auto is the upstream default. Do not assume fork parity.
    private const string GplKey = "dxvk.enableGraphicsPipelineLibrary";
    private const string GplPrefix = "# RHI DX8 pipeline setting\r\n" + GplKey + " = True\r\n";
    private static bool SupportsDx8Pipeline(DxvkInstalledRecord record) =>
        !record.IsLiliumHdrMode && record.DxvkVersion is "v3.2.1" or "3.2.1";

    private static string PipelineVersionError =>
        L("The DirectX 8 pipeline option requires DXVK Stable 3.2.1. Your installed version stays unchanged.");
    private static string PipelineConfigError =>
        L("RHI left dxvk.conf unchanged. Check for a custom file or an existing dxvk.enableGraphicsPipelineLibrary setting.");

    // Add the line outside any [game.exe] section. Preserve BOM, comments, blank
    // lines and the final line ending exactly, including on a round trip to Auto.
    internal static string EditDx8Pipeline(string text, bool reduceStutter)
    {
        var bom = text.StartsWith('\uFEFF') ? "\uFEFF" : "";
        string body = text[bom.Length..];
        if (body.StartsWith(GplPrefix, StringComparison.Ordinal)) body = body[GplPrefix.Length..];
        using var lines = new StringReader(body);
        while (lines.ReadLine() is { } line)
        {
            int equals = line.IndexOf('=');
            if (equals >= 0 && line[..equals].Trim().Equals(GplKey, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(PipelineConfigError);
        }
        return bom + (reduceStutter ? GplPrefix : "") + body;
    }

    private static string ReadDx8Text(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0 || new FileInfo(path).Length > 1024 * 1024)
            throw new InvalidDataException(PipelineConfigError);
        var text = new UTF8Encoding(false, true).GetString(File.ReadAllBytes(path));
        if (text.Contains('\0')) throw new InvalidDataException(PipelineConfigError);
        return text;
    }

    internal static bool VerifiedDx8Pair(string folder, DxvkInstalledRecord? record, bool x86) =>
        record is { InOptiScalerPlugins: false, InstalledDlls.Count: 2, Dx8FileHashes: not null }
        && RecordOwnsD3d8(record) && !string.IsNullOrWhiteSpace(record.DxvkVersion)
        && CheckDx8Targets(folder, record, moveReShade: false) == null
        && Dx8Names.All(name => File.Exists(Path.Combine(folder, name))
            && SourceEngineSetup.ReadMachine(Path.Combine(folder, name)) == (x86 ? 0x014c : 0x8664));

    internal static Dx8PipelineSetting ReadDx8Pipeline(string folder, DxvkInstalledRecord? record, bool x86) =>
        InspectDx8Pipeline(folder, record, x86, out _);

    private static Dx8PipelineSetting InspectDx8Pipeline(string folder, DxvkInstalledRecord? record, bool x86, out string text)
    {
        text = "";
        try
        {
            if (record == null || !RecordRename.SamePath(record.InstallPath, folder) || !IsValidDeploymentPath(folder)
                || !Directory.Exists(folder) || File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint)
                || DgVoodooService.HasLegacyInstall(folder) || !VerifiedDx8Pair(folder, record, x86))
                return new(null, Dx8Conflict("DXVK"));
            if (!SupportsDx8Pipeline(record)) return new(null, PipelineVersionError);
            if (NrNexusBridgeInstall.HasLayout(folder))
            {
                if (!NrNexusBridgeInstall.IsInstalled(folder)) return new(null, Dx8Conflict("NR Nexus Bridge"));
                var game = NrNexusBridgeInstall.InstalledTarget(folder);
                if (game.Original != GraphicsApiType.DirectX8 || game.Renderer != GraphicsApiType.Vulkan
                    || game.Bits != (x86 ? 32 : 64) || game.Converters.Count != 2
                    || Dx8Names.Any(name => game.Converters.GetValueOrDefault(name) != record.Dx8FileHashes![name]))
                    return new(null, Dx8Conflict("NR Nexus Bridge"));
            }
            string path = Path.Combine(folder, ConfFileName);
            if (!record.DeployedConf || !File.Exists(path) || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)
                || !MatchesDx8File(folder, ConfFileName, record)) return new(null, PipelineConfigError);
            text = ReadDx8Text(path);
            return new(EditDx8Pipeline(text, false) != text, Record: record);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or DecoderFallbackException)
        {
            CrashReporter.Log($"[DxvkService.InspectDx8Pipeline] {e.Message}");
            return new(null, PipelineConfigError);
        }
    }

    public Dx8PipelineSetting SetDx8Pipeline(string gameName, string store, string folder, bool is32Bit, bool reduceStutter)
    {
        var gate = DgVoodooService.LegacyFolderLock(folder);
        if (!gate.Wait(0)) return new(null, Dx8Conflict(ConfFileName));
        try
        {
            var record = FindRecord(gameName, folder);
            if (record == null || (!string.IsNullOrEmpty(record.Store) && !string.Equals(store, record.Store, StringComparison.OrdinalIgnoreCase)))
                return new(null, Dx8Conflict("DXVK"));
            var current = InspectDx8Pipeline(folder, record, is32Bit, out var text);
            if (current.ReduceStutter == null || current.ReduceStutter == reduceStutter) return current;
            string path = Path.Combine(folder, ConfFileName);
            string edited = EditDx8Pipeline(text, reduceStutter);
            ChangeDx8Files(tx =>
            {
                if (!MatchesDx8File(folder, ConfFileName, record)) throw new IOException(PipelineConfigError);
                tx.WriteText(path, edited);
                if (ReadDx8Text(path) != edited) throw new IOException(PipelineConfigError);
                record.Dx8FileHashes![ConfFileName] = Dx8Hash(path);
            }, () => SaveRecordCore(record));
            return new(reduceStutter, Changed: true, Record: record);
        }
        finally { gate.Release(); }
    }

    private static bool LegacyConflict(GameCardViewModel card, IProgress<(string message, double percent)>? progress)
    {
        // Install and update hold the same per-folder lock as Bridge publication.
        // Bridge pins the converter bytes in its launch receipt, including existing DXVK.
        var bridge = NrNexusBridgeInstall.HasLayout(card.InstallPath);
        if (!bridge && !DgVoodooService.HasLegacyInstall(card.InstallPath)) return false;
        progress?.Report((L("{0} is used by {1} in this game. Remove it first, then install DXVK.",
            "DirectX", bridge ? "NR Nexus Bridge" : "dgVoodoo2 / d3d8to9"), 0));
        return true;
    }

    private static string Dx8Conflict(string file) =>
        L("{0} is missing, was changed, or belongs to another installation. RHI left the files in place.", file);

    internal static string Dx8Hash(string path)
    {
        using var file = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(file));
    }

    // Both builds come from one extraction. Neither a directory name nor a common version.txt
    // alone proves that an old cache still contains both DLLs from that download.
    internal static void WriteDx8Receipt(string root, DxvkVariant variant, string version)
    {
        var lines = new List<string> { variant.ToString(), version };
        foreach (var arch in new[] { "x32", "x64" })
            foreach (var name in Dx8Names)
                lines.Add(Dx8Hash(Path.Combine(root, arch, name)));
        File.WriteAllLines(Path.Combine(root, Dx8Receipt), lines);
    }

    internal static Dictionary<string, string> ReadDx8Pair(string root, DxvkVariant variant, string? version, bool is32Bit)
    {
        var lines = File.ReadAllLines(Path.Combine(root, Dx8Receipt));
        if (string.IsNullOrWhiteSpace(version) || lines.Length != 6 || lines[0] != variant.ToString() || lines[1] != version)
            throw new InvalidDataException(L("DXVK staging not available"));
        var hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var index = is32Bit ? 2 : 4;
        foreach (var name in Dx8Names)
        {
            using var stream = File.OpenRead(Path.Combine(root, is32Bit ? "x32" : "x64", name));
            var hash = Convert.ToHexString(SHA256.HashData(stream));
            stream.Position = 0;
            using var pe = new PEReader(stream);
            var header = pe.PEHeaders;
            if (hash != lines[index++] || !header.IsDll || header.PEHeader == null ||
                header.CoffHeader.Machine != (is32Bit ? Machine.I386 : Machine.Amd64) ||
                header.PEHeader.Magic != (is32Bit ? PEMagic.PE32 : PEMagic.PE32Plus))
                throw new InvalidDataException(Dx8Conflict(name));
            hashes.Add(name, hash);
        }
        return hashes;
    }

    internal async Task PrepareDependencyDx8Async(bool is32Bit, IProgress<(string message, double percent)>? progress)
    {
        await EnsureStagingCoreAsync(DxvkVariant.Stable, progress, is32Bit).ConfigureAwait(false);
        if (!HasVerifiedDx8Staging(DxvkVariant.Stable, is32Bit))
            throw new IOException("A verified DXVK DX8 pair is not available.");
    }

    private static bool HasVerifiedDx8Staging(DxvkVariant variant, bool is32Bit)
    {
        try
        {
            ReadDx8Pair(GetStagingDirForVariant(variant), variant, GetStagedVersionForVariant(variant), is32Bit);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or BadImageFormatException)
        {
            CrashReporter.Log($"[DxvkService] DX8 cache needs a fresh pair: {ex.Message}");
            return false;
        }
    }

    private static bool MatchesDx8File(string dir, string name, DxvkInstalledRecord? record) =>
        record?.Dx8FileHashes?.TryGetValue(name, out var expected) == true
        && File.Exists(Path.Combine(dir, name)) && Dx8Hash(Path.Combine(dir, name)) == expected;

    internal static string? DetectDx8Pair(string dir, DxvkInstalledRecord? record)
    {
        if (RecordOwnsD3d8(record))
            return RecordOwnsD3d9(record) && Dx8Names.All(name => MatchesDx8File(dir, name, record))
                ? record!.DxvkVersion : null;
        if (record != null || !Dx8Names.All(name => IsDxvkFileStatic(Path.Combine(dir, name)))) return null;
        var machine = SourceEngineSetup.ReadMachine(Path.Combine(dir, Dx8Names[0]));
        return machine is 0x014c or 0x8664 && SourceEngineSetup.ReadMachine(Path.Combine(dir, Dx8Names[1])) == machine
            ? "Detected (unmanaged)" : null;
    }

    internal static bool NeedsDx8Repair(string dir, DxvkInstalledRecord record, Func<string, bool> exists) =>
        RecordOwnsD3d8(record) && (!RecordOwnsD3d9(record) || record.Dx8FileHashes == null
            || Dx8Names.Any(name => !record.Dx8FileHashes.ContainsKey(name) || !exists(Path.Combine(dir, name))));

    // A reinstall may replace only the exact files that RHI deployed. The one older
    // format eligible for repair is a recorded, direct d3d9.dll on a positively identified DX8 game.
    internal static string? CheckDx8Targets(string dir, DxvkInstalledRecord? prior, bool moveReShade)
    {
        if (prior != null && (prior.IsProxyMode || prior.PluginFolderDlls.Count != 0 || !RecordOwnsD3d9(prior)
            || prior.InstalledDlls.Any(name => !Dx8Names.Contains(name, StringComparer.OrdinalIgnoreCase))))
            return Dx8Conflict("DXVK");
        var proxy = Path.Combine(dir, ProxyDxvkDllName);
        if (File.Exists(proxy)) return Dx8Conflict(ProxyDxvkDllName);
        foreach (var name in Dx8Names)
        {
            var path = Path.Combine(dir, name);
            if (Directory.Exists(path)) return Dx8Conflict(name);
            if (!File.Exists(path)) continue;
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return Dx8Conflict(name);
            if (MatchesDx8File(dir, name, prior)) continue;
            if (name == "d3d9.dll" && moveReShade && !File.Exists(Path.Combine(dir, RsBackup))) continue;
            if (name == "d3d9.dll" && !RecordOwnsD3d8(prior) && RecordOwnsD3d9(prior)
                && prior!.Dx8FileHashes == null && IsDxvkFileStatic(path)) continue;
            return Dx8Conflict(name);
        }
        return null;
    }

    // The record is the commit point. A failed second copy or JSON write must also
    // undo a first copy that had no file to replace, or a previous managed version.
    internal static void ChangeDx8Files(Action<NrNexusInstallTransaction> change, Func<bool> save)
    {
        var tx = new NrNexusInstallTransaction(CrashReporter.Log);
        try
        {
            change(tx);
            if (!save()) throw new IOException(L("RHI couldn't save the DXVK install record. The previous files have been restored."));
        }
        catch
        {
            tx.Rollback();
            throw;
        }
        tx.Commit();
    }

    internal static void CopyDx8Pair(NrNexusInstallTransaction tx, string source, string dir, Dictionary<string, string> hashes)
    {
        foreach (var name in Dx8Names)
        {
            var dest = Path.Combine(dir, name);
            tx.Copy(Path.Combine(source, name), dest);
            if (Dx8Hash(dest) != hashes[name]) throw new InvalidDataException(Dx8Conflict(name));
        }
    }

    private async Task<bool> DeployDx8Async(GameCardViewModel card, DxvkVariant variant, int preset, DxvkInstalledRecord? prior,
        IProgress<(string message, double percent)>? progress, string? screenshotSavePath = null,
        string? overlayHotkey = null, string? screenshotHotkey = null)
    {
        var dir = card.InstallPath;
        if (!IsValidDeploymentPath(dir) || !Directory.Exists(dir)) throw new IOException(Dx8Conflict(dir));
        if (prior == null && HasInstallInFolder(dir)) throw new IOException(Dx8Conflict("DXVK"));
        var foreign = CustomDllService.OwnersInFolder(dir);
        var held = Dx8Names.FirstOrDefault(foreign.ContainsKey);
        if (held != null) throw new IOException(Dx8Conflict(held));
        var d3d9 = Path.Combine(dir, "d3d9.dll");
        bool ManagedReShade() => prior == null && card.RsRecord?.InstalledAs.Equals("d3d9.dll", StringComparison.OrdinalIgnoreCase) == true
            && File.Exists(d3d9) && AuxInstallService.IsReShadeFile(d3d9);
        var blocked = CheckDx8Targets(dir, prior, ManagedReShade());
        if (blocked != null) throw new IOException(blocked);

        var x86 = card.Is32Bit;
        if (!HasVerifiedDx8Staging(variant, x86)) await EnsureStagingCoreAsync(variant, progress, x86);
        var root = GetStagingDirForVariant(variant);
        var (arch, names) = DetermineRequiredDlls(GraphicsApiType.DirectX8, x86);
        await _stagingGate.WaitAsync();
        DxvkInstalledRecord record;
        bool moveReShade;
        try
        {
            var version = GetStagedVersionForVariant(variant);
            var hashes = ReadDx8Pair(root, variant, version, x86);
            if (dir != card.InstallPath || x86 != card.Is32Bit) throw new IOException(Dx8Conflict(dir));
            moveReShade = ManagedReShade();
            blocked = CheckDx8Targets(dir, prior, moveReShade);
            if (blocked != null) throw new IOException(blocked);
            record = new DxvkInstalledRecord
            {
                GameName = card.GameName, InstallPath = dir, Store = card.Source ?? "",
                DxvkVersion = FormatVersionForDisplay(version, variant), InstalledDlls = names, Dx8FileHashes = hashes,
                BackedUpFiles = MergeBackedUpFiles([], prior?.BackedUpFiles),
                IsLiliumHdrMode = variant == DxvkVariant.LiliumHdr, InstalledAt = DateTime.UtcNow
            };
            ChangeDx8Files(tx =>
            {
                if (moveReShade) tx.Copy(d3d9, Path.Combine(dir, RsBackup));
                var backup = Path.Combine(dir, RsBackup);
                var legacyReShade = prior is { Dx8FileHashes: null } && !RecordOwnsD3d8(prior)
                    && !prior.BackedUpFiles.Contains("d3d9.dll", StringComparer.OrdinalIgnoreCase)
                    && File.Exists(backup) && AuxInstallService.IsReShadeFile(backup);
                if (moveReShade || legacyReShade || prior?.Dx8FileHashes?.ContainsKey(RsBackup) == true)
                {
                    if (!moveReShade && !legacyReShade && !MatchesDx8File(dir, RsBackup, prior)) throw new IOException(Dx8Conflict(RsBackup));
                    hashes[RsBackup] = Dx8Hash(backup);
                }
                CopyDx8Pair(tx, Path.Combine(root, arch), dir, hashes);
                ConfigureDx8(tx, record, prior, preset, screenshotSavePath, overlayHotkey, screenshotHotkey);
            }, () => SaveRecordCore(record));
        }
        finally { _stagingGate.Release(); }

        if (record.IsLiliumHdrMode != (prior?.IsLiliumHdrMode == true))
            SetDx8LiliumProfile(card, record.IsLiliumHdrMode);
        card.DxvkRecord = record;
        card.DxvkInstalledVersion = record.DxvkVersion;
        card.DxvkStatus = GameStatus.Installed;
        card.DetectedApis.Add(GraphicsApiType.DirectX8);
        card.DetectedApis.Add(GraphicsApiType.Vulkan);
        card.GraphicsApi = GraphicsApiType.Vulkan;
        card.VulkanRenderingPath = "Vulkan";
        card.IsDualApiGame = false;
        if (moveReShade)
        {
            card.RsRecord = null;
            card.RsInstalledFile = null;
        }
        card.RefreshBackupState();
        card.NotifyAll();
        progress?.Report((L("DXVK installed!"), 100));
        return true;
    }

    private string? UpdateDx8Conf(GameCardViewModel card, int preset)
    {
        card.DxvkRecord = DeployDx8Conf(card.GameName, card.Source ?? "", card.InstallPath, preset);
        return null;
    }

    public DxvkInstalledRecord DeployDx8Conf(string gameName, string store, string dir, int preset)
    {
        var gate = DgVoodooService.LegacyFolderLock(dir);
        if (!gate.Wait(0)) throw new IOException(Dx8Conflict(ConfFileName));
        try
        {
            var record = FindRecord(gameName, dir);
            if (record?.Dx8FileHashes == null || !RecordOwnsD3d8(record) || DetectDx8Pair(dir, record) == null
                || (!string.IsNullOrEmpty(record.Store) && !record.Store.Equals(store, StringComparison.OrdinalIgnoreCase))
                || DgVoodooService.HasLegacyInstall(dir)
                || (File.Exists(Path.Combine(dir, ConfFileName)) && !MatchesDx8File(dir, ConfFileName, record)))
                throw new IOException(Dx8Conflict(ConfFileName));
            ChangeDx8Files(tx => ConfigureDx8(tx, record, record, preset, null, null, null, confOnly: true),
                () => SaveRecordCore(record));
            return record;
        }
        finally { gate.Release(); }
    }

    internal static bool LegacyDx8Config(string path, DxvkInstalledRecord? prior)
    {
        if (prior is not { DeployedConf: true, Dx8FileHashes: null } || RecordOwnsD3d8(prior) || !RecordOwnsD3d9(prior))
            return false;
        var text = File.ReadAllText(path);
        return text == DefaultDxvkConfContent || LiliumD3d9Presets.Any(p => text == p.Content);
    }

    // Existing INI files and footprints belong to the user or another ReShade setup.
    // Generate new files off to the side and track only those we actually deployed.
    private static void ConfigureDx8(NrNexusInstallTransaction tx, DxvkInstalledRecord record, DxvkInstalledRecord? prior,
        int preset, string? screenshotSavePath, string? overlayHotkey, string? screenshotHotkey, bool confOnly = false)
    {
        var dir = record.InstallPath;
        var scratch = Path.Combine(dir, ".rhi-dx8-" + Guid.NewGuid().ToString("N"));
        var hashes = record.Dx8FileHashes!;
        void Deploy(string name, Action<string> prepare, bool replaceOwned = false)
        {
            var destination = Path.Combine(dir, name);
            if (File.Exists(destination))
            {
                if (!MatchesDx8File(dir, name, prior) && !(name == ConfFileName && LegacyDx8Config(destination, prior)))
                {
                    if (confOnly || prior?.BackedUpFiles.Contains(name, StringComparer.OrdinalIgnoreCase) == true)
                        throw new IOException(Dx8Conflict(name));
                    return;
                }
                if (!replaceOwned)
                {
                    hashes[name] = prior!.Dx8FileHashes![name];
                    return;
                }
            }
            var file = Path.Combine(scratch, name);
            prepare(file);
            tx.Copy(file, destination);
            hashes[name] = Dx8Hash(destination);
        }
        Directory.CreateDirectory(scratch);
        try
        {
            Deploy(ConfFileName, p =>
            {
                string currentPath = Path.Combine(dir, ConfFileName);
                bool keepPipeline = prior != null && SupportsDx8Pipeline(prior) && MatchesDx8File(dir, ConfFileName, prior)
                    && ReadDx8Text(currentPath).TrimStart('\uFEFF').StartsWith(GplPrefix, StringComparison.Ordinal);
                if (keepPipeline && !SupportsDx8Pipeline(record)) throw new InvalidDataException(PipelineVersionError);
                if (keepPipeline && !confOnly)
                {
                    File.Copy(currentPath, p);
                    return;
                }
                if (confOnly && !record.IsLiliumHdrMode && File.Exists(ConfTemplatePath)) File.Copy(ConfTemplatePath, p);
                else File.WriteAllText(p, record.IsLiliumHdrMode ? GetLiliumD3d9ConfContent(preset) : DefaultDxvkConfContent);
                if (keepPipeline) File.WriteAllText(p, EditDx8Pipeline(ReadDx8Text(p), true));
            }, replaceOwned: true);
            record.DeployedConf = hashes.ContainsKey(ConfFileName);
            if (confOnly) return;
            Deploy(VulkanFootprintService.FootprintFileName, p => File.WriteAllText(p, VulkanFootprintService.FootprintContent));
            if (!AuxInstallService.IsRsIniMergeLocked(record.GameName, record.Store, dir))
                Deploy("ReShade.ini", _ => AuxInstallService.MergeRsVulkanIni(scratch, record.GameName,
                    screenshotSavePath, overlayHotkey, screenshotHotkey));
        }
        finally
        {
            foreach (var name in new[] { ConfFileName, VulkanFootprintService.FootprintFileName, "ReShade.ini" })
                File.Delete(Path.Combine(scratch, name));
            Directory.Delete(scratch);
        }
    }

    internal static void RemoveDx8Pair(NrNexusInstallTransaction tx, DxvkInstalledRecord record)
    {
        var dir = record.InstallPath;
        if (!RecordOwnsD3d8(record) || !RecordOwnsD3d9(record) || record.InstalledDlls.Count != 2
            || record.PluginFolderDlls.Count != 0 || record.Dx8FileHashes == null) throw new IOException(Dx8Conflict("DXVK"));
        foreach (var name in Dx8Names)
        {
            var path = Path.Combine(dir, name);
            if (File.Exists(path) && (!MatchesDx8File(dir, name, record) ||
                (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0))
                throw new IOException(Dx8Conflict(name));
        }
        foreach (var name in Dx8Names) tx.Remove(Path.Combine(dir, name));
        foreach (var name in new[] { ConfFileName, VulkanFootprintService.FootprintFileName, "ReShade.ini" })
            if (MatchesDx8File(dir, name, record)) tx.Remove(Path.Combine(dir, name));

        void Restore(string name, string backup)
        {
            var destination = Path.Combine(dir, name);
            var source = Path.Combine(dir, backup);
            if (File.Exists(destination) || !File.Exists(source)) throw new IOException(Dx8Conflict(backup));
            tx.Copy(source, destination);
            tx.Remove(source);
        }
        if (record.Dx8FileHashes.ContainsKey(RsBackup))
        {
            if (!MatchesDx8File(dir, RsBackup, record)) throw new IOException(Dx8Conflict(RsBackup));
            Restore("d3d9.dll", RsBackup);
        }
        foreach (var backup in record.BackedUpFiles)
        {
            var name = Dx8Names.Append(ConfFileName).FirstOrDefault(n => n.Equals(backup, StringComparison.OrdinalIgnoreCase));
            if (name == null) throw new IOException(Dx8Conflict(backup));
            Restore(name, name + ".original");
        }
    }

    private string? UninstallDx8(GameCardViewModel card, DxvkInstalledRecord record)
    {
        var dir = card.InstallPath;
        if (!IsValidDeploymentPath(dir) || !Directory.Exists(dir) || DgVoodooService.HasLegacyInstall(dir))
            return Dx8Conflict(dir);
        var owners = CustomDllService.OwnersInFolder(dir);
        if (Dx8Names.FirstOrDefault(owners.ContainsKey) is { } held) return Dx8Conflict(held);
        ChangeDx8Files(tx => RemoveDx8Pair(tx, record), () => RemoveRecordCore(card.GameName, dir));
        if (record.IsLiliumHdrMode) SetDx8LiliumProfile(card, false);
        card.GraphicsApi = GraphicsApiType.DirectX8;
        card.VulkanRenderingPath = "DirectX";
        card.DetectedApis.Remove(GraphicsApiType.Vulkan);
        card.DetectedApis.Add(GraphicsApiType.DirectX8);
        card.DxvkRecord = null;
        card.DxvkStatus = GameStatus.NotInstalled;
        card.DxvkInstalledVersion = null;
        if (record.Dx8FileHashes!.ContainsKey(RsBackup))
        {
            card.RsRecord = _auxInstaller.FindRecord(card.GameName, dir, AuxInstallService.TypeReShade)
                ?? _auxInstaller.FindRecord(card.GameName, dir, AuxInstallService.TypeReShadeNormal);
            card.RsInstalledFile = "d3d9.dll";
            card.RsInstalledVersion = AuxInstallService.ReadInstalledVersion(dir, "d3d9.dll");
            card.RsStatus = GameStatus.Installed;
        }
        else if (record.Dx8FileHashes.ContainsKey(VulkanFootprintService.FootprintFileName))
        {
            card.RsStatus = GameStatus.NotInstalled;
            card.RsInstalledVersion = null;
        }
        return null;
    }

    private static void SetDx8LiliumProfile(GameCardViewModel card, bool enabled)
    {
        try
        {
            var service = App.Services.GetRequiredService<DlssPresetService>();
            if (enabled) service.SetLiliumPresentMethod(card.GameName, card.InstallPath);
            else service.ClearLiliumPresentMethod(card.GameName, card.InstallPath);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DxvkService] DX8 Lilium HDR profile: {ex.Message}");
        }
    }
}
