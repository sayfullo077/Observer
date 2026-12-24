using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace Observer.Teacher
{
    /// Self-update of the teacher app (and the agent file next to it) from the user's own server.
    ///
    /// Server folder holds 3 files made by "Yangilanish paketini tayyorlash":
    ///   latest.json, teacher-X.bin (ObserverTeacher.exe), agent-X.bin (ObserverAgent.exe)
    /// latest.json carries the SHA-256 of both files and an RSA-SHA256 signature over them.
    /// The app only installs an update whose signature matches the trusted public key
    /// (yangilanish-ochiq.key), so a hacked server or a fake Wi-Fi cannot push its own program
    /// to the teacher PC and, through it, to the agents that run as SYSTEM on student PCs.
    class UpdateManifest
    {
        public string Version, Notes, Teacher, TeacherSha256, Agent, AgentSha256, Signature;
        public Uri BaseUri;

        public Version Ver
        {
            get { var v = System.Version.Parse(Version); return new System.Version(v.Major, v.Minor, Math.Max(0, v.Build)); }
        }

        public byte[] SignedData() =>
            Encoding.UTF8.GetBytes("OBSERVER-UPDATE\n" + Version + "\n" + TeacherSha256.ToLowerInvariant() + "\n" + AgentSha256.ToLowerInvariant() + "\n" + (Notes ?? ""));

        public string ToJson()
        {
            var d = new Dictionary<string, object>
            {
                ["version"] = Version, ["notes"] = Notes ?? "",
                ["teacher"] = Teacher, ["teacherSha256"] = TeacherSha256,
                ["agent"] = Agent, ["agentSha256"] = AgentSha256,
                ["signature"] = Signature,
            };
            return new JavaScriptSerializer().Serialize(d).Replace(",\"", ",\n  \"").Replace("{\"", "{\n  \"").TrimEnd('}') + "\n}\n";
        }

        public static UpdateManifest Parse(string json, Uri baseUri)
        {
            var d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
            string S(string k) => d.TryGetValue(k, out var v) && v != null ? v.ToString() : null;
            var m = new UpdateManifest
            {
                Version = S("version"), Notes = S("notes") ?? "", Teacher = S("teacher"), TeacherSha256 = S("teacherSha256"),
                Agent = S("agent"), AgentSha256 = S("agentSha256"), Signature = S("signature"), BaseUri = baseUri,
            };
            if (m.Version == null || m.Teacher == null || m.TeacherSha256 == null || m.Agent == null || m.AgentSha256 == null || m.Signature == null)
                throw new Exception("latest.json to'liq emas (version/teacher/agent/sha256/signature maydonlari kerak)");
            System.Version.Parse(m.Version);
            return m;
        }
    }

    static class Updater
    {
        public static string UrlFile => Path.Combine(Settings.Dir, "update-url.txt");
        public static string PrivateKeyFile => Path.Combine(Settings.Dir, "yangilanish-imzo.key");
        public static string PublicKeyFile => Path.Combine(Settings.Dir, "yangilanish-ochiq.key");
        static string LocalPublicKeyFile => Path.Combine(Settings.AppDir, "yangilanish-ochiq.key");

        public static Version Current
        {
            get { var v = typeof(Updater).Assembly.GetName().Version; return new Version(v.Major, v.Minor, Math.Max(0, v.Build)); }
        }

        static Updater()
        {
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
        }

        // ---------------------------------------------------------------- settings
        public static string Url
        {
            get
            {
                try
                {
                    if (File.Exists(UrlFile)) return File.ReadAllText(UrlFile).Trim();
                    // optional: a yangilanish-manzili.txt next to the exe pre-fills the address
                    string local = Path.Combine(Settings.AppDir, "yangilanish-manzili.txt");
                    if (File.Exists(local)) return File.ReadAllText(local).Trim();
                }
                catch { }
                return "";
            }
            set { File.WriteAllText(UrlFile, (value ?? "").Trim()); }
        }

        /// Accepts "https://site.uz/observer", ".../observer/" or ".../latest.json".
        public static Uri ManifestUri(string url)
        {
            url = url.Trim();
            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                url = "https://" + url;
            if (!url.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) url = url.TrimEnd('/') + "/latest.json";
            return new Uri(url);
        }

        public static string TrustedPublicKey()
        {
            if (File.Exists(PublicKeyFile)) return File.ReadAllText(PublicKeyFile);
            if (File.Exists(LocalPublicKeyFile))
            {
                // first run with a key copied next to the exe: remember it
                string k = File.ReadAllText(LocalPublicKeyFile);
                try { File.WriteAllText(PublicKeyFile, k); } catch { }
                return k;
            }
            return null;
        }

        // ---------------------------------------------------------------- signing key (publisher side)
        public static bool HasPrivateKey => File.Exists(PrivateKeyFile);

        public static void CreateSigningKey()
        {
            using (var rsa = new RSACryptoServiceProvider(3072))
            {
                rsa.PersistKeyInCsp = false;
                File.WriteAllText(PrivateKeyFile, rsa.ToXmlString(true));
                string pub = rsa.ToXmlString(false);
                File.WriteAllText(PublicKeyFile, pub);
                try { File.WriteAllText(LocalPublicKeyFile, pub); } catch { }
            }
            Log.W("yangilanish imzo kaliti yaratildi: " + PrivateKeyFile);
        }

        public static string Sha256Hex(byte[] data)
        {
            using (var h = SHA256.Create()) return string.Concat(h.ComputeHash(data).Select(b => b.ToString("x2")));
        }

        /// Builds the folder to upload to the server. Returns the output folder.
        public static string BuildPackage(string srcDir, string notes, out UpdateManifest m)
        {
            string tExe = Path.Combine(srcDir, "ObserverTeacher.exe"), aExe = Path.Combine(srcDir, "ObserverAgent.exe");
            if (!File.Exists(tExe) || !File.Exists(aExe)) throw new Exception("Tanlangan papkada ObserverTeacher.exe va ObserverAgent.exe ikkalasi ham bo'lishi kerak:\n" + srcDir);
            var tv = System.Reflection.AssemblyName.GetAssemblyName(tExe).Version;
            string ver = $"{tv.Major}.{tv.Minor}.{Math.Max(0, tv.Build)}";
            byte[] tb = File.ReadAllBytes(tExe), ab = File.ReadAllBytes(aExe);
            m = new UpdateManifest
            {
                Version = ver, Notes = notes ?? "",
                Teacher = $"teacher-{ver}.bin", TeacherSha256 = Sha256Hex(tb),
                Agent = $"agent-{ver}.bin", AgentSha256 = Sha256Hex(ab),
            };
            using (var rsa = new RSACryptoServiceProvider())
            {
                rsa.PersistKeyInCsp = false;
                rsa.FromXmlString(File.ReadAllText(PrivateKeyFile));
                m.Signature = Convert.ToBase64String(rsa.SignData(m.SignedData(), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
            }
            string outDir = Path.Combine(srcDir, "serverga-yuklash");
            Directory.CreateDirectory(outDir);
            foreach (var f in Directory.GetFiles(outDir)) try { File.Delete(f); } catch { }
            File.WriteAllBytes(Path.Combine(outDir, m.Teacher), tb);
            File.WriteAllBytes(Path.Combine(outDir, m.Agent), ab);
            File.WriteAllText(Path.Combine(outDir, "latest.json"), m.ToJson(), new UTF8Encoding(false));
            Log.W($"yangilanish paketi tayyorlandi: v{ver} -> {outDir}");
            return outDir;
        }

        // ---------------------------------------------------------------- client side
        static byte[] Download(Uri u, int timeoutMs)
        {
            var req = (HttpWebRequest)WebRequest.Create(u);
            req.Timeout = timeoutMs; req.ReadWriteTimeout = timeoutMs;
            req.UserAgent = "ObserverTeacher/" + Current;
            req.CachePolicy = new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var s = resp.GetResponseStream())
            using (var ms = new MemoryStream())
            {
                s.CopyTo(ms);
                return ms.ToArray();
            }
        }

        /// Downloads and verifies latest.json. Throws with a readable (Uzbek) reason on failure.
        public static UpdateManifest Fetch()
        {
            string url = Url;
            if (string.IsNullOrWhiteSpace(url)) throw new Exception("Yangilanish manzili kiritilmagan (Sozlamalar → Yangilanish manzili).");
            string pub = TrustedPublicKey();
            if (pub == null) throw new Exception("Ochiq kalit (yangilanish-ochiq.key) topilmadi — imzoni tekshirib bo'lmaydi.\nUni ObserverTeacher.exe yoniga qo'ying.");
            var mu = ManifestUri(url);
            string json;
            try { json = Encoding.UTF8.GetString(Download(mu, 15000)).TrimStart('\uFEFF'); }
            catch (Exception ex) { throw new Exception("Serverga ulanib bo'lmadi: " + mu + "\n" + ex.Message); }
            var m = UpdateManifest.Parse(json, mu);
            using (var rsa = new RSACryptoServiceProvider())
            {
                rsa.PersistKeyInCsp = false;
                rsa.FromXmlString(pub);
                byte[] sig;
                try { sig = Convert.FromBase64String(m.Signature); } catch { throw new Exception("IMZO NOTO'G'RI (signature buzilgan). Yangilanish o'rnatilmaydi."); }
                if (!rsa.VerifyData(m.SignedData(), sig, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
                    throw new Exception("IMZO MOS EMAS — latest.json boshqa kalit bilan imzolangan yoki o'zgartirilgan. Yangilanish o'rnatilmaydi.");
            }
            return m;
        }

        static byte[] DownloadChecked(UpdateManifest m, string file, string sha, Action<string> progress, string what)
        {
            var u = new Uri(m.BaseUri, file);
            progress?.Invoke(what + " yuklanmoqda...");
            byte[] b;
            try { b = Download(u, 60000); }
            catch (Exception ex) { throw new Exception(what + " faylini yuklab bo'lmadi: " + u + "\n" + ex.Message); }
            if (!string.Equals(Sha256Hex(b), sha, StringComparison.OrdinalIgnoreCase))
                throw new Exception(what + " fayli buzilgan yoki o'zgartirilgan (SHA-256 mos emas): " + u);
            return b;
        }

        /// Downloads both files, verifies them, replaces ObserverAgent.exe and ObserverTeacher.exe
        /// next to the running exe (a running exe can be renamed, not overwritten), and returns
        /// the path of the new teacher exe to start.
        public static string DownloadAndInstall(UpdateManifest m, Action<string> progress)
        {
            byte[] tb = DownloadChecked(m, m.Teacher, m.TeacherSha256, progress, "O'qituvchi dasturi");
            byte[] ab = DownloadChecked(m, m.Agent, m.AgentSha256, progress, "Agent");
            progress?.Invoke("O'rnatilmoqda...");

            string dir = Settings.AppDir;
            string exe = Process.GetCurrentProcess().MainModule.FileName;
            string agent = Settings.AgentExe;
            string tNew = Path.Combine(dir, "ObserverTeacher.exe.new"), aNew = Path.Combine(dir, "ObserverAgent.exe.new");
            string tOld = exe + ".old", aOld = agent + ".old";
            try
            {
                File.WriteAllBytes(tNew, tb);
                File.WriteAllBytes(aNew, ab);
                if (File.Exists(tOld)) File.Delete(tOld);
                if (File.Exists(aOld)) File.Delete(aOld);
                if (File.Exists(agent)) File.Move(agent, aOld);
                File.Move(aNew, agent);
                File.Move(exe, tOld);
                try { File.Move(tNew, exe); }
                catch { File.Move(tOld, exe); throw; }
            }
            catch (UnauthorizedAccessException ex)
            {
                try { File.Delete(tNew); File.Delete(aNew); } catch { }
                throw new Exception("Dastur papkasiga yozishga ruxsat yo'q: " + dir +
                    "\nObserver papkasini C:\\Observer kabi oddiy papkaga ko'chiring (Program Files emas) yoki dasturni administrator sifatida oching.\n" + ex.Message);
            }
            Log.W($"yangilanish o'rnatildi: v{Current} -> v{m.Version} ({exe})");
            return exe;
        }

        /// Called at startup of the new version: removes leftovers of the previous one.
        public static void CleanupOld()
        {
            string exe = Process.GetCurrentProcess().MainModule.FileName;
            foreach (var p in new[] { exe + ".old", Settings.AgentExe + ".old", Path.Combine(Settings.AppDir, "ObserverTeacher.exe.new"), Path.Combine(Settings.AppDir, "ObserverAgent.exe.new") })
                try { if (File.Exists(p)) File.Delete(p); } catch { }
        }
    }
}
