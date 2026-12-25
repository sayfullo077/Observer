using System;
using System.Diagnostics;
using System.ServiceProcess;
using System.Text;
using System.Threading;

namespace Observer.Agent
{
    /// Runs as LocalSystem. Keeps one worker process alive in the active console session.
    /// The worker runs with the SYSTEM token too, so students cannot kill it.
    class AgentService : ServiceBase
    {
        readonly ManualResetEvent stop = new ManualResetEvent(false);
        Thread thread;
        Process worker;
        uint workerSession = uint.MaxValue;

        public AgentService() { ServiceName = Paths.ServiceName; CanStop = false; CanShutdown = true; } // a plain "Stop" is refused, see Guard

        protected override void OnStart(string[] args)
        {
            Log.W("service start");
            Guard.HardenSelf();
            thread = new Thread(Loop) { IsBackground = true };
            thread.Start();
        }

        protected override void OnStop() { Log.W("service stop"); stop.Set(); KillWorker(); }

        protected override void OnCustomCommand(int command)
        {
            if (command != Guard.StopCommand) return;
            if (!Guard.StopAllowed()) { Log.W("DIQQAT: ruxsatsiz to'xtatish urinishi rad etildi"); return; }
            Log.W("ruxsat berilgan to'xtatish (o'rnatish/yangilash)");
            Stop();
        }
        protected override void OnShutdown() { stop.Set(); }

        void Loop()
        {
            int fails = 0;
            while (!stop.WaitOne(0))
            {
                try
                {
                    uint sid = Native.WTSGetActiveConsoleSessionId();
                    if (sid != 0xFFFFFFFF && sid != 0)
                    {
                        bool alive = worker != null && !worker.HasExited;
                        if (!alive || workerSession != sid)
                        {
                            if (worker != null) Log.W(alive ? $"sessiya o'zgardi {workerSession}->{sid}" : $"worker to'xtagan (kod {SafeExit(worker)}), qayta ishga tushirilmoqda");
                            KillWorker();
                            worker = Launch(sid, Paths.InstalledExe, "--worker");
                            workerSession = sid;
                            Log.W($"worker started pid={worker.Id} session={sid}");
                            fails = 0;
                        }
                    }
                }
                catch (Exception ex)
                {
                    fails++;
                    if (fails < 5 || fails % 50 == 0) Log.W($"XATO worker'ni ishga tushirib bo'lmadi (urinish {fails}): " + ex.Message);
                }
                stop.WaitOne(1000);
            }
        }

        static string SafeExit(Process p) { try { return p.ExitCode.ToString(); } catch { return "?"; } }

        void KillWorker()
        {
            try { if (worker != null && !worker.HasExited) worker.Kill(); } catch { }
            worker = null;
        }

        static Process Launch(uint sessionId, string exe, string args)
        {
            const uint TOKEN_ALL_ACCESS = 0xF01FF, MAXIMUM_ALLOWED = 0x02000000;
            if (!Native.OpenProcessToken(Native.GetCurrentProcess(), TOKEN_ALL_ACCESS, out var tok))
                throw new Exception("OpenProcessToken " + System.Runtime.InteropServices.Marshal.GetLastWin32Error());
            IntPtr dup = IntPtr.Zero;
            try
            {
                if (!Native.DuplicateTokenEx(tok, MAXIMUM_ALLOWED, IntPtr.Zero, 2, 1, out dup))
                    throw new Exception("DuplicateTokenEx " + System.Runtime.InteropServices.Marshal.GetLastWin32Error());
                uint s = sessionId;
                if (!Native.SetTokenInformation(dup, 12 /*TokenSessionId*/, ref s, 4))
                    throw new Exception("SetTokenInformation " + System.Runtime.InteropServices.Marshal.GetLastWin32Error());
                var si = new Native.STARTUPINFO();
                si.cb = System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.STARTUPINFO));
                si.lpDesktop = "winsta0\\default";
                var cmd = new StringBuilder("\"" + exe + "\" " + args);
                const uint CREATE_NO_WINDOW = 0x08000000;
                if (!Native.CreateProcessAsUser(dup, null, cmd, IntPtr.Zero, IntPtr.Zero, false, CREATE_NO_WINDOW, IntPtr.Zero,
                        System.IO.Path.GetDirectoryName(exe), ref si, out var pi))
                    throw new Exception("CreateProcessAsUser " + System.Runtime.InteropServices.Marshal.GetLastWin32Error());
                Native.CloseHandle(pi.hThread);
                var p = Process.GetProcessById(pi.dwProcessId);
                Native.CloseHandle(pi.hProcess);
                return p;
            }
            finally
            {
                Native.CloseHandle(tok);
                if (dup != IntPtr.Zero) Native.CloseHandle(dup);
            }
        }
    }
}
