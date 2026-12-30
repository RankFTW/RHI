using RenoDXCommander.Models;

namespace RenoDXCommander.Services;

public partial class NrNexusService
{
    internal static bool ShouldUseBridge(GraphicsApiType api, bool is32Bit) =>
        is32Bit || api is GraphicsApiType.DirectX8 or GraphicsApiType.DirectX9 or GraphicsApiType.DirectX10
            or GraphicsApiType.OpenGL or GraphicsApiType.DirectDraw or GraphicsApiType.Glide;

    internal static string? InstalledConfigVersion(string installPath)
    {
        if (NrNexusBridgeInstall.IsPresent(installPath)) return NrNexusBridgeInstall.ReadVersion(installPath);
        try
        {
            var record = Path.Combine(AddonDir(installPath), CompanionFolder, "VERSION.txt");
            if (File.Exists(record))
                foreach (var line in File.ReadLines(record))
                    if (line.StartsWith("Version:", StringComparison.OrdinalIgnoreCase))
                        return line["Version:".Length..].Trim();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { CrashReporter.Log($"[NrNexusService.InstalledConfigVersion] {e.Message}"); }
        return ReadMarker(installPath).Installed;
    }

    internal static bool SupportsFullscreenMode(string installPath)
    {
        if (NrNexusBridgeInstall.IsPresent(installPath)) return NrNexusBridgeInstall.IsInstalled(installPath);
        return Version.TryParse(InstalledConfigVersion(installPath)?.Split('-', '+')[0], out var v) &&
            v >= new Version(2, 3, 0) && IsInstalledIn(installPath);
    }

    internal async Task PrepareInstallBridgeAsync(string sourceDir, string? pinned,
        IProgress<(string message, double percent)>? progress)
    {
        await _stagingLock.WaitAsync().ConfigureAwait(false);
        try { await PrepareBridgeAsync(sourceDir, pinned, progress).ConfigureAwait(false); }
        finally { _stagingLock.Release(); }
    }

    private async Task<NrNexusBridgePackage.Verified> PrepareBridgeAsync(string sourceDir, string? pinned,
        IProgress<(string message, double percent)>? progress)
    {
        var receipt = NrNexusPackage.ReadVerifiedReceipt(sourceDir, pinned);
        string version = receipt.Version;
        if (!IsVersionFolder(version)) throw new InvalidDataException("Invalid NR Nexus version.");
        var package = new NrNexusBridgePackage(_http, RhiDir, message => _crashReporter.Log(message));
        if (receipt.Full != null && receipt.Core != null && package.TryVerifyCached(sourceDir) is { } cached)
            return cached;

        var release = _releases.FirstOrDefault(r => r.BridgeAsset != null && r.Version == version);
        if (release == null)
        {
            var remote = await _releaseClient.GetReleaseAsync(
                $"https://api.github.com/repos/williamstosh/DLSS5-NR-Nexus/releases/tags/v{version}").ConfigureAwait(false);
            release = remote == null ? null : ToRelease(remote);
        }
        if (release?.BridgeAsset == null || release.Version != version || release.ManifestAsset == null)
            throw new InvalidOperationException($"NR Nexus v{version} has no matching Bridge and dependency manifest. Choose a version with the Bridge.");
        // Upgrade a pre-Bridge receipt only from the identical selected release.
        if ((receipt.Full == null || receipt.Core == null) &&
            !await DownloadAndExtractAsync(release, sourceDir, progress).ConfigureAwait(false))
            throw new IOException($"Could not verify the base package for NR Nexus v{version}.");
        return await package.StageAsync(release.BridgeAsset, sourceDir, progress).ConfigureAwait(false);
    }

    internal async Task InstallBridgeAsync(string installPath, string? gameExe, GraphicsApiType api, bool is32Bit,
        DxvkInstalledRecord? dxvk, string? nrDllSource, string sourceDir, string? pinned, string? srDllSource,
        IProgress<(string message, double percent)>? progress)
    {
        await _stagingLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var target = NrNexusBridgeInstall.Select(installPath, gameExe, api, is32Bit, dxvk);
            var kit = await PrepareBridgeAsync(sourceDir, pinned, progress).ConfigureAwait(false);
            NrNexusBridgeInstall.Install(installPath, target, kit, nrDllSource, pinned, srDllSource,
                message => _crashReporter.Log(message));
        }
        finally { _stagingLock.Release(); }
    }

    internal async Task<bool> UpdateBridgeAsync(string installPath, string? nrSource, string? srSource)
    {
        await _stagingLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!NeedsUpdate(installPath)) return false;
            var target = NrNexusBridgeInstall.InstalledTarget(installPath);
            var kit = await PrepareBridgeAsync(StagingDir, null, null).ConfigureAwait(false);
            NrNexusBridgeInstall.Install(installPath, target, kit, nrSource, null, srSource,
                message => _crashReporter.Log(message));
            return true;
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[NrNexusService.UpdateBridge] Failed for '{installPath}' — {ex.Message}");
            return false;
        }
        finally { _stagingLock.Release(); }
    }
}
