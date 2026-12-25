using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Observer.Teacher
{
    static class Settings
    {
        public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ObserverTeacher");
        public static string KeyFile => Path.Combine(Dir, "observer.key");
        static string StationsFile => Path.Combine(Dir, "stations.txt");
        static string BlockFile => Path.Combine(Dir, "blocked.txt");
        public static string AppDir => AppDomain.CurrentDomain.BaseDirectory;
        public static string AgentExe => Path.Combine(AppDir, "ObserverAgent.exe");

        public static byte[] Key;
        public static bool BlockEnabled;
        /// Protection mode: Task Manager, cmd, PowerShell, regedit... are closed on student PCs.
        public static bool Protect = true;
        static string ProtectFile => Path.Combine(Dir, "protect.txt");
        public static string BlockList = string.Join("\n", new[] {
            "RobloxPlayerBeta", "Minecraft.Windows", "MinecraftLauncher", "steam", "EpicGamesLauncher",
            "FortniteClient-Win64-Shipping", "GTA5", "cs2", "csgo", "dota2", "LeagueClient", "VALORANT",
            "Solitaire", "Telegram" });

        public static void Load()
        {
            Directory.CreateDirectory(Dir);
            // a key placed next to the exe (e.g. copied from another teacher PC) wins on first run
            string local = Path.Combine(AppDir, "observer.key");
            if (!File.Exists(KeyFile))
            {
                if (File.Exists(local)) File.Copy(local, KeyFile);
                else File.WriteAllText(KeyFile, Proto.NewKeyText());
            }
            Key = Proto.LoadKey(KeyFile);
            if (File.Exists(ProtectFile)) Protect = File.ReadAllText(ProtectFile).Trim() != "0";
            if (File.Exists(BlockFile))
            {
                var lines = File.ReadAllLines(BlockFile);
                if (lines.Length > 0) { BlockEnabled = lines[0] == "1"; BlockList = string.Join("\n", lines.Skip(1)); }
            }
        }

        public static void SaveBlock()
        {
            try { File.WriteAllText(ProtectFile, Protect ? "1" : "0"); } catch { }
            File.WriteAllLines(BlockFile, new[] { BlockEnabled ? "1" : "0" }.Concat(BlockList.Split('\n').Select(s => s.Trim()).Where(s => s.Length > 0)));
        }

        public static List<string[]> LoadStations()
        {
            try
            {
                if (!File.Exists(StationsFile)) return new List<string[]>();
                return File.ReadAllLines(StationsFile).Select(l => l.Split('|')).Where(a => a.Length >= 3).ToList();
            }
            catch { return new List<string[]>(); }
        }

        public static void SaveStations(IEnumerable<Station> st)
        {
            try { File.WriteAllLines(StationsFile, st.Select(s => $"{s.Name}|{s.Mac}|{s.Ip}")); } catch { }
        }
    }
}
