using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using HeavyMetalMachines.Frontend;
using HeavyMetalMachines.VFX;
using Pocketverse;
using UnityEngine;
using UnityEngine.Networking;

namespace HmmReborn
{
    /// <summary>
    /// The game's "Partida Normal" (casual 4x4) on ArenaHub. Offline, the play button waited 1 s and connected to the
    /// configured server (MainMenu.SkipSwordfishStartMatch). Now: the game joins the ArenaHub queue and polls it while
    /// the menu shows "procurando partida"; when the API starts the match (8 players, or bots in the empty seats after a
    /// while), it knocks the gatekeeper with its ticket, waits for the server to come up and connects. Cancel leaves the queue.
    /// </summary>
    public static class Casual
    {
        [Serializable]
        private class QueueDto
        {
            public string state, error;
            public int players, waitedSeconds, botsInSeconds, humans, acceptSeconds, acceptLeft;
            public string[] accepted;
            [NonSerialized] public Training.TrainingDto match; // read on its own (Call.Parse)
        }

        private const float PollSeconds = 2f;
        private const int AcceptSeconds = 30; // the API's Game:QueueAcceptTime (it sends the real value)
        private const int MaxPollErrors = 5;

        // Each search has a number: cancel (or a new search) bumps it and the running coroutine stops at its next step.
        private static int _run;
        private static bool _queued;
        // "Partida encontrada" window: 0 = waiting for the player, 1 = accepted, -1 = refused.
        private static int _answer;
        private static bool _asking;

        /// <summary>Replaces SkipSwordfishStartMatch when the ArenaHub launcher started the game; null = the game's own.</summary>
        public static IEnumerator Search(object mainMenu)
        {
            if (!ArenaHubStore.Active || Entry.ServerMode) return null;
            return Run(mainMenu as GameState, ++_run);
        }

        private static float _followedAt = -100f;

        /// <summary>
        /// A group member's game, when the owner queued (<see cref="PartyGroup"/>): joins the queue too, showing the same
        /// search as the play button. The API puts the group together in a match, on one team.
        /// </summary>
        internal static void Follow()
        {
            if (!ArenaHubStore.Active || Entry.ServerMode || _queued || Time.realtimeSinceStartup - _followedAt < 10f) return;
            var menu = GameHubBehaviour.Hub?.State?.Current as MainMenu;
            if (menu == null) return;
            _followedAt = Time.realtimeSinceStartup;
            Log.Info("ArenaHub queue: the group owner queued, following");
            UniRx.MainThreadDispatcher.StartCoroutine(Run(menu, ++_run));
        }

        /// <summary>MainMenu.CancelMatchMaking: leaves the queue. True = skip the game's own (the dead Swordfish queue).</summary>
        public static bool Cancel()
        {
            if (!ArenaHubStore.Active || Entry.ServerMode) return false;
            _run++;
            QueueUi(false);
            if (_queued)
            {
                _queued = false;
                try { ArenaHubStore.Request("POST", "/queue/leave"); Log.Info("ArenaHub queue: left"); }
                catch (Exception e) { Log.Error("ArenaHub queue: leave failed: " + e.Message); }
            }
            return true;
        }

