using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace Observer.Agent
{
    /// Closes forbidden programs (games etc.) every 1.5 seconds.
    /// A program is recognised by its process name AND by the original file name stored inside the exe,
    /// so renaming "Minecraft.exe" to "word.exe" does not help.
    /// In protection mode, admin tools (Task Manager, cmd, PowerShell, regedit...) are closed as well.
    class Blocker
    {
        static readonly HashSet<string> Protected = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "system", "idle", "smss", "csrss", "wininit", "winlogon", "services", "lsass", "svchost", "dwm", "explorer",
          "observeragent", "fontdrvhost", "sihost", "ctfmon", "taskhostw", "conhost", "logonui", "userinit", "registry", "memory compression",
          "searchhost", "startmenuexperiencehost", "shellexperiencehost", "runtimebroker", "textinputhost", "lockapp", "consent" };

        volatile HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public volatile bool Enabled;
        public volatile bool Protect;
        readonly Timer timer;
        int busy;
        /// (program name, reason)
        public event Action<string, string> Killed;

        // exe path -> names stored inside the file (OriginalFilename / InternalName), cached
        readonly Dictionary<string, string[]> idCache = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);

        public Blocker()
        {
            try
            {
                if (File.Exists(Paths.BlockFile))
                {
                    var lines = File.ReadAllLines(Paths.BlockFile);
                    if (lines.Length > 0) Set(lines[0].Trim() == "1", string.Join("\n", lines.Skip(1)), false);
                }
                if (File.Exists(Paths.ProtectFile)) Protect = File.ReadAllText(Paths.ProtectFile).Trim() == "1";
            }
            catch (Exception ex) { Log.W("blocklist load: " + ex.Message); }
            timer = new Timer(_ => Tick(), null, 1500, 1500);
        }

        public static string Clean(string n)
        {
            n = (n ?? "").Trim();
            if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) n = n.Substring(0, n.Length - 4);
            return n;
        }

        public void Set(bool enabled, string list, bool save = true)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var raw in list.Split('\n', '\r', ','))
            {
                var n = Clean(raw);
                if (n.Length > 0 && !Protected.Contains(n)) set.Add(n);
            }
            names = set; Enabled = enabled;
            if (save)
            {
                try { File.WriteAllLines(Paths.BlockFile, new[] { enabled ? "1" : "0" }.Concat(set)); }
                catch (Exception ex) { Log.W("blocklist save: " + ex.Message); }
            }
        }

        public void SetProtect(bool on)
        {
            Protect = on;
            try { File.WriteAllText(Paths.ProtectFile, on ? "1" : "0"); } catch (Exception ex) { Log.W("protect save: " + ex.Message); }
            Log.W("himoya rejimi: " + (on ? "YOQIQ" : "o'chiq"));
        }

        /// Names the exe file was built with (survive renaming). Empty if unknown.
        public string[] FileIds(string path)
        {
            if (string.IsNullOrEmpty(path)) return new string[0];
            lock (idCache)
            {
                if (idCache.TryGetValue(path, out var ids)) return ids;
                try
                {
                    var vi = FileVersionInfo.GetVersionInfo(path);
                    ids = new[] { Clean(vi.OriginalFilename), Clean(vi.InternalName) }.Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                }
                catch { ids = new string[0]; }
                if (idCache.Count > 2000) idCache.Clear();
                idCache[path] = ids;
                return ids;
            }
        }

        void Tick()
        {
            if (Interlocked.Exchange(ref busy, 1) == 1) return;
            try
            {
                bool games = Enabled && names.Count > 0, tools = Protect && !Guard.StopAllowed();
                if (!games && !tools) return;
                var set = names;
                foreach (var p in Process.GetProcesses())
                {
                    try
                    {
                        if (p.SessionId == 0) continue;
                        string n = p.ProcessName;
                        if (Protected.Contains(n)) continue;
                        string reason = null;
                        if (tools && Guard.AdminTools.Contains(n)) reason = "himoya";
                        else if (games && set.Contains(n)) reason = "taqiqlangan";
                        else
                        {
                            var ids = FileIds(Native.ImagePath(p.Id));
                            if (tools && ids.Any(Guard.AdminTools.Contains)) reason = "himoya (nomi o'zgartirilgan)";
                            else if (games && ids.Any(set.Contains)) reason = "taqiqlangan (nomi o'zgartirilgan: " + string.Join("/", ids) + ")";
                        }
                        if (reason == null) continue;
                        p.Kill();
                        Log.W($"yopildi {n} [{reason}]");
                        Killed?.Invoke(n, reason);
                    }
                    catch { }
                    finally { p.Dispose(); }
                }
            }
            finally { busy = 0; }
        }
    }
}
