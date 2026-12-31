using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public partial class App : Application
{
    private Window? _window;
    internal static string? _pendingLaunchGame;
    internal static bool _startMinimized;
    /// <summary>Set when this start is the restart after a language change: open Settings › General once the window is up.</summary>
    private static bool _openSettingsAfterRestart;
    /// <summary>Hand-off file for <see cref="_openSettingsAfterRestart"/> (survives the Admin Mode relaunch, which can't pass arguments).</summary>
    internal const string RestartToSettingsFile = "rhi_restart_open_settings";

    /// <summary>
    /// The application-wide DI service provider.
    /// </summary>
    public static IServiceProvider Services { get; private set; } = null!;

    public App()
    {
        Program.XamlStarted = true; // WinUI loaded: later startup failures aren't a missing runtime
        InitializeComponent();
        // Register crash/error reporting before anything else runs.
        // This catches AppDomain, TaskScheduler, and WinUI exceptions.
        CrashReporter.Register(this);

        // Configure DI container
        var services = new ServiceCollection();

        // Shared HttpClient — singleton with UserAgent header and optimised connection settings
        services.AddSingleton<HttpClient>(sp =>
        {
            var handler = new SocketsHttpHandler
            {
                // Allow modern protocols — HTTP/2 multiplexes streams over a single
                // TCP connection which avoids head-of-line blocking and dramatically
                // improves throughput from CDNs like GitHub Pages / Releases.
                EnableMultipleHttp2Connections = true,

                // Raise the per-server connection cap so parallel downloads from the
                // same host aren't serialised behind two sockets.
                MaxConnectionsPerServer = 16,

                // Keep connections alive between downloads so subsequent requests
                // skip the TCP + TLS handshake.
                PooledConnectionLifetime  = TimeSpan.FromMinutes(10),
                PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),

                // Larger initial receive buffer reduces syscall overhead on fast links.
                InitialHttp2StreamWindowSize = 1024 * 1024, // 1 MB
            };

            // GitHub API token — raises rate limit from 60 to 5000 req/hour. Attached per request,
            // for GitHub hosts only, by GitHubTokenHandler (never a default header: this client
            // also talks to non-GitHub hosts and manifest URLs).
            GitHubTokenHandler.SetToken(DevUnlockService.GitHubApiToken);
            var client = new HttpClient(new GitHubTokenHandler(handler));
            client.DefaultRequestHeaders.Add("User-Agent", "RHI/2.0");
            // Per-request timeout — generous enough for large files on slow connections.
            // Individual services can set per-request timeouts via CancellationTokenSource
            // if they need tighter control.
            client.Timeout = TimeSpan.FromMinutes(10);
            client.DefaultRequestVersion = new Version(2, 0);
            client.DefaultVersionPolicy  = HttpVersionPolicy.RequestVersionOrLower;
            return client;
        });

        // Shared ETag cache for GitHub API conditional requests (304 Not Modified)
        services.AddSingleton<GitHubETagCache>();
        services.AddSingleton<IGitHubReleaseClient, GitHubReleaseClient>();

        // Services — all singletons
        services.AddSingleton<IModInstallService, ModInstallService>();
        services.AddSingleton<IAuxInstallService, AuxInstallService>();
        services.AddSingleton<IWikiService, WikiService>();
        services.AddSingleton<IManifestService, ManifestService>();
        services.AddSingleton<IGameLibraryService, GameLibraryService>();
        services.AddSingleton<IReShadeUpdateService, ReShadeUpdateService>();
        services.AddSingleton<INormalReShadeUpdateService, NormalReShadeUpdateService>();
        services.AddSingleton<ReShadeNightlyService>();
        services.AddSingleton<ReShadeAsyncService>();
        services.AddSingleton<IUpdateService, UpdateService>();
        services.AddSingleton<ILumaService, LumaService>();
        services.AddSingleton<IShaderPackService, ShaderPackService>();
        services.AddSingleton<IAddonPackService, AddonPackService>();
        services.AddSingleton<IGameDetectionService, GameDetectionService>();
        services.AddSingleton<IPeHeaderService, PeHeaderService>();
        services.AddSingleton<ICrashReporter, CrashReporterService>();
        services.AddSingleton<IAuxFileService>(sp => sp.GetRequiredService<IAuxInstallService>() as AuxInstallService
            ?? throw new InvalidOperationException("IAuxInstallService must be AuxInstallService"));
        services.AddSingleton<IREFrameworkService, REFrameworkService>();
        services.AddSingleton<IGyro4AllService, Gyro4AllService>();
        services.AddSingleton<INexusModsService, NexusModsService>();
        services.AddSingleton<INexusUpdateService, NexusUpdateService>();
        services.AddSingleton<ISteamAppIdResolver, SteamAppIdResolver>();
        services.AddSingleton<IPcgwService, PcgwService>();
        services.AddSingleton<ICustomFolderScanService, CustomFolderScanService>();
        services.AddSingleton<IUltrawideFixService, UltrawideFixService>();
        services.AddSingleton<IUltraPlusService, UltraPlusService>();

        // ViewModels
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<FilterViewModel>();

        // Extracted services
        services.AddSingleton<IUpdateOrchestrationService, UpdateOrchestrationService>();
        services.AddSingleton<IDllOverrideService, DllOverrideService>();
        services.AddSingleton<IGameNameService, GameNameService>();
        services.AddSingleton<IGameInitializationService, GameInitializationService>();
        services.AddSingleton<ISevenZipExtractor, ReShadeExtractor>();
        services.AddSingleton<IOptiScalerService, OptiScalerService>();
        services.AddSingleton<IOptiScalerWikiService, OptiScalerWikiService>();
        services.AddSingleton<IHdrDatabaseService, HdrDatabaseService>();
        services.AddSingleton<IDxvkService, DxvkService>();
        services.AddSingleton<IInstallFolderMigrationService, InstallFolderMigrationService>();
        // Lazy<IDxvkService> breaks the circular dependency between OptiScalerService ↔ DxvkService
        services.AddSingleton<Lazy<IDxvkService>>(sp => new Lazy<IDxvkService>(() => sp.GetRequiredService<IDxvkService>()));
        services.AddSingleton<IDlssStreamlineService, DlssStreamlineService>();
        services.AddSingleton<DlssPresetService>();
        services.AddSingleton<INvidiaDriverUpdateService, NvidiaDriverUpdateService>();
        services.AddSingleton<DofFixService>();
        services.AddSingleton<UltimateAsiLoaderService>();
        services.AddSingleton<DlssNrCostScalerService>();
        services.AddSingleton<NeuralSlidersService>();
        services.AddSingleton<GameUninstallService>();
        services.AddSingleton<IGameSuspendService, GameSuspendService>();
        services.AddSingleton<ICaptureService, CaptureService>();
        services.AddSingleton<Rtx40MfgService>();
        services.AddSingleton<AnrFgService>();
        services.AddSingleton<AnrStandaloneService>();
        services.AddSingleton<Dlssg20_30Service>();
        services.AddSingleton<BfiPresenterService>();
        services.AddSingleton<HdrBridgeService>();
        services.AddSingleton<UnityBridgeService>();
        services.AddSingleton<AutoUpdateService>();
        services.AddSingleton<DlssEnablerService>();
        services.AddSingleton<DgVoodooService>();
        services.AddSingleton<Renodx5AddonService>();
        services.AddSingleton<CustomReShadeHashService>();
        services.AddSingleton<ICustomDllService>(_ => new CustomDllService());
        services.AddSingleton<SeenWikiModsService>();
        services.AddSingleton<SeenUltraPlusModsService>();
        services.AddSingleton<SeenLumaModsService>();
        services.AddSingleton<IUpdateLogService, UpdateLogService>();
        services.AddSingleton<IRenoDXDbService, RenoDXDbService>();
        services.AddSingleton<NexusDownloadService>();
        services.AddSingleton<NexusSsoService>();
        services.AddSingleton<GitHubAuthService>();
        services.AddSingleton<IDldsrService, DldsrService>();
        services.AddSingleton<IAutoHdrService, AutoHdrService>();
        services.AddSingleton<RtxEncoreService>();
        services.AddSingleton<UpliftService>();
        services.AddSingleton<NrNexusService>();
        services.AddSingleton<HsfService>();
        services.AddSingleton<UrtiService>();
        services.AddSingleton<CrcgiService>();
        services.AddSingleton<FrameWarpService>();
        services.AddSingleton<Reflex2WarpService>();
        services.AddSingleton<IZeroHookService>(sp => new ZeroHookService(sp.GetRequiredService<HttpClient>(), sp.GetRequiredService<IGitHubReleaseClient>()));
        services.AddSingleton<IStarlitObservatoryService>(sp => new StarlitObservatoryService(sp.GetRequiredService<HttpClient>(), sp.GetRequiredService<IGitHubReleaseClient>()));
        services.AddSingleton<MfgUnlockService>(sp => new MfgUnlockService(sp.GetRequiredService<HttpClient>(), sp.GetRequiredService<IGitHubReleaseClient>()));
        // Lazy<IDlssStreamlineService> breaks the circular dependency between OptiScalerService ↔ DlssStreamlineService
        services.AddSingleton<Lazy<IDlssStreamlineService>>(sp => new Lazy<IDlssStreamlineService>(() => sp.GetRequiredService<IDlssStreamlineService>()));

        services.AddSingleton<MainViewModel>();

        // Window — transient so each request creates a new instance
        services.AddTransient<MainWindow>();

        Services = services.BuildServiceProvider();

        // GITC Uplift's, HSF's and URTI's shaders stay in a game's reshade-shaders folder while they're installed there
        var uplift = Services.GetRequiredService<UpliftService>();
        var hsf = Services.GetRequiredService<HsfService>();
        // URTI reads the game's depth through ReShade's Generic Depth add-on, which RHI's reshade.ini disables by default.
        // FrameWarp does too in games without DLSS or FSR, except Red Dead Redemption 2, where its README says to keep it
        // off (the ReShade menu crashes the game).
        AuxInstallService.GenericDepthNeededResolver = dir => UrtiService.NeedsGenericDepth(dir) || CrcgiService.IsRhiInstalled(dir) || HsfService.IsRhiInstalled(dir)
            || (FrameWarpService.IsRhiInstalled(dir) && !File.Exists(Path.Combine(dir, "RDR2.exe")));
        ShaderPackService.ExtraGameFiles = dir =>
        {
            var files = new List<(string Rel, string Source)>(uplift.ShaderFilesFor(dir));
            foreach (var f in hsf.ShaderFilesFor(dir).Concat(UrtiService.ShaderFilesFor(dir)).Concat(FrameWarpService.ShaderFilesFor(dir))
                         .Concat(FeederShaders.ShaderFilesFor(dir)).Concat(CrcgiService.ShaderFilesFor(dir))
                         .Concat(NrNexusService.ShaderFilesFor(dir)))
                if (!files.Any(x => x.Rel.Equals(f.Rel, StringComparison.OrdinalIgnoreCase))) files.Add(f); // LaunchPad: once
            return files;
        };
    }

    /// <summary>
    /// Dev only (unlock.txt): a language code in %LocalAppData%\RHI\dev_language.txt (e.g. "qps", "de") is used instead of
    /// the saved one for every start while the file exists, without changing the setting. For screenshots of a
    /// translation (docs/localization-plan.md, "Testing layouts"); delete the file to go back.
    /// </summary>
    private static string? DevLanguageOverride()
    {
        if (!DevUnlockService.IsUnlocked) return null;
        var path = RhiPaths.Combine("dev_language.txt");
        try
        {
            if (!File.Exists(path)) return null;
            var code = File.ReadAllText(path).Trim();
            if (code.Length == 0) return null;
            CrashReporter.Log($"[App.DevLanguageOverride] Using '{code}' from dev_language.txt (setting unchanged)");
            return code;
        }
        catch (IOException ex) { CrashReporter.Log($"[App.DevLanguageOverride] {ex.Message}"); return null; }
        catch (UnauthorizedAccessException ex) { CrashReporter.Log($"[App.DevLanguageOverride] {ex.Message}"); return null; }
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        // Single-instance check: if another instance is already running,
        // forward the addon file path and exit immediately.
        var cmdArgs = Environment.GetCommandLineArgs();
        string? addonArg = cmdArgs.Length > 1 && PendingOpenHandOff.IsAddonArg(cmdArgs[1]) ? cmdArgs[1] : null;

        // Handle --nxm argument (from nxm:// protocol handler, dev-unlocked only)
        string? nxmArg = null;
        if (FeatureFlags.NexusMods)
        {
            // Protocol handler sends: RHI.exe --nxm "nxm://..."
            var nxmIdx = Array.IndexOf(cmdArgs, "--nxm");
            if (nxmIdx >= 0 && nxmIdx < cmdArgs.Length - 1)
                nxmArg = cmdArgs[nxmIdx + 1];
            // Some OS protocol registrations pass the URL as the only extra arg directly
            else if (cmdArgs.Length > 1 && cmdArgs[1].StartsWith("nxm://", StringComparison.OrdinalIgnoreCase))
                nxmArg = cmdArgs[1];
        }

        // Handle --launch argument (from jump list or command line)
        var launchIdx = Array.IndexOf(cmdArgs, "--launch");
        string? launchGameArg = null;
        if (launchIdx >= 0 && launchIdx < cmdArgs.Length - 1)
            launchGameArg = cmdArgs[launchIdx + 1];

        // Handle --minimized argument (start minimized to tray)
        var startMinimized = cmdArgs.Contains("--minimized");

        // --display-mode "<mode>" [--game "<name>"]: a command for scripts. Hands the switch to the running RHI
        // (starting it if needed), exits with a code, and never becomes RHI itself (DisplayModeCommand.cs).
        if (DisplayModeCommand.IsRequested(cmdArgs))
        {
            int exitCode = await DisplayModeCommand.RunAsync(cmdArgs, startMinimized).ConfigureAwait(false);
            // Only 10 session logs are kept, so a script running this often would push out RHI's own logs.
            // The running RHI's log records each request and its answer.
            CrashReporter.Shutdown();
            try { File.Delete(CrashReporter.CurrentSessionLogPath); } catch (Exception) { /* Safe to ignore: deleting this command's session log right before exit; logging here would recreate the file. */ }
            Environment.Exit(exitCode);
            return;
        }

        bool startupComplete = false;
        try
        {
            await LaunchInteractiveAsync(cmdArgs, addonArg, nxmArg, launchGameArg, startMinimized, () => startupComplete = true);
        }
        catch (Exception ex) when (!startupComplete)
        {
            // UnhandledException sets e.Handled = true; without exiting here, the mutex stays held with no UI or pipe listener.
            try { SingleInstanceService.Stop(); }
            catch (Exception stopEx) { System.Diagnostics.Debug.WriteLine($"[App.OnLaunched] SingleInstanceService.Stop failed — {stopEx.Message}"); }
            try { TrayIconService.Dispose(); }
            catch (Exception trayEx) { System.Diagnostics.Debug.WriteLine($"[App.OnLaunched] TrayIconService.Dispose failed — {trayEx.Message}"); }
            try
            {
                CrashReporter.LogSync($"[App.OnLaunched] Fatal startup error — {ex.GetType().Name}: {ex.Message}");
                CrashReporter.WriteCrashReport("App.OnLaunched", ex, isTerminating: true,
                    note: "Fatal exception before startup completed; releasing single-instance mutex and exiting.");
                CrashReporter.Shutdown();
            }
            catch (Exception logEx) { System.Diagnostics.Debug.WriteLine($"[App.OnLaunched] Crash reporting failed — {logEx.Message}"); }
            Program.ShowStartupError(ex);
            Environment.Exit(1);
        }
    }

    private async Task LaunchInteractiveAsync(
        string[] cmdArgs,
        string? addonArg,
        string? nxmArg,
        string? launchGameArg,
        bool startMinimized,
        Action markStartupComplete)
    {
        // Also check for signal file (used when Admin Mode relaunches via scheduled task).
        // When launched unelevated from a protected self-contained folder (e.g. Program Files\RHI\Data),
        // Program.TryRelaunchViaAdminTaskEarly writes hand-off files to AppDataDir instead.
        foreach (var minimizedSignalPath in GetHandOffPaths("rhi_start_minimized"))
        {
            if (File.Exists(minimizedSignalPath))
            {
                startMinimized = true;
                try { File.Delete(minimizedSignalPath); } catch (Exception ex) { CrashReporter.Log($"[App.OnLaunched] Failed to delete start-minimized signal file — {ex.Message}"); }
            }
        }

        // A game to launch handed over by the non-elevated instance (Admin Mode relaunch below):
        // schtasks /Run can't pass arguments, so a desktop shortcut's --launch arrives this way
        foreach (var pendingLaunchPath in GetHandOffPaths("rhi_pending_launch"))
        {
            if (!File.Exists(pendingLaunchPath)) continue;
            try
            {
                var lines = File.ReadAllLines(pendingLaunchPath);
                File.Delete(pendingLaunchPath);
                // Only a fresh hand-off counts, so a leftover file can't launch a game later
                if (launchGameArg == null && lines.Length >= 2
                    && DateTime.TryParse(lines[0], null, System.Globalization.DateTimeStyles.RoundtripKind, out var written)
                    && DateTime.UtcNow - written.ToUniversalTime() < TimeSpan.FromMinutes(2)
                    && !string.IsNullOrWhiteSpace(lines[1]))
                {
                    launchGameArg = lines[1].Trim();
                    CrashReporter.Log($"[App.OnLaunched] Launch request handed over from the non-elevated instance: '{launchGameArg}'");
                }
            }
            catch (IOException ex) { CrashReporter.Log($"[App.OnLaunched] Couldn't read the pending launch file — {ex.Message}"); }
            catch (UnauthorizedAccessException ex) { CrashReporter.Log($"[App.OnLaunched] Couldn't read the pending launch file — {ex.Message}"); }
        }

        // The same for a double-clicked add-on file or an nxm:// link
        foreach (var pendingOpenPath in GetHandOffPaths(PendingOpenHandOff.FileName))
        {
            if (PendingOpenHandOff.Take(pendingOpenPath) is not { } target || addonArg != null || nxmArg != null) continue;
            CrashReporter.Log($"[App.OnLaunched] Handed over from the non-elevated instance: '{target}'");
            if (PendingOpenHandOff.IsNxmUrl(target)) nxmArg = target;
            else addonArg = target;
        }

        CrashReporter.Log($"[App.OnLaunched] Args: [{string.Join(", ", cmdArgs)}], startMinimized={startMinimized}");
        CrashReporter.Log($"[App.OnLaunched] OS: {System.Environment.OSVersion} | Build: {GetWindowsBuildNumber()}");
        _ = System.Threading.Tasks.Task.Run(() =>
        {
            try
            {
                CrashReporter.Log($"[App.OnLaunched] Windows App SDK build target: 2.5.1 | Runtime: {GetWindowsAppRuntimeVersion()}");
            }
            catch (Exception ex) { CrashReporter.Log($"[App.OnLaunched] Runtime version check failed — {ex.Message}"); }
            try
            {
                var gpuDriver = System.Diagnostics.Process.GetCurrentProcess().Modules
                    .Cast<System.Diagnostics.ProcessModule>()
                    .FirstOrDefault(m => m.ModuleName?.StartsWith("nvwgf2", StringComparison.OrdinalIgnoreCase) == true
                                      || m.ModuleName?.StartsWith("atig", StringComparison.OrdinalIgnoreCase) == true
                                      || m.ModuleName?.StartsWith("atio", StringComparison.OrdinalIgnoreCase) == true);
                if (gpuDriver?.FileName != null)
                {
                    var fi = System.Diagnostics.FileVersionInfo.GetVersionInfo(gpuDriver.FileName);
                    CrashReporter.Log($"[App.OnLaunched] GPU driver: {gpuDriver.ModuleName} v{fi.FileVersion} ({System.IO.File.GetLastWriteTime(gpuDriver.FileName):yyyy-MM-dd})");
                }
            }
            catch (Exception ex) { CrashReporter.Log($"[App.OnLaunched] GPU driver version detection failed — {ex.Message}"); }
        });

        // A restart (language change, MainWindow.RestartRhi): the old RHI is still closing, so wait for it
        // instead of handing over to it
        bool acquired = SingleInstanceService.TryAcquire();
        if (!acquired && cmdArgs.Contains(MainWindow.RestartArg))
        {
            CrashReporter.Log("[App.OnLaunched] Restart: waiting for the previous RHI to close");
            var waitUntil = DateTime.UtcNow.AddSeconds(15);
            while (!acquired && DateTime.UtcNow < waitUntil)
            {
                await Task.Delay(250);
                acquired = SingleInstanceService.TryAcquire();
            }
        }
        if (!acquired)
        {
            // Another instance is running — forward the file or launch command and exit
            if (launchGameArg != null)
                SingleInstanceService.SendToRunningInstance($"--launch:{launchGameArg}");
            else if (nxmArg != null)
                SingleInstanceService.SendToRunningInstance($"nxm:{nxmArg}");
            else if (addonArg != null)
                SingleInstanceService.SendToRunningInstance(addonArg);
            else
                SingleInstanceService.SendToRunningInstance("--activate");
            try { File.Delete(CrashReporter.CurrentSessionLogPath); } catch (Exception) { /* Safe to ignore: deleting this instance's session log right before exit; logging here would recreate the file. */ }
            Environment.Exit(0);
            return;
        }

        // Only the owning instance may migrate shared application data.
        DataLocationMigrationService.RunDeferredCleanup(RhiPaths.DataDir);
        MigrateLegacyAppData();
        DownloadsMigrationService.RunOnce();

        // UI language, before any window or notice text is built (Services/Localization.cs)
        Localization.Use(Localization.Resolve(DevLanguageOverride() ?? SettingsFile.Snapshot().GetValueOrDefault("UiLanguage")));
        var restartFile = RhiPaths.Combine(RestartToSettingsFile);
        if (File.Exists(restartFile))
        {
            try
            {
                var written = File.ReadAllText(restartFile).Trim();
                File.Delete(restartFile);
                // Only a fresh hand-off counts (a leftover file mustn't open Settings days later)
                _openSettingsAfterRestart = DateTime.TryParse(written, null, System.Globalization.DateTimeStyles.RoundtripKind, out var at)
                    && DateTime.UtcNow - at.ToUniversalTime() < TimeSpan.FromMinutes(2);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                CrashReporter.Log($"[App.OnLaunched] Couldn't read the restart file — {ex.Message}");
            }
        }

        // Store pending launch for after window initializes
        _pendingLaunchGame = launchGameArg;
        // Set minimized flag BEFORE creating the window so the constructor can read it
        _startMinimized = startMinimized;

        // ── Admin Mode: if the scheduled task exists and we're not elevated, relaunch via task ──
        var adminTask = IsRunningAsAdmin() ? (Registered: false, Command: null) : await QueryAdminTaskAsync();
        bool taskMatchesExe = false;
        try
        {
            taskMatchesExe = adminTask.Command != null && Environment.ProcessPath != null
                && string.Equals(Path.GetFullPath(adminTask.Command), Path.GetFullPath(Environment.ProcessPath), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            CrashReporter.Log($"[App.OnLaunched] Admin Mode task path unreadable — {ex.Message}");
        }
        if (adminTask.Registered && !taskMatchesExe)
        {
            // Running the task would start a missing or different exe and this copy would exit: nothing would open
            CrashReporter.Log($"[App.OnLaunched] Admin Mode task starts '{adminTask.Command ?? "(unreadable)"}', not '{Environment.ProcessPath}' — starting without admin rights");
            StartupNotice = "Admin Mode isn't set up for this copy of RHI (it was set up for another location). Turn Admin Mode off and on again in Settings › General.";
        }
        else if (adminTask.Registered)
        {
            try
            {
                CrashReporter.Log("[App.OnLaunched] Admin Mode enabled but not elevated — relaunching via scheduled task");

                // Pass minimized flag via signal file (schtasks /Run doesn't support extra args)
                if (startMinimized)
                {
                    var signalDir = RhiPaths.DataDir;
                    Directory.CreateDirectory(signalDir);
                    File.WriteAllText(Path.Combine(signalDir, "rhi_start_minimized"), "");
                }
                // A restart after a language change: the elevated copy opens Settings
                if (_openSettingsAfterRestart)
                {
                    var signalDir = RhiPaths.DataDir;
                    Directory.CreateDirectory(signalDir);
                    File.WriteAllText(Path.Combine(signalDir, RestartToSettingsFile), DateTime.UtcNow.ToString("O"));
                }
                // Same for a desktop shortcut / jump list launch: hand the game over to the elevated instance
                if (launchGameArg != null)
                {
                    var signalDir = RhiPaths.DataDir;
                    Directory.CreateDirectory(signalDir);
                    File.WriteAllLines(Path.Combine(signalDir, "rhi_pending_launch"),
                        new[] { DateTime.UtcNow.ToString("O"), launchGameArg });
                }
                // And for a double-clicked add-on file or an nxm:// link
                if ((addonArg ?? nxmArg) is { } pendingOpen)
                    PendingOpenHandOff.Write(RhiPaths.DataDir, pendingOpen);

                var psi = new System.Diagnostics.ProcessStartInfo("schtasks.exe", "/Run /TN \"RHI Admin Mode\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                // Release ownership before starting the replacement or it can mistake
                // this exiting process for an active instance and exit itself.
                SingleInstanceService.Stop();
                System.Diagnostics.Process.Start(psi);
                // Exit only once the elevated copy is up; otherwise carry on here, so RHI still opens
                if (await WaitForElevatedInstanceAsync(TimeSpan.FromSeconds(8)))
                {
                    try { File.Delete(CrashReporter.CurrentSessionLogPath); } catch (Exception) { /* Safe to ignore: deleting this instance's session log right before exit; logging here would recreate the file. */ }
                    Environment.Exit(0);
                    return;
                }
                CrashReporter.Log("[App.OnLaunched] The Admin Mode task didn't start RHI within 8 s — continuing without admin rights");
                StartupNotice = "Admin Mode couldn't start RHI as administrator, so it's running without admin rights. Turn Admin Mode off and on again in Settings › General.";
                // Clear the hand-off files the elevated copy would have read
                foreach (var f in new[] { "rhi_start_minimized", "rhi_pending_launch", PendingOpenHandOff.FileName, RestartToSettingsFile })
                {
                    try { File.Delete(RhiPaths.Combine(f)); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { CrashReporter.Log($"[App.OnLaunched] Couldn't delete '{f}' — {ex.Message}"); }
                }
                if (!SingleInstanceService.TryAcquire())
                {
                    // The elevated copy arrived after all: hand over to it
                    SingleInstanceService.SendToRunningInstance("--activate");
                    Environment.Exit(0);
                    return;
                }
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[App.OnLaunched] Admin Mode relaunch failed — continuing non-elevated: {ex.Message}");
                if (!SingleInstanceService.TryAcquire())
                {
                    Exit();
                    return;
                }
            }
        }

        // A restore chosen in Settings › Backup and restore: applied before anything reads RHI's data
        bool restoredFromBackup = await BackupRestoreHelper.ApplyStagedRestoreAsync();
        if (restoredFromBackup)
        {
            SettingsFile.InvalidateSnapshot();
            CrashReporter.Log("[App.OnLaunched] Restored RHI's data from a backup (install review follows the first scan)");
        }

        // Before anything loads them: saved Game Pass paths → the game's real folder (see XboxPaths).
        // After the Admin Mode relaunch, so it runs (and logs) in the instance that stays open.
        XboxPaths.MigrateSavedPaths(RhiPaths.DataDir,
            force: restoredFromBackup);
        StaleRecords.CleanAll();

        CrashReporter.Log("[App.OnLaunched] Creating MainWindow");
        // api_cache.json is only needed by PE scanning in Phase 2 — load it off the UI thread
        _ = Task.Run(GraphicsApiDetector.EnsureCacheLoaded);
        // game_api_cache.json is needed in Phase 1 before reading _gameApiCache (awaited in LoadCacheAndBuildCardsAsync)
        GameApiCacheReadyTask = Task.Run(MainViewModel.LoadGameApiCache);

        // Validate and apply any stored GitHub OAuth token concurrently while MainWindow is created and shown.
        // Background startup GitHub fetches await GitHubTokenReadyTask so they still never race into a 401 storm,
        // without blocking window creation/activation on a live HTTPS roundtrip (up to 4s).
        GitHubTokenReadyTask = ApplyStoredGitHubTokenAsync();

        // Check if first-launch setup is needed.
        // Only a missing settings file means a first launch. A corrupt or locked file is an
        // existing user (SettingsFile restores corrupt files from .bak) — showing setup there
        // would overwrite their settings.
        var rawSettings = SettingsFile.Snapshot(out var settingsStatus);
        bool setupDone = rawSettings.Count > 0
            || settingsStatus != SafeJsonFile.LoadStatus.Missing
            || (rawSettings.TryGetValue("FirstLaunchSetupDone", out var fls) && fls == "true");
        if (settingsStatus != SafeJsonFile.LoadStatus.Ok && settingsStatus != SafeJsonFile.LoadStatus.Missing)
            CrashReporter.Log($"[App.OnLaunched] Settings load status: {settingsStatus}");

        if (!setupDone)
        {
            CrashReporter.Log("[App.OnLaunched] First-launch setup not done — showing SetupWindow");
            var setupWindow = new SetupWindow();
            // Restore from a backup: RHI's data (settings included, so the ReShade choice too) comes from the backup
            setupWindow.OnRestore = (backupPath) =>
            {
                RhiPaths.CommitFirstRunChoice(setupWindow.UseLocalData);
                if (!string.IsNullOrEmpty(setupWindow.ValidatedToken))
                    GitHubTokenSetup.SaveToken(Services.GetRequiredService<HttpClient>(), setupWindow.ValidatedToken, setupWindow.ValidatedTokenUser);
                BackupArchive.ApplyData(backupPath, RhiPaths.DataDir);
                SettingsViewModel.UpdateSettingsFile(s =>
                {
                    s["FirstLaunchSetupDone"] = "true";
                    // A language picked on this screen wins over the backup's (it's the user's latest choice)
                    if (setupWindow.ChosenLanguage != null) s["UiLanguage"] = setupWindow.ChosenLanguage;
                }, "App.OnLaunched.SetupRestore");
                // The main window is built next: in the backup's language unless one was picked here
                if (setupWindow.ChosenLanguage == null)
                    Localization.Use(Localization.Resolve(SettingsViewModel.LoadSettingsFile().GetValueOrDefault("UiLanguage")));
                CrashReporter.Log($"[App.OnLaunched] Setup: restored from '{backupPath}' (localData={setupWindow.UseLocalData})");
                StartMainAfterSetup();
            };
            setupWindow.OnComplete = (manageReShade) =>
            {
                RhiPaths.CommitFirstRunChoice(setupWindow.UseLocalData);
                if (!string.IsNullOrEmpty(setupWindow.ValidatedToken))
                    GitHubTokenSetup.SaveToken(Services.GetRequiredService<HttpClient>(), setupWindow.ValidatedToken, setupWindow.ValidatedTokenUser);
                SettingsViewModel.UpdateSettingsFile(s =>
                {
                    s["FirstLaunchSetupDone"] = "true";
                    if (setupWindow.ChosenLanguage != null) s["UiLanguage"] = setupWindow.ChosenLanguage;
                    if (!manageReShade)
                    {
                        s["GlobalSkipRsUpdates"] = "true";
                        s["CacheAllShaders"] = "false";
                        s["GlobalShadersOff"] = "true";
                    }
                }, "App.OnLaunched.SetupComplete");
                CrashReporter.Log($"[App.OnLaunched] Setup complete — manageReShade={manageReShade}, localData={setupWindow.UseLocalData}");
                StartMainAfterSetup();
            };

            void StartMainAfterSetup()
            {
                setupWindow.AppWindow.Hide();
                try
                {
                    _window = Services.GetRequiredService<MainWindow>();
                    if (!startMinimized)
                        _window.Activate();
                    SingleInstanceService.FileReceived += OnFileReceived;
                    SingleInstanceService.RequestReceived = OnRequestReceived;
                    SingleInstanceService.StartListening();
                    if (addonArg != null && _window is MainWindow mwAddon)
                        mwAddon.HandleAddonFileAsync(addonArg).SafeFireAndForget("App.HandleAddonFile");
                    if (nxmArg != null && _window is MainWindow mwNxm)
                        mwNxm.DispatcherQueue.TryEnqueue(() => mwNxm.HandleNxmUrl(nxmArg));
                    setupWindow.Close();
                }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[App.OnLaunched] MainWindow creation failed after setup — {ex.Message}");
                    setupWindow.AppWindow.Show();
                    setupWindow.Activate();
                }
            }
            setupWindow.Activate();
            markStartupComplete();
            return;
        }

        _window = Services.GetRequiredService<MainWindow>();

        if (!startMinimized)
        {
            _window.Activate();
            CrashReporter.Log("[App.OnLaunched] MainWindow activated");
            if (_openSettingsAfterRestart && _window is MainWindow mwRestart)
                mwRestart.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                    () => mwRestart.OpenSettingsSection("General"));
        }
        else
        {
            CrashReporter.Log("[App.OnLaunched] Started minimized to tray");
        }

        // Start listening for file paths from subsequent instances
        SingleInstanceService.FileReceived += OnFileReceived;
        SingleInstanceService.RequestReceived = OnRequestReceived;
        SingleInstanceService.StartListening();
        markStartupComplete();

        // Handle addon file passed on first launch
        if (addonArg != null)
        {
            CrashReporter.Log($"[App.OnLaunched] Addon file passed via command line: {addonArg}");
            if (_window is MainWindow mw)
                mw.HandleAddonFileAsync(addonArg).SafeFireAndForget("App.HandleAddonFile");
        }

        // Handle NXM protocol URL passed on first launch (dev-unlocked only)
        if (nxmArg != null && _window is MainWindow mwNxmFirst)
        {
            CrashReporter.Log($"[App.OnLaunched] NXM URL passed via command line: {nxmArg}");
            mwNxmFirst.DispatcherQueue.TryEnqueue(() => mwNxmFirst.HandleNxmUrl(nxmArg));
        }
    }

    /// <summary>A request from a second instance (--display-mode), answered with one line: "&lt;exit code&gt; TAB &lt;message&gt;".</summary>
    private Task<string> OnRequestReceived(string request)
    {
        var parts = request.Split('\t');
        if (parts.Length < 2 || parts[0] != DisplayModeCommand.RequestName)
            return Task.FromResult($"{DisplayModeCommand.Usage}\tUnknown request.");
        if (_window is not MainWindow mw)
            return Task.FromResult($"{DisplayModeCommand.Failed}\tRHI's window isn't open yet.");
        var mode = parts[1];
        var game = parts.Length > 2 && parts[2].Length > 0 ? parts[2] : null;
        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool queued = mw.DispatcherQueue.TryEnqueue(async () =>
        {
            try { tcs.TrySetResult(await mw.RunDisplayModeCommandAsync(mode, game)); }
            catch (Exception ex)
            {
                CrashReporter.Log($"[App.OnRequestReceived] Display mode command failed — {ex.Message}");
                tcs.TrySetResult($"{DisplayModeCommand.Failed}\tSwitching failed: {ex.Message}");
            }
        });
        return queued ? tcs.Task : Task.FromResult($"{DisplayModeCommand.Failed}\tRHI is closing.");
    }

    private void OnFileReceived(string path)
    {
        if (path == "--activate")
        {
            if (_window is MainWindow mw0)
                mw0.DispatcherQueue.TryEnqueue(() => mw0.BringToFront());
            return;
        }
        if (path.StartsWith("--launch:"))
        {
            var gameName = path.Substring("--launch:".Length);
            if (_window is MainWindow mw)
                mw.DispatcherQueue.TryEnqueue(() =>
                {
                    mw.BringToFront();
                    mw.LaunchByNameWhenLoaded(gameName);
                });
            return;
        }
        // NXM protocol URL forwarded from a second instance (dev-unlocked only)
        if (path.StartsWith("nxm:", StringComparison.OrdinalIgnoreCase))
        {
            if (_window is MainWindow mwNxm)
                mwNxm.DispatcherQueue.TryEnqueue(() => mwNxm.HandleNxmUrl(path));
            return;
        }
        // Everything else must be an add-on file; the user still picks the game and confirms
        if (Path.GetExtension(path).ToLowerInvariant() is not (".addon64" or ".addon32")
            || !Path.IsPathFullyQualified(path) || !File.Exists(path))
        {
            CrashReporter.Log("[App.OnFileReceived] Ignored a message that isn't an add-on file");
            return;
        }
        if (_window is MainWindow mw2)
            mw2.DispatcherQueue.TryEnqueue(() => mw2.HandleAddonFileAsync(path).SafeFireAndForget("App.HandleAddonFile"));
    }

    /// <summary>
    /// Migrates legacy %LocalAppData% folders to %LocalAppData%\RHI.
    /// Handles the original RenoDXCommander folder and the UPST folder.
    /// Copies all contents then deletes the old folder. Runs once per legacy folder.
    /// </summary>
    private static void MigrateLegacyAppData()
    {
        if (RhiPaths.IsLocalMode) return;
        try
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var newDir = Path.Combine(localAppData, "RHI");

            // Migrate from RenoDXCommander (oldest) first, then UPST
            foreach (var legacyName in new[] { "RenoDXCommander", "UPST" })
            {
                var legacyDir = Path.Combine(localAppData, legacyName);
                if (!Directory.Exists(legacyDir))
                    continue;

                CrashReporter.Log($"[App.MigrateLegacyAppData] Migrating {legacyDir} → {newDir}");
                CopyDirectoryRecursive(legacyDir, newDir);
                Directory.Delete(legacyDir, recursive: true);
                CrashReporter.Log($"[App.MigrateLegacyAppData] Migration from {legacyName} complete");
            }
        }
        catch (Exception ex)
        {
            // Migration failure is non-fatal — the app will recreate files as needed
            CrashReporter.Log($"[App.MigrateLegacyAppData] Migration failed — {ex.Message}");
        }
    }

    private static void CopyDirectoryRecursive(string sourceDir, string destDir)
    {
        Directory.CreateDirectory(destDir);

        foreach (var file in Directory.GetFiles(sourceDir))
        {
            var destFile = Path.Combine(destDir, Path.GetFileName(file));
            // Don't overwrite if the new folder already has the file (e.g. partial previous migration)
            if (!File.Exists(destFile))
                File.Copy(file, destFile);
        }

        foreach (var dir in Directory.GetDirectories(sourceDir))
        {
            CopyDirectoryRecursive(dir, Path.Combine(destDir, Path.GetFileName(dir)));
        }
    }

    internal static bool IsRunningAsAdmin()
    {
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        var principal = new System.Security.Principal.WindowsPrincipal(identity);
        return principal.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
    }

    /// <summary>
    /// If a GitHub OAuth token is stored in settings (and no file-based token takes priority),
    /// apply it to DevUnlockService and the shared HttpClient so all API calls benefit from
    /// the higher rate limit (5,000/hr instead of 60/hr) right from startup.
    /// </summary>
    private async Task ApplyStoredGitHubTokenAsync()
    {
        try
        {
            // If a file-based token already exists (github_api.txt or unlock.txt), it takes priority
            // and was already applied during HttpClient construction — nothing to do.
            if (!string.IsNullOrEmpty(DevUnlockService.GitHubApiToken)) return;

            var settings = SettingsFile.Snapshot();
            if (!settings.TryGetValue("GitHubOAuthToken", out var token) || string.IsNullOrEmpty(token)) return;

            var http = Services.GetRequiredService<HttpClient>();

            // Validate BEFORE applying — a bad token causes 401 storms on all startup requests.
            // Use a 4s timeout so slow connections don't stall startup badly.
            // On network failure, fall through and apply anyway (token may still be valid, just unreachable).
            bool tokenValid = true;
            try
            {
                using var valCts = new CancellationTokenSource(TimeSpan.FromSeconds(4));
                var req = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, "https://api.github.com/user");
                req.Headers.TryAddWithoutValidation("Authorization", $"Bearer {token}");
                req.Headers.TryAddWithoutValidation("User-Agent", "RHI");
                using var resp = await http.SendAsync(req, System.Net.Http.HttpCompletionOption.ResponseHeadersRead, valCts.Token);
                if (resp.StatusCode == System.Net.HttpStatusCode.Unauthorized)
                {
                    tokenValid = false;
                    CrashReporter.Log("[App.ApplyStoredGitHubToken] Token is expired or revoked (401) — clearing from settings");
                    SettingsViewModel.UpdateSettingsFile(s =>
                    {
                        s.Remove("GitHubOAuthToken");
                        s.Remove("GitHubUsername");
                    }, "App.ApplyStoredGitHubToken");
                    // Flag for the window to show a re-auth notice once it opens
                    _gitHubTokenExpiredOnStartup = true;
                }
            }
            catch (Exception valEx)
            {
                // Network error — optimistically apply the token; may work once online
                CrashReporter.Log($"[App.ApplyStoredGitHubToken] Token validation failed (network?) — applying anyway — {valEx.Message}");
            }

            if (!tokenValid) return;

            DevUnlockService.UpdateToken(token);
            GitHubAuthService.ApplyTokenToHttpClient(http, token);
            CrashReporter.Log("[App.ApplyStoredGitHubToken] GitHub OAuth token validated and applied from settings");
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[App.ApplyStoredGitHubToken] Failed — {ex.Message}");
        }
    }

    /// <summary>Set when the stored OAuth token was found to be expired/revoked at startup.</summary>
    internal static bool _gitHubTokenExpiredOnStartup;

    /// <summary>Completes once startup GitHub OAuth token validation finishes (or immediately if none stored).</summary>
    internal static Task GitHubTokenReadyTask { get; private set; } = Task.CompletedTask;

    /// <summary>Completes once startup game_api_cache.json load finishes (awaited before Phase 1 reads _gameApiCache).</summary>
    internal static Task GameApiCacheReadyTask { get; private set; } = Task.CompletedTask;

    internal static string GetWindowsBuildNumber()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            var build = key?.GetValue("CurrentBuild")?.ToString() ?? "?";
            var ubr = key?.GetValue("UBR")?.ToString() ?? "0";
            return $"{System.Environment.OSVersion.Version.Major}.{System.Environment.OSVersion.Version.Minor}.{build}.{ubr}";
        }
        catch { return System.Environment.OSVersion.Version.ToString(); }
    }

    internal static string GetWindowsAppRuntimeVersion()    {
        try
        {
            var windowsApps = @"C:\Program Files\WindowsApps";
            if (!System.IO.Directory.Exists(windowsApps)) return "unknown";
            var dirs = System.IO.Directory.GetDirectories(windowsApps, "Microsoft.WindowsAppRuntime.*_x64__*");
            Version? best = null;
            string bestStr = "";
            foreach (var dir in dirs)
            {
                var folderName = System.IO.Path.GetFileName(dir);
                // Skip experimental/preview builds
                if (folderName.Contains("experimental", StringComparison.OrdinalIgnoreCase) ||
                    folderName.Contains("preview", StringComparison.OrdinalIgnoreCase)) continue;
                var parts = folderName.Split('_');
                if (parts.Length >= 2 && Version.TryParse(parts[1], out var v) && (best == null || v > best))
                {
                    best = v;
                    bestStr = parts[1];
                    if (bestStr.EndsWith(".0")) bestStr = bestStr[..^2];
                }
            }
            return bestStr.Length > 0 ? bestStr : "unknown";
        }
        catch (Exception ex) { return $"error: {ex.Message}"; }
    }

    /// <summary>
    /// Fast in-process Task Scheduler COM lookup for a root-folder task (~10-30 ms vs ~1000 ms for schtasks.exe).
    /// Returns null if COM is unavailable so callers can fall back to schtasks.exe.
    /// </summary>
    internal static (bool Registered, string? Command)? QueryScheduledTaskViaCom(string taskName)
    {
        object? serviceObj = null;
        try
        {
            var comType = Type.GetTypeFromProgID("Schedule.Service");
            if (comType == null) return null;
            serviceObj = Activator.CreateInstance(comType);
            if (serviceObj == null) return null;
            dynamic service = serviceObj;
            service.Connect();
            dynamic rootFolder = service.GetFolder("\\");
            dynamic task = rootFolder.GetTask(taskName);
            string xml = task.Xml;
            var m = System.Text.RegularExpressions.Regex.Match(xml, @"<Command>\s*(.*?)\s*</Command>", System.Text.RegularExpressions.RegexOptions.Singleline);
            var command = m.Success
                ? Environment.ExpandEnvironmentVariables(System.Net.WebUtility.HtmlDecode(m.Groups[1].Value).Trim().Trim('"'))
                : null;
            return (true, command);
        }
        catch (FileNotFoundException)
        {
            // ERROR_FILE_NOT_FOUND (0x80070002): task does not exist
            return (false, null);
        }
        catch (System.Runtime.InteropServices.COMException ex) when (ex.HResult == unchecked((int)0x80070002) || ex.HResult == unchecked((int)0x80070003))
        {
            return (false, null);
        }
        catch (Exception)
        {
            return null;
        }
        finally
        {
            if (serviceObj != null && System.Runtime.InteropServices.Marshal.IsComObject(serviceObj))
                System.Runtime.InteropServices.Marshal.ReleaseComObject(serviceObj);
        }
    }

    /// <summary>Fast check whether the "RHI Admin Mode" scheduled task exists.</summary>
    internal static async Task<bool> IsAdminTaskRegisteredFastAsync()
    {
        var result = await QueryAdminTaskAsync();
        return result.Registered;
    }

    /// <summary>
    /// Whether the "RHI Admin Mode" task exists and the exe it starts (its &lt;Command&gt;, quotes removed;
    /// null when it couldn't be read). The task keeps a fixed path: a reinstall elsewhere, the portable copy,
    /// or a task made when the exe was RenoDXCommander.exe leaves it starting nothing (issue #147).
    /// </summary>
    internal static async Task<(bool Registered, string? Command)> QueryAdminTaskAsync()
    {
        var comResult = await Task.Run(() => QueryScheduledTaskViaCom("RHI Admin Mode"));
        if (comResult.HasValue)
            return comResult.Value;

        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo("schtasks.exe", "/Query /TN \"RHI Admin Mode\" /XML")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
            };
            using var proc = System.Diagnostics.Process.Start(psi)!;
            var outputTask = proc.StandardOutput.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try { await proc.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException)
            {
                try { proc.Kill(); } catch (Exception ex) { CrashReporter.Log($"[App.QueryAdminTaskAsync] Failed to kill timed-out schtasks process — {ex.Message}"); }
                CrashReporter.Log("[App] Admin task query timed out — continuing normal startup");
                return (false, null);
            }
            if (proc.ExitCode != 0) return (false, null);
            var xml = await outputTask;
            var m = System.Text.RegularExpressions.Regex.Match(xml, @"<Command>\s*(.*?)\s*</Command>", System.Text.RegularExpressions.RegexOptions.Singleline);
            var command = m.Success
                ? Environment.ExpandEnvironmentVariables(System.Net.WebUtility.HtmlDecode(m.Groups[1].Value).Trim().Trim('"'))
                : null;
            return (true, command);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            CrashReporter.Log($"[App.QueryAdminTaskAsync] {ex.Message}");
            return (false, null);
        }
    }

    /// <summary>
    /// After schtasks /Run: true once the elevated copy holds the single-instance mutex (it takes it first thing).
    /// A mutex the elevated copy created can deny this unelevated process access: that still means it's there.
    /// </summary>
    internal static async Task<bool> WaitForElevatedInstanceAsync(TimeSpan limit)
    {
        var until = DateTime.UtcNow + limit;
        while (DateTime.UtcNow < until)
        {
            try
            {
                if (Mutex.TryOpenExisting(SingleInstanceService.MutexName, out var m)) { m.Dispose(); return true; }
            }
            catch (UnauthorizedAccessException) { return true; }
            await Task.Delay(200);
        }
        return false;
    }

    /// <summary>Returns candidate paths for an Admin Mode hand-off file (active DataDir, plus AppDataDir in local mode).</summary>
    private static IEnumerable<string> GetHandOffPaths(string fileName)
    {
        var primary = RhiPaths.Combine(fileName);
        yield return primary;
        if (RhiPaths.IsLocalMode)
        {
            var fallback = Path.Combine(RhiPaths.AppDataDir, fileName);
            if (!string.Equals(primary, fallback, StringComparison.OrdinalIgnoreCase))
                yield return fallback;
        }
    }

    /// <summary>Shown in the status bar once the window is up (set when Admin Mode couldn't start RHI elevated).</summary>
    internal static string? StartupNotice { get; private set; }
}
