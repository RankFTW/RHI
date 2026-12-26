using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

/// <summary>
/// Checks GitHub Releases for a newer version of RHI and downloads the installer if requested.
/// </summary>
public partial class UpdateService : IUpdateService
{
    private static readonly HttpClient s_noRedirectHttp = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    })
    {
        Timeout = TimeSpan.FromSeconds(15),
    };

    private readonly HttpClient _http;
    private readonly HttpClient _noRedirectHttp;
    private readonly GitHubETagCache _etagCache;

    public UpdateService(HttpClient http, GitHubETagCache etagCache)
        : this(http, etagCache, s_noRedirectHttp)
    {
    }

    internal UpdateService(HttpClient http, GitHubETagCache etagCache, HttpClient noRedirectHttp)
    {
        _http = http;
        _etagCache = etagCache;
        _noRedirectHttp = noRedirectHttp;
    }
    // GitHub API endpoint for the latest release (new per-version tags like "RHI 1.6.7").
    // This is the primary check — uses /releases/latest to find the newest release.
    private const string LatestReleaseApiUrl =
        "https://api.github.com/repos/RankFTW/RHI/releases/latest";

    // Fallback: legacy tag-based endpoints for older releases.
    private const string ReleaseApiUrl =
        "https://api.github.com/repos/RankFTW/RHI/releases/tags/RHI";
    private const string LegacyReleaseApiUrl =
        "https://api.github.com/repos/RankFTW/RenoDXChecker/releases/tags/RDXC";

    // Betas are published as normal (not pre-release) releases in RankFTW/rhi-beta, which holds
    // only release files; the code stays in RankFTW/RHI. /releases/latest skips pre-releases.
    private const string BetaReleaseApiUrl =
        "https://api.github.com/repos/RankFTW/rhi-beta/releases/latest";

    // Website (not API) addresses of the latest releases: redirect to /releases/tag/<tag>. Not rate limited.
    private const string LatestReleaseWebUrl = "https://github.com/RankFTW/RHI/releases/latest";
    private const string LatestBetaWebUrl    = "https://github.com/RankFTW/rhi-beta/releases/latest";

    // The asset filenames to look for when updating (checked in order).
    private static readonly string[] InstallerFileNames = ["RHI-Setup.exe", "RDXC-Setup.exe"];

    /// <summary>The assembly number (e.g. 2.9.5.0; the same for every beta of a version). See <see cref="AppVersionInfo"/>.</summary>
    public Version CurrentVersion => AppVersionInfo.Number;

    /// <summary>
    /// Checks GitHub for a newer RHI. Looks at the latest release in RankFTW/RHI and, when
    /// <paramref name="betaOptIn"/> is true, the latest beta in RankFTW/rhi-beta, and offers the newest
    /// one if it's newer than this build (<see cref="VersionResolver"/>). Null when up to date or the
    /// check fails.
    /// </summary>
    public async Task<UpdateInfo?> CheckForUpdateAsync(bool betaOptIn = false)
    {
        CleanUpOldDownloads();
        try
        {
            async Task<(RdxcVersion version, string downloadUrl)?> CheckStableAsync()
            {
                // Release: /releases/latest first, then the old tag-based endpoints
                var (rel, isFresh) = await FetchReleaseAsync(LatestReleaseApiUrl).ConfigureAwait(false);
                if (rel == null)
                {
                    CrashReporter.Log("[UpdateService.CheckForUpdateAsync] /releases/latest returned nothing, trying RHI tag...");
                    (rel, isFresh) = await FetchReleaseAsync(ReleaseApiUrl).ConfigureAwait(false);
                }
                if (rel == null)
                {
                    CrashReporter.Log("[UpdateService.CheckForUpdateAsync] RHI tag returned nothing, trying legacy RDXC...");
                    (rel, isFresh) = await FetchReleaseAsync(LegacyReleaseApiUrl).ConfigureAwait(false);
                }
                // Only skip the website redirect fallback when the API returned a fresh 200/304 release.
                if (isFresh && rel != null)
                    return rel;
                return Newer(rel, await FetchLatestViaWebAsync(LatestReleaseWebUrl).ConfigureAwait(false), "release");
            }

            async Task<(RdxcVersion version, string downloadUrl)?> CheckBetaAsync()
            {
                try
                {
                    var (rel, isFresh) = await FetchReleaseAsync(BetaReleaseApiUrl).ConfigureAwait(false);
                    if (isFresh && rel != null)
                        return rel;
                    return Newer(rel, await FetchLatestViaWebAsync(LatestBetaWebUrl).ConfigureAwait(false), "beta");
                }
                catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException or InvalidOperationException)
                {
                    CrashReporter.Log($"[UpdateService.CheckForUpdateAsync] Beta check failed — {ex.Message}");
                    return null;
                }
            }

            // Run stable and beta checks in parallel when beta opt-in is enabled.
            (RdxcVersion version, string downloadUrl)? stable;
            (RdxcVersion version, string downloadUrl)? beta = null;
            if (betaOptIn)
            {
                var stableTask = CheckStableAsync();
                var betaTask = CheckBetaAsync();
                await Task.WhenAll(stableTask, betaTask).ConfigureAwait(false);
                stable = await stableTask.ConfigureAwait(false);
                beta = await betaTask.ConfigureAwait(false);
            }
            else
            {
                stable = await CheckStableAsync().ConfigureAwait(false);
            }

            var current = AppVersionInfo.Current;
            RdxcVersion? winner = VersionResolver.Resolve(current, stable?.version, beta?.version);

            if (winner == null)
            {
                CrashReporter.Log($"[UpdateService.CheckForUpdateAsync] Up to date (local={current.ToDisplayString()}, release={stable?.version.ToDisplayString() ?? "?"}{(betaOptIn ? $", beta={beta?.version.ToDisplayString() ?? "?"}" : "")})");
                return null;
            }

            // Download URL from the source that won (a beta can't equal a release: release > beta)
            string? winnerDownloadUrl =
                stable.HasValue && winner.Value == stable.Value.version ? stable.Value.downloadUrl
                : beta.HasValue && winner.Value == beta.Value.version ? beta.Value.downloadUrl
                : null;

            if (string.IsNullOrEmpty(winnerDownloadUrl))
            {
                CrashReporter.Log($"[UpdateService.CheckForUpdateAsync] Winner {winner.Value.ToDisplayString()} has no download URL");
                return null;
            }

            CrashReporter.Log($"[UpdateService.CheckForUpdateAsync] Update available {current.ToDisplayString()} → {winner.Value.ToDisplayString()}");
            return new UpdateInfo
            {
                CurrentVersion = new Version(current.Major, current.Minor, current.Build, current.Revision),
                RemoteVersion  = new Version(winner.Value.Major, winner.Value.Minor, winner.Value.Build, winner.Value.Revision),
                DownloadUrl    = winnerDownloadUrl,
                DisplayVersion = winner.Value.ToDisplayString(),
                CurrentDisplayVersion = current.ToDisplayString(),
                IsBeta         = winner.Value.IsBeta,
            };
        }
        catch (Exception ex)
        {
            // Update check should never crash the app — swallow and log
            CrashReporter.Log($"[UpdateService.CheckForUpdateAsync] Check failed — {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Fetches the latest stable release regardless of whether it is newer than the current build.
    /// Used by "Back to stable" so beta users can downgrade to the last stable release.
    /// </summary>
    public async Task<UpdateInfo?> FetchStableReleaseAsync()
    {
        try
        {
            var (stable, isFresh) = await FetchReleaseAsync(LatestReleaseApiUrl).ConfigureAwait(false);
            if (stable == null)
                (stable, isFresh) = await FetchReleaseAsync(ReleaseApiUrl).ConfigureAwait(false);
            if (!(isFresh && stable != null))
                stable = Newer(stable, await FetchLatestViaWebAsync(LatestReleaseWebUrl).ConfigureAwait(false), "release");
            if (stable == null)
            {
                CrashReporter.Log("[UpdateService.FetchStableReleaseAsync] No stable release found");
                return null;
            }
            var current = AppVersionInfo.Current;
            CrashReporter.Log($"[UpdateService.FetchStableReleaseAsync] Stable={stable.Value.version.ToDisplayString()}, current={current.ToDisplayString()}");
            return new UpdateInfo
            {
                CurrentVersion        = new Version(current.Major, current.Minor, current.Build, current.Revision),
                RemoteVersion         = new Version(stable.Value.version.Major, stable.Value.version.Minor, stable.Value.version.Build, stable.Value.version.Revision),
                DownloadUrl           = stable.Value.downloadUrl,
                DisplayVersion        = stable.Value.version.ToDisplayString(),
                CurrentDisplayVersion = current.ToDisplayString(),
                IsBeta                = false,
            };
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[UpdateService.FetchStableReleaseAsync] Failed — {ex.Message}");
            return null;
        }
    }

    /// <summary>The newer of the API answer and the website's; logs when the website's wins (API copy stale).</summary>
    private static (RdxcVersion version, string downloadUrl)? Newer(
        (RdxcVersion version, string downloadUrl)? api, (RdxcVersion version, string downloadUrl)? web, string what)
    {
        if (web == null) return api;
        if (api != null && web.Value.version.CompareTo(api.Value.version) <= 0) return api;
        if (api != null)
            CrashReporter.Log($"[UpdateService.CheckForUpdateAsync] API said {what} {api.Value.version.ToDisplayString()} (cached/stale), website says {web.Value.version.ToDisplayString()} — using the website's");
        return web;
    }

    /// <summary>
    /// Fetches a single GitHub release endpoint, parses the version with <see cref="RdxcVersion.TryParse"/>,
    /// and extracts the installer download URL. Returns null if the endpoint fails or the version cannot be parsed.
    /// </summary>
    private async Task<((RdxcVersion version, string downloadUrl)? Release, bool IsFresh)> FetchReleaseAsync(string apiUrl)
    {
        var (json, isFresh) = await _etagCache.GetWithETagResultAsync(_http, apiUrl, $"RHI/{CurrentVersion}").ConfigureAwait(false);
        if (json == null)
        {
            CrashReporter.Log($"[UpdateService.FetchReleaseAsync] GitHub API returned error for {apiUrl}");
            return (null, false);
        }

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        // Parse version from release name or tag_name using RdxcVersion
        var releaseName = root.TryGetProperty("name", out var name) ? name.GetString() : null;
        var tagName = root.TryGetProperty("tag_name", out var tag) ? tag.GetString() : null;

        if (!RdxcVersion.TryParse(releaseName, out var version) &&
            !RdxcVersion.TryParse(tagName, out version))
        {
            CrashReporter.Log($"[UpdateService.FetchReleaseAsync] Could not parse version from tag='{tagName}' name='{releaseName}'");
            return (null, false);
        }

        // Find the installer asset download URL (check RHI-Setup.exe first, then legacy RDXC)
        string? downloadUrl = null;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var installerName in InstallerFileNames)
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    var assetName = asset.TryGetProperty("name", out var n) ? n.GetString() : null;
                    if (string.Equals(assetName, installerName, StringComparison.OrdinalIgnoreCase))
                    {
                        downloadUrl = asset.TryGetProperty("browser_download_url", out var url)
                            ? url.GetString() : null;
                        break;
                    }
                }
                if (!string.IsNullOrEmpty(downloadUrl)) break;
            }
        }

        if (string.IsNullOrEmpty(downloadUrl))
        {
            CrashReporter.Log($"[UpdateService.FetchReleaseAsync] Version {version.ToDisplayString()} found but no installer asset (tried {string.Join(", ", InstallerFileNames)})");
            return (null, false);
        }

        return ((version, downloadUrl), isFresh);
    }

    internal static (RdxcVersion version, string downloadUrl)? ParseTagRedirectUrl(string latestWebUrl, string? redirectUrl)
    {
        if (string.IsNullOrEmpty(redirectUrl)) return null;
        const string marker = "/releases/tag/";
        var idx = redirectUrl.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return null;
        var tag = Uri.UnescapeDataString(redirectUrl[(idx + marker.Length)..].TrimEnd('/'));
        if (!RdxcVersion.TryParse(tag, out var version)) return null;
        // .../<owner>/<repo>/releases/latest → .../<owner>/<repo>/releases/download/<tag>/RHI-Setup.exe
        var repoBase = latestWebUrl[..latestWebUrl.LastIndexOf("/releases/", StringComparison.OrdinalIgnoreCase)];
        var downloadUrl = $"{repoBase}/releases/download/{Uri.EscapeDataString(tag)}/{InstallerFileNames[0]}";
        return (version, downloadUrl);
    }

    /// <summary>
    /// Finds the latest release of a repo (RHI or rhi-beta) from the website's redirect (no API call)
    /// and builds the installer URL from its tag. Tries a no-redirect HEAD first to avoid downloading
    /// the release HTML page, falling back to GET on 405 or when no tag redirect is returned.
    /// </summary>
    private async Task<(RdxcVersion version, string downloadUrl)?> FetchLatestViaWebAsync(string latestWebUrl)
    {
        try
        {
            using var headCts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var headReq = new HttpRequestMessage(HttpMethod.Head, latestWebUrl);
            headReq.Headers.TryAddWithoutValidation("User-Agent", $"RHI/{CurrentVersion}");
            using var headResp = await _noRedirectHttp.SendAsync(headReq, HttpCompletionOption.ResponseHeadersRead, headCts.Token).ConfigureAwait(false);
            if ((int)headResp.StatusCode is >= 300 and < 400 && headResp.Headers.Location != null)
            {
                var locationUri = headResp.Headers.Location.IsAbsoluteUri
                    ? headResp.Headers.Location
                    : new Uri(new Uri(latestWebUrl), headResp.Headers.Location);
                if (ParseTagRedirectUrl(latestWebUrl, locationUri.AbsoluteUri) is { } parsedHead)
                {
                    CrashReporter.Log($"[UpdateService.FetchLatestViaWebAsync] Latest on the website (HEAD redirect): {parsedHead.version.ToDisplayString()}");
                    return parsedHead;
                }
            }
            if (headResp.StatusCode != System.Net.HttpStatusCode.MethodNotAllowed && headResp.StatusCode != System.Net.HttpStatusCode.NotImplemented)
            {
                CrashReporter.Log($"[UpdateService.FetchLatestViaWebAsync] HEAD returned HTTP {(int)headResp.StatusCode} without tag redirect — falling back to GET");
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            CrashReporter.Log($"[UpdateService.FetchLatestViaWebAsync] HEAD failed — {ex.Message}; falling back to GET");
        }

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var req = new HttpRequestMessage(HttpMethod.Get, latestWebUrl);
            req.Headers.TryAddWithoutValidation("User-Agent", $"RHI/{CurrentVersion}");
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
            var finalUrl = resp.RequestMessage?.RequestUri?.AbsoluteUri ?? "";
            if (!resp.IsSuccessStatusCode || ParseTagRedirectUrl(latestWebUrl, finalUrl) is not { } parsed)
            {
                CrashReporter.Log($"[UpdateService.FetchLatestViaWebAsync] No release tag (HTTP {(int)resp.StatusCode}, url '{finalUrl}')");
                return null;
            }
            CrashReporter.Log($"[UpdateService.FetchLatestViaWebAsync] Latest on the website (GET): {parsed.version.ToDisplayString()}");
            return parsed;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            CrashReporter.Log($"[UpdateService.FetchLatestViaWebAsync] Failed — {ex.Message}");
            return null;
        }
    }

    internal static string BuildInstallerArguments(string? processPath)
    {
        // /NOREDIRECTIONGUARD keeps elevated Inno Setup 6.7+ updates from blocking NTFS junctions in relaunched RHI.exe.
        var arguments = "/SILENT /SUPPRESSMSGBOXES /NORESTART /NOREDIRECTIONGUARD";
        var appDir = Path.GetDirectoryName(processPath)?.TrimEnd('\\');
        if (!string.IsNullOrEmpty(appDir) && appDir.Length > 2 && !appDir.Contains('"'))
            arguments += $" /DIR=\"{appDir}\"";
        return arguments;
    }

    /// <summary>
    /// Launches the downloaded installer and requests the app to close.
    /// </summary>
    public void LaunchInstallerAndExit(string installerPath, Action closeApp)
    {
        try
        {
            CrashReporter.Log($"[UpdateService.LaunchInstaller] Launching installer {installerPath}");
            // Silent update (issue #76): no wizard pages, just Inno Setup's progress window. The previous install
            // folder and shortcut choices are reused (UsePreviousAppDir / UsePreviousTasks), and the installer's
            // silent-only [Run] entry reopens RHI. A downloaded RHI-Setup.exe run by hand still shows the wizard.
            // /DIR points the update at the folder this RHI runs from: the folder Inno has on record can be a
            // different (older) install, which would then be updated and opened instead of this copy.
            var arguments = BuildInstallerArguments(Environment.ProcessPath);
            var appDir = Path.GetDirectoryName(Environment.ProcessPath)?.TrimEnd('\\');
            if (!string.IsNullOrEmpty(appDir) && appDir.Length > 2 && !appDir.Contains('"'))
                CrashReporter.Log($"[UpdateService.LaunchInstaller] Installing into {appDir}");
            Process.Start(new ProcessStartInfo
            {
                FileName        = installerPath,
                Arguments       = arguments,
                UseShellExecute = true,
            });

            // The verified file stays locked (_verifiedInstaller) until RHI has closed: nothing can swap it
            // while Windows asks for permission.

            // Give the installer a moment to start, then close the app
            closeApp();
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[UpdateService.LaunchInstaller] Failed to launch installer — {ex.Message}");
        }
    }
}

/// <summary>
/// Contains information about an available update.
/// </summary>
public class UpdateInfo
{
    public required Version CurrentVersion { get; init; }
    public required Version RemoteVersion  { get; init; }
    public required string  DownloadUrl    { get; init; }
    public string? DisplayVersion { get; init; }
    /// <summary>The installed version for people ("2.9.5 beta 1").</summary>
    public string? CurrentDisplayVersion { get; init; }
    /// <summary>True when the offered update is a beta.</summary>
    public bool IsBeta { get; init; }
}
