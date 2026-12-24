using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace Observer
{
    /// Simple thread-safe file log with 2 MB rotation (file.log -> file.log.old).
    public static class Log
    {
        static readonly object L = new object();
        static string file;
        static readonly Dictionary<string, DateTime> throttle = new Dictionary<string, DateTime>();

        public static string FilePath => file;

        public static void Init(string path)
        {
            try { Directory.CreateDirectory(Path.GetDirectoryName(path)); File.AppendAllText(path, ""); file = path; }
            catch { file = Path.Combine(Path.GetTempPath(), Path.GetFileName(path)); }
        }

        public static void W(string msg)
        {
            if (file == null) return;
            try
            {
                lock (L)
                {
                    var fi = new FileInfo(file);
                    if (fi.Exists && fi.Length > 2 * 1024 * 1024)
                    {
                        File.Delete(file + ".old");
                        File.Move(file, file + ".old");
                    }
                    File.AppendAllText(file, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{System.Threading.Thread.CurrentThread.ManagedThreadId,3}] {msg}\r\n");
                }
            }
            catch { }
        }

        public static void Ex(string where, Exception ex) => W($"XATO {where}: {ex.GetType().Name}: {ex.Message}\r\n{ex.StackTrace}");

        /// Writes at most once per `seconds` for the same key (avoids log floods in loops).
        public static void Throttled(string key, string msg, int seconds = 60)
        {
            lock (throttle)
            {
                if (throttle.TryGetValue(key, out var t) && (DateTime.Now - t).TotalSeconds < seconds) return;
                throttle[key] = DateTime.Now;
            }
            W(msg);
        }

        public static string Tail(int lines)
        {
            try
            {
                var all = new List<string>();
                lock (L)
                {
                    if (File.Exists(file + ".old")) all.AddRange(File.ReadAllLines(file + ".old"));
                    if (File.Exists(file)) all.AddRange(File.ReadAllLines(file));
                }
                return string.Join("\r\n", all.Skip(Math.Max(0, all.Count - lines)));
            }
            catch (Exception ex) { return "(log o'qilmadi: " + ex.Message + ")"; }
        }

        /// Short fingerprint of the shared key, so teacher and agent keys can be compared without revealing them.
        public static string KeyFingerprint(byte[] key)
        {
            if (key == null) return "(kalit yo'q)";
            using (var s = SHA256.Create())
                return BitConverter.ToString(s.ComputeHash(key), 0, 4).Replace("-", "");
        }

        public static string SysInfo() =>
            $"Kompyuter={Environment.MachineName} OS={Environment.OSVersion} 64bit={Environment.Is64BitOperatingSystem} CLR={Environment.Version} Foydalanuvchi={Environment.UserName}";
    }
}
