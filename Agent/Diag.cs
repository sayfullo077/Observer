using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.ServiceProcess;
using System.Text;
using System.Windows.Forms;

namespace Observer.Agent
{
    /// "ObserverAgent.exe --diag": collects everything needed to find why an agent does not work.
    static class Diag
    {
        public static void Run()
        {
            var sb = new StringBuilder();
            void H(string t) => sb.AppendLine().AppendLine("===== " + t + " =====");
            void Try(string name, Action a) { try { a(); } catch (Exception ex) { sb.AppendLine($"{name}: XATO {ex.Message}"); } }

            sb.AppendLine("OBSERVER AGENT DIAGNOSTIKA  " + DateTime.Now);
            sb.AppendLine(Log.SysInfo());
            sb.AppendLine("Bu exe: " + Application.ExecutablePath + " v" + typeof(Diag).Assembly.GetName().Version);

            H("O'rnatilgan fayllar");
            Try("exe", () =>
            {
                sb.AppendLine($"{Paths.InstalledExe}: " + (File.Exists(Paths.InstalledExe)
                    ? "BOR, v" + System.Reflection.AssemblyName.GetAssemblyName(Paths.InstalledExe).Version : "YO'Q (agent o'rnatilmagan)"));
            });
            Try("kalit", () =>
            {
                sb.AppendLine($"{Paths.KeyFile}: " + (File.Exists(Paths.KeyFile)
                    ? "BOR, izi=" + Log.KeyFingerprint(Proto.LoadKey(Paths.KeyFile)) + "  (o'qituvchi panelidagi iz bilan bir xil bo'lishi kerak)"
                    : "YO'Q"));
            });

            H("Windows xizmati");
            Try("xizmat", () =>
            {
                var sc = ServiceController.GetServices().FirstOrDefault(x => x.ServiceName == Paths.ServiceName);
                sb.AppendLine(sc == null ? "Xizmat YO'Q" : $"Holati={sc.Status} Ishga tushish={sc.StartType}");
            });
            Try("sessiya", () =>
            {
                uint sid = Native.WTSGetActiveConsoleSessionId();
                sb.AppendLine($"Faol konsol sessiyasi={sid} foydalanuvchi='{Native.SessionUser((int)sid)}'");
            });
            Try("jarayonlar", () =>
            {
                foreach (var p in Process.GetProcessesByName("ObserverAgent"))
                    sb.AppendLine($"Jarayon pid={p.Id} sessiya={p.SessionId} boshlangan={SafeStart(p)}" + (p.Id == Process.GetCurrentProcess().Id ? " (bu diagnostika)" : ""));
            });

            H("Tarmoq");
            Try("tarmoq", () =>
            {
                foreach (var n in NetworkInterface.GetAllNetworkInterfaces().Where(n => n.NetworkInterfaceType != NetworkInterfaceType.Loopback))
                {
                    var ip = n.GetIPProperties();
                    sb.AppendLine($"{n.Name} [{n.NetworkInterfaceType}] {n.OperationalStatus} MAC={n.GetPhysicalAddress()} " +
                        "IP=" + string.Join(",", ip.UnicastAddresses.Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork).Select(a => a.Address + "/" + a.IPv4Mask)) +
                        " shlyuz=" + string.Join(",", ip.GatewayAddresses.Select(g => g.Address)));
                }
            });
            sb.AppendLine("--- Tarmoq profili (Public bo'lsa ham qoida ishlaydi):");
            sb.AppendLine(Cmd("powershell.exe", "-NoProfile -Command \"Get-NetConnectionProfile | Format-Table Name,InterfaceAlias,NetworkCategory -AutoSize | Out-String -Width 200\""));
            sb.AppendLine("--- Portlar (47810 UDP va 47811 TCP 'LISTENING' bo'lishi kerak):");
            sb.AppendLine(string.Join("\r\n", Cmd("netstat.exe", "-ano").Split('\n').Where(l => l.Contains(":4781")).Select(l => l.TrimEnd())));

            H("Firewall");
            sb.AppendLine(Cmd("netsh.exe", "advfirewall firewall show rule name=\"Observer Agent\" verbose"));
            sb.AppendLine(Cmd("netsh.exe", "advfirewall show allprofiles state"));

            H("Agent logi (oxirgi 250 qator)");
            sb.AppendLine(Log.Tail(250));

            string text = sb.ToString();
            string name = $"diagnostika-{Environment.MachineName}-{DateTime.Now:yyyyMMdd-HHmm}.txt";
            string saved = null;
            foreach (var dir in new[] { Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "loglar"), Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) })
            {
                try { Directory.CreateDirectory(dir); File.WriteAllText(Path.Combine(dir, name), text, Encoding.UTF8); saved = Path.Combine(dir, name); break; }
                catch { }
            }
            if (saved != null) Process.Start("notepad.exe", "\"" + saved + "\"");
            MessageBox.Show(saved != null ? "Diagnostika saqlandi:\n" + saved : "Diagnostikani saqlab bo'lmadi.", "Observer agent");
        }

        static string SafeStart(Process p) { try { return p.StartTime.ToString("HH:mm:ss"); } catch { return "?"; } }

        static string Cmd(string exe, string args)
        {
            try
            {
                var p = Process.Start(new ProcessStartInfo(exe, args) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.GetEncoding(866) });
                string o = p.StandardOutput.ReadToEnd();
                p.WaitForExit(20000);
                return o.Trim();
            }
            catch (Exception ex) { return $"({exe} ishlamadi: {ex.Message})"; }
        }
    }
}
