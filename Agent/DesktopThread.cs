using System;
using System.Collections.Concurrent;
using System.Threading;

namespace Observer.Agent
{
    /// A window-less thread that always follows the current input desktop
    /// (normal desktop, logon screen, UAC...). Screen capture and input injection run here.
    class DesktopThread
    {
        readonly BlockingCollection<Action> q = new BlockingCollection<Action>();
        IntPtr current = IntPtr.Zero;

        public DesktopThread()
        {
            new Thread(Loop) { IsBackground = true, Name = "desktop" }.Start();
        }

        void Loop()
        {
            foreach (var a in q.GetConsumingEnumerable())
            {
                FollowInputDesktop();
                try { a(); } catch (Exception ex) { Log.Throttled("desk", "XATO desktop oqimi: " + ex.Message, 300); }
            }
        }

        void FollowInputDesktop()
        {
            const uint GENERIC_ALL = 0x10000000;
            IntPtr h = Native.OpenInputDesktop(0, false, GENERIC_ALL);
            if (h == IntPtr.Zero) { Log.Throttled("inputdesk", "OpenInputDesktop xato " + System.Runtime.InteropServices.Marshal.GetLastWin32Error(), 600); return; }
            if (Native.SetThreadDesktop(h))
            {
                if (current != IntPtr.Zero) Native.CloseDesktop(current);
                current = h;
            }
            else Native.CloseDesktop(h);
        }

        public void Post(Action a) { if (q.Count < 500) q.Add(a); }

        public T Invoke<T>(Func<T> f, int timeoutMs = 10000)
        {
            T result = default; Exception err = null;
            using (var done = new ManualResetEventSlim())
            {
                q.Add(() => { try { result = f(); } catch (Exception e) { err = e; } finally { done.Set(); } });
                if (!done.Wait(timeoutMs)) throw new TimeoutException("desktop thread busy");
            }
            if (err != null) throw err;
            return result;
        }

        // ---------- input injection ----------
        static readonly int InputSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.INPUT));

        public static void Mouse(byte kind, byte button, float x, float y, int delta)
        {
            const uint MOVE = 0x1, LD = 0x2, LU = 0x4, RD = 0x8, RU = 0x10, MD = 0x20, MU = 0x40, WHEEL = 0x800, ABS = 0x8000;
            uint flags = MOVE | ABS;
            uint data = 0;
            switch (kind)
            {
                case 1: flags |= button == 1 ? RD : button == 2 ? MD : LD; break;
                case 2: flags |= button == 1 ? RU : button == 2 ? MU : LU; break;
                case 3: flags |= WHEEL; data = unchecked((uint)delta); break;
            }
            var inp = new Native.INPUT { type = 0 };
            inp.U.mi.dx = (int)(Math.Max(0, Math.Min(1, x)) * 65535);
            inp.U.mi.dy = (int)(Math.Max(0, Math.Min(1, y)) * 65535);
            inp.U.mi.dwFlags = flags;
            inp.U.mi.mouseData = data;
            Native.SendInput(1, new[] { inp }, InputSize);
        }

        public static void Key(ushort vk, bool down)
        {
            const uint EXT = 0x1, UP = 0x2;
            bool ext = (vk >= 0x21 && vk <= 0x28) || vk == 0x2D || vk == 0x2E || vk == 0x5B || vk == 0x5C || vk == 0x5D
                       || vk == 0x6F || vk == 0x90 || vk == 0xA3 || vk == 0xA5 || vk == 0x2C;
            var inp = new Native.INPUT { type = 1 };
            inp.U.ki.wVk = vk;
            inp.U.ki.wScan = (ushort)Native.MapVirtualKey(vk, 0);
            inp.U.ki.dwFlags = (ext ? EXT : 0) | (down ? 0 : UP);
            Native.SendInput(1, new[] { inp }, InputSize);
        }
    }
}
