// StoreLinkLauncher.cs — opens a store's launch link (Epic, Steam) without RHI's admin rights.
// When RHI runs elevated (Admin Mode) and the store isn't running yet, opening its link directly starts the
// store elevated too. An elevated store then silently drops every later link from normal processes: Windows
// blocks the second, non-elevated instance from handing the link to it (seen with the new Epic launcher in
// Nov 2026: nothing launched, nothing logged, until the elevated launcher was closed). Explorer runs at normal
// integrity, so a link opened through it starts the store normally. Same approach as the Drop Helper.
// A store that is already running as administrator (an update keeps it that way, Epic Dec 2026) only takes links from
// another elevated program: an elevated RHI hands the link to that store's own exe, a normal RHI can't (Open = false).

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace RenoDXCommander.Services;

public static class StoreLinkLauncher
{
    /// <summary>
    /// Opens <paramref name="uri"/>; through Explorer when RHI is elevated, so the store starts without admin rights.
    /// False = the store runs as administrator and RHI doesn't, so Windows won't let the link reach it.
    /// </summary>
    public static bool Open(string uri, string logTag)
    {
        bool admin = VulkanLayerService.IsRunningAsAdmin();
        if (ElevatedStoreExe(uri) is { } store)
        {
            if (!admin)
            {
                CrashReporter.Log($"[{logTag}] The store runs as administrator and RHI doesn't, so it can't get the link: {uri}");
                return false;
            }
            // The exe of the process that is already running with admin rights, not the link's handler in the registry
            Process.Start(new ProcessStartInfo(store, "\"" + uri + "\"") { UseShellExecute = false })?.Dispose();
            CrashReporter.Log($"[{logTag}] The store runs as administrator, link given to '{store}': {uri}");
            return true;
        }
        if (admin)
        {
            // Explorer opens the link with the user's normal rights; quoted so "&" in the query stays part of it
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = "\"" + uri + "\"",
                UseShellExecute = false,
            });
            CrashReporter.Log($"[{logTag}] Opened through Explorer (RHI is elevated, so the store starts without admin rights): {uri}");
            return true;
        }
        Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
        return true;
    }

    /// <summary>The process that takes a store's links, or null for a store RHI doesn't know.</summary>
    internal static string? StoreProcessFor(string uri) => uri.Split(':')[0].ToLowerInvariant() switch
    {
        "com.epicgames.launcher" => "EpicGamesLauncher",
        "steam" => "steam",
        "uplay" => "upc",
        _ => null,
    };

    /// <summary>The exe of the link's store when it is running as administrator, else null.</summary>
    private static string? ElevatedStoreExe(string uri)
    {
        if (StoreProcessFor(uri) is not { } name) return null;
        string? found = null;
        foreach (var p in Process.GetProcessesByName(name))
        {
            using (p)
            {
                if (found == null) found = ExeIfElevated(p.Id);
            }
        }
        return found;
    }

    private static string? ExeIfElevated(int processId)
    {
        var process = OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (process == IntPtr.Zero) return null;
        try
        {
            if (!OpenProcessToken(process, TokenQuery, out var token)) return null;
            try
            {
                if (!GetTokenInformation(token, TokenElevation, out int elevated, sizeof(int), out _) || elevated == 0) return null;
            }
            finally { CloseHandle(token); }
            var path = new StringBuilder(1024);
            int length = path.Capacity;
            return QueryFullProcessImageName(process, 0, path, ref length) ? path.ToString() : null;
        }
        finally { CloseHandle(process); }
    }

    private const int ProcessQueryLimitedInformation = 0x1000;
    private const int TokenQuery = 0x8;
    private const int TokenElevation = 20;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(int access, bool inherit, int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int length);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr process, int access, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(IntPtr token, int kind, out int value, int size, out int needed);
}
