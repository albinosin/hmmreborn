using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using HeavyMetalMachines;
using Pocketverse;

namespace HmmReborn
{
    /// <summary>
    /// Keeps the player's game options (HMMPlayerPrefs) in a local text file. Online they lived in a backend inventory
    /// bag; offline they would reset at every launch. Client only.
    /// File: hmmreborn-prefs-NAME.txt next to HMM.exe, one "key TAB value" per line with backslash escapes.
    /// </summary>
    public static class LocalPrefs
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly FieldInfo ValuesField = typeof(HMMPlayerPrefs).GetField("_values", Private);
        private static readonly FieldInfo LoadedField = typeof(HMMPlayerPrefs).GetField("_loaded", Private);

        // Start of HMMPlayerPrefs.SkipSwordfishLoad: our values are in place before the game's "loaded" callbacks read them.
        public static void Load(object prefs)
        {
            if (Entry.ServerMode || prefs == null) return;
            try
            {
                string path = FilePath();
                if (!File.Exists(path))
                {
                    Log.Info("no saved options yet (" + Path.GetFileName(path) + ")");
                    return;
                }
                var values = (Dictionary<string, string>)ValuesField.GetValue(prefs);
                if (values == null)
                {
                    values = new Dictionary<string, string>();
                    ValuesField.SetValue(prefs, values);
                }
                foreach (string line in File.ReadAllText(path, Encoding.UTF8).Split('\n'))
                {
                    int tab = line.IndexOf('\t');
                    if (tab <= 0) continue;
                    values[Unescape(line.Substring(0, tab))] = Unescape(line.Substring(tab + 1));
                }
                Log.Info("loaded " + values.Count + " saved options from " + Path.GetFileName(path));
            }
            catch (Exception e) { Log.Error("loading saved options failed: " + e.Message); }
        }

        // Start of HMMPlayerPrefs.Save and SaveNow (the game's own code, which only talked to the backend, still runs).
        public static void Save(object prefs)
        {
            if (Entry.ServerMode || prefs == null) return;
            try
            {
                // Before loading, the values are only defaults: never write them over the player's file.
                if (!(bool)LoadedField.GetValue(prefs)) return;
                var values = (Dictionary<string, string>)ValuesField.GetValue(prefs);
                if (values == null) return;
                var sb = new StringBuilder();
                bool first = true;
                foreach (KeyValuePair<string, string> kv in values)
                {
                    if (!first) sb.Append('\n');
                    first = false;
                    sb.Append(Escape(kv.Key)).Append('\t').Append(Escape(kv.Value));
                }
                string path = FilePath();
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
            }
            catch (Exception e) { Log.Error("saving options failed: " + e.Message); }
        }

        // HMMPlayerPrefs.ExecOnPrefsWrongVersion: offline the prefs count as loaded at once, so the "your preferences are
        // from an older version" popup appeared on every launch. Always skipped.
        public static bool SkipWrongVersionPopup() => true;

        // ------------------------------------------------------------------ file

        /// <summary>The file for the current player; recomputed each time because the name changes after the login.</summary>
        private static string FilePath() => Path.Combine(Log.GameFolder(), "hmmreborn-prefs-" + SafeName(PlayerName()) + ".txt");

        private static string PlayerName()
        {
            try
            {
                HMMHub hub = GameHubBehaviour.Hub;
                string n = hub == null || hub.Config == null ? null : hub.Config.GetValue(ConfigAccess.PlayerName);
                if (!string.IsNullOrEmpty(n)) return n;
            }
            catch { }
            string arg = Entry.Value("PlayerName=");
            return string.IsNullOrEmpty(arg) ? "default" : arg;
        }

        private static string SafeName(string name)
        {
            char[] bad = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(name.Length);
            foreach (char c in name) sb.Append(Array.IndexOf(bad, c) >= 0 ? '_' : c);
            return sb.ToString();
        }

        private static string Escape(string s)
        {
            if (s == null) return "";
            var sb = new StringBuilder(s.Length);
            foreach (char c in s)
            {
                switch (c)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString();
        }

        private static string Unescape(string s)
        {
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c != '\\' || i == s.Length - 1) { sb.Append(c); continue; }
                char n = s[++i];
                sb.Append(n == 't' ? '\t' : n == 'n' ? '\n' : n == 'r' ? '\r' : n);
            }
            return sb.ToString();
        }
    }
}
