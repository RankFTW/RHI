using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Channels;

namespace RenoDXCommander.Services;

/// <summary>
/// Captures unhandled exceptions and operational log entries, writing structured
/// crash reports to %LocalAppData%\RHI\logs\.
///
/// Call CrashReporter.Log() at key points throughout the app so each crash file
/// contains a breadcrumb trail of what was happening before the crash.
/// </summary>
public static class CrashReporter
{
    // ── Config ────────────────────────────────────────────────────────────────────

    /// <summary>"2.9.5", "2.9.5.1" or "2.9.5 beta 1" (see AppVersionInfo).</summary>
    public static string AppVersion => AppVersionInfo.Display;

    // RHI_LOG_DIR is set only by the test project, so test runs don't add session logs to the real folder
    // (each one pushed a real log out of the 10 kept). The app never sets it.
    private static string LogDir =>
        Environment.GetEnvironmentVariable("RHI_LOG_DIR") is { Length: > 0 } overrideDir
            ? overrideDir
            : RhiPaths.Combine("logs");

    private static bool _diskLoggingActive;

    /// <summary>Maximum number of crash/error log files kept on disk.</summary>
    private const int MaxLogFiles = 10;

    /// <summary>Maximum breadcrumb entries kept in the in-memory ring buffer.</summary>
    private const int MaxBreadcrumbs = 300;

    // ── Verbose (continuous) logging ──────────────────────────────────────────────

    private static volatile bool _verboseLogging;
    private static readonly object _verboseLogLock = new();

