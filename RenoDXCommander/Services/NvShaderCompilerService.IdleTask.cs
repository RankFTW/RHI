// NvShaderCompilerService.IdleTask.cs -- keeps NVIDIA's idle "NVIDIA Shader Compiler" task pointing at the current driver.
//
// NvOSC.exe registers that task itself (-register / -deregister, built-in XML; per-user, InteractiveToken) with its own
// DriverStore path. An Express driver install keeps Shader pre-compile On, so nothing re-registers the task and it
// keeps running the OLD driver's NvOSC.exe (caches built for the wrong driver), then nothing once Windows purges the
// old package. A Clean Install resets the setting, which removes the task. Reported by SiriusBlack1971, Dec 2026.
// Fix: at startup, if the task runs a different folder's NvOSC.exe, re-register it with the current driver's copy.

using System.Diagnostics;

namespace RenoDXCommander.Services;

public static partial class NvShaderCompilerService
{
    private const string IdleTaskName = "NVIDIA Shader Compiler";

    /// <summary>
    /// Re-registers NVIDIA's idle shader compile task when it points at another driver's NvOSC.exe.
    /// Does nothing when the task doesn't exist (pre-compile Off) or is already current. Blocking: call from a worker thread.
    /// </summary>
    public static async Task RepairIdleTaskAsync(CancellationToken ct)
    {
        try
        {
            var current = FindCompiler();
            if (current == null) return;

            var taskCommand = FindIdleTaskCommand();
            if (taskCommand == null) return; // no task: background compile is off
            if (SameFile(taskCommand, current)) return;

            CrashReporter.Log($"[NvShaderCompilerService.RepairIdleTaskAsync] Idle task runs '{taskCommand}' (exists: {File.Exists(taskCommand)}), current driver has '{current}': re-registering");
            if (IsRunning())
            {
                CrashReporter.Log("[NvShaderCompilerService.RepairIdleTaskAsync] NvOSC is running, will retry next start");
                return;
            }

            await RunToolAsync(current, "-deregister", ct);
            await RunToolAsync(current, "-register", ct);

            var after = FindIdleTaskCommand();
            CrashReporter.Log(after != null && SameFile(after, current)
                ? "[NvShaderCompilerService.RepairIdleTaskAsync] Idle task now uses the current driver"
                : $"[NvShaderCompilerService.RepairIdleTaskAsync] Re-register didn't take: task command is now '{after ?? "(no task)"}'");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                       or System.ComponentModel.Win32Exception)
        {
            CrashReporter.Log($"[NvShaderCompilerService.RepairIdleTaskAsync] {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static bool SameFile(string a, string b)
    {
        static string Norm(string p) => Path.GetFullPath(Environment.ExpandEnvironmentVariables(p).Replace('/', '\\'));
        try { return string.Equals(Norm(a), Norm(b), StringComparison.OrdinalIgnoreCase); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    private static async Task RunToolAsync(string exePath, string arg, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(exePath)
        {
            WorkingDirectory = Path.GetDirectoryName(exePath)!, // it loads its DLLs by relative name
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add(arg);
        using var proc = Process.Start(psi);
        if (proc == null) return;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try { await proc.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            CrashReporter.Log($"[NvShaderCompilerService.RunToolAsync] {arg} timed out");
            return;
        }
        CrashReporter.Log($"[NvShaderCompilerService.RunToolAsync] {arg} exit code {proc.ExitCode}");
    }

    /// <summary>The idle task's program path (searched in every Task Scheduler folder), or null when there's no task.</summary>
    private static string? FindIdleTaskCommand()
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
            int skipped = 0;
            var found = SearchFolder((object)service.GetFolder("\\"), 0, ref skipped);
            if (found == null && skipped > 0)
                CrashReporter.Log($"[NvShaderCompilerService.FindIdleTaskCommand] No idle task found ({skipped} folders couldn't be read)");
            return found;
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            CrashReporter.Log($"[NvShaderCompilerService.FindIdleTaskCommand] 0x{ex.HResult:X8}: {ex.Message}");
            return null;
        }
        finally
        {
            if (serviceObj != null && System.Runtime.InteropServices.Marshal.IsComObject(serviceObj))
                System.Runtime.InteropServices.Marshal.ReleaseComObject(serviceObj);
        }
    }

    private static string? SearchFolder(dynamic folder, int depth, ref int skipped)
    {
        try
        {
            foreach (dynamic task in folder.GetTasks(1)) // 1 = include hidden tasks
            {
                if (!string.Equals((string)task.Name, IdleTaskName, StringComparison.OrdinalIgnoreCase)) continue;
                string xml = task.Xml;
                var m = System.Text.RegularExpressions.Regex.Match(xml, @"<Command>\s*(.*?)\s*</Command>",
                    System.Text.RegularExpressions.RegexOptions.Singleline);
                if (m.Success)
                    return System.Net.WebUtility.HtmlDecode(m.Groups[1].Value).Trim().Trim('"');
            }
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            skipped++; // another user's or a system folder: counted and logged by FindIdleTaskCommand
        }

        if (depth >= 4) return null;
        try
        {
            foreach (dynamic sub in folder.GetFolders(0))
                if (SearchFolder((object)sub, depth + 1, ref skipped) is string found) return found;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            skipped++;
        }
        return null;
    }
}
