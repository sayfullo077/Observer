using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Observer.Teacher
{
    static class Net
    {
        public static List<(IPAddress ip, IPAddress mask)> LocalNets()
        {
            var list = new List<(IPAddress, IPAddress)>();
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var a in n.GetIPProperties().UnicastAddresses)
                    if (a.Address.AddressFamily == AddressFamily.InterNetwork && a.IPv4Mask != null && !a.Address.ToString().StartsWith("169.254"))
                        list.Add((a.Address, a.IPv4Mask));
            }
            return list;
        }

        public static List<IPAddress> BroadcastAddrs()
        {
            var res = new List<IPAddress> { IPAddress.Broadcast };
            foreach (var (ip, mask) in LocalNets())
            {
                var a = ip.GetAddressBytes(); var m = mask.GetAddressBytes();
                for (int i = 0; i < 4; i++) a[i] = (byte)(a[i] | ~m[i]);
                res.Add(new IPAddress(a));
            }
            return res;
        }

        /// Broadcasts discovery requests forever; calls onReply(ip, name, mac, version, user).
        public static void StartDiscovery(Action<string, string[]> onReply, ManualResetEvent kick)
        {
            var udp = new UdpClient(new IPEndPoint(IPAddress.Any, 0)) { EnableBroadcast = true };
            Log.W("topilish: UDP port " + ((IPEndPoint)udp.Client.LocalEndPoint).Port + ", tarmoqlar: " + string.Join("; ", LocalNets().Select(n => n.ip + "/" + n.mask)) +
                  ", broadcast: " + string.Join(", ", BroadcastAddrs()));
            if (LocalNets().Count == 0) Log.W("DIQQAT: faol IPv4 tarmoq topilmadi — kabel/Wi-Fi ulanganmi?");
            new Thread(() =>
            {
                while (true)
                {
                    try
                    {
                        var ep = new IPEndPoint(IPAddress.Any, 0);
                        var d = Encoding.UTF8.GetString(udp.Receive(ref ep)).Split('|');
                        if (d.Length >= 5 && d[0] == Proto.ReplyMagic) onReply(ep.Address.ToString(), d);
                    }
                    catch (Exception ex) { Log.Throttled("udprecv", "topilish qabul xatosi: " + ex.Message); Thread.Sleep(200); }
                }
            }) { IsBackground = true }.Start();
            new Thread(() =>
            {
                var msg = Encoding.ASCII.GetBytes(Proto.DiscoverMagic);
                while (true)
                {
                    foreach (var b in BroadcastAddrs())
                        try { udp.Send(msg, msg.Length, new IPEndPoint(b, Proto.DiscoveryPort)); }
                        catch (Exception ex) { Log.Throttled("udpsend" + b, "broadcast " + b + " yuborilmadi: " + ex.Message, 600); }
                    kick.WaitOne(4000); kick.Reset();
                }
            }) { IsBackground = true }.Start();
        }

        /// TCP-probes every address of the local /24 (fallback when UDP broadcast is blocked).
        public static void Scan(Action<string> onOpen)
        {
            Log.W("qidirish: lokal /24 tarmoqlarda TCP " + Proto.TcpPort + " tekshirilmoqda");
            foreach (var (ip, _) in LocalNets())
            {
                var b = ip.GetAddressBytes();
                for (int i = 1; i < 255; i++)
                {
                    if (i == b[3]) continue;
                    string addr = $"{b[0]}.{b[1]}.{b[2]}.{i}";
                    Task.Run(async () =>
                    {
                        using (var c = new TcpClient())
                        {
                            var t = c.ConnectAsync(addr, Proto.TcpPort);
                            if (await Task.WhenAny(t, Task.Delay(800)) == t && c.Connected) { Log.W("qidirish: agent porti ochiq " + addr); onOpen(addr); }
                        }
                    });
                }
            }
        }

        public static void WakeOnLan(string mac)
        {
            var hex = new string(mac.Where(Uri.IsHexDigit).ToArray());
            if (hex.Length != 12) return;
            var m = Enumerable.Range(0, 6).Select(i => Convert.ToByte(hex.Substring(i * 2, 2), 16)).ToArray();
            var pkt = new byte[102];
            for (int i = 0; i < 6; i++) pkt[i] = 0xFF;
            for (int i = 1; i <= 16; i++) m.CopyTo(pkt, i * 6);
            using (var u = new UdpClient { EnableBroadcast = true })
                foreach (var b in BroadcastAddrs())
                    foreach (var port in new[] { 9, 7 })
                        try { u.Send(pkt, pkt.Length, new IPEndPoint(b, port)); } catch { }
        }
    }
}
