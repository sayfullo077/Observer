using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace Observer.Teacher
{
    /// Captures the teacher's screen ~5 times a second and pushes it to students.
    class Broadcaster
    {
        readonly HashSet<string> only; // null = everybody
        readonly List<Conn> conns = new List<Conn>();
        volatile bool running;
        Form stopForm;
        public event Action StopRequested;

        public Broadcaster(HashSet<string> only) { this.only = only; }

        public void Join(Conn c)
        {
            if (only != null && !only.Contains(c.Info.Name)) return;
            lock (conns) { if (conns.Contains(c)) return; conns.Add(c); }
            c.SendAsync(Proto.StreamStart, Proto.Build(w => w.Write("O'qituvchi ekrani")));
        }

        public void Start()
        {
            running = true;
            new Thread(Loop) { IsBackground = true, Name = "broadcast" }.Start();
            // small always-on-top button so the teacher can stop from any program
            stopForm = new Form
            {
                FormBorderStyle = FormBorderStyle.FixedToolWindow, TopMost = true, ShowInTaskbar = false, Text = "Namoyish",
                StartPosition = FormStartPosition.Manual, ClientSize = new Size(230, 46)
            };
            var wa = Screen.PrimaryScreen.WorkingArea;
            stopForm.Location = new Point(wa.Right - 250, wa.Bottom - 90);
            var b = new Button { Text = "Namoyishni to'xtatish", Dock = DockStyle.Fill, Font = new Font("Segoe UI", 11, FontStyle.Bold), BackColor = Color.FromArgb(200, 40, 40), ForeColor = Color.White };
            b.Click += (s, e) => StopRequested?.Invoke();
            stopForm.Controls.Add(b);
            stopForm.FormClosing += (s, e) => { if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; StopRequested?.Invoke(); } };
            stopForm.Show();
        }

        void Loop()
        {
            while (running)
            {
                var t0 = DateTime.Now;
                try
                {
                    var jpg = ScreenCap.CaptureJpeg(1366, 60, out _, out _);
                    List<Conn> list;
                    lock (conns) { conns.RemoveAll(c => !c.Alive); list = conns.ToList(); }
                    foreach (var c in list) c.SendDroppable(Proto.StreamFrame, jpg);
                }
                catch { }
                int sleep = 200 - (int)(DateTime.Now - t0).TotalMilliseconds;
                if (sleep > 0) Thread.Sleep(sleep);
            }
        }

        public void Stop()
        {
            running = false;
            List<Conn> list;
            lock (conns) { list = conns.ToList(); conns.Clear(); }
            foreach (var c in list) c.SendAsync(Proto.StreamStop, new byte[0]);
            if (stopForm != null) { stopForm.Hide(); stopForm.Dispose(); stopForm = null; }
        }
    }
}
