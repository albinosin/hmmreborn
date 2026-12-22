using System;
using System.Globalization;
using System.IO;
using HeavyMetalMachines;
using HeavyMetalMachines.Combat;
using HeavyMetalMachines.HMMChat;
using HeavyMetalMachines.Match;
using Pocketverse;
using UnityEngine;

namespace HmmReborn
{
    /// <summary>
    /// One server-side factor k for the ball: it leaves links k times faster, gadget impulses on a free ball are k times
    /// stronger, and its drag is divided by k. Only the server simulates the ball (clients follow its positions), so
    /// clients need nothing. The lobby host may change k in chat (/ballspeed), the launcher through a small live file.
    /// </summary>
    public static class BallSpeed
    {
        public const float Min = 0.5f;
        public const float Max = 3f;

        public static float Factor { get; private set; } = 1f;
        public static string Host { get; private set; }
        private static string _liveFile;
        private static bool _trace;

        private static DateTime _liveStamp = DateTime.MinValue;
        private static bool _announced;

        // Ball tracking for BombFixedUpdate.
        private static BombMovement _ball;
        private static Rigidbody _body;
        private static bool _wasLinked;
        private static float _peakUntil = -1f;
        private static float _peak;

        public static void Init(string[] args)
        {
            string k = Option("--reborn-ball-speed=");
            float f;
            if (k != null && TryParse(k, out f)) Factor = f;
            else if (k != null) Log.Error("--reborn-ball-speed: '" + k + "' is not a number from " + Min + " to " + Max + "; using 1");
            Host = Option("--reborn-host=");
            _liveFile = Option("--reborn-live=");
            _trace = Entry.HasFlag("--reborn-ball-trace");
        }

        private static string Option(string prefix)
        {
            string v = Entry.Value(prefix);
            return string.IsNullOrEmpty(v) ? null : v;
        }

        public static string Describe() => Text(Factor) + " host=" + (Host ?? "-") + " live=" + (_liveFile ?? "-");

        private static string Text(float k) => k.ToString("0.##", CultureInfo.InvariantCulture) + "x";

        /// <summary>Accepts 1.5, 1,5 and 1.5x; only values from Min to Max, rounded to two decimals.</summary>
        public static bool TryParse(string s, out float k)
        {
            k = 1f;
            if (s == null) return false;
            string t = s.Trim().TrimEnd('x', 'X').Replace(',', '.');
            float v;
            if (!float.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out v) || float.IsNaN(v) || v < Min || v > Max) return false;
            k = (float)Math.Round(v, 2);
            return true;
        }

        // ------------------------------------------------------------------ hooks

        // CombatMovement.ApplyDrag, value returned by GetDrag.
        public static float Drag(float drag, CombatMovement m) => Factor != 1f && m is BombMovement ? drag / Factor : drag;

        // Start of BombMovement.MovementFixedUpdate (server physics step of the ball).
        public static void BombFixedUpdate(BombMovement m)
        {
            if (!Entry.ServerMode || m == null) return;
            if (!ReferenceEquals(m, _ball))
            {
                _ball = m;
                _body = m.GetComponent<Rigidbody>();
                _wasLinked = false;
            }
            if (_body == null) return;
            bool linked = IsLinked(m);
            if (_wasLinked && !linked)
            {
                Vector3 before = _body.velocity;
                if (Factor != 1f) _body.velocity = before * Factor;
                if (_trace)
                {
                    Log.Info("BALL release speed " + before.magnitude.ToString("F1", CultureInfo.InvariantCulture) + " -> "
                             + _body.velocity.magnitude.ToString("F1", CultureInfo.InvariantCulture) + " (k=" + Text(Factor) + ")");
                    _peakUntil = Time.time + 1.5f;
                    _peak = 0f;
                }
            }
            if (_trace && _peakUntil >= 0f)
            {
                float speed = _body.velocity.magnitude;
                if (speed > _peak) _peak = speed;
                if (Time.time >= _peakUntil)
                {
                    _peakUntil = -1f;
                    Log.Info("BALL after release: peak " + _peak.ToString("F1", CultureInfo.InvariantCulture) + ", now "
                             + speed.ToString("F1", CultureInfo.InvariantCulture) + ", linked=" + linked);
                }
            }
            _wasLinked = linked;
        }

