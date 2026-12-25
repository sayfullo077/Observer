using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Observer.Teacher
{
    /// Programs running on one student PC: close them or forbid them on every PC.
    class ProcessForm : Form
    {
        readonly Station st;
        readonly ListView lv;
        readonly CheckBox onlyWindows;
        readonly Label info;
        readonly Action<ProcInfo> ban;
        List<ProcInfo> last = new List<ProcInfo>();
        readonly Timer timer = new Timer { Interval = 4000 };
        Conn hooked;

        public ProcessForm(Station st, Action<ProcInfo> ban)
        {
            this.st = st; this.ban = ban;
            Text = st.Name + " — ishlayotgan dasturlar";
            Size = new Size(980, 640);
            StartPosition = FormStartPosition.CenterParent;
            Font = new Font("Segoe UI", 10);
            MinimumSize = new Size(700, 400);

            lv = new ListView { Dock = DockStyle.Fill, View = View.Details, ShowItemToolTips = true, FullRowSelect = true, HideSelection = false, MultiSelect = true };
            lv.Columns.Add("Dastur", 170);
            lv.Columns.Add("Oyna nomi", 330);
            lv.Columns.Add("Tavsif", 230);
            lv.Columns.Add("Xotira", 90, HorizontalAlignment.Right);
            lv.Columns.Add("PID", 70, HorizontalAlignment.Right);

            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 50, Padding = new Padding(8), FlowDirection = FlowDirection.LeftToRight };
            Button Btn(string t, Action a, Color? back = null)
            {
                var b = new Button { Text = t, AutoSize = true, Height = 32, Margin = new Padding(4, 0, 4, 0) };
                if (back != null) { b.BackColor = back.Value; b.ForeColor = Color.White; b.FlatStyle = FlatStyle.Flat; }
                b.Click += (s, e) => a();
                bar.Controls.Add(b);
                return b;
            }
            Btn("Yopish", () => CloseSelected(false));
            Btn("Yopish va hamma kompyuterda taqiqlash", () => CloseSelected(true), Color.FromArgb(200, 40, 40));
            Btn("Yangilash", Request);
            onlyWindows = new CheckBox { Text = "Faqat oynasi bor dasturlar", Checked = true, AutoSize = true, Margin = new Padding(16, 6, 4, 0) };
            onlyWindows.CheckedChanged += (s, e) => Fill();
            bar.Controls.Add(onlyWindows);
            info = new Label { AutoSize = true, Margin = new Padding(16, 8, 4, 0), ForeColor = Color.DimGray };
            bar.Controls.Add(info);

            Controls.Add(lv);
            Controls.Add(bar);

            timer.Tick += (s, e) => Request();
            Shown += (s, e) => { Request(); timer.Start(); };
            FormClosed += (s, e) => { timer.Stop(); timer.Dispose(); if (hooked != null) hooked.ProcsReceived -= OnProcs; };
        }

        void Request()
        {
            var c = st.Conn;
            if (c == null || !st.Online) { info.Text = "Kompyuter oflayn"; return; }
            if (hooked != c) { if (hooked != null) hooked.ProcsReceived -= OnProcs; c.ProcsReceived += OnProcs; hooked = c; }
            if (c.Info != null && Version.TryParse(c.Info.Version, out var v) && v < new Version(1, 2))
            { info.Text = "Agent eski (v" + c.Info.Version + ") — yangilanishini kuting"; return; }
            c.SendAsync(Proto.GetProcs, new byte[0]);
        }

        void OnProcs(Conn c, List<ProcInfo> list)
        {
            try { BeginInvoke(new Action(() => { last = list; Fill(); })); } catch { }
        }

        void Fill()
        {
            var sel = new HashSet<int>(lv.SelectedItems.Cast<ListViewItem>().Select(i => ((ProcInfo)i.Tag).Pid));
            var rows = last.Where(p => !onlyWindows.Checked || p.Title.Length > 0)
                           .OrderByDescending(p => p.Title.Length > 0).ThenByDescending(p => p.Mem).ToList();
            lv.BeginUpdate();
            lv.Items.Clear();
            foreach (var p in rows)
            {
                string name = p.Name + (p.Original.Length > 0 && !p.Original.Equals(p.Name, StringComparison.OrdinalIgnoreCase) ? "  (asli: " + p.Original + ")" : "");
                var it = new ListViewItem(new[] { name, p.Title, p.Desc, (p.Mem / 1048576) + " MB", p.Pid.ToString() }) { Tag = p, ToolTipText = p.Path };
                if (p.Original.Length > 0 && !p.Original.Equals(p.Name, StringComparison.OrdinalIgnoreCase)) it.ForeColor = Color.OrangeRed;
                it.Selected = sel.Contains(p.Pid);
                lv.Items.Add(it);
            }
            lv.EndUpdate();
            info.Text = $"{rows.Count} ta ko'rsatilgan, jami {last.Count} ta jarayon · {DateTime.Now:HH:mm:ss}";
        }

        void CloseSelected(bool forbid)
        {
            var items = lv.SelectedItems.Cast<ListViewItem>().Select(i => (ProcInfo)i.Tag).ToList();
            if (items.Count == 0) { MessageBox.Show(this, "Avval ro'yxatdan dasturni tanlang.", "Observer"); return; }
            string names = string.Join(", ", items.Select(p => p.Name).Distinct());
            if (forbid && MessageBox.Show(this, names + "\n\nBu dastur(lar) yopilib, BARCHA kompyuterlarda taqiqlansinmi?\n(Bloklash ro'yxatiga qo'shiladi; keyin \"Bloklash\" oynasidan olib tashlash mumkin.)",
                    "Taqiqlash", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            foreach (var p in items)
            {
                st.Conn?.SendAsync(Proto.KillProc, Proto.Build(w => { w.Write(p.Pid); w.Write(p.Name); }));
                if (forbid) ban?.Invoke(p);
            }
            Log.W($"{st.Name}: yopildi{(forbid ? " va taqiqlandi" : "")}: {names}");
            last.RemoveAll(p => items.Any(x => x.Pid == p.Pid));
            Fill();
        }
    }
}
