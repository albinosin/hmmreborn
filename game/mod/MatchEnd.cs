using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HeavyMetalMachines;
using HeavyMetalMachines.Bank;
using HeavyMetalMachines.Combat.Gadget;
using HeavyMetalMachines.Match;
using Pocketverse;
using UnityEngine;

namespace HmmReborn
{
    /// <summary>
    /// What happens when a match is over. Server: write the result and statistics lines the API reads, detect matches
    /// every human abandoned, log live statistics every 30 s, and quit after the configured delay (the game's own finish
    /// state idles forever and keeps the port). Client: once the server is gone after the match, quit, or go back to the
    /// menu for matches joined from the menu.
    /// The API parses "MATCH RESULT:" and "MATCH STATS:" with anchored regular expressions: keep these lines' shapes.
    /// </summary>
    public class MatchEnd : MonoBehaviour
    {
        /// <summary>How long every human may be gone before the match counts as abandoned. Our Rejoin window equals it.</summary>
        public const float AbandonSeconds = 90f;
        private const float StatsEverySeconds = 30f;

        private static float _quitAt = -1f;          // realtime; -1 = no quit scheduled
        private static bool _backInMenu;
        private float _nextClientCheck;

        // Abandon detection state (per process: one match per server process).
        private static readonly HashSet<string> SeenConnected = new HashSet<string>();
        private static readonly Dictionary<string, float> GoneSince = new Dictionary<string, float>();
        private static readonly HashSet<string> SeenTeams = new HashSet<string>();
        private static float _everyoneGoneSince = -1f;
        private static bool _abandoned;
        private static float _nextStats;

        public static void Attach(HMMHub hub)
        {
            if (hub != null && hub.gameObject.GetComponent<MatchEnd>() == null) hub.gameObject.AddComponent<MatchEnd>();
        }

        // ------------------------------------------------------------------ server: normal end

        public static void OnState(object state)
        {
            if (!Entry.ServerMode || !(state is HeavyMetalMachines.Server.ServerFinish)) return;
            HMMHub hub = GameHubBehaviour.Hub;
            if (hub == null || hub.Match == null)
            {
                Log.Info("MATCH RESULT: winner=unknown (no match data)");
            }
            else
            {
                MatchData.MatchState s = hub.Match.State;
                string winner = s == MatchData.MatchState.MatchOverRedWins ? "red"
                    : s == MatchData.MatchState.MatchOverBluWins ? "blue"
                    : s == MatchData.MatchState.MatchOverTie ? "none" : "unknown";
                Log.Info("MATCH RESULT: winner=" + winner + " state=" + s);
                LogStats(hub);
                MeasureMissions(hub);
            }
            if (Entry.EndQuitDelay <= 0) return;
            _quitAt = Time.realtimeSinceStartup + Entry.EndQuitDelay;
            Log.Info("MATCH END: server quits in " + Entry.EndQuitDelay.ToString("0", CultureInfo.InvariantCulture) + "s");
        }

        private static void MeasureMissions(HMMHub hub)
        {
            try { Missions.Measure(hub); }
            catch (Exception e) { Log.Error("missions measure failed: " + e.Message); }
        }

        // ------------------------------------------------------------------ statistics

        /// <summary>
        /// One line per human with a car. Every field before name= is key=integer (or team=word) and one space; the name
        /// goes last because it may contain spaces. The API keeps the last line per name.
        /// </summary>
        internal static void LogStats(HMMHub hub)
        {
            try
            {
                if (hub == null || hub.Players == null || hub.Players.PlayersAndBots == null) return;
                foreach (PlayerData p in hub.Players.PlayersAndBots)
                {
                    if (p == null || p.IsBot || p.IsNarrator || p.CharacterInstance == null) continue;
                    PlayerStats st = p.CharacterInstance.GetBitComponent<PlayerStats>();
                    if (st == null) continue;
                    string team = p.Team == TeamKind.Red ? "red" : p.Team == TeamKind.Blue ? "blue" : "none";
                    int car = p.Character != null ? p.Character.CharacterId : -1;
                    bool left = false;
                    float since;
                    if (!p.Connected && p.Name != null && GoneSince.TryGetValue(p.Name, out since))
                        left = Time.realtimeSinceStartup - since >= AbandonSeconds;
                    Log.Info("MATCH STATS: team=" + team
                             + " car=" + car
                             + " kills=" + st.KillsAndAssists
                             + " deaths=" + st.Deaths
                             + " damage=" + (int)st.DamageDealtToPlayers
                             + " repair=" + (int)st.HealingProvided
                             + " distance=" + (int)st.TravelledDistance
                             + " boosts=" + st.GetGadgetUses(GadgetSlot.BoostGadget)
                             + " tackled=" + st.BombTakenCount
                             + " dropped=" + st.BombCarrierKills
                             + " delivered=" + st.BombsDelivered
                             + (left ? " left=1" : "")
                             + " name=" + p.Name);
                }
            }
            catch (Exception e) { Log.Error("MATCH STATS failed: " + e.Message); }
        }

