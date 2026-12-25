using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.ServiceProcess;
using System.Threading;

namespace Observer.Agent
{
    /// The allow-stop file also pauses protection mode for 5 minutes (diagnostics, install, update),
    /// because only an administrator can create it.
    /// Self-protection: students (even with Task Manager) must not be able to stop the agent.
    ///  - the service refuses the normal "Stop" (CanStop = false); only an administrator/SYSTEM process that
    ///    first writes the allow-stop file into the protected data folder can stop it (custom command 200);
    ///  - the service's permissions are tightened so ordinary users cannot send it any command;
    ///  - Windows restarts the service 1 s after it is killed; the service restarts the worker within 1 s;
    ///    the worker restarts the service if someone stops it;
    ///  - both processes deny "terminate" to everyone except SYSTEM;
    ///  - in protection mode, Task Manager, cmd, PowerShell, regedit, services etc. are closed for the student.
    static class Guard
    {
        public const int StopCommand = 200;

        public static readonly HashSet<string> AdminTools = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "taskmgr", "cmd", "powershell", "powershell_ise", "pwsh", "regedit", "regedt32", "mmc", "resmon", "perfmon",
            "procexp", "procexp64", "procexp64a", "processhacker", "systeminformer", "procmon", "procmon64", "autoruns", "autoruns64",
            "msconfig", "windowsterminal", "wt"
        };

        /// Deny PROCESS_TERMINATE (and every other right) to everyone but SYSTEM; others may only see that it runs.
        public static void HardenSelf()
        {
            try
            {
                if (!Native.ConvertStringSecurityDescriptorToSecurityDescriptor("D:P(A;;0x1fffff;;;SY)(A;;0x1000;;;WD)", 1, out var sd, out _))
                    throw new Exception("sddl " + System.Runtime.InteropServices.Marshal.GetLastWin32Error());
                try
                {
                    if (!Native.SetKernelObjectSecurity(Native.GetCurrentProcess(), 4 /*DACL*/, sd))
                        throw new Exception("SetKernelObjectSecurity " + System.Runtime.InteropServices.Marshal.GetLastWin32Error());
                }
                finally { Native.LocalFree(sd); }
                Log.W("himoya: jarayon ruxsatlari cheklandi (faqat SYSTEM to'xtata oladi)");
            }
            catch (Exception ex) { Log.W("himoya: jarayon ruxsatlarini cheklab bo'lmadi: " + ex.Message); }
        }

        /// Service permissions + fast automatic restart. Called by the installer and after each update.
        public static void HardenService()
        {
            // SY/BA: full control; interactive & service users: query only (no stop, no custom commands)
            Installer.Run("sc.exe", $"sdset {Paths.ServiceName} D:(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;SY)(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)(A;;CCLCSWLORC;;;IU)(A;;CCLCSWLORC;;;SU)(A;;CCLCSWLORC;;;AU)");
            Installer.Run("sc.exe", $"failure {Paths.ServiceName} reset= 3600 actions= restart/1000/restart/1000/restart/1000");
            Installer.Run("sc.exe", $"failureflag {Paths.ServiceName} 1");
        }

        // ---- authorised stop (installer / updater / uninstaller only) ----
        public static void AllowStop()
        {
            try { Directory.CreateDirectory(Paths.DataDir); File.WriteAllText(Paths.AllowStopFile, DateTime.UtcNow.ToString("o")); }
            catch (Exception ex) { Log.W("allow-stop: " + ex.Message); }
        }

        public static void ClearAllowStop() { try { File.Delete(Paths.AllowStopFile); } catch { } }

        public static bool StopAllowed()
        {
            try { return File.Exists(Paths.AllowStopFile) && DateTime.UtcNow - File.GetLastWriteTimeUtc(Paths.AllowStopFile) < TimeSpan.FromMinutes(5); }
            catch { return false; }
        }

        /// Worker side: bring the service back if somebody stopped it.
        public static void WatchService(Action<string> report)
        {
            new Thread(() =>
            {
                while (true)
                {
                    Thread.Sleep(5000);
                    try
                    {
                        if (StopAllowed()) continue;   // installer/updater at work
                        using (var sc = new ServiceController(Paths.ServiceName))
                        {
                            sc.Refresh();
                            if (sc.Status == ServiceControllerStatus.Stopped)
                            {
                                Log.W("DIQQAT: Observer xizmati to'xtatilgan — qayta ishga tushirilmoqda");
                                sc.Start();
                                report?.Invoke("Observer xizmati to'xtatilgan edi — qayta yoqildi");
                            }
                        }
                    }
                    catch (Exception ex) { Log.Throttled("watchsvc", "xizmat kuzatuvchisi: " + ex.Message, 600); }
                }
            }) { IsBackground = true, Name = "svc-watch" }.Start();
        }
    }
}
