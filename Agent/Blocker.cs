using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace Observer.Agent
{
    /// Kills forbidden programs (games etc.) every 2 seconds.
    class Blocker
    {
        static readonly HashSet<string> Protected = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "system", "idle", "smss", "csrss", "wininit", "winlogon", "services", "lsass", "svchost", "dwm", "explorer",
          "observeragent", "fontdrvhost", "sihost", "ctfmon", "taskhostw", "conhost", "logonui", "userinit", "registry", "memory compression" };

        volatile HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public volatile bool Enabled;
        readonly Timer timer;
        public event Action<string> Killed;

        public Blocker()
        {
            try
            {
                if (File.Exists(Paths.BlockFile))
                {
                    var lines = File.ReadAllLines(Paths.BlockFile);
                    if (lines.Length > 0) Set(lines[0].Trim() == "1", string.Join("\n", lines.Skip(1)), false);
                }
            }
            catch (Exception ex) { Log.W("blocklist load: " + ex.Message); }
            timer = new Timer(_ => Tick(), null, 2000, 2000);
        }

        public void Set(bool enabled, string list, bool save = true)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var raw in list.Split('\n', '\r', ','))
            {
                var n = raw.Trim();
                if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) n = n.Substring(0, n.Length - 4);
                if (n.Length > 0 && !Protected.Contains(n)) set.Add(n);
            }
            names = set; Enabled = enabled;
            if (save)
            {
                try { File.WriteAllLines(Paths.BlockFile, new[] { enabled ? "1" : "0" }.Concat(set)); }
                catch (Exception ex) { Log.W("blocklist save: " + ex.Message); }
            }
        }

        void Tick()
        {
            if (!Enabled) return;
            var set = names;
            if (set.Count == 0) return;
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (p.SessionId != 0 && set.Contains(p.ProcessName))
                    {
                        string n = p.ProcessName;
                        p.Kill();
                        Log.W("blocked " + n);
                        Killed?.Invoke(n);
                    }
                }
                catch { }
                finally { p.Dispose(); }
            }
        }
    }
}