        private static IEnumerator Run(GameState menu, int run)
        {
            string car = ArenaHubStore.Setting("ARENAHUB_CAR"), skin = ArenaHubStore.Setting("ARENAHUB_SKIN") ?? "0";
            string body = "{" + (car != null ? "\"car\":\"" + Training.Esc(car) + "\"," : "") + "\"skin\":\"" + Training.Esc(skin) + "\"}";
            Log.Info($"ArenaHub queue: joining, car {car ?? "default"} skin {skin}");

            var call = new Call("POST", "/queue/join", body);
            yield return call.Send();
            if (run != _run) yield break;
            if (call.Error != null) { Fail(menu, call.Error); yield break; }
            _queued = true;
            QueueUi(true);

            // waiting -> found (the "Partida encontrada" window: everyone has to accept) -> starting -> match.
            // Someone refusing puts the others back to waiting (found again later); refusing or not answering ends it here.
            QueueDto q = call.Parse();
            int errors = 0, lastPlayers = -1;
            bool offered = false, answered = false;
            float startingAt = -1f;
            var shown = new HashSet<string>();
            while (q.state == "waiting" || q.state == "starting" || q.state == "found")
            {
                if (q.state == "found")
                {
                    if (!offered)
                    {
                        offered = true;
                        answered = false;
                        shown.Clear();
                        _answer = 0;
                        _asking = true;
                        Log.Info($"ArenaHub queue: match found ({q.humans} player(s)), {q.acceptLeft} s to accept");
                        MatchMade(Math.Max(1, q.humans), q.acceptLeft > 0 ? q.acceptLeft : AcceptSeconds);
                    }
                    string[] fresh = (q.accepted ?? new string[0]).Where(id => !string.IsNullOrEmpty(id) && shown.Add(id)).ToArray();
                    if (fresh.Length > 0) Answers(fresh);
                    if (_answer == -1 && !answered)
                    {
                        answered = true;
                        _asking = false;
                        Log.Info("ArenaHub queue: match refused");
                        try { ArenaHubStore.Request("POST", "/queue/decline"); } catch (Exception e) { Log.Error("ArenaHub queue: decline failed: " + e.Message); }
                        QueueUi(false);
                        yield break;
                    }
                    if (_answer == 1 && !answered)
                    {
                        answered = true;
                        Log.Info("ArenaHub queue: accepted, waiting for the others");
                        call = new Call("POST", "/queue/accept", null);
                        yield return call.Send();
                        if (run != _run) { _asking = false; yield break; }
                        if (call.Error == null) { q = call.Parse(); continue; }
                        Log.Error("ArenaHub queue: accept failed: " + call.Error);
                    }
                }
                else if (offered && q.state == "waiting")
                {
                    // Someone refused or didn't answer: back to searching, in our place.
                    offered = false;
                    _asking = false;
                    Log.Info("ArenaHub queue: another player refused, back in the queue");
                    Unoffer();
                }
                else if (q.state == "starting" && startingAt < 0f) startingAt = Time.realtimeSinceStartup;
                if (q.state == "waiting" && q.players != lastPlayers)
                {
                    lastPlayers = q.players;
                    Log.Info($"ArenaHub queue: {q.players} waiting, bots in {q.botsInSeconds} s");
                }
                yield return new WaitForSeconds(offered ? 0.5f : PollSeconds);
                if (run != _run) { _asking = false; yield break; }
                call = new Call("GET", "/queue", null);
                yield return call.Send();
                if (run != _run) { _asking = false; yield break; }
                if (call.Error != null)
                {
                    Log.Error("ArenaHub queue: poll failed: " + call.Error);
                    if (++errors >= MaxPollErrors) { _queued = false; _asking = false; Fail(menu, call.Error); yield break; }
                    continue;
                }
                errors = 0;
                q = call.Parse();
            }
            _queued = false;
            _asking = false;
            if (q.state == "left")
            {
                Log.Info("ArenaHub queue: " + q.error);
                Fail(menu, q.error ?? "o grupo saiu da fila");
                yield break;
            }
            if (q.state != "match" || q.match == null || string.IsNullOrEmpty(q.match.ticket))
            {
                Log.Error("ArenaHub queue: unexpected answer: " + call.Text);
                Fail(menu, string.IsNullOrEmpty(q.error) ? "a fila foi encerrada" : q.error);
                yield break;
            }

            var t = q.match;
            WaitingServer();
            float foundAt = startingAt >= 0f ? startingAt : Time.realtimeSinceStartup; // the server starts once everyone accepted
            Log.Info($"ArenaHub queue: accepted, match at {t.host}:{t.port} (team {t.team}), knocking");
            string ip = null, knockError = null;
            bool knocked = false;
            var knock = new Thread(() =>
            {
                try { ip = Training.Knock(t.host, t.port, t.ticket); }
                catch (Exception e) { knockError = e.Message; }
                knocked = true;
            }) { IsBackground = true };
            knock.Start();
            while (!knocked) yield return null;
            if (run != _run) yield break;
            if (knockError != null) { Fail(menu, knockError); yield break; }
            Rejoin.Remember(t.host, t.port, t.ticket);

            // The server started when the match was formed; the accept window already took part of its boot time.
            float boot = Math.Max(1f, Training.ServerBootSeconds - (Time.realtimeSinceStartup - foundAt));
            Log.Info($"ArenaHub queue: let in, connecting to {ip}:{t.port} in {boot:0.0} s");
            yield return new WaitForSeconds(boot);
            if (run != _run) yield break;

            // The window keeps showing the connection (WaitingServer); the search state is cleared once the client leaves
            // the menu (JoinWatch -> LeftMenu), clearing it here closed the window before the arena draw.
            Entry.SetMatchChoice(t.car, t.skin, t.team);
            Training.FromMenu = true;
            var hub = GameHubBehaviour.Hub;
            hub.Server.ServerIp = ip;
            hub.Server.ServerPort = t.port;
            hub.Swordfish.Msg.ClientMatchId = Guid.NewGuid();
            hub.User.ConnectToServer(false, () => Fail(menu, "não consegui conectar ao servidor da partida"), null);
            JoinWatch.Start("ArenaHub queue");
        }

