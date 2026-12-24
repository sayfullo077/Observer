using System;
using System.Drawing;
using System.Windows.Forms;

namespace Observer.Teacher
{
    /// Enlarged, high quality view of one student screen with optional remote control.
    class ViewerForm : Form, IMessageFilter
    {
        readonly Station st;
        readonly PictureBox pic;
        readonly ToolStripButton ctl;
        DateTime lastMove;

        public ViewerForm(Station st)
        {
            this.st = st;
            Text = st.Name + " — Observer";
            Size = new Size(1280, 800);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.Black;
            Font = new Font("Segoe UI", 10);

            var ts = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden };
            ctl = new ToolStripButton("Boshqarish (sichqoncha + klaviatura): O'CHIQ") { CheckOnClick = true };
            ctl.CheckedChanged += (s, e) =>
            {
                ctl.Text = "Boshqarish (sichqoncha + klaviatura): " + (ctl.Checked ? "YOQIQ" : "O'CHIQ");
                Log.W($"masofadan boshqarish {st.Name}: " + (ctl.Checked ? "yoqildi" : "o'chirildi"));
            };
            ts.Items.Add(ctl);
            ts.Items.Add(new ToolStripSeparator());
            ts.Items.Add("Qulflash", null, (s, e) => st.Conn?.SendAsync(Proto.Lock, Proto.Build(w => w.Write("Diqqat! O'qituvchini tinglang."))));
            ts.Items.Add("Ochish", null, (s, e) => st.Conn?.SendAsync(Proto.Unlock, new byte[0]));
            ts.Items.Add("Xabar", null, (s, e) =>
            {
                var m = Dialogs.Prompt("Xabar", "Xabar matni:", "", true);
                if (!string.IsNullOrWhiteSpace(m)) st.Conn?.SendAsync(Proto.Message, Proto.Build(w => w.Write(m)));
            });
            ts.Items.Add("To'liq ekran", null, (s, e) =>
            {
                if (FormBorderStyle == FormBorderStyle.None) { FormBorderStyle = FormBorderStyle.Sizable; WindowState = FormWindowState.Normal; }
                else { FormBorderStyle = FormBorderStyle.None; WindowState = FormWindowState.Maximized; }
            });

            pic = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Black };
            pic.MouseMove += (s, e) => { if ((DateTime.Now - lastMove).TotalMilliseconds > 25) { lastMove = DateTime.Now; Mouse(0, e); } };
            pic.MouseDown += (s, e) => { pic.Focus(); Mouse(1, e); };
            pic.MouseUp += (s, e) => Mouse(2, e);
            pic.MouseWheel += (s, e) => Mouse(3, e);
            Controls.Add(pic);
            Controls.Add(ts);

            Application.AddMessageFilter(this);
            FormClosed += (s, e) => { Application.RemoveMessageFilter(this); pic.Image?.Dispose(); };
        }

        public void SetImage(Image img)
        {
            var old = pic.Image; pic.Image = img; old?.Dispose();
        }

        void Mouse(byte kind, MouseEventArgs e)
        {
            if (!ctl.Checked || st.Conn == null || pic.Image == null) return;
            var img = pic.Image;
            float sc = Math.Min((float)pic.Width / img.Width, (float)pic.Height / img.Height);
            float w = img.Width * sc, h = img.Height * sc;
            float ox = (pic.Width - w) / 2, oy = (pic.Height - h) / 2;
            float x = (e.X - ox) / w, y = (e.Y - oy) / h;
            if (kind == 0 && (x < 0 || y < 0 || x > 1 || y > 1)) return;
            byte btn = (byte)(e.Button == MouseButtons.Right ? 1 : e.Button == MouseButtons.Middle ? 2 : 0);
            int delta = e.Delta;
            var payload = Proto.Build(bw => { bw.Write(kind); bw.Write(btn); bw.Write(x); bw.Write(y); bw.Write(delta); });
            if (kind == 0) st.Conn.SendDroppable(Proto.Mouse, payload); else st.Conn.SendAsync(Proto.Mouse, payload);
        }

        // Forward keyboard to the student while this window is active and control is on.
        public bool PreFilterMessage(ref Message m)
        {
            const int WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105;
            if (!ctl.Checked || ActiveForm != this || st.Conn == null) return false;
            if (m.Msg == WM_KEYDOWN || m.Msg == WM_SYSKEYDOWN || m.Msg == WM_KEYUP || m.Msg == WM_SYSKEYUP)
            {
                ushort vk = (ushort)m.WParam.ToInt64();
                bool down = m.Msg == WM_KEYDOWN || m.Msg == WM_SYSKEYDOWN;
                st.Conn.SendAsync(Proto.Key, Proto.Build(w => { w.Write(vk); w.Write(down); }));
                return true;
            }
            return false;
        }
    }
}
