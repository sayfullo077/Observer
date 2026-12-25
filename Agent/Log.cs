using System;
using System.IO;

namespace Observer.Agent
{
    static class Paths
    {
        public static readonly string InstallDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Observer");
        public static readonly string InstalledExe = Path.Combine(InstallDir, "ObserverAgent.exe");
        public static readonly string DataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Observer");
        public static readonly string KeyFile = Path.Combine(DataDir, "observer.key");
        public static readonly string BlockFile = Path.Combine(DataDir, "blocked.txt");
        public static readonly string ProtectFile = Path.Combine(DataDir, "protect.txt");
        public static readonly string AllowStopFile = Path.Combine(DataDir, "allow-stop");
        public static readonly string LogFile = Path.Combine(DataDir, "agent.log");
        public const string ServiceName = "ObserverAgent";
    }
}
