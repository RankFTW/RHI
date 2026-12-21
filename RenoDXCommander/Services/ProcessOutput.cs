using System.Diagnostics;

namespace RenoDXCommander.Services;

/// <summary>Waits for a program whose output is redirected, reading that output: unread, a full pipe blocks it forever.</summary>
internal static class ProcessOutput
{
    /// <summary>
    /// False when it didn't finish within <paramref name="timeout"/> (it's stopped then). Both StandardOutput and
    /// StandardError must be redirected.
    /// </summary>
    public static async Task<(bool Exited, string Output, string Error)> WaitAsync(Process process, TimeSpan timeout)
    {
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(timeout);
        try { await process.WaitForExitAsync(cts.Token).ConfigureAwait(false); }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                CrashReporter.Log($"[ProcessOutput.WaitAsync] Couldn't stop the process — {ex.Message}");
            }
            return (false, "", "");
        }
        return (true, await stdout.ConfigureAwait(false), await stderr.ConfigureAwait(false));
    }
}
