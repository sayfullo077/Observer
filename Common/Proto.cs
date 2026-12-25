using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Observer
{
    public static class Proto
    {
        public const int DiscoveryPort = 47810;
        public const int TcpPort = 47811;
        public const string DiscoverMagic = "OBSERVER-DISCOVER-1";
        public const string ReplyMagic = "OBSERVER-HERE-1";

        // teacher -> agent
        public const byte GetScreen = 1, Lock = 2, Unlock = 3, Power = 4, Message = 5, Mouse = 6, Key = 7,
            StreamStart = 8, StreamFrame = 9, StreamStop = 10, BlockList = 11, Update = 12, Ping = 13,
            GetProcs = 14, KillProc = 15, Protect = 16;   // v1.2
        // agent -> teacher
        public const byte Screen = 101, Info = 102, Pong = 103, Procs = 104, Event = 105;
        // handshake
        public const byte Challenge = 200, Auth = 201;

        public const int MaxFrame = 64 * 1024 * 1024;

        public static void WriteFrame(Stream s, byte type, byte[] payload)
        {
            int len = 1 + (payload?.Length ?? 0);
            var buf = new byte[4 + len];
            BitConverter.GetBytes(len).CopyTo(buf, 0);
            buf[4] = type;
            if (payload != null) Buffer.BlockCopy(payload, 0, buf, 5, payload.Length);
            s.Write(buf, 0, buf.Length);
            s.Flush();
        }

        public static void ReadFrame(Stream s, out byte type, out byte[] payload)
        {
            var hdr = new byte[4];
            ReadExact(s, hdr, 4);
            int len = BitConverter.ToInt32(hdr, 0);
            if (len < 1 || len > MaxFrame) throw new IOException("bad frame length " + len);
            var body = new byte[len];
            ReadExact(s, body, len);
            type = body[0];
            payload = new byte[len - 1];
            Buffer.BlockCopy(body, 1, payload, 0, len - 1);
        }

        static void ReadExact(Stream s, byte[] buf, int count)
        {
            int off = 0;
            while (off < count)
            {
                int n = s.Read(buf, off, count - off);
                if (n <= 0) throw new EndOfStreamException();
                off += n;
            }
        }

        public static byte[] AuthResponse(byte[] key, byte[] challenge)
        {
            using (var h = new HMACSHA256(key))
            {
                var data = new byte[challenge.Length + 7];
                challenge.CopyTo(data, 0);
                Encoding.ASCII.GetBytes("teacher").CopyTo(data, challenge.Length);
                return h.ComputeHash(data);
            }
        }

        public static bool FixedEquals(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int d = 0;
            for (int i = 0; i < a.Length; i++) d |= a[i] ^ b[i];
            return d == 0;
        }

        public static byte[] Build(Action<BinaryWriter> w)
        {
            using (var ms = new MemoryStream())
            using (var bw = new BinaryWriter(ms, Encoding.UTF8))
            {
                w(bw);
                bw.Flush();
                return ms.ToArray();
            }
        }

        public static BinaryReader Reader(byte[] p) => new BinaryReader(new MemoryStream(p), Encoding.UTF8);

        public static byte[] LoadKey(string path)
        {
            var txt = File.ReadAllText(path).Trim();
            var k = Convert.FromBase64String(txt);
            if (k.Length < 16) throw new InvalidDataException("key too short");
            return k;
        }

        public static string NewKeyText()
        {
            var k = new byte[32];
            using (var r = RandomNumberGenerator.Create()) r.GetBytes(k);
            return Convert.ToBase64String(k);
        }
    }
}
