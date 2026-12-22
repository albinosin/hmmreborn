using System;
using System.IO;
using System.Linq;

namespace HmmReborn
{
    /// <summary>
    /// The mod's own log file. Every line is appended and the file closed again right away, so the file is complete even
    /// when the process is killed, and the API can read it (with shared access) while a server still runs.
    /// Server: hmmreborn-server-PORT.log next to HMM.exe (the API reads exactly that path). Client:
    /// logs\hmmreborn-client-PID.log, keeping only the newest few. Nothing may log before Entry knows the role.
    /// </summary>
    public static class Log
    {
        private const int KeepClientLogs = 4; // older ones deleted when a new client log starts (so 5 with the new one)
        private static readonly object Gate = new object();
        private static string _path;

        public static void Info(string msg) => Write("INFO", msg);
        public static void Error(string msg) => Write("ERROR", msg);

        private static void Write(string level, string msg)
        {
            try
            {
                string line = "[" + DateTime.Now.ToString("HH:mm:ss.fff") + "] [" + level + "] " + msg + Environment.NewLine;
                lock (Gate)
                {
                    if (_path == null) _path = ComputePath();
                    File.AppendAllText(_path, line);
                }
            }
            catch
            {
                // A logger must never take the game down.
            }
        }

        /// <summary>Folder of HMM.exe (the parent of HMM_Data).</summary>
        internal static string GameFolder()
        {
            try
            {
                string data = UnityEngine.Application.dataPath;
                string parent = string.IsNullOrEmpty(data) ? null : Path.GetDirectoryName(data);
                return string.IsNullOrEmpty(parent) ? "." : parent;
            }
            catch { return "."; }
        }

        private static string ComputePath()
        {
            string game = GameFolder();
            if (Entry.ServerMode) return Path.Combine(game, "hmmreborn-server-" + Entry.Port + ".log");

            string name = "hmmreborn-client-" + System.Diagnostics.Process.GetCurrentProcess().Id + ".log";
            // Earlier builds wrote client logs straight into the game folder; tidy those up.
            try { foreach (string f in Directory.GetFiles(game, "hmmreborn-client-*.log")) TryDelete(f); } catch { }
            try
            {
                string dir = Path.Combine(game, "logs");
                Directory.CreateDirectory(dir);
                var old = new DirectoryInfo(dir).GetFiles("hmmreborn-client-*.log")
                    .OrderByDescending(f => f.LastWriteTimeUtc).Skip(KeepClientLogs);
                foreach (FileInfo f in old) TryDelete(f.FullName);
                return Path.Combine(dir, name);
            }
            catch
            {
                return Path.Combine(game, name);
            }
        }

        private static void TryDelete(string file)
        {
            try { File.Delete(file); } catch { }
        }
    }
}
