using System.IO;
using System.IO.Enumeration;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RenoDXCommander.Models;

namespace RenoDXCommander.Services;

internal sealed partial class RecommendedModsService(HttpClient http, IGitHubReleaseClient releases, string dataDir, NexusDownloadService? nexus = null)
{
    private const string CatalogueUrl = "https://raw.githubusercontent.com/RankFTW/RHI/main/recommended-mods.json";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        { AllowDuplicateProperties = false };
    private volatile Dictionary<string, RecommendedMod[]> _catalogue = new();
    private volatile Dictionary<string, RecommendedMod[]> _local = new();
    private readonly SemaphoreSlim _refresh = new(1);
    private readonly SemaphoreSlim _writes = new(1);

    internal RecommendedMod[] ForGame(string game) => _catalogue.GetValueOrDefault(game) ?? _local.GetValueOrDefault(game) ?? [];

    internal static Dictionary<string, RecommendedMod[]> Parse(string json)
    {
        var result = new Dictionary<string, RecommendedMod[]>(ManifestService.ManifestKeyComparer.Instance);
        var games = JsonSerializer.Deserialize<Dictionary<string, RecommendedMod[]>>(json, Json)
            ?? throw new InvalidDataException();
        foreach (var (game, mods) in games)
        {
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(game) || mods == null || !result.TryAdd(game, mods))
                throw new InvalidDataException(game);
            foreach (var mod in mods)
                if (mod == null || mod.Validate() != null || !ids.Add(mod.Id))
                    throw new InvalidDataException($"Invalid or duplicate recommendation for {game}: {mod?.Id}");
        }
        return result;
    }

    internal async Task RefreshAsync(Action changed, CancellationToken token)
    {
        if (!await _refresh.WaitAsync(0)) return;
        var cache = Path.Combine(dataDir, "recommended-mods.json");
        try
        {
            // Preview unpublished games locally. Never merge local edits into the downloaded cache.
            var localPath = Path.Combine(dataDir, "recommended-mods.local.json");
            var local = new Dictionary<string, RecommendedMod[]>();
            if (File.Exists(localPath))
            {
                try
                {
                    local = Parse(await File.ReadAllTextAsync(localPath, token));
                    CrashReporter.Log($"[RecommendedMods.Local] Loaded {local.Count} games");
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                { CrashReporter.Log($"[RecommendedMods.Local] {ex.Message}"); }
            }
            if (_local.Count > 0 || local.Count > 0)
            {
                _local = local;
                changed();
            }
            string? previous = null;
            if (File.Exists(cache))
            {
                try
                {
                    var saved = await File.ReadAllTextAsync(cache, token);
                    _catalogue = Parse(saved);
                    previous = saved;
                    changed();
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                { CrashReporter.Log($"[RecommendedMods.Cache] {ex.Message}"); }
            }
            var raw = await http.GetStringAsync(CatalogueUrl, token);
            if (raw == previous) return;
            _catalogue = Parse(raw);
            changed();
            Directory.CreateDirectory(dataDir);
            await File.WriteAllTextAsync(cache + ".tmp", raw, token);
            File.Move(cache + ".tmp", cache, true);
        }
        catch (Exception ex) { CrashReporter.Log($"[RecommendedMods.Refresh] {ex.Message}"); }
        finally { _refresh.Release(); }
    }

    internal record Package(string Version, string Url, string? Digest = null, int? NexusFileId = null, long NexusUploaded = 0)
    {
        internal bool Updates(Receipt old) => NexusFileId.HasValue
            ? old.NexusFileId != NexusFileId && (old.NexusUploaded == 0 || NexusUploaded > old.NexusUploaded)
            : Version.Length > 0 && Version != old.Version;
    }

    internal async Task<Package> ResolveAsync(RecommendedMod mod, CancellationToken token)
    {
        if (mod.Source == "Nexus") return await ResolveNexusAsync(mod, token);
        if (mod.Source == "Direct") return new(mod.Version, mod.DownloadUrl);
        var api = $"https://api.github.com/repos/{mod.Repository}/releases";
        GitHubRelease? latest;
        if (mod.Source == "GitHubNightly")
        {
            var candidates = await releases.GetReleasesAsync(api + "?per_page=30").WaitAsync(token);
            latest = candidates?.Where(r => !r.Draft && r.Prerelease &&
                    r.Tag.StartsWith("nightly-", StringComparison.OrdinalIgnoreCase))
                .MaxBy(r => r.PublishedAt);
        }
        else if (mod.Source == "GitHub")
            latest = await releases.GetReleaseAsync(api + "/latest").WaitAsync(token);
        else throw new InvalidOperationException("Manual download only.");
        if (latest == null || string.IsNullOrWhiteSpace(latest.Tag)) throw new IOException(mod.Repository);
        var assets = latest.Assets.Where(a =>
            (mod.Source != "GitHubNightly" || !a.Name.Contains("debug", StringComparison.OrdinalIgnoreCase)) &&
            FileSystemName.MatchesSimpleExpression(mod.AssetPattern, a.Name, true)).ToArray();
        if (assets.Length != 1 || !RecommendedMod.IsHttps(assets[0].Url))
            throw new InvalidDataException($"{mod.Repository} / {mod.AssetPattern}: {assets.Length} matches");
        return new(latest.Tag, assets[0].Url, assets[0].Digest);
    }

    internal record Receipt(string Version, Dictionary<string, string> Files, string Id = "", string Name = "", string? GameRoot = null, int? NexusFileId = null, long NexusUploaded = 0);

    private static string Key(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value.ToUpperInvariant())));

    private string Records(string folder) =>
        Path.Combine(dataDir, "RecommendedMods", Key(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder))));

    private string RecordPath(string folder, string id) => Path.Combine(Records(folder), Key(id) + ".json");

    // Keep an uninstall route even if a curator retires a mod or renames its game.
    internal IEnumerable<Receipt> Retired(string folder, RecommendedMod[] current)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(Records(folder))) yield break;
        var ids = current.Select(m => m.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var path in Directory.EnumerateFiles(Records(folder), "*.json"))
        {
            var receipt = JsonSerializer.Deserialize<Receipt>(File.ReadAllText(path), Json);
            if (receipt != null && !ids.Contains(receipt.Id) && path.Equals(RecordPath(folder, receipt.Id), StringComparison.OrdinalIgnoreCase))
                yield return receipt;
        }
    }

    internal Receipt? Installed(string folder, string id)
    {
        if (string.IsNullOrWhiteSpace(folder)) return null;
        var path = RecordPath(folder, id);
        return File.Exists(path) ? JsonSerializer.Deserialize<Receipt>(File.ReadAllText(path), Json)
            ?? throw new InvalidDataException(path) : null;
    }

    internal async Task ChangeAsync(string folder, RecommendedMod mod, string action, CancellationToken token, string? gameRoot = null,
        IProgress<(string message, double percent)>? progress = null,
        Func<IReadOnlyList<string>, Task<bool>>? confirmOverwrite = null)
    {
        await _writes.WaitAsync(token);
        try
        {
            if (!Directory.Exists(folder) || !Path.IsPathFullyQualified(folder)) throw new IOException(folder);
            folder = Path.GetFullPath(folder);
            if (XboxPaths.IsWindowsApps(folder) || string.Equals(Path.GetPathRoot(folder), folder, StringComparison.OrdinalIgnoreCase)
                || (action != "uninstall" && mod.Validate() != null))
                throw new IOException(folder);
            var old = Installed(folder, mod.Id);
            if (action is not ("install" or "update" or "uninstall") || (action == "install") != (old == null))
                throw new InvalidOperationException(action);
            // Keep the receipt keyed by the selected folder, including for a retired recommendation.
            // Only a locally detected, verified ancestor can serve as the deployment root.
            var useRoot = action == "uninstall" ? old?.GameRoot != null : mod.InstallBase == "GameRoot";
            var target = folder;
            if (useRoot)
            {
                if (string.IsNullOrWhiteSpace(gameRoot) || !Path.IsPathFullyQualified(gameRoot) ||
                    !GameUninstallService.IsIn(folder, gameRoot) || XboxPaths.IsWindowsApps(gameRoot) ||
                    GameUninstallService.FolderDeleteProblem(gameRoot, GameUninstallService.ProtectedFolders(), []) != null)
                    throw new IOException(gameRoot ?? folder);
                target = Path.GetFullPath(gameRoot);
            }
            if (old != null && !GameUninstallService.SameFolder(old.GameRoot ?? folder, target))
                throw new IOException(target);
            CrashReporter.Log($"[RecommendedMods.Change] {action} {mod.Id} in {folder}");
            var stage = Directory.CreateTempSubdirectory("rhi-mod-");
            try
            {
                Receipt? next = null;
                if (action != "uninstall")
                {
                    var package = await ResolveAsync(mod, token);
                    if (old != null && !package.Updates(old)) return;
                    var archive = Path.Combine(stage.FullName, "package.zip");
                    if (package.NexusFileId is int fileId)
                        await DownloadNexusAsync(mod, fileId, archive, progress, token);
                    else using (var response = await http.GetAsync(package.Url, HttpCompletionOption.ResponseHeadersRead, token))
                    {
                        response.EnsureSuccessStatusCode();
                        using var input = await response.Content.ReadAsStreamAsync(token);
                        using var output = File.Create(archive);
                        CopyLimited(input, output, 1024L * 1024 * 1024, token);
                    }
                    if (package.Digest?.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) == true &&
                        !Hash(archive).Equals(package.Digest[7..], StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException(package.Url);
                    next = new(package.Version, Extract(archive, mod, stage.FullName, token), mod.Id, mod.Name, useRoot ? target : null,
                        package.NexusFileId, package.NexusUploaded);
                }
                token.ThrowIfCancellationRequested();
                if (SafeModeService.ShouldSkip(folder, mod.Name)) throw new InvalidOperationException(folder);
                try
                {
                    Commit(target, RecordPath(folder, mod.Id), stage.FullName, old, next);
                }
                catch (ExistingFilesConflictException ex) when (confirmOverwrite != null)
                {
                    if (!await confirmOverwrite(ex.Files)) return;
                    Commit(target, RecordPath(folder, mod.Id), stage.FullName, old, next, overwriteExisting: true);
                }
            }
            finally
            {
                try { stage.Delete(true); }
                catch (Exception ex) { CrashReporter.Log($"[RecommendedMods.Cleanup] {ex.Message}"); }
            }
        }
        finally { _writes.Release(); }
    }
}
