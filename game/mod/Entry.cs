using System;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using HeavyMetalMachines.BotAI;

namespace HmmReborn
{
    /// <summary>
    /// First mod code in every game process (patched into the start of Infra.PreStart.Awake). Reads the command line,
    /// decides whether this process is a match server or a player's game, installs the process-wide handlers and logs a
    /// one-line summary. All options are read once here and exposed as read-only properties.
    /// </summary>
    public static class Entry
    {
        private static bool _initDone;
        private static string[] _args = new string[0];

        // ---- role
        public static bool ServerMode { get; private set; }
        public static bool Headless { get; private set; }
        public static bool Mute { get; private set; }
        /// <summary>Server port from the game's own config block (Port=N); names the server log file.</summary>
        public static int Port { get; private set; } = 9696;

        // ---- match rules
        public static int ScoreTarget { get; private set; }
        public static float EndQuitDelay { get; private set; } = 30f;
        public static float Cooldown { get; private set; }
        public static bool Reactors { get; private set; }
        public static bool Upgrades { get; private set; }
        public static bool LogDamage { get; private set; }
        public static float RepairDelay { get; private set; } = 5f;
        public static float RepairPercentPerSecond { get; private set; }
        public static float RepairHpPerSecond { get; private set; } = 100f;
        public static BotAIGoal.BotDifficulty RedBotDifficulty { get; private set; } = BotAIGoal.BotDifficulty.Invalid;
        public static BotAIGoal.BotDifficulty BluBotDifficulty { get; private set; } = BotAIGoal.BotDifficulty.Invalid;
        public static string[] RedBotCars { get; private set; }
        public static string[] BluBotCars { get; private set; }
        public static bool Chaos { get; private set; }
        public static int[] ChaosCars { get; private set; }

        // ---- what the player asks for at login
        public static string Car { get; private set; }
        public static string Skin { get; private set; }
        public static string Team { get; private set; }
        public static string Emotes { get; private set; }
        public static bool Spectate { get; private set; }

        // ---- test aids
        public static bool AutoEmote { get; private set; }
        public static string[] AutoChat { get; private set; }

        // ---- creator tools
        /// <summary>--reborn-mod-dump=CAR: write the car's materials, textures and sounds into mods\_dump (ModDump).</summary>
        public static string ModDump { get; private set; }

        public static string RepairRate => RepairPercentPerSecond > 0
            ? RepairPercentPerSecond.ToString("0.##", CultureInfo.InvariantCulture) + "% max HP/s"
            : RepairHpPerSecond.ToString("0.##", CultureInfo.InvariantCulture) + " HP/s";

        public static string Version
        {
            get
            {
                try
                {
                    Version v = typeof(Entry).Assembly.GetName().Version;
                    return v.Major + "." + v.Minor;
                }
                catch { return "?"; }
            }
        }

        public static void Init()
        {
            if (_initDone) return;
            _initDone = true;

            try { _args = Environment.GetCommandLineArgs() ?? new string[0]; } catch { _args = new string[0]; }

            // The role picks the log file name, so it is settled before anything is logged.
            ServerMode = HasFlag("--reborn-server");
            Headless = HasFlag("-nographics");
            int port;
            string portText = Value("Port=", false);
            if (portText != null && int.TryParse(portText, NumberStyles.Integer, CultureInfo.InvariantCulture, out port) && port > 0) Port = port;

            ParseOptions();
            Mute = ServerMode || HasFlag("--reborn-mute");

            Guard("ball speed options", () => BallSpeed.Init(_args));
            Guard("ArenaHub store init", ArenaHubStore.Init);

            Guard("unity log hook", () => UnityEngine.Application.logMessageReceived += OnUnityLog);
            Guard("unhandled hook", () => AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.Error("unhandled: " + e.ExceptionObject));
            Guard("crypto keys", InstallTestKeys);
            Guard("hide windows", HideOwnWindows);

            Log.Info("HmmReborn init. Version=" + Version + " ServerMode=" + ServerMode + " Headless=" + Headless + " Mute=" + Mute
                + " ScoreTarget=" + ScoreTarget + " Car=" + Car + " Skin=" + Skin + " Team=" + Team + " Emotes=" + Emotes
                + " Spectate=" + Spectate + " EndQuit=" + Num(EndQuitDelay) + "s"
                + " BotCars Red=" + ListText(RedBotCars) + " Blue=" + ListText(BluBotCars)
                + " Chaos=" + Chaos + " Reactors=" + Reactors + " Upgrades=" + Upgrades
                + " Cooldown=" + (Cooldown > 0 ? Num(Cooldown) + "s" : "game")
                + " Repair=" + Num(RepairDelay) + "s/" + RepairRate
                + " Ball=" + SafeBall()
                + " Bots Red=" + RedBotDifficulty + " Blue=" + BluBotDifficulty
                + (ModDump != null ? " ModDump=" + ModDump : "")
                + " args=" + string.Join(" ", _args));
        }

