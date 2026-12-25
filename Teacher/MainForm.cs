using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Observer.Teacher
{
    class MainForm : Form
    {
        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] static extern int StrCmpLogicalW(string a, string b);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool DeleteFile(string path);

        readonly Dictionary<string, Station> stations = new Dictionary<string, Station>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> connecting = new HashSet<string>();
        readonly Dictionary<Station, ViewerForm> viewers = new Dictionary<Station, ViewerForm>();
        readonly FlowLayoutPanel grid;
        readonly ToolStripStatusLabel status;
        readonly ToolStripButton btnStream;
        readonly ToolStripLabel targetLbl;
        readonly ManualResetEvent kick = new ManualResetEvent(false);
        Broadcaster broadcaster;
        byte[] agentBytes; Version agentVersion;

        public MainForm()
        {
            Text = "Observer — o'qituvchi paneli";
            Font = new Font("Segoe UI", 9.5f);
            WindowState = FormWindowState.Maximized;
            MinimumSize = new Size(800, 500);
            BackColor = Color.FromArgb(30, 30, 30);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            var ts = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, ImageScalingSize = new Size(20, 20), Padding = new Padding(6, 4, 6, 4), Font = new Font("Segoe UI", 10) };
            ToolStripButton B(string text, string tip, Action a)
            {
                var b = new ToolStripButton(text) { ToolTipText = tip, Margin = new Padding(2, 1, 2, 1) };
                b.Click += (s, e) => a();
                ts.Items.Add(b);
                return b;
            }
            targetLbl = new ToolStripLabel { Font = new Font("Segoe UI", 10, FontStyle.Bold), Margin = new Padding(4, 1, 10, 1),
                ToolTipText = "Tugmalar kimga ta'sir qiladi. Hech biri tanlanmasa — HAMMAGA. Tanlash: kompyuterga bosing, Ctrl+bosish — bir nechtasini; bo'sh joyga bosish — tanlovni bekor qilish." };
            targetLbl.Click += (s, e) => ClearSelection();
            ts.Items.Add(targetLbl);
            ts.Items.Add(new ToolStripSeparator());
            B("Qulflash", "Tanlangan (yoki hamma) kompyuterlarni qulflash", LockSelected);
            B("Ochish", "Qulfni ochish", () => ForTargets(c => c.SendAsync(Proto.Unlock, new byte[0]), st => st.Locked = false, "qulfni ochish"));
            B("Xabar", "Xabar yuborish", SendMessage);
            btnStream = B("Ekranimni ko'rsatish", "O'qituvchi ekranini o'quvchilarga namoyish qilish", ToggleStream);
            B("Boshqarish", "Tanlangan kompyuterni katta oynada ko'rish va boshqarish", () => { var st = Selected().FirstOrDefault(s => s.Online); if (st != null) OpenViewer(st); else Info("Avval bitta onlayn kompyuterni tanlang (ustiga bosing)."); });
            B("Hammani boshqarish", "Bitta oynada ishlang — sichqoncha va klaviatura harakatlari barcha (yoki tanlangan) kompyuterlarda bir vaqtda takrorlanadi", ControlAll);
            B("Dasturlar", "Tanlangan kompyuterda ishlayotgan dasturlar: yopish yoki taqiqlash", () => { var st = Selected().FirstOrDefault(s => s.Online); if (st != null) ShowProcs(st); else Info("Avval bitta onlayn kompyuterni tanlang (ustiga bosing)."); });
            ts.Items.Add(new ToolStripSeparator());
            B("O'chirish", "Kompyuterlarni o'chirish", () => Power(0, "o'chirilsinmi"));
            B("Qayta yuklash", "Qayta yuklash", () => Power(1, "qayta yuklansinmi"));
            B("Chiqish", "Foydalanuvchini tizimdan chiqarish", () => Power(2, "tizimdan chiqarilsinmi (log off)"));
            B("Yoqish (WoL)", "Wake-on-LAN bilan yoqish", WakeSelected);
            ts.Items.Add(new ToolStripSeparator());
            B("Bloklash", "Taqiqlangan dasturlar (o'yinlar) ro'yxati", EditBlockList);
            B("Qidirish", "Tarmoqdan kompyuterlarni qayta qidirish", Rescan);
            var more = new ToolStripDropDownButton("Sozlamalar");
            more.DropDownItems.Add("Agent o'rnatish paketini saqlash (USB)...", null, (s, e) => ExportPackage());
            more.DropDownItems.Add("Hamma agentlarni yangilash", null, (s, e) => UpdateAll(true));
            more.DropDownItems.Add(new ToolStripSeparator());
            more.DropDownItems.Add("Yangilanishni tekshirish", null, (s, e) => CheckUpdate(false));
            more.DropDownItems.Add("Yangilanish manzili (server)...", null, (s, e) => SetUpdateUrl());
            more.DropDownItems.Add("Yangilanish paketini tayyorlash (server uchun)...", null, (s, e) => PublishUpdate());
            more.DropDownItems.Add(new ToolStripSeparator());
            more.DropDownItems.Add("Diagnostika hisobotini saqlash", null, (s, e) => SaveDiagnostics());
            more.DropDownItems.Add("Loglar papkasini ochish", null, (s, e) => System.Diagnostics.Process.Start("explorer.exe", "\"" + Path.GetDirectoryName(Log.FilePath) + "\""));
            more.DropDownItems.Add("O'chiq kompyuterlarni ro'yxatdan olib tashlash", null, (s, e) => RemoveOffline());
            more.DropDownItems.Add("Hammasini tanlash", null, (s, e) => { foreach (var st in stations.Values) st.Tile.Selected = true; });
            more.DropDownItems.Add("Tanlovni bekor qilish", null, (s, e) => ClearSelection());
            ts.Items.Add(more);

            grid = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Color.FromArgb(30, 30, 30), Padding = new Padding(6) };
            grid.MouseDown += (s, e) => ClearSelection();
            grid.Resize += (s, e) => Relayout();

            var ss = new StatusStrip();
            status = new ToolStripStatusLabel();
            ss.Items.Add(status);

            Controls.Add(grid);
            Controls.Add(ts);
            Controls.Add(ss);

            foreach (var a in Settings.LoadStations())
            {
                var st = GetOrCreate(a[0]);
                st.Mac = a[1]; st.Ip = a[2];
            }

            if (File.Exists(Settings.AgentExe))
            {
                try { agentVersion = System.Reflection.AssemblyName.GetAssemblyName(Settings.AgentExe).Version; agentBytes = File.ReadAllBytes(Settings.AgentExe); } catch { }
            }

            var timer = new System.Windows.Forms.Timer { Interval = 1000 };
            timer.Tick += (s, e) => UpdateStatus();
            timer.Start();

            Shown += (s, e) =>
            {
                Net.StartDiscovery((ip, d) => BeginInvoke(new Action(() => OnDiscovered(ip, d))), kick);
                Log.W("ma'lum kompyuterlar: " + stations.Count + ", agent fayli: " + (agentVersion != null ? "v" + agentVersion : "yo'q"));
                // also try the last known addresses directly
                foreach (var st in stations.Values.ToList()) if (!string.IsNullOrEmpty(st.Ip)) TryConnect(st.Ip);
                Relayout();
                if (Program.AfterUpdate)
                    Info($"Observer v{Updater.Current.ToString(3)} ga yangilandi.\nO'quvchi kompyuterlaridagi agentlar ulanishi bilan o'zi yangilanadi.");
                else if (!string.IsNullOrWhiteSpace(Updater.Url))
                {
                    var t = new System.Windows.Forms.Timer { Interval = 4000 };
                    t.Tick += (s2, e2) => { t.Stop(); t.Dispose(); CheckUpdate(true); };
                    t.Start();
                }
            };
            FormClosing += (s, e) =>
            {
                broadcaster?.Stop();
                foreach (var st in stations.Values) st.Conn?.Close();
            };
        }

        // ------------------------------------------------ stations / connections
        bool dupNames;

        /// Finds the tile for an agent. Several classroom PCs cloned from one Windows image often share
        /// one computer name, so PCs are told apart by MAC address; a duplicate name gets its IP appended.
        Station StationFor(string name, string mac, string ip)
        {
            if (!string.IsNullOrEmpty(mac))
            {
                var byMac = stations.Values.FirstOrDefault(s => string.Equals(s.Mac, mac, StringComparison.OrdinalIgnoreCase));
                if (byMac != null) return byMac;
                if (stations.TryGetValue(name, out var same) && !string.IsNullOrEmpty(same.Mac))
                {
                    if (!dupNames) Log.W($"BIR XIL NOM: '{name}' ikki kompyuterda ({same.Mac} va {mac}). Kompyuter nomlarini o'zgartiring.");
                    dupNames = true;
                    var st2 = GetOrCreate(name + " (" + ip + ")");
                    st2.Mac = mac;
                    return st2;
                }
            }
            var st = GetOrCreate(name);
            if (!string.IsNullOrEmpty(mac)) st.Mac = mac;
            return st;
        }

        Station GetOrCreate(string name)
        {
            if (stations.TryGetValue(name, out var st)) return st;
            st = new Station { Name = name };
            var tile = new Tile(st) { Size = tileSize };
            st.Tile = tile;
            tile.MouseDown += (s, e) =>
            {
                if (e.Button == MouseButtons.Left)
                {
                    if ((ModifierKeys & Keys.Control) != 0) tile.Selected = !tile.Selected;
                    else { foreach (var o in stations.Values) o.Tile.Selected = o == st; }
                }
                else if (e.Button == MouseButtons.Right)
                {
                    if (!tile.Selected) foreach (var o in stations.Values) o.Tile.Selected = o == st;
                    TileMenu().Show(tile, e.Location);
                }
            };
            tile.DoubleClick += (s, e) => { if (st.Online) OpenViewer(st); };
            stations[name] = st;
            var ordered = stations.Values.OrderBy(x => x.Name, Comparer<string>.Create(StrCmpLogicalW)).ToList();
            grid.Controls.Add(tile);
            grid.Controls.SetChildIndex(tile, ordered.IndexOf(st));
            Relayout();
            return st;
        }

        ContextMenuStrip TileMenu()
        {
            var m = new ContextMenuStrip { Font = new Font("Segoe UI", 10) };
            m.Items.Add("Katta oynada ko'rish / boshqarish", null, (s, e) => { var st = Selected().FirstOrDefault(x => x.Online); if (st != null) OpenViewer(st); });
            m.Items.Add("Ishlayotgan dasturlar...", null, (s, e) => { var st = Selected().FirstOrDefault(x => x.Online); if (st != null) ShowProcs(st); });
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("Qulflash", null, (s, e) => LockSelected());
            m.Items.Add("Qulfni ochish", null, (s, e) => ForTargets(c => c.SendAsync(Proto.Unlock, new byte[0]), st => st.Locked = false, "qulfni ochish"));
            m.Items.Add("Xabar yuborish", null, (s, e) => SendMessage());
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("O'chirish", null, (s, e) => Power(0, "o'chirilsinmi"));
            m.Items.Add("Qayta yuklash", null, (s, e) => Power(1, "qayta yuklansinmi"));
            m.Items.Add("Tizimdan chiqarish", null, (s, e) => Power(2, "tizimdan chiqarilsinmi"));
            m.Items.Add("Yoqish (WoL)", null, (s, e) => WakeSelected());
            m.Closed += (s, e) => BeginInvoke(new Action(m.Dispose));
            return m;
        }

        void OnDiscovered(string ip, string[] d)
        {
            string name = d[1], mac = d[2];
            int before = stations.Count;
            var st = StationFor(name, mac, ip);
            bool isNew = stations.Count != before;
            if (isNew || st.Ip != ip) Log.W($"topildi: {name} {ip} MAC={mac} v{d[3]} foydalanuvchi='{d[4]}'");
            st.LastSeen = DateTime.Now;
            if (!string.IsNullOrEmpty(mac)) st.Mac = mac;
            if (d.Length >= 6)
            {
                st.KeyPrint = d[5];
                string mine = Log.KeyFingerprint(Settings.Key);
                if (d[5] != mine)
                {
                    if (!st.LastError.StartsWith("KALIT")) Log.W($"KALIT MOS EMAS: {name} ({ip}) agent izi={d[5]}, o'qituvchi izi={mine}");
                    st.LastError = $"KALIT MOS EMAS (agent {d[5]} ≠ {mine}) — agentni yangi paket bilan qayta o'rnating";
                    st.Tile.Invalidate();
                    return;
                }
            }
            if (!st.Online) TryConnect(ip);
        }

        void TryConnect(string ip)
        {
            if (connecting.Contains(ip)) return;
            if (stations.Values.Any(s => s.Online && s.Conn.Ip == ip)) return;
            connecting.Add(ip);
            Task.Run(() =>
            {
                var c = new Conn(ip);
                bool ok = c.Connect(Settings.Key);
                BeginInvoke(new Action(() =>
                {
                    connecting.Remove(ip);
                    if (ok) { Attach(c); return; }
                    var st = stations.Values.FirstOrDefault(s => s.Ip == ip);
                    string who = st?.Name ?? ip;
                    if (st != null && !st.Online && st.LastError != c.LastError) { st.LastError = c.LastError; st.Tile.Invalidate(); }
                    Log.Throttled("conn" + ip + c.LastError, $"ulanmadi {who} ({ip}): {c.LastError}", 300);
                }));
            });
        }

        void Attach(Conn c)
        {
            var st = StationFor(c.Info.Name, c.Info.Mac, c.Ip);
            if (st.Online && st.Conn != c) { c.Close(); return; }
            st.Conn = c;
            st.Ip = c.Ip;
            if (!string.IsNullOrEmpty(c.Info.Mac)) st.Mac = c.Info.Mac;
            st.Version = c.Info.Version; st.User = c.Info.User; st.Locked = c.Info.Locked;
            st.LastError = ""; st.DroppedAt = default;
            Log.W($"ulandi: {st.Name} {c.Ip} v{st.Version} foydalanuvchi='{st.User}' qulf={st.Locked}");
            c.HiRes = viewers.ContainsKey(st);
            c.ScreenReceived += (cc, img) => BeginInvoke(new Action(() =>
            {
                if (cc != st.Conn) { img.Dispose(); return; }
                if (cc.HiRes && viewers.TryGetValue(st, out var v)) v.SetImage(img);
                else st.Tile.SetImage(img);
            }));
            c.Closed += cc => BeginInvoke(new Action(() =>
            {
                Log.W($"uzildi: {st.Name} {cc.Ip}: {cc.LastError}");
                if (cc == st.Conn) st.LastError = cc.LastError;
                // not switched off by the teacher -> show when it dropped (cable pulled, agent stopped...)
                if (cc == st.Conn && (DateTime.Now - st.PowerSentAt).TotalMinutes > 3) st.DroppedAt = DateTime.Now;
                st.Tile.ClearImage(); UpdateStatus();
            }));
            c.Start();
            c.EventReceived += (cc, text) => BeginInvoke(new Action(() =>
            {
                Log.W($"hodisa {st.Name}: {text}");
                st.LastEvent = text; st.LastEventAt = DateTime.Now; st.Tile.Invalidate();
            }));
            c.SendAsync(Proto.BlockList, Proto.Build(w => { w.Write(Settings.BlockEnabled); w.Write(Settings.BlockList); }));
            c.SendAsync(Proto.Protect, Proto.Build(w => w.Write(Settings.Protect)));
            broadcaster?.Join(c);
            if (agentBytes != null && Version.TryParse(st.Version, out var v0) && v0 < agentVersion && !st.UpdateSent)
            {
                st.UpdateSent = true;
                Log.W($"avto-yangilash: {st.Name} v{st.Version} -> v{agentVersion}");
                SendUpdate(c);
            }
            st.Tile.Invalidate();
            Settings.SaveStations(stations.Values);
            UpdateStatus();
        }

        void Rescan()
        {
            kick.Set();
            Net.Scan(ip => BeginInvoke(new Action(() => TryConnect(ip))));
            foreach (var st in stations.Values) if (!st.Online && !string.IsNullOrEmpty(st.Ip)) TryConnect(st.Ip);
        }

        // ------------------------------------------------ selection & layout
        IEnumerable<Station> Selected() => stations.Values.Where(s => s.Tile.Selected);

        /// Selected online stations, or all online ones if nothing is selected.
        List<Station> Targets()
        {
            var sel = Selected().ToList();
            return (sel.Count > 0 ? sel : stations.Values.ToList()).Where(s => s.Online).ToList();
        }

        void ForTargets(Action<Conn> a, Action<Station> after = null, [System.Runtime.CompilerServices.CallerMemberName] string what = "")
        {
            Log.W($"buyruq ({what}) -> " + string.Join(", ", Targets().Select(s => s.Name)));
            foreach (var st in Targets()) { a(st.Conn); after?.Invoke(st); st.Tile.Invalidate(); }
        }

        void ClearSelection() { foreach (var s in stations.Values) s.Tile.Selected = false; }

        Size tileSize = new Size(320, 208);

        /// Fits every tile on screen at once. The space for a vertical scrollbar is always reserved,
        /// so a scrollbar appearing/disappearing can never push the last tile onto a hidden row.
        void Relayout()
        {
            int n = Math.Max(1, grid.Controls.Count);
            int aw = grid.Width - grid.Padding.Horizontal - SystemInformation.VerticalScrollBarWidth - 6;
            int ah = grid.Height - grid.Padding.Vertical - 6;
            if (aw < 50 || ah < 50) return;
            const int margin = 8, label = 28;
            int bestW = 0;
            for (int cols = 1; cols <= n; cols++)
            {
                int rows = (n + cols - 1) / cols;
                int w = Math.Min(aw / cols - margin, (int)((ah / rows - margin - label) * 16.0 / 9));
                if (w > bestW) bestW = w;
            }
            bestW = Math.Max(160, bestW);
            tileSize = new Size(bestW, (int)(bestW * 9.0 / 16) + label);
            grid.SuspendLayout();
            foreach (Control c in grid.Controls) c.Size = tileSize;
            grid.ResumeLayout(true);
            grid.AutoScrollPosition = new Point(0, 0);
        }

        void UpdateStatus()
        {
            int on = stations.Values.Count(s => s.Online), sel = Selected().Count();
            targetLbl.Text = sel == 0 ? $"Kimga: HAMMAGA ({on})" : $"Kimga: tanlangan {sel} ta  ✕";
            targetLbl.ForeColor = sel == 0 ? Color.FromArgb(0, 110, 40) : Color.FromArgb(0, 90, 200);
            status.Text = $"Onlayn: {on} / {stations.Count}     Tanlangan: {sel}" + (sel == 0 ? "  (hech biri tanlanmagan — amallar hammaga qo'llanadi)" : "") +
                          (broadcaster != null ? "     Ekran namoyish qilinmoqda" : "") + (Settings.BlockEnabled ? "     Bloklash yoqilgan" : "") + (Settings.Protect ? "     Himoya yoqilgan" : "") +
                          (dupNames ? "     DIQQAT: bir nechta kompyuterning nomi bir xil — nomlarini PC-01, PC-02 ... qilib o'zgartiring" : "");
            foreach (var s in stations.Values) s.Tile.Invalidate();
        }

        // ------------------------------------------------ actions
        void LockSelected()
        {
            var msg = Dialogs.Prompt("Qulflash", "Ekranda ko'rinadigan matn:", "Diqqat! O'qituvchini tinglang.");
            if (msg == null) return;
            ForTargets(c => c.SendAsync(Proto.Lock, Proto.Build(w => w.Write(msg))), st => st.Locked = true);
        }

        void SendMessage()
        {
            var msg = Dialogs.Prompt("Xabar yuborish", "Xabar matni:", "", true);
            if (string.IsNullOrWhiteSpace(msg)) return;
            ForTargets(c => c.SendAsync(Proto.Message, Proto.Build(w => w.Write(msg))));
        }

        void Power(byte action, string what)
        {
            var t = Targets();
            if (t.Count == 0) { Info("Onlayn kompyuter yo'q."); return; }
            if (MessageBox.Show(this, $"{t.Count} ta kompyuter {what}?\n\n" + string.Join(", ", t.Select(s => s.Name)), "Tasdiqlash",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            Log.W($"quvvat buyrug'i {action} -> " + string.Join(", ", t.Select(s => s.Name)));
            foreach (var st in t) { st.PowerSentAt = DateTime.Now; st.Conn.SendAsync(Proto.Power, new[] { action }); }
        }

        void WakeSelected()
        {
            var sel = Selected().ToList();
            var list = (sel.Count > 0 ? sel : stations.Values.ToList()).Where(s => !string.IsNullOrEmpty(s.Mac)).ToList();
            Log.W("WoL -> " + string.Join(", ", list.Select(s => s.Name + "(" + s.Mac + ")")));
            foreach (var st in list) Net.WakeOnLan(st.Mac);
            Info($"{list.Count} ta kompyuterga yoqish signali yuborildi.\nAgar yoqilmasa, BIOS'da Wake-on-LAN yoqilganini tekshiring.");
        }

        void ToggleStream()
        {
            if (broadcaster != null)
            {
                broadcaster.Stop(); broadcaster = null;
                Log.W("ekran namoyishi to'xtadi");
                btnStream.Text = "Ekranimni ko'rsatish";
                foreach (var st in stations.Values) if (st.Conn != null) st.Conn.SlowThumbs = false;
                UpdateStatus();
                return;
            }
            var sel = Selected().Where(s => s.Online).ToList();
            bool all = sel.Count == 0;
            broadcaster = new Broadcaster(all ? null : new HashSet<string>(sel.Select(s => s.Name), StringComparer.OrdinalIgnoreCase));
            broadcaster.StopRequested += () => BeginInvoke(new Action(() => { if (broadcaster != null) ToggleStream(); }));
            foreach (var st in stations.Values.Where(s => s.Online))
            {
                st.Conn.SlowThumbs = true;
                broadcaster.Join(st.Conn);
            }
            broadcaster.Start();
            Log.W("ekran namoyishi boshlandi, " + (all ? "hammaga" : string.Join(", ", sel.Select(s => s.Name))));
            btnStream.Text = "Namoyishni to'xtatish";
            UpdateStatus();
        }

        void ControlAll()
        {
            var t = Targets();
            if (t.Count == 0) { Info("Onlayn kompyuter yo'q."); return; }
            Log.W("hammani boshqarish -> " + string.Join(", ", t.Select(s => s.Name)));
            OpenViewer(t[0], true);
        }

        readonly Dictionary<Station, ProcessForm> procForms = new Dictionary<Station, ProcessForm>();

        void ShowProcs(Station st)
        {
            if (procForms.TryGetValue(st, out var f)) { f.Activate(); return; }
            f = new ProcessForm(st, Ban);
            procForms[st] = f;
            f.FormClosed += (s, e) => procForms.Remove(st);
            f.Show(this);
        }

        /// Adds a program (and the name built into its exe, in case it was renamed) to the block list of every PC.
        void Ban(ProcInfo p)
        {
            var list = Settings.BlockList.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
            foreach (var n in new[] { p.Name, p.Original })
                if (!string.IsNullOrWhiteSpace(n) && !list.Contains(n, StringComparer.OrdinalIgnoreCase)) list.Add(n);
            Settings.BlockList = string.Join("\n", list);
            Settings.BlockEnabled = true;
            Settings.SaveBlock();
            Log.W("taqiqlandi: " + p.Name + (p.Original.Length > 0 ? " / " + p.Original : ""));
            PushBlock();
        }

        void PushBlock()
        {
            foreach (var st in stations.Values.Where(s => s.Online))
            {
                st.Conn.SendAsync(Proto.BlockList, Proto.Build(w => { w.Write(Settings.BlockEnabled); w.Write(Settings.BlockList); }));
                st.Conn.SendAsync(Proto.Protect, Proto.Build(w => w.Write(Settings.Protect)));
            }
            UpdateStatus();
        }

        void OpenViewer(Station st, bool mirror = false)
        {
            if (viewers.TryGetValue(st, out var v)) { v.Activate(); return; }
            v = new ViewerForm(st, Targets, mirror, ShowProcs);
            viewers[st] = v;
            if (st.Conn != null) st.Conn.HiRes = true;
            v.FormClosed += (s, e) => { viewers.Remove(st); if (st.Conn != null) st.Conn.HiRes = false; };
            v.Show(this);
        }

        void EditBlockList()
        {
            if (!Dialogs.BlockList()) return;
            Settings.SaveBlock();
            Log.W("bloklash: yoqilgan=" + Settings.BlockEnabled + " himoya=" + Settings.Protect + " ro'yxat=" + Settings.BlockList.Replace("\n", ","));
            PushBlock();
        }

        void ExportPackage()
        {
            if (!File.Exists(Settings.AgentExe)) { Info("ObserverAgent.exe shu dastur papkasida topilmadi:\n" + Settings.AppDir); return; }
            using (var fb = new FolderBrowserDialog { Description = "Agent paketi saqlanadigan papkani tanlang (masalan, fleshka)" })
            {
                if (fb.ShowDialog(this) != DialogResult.OK) return;
                string dir = Path.Combine(fb.SelectedPath, "ObserverAgent");
                Directory.CreateDirectory(dir);
                string exe = Path.Combine(dir, "ObserverAgent.exe");
                File.Copy(Settings.AgentExe, exe, true);
                DeleteFile(exe + ":Zone.Identifier");
                File.Copy(Settings.KeyFile, Path.Combine(dir, "observer.key"), true);
                File.WriteAllText(Path.Combine(dir, "diagnostika.bat"), "@echo off\r\n\"%~dp0ObserverAgent.exe\" --diag\r\n");
                File.WriteAllText(Path.Combine(dir, "O'QING.txt"),
                    "Observer agentini o'rnatish:\r\n" +
                    "1. Shu papkani o'quvchi kompyuteriga olib boring (fleshka).\r\n" +
                    "2. ObserverAgent.exe ni ikki marta bosing va administrator ruxsatini bering (Ha).\r\n" +
                    "3. \"O'rnatildi\" xabari chiqadi. Tamom — keyingi yangilanishlar tarmoq orqali o'zi keladi.\r\n\r\n" +
                    "DIQQAT: observer.key — maxfiy kalit. Uni o'quvchilarga bermang.\r\n" +
                    "Muammo bo'lsa: diagnostika.bat ni bosing — hisobot shu papkadagi 'loglar' ichiga saqlanadi.\r\n" +
                    "Har o'rnatishdan keyin 'loglar\\ornatish-KOMPYUTER.txt' fayli ham shu yerda qoladi.\r\n" +
                    "O'chirish: administrator cmd da: \"C:\\Program Files\\Observer\\ObserverAgent.exe\" --uninstall\r\n");
                Info("Paket saqlandi:\n" + dir);
            }
        }

        void UpdateAll(bool ask)
        {
            if (agentBytes == null) { Info("ObserverAgent.exe shu dastur papkasida topilmadi."); return; }
            var t = stations.Values.Where(s => s.Online).ToList();
            if (ask && MessageBox.Show(this, $"{t.Count} ta kompyuterdagi agent {agentVersion} versiyaga yangilansinmi?", "Yangilash", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            foreach (var st in t) { st.UpdateSent = true; SendUpdate(st.Conn); }
        }

        void SendUpdate(Conn c) => c.SendAsync(Proto.Update, Proto.Build(w => { w.Write(agentBytes.Length); w.Write(agentBytes); }));

        void RemoveOffline()
        {
            foreach (var st in stations.Values.Where(s => !s.Online).ToList())
            {
                stations.Remove(st.Name);
                grid.Controls.Remove(st.Tile);
                st.Tile.Dispose();
            }
            Settings.SaveStations(stations.Values);
            Relayout();
        }

        void SaveDiagnostics()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("OBSERVER O'QITUVCHI DIAGNOSTIKA  " + DateTime.Now);
            sb.AppendLine(Log.SysInfo());
            sb.AppendLine($"Dastur v{typeof(MainForm).Assembly.GetName().Version}  {Application.ExecutablePath}");
            sb.AppendLine($"Kalit izi: {Log.KeyFingerprint(Settings.Key)}  ({Settings.KeyFile})");
            sb.AppendLine("Agent fayli: " + (agentVersion != null ? Settings.AgentExe + " v" + agentVersion : "TOPILMADI (" + Settings.AgentExe + ")"));
            sb.AppendLine("Bloklash: " + Settings.BlockEnabled + "  Namoyish: " + (broadcaster != null));
            sb.AppendLine().AppendLine("===== Tarmoq =====");
            try { foreach (var (ip, mask) in Net.LocalNets()) sb.AppendLine($"{ip} / {mask}"); } catch (Exception ex) { sb.AppendLine("xato: " + ex.Message); }
            sb.AppendLine().AppendLine("===== Kompyuterlar =====");
            sb.AppendLine("Nomi | Holat | IP | MAC | Versiya | Foydalanuvchi | Kalit izi | Oxirgi ko'rinish | Oxirgi xato");
            foreach (var st in stations.Values.OrderBy(x => x.Name, Comparer<string>.Create(StrCmpLogicalW)))
                sb.AppendLine($"{st.Name} | {(st.Online ? "ONLAYN" : "oflayn")} | {st.Ip} | {st.Mac} | {st.Version} | {st.User} | {st.KeyPrint} | " +
                              $"{(st.LastSeen == default ? "-" : st.LastSeen.ToString("HH:mm:ss"))} | {st.LastError}");
            sb.AppendLine().AppendLine("===== Firewall (ObserverTeacher qoidalari) =====");
            try
            {
                var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("netsh.exe", "advfirewall firewall show rule name=all dir=in verbose")
                { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, StandardOutputEncoding = System.Text.Encoding.GetEncoding(866) });
                var outp = p.StandardOutput.ReadToEnd(); p.WaitForExit(20000);
                var blocks = outp.Replace("\r", "").Split(new[] { "\n\n" }, StringSplitOptions.RemoveEmptyEntries)
                                 .Where(b => b.IndexOf("observer", StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                sb.AppendLine(blocks.Count == 0 ? "ObserverTeacher uchun qoida yo'q (UDP javoblar to'silishi mumkin; 'Qidirish' tugmasi baribir ishlaydi)" : string.Join("\r\n\r\n", blocks));
            }
            catch (Exception ex) { sb.AppendLine("netsh xato: " + ex.Message); }
            sb.AppendLine().AppendLine("===== O'qituvchi logi (oxirgi 400 qator) =====");
            sb.AppendLine(Log.Tail(400));

            string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), $"Observer-diagnostika-{DateTime.Now:yyyyMMdd-HHmm}.txt");
            File.WriteAllText(file, sb.ToString(), System.Text.Encoding.UTF8);
            Log.W("diagnostika saqlandi: " + file);
            Info("Diagnostika ish stoliga saqlandi:\n" + file);
            System.Diagnostics.Process.Start("notepad.exe", "\"" + file + "\"");
        }

        // ------------------------------------------------ self-update
        bool updating;

        void CheckUpdate(bool silent)
        {
            if (updating) return;
            if (string.IsNullOrWhiteSpace(Updater.Url))
            {
                if (silent) return;
                Info("Avval yangilanish manzilini kiriting:\nSozlamalar → \"Yangilanish manzili (server)...\"");
                SetUpdateUrl();
                if (string.IsNullOrWhiteSpace(Updater.Url)) return;
            }
            updating = true;
            status.Text = "Yangilanish tekshirilmoqda...";
            Task.Run(() =>
            {
                try { return (Updater.Fetch(), (Exception)null); }
                catch (Exception ex) { return ((UpdateManifest)null, ex); }
            }).ContinueWith(r => BeginInvoke(new Action(() =>
            {
                var (m, err) = r.Result;
                if (err != null)
                {
                    updating = false;
                    Log.W("yangilanish tekshiruvi: " + err.Message.Replace("\n", " "));
                    if (!silent) MessageBox.Show(this, err.Message, "Yangilanish", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    UpdateStatus();
                    return;
                }
                Log.W($"yangilanish tekshiruvi: serverda v{m.Version}, bu dastur v{Updater.Current}");
                if (m.Ver <= Updater.Current)
                {
                    updating = false;
                    if (!silent) Info($"Sizda eng so'nggi versiya: v{Updater.Current.ToString(3)}");
                    UpdateStatus();
                    return;
                }
                string q = $"Yangi versiya mavjud: v{m.Version}  (sizda v{Updater.Current.ToString(3)})\n\n" +
                           (string.IsNullOrWhiteSpace(m.Notes) ? "" : "Nima yangi:\n" + m.Notes + "\n\n") +
                           "Hozir yangilansinmi? Dastur bir necha soniyaga yopilib, qayta ochiladi.";
                if (MessageBox.Show(this, q, "Yangilanish", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                {
                    updating = false; UpdateStatus(); return;
                }
                InstallUpdate(m);
            })));
        }

        void InstallUpdate(UpdateManifest m)
        {
            Task.Run(() =>
            {
                try { return (Updater.DownloadAndInstall(m, p => BeginInvoke(new Action(() => status.Text = p))), (Exception)null); }
                catch (Exception ex) { return ((string)null, ex); }
            }).ContinueWith(r => BeginInvoke(new Action(() =>
            {
                var (exe, err) = r.Result;
                updating = false;
                if (err != null)
                {
                    Log.W("yangilanish xatosi: " + err);
                    MessageBox.Show(this, "Yangilab bo'lmadi:\n" + err.Message, "Yangilanish", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    UpdateStatus();
                    return;
                }
                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "--after-update " + System.Diagnostics.Process.GetCurrentProcess().Id) { WorkingDirectory = Settings.AppDir, UseShellExecute = false });
                }
                catch (Exception ex)
                {
                    Log.Ex("yangi versiyani ishga tushirish", ex);
                    Info("Yangilanish o'rnatildi. Iltimos, Observer'ni qayta oching.");
                }
                Close();
            })));
        }

        void SetUpdateUrl()
        {
            var u = Dialogs.Prompt("Yangilanish manzili",
                "Yangilanishlar turadigan papka manzili (masalan https://saytingiz.uz/observer):", Updater.Url, false, "Saqlash");
            if (u == null) return;
            try
            {
                if (u.Trim().Length > 0) Updater.ManifestUri(u);
                Updater.Url = u;
                Log.W("yangilanish manzili: " + u);
                if (u.Trim().Length > 0 && Updater.TrustedPublicKey() == null)
                    Info("Manzil saqlandi.\nDIQQAT: imzo tekshiruvi uchun ochiq kalit (yangilanish-ochiq.key) hali yo'q.\n" +
                         "Uni yaratish uchun: Sozlamalar → \"Yangilanish paketini tayyorlash\".");
            }
            catch (Exception ex) { Info("Manzil noto'g'ri: " + ex.Message); }
        }

        void PublishUpdate()
        {
            try
            {
                if (!Updater.HasPrivateKey)
                {
                    if (MessageBox.Show(this,
                        "Yangilanishlarni imzolash uchun maxfiy kalit hali yo'q. Hozir yaratilsinmi?\n\n" +
                        "Kalit faqat shu kompyuterda saqlanadi:\n" + Updater.PrivateKeyFile + "\n\n" +
                        "Uni fleshkaga zaxiralab qo'ying va hech kimga bermang. Yo'qolsa, yangi kalit yaratib,\n" +
                        "o'qituvchi kompyuteriga yangi yangilanish-ochiq.key qo'yish kerak bo'ladi.",
                        "Imzo kaliti", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                    Updater.CreateSigningKey();
                }
                string src;
                using (var fb = new FolderBrowserDialog { Description = "YANGI versiya papkasini tanlang (ichida yangi ObserverTeacher.exe va ObserverAgent.exe bor)" })
                {
                    if (fb.ShowDialog(this) != DialogResult.OK) return;
                    src = fb.SelectedPath;
                }
                var notes = Dialogs.Prompt("Yangilanish", "Nima yangi (ixtiyoriy, o'qituvchiga ko'rsatiladi):", "", true, "Tayyorlash");
                if (notes == null) return;
                string outDir = Updater.BuildPackage(src, notes.Trim(), out var m);
                System.Diagnostics.Process.Start("explorer.exe", "\"" + outDir + "\"");
                Info($"v{m.Version} yangilanish paketi tayyor:\n{outDir}\n\n" +
                     $"Shu papkadagi 3 ta faylni (latest.json, {m.Teacher}, {m.Agent}) serveringizdagi\n" +
                     "yangilanish papkasiga yuklang (eskilarining ustidan).\n\n" +
                     "Manzil: " + (string.IsNullOrWhiteSpace(Updater.Url) ? "(hali kiritilmagan)" : Updater.ManifestUri(Updater.Url).ToString()));
            }
            catch (Exception ex)
            {
                Log.Ex("yangilanish paketi", ex);
                MessageBox.Show(this, ex.Message, "Yangilanish paketi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        void Info(string text) => MessageBox.Show(this, text, "Observer", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
}
