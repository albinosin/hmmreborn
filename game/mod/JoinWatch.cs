using System;
using System.Collections;
using System.Reflection;
using HeavyMetalMachines;
using HeavyMetalMachines.Frontend;
using HeavyMetalMachines.Match;
using Pocketverse;
using UniRx;
using UnityEngine;

namespace HmmReborn
{
    /// <summary>
    /// After connecting from the menu (casual queue, training), makes sure the client leaves the menu. The game's
    /// UserInfo.WaitForConnection only moves on by itself if the server is still awaiting connections when the client
    /// finishes loading the match data; if the server already started the car pick (it does as soon as the last human is
    /// in), only a reconnect goes to the pick, so a fresh connection stayed in the menu with the pick running on the
    /// server ("match found" never showed, the arena draw spun forever). Then we take the game's own reconnect entry.
    /// </summary>
    public static class JoinWatch
    {
        private const float GraceSeconds = 3f, GiveUpSeconds = 120f, MaxDrawSeconds = 30f;
        private static int _run;

        public static void Start(string who)
        {
            int run = ++_run;
            MainThreadDispatcher.StartCoroutine(Watch(run, who));
        }

        private static IEnumerator Watch(int run, string who)
        {
            float started = Time.realtimeSinceStartup, inPickSince = -1f, busySince = -1f;
            while (run == _run && Time.realtimeSinceStartup - started < GiveUpSeconds)
            {
                yield return new WaitForSeconds(0.5f);
                HMMHub hub = GameHubBehaviour.Hub;
                if (hub == null || hub.State == null || hub.Match == null) continue;
                if (!(hub.State.Current is MainMenu))
                {
                    Log.Info($"{who}: client in {hub.State.Current?.GetType().Name}, joined the match");
                    Casual.LeftMenu();
                    yield break;
                }
                MatchData.MatchState s = hub.Match.State;
                if (s < MatchData.MatchState.CharacterPick || s > MatchData.MatchState.MatchStarted) { inPickSince = -1f; continue; }
                // The arena draw runs ~10 s and then enters the pick itself; a draw stuck past MaxDrawSeconds is cut.
                if (ArenaSelectorBusy())
                {
                    if (busySince < 0f) busySince = Time.realtimeSinceStartup;
                    if (Time.realtimeSinceStartup - busySince < MaxDrawSeconds) { inPickSince = -1f; continue; }
                    Log.Error($"{who}: the arena draw is still spinning after {MaxDrawSeconds} s");
                }
                if (inPickSince < 0f) { inPickSince = Time.realtimeSinceStartup; continue; }
                if (Time.realtimeSinceStartup - inPickSince < GraceSeconds) continue;

                string step = s == MatchData.MatchState.CharacterPick ? "ReconnectGoToPick" : "ReconnectGoToLoading";
                Log.Info($"{who}: server at {s} but the client stayed in the menu, joining with UserInfo.{step}");
                try
                {
                    typeof(UserInfo).GetMethod(step, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                        .Invoke(hub.User, null);
                }
                catch (Exception e) { Log.Error($"{who}: {step} failed: {(e.InnerException ?? e).Message}"); }
                yield break;
            }
        }

        private static readonly FieldInfo SelectorVisible = typeof(ArenaSelectorGui).GetField("_visible", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo SelectorAnimation = typeof(ArenaSelectorGui).GetField("_mainInOutAnimation", BindingFlags.Instance | BindingFlags.NonPublic);

        /// <summary>
        /// The arena draw ("roleta") is on screen: in-animation, spin, selected card, out-animation. At its end the game
        /// itself calls GoToPickMode and enters the pick, so the reconnect entry must not cut it.
        /// </summary>
        private static bool ArenaSelectorBusy()
        {
            ArenaSelectorGui gui = UnityEngine.Object.FindObjectOfType<ArenaSelectorGui>();
            if (gui == null) return false;
            if (SelectorVisible != null && (bool)SelectorVisible.GetValue(gui)) return true;
            Animation anim = SelectorAnimation?.GetValue(gui) as Animation;
            return anim != null && anim.isPlaying;
        }
    }
}
