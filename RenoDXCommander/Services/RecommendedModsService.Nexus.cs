using System.IO;
using RenoDXCommander.Models;

namespace RenoDXCommander.Services;

internal sealed partial class RecommendedModsService
{
    private bool HasNexusKey => FeatureFlags.NexusMods && nexus?.IsApiKeyConfigured == true;

    internal bool CanInstall(RecommendedMod mod) => mod.Source switch
    {
        "Nexus" => HasNexusKey && nexus!.IsPremium,
        "Manual" => false,
        _ => true
    };

    // Only the public file page may be shown to users or returned through the pipe.
    internal sealed class NexusPageRequired(string page) : IOException($"Download from Nexus Mods: {page}")
    {
        internal string Page { get; } = page;
    }

    private static (string Domain, int ModId) NexusPage(RecommendedMod mod)
    {
        if (mod.Source != "Nexus" || mod.Validate() != null ||
            NexusUpdateService.ParseNexusUrl(mod.Url) is not { } page)
            throw new InvalidDataException(mod.Name);
        return page;
    }

    internal static string FilesPage(RecommendedMod mod) => string.IsNullOrEmpty(mod.DownloadUrl)
        ? new Uri(mod.Url).GetLeftPart(UriPartial.Path) + "?tab=files" : mod.DownloadUrl;

    internal async Task<string> BrowserPageAsync(RecommendedMod mod, CancellationToken token)
    {
        if (!HasNexusKey) return FilesPage(mod);
        try { return (await ResolveNexusAsync(mod, token)).Url; }
        catch (NexusPageRequired ex) { return ex.Page; }
    }

    private async Task<Package> ResolveNexusAsync(RecommendedMod mod, CancellationToken token)
    {
        var (domain, modId) = NexusPage(mod);
        if (!HasNexusKey) throw new NexusPageRequired(FilesPage(mod));
        var file = await nexus!.GetLatestMainFileAsync(domain, modId).WaitAsync(token);
        if (file == null || file.FileId <= 0) throw new NexusPageRequired(FilesPage(mod));
        var page = NexusDownloadService.BuildDirectFilePageUrl(domain, modId, file.FileId, useNxm: false);
        return new Package(string.IsNullOrWhiteSpace(file.Version) ? $"#{file.FileId}" : file.Version,
            page, NexusFileId: file.FileId, NexusUploaded: file.UploadedTimestamp);
    }

    private async Task DownloadNexusAsync(RecommendedMod mod, int fileId, string archive,
        IProgress<(string message, double percent)>? progress, CancellationToken token)
    {
        var (domain, modId) = NexusPage(mod);
        var page = NexusDownloadService.BuildDirectFilePageUrl(domain, modId, fileId, useNxm: false);
        if (!CanInstall(mod)) throw new NexusPageRequired(page);
        var uri = await nexus!.GetDownloadUriAsync(domain, modId, fileId).WaitAsync(token);
        if (uri == null || !RecommendedMod.IsHttps(uri)) throw new NexusPageRequired(page);
        var temp = await nexus.DownloadToTempAsync(uri, progress);
        if (temp == null) throw new NexusPageRequired(page);
        try
        {
            token.ThrowIfCancellationRequested();
            File.Move(temp, archive);
        }
        finally { TryCleanup(() => File.Delete(temp)); }
    }
}