    /// <summary>Channel for async log writes. Bounded at 5000 entries — oldest dropped on overflow
    /// so a log flood (e.g. during a freeze) can't exhaust memory or take the process down.</summary>
    private static readonly Channel<string> _logChannel = Channel.CreateBounded<string>(
        new BoundedChannelOptions(5000)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.DropOldest,
        },
        _ => Interlocked.Increment(ref _droppedEntries));

    /// <summary>Entries dropped because the channel was full; reported in the log once writing catches up.</summary>
    private static int _droppedEntries;

    /// <summary>Background task that drains the log channel and writes to disk.</summary>
    private static Task? _drainTask;

    /// <summary>Session log file path, created fresh each time the app starts.</summary>
    private static string SessionLogPath = string.Empty;

    /// <summary>Gets the current session log file path (for cleanup on early exit).</summary>
    public static string CurrentSessionLogPath => SessionLogPath;

    /// <summary>Maximum number of session log files kept on disk.</summary>
    private const int MaxSessionLogs = 10;

    /// <summary>Maximum session log file size before rolling to a new file (20 MB).</summary>
    private const long MaxSessionLogBytes = 20 * 1024 * 1024;

    private static long _sessionLogBytes = 0; // approximate bytes written to current file

    static CrashReporter()
    {
        // On a brand-new install, wait until SetupWindow commits the user's data-location choice
        // so choosing "Installation folder" leaves zero files in %LocalAppData%\RHI.
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RHI_LOG_DIR")) && RhiPaths.IsFreshInstall)
            return;
        ActivateDiskLogging();
    }

    /// <summary>
    /// Creates the session log file in the active <see cref="LogDir"/> and starts the async drain task.
    /// Idempotent; called automatically at startup except on fresh installs where SetupWindow calls it
    /// via <see cref="RhiPaths.CommitFirstRunChoice"/>.
    /// </summary>
    public static void ActivateDiskLogging()
    {
        lock (_verboseLogLock)
        {
            if (_diskLoggingActive) return;
            _diskLoggingActive = true;
        }
        try
        {
            var dir = LogDir;
            Directory.CreateDirectory(dir);
            PruneSessionLogs();
            var timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
            // Never reuse an existing file: with Admin Mode the non-elevated copy and the elevated one it
            // starts usually share the same second, and the first deletes "its" log when it exits.
            var basePath = Path.Combine(dir, $"session_{timestamp}");
            var path = basePath + ".txt";
            for (int n = 2; n < 50; n++)
            {
                try
                {
                    using (new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read)) { }
                    break;
                }
                catch (IOException) { path = $"{basePath}_{n}.txt"; } // another RHI process has that name
            }
            SessionLogPath = path;
            File.WriteAllText(SessionLogPath,
                $"═══ RHI v{AppVersion} — Session started {DateTime.Now:yyyy-MM-dd HH:mm:ss} ═══{Environment.NewLine}",
                Encoding.UTF8);

            // Start the background drain task for async log writes
            _drainTask = Task.Run(DrainLogChannelAsync);
        }
        catch { SessionLogPath = Path.Combine(LogDir, "session_fallback.txt"); }
    }

    /// <summary>
    /// Background task that reads from the log channel and writes entries to disk.
    /// </summary>
    private static async Task DrainLogChannelAsync()
    {
        try
        {
            // Write everything that's queued in one file append instead of opening the file per line.
            var batch = new StringBuilder();
            while (await _logChannel.Reader.WaitToReadAsync().ConfigureAwait(false))
            {
                batch.Clear();
                var dropped = Interlocked.Exchange(ref _droppedEntries, 0);
                if (dropped > 0)
                    batch.Append($"[{DateTime.Now:HH:mm:ss.fff}] [CrashReporter] {dropped} log line(s) dropped (queue full)").Append(Environment.NewLine);
                while (batch.Length < 256 * 1024 && _logChannel.Reader.TryRead(out var entry))
                    batch.Append(entry).Append(Environment.NewLine);
                if (batch.Length == 0) continue;

                try
                {
                    lock (_verboseLogLock)
                    {
                        // Roll to a new file when the current one exceeds 20 MB.
                        // Prevents unbounded growth during long freezes.
                        var text = batch.ToString();
                        var bytes = Encoding.UTF8.GetByteCount(text);
                        if (_sessionLogBytes + bytes > MaxSessionLogBytes)
                        {
                            var timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
                            SessionLogPath = Path.Combine(LogDir, $"session_{timestamp}.txt");
                            File.WriteAllText(SessionLogPath,
                                $"═══ RHI v{AppVersion} — Log rolled at {DateTime.Now:yyyy-MM-dd HH:mm:ss} ═══{Environment.NewLine}",
                                Encoding.UTF8);
                            _sessionLogBytes = 0;
                            PruneSessionLogs();
                        }
                        File.AppendAllText(SessionLogPath, text, Encoding.UTF8);
                        _sessionLogBytes += bytes;
                    }
                }
                catch { /* Never let logging crash the app */ }
            }
        }
        catch { /* Channel completed or disposed */ }
    }

    /// <summary>
    /// Flush remaining log entries and complete the channel. Call on app shutdown.
    /// </summary>
    public static void Shutdown()
    {
        try
        {
            _logChannel.Writer.TryComplete();
            _drainTask?.Wait(TimeSpan.FromSeconds(2)); // Give it time to flush
        }
        catch (Exception ex)
        {
            // The log is closing, so it can't record this; shutdown must not fail over a lost flush.
            System.Diagnostics.Debug.WriteLine($"[CrashReporter.Shutdown] Log flush failed — {ex.Message}");
        }
    }

    /// <summary>
    /// When true, additional verbose detail may be included in log entries.
    /// Session logging is always active regardless of this setting.
    /// </summary>
    public static bool VerboseLogging
    {
        get => _verboseLogging;
        set
        {
            _verboseLogging = value;
            if (value)
                Log("Verbose logging enabled");
        }
    }

    // ── Breadcrumb ring buffer ────────────────────────────────────────────────────

    private static readonly ConcurrentQueue<string> _breadcrumbs = new();

    /// <summary>Raised on the calling thread whenever <see cref="Log"/> records a new entry (used by the in-app Console).</summary>
    public static event Action<string>? LogAdded;

    /// <summary>Snapshot of the most recent in-memory log entries (up to <see cref="MaxBreadcrumbs"/>).</summary>
    public static string[] GetRecentLogs() => _breadcrumbs.ToArray();

    // ── UIAction ring buffer — fed only by SetLastUiAction ───────────────────────
    // Kept separate from the main breadcrumb buffer so diagnostic output can never
    // be read back into a later diagnostic (the feedback loop that caused the 1.7 GB log).
    private const int MaxUiActions = 20;
    private static readonly ConcurrentQueue<string> _uiActionRing = new();

    // ── Dispatcher enqueue ring buffer ────────────────────────────────────────────
    // Records every TryEnqueue call: priority, calling thread name/id, timestamp, label.
    // Dumped in the freeze block alongside UIAction history.
    // Format: "[HH:mm:ss.fff] [Enqueue|CallbackStart|CallbackEnd] priority thread label"
    private const int MaxEnqueueActions = 50;
    private static readonly ConcurrentQueue<string> _enqueueRing = new();

    internal static void RecordEnqueueAction(string timestampedEntry)
    {
        _enqueueRing.Enqueue(timestampedEntry);
        while (_enqueueRing.Count > MaxEnqueueActions)
            _enqueueRing.TryDequeue(out _);
    }

    public static List<string> GetRecentEnqueueActions(int count)
    {
        var all = _enqueueRing.ToArray();
        var result = new List<string>(Math.Min(count, all.Length));
        int start = Math.Max(0, all.Length - count);
        for (int i = start; i < all.Length; i++)
            result.Add(all[i]);
        return result;
    }

    internal static void RecordUiAction(string timestampedEntry)
    {
        _uiActionRing.Enqueue(timestampedEntry);
        while (_uiActionRing.Count > MaxUiActions)
            _uiActionRing.TryDequeue(out _);
    }

    /// <summary>
    /// Returns the last <paramref name="count"/> UI action entries from the dedicated
    /// UIAction ring buffer. This buffer is written only by <c>SetLastUiAction</c> and
    /// never contains diagnostic output, so it cannot feed back into itself.
    /// Summary lines are capped at 4 KB to prevent unbounded growth even if this changes.
    /// </summary>
    public static List<string> GetRecentUiActions(int count)
    {
        var all = _uiActionRing.ToArray();
        var result = new List<string>(Math.Min(count, all.Length));
        int start = Math.Max(0, all.Length - count);
        for (int i = start; i < all.Length; i++)
            result.Add(all[i]);
        return result;
    }

    /// <summary>
    /// Log a short message describing what the app is currently doing.
    /// These entries are included in crash reports to show the sequence of events
    /// leading up to the crash. When verbose logging is enabled, the entry is also
    /// appended to RHI_log.txt on disk.
    /// </summary>
    public static void Log(string message)
    {
        var entry = $"[{DateTime.Now:HH:mm:ss.fff}] {SanitisePath(message)}";
        _breadcrumbs.Enqueue(entry);

        // Keep the buffer bounded
        while (_breadcrumbs.Count > MaxBreadcrumbs)
            _breadcrumbs.TryDequeue(out _);

        // Notify in-app Console listeners (never let a listener break logging)
        try { LogAdded?.Invoke(entry); }
        catch (Exception) { /* Console listener failure must not disrupt logging */ }

        // Always write to the session log file
        AppendSessionLog(entry);
    }

    /// <summary>
    /// Writes a log entry synchronously, bypassing the async channel and flushing directly
    /// to disk. Use for freeze diagnostics only — the process may be killed immediately after
    /// and the async drain may not complete in time to flush queued entries.
    /// </summary>
    public static void LogSync(string message)
    {
        if (!_diskLoggingActive) ActivateDiskLogging();
        var entry = $"[{DateTime.Now:HH:mm:ss.fff}] {SanitisePath(message)}";
        _breadcrumbs.Enqueue(entry);
        while (_breadcrumbs.Count > MaxBreadcrumbs)
            _breadcrumbs.TryDequeue(out _);
        try
        {
            lock (_verboseLogLock)
            {
                var entryBytes = Encoding.UTF8.GetByteCount(entry) + 2;
                if (_sessionLogBytes + entryBytes > MaxSessionLogBytes)
                {
                    var timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
                    SessionLogPath = Path.Combine(LogDir, $"session_{timestamp}.txt");
                    File.WriteAllText(SessionLogPath,
                        $"═══ RHI v{AppVersion} — Log rolled at {DateTime.Now:yyyy-MM-dd HH:mm:ss} ═══{Environment.NewLine}",
                        Encoding.UTF8);
                    _sessionLogBytes = 0;
                    PruneSessionLogs();
                }
                File.AppendAllText(SessionLogPath, entry + Environment.NewLine, Encoding.UTF8);
                _sessionLogBytes += entryBytes;
            }
        }
        catch { /* Never let logging crash the app */ }
    }

    /// <summary>
    /// Removes personally identifiable information before anything is written to disk: users post their logs
    /// and crash reports publicly. Replaces the Windows profile folder (wherever it is), account ids (SIDs),
    /// computer names in network paths and Steam user IDs with placeholders, and shortens Xbox package names.
    /// Works on one line.
    /// </summary>
    internal static string SanitisePath(string message) => SanitisePath(message, OwnProfileRegex);

    internal static string SanitisePath(string message, Regex? ownProfile)
    {
        if (message.Contains("S-1-5-21-", StringComparison.Ordinal))
            message = SidRegex.Replace(message, "[sid]");

        // Everything else is a path; most log lines have none
        if (message.AsSpan().IndexOfAny('\\', '/') < 0) return message;

        // The user's own profile folder first: it can be on another drive or under another name than Users
        if (ownProfile != null) message = ownProfile.Replace(message, "%USERPROFILE%");
        // Then any other C:\Users\{username}\
        message = UserProfileRegex.Replace(message, "%USERPROFILE%$1");

        // \\{computer}\share → \\[pc]\share
        message = NetworkPathRegex.Replace(message, @"\\[pc]\");

        // Replace Steam userdata\{numericId}\ with userdata\[userid]\
        message = SteamUserIdRegex.Replace(message, "$1[userid]$2");

        // Truncate Xbox AUMIDs — keep only up to the last underscore segment (package family)
        // e.g. Microsoft.ForteBaseGame_3.440.853.0_x64__8wekyb3d8bbwe → Microsoft.ForteBaseGame_[ver]
        message = WindowsAppsRegex.Replace(message, "$1_[ver]");

        return message;
    }

    /// <summary>Matches a profile folder written with \, / or \\ (JSON), but not a longer folder name. Null without one.</summary>
    internal static Regex? BuildProfileRegex(string? profileFolder)
    {
        var parts = (profileFolder ?? "").Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return null; // never a bare drive
        var start = profileFolder!.StartsWith(@"\\", StringComparison.Ordinal) ? @"[\\/]{2,4}" : "";
        return new Regex(start + string.Join(@"[\\/]{1,2}", parts.Select(Regex.Escape)) + @"(?![\w-])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    }

    // Compiled once: SanitisePath runs for every log line, often on the UI thread.
    private static readonly Regex? OwnProfileRegex = BuildProfileRegex(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
    private static readonly Regex UserProfileRegex = new(
        @"\b[A-Z]:[\\/]{1,2}Users[\\/]{1,2}[^\\/:*?""<>|\r\n]+([\\/])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    // Not the "\\" of an escaped path (C:\\Games\\x), nor \\?\ and \\.\ device paths
    private static readonly Regex NetworkPathRegex = new(
        @"(?<![\\\w:)\]])\\\\\w[\w.-]*\\(?!\\)", RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex SteamUserIdRegex = new(
        @"(userdata[\\/]+)\d+([\\/])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex WindowsAppsRegex = new(
        @"(\\WindowsApps\\[^_]+)_[\d.]+_x64__\w+", RegexOptions.Compiled);
    private static readonly Regex SidRegex = new(
        @"S-1-5-21(-\d+){3,}", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static void AppendSessionLog(string entry)
    {
        // Write to channel for async disk write - returns immediately without touching filesystem
        _logChannel.Writer.TryWrite(entry);
    }

    /// <summary>Delete oldest session logs when count exceeds the limit.</summary>
    private static void PruneSessionLogs()
    {
        try
        {
            var files = Directory.GetFiles(LogDir, "session_*.txt")
                .OrderBy(f => f)
                .ToList();

            while (files.Count >= MaxSessionLogs)
            {
                File.Delete(files[0]);
                files.RemoveAt(0);
            }
        }
        catch (Exception ex)
        {
            // Runs while the log is being set up; old logs left behind are harmless.
            System.Diagnostics.Debug.WriteLine($"[CrashReporter.PruneSessionLogs] {ex.Message}");
        }
    }

    // ── Hook registration ─────────────────────────────────────────────────────────

    /// <summary>
    /// Register all available unhandled-exception hooks for a WinUI 3 unpackaged app.
    /// Call once from App constructor, before anything else runs.
    /// </summary>
    public static void Register(Microsoft.UI.Xaml.Application app)
    {
        // 1. CLR thread exceptions (non-UI threads, synchronous throws)
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            var ex = e.ExceptionObject as Exception;
            WriteCrashReport("AppDomain.UnhandledException", ex,
                isTerminating: e.IsTerminating,
                note: e.IsTerminating ? "Process is terminating." : null);
        };

        // 2. Unobserved Task exceptions (async void, fire-and-forget Tasks)
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            WriteCrashReport("TaskScheduler.UnobservedTaskException", e.Exception,
                note: "Task exception was unobserved. Marking as observed to prevent crash.");
            e.SetObserved(); // Prevent the process from being killed
        };

        // 3. WinUI / XAML dispatcher exceptions
        app.UnhandledException += (_, e) =>
        {
            // Log synchronously first — the async channel may not drain before the process exits.
            // This also captures exceptions thrown inside dispatcher callbacks, which set
            // e.Handled = true and continue running with a potentially dead dispatcher.
            LogSync($"[CrashReporter] app.UnhandledException at {DateTime.Now:HH:mm:ss.fff}: {e.Exception?.GetType().Name}: {e.Exception?.Message}");
            WriteCrashReport("Microsoft.UI.Xaml.Application.UnhandledException", e.Exception,
                note: $"WinUI exception. Handled = true (app will attempt to continue). Message: {e.Message}");
            e.Handled = true; // Try to keep the app alive
        };

        Log("CrashReporter registered.");
    }

    // ── Report writer ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Write a crash/error report to disk. Safe to call from any thread.
    /// Swallows its own exceptions — the reporter must never cause a secondary crash.
    /// </summary>
    // ── Crash report throttle ─────────────────────────────────────────────────────
    // A loop that keeps failing (e.g. faulted tasks every few ms) once wrote ~700 reports a second,
    // each building the breadcrumb trail and assembly list: 60% CPU and 32 GB RAM. Non-terminating
    // reports are limited to one per source + error per 30 s and 10 a minute overall.
    private static readonly object _throttleLock = new();
    private static readonly Dictionary<string, DateTime> _lastReportByKey = new();
    private static readonly Queue<DateTime> _recentReports = new();
    private static int _suppressedReports;

    private static bool AllowCrashReport(string source, Exception? ex)
    {
        var now = DateTime.UtcNow;
        var key = $"{source}|{ex?.GetType().FullName}|{ex?.Message}";
        lock (_throttleLock)
        {
            while (_recentReports.Count > 0 && now - _recentReports.Peek() > TimeSpan.FromMinutes(1))
                _recentReports.Dequeue();
            bool sameRecently = _lastReportByKey.TryGetValue(key, out var last) && now - last < TimeSpan.FromSeconds(30);
            if (sameRecently || _recentReports.Count >= 10)
            {
                // Log the first suppression and every 1000th, never each one
                if (_suppressedReports++ % 1000 == 0)
                    Log($"[CrashReporter] Crash report suppressed (repeating) — {source}: {ex?.GetType().Name}: {ex?.Message} ({_suppressedReports} suppressed so far)");
                return false;
            }
            if (_lastReportByKey.Count > 200) _lastReportByKey.Clear();
            _lastReportByKey[key] = now;
            _recentReports.Enqueue(now);
            return true;
        }
    }

    public static void WriteCrashReport(
        string source,
        Exception? ex,
        bool isTerminating = false,
        string? note = null)
    {
        try
        {
            if (!isTerminating && !AllowCrashReport(source, ex)) return;

            Directory.CreateDirectory(LogDir);
            PruneOldLogs();

            var timestamp  = DateTime.Now;
            var fileName   = $"crash_{timestamp:yyyy-MM-dd_HH-mm-ss}.txt";
            var filePath   = Path.Combine(LogDir, fileName);

            var sb = new StringBuilder();

            // ── Header ──────────────────────────────────────────────────────────
            sb.AppendLine("═══════════════════════════════════════════════════════════════");
            sb.AppendLine("  RenoDX Mod Manager — Error / Crash Report");
            sb.AppendLine("═══════════════════════════════════════════════════════════════");
            sb.AppendLine();

            // ── Basic info ───────────────────────────────────────────────────────
            sb.AppendLine($"Timestamp    : {timestamp:yyyy-MM-dd HH:mm:ss} (local)");
            sb.AppendLine($"App version  : {AppVersion}");
            sb.AppendLine($"Source       : {source}");
            sb.AppendLine($"Terminating  : {isTerminating}");
            sb.AppendLine($"OS           : {Environment.OSVersion}");
            sb.AppendLine($"Architecture : {RuntimeInformation()}");
            sb.AppendLine($".NET runtime : {Environment.Version}");

            if (note != null)
            {
                sb.AppendLine();
                sb.AppendLine($"Note: {note}");
            }

            // ── Exception chain ──────────────────────────────────────────────────
            sb.AppendLine();
            sb.AppendLine("───────────────────────────────────────────────────────────────");
            sb.AppendLine("  Exception Details");
            sb.AppendLine("───────────────────────────────────────────────────────────────");

            if (ex == null)
            {
                sb.AppendLine("(No exception object available)");
            }
            else
            {
                AppendException(sb, ex, depth: 0);
            }

            // ── Breadcrumb trail ─────────────────────────────────────────────────
            sb.AppendLine();
            sb.AppendLine("───────────────────────────────────────────────────────────────");
            sb.AppendLine("  Recent Activity Log (newest last)");
            sb.AppendLine("───────────────────────────────────────────────────────────────");

            var crumbs = _breadcrumbs.ToArray();
            if (crumbs.Length == 0)
            {
                sb.AppendLine("(no breadcrumbs recorded)");
            }
            else
            {
                foreach (var crumb in crumbs)
                    sb.AppendLine(crumb);
            }

            // ── Loaded assemblies (helps detect version conflicts) ───────────────
            sb.AppendLine();
            sb.AppendLine("───────────────────────────────────────────────────────────────");
            sb.AppendLine("  Loaded Assemblies");
            sb.AppendLine("───────────────────────────────────────────────────────────────");
            try
            {
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies()
                    .OrderBy(a => a.GetName().Name))
                {
                    var name = asm.GetName();
                    sb.AppendLine($"  {name.Name,-50} {name.Version}");
                }
            }
            catch { sb.AppendLine("(could not enumerate assemblies)"); }

            sb.AppendLine();
            sb.AppendLine("═══════════════════════════════════════════════════════════════");
            sb.AppendLine($"  End of report — {fileName}");
            sb.AppendLine("═══════════════════════════════════════════════════════════════");

            // Messages and stack traces name files in the user's folders
            var report = string.Join('\n', sb.ToString().Split('\n').Select(SanitisePath));
            File.WriteAllText(filePath, report, Encoding.UTF8);

            // Also log that we wrote the report so the next crash knows about this one
            Log($"Crash report written: {fileName}");
        }
        catch
        {
            // Swallow — the reporter must never cause a secondary crash
        }
    }

    // ── Helpers ───────────────────────────────────────────────────────────────────

    private static void AppendException(StringBuilder sb, Exception ex, int depth)
    {
        var indent = new string(' ', depth * 4);
        var label  = depth == 0 ? "Exception" : "Inner Exception";

        sb.AppendLine($"{indent}{label}  : {ex.GetType().FullName}");
        sb.AppendLine($"{indent}Message   : {ex.Message}");

        if (!string.IsNullOrEmpty(ex.Source))
            sb.AppendLine($"{indent}Source    : {ex.Source}");

        if (ex.StackTrace != null)
        {
            sb.AppendLine($"{indent}Stack trace:");
            foreach (var line in ex.StackTrace.Split('\n'))
                sb.AppendLine($"{indent}  {line.TrimEnd()}");
        }

        if (ex is AggregateException agg)
        {
            sb.AppendLine($"{indent}Aggregate inner exceptions ({agg.InnerExceptions.Count}):");
            for (int i = 0; i < agg.InnerExceptions.Count; i++)
            {
                sb.AppendLine($"{indent}  [{i}]");
                AppendException(sb, agg.InnerExceptions[i], depth + 1);
            }
        }
        else if (ex.InnerException != null)
        {
            sb.AppendLine();
            AppendException(sb, ex.InnerException, depth + 1);
        }
    }

    private static void PruneOldLogs()
    {
        try
        {
            var files = Directory.GetFiles(LogDir, "crash_*.txt")
                .OrderBy(f => f)
                .ToList();

            while (files.Count >= MaxLogFiles)
            {
                File.Delete(files[0]);
                files.RemoveAt(0);
            }
        }
        catch (Exception ex)
        {
            // Called while writing a crash report: it must not throw. Old reports left behind are harmless.
            System.Diagnostics.Debug.WriteLine($"[CrashReporter.PruneOldLogs] {ex.Message}");
        }
    }

    private static string RuntimeInformation()
    {
        try { return System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString(); }
        catch { return "unknown"; }
    }
}
