using System;
using System.Diagnostics;
using System.Linq;
using System.Security.Principal;
using System.ServiceProcess;
using System.Windows.Forms;

namespace Observer.Agent
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            string mode = args.FirstOrDefault()?.ToLowerInvariant() ?? "";
            bool quiet = args.Any(a => a.Equals("--quiet", StringComparison.OrdinalIgnoreCase));
            Log.Init(Paths.LogFile);
            Log.W($"=== ObserverAgent v{typeof(Program).Assembly.GetName().Version} rejim='{mode}' admin={IsAdmin()} sessiya={Process.GetCurrentProcess().SessionId} exe={Application.ExecutablePath}");
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.W("KUTILMAGAN XATO (crash): " + e.ExceptionObject);
            Application.ThreadException += (s, e) => Log.Ex("UI oqimi", e.Exception);
            try
            {
                switch (mode)
                {
                    case "--service":
                        ServiceBase.Run(new AgentService());
                        return 0;
                    case "--worker":
                        return new Worker().Run();
                    case "--apply-update":
                        Updater.Apply();
                        return 0;
                    case "--diag":
                        if (!EnsureAdmin(args)) return 1;
                        Guard.AllowStop();   // pauses protection mode for 5 min so cmd/diagnostics are not closed
                        Diag.Run();
                        return 0;
                    case "--uninstall":
                        if (!EnsureAdmin(args)) return 1;
                        Installer.Uninstall(quiet);
                        return 0;
                    default: // double click or --install
                        if (!EnsureAdmin(args)) return 1;
                        Installer.Install(quiet);
                        return 0;
                }
            }
            catch (Exception ex)
            {
                Log.Ex("FATAL rejim=" + mode, ex);
                if (mode == "" || mode == "--install") Installer.SaveInstallReport(Application.ExecutablePath, "XATO: " + ex.Message);
                if (mode == "" || mode == "--install" || mode == "--uninstall" || mode == "--diag")
                    if (!quiet) MessageBox.Show("Xatolik: " + ex.Message + "\n\nBatafsil log: " + Log.FilePath +
                        "\nDiagnostika: diagnostika.bat ni ishga tushiring.", "Observer agent", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 2;
            }
        }

        static bool IsAdmin() => new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

        /// Re-launches itself elevated (UAC prompt) if not admin. Returns true if we are admin now.
        static bool EnsureAdmin(string[] args)
        {
            if (IsAdmin()) return true;
            try
            {
                var psi = new ProcessStartInfo(Application.ExecutablePath, string.Join(" ", args.Select(a => "\"" + a + "\"")))
                { UseShellExecute = true, Verb = "runas" };
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                Log.W("UAC rad etildi yoki xato: " + ex.Message);
                MessageBox.Show("O'rnatish uchun administrator huquqi kerak.", "Observer agent", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            return false;
        }
    }
}
