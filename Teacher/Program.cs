using System;
using System.Threading;
using System.Windows.Forms;

namespace Observer.Teacher
{
    static class Program
    {
        public static bool AfterUpdate;

        [STAThread]
        static void Main(string[] args)
        {
            // started by the previous version after a self-update: wait until it has exited
            int ai = Array.IndexOf(args, "--after-update");
            if (ai >= 0 && ai + 1 < args.Length && int.TryParse(args[ai + 1], out int oldPid))
            {
                AfterUpdate = true;
                try { System.Diagnostics.Process.GetProcessById(oldPid).WaitForExit(20000); } catch { }
            }
            using (var m = new Mutex(true, "ObserverTeacherApp", out bool first))
            {
                if (!first) { MessageBox.Show("Observer allaqachon ochiq.", "Observer"); return; }
                Log.Init(System.IO.Path.Combine(Settings.Dir, "logs", "teacher.log"));
                Log.W($"=== ObserverTeacher v{typeof(Program).Assembly.GetName().Version} {Log.SysInfo()} exe={Application.ExecutablePath}");
                AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.W("KUTILMAGAN XATO (crash): " + e.ExceptionObject);
                ScreenCap.SetProcessDPIAware();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.ThreadException += (s, e) =>
                {
                    Log.Ex("UI", e.Exception);
                    MessageBox.Show("Xatolik: " + e.Exception.Message + "\n\nLog: " + Log.FilePath, "Observer");
                };
                try { Settings.Load(); }
                catch (Exception ex)
                {
                    Log.Ex("sozlamalar/kalit", ex);
                    MessageBox.Show("Sozlamalarni yuklab bo'lmadi: " + ex.Message + "\nLog: " + Log.FilePath, "Observer");
                    return;
                }
                Log.W("kalit izi=" + Log.KeyFingerprint(Settings.Key) + " (" + Settings.KeyFile + ")");
                Updater.CleanupOld();
                Application.Run(new MainForm());
            }
        }
    }
}
