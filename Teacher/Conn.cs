using System;
using System.Drawing;
using System.IO;
using System.Net.Sockets;
using System.Threading;

namespace Observer.Teacher
{
    class ProcInfo { public int Pid; public string Name, Title, Path, Desc, Original; public long Mem; }

    class AgentInfo { public string Name, Mac, Version, User; public bool Locked, BlockEnabled; }

    /// One authenticated TCP connection to a student agent.
    class Conn
    {
        public readonly string Ip;
        TcpClient client;
        NetworkStream stream;
        readonly object wlock = new object();
        readonly AutoResetEvent screenArrived = new AutoResetEvent(false);
        volatile bool closed;
        int asyncBusy, closeFlag;

        public volatile bool HiRes;      // enlarged viewer is open
        public volatile bool SlowThumbs; // e.g. while streaming
        public AgentInfo Info;
        public string LastError = "";
        public int ScreenW, ScreenH;

        public event Action<Conn> InfoReceived;
        public event Action<Conn, Image> ScreenReceived;
        public event Action<Conn> Closed;
        public event Action<Conn, System.Collections.Generic.List<ProcInfo>> ProcsReceived;
        public event Action<Conn, string> EventReceived;

        public Conn(string ip) { Ip = ip; }
        public bool Alive => !closed;

        public bool Connect(byte[] key)
        {
            string stage = "ulanish";
            try
            {
                client = new TcpClient { NoDelay = true, SendTimeout = 8000 };
                var ar = client.BeginConnect(Ip, Proto.TcpPort, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(2000)) { client.Close(); closed = true; LastError = "javob yo'q (kompyuter o'chiq, tarmoqda emas yoki firewall to'smoqda)"; return false; }
                stage = "ulanish";
                client.EndConnect(ar);
                stage = "kalit tekshiruvi";
                stream = client.GetStream();
                client.ReceiveTimeout = 8000;
                Proto.ReadFrame(stream, out var t, out var challenge);
                if (t != Proto.Challenge) throw new IOException("protocol");
                Proto.WriteFrame(stream, Proto.Auth, Proto.AuthResponse(key, challenge));
                stage = "kalit";
                Proto.ReadFrame(stream, out t, out var info);   // agent closes the socket if the key is wrong
                stage = "info";
                if (t != Proto.Info) throw new IOException("protocol");
                var r = Proto.Reader(info);
                Info = new AgentInfo { Name = r.ReadString(), Mac = r.ReadString(), Version = r.ReadString(), User = r.ReadString(), Locked = r.ReadBoolean(), BlockEnabled = r.ReadBoolean() };
                client.ReceiveTimeout = 0;
                return true;
            }
            catch (Exception ex)
            {
                var se = ex as SocketException ?? ex.InnerException as SocketException;
                if (se != null && se.SocketErrorCode == SocketError.ConnectionRefused) LastError = "agent ishlamayapti (port 47811 yopiq) — xizmat to'xtaganmi?";
                else if (stage == "kalit") LastError = "KALIT MOS EMAS — agentni yangi paket bilan qayta o'rnating";
                else LastError = stage + ": " + ex.Message;
                try { client?.Close(); } catch { }
                closed = true; return false;
            }
        }

        public void Start()
        {
            new Thread(ReadLoop) { IsBackground = true }.Start();
            new Thread(PollLoop) { IsBackground = true }.Start();
            InfoReceived?.Invoke(this);
        }

        void ReadLoop()
        {
            try
            {
                while (!closed)
                {
                    Proto.ReadFrame(stream, out var type, out var p);
                    if (type == Proto.Screen)
                    {
                        var r = Proto.Reader(p);
                        ScreenW = r.ReadInt32(); ScreenH = r.ReadInt32();
                        int len = r.ReadInt32();
                        var jpg = r.ReadBytes(len);
                        screenArrived.Set();
                        if (len > 0)
                        {
                            Image img = null;
                            try { img = Image.FromStream(new MemoryStream(jpg)); } catch { }
                            if (img != null) ScreenReceived?.Invoke(this, img);
                        }
                    }
                    else if (type == Proto.Procs)
                    {
                        var r = Proto.Reader(p);
                        int n = r.ReadInt32();
                        var list = new System.Collections.Generic.List<ProcInfo>(n);
                        for (int i = 0; i < n; i++)
                            list.Add(new ProcInfo { Pid = r.ReadInt32(), Name = r.ReadString(), Title = r.ReadString(), Mem = r.ReadInt64(), Path = r.ReadString(), Desc = r.ReadString(), Original = r.ReadString() });
                        ProcsReceived?.Invoke(this, list);
                    }
                    else if (type == Proto.Event)
                        EventReceived?.Invoke(this, Proto.Reader(p).ReadString());
                }
            }
            catch (Exception ex) { if (!closed) LastError = "aloqa uzildi: " + (ex.InnerException?.Message ?? ex.Message); }
            Close();
        }

        void PollLoop()
        {
            while (!closed)
            {
                bool hi = HiRes;
                if (!Send(Proto.GetScreen, Proto.Build(w => { w.Write(hi ? 1920 : 400); w.Write(hi ? 70 : 45); }))) break;
                if (!screenArrived.WaitOne(15000)) { LastError = "15 soniya javob yo'q (kompyuter qotib qolgan yoki tarmoq uzilgan)"; Close(); break; }
                int wait = hi ? 60 : SlowThumbs ? 3000 : 1000;
                for (int i = 0; i < wait / 50 && !closed && HiRes == hi; i++) Thread.Sleep(50);
            }
        }

        public bool Send(byte type, byte[] payload)
        {
            if (closed) return false;
            try { lock (wlock) Proto.WriteFrame(stream, type, payload); return true; }
            catch (Exception ex) { if (!closed) LastError = "yuborishda xato: " + (ex.InnerException?.Message ?? ex.Message); Close(); return false; }
        }

        /// Fire-and-forget send that drops the message if the previous one is still being sent (for video frames).
        public void SendDroppable(byte type, byte[] payload)
        {
            if (closed || Interlocked.CompareExchange(ref asyncBusy, 1, 0) != 0) return;
            ThreadPool.QueueUserWorkItem(_ => { try { Send(type, payload); } finally { asyncBusy = 0; } });
        }

        public void SendAsync(byte type, byte[] payload) => ThreadPool.QueueUserWorkItem(_ => Send(type, payload));

        public void Close()
        {
            if (Interlocked.Exchange(ref closeFlag, 1) == 1) return;
            closed = true;
            try { client?.Close(); } catch { }
            client = null;
            screenArrived.Set();
            Closed?.Invoke(this);
        }
    }

    /// A student PC (known by name), online or offline.
    class Station
    {
        public string Name, Mac = "", Ip = "", Version = "", User = "";
        public bool Locked;
        public Conn Conn;
        public Tile Tile;
        public bool Online => Conn != null && Conn.Alive;
        public bool UpdateSent;
        public string LastError = "", KeyPrint = "";
        public DateTime LastSeen;
        public string LastEvent = ""; public DateTime LastEventAt, DroppedAt, PowerSentAt;
    }
}