        /// <summary>
        /// Lets our menu flows (casual queue, custom rooms, training) set what the next login carries, exactly like the
        /// command-line options would; overrides them.
        /// </summary>
        public static void SetMatchChoice(string car, string skin, string team)
        {
            Car = string.IsNullOrEmpty(car) ? null : car;
            Skin = string.IsNullOrEmpty(skin) || skin == "0" ? null : skin;
            Team = string.IsNullOrEmpty(team) ? null : team;
        }

        // ------------------------------------------------------------------ options

        private static void ParseOptions()
        {
            Guard("score", () => ScoreTarget = IntOption("score", 0));
            Guard("car", () =>
            {
                string v = Value("--reborn-car=");
                Car = string.IsNullOrEmpty(v) ? null : v;
            });
            Guard("skin", () =>
            {
                string v = Value("--reborn-skin=");
                if (v != null) v = v.Replace("#", "");
                Skin = string.IsNullOrEmpty(v) || v == "0" || v.Equals("default", StringComparison.OrdinalIgnoreCase) ? null : v;
            });
            Guard("team", () =>
            {
                string v = Value("--reborn-team=");
                v = v?.ToLowerInvariant();
                Team = v == "red" || v == "blue" ? v : null;
            });
            Guard("emotes", () =>
            {
                string v = Value("--reborn-emotes=");
                v = v == null ? null : new string(v.Where(c => char.IsDigit(c) || c == ',').ToArray());
                Emotes = string.IsNullOrEmpty(v) ? null : v;
            });
            Spectate = HasFlag("--reborn-spectate");
            if (Spectate) { Car = null; Skin = null; Team = null; Emotes = null; }
            AutoEmote = HasFlag("--reborn-autoemote");
            Guard("autochat", () =>
            {
                // Quotes are trimmed but spaces kept: they are part of the chat lines.
                string v = Value("--reborn-autochat=", true, false);
                AutoChat = string.IsNullOrEmpty(v) ? null : v.Split(';');
            });
            Guard("mod dump", () =>
            {
                string v = Value("--reborn-mod-dump=");
                ModDump = string.IsNullOrEmpty(v) || ServerMode ? null : v;
            });
            Guard("end-quit", () => EndQuitDelay = FloatOption("end-quit", 30f));
            Guard("cooldown", () =>
            {
                float c = FloatOption("cooldown", 0f);
                Cooldown = c > 0 ? c : 0f;
            });
            Guard("bot cars", () =>
            {
                RedBotCars = BotCars("--reborn-bot-cars-red=");
                BluBotCars = BotCars("--reborn-bot-cars-blue=");
            });
            Chaos = HasFlag("--reborn-chaos");
            Guard("chaos-cars", () =>
            {
                string v = Value("--reborn-chaos-cars=");
                if (string.IsNullOrEmpty(v)) return;
                var ids = new System.Collections.Generic.List<int>();
                foreach (string part in v.Split(','))
                {
                    int id;
                    string p = part.Trim();
                    if (p.Length == 0) continue;
                    if (int.TryParse(p, NumberStyles.Integer, CultureInfo.InvariantCulture, out id)) ids.Add(id);
                    else Log.Error("--reborn-chaos-cars: '" + p + "' is not a car id, ignored");
                }
                if (ids.Count > 0) { ChaosCars = ids.ToArray(); Chaos = true; }
            });
            Reactors = HasFlag("--reborn-reactors");
            Upgrades = HasFlag("--reborn-upgrades");
            LogDamage = HasFlag("--reborn-log-damage");
            Guard("repair", ParseRepair);
            RedBotDifficulty = Difficulty(Value("--reborn-difficulty-red="));
            BluBotDifficulty = Difficulty(Value("--reborn-difficulty-blue="));
            Guard("car stats", () =>
            {
                string v = Value("--reborn-car-stats=", true, false);
                if (!string.IsNullOrEmpty(v)) CarStats.Configure(v);
            });
        }

        private static void ParseRepair()
        {
            string v = Value("--reborn-repair=");
            if (string.IsNullOrEmpty(v)) return;
            if (v.Equals("off", StringComparison.OrdinalIgnoreCase)) { RepairDelay = -1f; return; }
            string[] parts = v.Split(',');
            float delay;
            if (TryFloat(parts[0], out delay)) RepairDelay = delay;
            else Log.Error("--reborn-repair: bad delay '" + parts[0] + "', keeping " + Num(RepairDelay) + "s");
            if (parts.Length < 2) return;
            string rate = parts[1].Trim().ToLowerInvariant();
            if (rate.EndsWith("hp"))
            {
                float hp;
                if (TryFloat(rate.Substring(0, rate.Length - 2), out hp)) { RepairHpPerSecond = hp; RepairPercentPerSecond = 0f; }
                else Log.Error("--reborn-repair: bad rate '" + parts[1] + "'");
            }
            else
            {
                float pct;
                if (TryFloat(rate.TrimEnd('%'), out pct)) RepairPercentPerSecond = pct;
                else Log.Error("--reborn-repair: bad rate '" + parts[1] + "'");
            }
        }

