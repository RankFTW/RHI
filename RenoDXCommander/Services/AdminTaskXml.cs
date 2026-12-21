using System.Security;
using System.Text;

namespace RenoDXCommander.Services;

/// <summary>
/// Builds the schtasks /Create arguments for the "RHI Admin Mode" task from an XML definition.
/// Plain "schtasks /Create /TR" gets Task Scheduler's defaults: start only on AC power, stop on
/// battery, stop after 3 days. On handhelds (Legion Go, ROG Ally) the task then silently never
/// starts, and RHI waits 8 s before opening without admin rights.
/// </summary>
internal static class AdminTaskXml
{
    /// <summary>
    /// Writes the task XML for <see cref="CreateArgs"/>. Keep it until schtasks has finished: it's held open, so
    /// another program can't swap the exe the admin task will run.
    /// </summary>
    public static GuardedTempFile WriteDefinition(string exePath)
    {
        var xml = $@"<?xml version='1.0' encoding='UTF-16'?>
<Task version='1.2' xmlns='http://schemas.microsoft.com/windows/2004/02/mit/task'>
  <Principals>
    <Principal id='Author'>
      <LogonType>InteractiveToken</LogonType>
      <RunLevel>HighestAvailable</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <AllowHardTerminate>true</AllowHardTerminate>
    <StartWhenAvailable>false</StartWhenAvailable>
    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
    <IdleSettings>
      <StopOnIdleEnd>false</StopOnIdleEnd>
      <RestartOnIdle>false</RestartOnIdle>
    </IdleSettings>
    <AllowStartOnDemand>true</AllowStartOnDemand>
    <Enabled>true</Enabled>
    <Hidden>false</Hidden>
    <RunOnlyIfIdle>false</RunOnlyIfIdle>
    <WakeToRun>false</WakeToRun>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>7</Priority>
  </Settings>
  <Actions Context='Author'>
    <Exec>
      <Command>{SecurityElement.Escape(exePath)}</Command>
    </Exec>
  </Actions>
</Task>
";
        return new GuardedTempFile("RHI_AdminTask.xml", [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(xml)]);
    }

    /// <summary>The schtasks arguments that register the task from <paramref name="definition"/>.</summary>
    public static string CreateArgs(string taskName, GuardedTempFile definition) =>
        $"/Create /TN \"{taskName}\" /XML \"{definition.Path}\" /F";
}