        /// <summary>Back to the menu (what the game does when its own connect fails), with the reason on screen.</summary>
        private static void Fail(GameState menu, string reason)
        {
            Log.Error("ArenaHub queue: " + reason);
            QueueUi(false);
            try
            {
                var hint = new BaseHintContent(reason, 10f, true, null, "SystemMessage");
                SingletonMonoBehaviour<PanelController>.Instance.ShowMessageHint(hint, StackableHintKind.None, HintColorScheme.System);
            }
            catch (Exception e) { Log.Error("ArenaHub queue: could not show the message: " + e.Message); }
            try { if (menu != null) GameHubBehaviour.Hub.State.GotoState(menu, false); }
            catch (Exception e) { Log.Error("ArenaHub queue: could not go back to the menu: " + e.Message); }
        }

        /// <summary>
        /// The menu's "procurando partida" panel (with its timer and cancel button) appears when Swordfish says the player
        /// joined a queue: SwordfishMatchmaking.Connected + OnClientConnectedEvent (MainMenuGui.OnSearchingForAMatch), and
        /// hides on OnClientDisconnectedEvent. Offline nothing says it, so the menu just went back to the start; we say it.
        /// </summary>
        /// <summary>Back in the menu after a match (MatchEnd): no search panel left over.</summary>
        internal static void ResetUi()
        {
            if (!ArenaHubStore.Active || Entry.ServerMode) return;
            _queued = false;
            QueueUi(false);
        }

        private static void QueueUi(bool searching)
        {
            try
            {
                const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                object mm = GameHubBehaviour.Hub.Swordfish.Msg.Matchmaking;
                var type = mm.GetType();
                var connected = type.GetField("Connected", F);
                if (connected != null && (bool)connected.GetValue(mm) == searching) return;
                connected?.SetValue(mm, searching);
                if (!searching)
                {
                    type.GetField("WaitingForMatchResult", F)?.SetValue(mm, false);
                    var state = type.GetField("State", F);
                    state?.SetValue(mm, Enum.ToObject(state.FieldType, 0)); // None
                }
                if (searching) type.GetProperty("MatchMadeQueue", F)?.GetSetMethod(true)?.Invoke(mm, new object[] { "Normal" });
                // Each listener on its own: after a match a dead one (a menu screen from before) threw and the rest of
                // the menu never heard it.
                var handler = type.GetField(searching ? "OnClientConnectedEvent" : "OnClientDisconnectedEvent", F)?.GetValue(mm) as Action;
                if (handler != null)
                    foreach (Delegate d in handler.GetInvocationList())
                    {
                        try { ((Action)d)(); }
                        catch (Exception e) { Log.Error($"ArenaHub queue: search panel listener {d.Method.DeclaringType?.Name}.{d.Method.Name}: {e.GetType().Name} {e.Message}"); }
                    }
            }
            catch (Exception e) { Log.Error("ArenaHub queue: search panel: " + e); }
        }