        private static BotAIGoal.BotDifficulty Difficulty(string v)
        {
            switch ((v ?? "").ToLowerInvariant())
            {
                case "easy": return BotAIGoal.BotDifficulty.Easy;
                case "medium": return BotAIGoal.BotDifficulty.Medium;
                case "hard": return BotAIGoal.BotDifficulty.Hard;
                default: return BotAIGoal.BotDifficulty.Invalid;
            }
        }

        private static string[] BotCars(string prefix)
        {
            string v = Value(prefix);
            if (string.IsNullOrEmpty(v) || v.Equals("default", StringComparison.OrdinalIgnoreCase)) return null;
            string[] items = v.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToArray();
            return items.Length == 0 ? null : items;
        }

        private static int IntOption(string name, int fallback)
        {
            string v = Value("--reborn-" + name + "=");
            if (string.IsNullOrEmpty(v)) return fallback;
            int n;
            if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return n;
            Log.Error("--reborn-" + name + ": '" + v + "' is not a number, keeping " + fallback);
            return fallback;
        }

        private static float FloatOption(string name, float fallback)
        {
            string v = Value("--reborn-" + name + "=");
            if (string.IsNullOrEmpty(v)) return fallback;
            float f;
            if (TryFloat(v, out f)) return f;
            Log.Error("--reborn-" + name + ": '" + v + "' is not a number, keeping " + Num(fallback));
            return fallback;
        }

        internal static bool TryFloat(string s, out float f) =>
            float.TryParse((s ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out f) && !float.IsNaN(f) && !float.IsInfinity(f);

        // ------------------------------------------------------------------ command line helpers

        internal static bool HasFlag(string flag) => _args.Any(a => string.Equals(a, flag, StringComparison.OrdinalIgnoreCase));

        /// <summary>Value of the first argument starting with the prefix (case-insensitive), trimmed; null when absent.</summary>
        internal static string Value(string prefix, bool trimQuotes = true, bool trimSpaces = true)
        {
            foreach (string a in _args)
            {
                if (a == null || !a.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                string v = a.Substring(prefix.Length);
                if (trimQuotes && trimSpaces) return v.Trim('"', '\'', ' ');
                if (trimQuotes) return v.Trim('"', '\'');
                return trimSpaces ? v.Trim() : v;
            }
            return null;
        }

        internal static string[] Args => _args;

        private static string Num(float f) => f.ToString("0.##", CultureInfo.InvariantCulture);
        private static string ListText(string[] list) => list == null ? "default" : string.Join(",", list);

        private static string SafeBall()
        {
            try { return BallSpeed.Describe(); } catch { return "?"; }
        }

        /// <summary>One failing step (a bad option, a missing game type) must never stop the rest of the startup.</summary>
        private static void Guard(string what, Action step)
        {
            try { step(); }
            catch (Exception e) { Log.Error("init: " + what + " failed: " + e); }
        }

        private static void OnUnityLog(string message, string stackTrace, UnityEngine.LogType type)
        {
            if (type == UnityEngine.LogType.Exception) Log.Error("unity exception: " + message + Environment.NewLine + stackTrace);
        }

        // ------------------------------------------------------------------ offline crypto keys

        /// <summary>
        /// Without the backend nobody hands out the match server's RSA key, and clients wait forever while sending their
        /// cipher key. The game carries a test key pair for offline use: install it on both sides.
        /// </summary>
        private static void InstallTestKeys()
        {
            var cfg = new Swordfish.Network.Impl.SfNetConfiguration(null);
            cfg.AddTestCryptoKeys();
            if (Swordfish.Network.Security.CryptographyKeyProvider.ServerPublicKey == null)
                Swordfish.Network.Security.CryptographyKeyProvider.ServerPublicKey = cfg.PublicKey;
            if (Swordfish.Network.Security.CryptographyKeyProvider.ServerPrivateKey == null)
                Swordfish.Network.Security.CryptographyKeyProvider.ServerPrivateKey = cfg.PrivateKey;
        }

        // ------------------------------------------------------------------ hidden test clients

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int cmd);
        private const int SwHide = 0;
        private static EnumWindowsProc _hideCallback; // kept referenced so the GC cannot collect it during the call

        /// <summary>
        /// A client started with -batchmode still gets a blank window from Unity (and Unity shows it again after start-up);
        /// background test clients hide every top-level window of their own process. Servers and normal players: nothing.
        /// </summary>
        public static void HideOwnWindows()
        {
            if (ServerMode || !HasFlag("-batchmode")) return;
            try
            {
                uint me = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
                if (_hideCallback == null)
                    _hideCallback = (hWnd, l) =>
                    {
                        uint pid;
                        GetWindowThreadProcessId(hWnd, out pid);
                        if (pid == (uint)l.ToInt64()) ShowWindow(hWnd, SwHide);
                        return true;
                    };
                EnumWindows(_hideCallback, new IntPtr(me));
            }
            catch (Exception e) { Log.Error("hide windows: " + e.Message); }
        }
    }
}