        /// <summary>Server, once a second from Watchdog: statistics every 30 s while the cars exist (live stats for the API).</summary>
        internal static void PeriodicStats(HMMHub hub)
        {
            if (!Entry.ServerMode || hub == null || hub.Players == null || hub.Match == null) return;
            if (hub.Match.MatchOver) return;
            List<PlayerData> all = hub.Players.PlayersAndBots;
            if (all == null || all.Count == 0 || all.Any(p => p == null || p.CharacterInstance == null)) return;
            if (Time.unscaledTime < _nextStats) return;
            if (_nextStats == 0f) { _nextStats = Time.unscaledTime + StatsEverySeconds; return; } // first 30 s after the cars appear
            _nextStats = Time.unscaledTime + StatsEverySeconds;
            LogStats(hub);
        }

        // ------------------------------------------------------------------ server: abandon

        internal static void CheckAbandon(HMMHub hub)
        {
            if (!Entry.ServerMode || _abandoned || hub == null || hub.Match == null || hub.Players == null) return;
            if (IsOver(hub.Match.State)) return;
            List<PlayerData> all = hub.Players.PlayersAndBots;
            if (all == null) return;
            List<PlayerData> humans = all.Where(p => p != null && !p.IsBot && !p.IsNarrator).ToList();
            if (humans.Count == 0) return;

            float now = Time.realtimeSinceStartup;
            bool anyConnected = false;
            foreach (PlayerData p in humans)
            {
                string name = p.Name ?? "";
                if (p.Connected)
                {
                    anyConnected = true;
                    if (SeenConnected.Add(name)) SeenTeams.Add(p.Team == TeamKind.Red ? "red" : p.Team == TeamKind.Blue ? "blue" : "none");
                    if (GoneSince.Remove(name)) Log.Info("MATCH: " + name + " is back");
                }
                else if (SeenConnected.Contains(name) && !GoneSince.ContainsKey(name))
                {
                    GoneSince[name] = now;
                    Log.Info("MATCH: " + name + " left; abandoned unless back in " + (int)AbandonSeconds + "s");
                }
            }

            if (SeenConnected.Count == 0 || anyConnected)
            {
                _everyoneGoneSince = -1f;
                return;
            }
            if (_everyoneGoneSince < 0f)
            {
                _everyoneGoneSince = now;
                Log.Info("MATCH: every player left; abandoned in " + (int)AbandonSeconds + "s unless one comes back");
                return;
            }
            if (now - _everyoneGoneSince < AbandonSeconds) return;

            _abandoned = true;
            // Only one side ever had humans: the other side wins. Humans on both sides (or neither recognised): no winner.
            bool red = SeenTeams.Contains("red"), blue = SeenTeams.Contains("blue");
            string winner = blue && !red ? "red" : red && !blue ? "blue" : "none";
            Log.Info("MATCH RESULT: winner=" + winner + " state=Abandoned");
            LogStats(hub);
            MeasureMissions(hub);
            _quitAt = now + 1f;
        }

        private static bool IsOver(MatchData.MatchState s) =>
            s == MatchData.MatchState.MatchOverRedWins || s == MatchData.MatchState.MatchOverBluWins || s == MatchData.MatchState.MatchOverTie;

        // ------------------------------------------------------------------ per frame

        private void Update()
        {
            try { Tick(); }
            catch (Exception e) { Log.Error("match end update failed: " + e.Message); }
        }

        private void Tick()
        {
            if (_quitAt >= 0f && Time.realtimeSinceStartup >= _quitAt)
            {
                _quitAt = -1f;
                if (!Entry.ServerMode && Training.FromMenu && BackToMenu()) return;
                Log.Info("MATCH END: quitting");
                Application.Quit();
                return;
            }
            if (Entry.ServerMode || Time.unscaledTime < _nextClientCheck) return;
            _nextClientCheck = Time.unscaledTime + 1f;

            HMMHub hub = GameHubBehaviour.Hub;
            if (hub == null) return;
            if (_backInMenu)
            {
                // The finished match stays in hub.Match until the next one starts; wait until it is gone.
                if (hub.Match == null || !hub.Match.MatchOver) _backInMenu = false;
                return;
            }
            if (_quitAt >= 0f || hub.Match == null || !hub.Match.MatchOver) return;
            var client = hub.Net as NetworkClient;
            if (client == null || client.IsConnected()) return;
            _quitAt = Time.realtimeSinceStartup + 2f;
            Log.Info(Training.FromMenu
                ? "MATCH END: server closed after the match, back to the menu in 2s"
                : "MATCH END: server closed after the match, client quits in 2s");
        }

        /// <summary>Same as the results screen's back button. False when it cannot be done (the caller then quits).</summary>
        private static bool BackToMenu()
        {
            try
            {
                var game = FindObjectOfType<HeavyMetalMachines.Frontend.Game>();
                if (game == null)
                {
                    Log.Error("MATCH END: no game state to leave");
                    return false;
                }
                Training.FromMenu = false;
                _backInMenu = true;
                Log.Info("MATCH END: back to the main menu");
                game.ClearBackToMain();
                Casual.ResetUi();
                return true;
            }
            catch (Exception e)
            {
                Log.Error("MATCH END: back to the menu failed: " + e.Message);
                return false;
            }
        }
    }
}
