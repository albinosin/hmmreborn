using System;
using System.Collections;
using System.Threading;
using HeavyMetalMachines;
using HeavyMetalMachines.Frontend;
using HeavyMetalMachines.Match;
using HeavyMetalMachines.VFX;
using Pocketverse;
using Pocketverse.MuralContext;
using UniRx;
using UnityEngine;

namespace HmmReborn
{
    /// <summary>
    /// The connection to the match server dropped while the match is still running (queue, training or custom room):
    /// instead of the game's "Sua conexão com o servidor foi perdida" whose OK ends the whole session (back to the
    /// start screen), the client goes back to the menu and joins the running match again, as it joined it the first
    /// time (knock, connect, JoinWatch takes the game's reconnect entry into the pick or the loading). The server keeps
    /// the match for MatchEnd.AbandonSeconds. Only after RetrySeconds of failed attempts the game's window shows.
    /// </summary>
    public static class Rejoin
    {
        private const float RetrySeconds = 60f, BetweenAttempts = 4f, AttemptSeconds = 15f;

        private static string _host, _ticket;
        private static int _port;
        private static bool _running, _giveUp;

        /// <summary>A match was joined (after its knock): what a reconnect needs.</summary>
        public static void Remember(string host, int port, string ticket)
        {
            _host = host;
            _port = port;
            _ticket = ticket;
        }

        /// <summary>
        /// Start of NetworkClient.ShowDisconnectionWindow(message, okText, onOk). True = we reconnect, the window is not
        /// shown.
        /// </summary>
        public static bool Lost(object client, string message, string okText, Action onOk)
        {
            if (_giveUp || _running || !ArenaHubStore.Active || Entry.ServerMode || _host == null) return false;
            HMMHub hub = GameHubBehaviour.Hub;
            if (hub == null || hub.Match == null || hub.State == null) return false;
            MatchData.MatchState s = hub.Match.State;
            if (s < MatchData.MatchState.CharacterPick || s > MatchData.MatchState.MatchStarted || hub.Match.MatchOver) return false;
            if (hub.State.Current is MainMenu) return false;
            Log.Info($"REJOIN: connection lost in {hub.State.Current?.GetType().Name} (match {s}), joining {_host}:{_port} again");
            _running = true;
            MainThreadDispatcher.StartCoroutine(Run(client, message, okText, onOk));
            return true;
        }

        private static IEnumerator Run(object client, string message, string okText, Action onOk)
        {
            Hint("Conexão com a partida perdida. Reconectando...");
            yield return LeaveToMenu();

            float until = Time.realtimeSinceStartup + RetrySeconds;
            int attempt = 0;
            while (Time.realtimeSinceStartup < until)
            {
                attempt++;
                HMMHub hub = GameHubBehaviour.Hub;
                if (!(hub.State.Current is MainMenu)) { Log.Info($"REJOIN: back in the match ({hub.State.Current?.GetType().Name})"); _running = false; yield break; }

                string ip = null, error = null;
                bool done = false;
                var knock = new Thread(() =>
                {
                    try { ip = Training.Knock(_host, _port, _ticket); }
                    catch (Exception e) { error = e.Message; }
                    done = true;
                }) { IsBackground = true };
                knock.Start();
                while (!done) yield return null;
                if (error != null)
                {
                    // Refused: the match is over or the server is gone, nothing to go back to.
                    Log.Error($"REJOIN: knock {attempt} failed: {error}");
                    break;
                }

                bool failed = false;
                hub.Server.ServerIp = ip;
                hub.Server.ServerPort = _port;
                hub.Swordfish.Msg.ClientMatchId = Guid.NewGuid();
                Training.FromMenu = true;
                Log.Info($"REJOIN: attempt {attempt}, connecting to {ip}:{_port}");
                hub.User.ConnectToServer(false, () => failed = true, null);
                JoinWatch.Start("REJOIN");

                float giveUpAttempt = Time.realtimeSinceStartup + AttemptSeconds;
                while (!failed && hub.State.Current is MainMenu && Time.realtimeSinceStartup < giveUpAttempt) yield return null;
                if (!(hub.State.Current is MainMenu))
                {
                    Log.Info($"REJOIN: back in the match ({hub.State.Current?.GetType().Name})");
                    _running = false;
                    yield break;
                }
                Log.Error($"REJOIN: attempt {attempt} did not get in ({(failed ? "connection failed" : "timed out")})");
                yield return new WaitForSeconds(BetweenAttempts);
            }

            // No way back: the game's own window and its OK (end of session), as without us.
            Log.Error("REJOIN: giving up");
            _running = false;
            _giveUp = true;
            try
            {
                client.GetType().GetMethod("ShowDisconnectionWindow", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)
                    ?.Invoke(client, new object[] { message, okText, onOk });
            }
            catch (Exception e) { Log.Error("REJOIN: showing the game's window failed: " + (e.InnerException ?? e).Message); }
            finally { _giveUp = false; }
        }

        /// <summary>Back to the main menu: the game's own "back" of a match, or its cleanup + menu state before the match.</summary>
        private static IEnumerator LeaveToMenu()
        {
            HMMHub hub = GameHubBehaviour.Hub;
            try
            {
                var game = UnityEngine.Object.FindObjectOfType<HeavyMetalMachines.Frontend.Game>();
                if (game != null) game.ClearBackToMain();
                else
                {
                    Mural.PostAll(new CleanupMessage(), typeof(ICleanupListener));
                    hub.State.GotoState(hub.State.getGameState(GameState.GameStateKind.MainMenu), false);
                }
            }
            catch (Exception e) { Log.Error("REJOIN: back to the menu failed: " + e.Message); }
            float until = Time.realtimeSinceStartup + 30f;
            while (!(hub.State.Current is MainMenu) && Time.realtimeSinceStartup < until) yield return null;
            yield return new WaitForSeconds(2f); // the menu's screens finish loading
            Log.Info($"REJOIN: in {hub.State.Current?.GetType().Name}");
        }

        private static void Hint(string text)
        {
            try
            {
                var hint = new BaseHintContent(text, 6f, true, null, "SystemMessage");
                SingletonMonoBehaviour<PanelController>.Instance.ShowMessageHint(hint, StackableHintKind.None, HintColorScheme.System);
            }
            catch (Exception e) { Log.Error("REJOIN: hint failed: " + e.Message); }
        }
    }
}