        /// <summary>
        /// Everyone accepted, the server is starting: the game's own next step (MatchStatsGui WaitingServer, which it
        /// enters when Swordfish says the match Started). The window stays, titled "MatchWaitingServerResponse", then
        /// follows the connection ("MatchOpening", "MatchEstablished") until the arena draw closes it. In WaitingServer
        /// the window only stays while Swordfish's state is Started; the state goes to Started after the interface moved
        /// (in MatchMadeWaiting, Started would make the game call Swordfish's ConnectToMatch).
        /// </summary>
        private static void WaitingServer()
        {
            try
            {
                const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                var gui = UnityEngine.Object.FindObjectOfType<MatchStatsGui>();
                if (gui == null) return;
                // The connection text only changes on a new client state: start from the current one (after an earlier
                // match it is Closed, which would read as "the match closed" and hide the window).
                var net = typeof(MatchStatsGui).GetField("_netClient", F)?.GetValue(gui);
                var netState = net?.GetType().GetField("State", F)?.GetValue(net);
                if (netState != null) typeof(MatchStatsGui).GetField("_lastConnectionState", F)?.SetValue(gui, netState);
                var prop = typeof(MatchStatsGui).GetProperty("MMInterfaceState", F);
                prop.GetSetMethod(true).Invoke(gui, new[] { Enum.ToObject(prop.PropertyType, 2) }); // WaitingServer
                object mm = GameHubBehaviour.Hub.Swordfish.Msg.Matchmaking;
                var state = mm.GetType().GetField("State", F);
                state?.SetValue(mm, Enum.ToObject(state.FieldType, 3)); // Started
                Log.Info("ArenaHub queue: window waiting for the server");
            }
            catch (Exception e) { Log.Error("ArenaHub queue: waiting-server window: " + e.Message); }
        }

        /// <summary>
        /// The client left the menu for the match: Swordfish's search state goes back to nothing, quietly (the menu's
        /// screens are gone, nobody to tell), so the menu is not still "in the queue" when the player comes back.
        /// </summary>
        internal static void LeftMenu()
        {
            if (!ArenaHubStore.Active || Entry.ServerMode) return;
            try
            {
                const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                object mm = GameHubBehaviour.Hub.Swordfish.Msg.Matchmaking;
                var type = mm.GetType();
                type.GetField("Connected", F)?.SetValue(mm, false);
                type.GetField("WaitingForMatchResult", F)?.SetValue(mm, false);
                var state = type.GetField("State", F);
                state?.SetValue(mm, Enum.ToObject(state.FieldType, 0)); // None
            }
            catch (Exception e) { Log.Error("ArenaHub queue: clearing the search state: " + e.Message); }
        }

        /// <summary>MainMenu.SendMatchAccepted (the window's accept button). True = skip the dead Swordfish accept.</summary>
        public static bool Accept()
        {
            if (!_asking) return false;
            _answer = 1;
            return true;
        }

        /// <summary>MainMenu.SendRejectMatch (refuse button, or the window's time out).</summary>
        public static bool Refuse()
        {
            if (!_asking) return false;
            _answer = -1;
            return true;
        }

        /// <summary>
        /// The menu's "Partida encontrada" window (MatchAcceptGui) opens when MatchStatsGui sees Swordfish's matchmaking
        /// connected with State = Made and the queue named "Normal" (FakeMatchmakingService.GetCurrentQueueName, see
        /// <see cref="QueueName"/>). Bots shown = total - players; the window counts down the accept time.
        /// </summary>
        private static void MatchMade(int humans, int seconds)
        {
            try
            {
                const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                object mm = GameHubBehaviour.Hub.Swordfish.Msg.Matchmaking;
                var type = mm.GetType();
                type.GetField("_numPlayersInMatchMade", F)?.SetValue(mm, humans);
                type.GetField("_totalPlayersAndBotsInMatchMade", F)?.SetValue(mm, 8);
                type.GetField("_matchAcceptTimeout", F)?.SetValue(mm, seconds * 1000); // the window counts in ms
                type.GetProperty("MatchId", F)?.GetSetMethod(true)?.Invoke(mm, new object[] { Guid.NewGuid() });
                type.GetField("Undefined", F)?.SetValue(mm, false);
                type.GetField("WaitingForMatchResult", F)?.SetValue(mm, true);
                var state = type.GetField("State", F);
                state?.SetValue(mm, Enum.ToObject(state.FieldType, 1)); // Made
            }
            catch (Exception e) { Log.Error("ArenaHub queue: match found window: " + e.Message); }
        }

