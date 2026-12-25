using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Observer.Agent
{
    /// Runs as SYSTEM inside the logged-in user's session: network server, screen, lock, input.
    class Worker
    {
        static readonly string Version = typeof(Worker).Assembly.GetName().Version.ToString();
        byte[] key;
        Form ui;                 // hidden window used to marshal to the UI thread
        DesktopThread desk;
        Blocker blocker;
        LockScreen lockScreen;
        StreamScreen streamScreen;
        string lockMessage = "";
        // every connected teacher panel, for pushing events (blocked program, tamper attempt...)
        readonly System.Collections.Generic.List<Action<byte, byte[]>> teachers = new System.Collections.Generic.List<Action<byte, byte[]>>();

        void Report(string text)
        {
            Action<byte, byte[]>[] list;
            lock (teachers) list = teachers.ToArray();
            var p = Proto.Build(w => w.Write(text));
            foreach (var t in list) { try { t(Proto.Event, p); } catch { } }
        }

        /// per-connection state
        class Session { public byte[] LastShotHash; }

        public int Run()
        {
            bool created;
            using (var mutex = new Mutex(true, "Global\\ObserverAgentWorker", out created))
            {
                if (!created) { Log.W("worker already running"); return 0; }
                ScreenCap.SetProcessDPIAware();
                Guard.HardenSelf();
                Log.W($"WORKER v{Version} sessiya={Process.GetCurrentProcess().SessionId} foydalanuvchi='{User()}' MAC={Mac()} {Log.SysInfo()}");
                try { key = Proto.LoadKey(Paths.KeyFile); }
                catch (Exception ex) { Log.Ex("kalitni o'qib bo'lmadi (" + Paths.KeyFile + ") — agentni qayta o'rnating", ex); throw; }
                Log.W("kalit izi=" + Log.KeyFingerprint(key) + "  ekran=" + ScreenCap.ScreenW + "x" + ScreenCap.ScreenH);
                desk = new DesktopThread();
                blocker = new Blocker();
                blocker.Killed += (n, why) => Report((why.StartsWith("himoya") ? "Himoya: yopildi " : "Taqiqlangan dastur yopildi: ") + n + (why.Contains("(") ? " " + why.Substring(why.IndexOf('(')) : ""));
                Guard.WatchService(Report);

                Application.EnableVisualStyles();
                ui = new Form { ShowInTaskbar = false, Opacity = 0, FormBorderStyle = FormBorderStyle.None, Size = new System.Drawing.Size(1, 1) };
                var _ = ui.Handle; // create handle without showing

                new Thread(DiscoveryLoop) { IsBackground = true, Name = "discovery" }.Start();
                new Thread(ListenLoop) { IsBackground = true, Name = "listen" }.Start();
                Application.Run();
                return 0;
            }
        }

        void OnUi(Action a)
        {
            try { ui.BeginInvoke(new MethodInvoker(() => { try { a(); } catch (Exception ex) { Log.W("ui: " + ex); } })); }
            catch (Exception ex) { Log.W("ui post: " + ex.Message); }
        }

        // ---------------- discovery ----------------
        void DiscoveryLoop()
        {
            while (true)
            {
                try
                {
                    using (var udp = new UdpClient())
                    {
                        udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                        udp.Client.Bind(new IPEndPoint(IPAddress.Any, Proto.DiscoveryPort));
                        Log.W("topilish: UDP " + Proto.DiscoveryPort + " tinglanmoqda");
                        while (true)
                        {
                            var ep = new IPEndPoint(IPAddress.Any, 0);
                            var data = udp.Receive(ref ep);
                            if (Encoding.ASCII.GetString(data) != Proto.DiscoverMagic) continue;
                            Log.Throttled("disc" + ep.Address, "topilish so'rovi keldi: " + ep + " (javob yuborildi)", 600);
                            var reply = Encoding.UTF8.GetBytes(string.Join("|", Proto.ReplyMagic, Environment.MachineName, Mac(), Version, User(), Log.KeyFingerprint(key)));
                            udp.Send(reply, reply.Length, ep);
                        }
                    }
                }
                catch (Exception ex) { Log.Throttled("discerr", "XATO topilish (UDP " + Proto.DiscoveryPort + "): " + ex.Message + " — port band yoki firewall"); Thread.Sleep(3000); }
            }
        }

        static string User() => Native.SessionUser(Process.GetCurrentProcess().SessionId);

        static string Mac()
        {
            try
            {
                var nics = NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback
                                && n.GetIPProperties().UnicastAddresses.Any(a => a.Address.AddressFamily == AddressFamily.InterNetwork))
                    .OrderByDescending(n => n.GetIPProperties().GatewayAddresses.Count > 0)
                    .ThenByDescending(n => n.NetworkInterfaceType == NetworkInterfaceType.Ethernet);
                var nic = nics.FirstOrDefault();
                if (nic == null) return "";
                return string.Join("-", nic.GetPhysicalAddress().GetAddressBytes().Select(b => b.ToString("X2")));
            }
            catch { return ""; }
        }

        // ---------------- TCP server ----------------
        void ListenLoop()
        {
            while (true)
            {
                try
                {
                    var l = new TcpListener(IPAddress.Any, Proto.TcpPort);
                    l.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                    l.Start();
                    Log.W("boshqaruv: TCP " + Proto.TcpPort + " tinglanmoqda");
                    while (true)
                    {
                        var c = l.AcceptTcpClient();
                        new Thread(() => Serve(c)) { IsBackground = true, Name = "client" }.Start();
                    }
                }
                catch (Exception ex) { Log.Throttled("listenerr", "XATO TCP " + Proto.TcpPort + " ochilmadi: " + ex.Message + " — port boshqa dastur tomonidan bandmi?"); Thread.Sleep(3000); }
            }
        }

        void Serve(TcpClient c)
        {
            string who = c.Client.RemoteEndPoint?.ToString();
            var wlock = new object();
            Action<byte, byte[]> send = null;
            try
            {
                c.NoDelay = true;
                c.SendTimeout = 15000;
                var s = c.GetStream();
                // challenge / response
                var challenge = new byte[32];
                using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(challenge);
                Proto.WriteFrame(s, Proto.Challenge, challenge);
                c.ReceiveTimeout = 10000;
                Proto.ReadFrame(s, out var t, out var resp);
                if (t != Proto.Auth || !Proto.FixedEquals(resp, Proto.AuthResponse(key, challenge)))
                {
                    Log.W("RAD ETILDI " + who + ": kalit mos emas (o'qituvchi kaliti boshqa). Agent kalit izi=" + Log.KeyFingerprint(key));
                    return;
                }
                c.ReceiveTimeout = 0;
                Log.W("o'qituvchi ulandi " + who);
                send = (type, p) => { lock (wlock) Proto.WriteFrame(s, type, p); };
                var session = new Session();
                lock (teachers) teachers.Add(send);
                send(Proto.Info, Proto.Build(w =>
                {
                    w.Write(Environment.MachineName); w.Write(Mac()); w.Write(Version); w.Write(User());
                    w.Write(lockScreen != null); w.Write(blocker.Enabled);
                }));

                while (true)
                {
                    Proto.ReadFrame(s, out var type, out var p);
                    Handle(type, p, send, session);
                }
            }
            catch (Exception ex) when (ex is IOException || ex is SocketException || ex is ObjectDisposedException)
            {
                Log.W("aloqa uzildi " + who + ": " + (ex.InnerException?.Message ?? ex.Message));
            }
            catch (Exception ex) { Log.W("client " + who + ": " + ex); }
            finally
            {
                lock (teachers) teachers.Remove(send);
                try { c.Close(); } catch { }
            }
        }

        /// Programs running in the student's session (not Windows' own background services).
        byte[] ProcessList()
        {
            var rows = new System.Collections.Generic.List<(int pid, string name, string title, long mem, string path, string desc, string orig)>();
            int mySession = Process.GetCurrentProcess().SessionId;
            foreach (var pr in Process.GetProcesses())
            {
                try
                {
                    if (pr.SessionId != mySession) continue;
                    string path = Native.ImagePath(pr.Id);
                    if (path.EndsWith("\\ObserverAgent.exe", StringComparison.OrdinalIgnoreCase)) continue;
                    string title = ""; try { title = pr.MainWindowTitle; } catch { }
                    string desc = "";
                    try { if (path.Length > 0) desc = FileVersionInfo.GetVersionInfo(path).FileDescription ?? ""; } catch { }
                    var ids = blocker.FileIds(path);
                    long mem = 0; try { mem = pr.WorkingSet64; } catch { }
                    rows.Add((pr.Id, pr.ProcessName, title, mem, path, desc.Trim(), ids.FirstOrDefault() ?? ""));
                }
                catch { }
                finally { pr.Dispose(); }
            }
            return Proto.Build(w =>
            {
                w.Write(rows.Count);
                foreach (var x in rows) { w.Write(x.pid); w.Write(x.name); w.Write(x.title); w.Write(x.mem); w.Write(x.path); w.Write(x.desc); w.Write(x.orig); }
            });
        }

        static string CmdName(byte t) => t switch
        {
            Proto.Lock => "qulflash", Proto.Unlock => "qulfni ochish", Proto.Power => "quvvat", Proto.Message => "xabar",
            Proto.StreamStart => "namoyish boshlandi", Proto.StreamStop => "namoyish to'xtadi", Proto.BlockList => "bloklash ro'yxati",
            Proto.Update => "yangilanish", Proto.Protect => "himoya rejimi", Proto.KillProc => "dasturni yopish", _ => "tur " + t
        };

        void Handle(byte type, byte[] p, Action<byte, byte[]> send, Session session)
        {
            var r = Proto.Reader(p);
            if (type != Proto.GetScreen && type != Proto.Mouse && type != Proto.Key && type != Proto.StreamFrame && type != Proto.Ping && type != Proto.GetProcs)
                Log.W("buyruq: " + CmdName(type));
            switch (type)
            {
                case Proto.Ping: send(Proto.Pong, new byte[0]); break;

                case Proto.GetScreen:
                {
                    int maxW = r.ReadInt32(), q = r.ReadInt32();
                    int w = 0, h = 0; byte[] jpg;
                    try { jpg = desk.Invoke(() => ScreenCap.CaptureJpeg(maxW, q, out w, out h)); }
                    catch (Exception ex) { Log.Throttled("cap", "XATO ekranni olish: " + ex.Message, 300); jpg = new byte[0]; }
                    // unchanged screen: send an empty picture, the teacher keeps the previous one (saves network)
                    if (jpg.Length > 0)
                    {
                        byte[] hash;
                        using (var md5 = System.Security.Cryptography.MD5.Create()) hash = md5.ComputeHash(jpg);
                        if (session.LastShotHash != null && Proto.FixedEquals(hash, session.LastShotHash)) jpg = new byte[0];
                        else session.LastShotHash = hash;
                    }
                    send(Proto.Screen, Proto.Build(bw => { bw.Write(w); bw.Write(h); bw.Write(jpg.Length); bw.Write(jpg); }));
                    break;
                }

                case Proto.Lock:
                {
                    lockMessage = r.ReadString();
                    OnUi(() => { if (lockScreen == null) lockScreen = new LockScreen(lockMessage); else lockScreen.SetMessage(lockMessage); });
                    break;
                }
                case Proto.Unlock:
                    OnUi(() => { lockScreen?.Close(); lockScreen = null; });
                    break;

                case Proto.Power:
                {
                    byte a = r.ReadByte();
                    Log.W("power " + a);
                    if (a == 2) Native.WTSLogoffSession(IntPtr.Zero, Process.GetCurrentProcess().SessionId, false);
                    else Process.Start(new ProcessStartInfo("shutdown.exe", a == 1 ? "/r /f /t 0" : "/s /f /t 0") { UseShellExecute = false, CreateNoWindow = true });
                    break;
                }

                case Proto.Message:
                {
                    string text = r.ReadString();
                    OnUi(() => MessageWindow.Show(text));
                    break;
                }

                case Proto.Mouse:
                {
                    byte kind = r.ReadByte(), btn = r.ReadByte(); float x = r.ReadSingle(), y = r.ReadSingle(); int d = r.ReadInt32();
                    desk.Post(() => DesktopThread.Mouse(kind, btn, x, y, d));
                    break;
                }
                case Proto.Key:
                {
                    ushort vk = r.ReadUInt16(); bool down = r.ReadBoolean();
                    desk.Post(() => DesktopThread.Key(vk, down));
                    break;
                }

                case Proto.StreamStart:
                {
                    string title = r.ReadString();
                    OnUi(() =>
                    {
                        if (streamScreen != null) return;
                        streamScreen = new StreamScreen(title);
                        streamScreen.TimedOut += () => { streamScreen?.Close(); streamScreen = null; };
                    });
                    break;
                }
                case Proto.StreamFrame:
                {
                    var jpg = p;
                    OnUi(() => streamScreen?.Frame(jpg));
                    break;
                }
                case Proto.StreamStop:
                    OnUi(() => { streamScreen?.Close(); streamScreen = null; });
                    break;

                case Proto.BlockList:
                {
                    bool en = r.ReadBoolean(); string list = r.ReadString();
                    blocker.Set(en, list);
                    break;
                }

                case Proto.Protect:
                    blocker.SetProtect(r.ReadBoolean());
                    break;

                case Proto.GetProcs:
                    send(Proto.Procs, ProcessList());
                    break;

                case Proto.KillProc:
                {
                    int pid = r.ReadInt32(); string name = r.ReadString();
                    try
                    {
                        using (var pr = Process.GetProcessById(pid))
                        {
                            if (!string.Equals(pr.ProcessName, name, StringComparison.OrdinalIgnoreCase) || pr.SessionId == 0) break;
                            pr.Kill();
                            Log.W("o'qituvchi yopdi: " + name + " pid=" + pid);
                        }
                    }
                    catch (Exception ex) { Log.W("yopib bo'lmadi " + name + ": " + ex.Message); }
                    break;
                }

                case Proto.Update:
                {
                    int len = r.ReadInt32();
                    var exe = r.ReadBytes(len);
                    Log.W("update received " + len + " bytes");
                    Updater.Stage(exe);
                    break;
                }
            }
        }
    }
}
