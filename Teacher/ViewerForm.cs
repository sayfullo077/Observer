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
        readonly ToolStripButton ctl, mirror;
        readonly Func<System.Collections.Generic.List<Station>> others;
        DateTime lastMove;

        /// others: the PCs that repeat this PC's mouse/keyboard when "Hammaga takrorlash" is on.
        public ViewerForm(Station st, Func<System.Collections.Generic.List<Station>> others, bool mirrorOn, Action<Station> showProcs)
        {
            this.st = st;
            this.others = others;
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
            mirror = new ToolStripButton("Hammaga takrorlash: O'CHIQ") { CheckOnClick = true, ToolTipText = "Yoqilsa, shu oynadagi sichqoncha va klaviatura harakatlari barcha (yoki tanlangan) kompyuterlarda bir vaqtda takrorlanadi. Kompyuterlar ekrani bir xil o'lchamda bo'lsa aniq ishlaydi." };
            mirror.CheckedChanged += (s, e) =>
            {
                mirror.Text = "Hammaga takrorlash: " + (mirror.Checked ? "YOQIQ" : "O'CHIQ");
                if (mirror.Checked) ctl.Checked = true;
                Text = st.Name + " — Observer" + (mirror.Checked ? "   (harakatlar hamma kompyuterda takrorlanmoqda)" : "");
                Log.W($"hammaga takrorlash ({st.Name} orqali): " + (mirror.Checked ? "yoqildi" : "o'chirildi"));
            };
            ts.Items.Add(mirror);
            ts.Items.Add(new ToolStripSeparator());
            ts.Items.Add("Dasturlar", null, (s, e) => showProcs?.Invoke(st));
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
            if (mirrorOn) mirror.Checked = true;
            FormClosed += (s, e) => { Application.RemoveMessageFilter(this); pic.Image?.Dispose(); };
        }

        public void SetImage(Image img)
        {
            var old = pic.Image; pic.Image = img; old?.Dispose();
        }

        System.Collections.Generic.IEnumerable<Conn> Targets()
        {
            if (st.Conn != null) yield return st.Conn;
            if (!mirror.Checked || others == null) yield break;
            foreach (var o in others()) if (o != st && o.Online) yield return o.Conn;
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
            foreach (var c in Targets())
                if (kind == 0) c.SendDroppable(Proto.Mouse, payload); else c.SendAsync(Proto.Mouse, payload);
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
                var payload = Proto.Build(w => { w.Write(vk); w.Write(down); });
                foreach (var c in Targets()) c.SendAsync(Proto.Key, payload);
                return true;
            }
            return false;
        }
    }
}