        /// <summary>Green skulls: these players accepted (SwordfishMatchmaking.OnMatchAcceptedEvent, what Swordfish sent).</summary>
        private static void Answers(string[] accepted)
        {
            try
            {
                const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                object mm = GameHubBehaviour.Hub.Swordfish.Msg.Matchmaking;
                (mm.GetType().GetField("OnMatchAcceptedEvent", F)?.GetValue(mm) as Action<string[]>)?.Invoke(accepted);
            }
            catch (Exception e) { Log.Error("ArenaHub queue: accepted players: " + e.Message); }
        }

        /// <summary>The offer fell through (someone refused): the window closes and the menu is searching again.</summary>
        private static void Unoffer()
        {
            try
            {
                const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                var gui = UnityEngine.Object.FindObjectOfType<MatchAcceptGui>();
                if (gui != null) typeof(MatchAcceptGui).GetMethod("HideAcceptanceWindow", F)?.Invoke(gui, new object[] { true });
                object mm = GameHubBehaviour.Hub.Swordfish.Msg.Matchmaking;
                var type = mm.GetType();
                type.GetField("WaitingForMatchResult", F)?.SetValue(mm, false);
                var state = type.GetField("State", F);
                state?.SetValue(mm, Enum.ToObject(state.FieldType, 0)); // None: searching (Connected stays true)
            }
            catch (Exception e) { Log.Error("ArenaHub queue: closing the match found window: " + e.Message); }
        }

        /// <summary>What the menu sees while the window should be up (MatchStatsGui only opens it for the "Normal" queue).</summary>
        private static void Trace()
        {
            try
            {
                const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                var hub = GameHubBehaviour.Hub;
                object mm = hub.Swordfish.Msg.Matchmaking;
                var svc = hub.MatchmakingService;
                string queue;
                try { queue = svc == null ? "(no service)" : svc.GetCurrentQueueName() ?? "(null)"; } catch (Exception e) { queue = "throws " + e.GetType().Name; }
                var gui = UnityEngine.Object.FindObjectOfType<MatchStatsGui>();
                object ui = gui == null ? "(no gui)" : gui.GetType().GetProperty("MMInterfaceState", F)?.GetValue(gui, null);
                Log.Info($"ArenaHub queue: window check ui={ui} connected={mm.GetType().GetField("Connected", F)?.GetValue(mm)} " +
                         $"state={mm.GetType().GetField("State", F)?.GetValue(mm)} service={svc?.GetType().Name} queue={queue} game={hub.State.Current?.GetType().Name}");
            }
            catch (Exception e) { Log.Error("ArenaHub queue: window check: " + e.Message); }
        }

        /// <summary>FakeMatchmakingService.GetCurrentQueueName (throws offline): "Normal" while a match is being offered.</summary>
        public static string QueueName() => _asking ? "Normal" : null;

        /// <summary>One API call a coroutine waits on without freezing the menu.</summary>
        private class Call
        {
            private readonly string _method, _path, _body;
            public string Text, Error;

            public Call(string method, string path, string body) { _method = method; _path = path; _body = body; }

            public IEnumerator Send()
            {
                UnityWebRequest req = null;
                try { req = ArenaHubStore.Begin(_method, _path, _body); }
                catch (Exception e) { Error = e.Message; }
                if (req == null) yield break;
                using (req)
                {
                    yield return req.SendWebRequest();
                    try { Text = ArenaHubStore.Finish(req); }
                    catch (Exception e) { Error = e.Message; }
                }
            }

            /// <summary>JsonUtility leaves a nested object of a mod type empty, so "match":{...} is cut out and read alone.</summary>
            public QueueDto Parse()
            {
                var q = JsonUtility.FromJson<QueueDto>(Text) ?? new QueueDto { state = "error" };
                int at = Text.IndexOf("\"match\":{", StringComparison.Ordinal);
                if (at >= 0)
                {
                    int start = Text.IndexOf('{', at), end = Text.IndexOf('}', start);
                    if (end > start) q.match = JsonUtility.FromJson<Training.TrainingDto>(Text.Substring(start, end - start + 1));
                }
                return q;
            }
        }
    }
}
