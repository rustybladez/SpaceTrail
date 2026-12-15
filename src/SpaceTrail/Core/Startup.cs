using System;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Security.Principal;
using System.Text;

namespace SpaceTrail.Core
{
    /// <summary>
    /// "Start with Windows". SpaceTrail needs admin rights, and Windows skips elevated apps in the
    /// normal Startup list, so it registers a Task Scheduler task that runs at logon with highest
    /// privileges. The task is created from XML so it also runs on battery power.
    /// </summary>
    public static class Startup
    {
        private const string TaskName = "SpaceTrail";

        public static bool IsEnabled()
        {
            try
            {
                var r = Run("schtasks.exe", $"/Query /TN \"{TaskName}\"");
                return r == 0;
            }
            catch { return false; }
        }

        public static bool Enable()
        {
            string exe = Environment.ProcessPath ?? throw new InvalidOperationException("Can't find SpaceTrail.exe");
            string user = WindowsIdentity.GetCurrent().Name;
            string xml = $@"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.2"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <RegistrationInfo>
    <Description>Starts SpaceTrail in the system tray so it can keep watching your drive.</Description>
  </RegistrationInfo>
  <Triggers>
    <LogonTrigger>
      <Enabled>true</Enabled>
      <UserId>{SecurityElement.Escape(user)}</UserId>
      <Delay>PT30S</Delay>
    </LogonTrigger>
  </Triggers>
  <Principals>
    <Principal id=""Author"">
      <UserId>{SecurityElement.Escape(user)}</UserId>
      <LogonType>InteractiveToken</LogonType>
      <RunLevel>HighestAvailable</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>7</Priority>
  </Settings>
  <Actions Context=""Author"">
    <Exec>
      <Command>{SecurityElement.Escape(exe)}</Command>
      <Arguments>--tray</Arguments>
    </Exec>
  </Actions>
</Task>";
            string tmp = Path.Combine(AppPaths.TempDir, "startup-task.xml");
            AppPaths.Ensure();
            File.WriteAllText(tmp, xml, Encoding.Unicode);
            int code = Run("schtasks.exe", $"/Create /TN \"{TaskName}\" /XML \"{tmp}\" /F");
            try { File.Delete(tmp); } catch { }
            return code == 0;
        }

        public static bool Disable()
        {
            if (!IsEnabled()) return true;
            return Run("schtasks.exe", $"/Delete /TN \"{TaskName}\" /F") == 0;
        }

        private static int Run(string exe, string args)
        {
            using var p = Process.Start(new ProcessStartInfo
            {
                FileName = exe,
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            })!;
            p.StandardOutput.ReadToEnd();
            p.StandardError.ReadToEnd();
            p.WaitForExit(15000);
            return p.HasExited ? p.ExitCode : -1;
        }
    }
}