        private static bool IsLinked(CombatMovement m)
        {
            var links = m.Links;
            if (links == null) return false;
            foreach (ICombatLink l in links)
                if (l != null && l.IsEnabled) return true;
            return false;
        }

        // Replaces the CombatMovement.Push call in CombatController (gadget impulses).
        public static void Push(CombatMovement m, Vector3 direction, bool pct, float magnitude, bool ignorePushReceived)
        {
            var ball = m as BombMovement;
            // A spin release pushes the ball in the same frame its link breaks; the next BombFixedUpdate then scales the
            // whole release velocity, so while we still remember the ball as linked this push is left alone.
            if (ball != null && Factor != 1f && !IsLinked(ball) && !(ReferenceEquals(ball, _ball) && _wasLinked))
            {
                direction *= Factor;
                if (_trace) Log.Info("BALL impulse " + magnitude.ToString("F1", CultureInfo.InvariantCulture) + " pct=" + pct + " (k=" + Text(Factor) + ")");
            }
            m.Push(direction, pct, magnitude, ignorePushReceived);
        }

        // ------------------------------------------------------------------ live changes

        /// <summary>Server, once a second from Watchdog: live file, and the one-time announcement at match start.</summary>
        public static void Tick(HMMHub hub)
        {
            if (!Entry.ServerMode) return;
            ReadLiveFile(hub);
            if (!_announced && Factor != 1f && hub != null && hub.Match != null && hub.Match.State == MatchData.MatchState.MatchStarted)
            {
                _announced = true;
                SayAll(hub, "Ball speed in this match: [ffcc00]" + Text(Factor) + "[-]");
            }
        }

        private static void ReadLiveFile(HMMHub hub)
        {
            if (_liveFile == null) return;
            try
            {
                DateTime stamp = File.Exists(_liveFile) ? File.GetLastWriteTimeUtc(_liveFile) : DateTime.MinValue;
                if (stamp == _liveStamp) return;
                _liveStamp = stamp;
                if (stamp == DateTime.MinValue) return;
                foreach (string line in File.ReadAllLines(_liveFile))
                {
                    if (!line.StartsWith("ballspeed=", StringComparison.OrdinalIgnoreCase)) continue;
                    float k;
                    if (TryParse(line.Substring("ballspeed=".Length), out k) && k != Factor) Change(hub, k, "the host");
                }
            }
            catch (Exception e) { Log.Error("live settings: " + e.Message); }
        }

        private static void Change(HMMHub hub, float k, string who)
        {
            Log.Info("BALLSPEED " + Text(Factor) + " -> " + Text(k) + " by " + who);
            Factor = k;
            _announced = true;
            SayAll(hub, "Ball speed is now [ffcc00]" + Text(k) + "[-] (changed by " + who + ")");
        }

        private static void SayAll(HMMHub hub, string text)
        {
            try
            {
                if (hub != null && hub.Chat != null) CarSwap.SayAll(hub.Chat, text);
            }
            catch (Exception e) { Log.Error("ball speed message: " + e.Message); }
        }

        /// <summary>/ballspeed [K], routed by CarSwap.ServerChat.</summary>
        public static void Chat(ChatService chat, PlayerData player, string arg)
        {
            bool isHost = Host != null && player != null && !player.IsBot && string.Equals(player.Name, Host, StringComparison.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(arg))
            {
                CarSwap.Say(chat, player, "Ball speed: [ffcc00]" + Text(Factor) + "[-]."
                    + (isHost ? " Type /ballspeed NUMBER (0.5x to 3x, 1 = normal) to change it." : ""));
                return;
            }
            if (!isHost)
            {
                CarSwap.Say(chat, player, "Only the lobby host can change the ball speed.");
                return;
            }
            float k;
            if (!TryParse(arg, out k))
            {
                CarSwap.Say(chat, player, "Use a number from 0.5 to 3, like /ballspeed 1.5 (1 = normal).");
                return;
            }
            Change(GameHubBehaviour.Hub, k, player.Name);
        }
    }
}
