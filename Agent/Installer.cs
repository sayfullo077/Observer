using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using System.Threading;
using System.Windows.Forms;

namespace Observer.Agent
{
    static class Installer
    {
        public static void Install(bool quiet)
        {
            string src = Application.ExecutablePath;
            string keySrc = Path.Combine(Path.GetDirectoryName(src), "observer.key");
            if (!File.Exists(keySrc) && !File.Exists(Paths.KeyFile))
                throw new Exception("observer.key fayli topilmadi. Uni ObserverAgent.exe bilan bir papkaga qo'ying (o'qituvchi dasturidan eksport qilinadi).");

            Log.W("O'RNATISH boshlandi. " + Log.SysInfo() + " manba=" + src);
            Log.W("1/7 eski xizmatni to'xtatish");
            StopService();
            KillWorkers(null);

            Log.W("2/7 fayllarni nusxalash -> " + Paths.InstalledExe);
            Directory.CreateDirectory(Paths.InstallDir);
            if (!string.Equals(Path.GetFullPath(src), Path.GetFullPath(Paths.InstalledExe), StringComparison.OrdinalIgnoreCase))
                CopyWithRetry(src, Paths.InstalledExe);

            Log.W("3/7 kalitni nusxalash va himoyalash");
            Directory.CreateDirectory(Paths.DataDir);
            ProtectDir(Paths.DataDir);
            if (File.Exists(keySrc) && !string.Equals(Path.GetFullPath(keySrc), Path.GetFullPath(Paths.KeyFile), StringComparison.OrdinalIgnoreCase))
                File.Copy(keySrc, Paths.KeyFile, true);
            Log.W("   kalit izi (teacher bilan bir xil bo'lishi kerak): " + Log.KeyFingerprint(Proto.LoadKey(Paths.KeyFile)));
            Log.W("4/7 Windows xizmatini yaratish");

            string bin = "\\\"" + Paths.InstalledExe + "\\\" --service";
            if (ServiceExists())
                Run("sc.exe", $"config {Paths.ServiceName} binPath= \"{bin}\" start= auto");
            else
                Run("sc.exe", $"create {Paths.ServiceName} binPath= \"{bin}\" start= auto DisplayName= \"Observer Agent\"");
            Run("sc.exe", $"description {Paths.ServiceName} \"Observer sinf boshqaruvi agenti\"");
            Guard.HardenService();

            Log.W("5/7 Firewall qoidasi");
            Run("netsh.exe", "advfirewall firewall delete rule name=\"Observer Agent\"");
            Run("netsh.exe", $"advfirewall firewall add rule name=\"Observer Agent\" dir=in action=allow program=\"{Paths.InstalledExe}\" enable=yes profile=any");

            Log.W("6/7 xizmatni ishga tushirish");
            using (var sc = new ServiceController(Paths.ServiceName))
            {
                sc.Start();
                sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(20));
            }
            Guard.ClearAllowStop();
            Log.W("7/7 xizmat ishga tushdi, worker kutilmoqda");
            Thread.Sleep(4000);
            bool worker = Process.GetProcessesByName("ObserverAgent").Any(p => p.Id != Process.GetCurrentProcess().Id && p.SessionId != 0);
            Log.W("O'RNATISH tugadi. worker ishlayapti=" + worker);
            SaveInstallReport(src, worker ? "MUVAFFAQIYATLI" : "O'RNATILDI, LEKIN WORKER HALI ISHGA TUSHMADI");
            if (!quiet)
                MessageBox.Show("Observer agenti o'rnatildi va ishga tushdi.\nKompyuter: " + Environment.MachineName,
                    "Observer agent", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        /// Leaves a copy of the install log next to the installer (e.g. on the USB stick) so the teacher can collect it.
        public static void SaveInstallReport(string src, string result)
        {
            try
            {
                string dir = Path.Combine(Path.GetDirectoryName(src), "loglar");
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, $"ornatish-{Environment.MachineName}.txt"),
                    $"Natija: {result}\r\nVaqt: {DateTime.Now}\r\n{Log.SysInfo()}\r\n\r\n" + Log.Tail(60));
            }
            catch { }
        }

