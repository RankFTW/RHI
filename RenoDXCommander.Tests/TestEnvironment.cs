using RenoDXCommander.Services;

namespace RenoDXCommander.Tests;

/// <summary>
/// Keeps test runs out of the real RHI data folder (%LocalAppData%\RHI): RhiPaths.DataDir points at a
/// fresh temp folder per run (settings.json, game_library.json, journals...), session logs go to a temp
/// folder, and services that take a GitHub ETag cache get one backed by a temp file.
/// </summary>
internal static class TestEnvironment
{
    /// <summary>This run's data folder (RHI_DATA_DIR). Empty at the start of every run.</summary>
    internal static readonly string DataDir =
        Path.Combine(Path.GetTempPath(), "rhi-test-data", $"run-{Environment.ProcessId}-{Guid.NewGuid():N}");

    // Runs when the test assembly loads, before any test touches CrashReporter or RhiPaths.
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void Init()
    {
        Environment.SetEnvironmentVariable("RHI_LOG_DIR", Path.Combine(Path.GetTempPath(), "rhi-test-logs"));
        Directory.CreateDirectory(DataDir);
        Environment.SetEnvironmentVariable("RHI_DATA_DIR", DataDir);
        RhiPaths.Initialize();
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try { Directory.Delete(DataDir, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A file still open at exit: harmless, the next run uses a new folder.
                System.Diagnostics.Trace.WriteLine($"[TestEnvironment] Couldn't delete {DataDir} — {ex.Message}");
            }
        };
    }

    /// <summary>An ETag cache that never reads or writes the user's github_etag_cache.json.</summary>
    internal static GitHubETagCache NewETagCache()
    {
        Directory.CreateDirectory(DataDir);
        return new GitHubETagCache(Path.Combine(DataDir, "github_etag_cache.json"));
    }

    /// <summary>A release client over <see cref="NewETagCache"/> (never the user's cache file).</summary>
    internal static IGitHubReleaseClient NewReleaseClient(HttpClient? http = null)
        => new GitHubReleaseClient(http ?? new HttpClient(), NewETagCache());
}
