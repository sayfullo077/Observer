using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Observer.Agent
{
    /// Swallows all physical keyboard and mouse input while active (lock / teacher stream).
    static class InputLock
    {
        static IntPtr kb, ms;
        static Native.HookProc kbProc, msProc; // keep delegates alive
        static int refs;

        public static void Acquire()
        {
            if (refs++ > 0) return;
            kbProc = Swallow; msProc = Swallow;
            IntPtr mod = Native.GetModuleHandle(Process.GetCurrentProcess().MainModule.ModuleName);
            kb = Native.SetWindowsHookEx(13 /*WH_KEYBOARD_LL*/, kbProc, mod, 0);
            ms = Native.SetWindowsHookEx(14 /*WH_MOUSE_LL*/, msProc, mod, 0);
            if (kb == IntPtr.Zero || ms == IntPtr.Zero) Log.W("hook failed " + Marshal.GetLastWin32Error());
        }

        public static void Release()
        {
            if (refs == 0 || --refs > 0) return;
            if (kb != IntPtr.Zero) Native.UnhookWindowsHookEx(kb);
            if (ms != IntPtr.Zero) Native.UnhookWindowsHookEx(ms);
            kb = ms = IntPtr.Zero;
        }

        static IntPtr Swallow(int code, IntPtr w, IntPtr l) => code >= 0 ? (IntPtr)1 : Native.CallNextHookEx(IntPtr.Zero, code, w, l);
    }

    /// Full-screen top-most windows on every monitor.
    abstract class CoverSet
    {
        protected readonly List<Form> forms = new List<Form>();
        readonly Timer topTimer = new Timer { Interval = 700 };

        protected void ShowAll()
        {
            foreach (var f in forms) { f.Show(); }
            InputLock.Acquire();
            topTimer.Tick += (s, e) =>
            {
                foreach (var f in forms)
                {
                    Native.SetWindowPos(f.Handle, Native.HWND_TOPMOST, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 /*NOSIZE|NOMOVE|NOACTIVATE*/);
                }
                if (forms.Count > 0) Native.SetForegroundWindow(forms[0].Handle);
            };
            topTimer.Start();
        }

        public void Close()
        {
            topTimer.Stop(); topTimer.Dispose();
            InputLock.Release();
            foreach (var f in forms) { try { f.Close(); f.Dispose(); } catch { } }
            forms.Clear();
        }

        protected static Form MakeCover(Rectangle bounds, Color back)
        {
            var f = new Form
            {
                FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, Bounds = bounds,
                TopMost = true, ShowInTaskbar = false, BackColor = back, KeyPreview = true, Text = "Observer"
            };
            f.FormClosing += (s, e) => { if (e.CloseReason == CloseReason.UserClosing) e.Cancel = true; };
            return f;
        }
    }

    class LockScreen : CoverSet
    {
        readonly List<Label> labels = new List<Label>();

        public LockScreen(string message)
        {
            foreach (var scr in Screen.AllScreens)
            {
                var f = MakeCover(scr.Bounds, Color.FromArgb(16, 32, 64));
                var lbl = new Label
                {
                    Dock = DockStyle.Fill, ForeColor = Color.White, TextAlign = ContentAlignment.MiddleCenter,
                    Font = new Font("Segoe UI", 36, FontStyle.Bold)
                };
                f.Controls.Add(lbl);
                labels.Add(lbl);
                forms.Add(f);
            }
            SetMessage(message);
            ShowAll();
        }

        public void SetMessage(string message)
        {
            string text = (string.IsNullOrWhiteSpace(message) ? "Kompyuter o'qituvchi tomonidan bloklandi" : message);
            foreach (var l in labels) l.Text = text;
        }
    }

    class StreamScreen : CoverSet
    {
        readonly PictureBox pic;
        readonly Timer watchdog = new Timer { Interval = 2000 };
        DateTime last = DateTime.Now;
        public event Action TimedOut;

        public StreamScreen(string title)
        {
            var primary = Screen.PrimaryScreen;
            foreach (var scr in Screen.AllScreens)
            {
                var f = MakeCover(scr.Bounds, Color.Black);
                if (scr.Primary)
                {
                    var p = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Black };
                    f.Controls.Add(p);
                    forms.Insert(0, f);
                    pic = p;
                }
                else
                {
                    f.Controls.Add(new Label { Dock = DockStyle.Fill, ForeColor = Color.Gray, Text = title, TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI", 24) });
                    forms.Add(f);
                }
            }
            watchdog.Tick += (s, e) => { if ((DateTime.Now - last).TotalSeconds > 15) TimedOut?.Invoke(); };
            watchdog.Start();
            ShowAll();
        }

        public void Frame(byte[] jpeg)
        {
            last = DateTime.Now;
            try
            {
                var img = Image.FromStream(new MemoryStream(jpeg));
                var old = pic.Image;
                pic.Image = img;
                old?.Dispose();
            }
            catch { }
        }

        public new void Close() { watchdog.Stop(); watchdog.Dispose(); base.Close(); }
    }

    static class MessageWindow
    {
        public static void Show(string text)
        {
            var f = new Form
            {
                Text = "O'qituvchidan xabar", TopMost = true, StartPosition = FormStartPosition.CenterScreen,
                FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                ClientSize = new Size(560, 260), Font = new Font("Segoe UI", 11), ShowInTaskbar = true
            };
            var lbl = new Label { Text = text, Dock = DockStyle.Fill, Font = new Font("Segoe UI", 16), TextAlign = ContentAlignment.MiddleCenter, Padding = new Padding(16) };
            var btn = new Button { Text = "OK", Dock = DockStyle.Bottom, Height = 44 };
            btn.Click += (s, e) => f.Close();
            f.Controls.Add(lbl);
            f.Controls.Add(btn);
            f.AcceptButton = btn;
            f.FormClosed += (s, e) => f.Dispose();
            f.Show();
            f.Activate();
        }
    }
}