        public static void Uninstall(bool quiet)
        {
            StopService();
            KillWorkers(null);
            if (ServiceExists()) Run("sc.exe", $"delete {Paths.ServiceName}");
            Run("netsh.exe", "advfirewall firewall delete rule name=\"Observer Agent\"");
            try { Directory.Delete(Paths.DataDir, true); } catch { }
            // the exe may be running from InstallDir; delete it after we exit
            try
            {
                Process.Start(new ProcessStartInfo("cmd.exe", $"/c timeout /t 3 /nobreak >nul & rmdir /s /q \"{Paths.InstallDir}\"")
                { CreateNoWindow = true, UseShellExecute = false });
            }
            catch { }
            if (!quiet) MessageBox.Show("Observer agenti o'chirildi.", "Observer agent");
        }

        public static bool ServiceExists() => ServiceController.GetServices().Any(s => s.ServiceName == Paths.ServiceName);

        /// Stops the service. Since v1.2 the service refuses a plain Stop (students must not stop it), so an
        /// administrator/SYSTEM caller first writes the allow-stop file, then sends the private stop command.
        public static void StopService()
        {
            try
            {
                if (!ServiceExists()) return;
                Guard.AllowStop();
                using (var sc = new ServiceController(Paths.ServiceName))
                {
                    if (sc.Status == ServiceControllerStatus.Stopped) return;
                    if (sc.CanStop) sc.Stop();                       // agents older than v1.2
                    else sc.ExecuteCommand(Guard.StopCommand);
                    try { sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30)); return; }
                    catch (System.ServiceProcess.TimeoutException) { Log.W("stop service: 30 soniyada to'xtamadi, majburan yopiladi"); }
                }
                // last resort: switch off auto-restart, then kill (HardenService() turns it back on afterwards)
                Run("sc.exe", $"failure {Paths.ServiceName} reset= 0 actions= \"\"");
                KillWorkers(null);
            }
            catch (Exception ex) { Log.W("stop service: " + ex.Message); }
        }

        /// Kills every ObserverAgent process except ourselves.
        public static void KillWorkers(string exceptPath)
        {
            int me = Process.GetCurrentProcess().Id;
            try { Process.EnterDebugMode(); } catch { }   // the agent's processes deny "terminate" to non-SYSTEM callers
            foreach (var p in Process.GetProcessesByName("ObserverAgent"))
            {
                try { if (p.Id != me) { p.Kill(); p.WaitForExit(5000); } } catch { }
            }
        }

        public static void CopyWithRetry(string from, string to)
        {
            for (int i = 0; ; i++)
            {
                try { File.Copy(from, to, true); return; }
                catch when (i < 20) { Thread.Sleep(500); }
            }
        }

        static void ProtectDir(string dir)
        {
            // only SYSTEM and Administrators may read the key (students must not be able to copy it)
            var sec = new DirectorySecurity();
            sec.SetAccessRuleProtection(true, false);
            var inh = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl, inh, PropagationFlags.None, AccessControlType.Allow));
            sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), FileSystemRights.FullControl, inh, PropagationFlags.None, AccessControlType.Allow));
            Directory.SetAccessControl(dir, sec);
        }

        public static void Run(string exe, string args)
        {
            var p = Process.Start(new ProcessStartInfo(exe, args) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true });
            string o = p.StandardOutput.ReadToEnd();
            p.WaitForExit(30000);
            string err = p.StandardError.ReadToEnd();
            Log.W($"   {exe} {args} -> kod={p.ExitCode} {o.Trim()} {err.Trim()}");
        }
    }

    static class Updater
    {
        static string UpdateDir => Path.Combine(Paths.InstallDir, "update");
        static string UpdateExe => Path.Combine(UpdateDir, "ObserverAgent.exe");

        /// Called in the worker when the teacher pushes a new agent exe.
        public static void Stage(byte[] exe)
        {
            Directory.CreateDirectory(UpdateDir);
            File.WriteAllBytes(UpdateExe, exe);
            var name = System.Reflection.AssemblyName.GetAssemblyName(UpdateExe);
            if (name.Name != "ObserverAgent") throw new Exception("not an agent exe");
            Log.W("update staged, version " + name.Version);
            Process.Start(new ProcessStartInfo(UpdateExe, "--apply-update") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = UpdateDir });
        }

        /// Runs from the update folder: stop service, replace exe, start service.
        public static void Apply()
        {
            Log.W("applying update");
            Thread.Sleep(1000);
            Installer.StopService();
            Installer.KillWorkers(null);
            Installer.CopyWithRetry(Application.ExecutablePath, Paths.InstalledExe);
            Guard.HardenService();
            using (var sc = new ServiceController(Paths.ServiceName)) sc.Start();
            Guard.ClearAllowStop();
            Log.W("update applied");
        }
    }
}
