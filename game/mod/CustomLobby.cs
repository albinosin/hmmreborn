using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using ClientAPI.Matchmaking.Lobby.Token;
using ClientAPI.Objects.Partial;
using HeavyMetalMachines.CustomMatch;
using HeavyMetalMachines.Frontend;
using HeavyMetalMachines.VFX;
using HeavyMetalMachines.VFX.PlotKids;
using Pocketverse;
using UniRx;
using Lobby = ClientAPI.Objects.Partial.Lobby;
using LobbyToken = ClientAPI.Matchmaking.Lobby.Token.LobbyToken;
using UnityEngine;
using UnityEngine.Networking;

namespace HmmReborn
{
    /// <summary>
    /// The game's "Partida Customizada" (create a room, join by access code, teams, kick, arena, start) talked to the
    /// official backend's lobby service, which is gone. Now it runs on ArenaHub rooms (the same rooms as the launcher):
    /// create/join call the API, the game's lobby object (LobbyService.lobby) is rebuilt from the room every poll and the
    /// lobby window is redrawn; its actions (team change, swap, kick, arena, leave, start) go to the API. When the room's
    /// match is on, every player in it through the game knocks the gatekeeper and connects, like the casual queue.
    /// </summary>
    public static class CustomLobby
    {
        private const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const float PollSeconds = 2f;

        [Serializable] private class RoomDto { public string code, name, status; public int hostUserId, arena, revision, blueBots, redBots; }
        [Serializable] private class MemberDto { public int userId; public string username, team, car, skin; public bool ready, isHost, inGame; }
        [Serializable] private class ConnDto { public int matchId, port, scoreToWin; public string host, ticket, team; }

        private class Room
        {
            public RoomDto Info;
            public List<MemberDto> Members = new List<MemberDto>();
            public ConnDto Connection;
        }

        private static string _code;     // the room I'm in through the game (null = none)
        private static int _myId;
        private static int _run;         // bumps on leave: the poll stops
        private static int _revision = -1;
        private static int _connectedMatch;
        private static bool _starting;
        private static Room _room;

        public static bool Active => ArenaHubStore.Active && !Entry.ServerMode;

        // ------------------------------------------------------------------ create / join (CustomMatchController)

        /// <summary>CustomMatchController.CreateLobby: an ArenaHub room. True = skip the game's own.</summary>
        public static bool Create()
        {
            if (!Active) return false;
            string name = "Sala de " + (GameHubBehaviour.Hub.User.Name ?? "jogador");
            if (name.Length > 32) name = name.Substring(0, 32);
            Log.Info("ArenaHub custom: creating a room");
            MainThreadDispatcher.StartCoroutine(Enter("POST", "/rooms", "{\"name\":\"" + Training.Esc(name) + "\",\"isPrivate\":true,\"inGame\":true}"));
            return true;
        }

        /// <summary>CustomMatchController.JoinLobby: joins the ArenaHub room with that code.</summary>
        public static bool Join(string accessCode)
        {
            if (!Active) return false;
            string code = (accessCode ?? "").Trim().ToUpperInvariant();
            Log.Info("ArenaHub custom: joining room " + code);
            MainThreadDispatcher.StartCoroutine(Enter("POST", "/rooms/" + Uri.EscapeDataString(code) + "/join", "{\"inGame\":true}"));
            return true;
        }

        private static IEnumerator Enter(string method, string path, string body)
        {
            var call = new Call(method, path, body);
            yield return call.Send();
            if (call.Error != null) { JoinError(call.Error); yield break; }
            Room room = Parse(call.Text);
            if (room == null || string.IsNullOrEmpty(room.Info.code)) { JoinError("resposta inválida do ArenaHub"); yield break; }

            // The car and skin chosen in the launcher; in-game players are always ready (the game's lobby has no "ready").
            string car = ArenaHubStore.Setting("ARENAHUB_CAR"), skin = ArenaHubStore.Setting("ARENAHUB_SKIN") ?? "0";
            var me = new Call("PATCH", "/rooms/" + room.Info.code + "/me",
                "{" + (car != null ? "\"car\":\"" + Training.Esc(car) + "\",\"skin\":\"" + Training.Esc(skin) + "\"," : "") + "\"ready\":true}");
            yield return me.Send();
            if (me.Error != null && car != null)
            {
                Log.Error("ArenaHub custom: car/ready: " + me.Error + " (again with the original skin)");
                me = new Call("PATCH", "/rooms/" + room.Info.code + "/me", "{\"car\":\"" + Training.Esc(car) + "\",\"ready\":true}");
                yield return me.Send();
            }
            if (me.Error != null)
            {
                Log.Error("ArenaHub custom: car/ready: " + me.Error + " (again with no car)");
                me = new Call("PATCH", "/rooms/" + room.Info.code + "/me", "{\"ready\":true}");
                yield return me.Send();
            }
            if (me.Error != null) Log.Error("ArenaHub custom: car/ready: " + me.Error);
            else room = Parse(me.Text) ?? room;

            _code = room.Info.code;
            _myId = MyId(room);
            _revision = -1;
            _connectedMatch = 0;
            _starting = false;
            Log.Info($"ArenaHub custom: in room {_code} ({room.Members.Count} player(s)), I am {_myId}");
            Apply(room, false);
            OpenWindow();
            MainThreadDispatcher.StartCoroutine(Poll(++_run));
        }

        /// <summary>The user id of this game's player: the member with the game's player name.</summary>
        private static int MyId(Room room)
        {
            string name = GameHubBehaviour.Hub.User.Name;
            foreach (var m in room.Members)
                if (string.Equals(m.username, name, StringComparison.OrdinalIgnoreCase)) return m.userId;
            return room.Members.Count == 1 ? room.Members[0].userId : 0;
        }

        private static void JoinError(string msg)
        {
            Log.Error("ArenaHub custom: " + msg);
            try
            {
                var c = SingletonMonoBehaviour<CustomMatchController>.Instance;
                typeof(CustomMatchController).GetMethod("ThrowLobbyCreationOrJoinError", F)?.Invoke(c, new object[] { true, msg });
            }
            catch (Exception e) { Log.Error("ArenaHub custom: error window: " + e.Message); }
            Hint(msg);
        }

        private static void OpenWindow()
        {
            try
            {
                var gui = UnityEngine.Object.FindObjectOfType<GameModesGUI>();
                if (gui == null) { Log.Error("ArenaHub custom: GameModesGUI not found"); return; }
                typeof(GameModesGUI).GetMethod("ShowCustomMatchLobbyWindow", F).Invoke(gui, null);
            }
            catch (Exception e) { Log.Error("ArenaHub custom: open lobby window: " + (e.InnerException ?? e)); }
        }

        /// <summary>Back in the main menu after a match: the room is still there, show its lobby again.</summary>
        public static void OnMenu()
        {
            if (!Active || _code == null) return;
            MainThreadDispatcher.StartCoroutine(Reopen(++_run));
        }

        private static IEnumerator Reopen(int run)
        {
            yield return new WaitForSeconds(1f);
            if (run != _run || _code == null) yield break;
            var call = new Call("GET", "/rooms/" + _code, null);
            yield return call.Send();
            if (run != _run) yield break;
            Room room = call.Error == null ? Parse(call.Text) : null;
            if (room == null || !room.Members.Exists(m => m.userId == _myId)) { Forget(); yield break; }
            _starting = false;
            Apply(room, false);
            OpenWindow();
            MainThreadDispatcher.StartCoroutine(Poll(run));
        }

        // ------------------------------------------------------------------ the lobby object

        private static object LobbyService()
        {
            var api = GameHubBehaviour.Hub.ClientApi;
            return api == null ? null : typeof(ClientAPI.SwordfishClientApi).GetProperty("lobby", F)?.GetValue(api, null);
        }

        private static string UniversalId(MemberDto m) =>
            m.userId == _myId ? GameHubBehaviour.Hub.User.UniversalId : "arenahub:" + m.userId;

        private static int UserIdOf(string universalId)
        {
            if (universalId == GameHubBehaviour.Hub.User.UniversalId) return _myId;
            int id;
            return universalId != null && universalId.StartsWith("arenahub:") && int.TryParse(universalId.Substring(9), out id) ? id : 0;
        }

        private static LobbyTeam TeamOf(string team) =>
            team == "blue" ? LobbyTeam.Team1 : team == "red" ? LobbyTeam.Team2 : LobbyTeam.Storyteller;

        private static string TeamName(LobbyTeam team) =>
            team == LobbyTeam.Team1 ? "blue" : team == LobbyTeam.Team2 ? "red" : "spec";

        private static Lobby Build(Room room)
        {
            const BindingFlags all = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            Assembly api = typeof(Lobby).Assembly;
            object provider = null;
            try { provider = Activator.CreateInstance(api.GetType("ClientAPI.Matchmaking.Lobby.Token.DefaultLobbyClientTokenProvider"), true); } catch { }
            ConstructorInfo tokenCtor = Array.Find(typeof(LobbyToken).GetConstructors(all), c => c.GetParameters().Length == 2);
            var token = tokenCtor.Invoke(new object[] { room.Info.code, provider });
            MemberDto host = room.Members.Find(m => m.userId == room.Info.hostUserId) ?? room.Members[0];
            ConstructorInfo lobbyCtor = Array.Find(typeof(Lobby).GetConstructors(all), c => c.GetParameters().Length == 9);
            var lobby = (Lobby)lobbyCtor.Invoke(new object[] { token, UniversalId(host), (long)host.userId, host.username, null, TeamOf(host.team), 2, "arenahub", LobbyBag() });
            MethodInfo add = typeof(Lobby).GetMethod("AddMember", all);
            foreach (var m in room.Members)
                if (m != host) add.Invoke(lobby, new object[] { UniversalId(m), (long)m.userId, m.username, null, TeamOf(m.team) });
            typeof(Lobby).GetMethod("ChangeArena", all).Invoke(lobby, new object[] { ArenaJson(room.Info.arena) });
            return lobby;
        }

        /// <summary>Puts the room in the game's lobby object and, when the window is open, redraws it.</summary>
        private static void Apply(Room room, bool redraw)
        {
            _room = room;
            _revision = room.Info.revision;
            Lobby lobby;
            try { lobby = Build(room); }
            catch (Exception e) { Log.Error("ArenaHub custom: lobby: " + e); return; }
            object service = LobbyService();
            if (service == null) { Log.Error("ArenaHub custom: no LobbyService (ClientApi.lobby)"); return; }
            service.GetType().GetField("lobby", F)?.SetValue(service, lobby);
            service.GetType().GetField("isActive", F)?.SetValue(service, true);
            if (!redraw) return;
            var ui = UnityEngine.Object.FindObjectOfType<CustomMatchLobby_Modal_UI>();
            if (ui == null) return;
            try
            {
                var t = typeof(CustomMatchLobby_Modal_UI);
                t.GetField("_currentLobby", F)?.SetValue(ui, lobby);
                t.GetField("_currentPlayerIsOwner", F)?.SetValue(ui, room.Info.hostUserId == _myId);
                SetArena(ui, room.Info.arena);
                // Every slot empty first: InitAllPlayers forgets which slot had whom and takes the next empty one.
                foreach (string slots in new[] { "_team1Members", "_team2Members", "_spectatorMembers" })
                    foreach (var item in t.GetField(slots, F)?.GetValue(ui) as LobbyMemberGUIItem[] ?? new LobbyMemberGUIItem[0])
                        try { if (item != null) item.SetProperties(null); }
                        catch (Exception e) { Log.Error("ArenaHub custom: empty slot: " + e.Message); }
                foreach (string m in new[] { "InitAllPlayers", "SetAllPlayersKickButtonStatus", "SetAllPlayersSwapButtonStatus", "RefreshTeamsAndLobbyReadyStatus", "RefreshSelectedArenaName" })
                    Invoke(ui, m);
            }
            catch (Exception e) { Log.Error("ArenaHub custom: redraw: " + (e.InnerException ?? e)); }
        }

        /// <summary>The draft mode is only the game's (the room has no such field): kept here between redraws.</summary>
        private static int _drafter;

        /// <summary>The lobby's bag: the custom match subtype (1 = crossplay, the PC one).</summary>
        private static string LobbyBag()
        {
            var bag = new HeavyMetalMachines.CustomMatch.DataTransferObjects.SerializableCustomMatchLobby();
            bag.Subtype = 1;
            return bag.Serialize();
        }

        private static string ArenaJson(int arena)
        {
            var req = new HeavyMetalMachines.CustomMatch.DataTransferObjects.SerializableCustomMatchStartRequest();
            req.ArenaIndex = arena;
            req.DrafterIndex = _drafter;
            return req.Serialize();
        }

        private static void SetArena(object ui, int arena)
        {
            var t = typeof(CustomMatchLobby_Modal_UI);
            t.GetField("_selectedArenaIndex", F)?.SetValue(ui, arena);
            var cfg = t.GetField("_customMatchConfiguration", F)?.GetValue(ui) as CustomMatchConfiguration;
            if (cfg != null) cfg.ArenaIndex = arena;
        }

        private static void Invoke(object target, string method)
        {
            try { target.GetType().GetMethod(method, F, null, Type.EmptyTypes, null)?.Invoke(target, null); }
            catch (Exception e) { Log.Error($"ArenaHub custom: {method}: {(e.InnerException ?? e).Message}"); }
        }

        // ------------------------------------------------------------------ poll

        private static IEnumerator Poll(int run)
        {
            int errors = 0;
            while (run == _run && _code != null)
            {
                yield return new WaitForSeconds(PollSeconds);
                if (run != _run || _code == null) yield break;
                var call = new Call("GET", "/rooms/" + _code, null);
                yield return call.Send();
                if (run != _run) yield break;
                if (call.Error != null)
                {
                    if (call.Status == 404 || call.Status == 403) { Gone("Você saiu da sala " + _code + " (a sala fechou ou você foi removido)."); yield break; }
                    if (++errors >= 5) { Gone("Sem conexão com o ArenaHub: " + call.Error); yield break; }
                    continue;
                }
                errors = 0;
                Room room = Parse(call.Text);
                if (room == null) continue;
                if (!room.Members.Exists(m => m.userId == _myId)) { Gone("Você foi removido da sala " + _code + "."); yield break; }
                if (room.Info.revision != _revision) Apply(room, true);

                if (room.Info.status == "starting" && !_starting) { _starting = true; Waiting(true); }
                if (room.Info.status == "lobby" && _starting) { _starting = false; Waiting(false); }
                var me = room.Members.Find(m => m.userId == _myId);
                if (room.Info.status == "playing" && room.Connection != null && room.Connection.matchId != _connectedMatch
                    && me != null && (me.team == "blue" || me.team == "red"))
                {
                    _connectedMatch = room.Connection.matchId;
                    MainThreadDispatcher.StartCoroutine(Connect(room.Connection, me));
                    MainThreadDispatcher.StartCoroutine(Heartbeat(run));
                    yield break; // the menu goes away; back in it, OnMenu reopens the lobby
                }
            }
        }

        /// <summary>While in the match: the room sees us every 20 s (OnMenu starts a new run, which ends this).</summary>
        private static IEnumerator Heartbeat(int run)
        {
            while (run == _run && _code != null)
            {
                yield return new WaitForSeconds(20f);
                if (run != _run || _code == null) yield break;
                var call = new Call("GET", "/rooms/" + _code, null);
                yield return call.Send();
                if (call.Error != null) Log.Info("ArenaHub custom: heartbeat: " + call.Error);
            }
        }

        private static void Gone(string why)
        {
            Log.Info("ArenaHub custom: " + why);
            Hint(why);
            CloseWindow();
            Forget();
        }

        private static void Forget()
        {
            _code = null;
            _room = null;
            _run++;
            try
            {
                object service = LobbyService();
                service?.GetType().GetField("lobby", F)?.SetValue(service, null);
            }
            catch { }
        }

        private static void CloseWindow()
        {
            var ui = UnityEngine.Object.FindObjectOfType<CustomMatchLobby_Modal_UI>();
            if (ui != null) Invoke(ui, "QuitLobbyWindow");
            Waiting(false);
        }

        private static void Waiting(bool show)
        {
            try
            {
                var shared = GameHubBehaviour.Hub.GuiScripts.SharedPreGameWindow;
                if (show) shared.ShowWaitingWindow(true, typeof(CustomMatchLobby_Modal_UI));
                else shared.HideWaitingWindow(typeof(CustomMatchLobby_Modal_UI));
            }
            catch (Exception e) { Log.Error("ArenaHub custom: waiting window: " + e.Message); }
        }

        // ------------------------------------------------------------------ window actions

        /// <summary>CustomMatchLobby_Modal_UI.LeaveLobby: leave the ArenaHub room.</summary>
        public static bool Leave(object ui)
        {
            if (!Active || _code == null) return false;
            string code = _code;
            Forget();
            Invoke(ui, "QuitLobbyWindow");
            MainThreadDispatcher.StartCoroutine(Fire("POST", "/rooms/" + code + "/leave", null, "sair da sala"));
            return true;
        }

        /// <summary>CustomMatchLobby_Modal_UI.ChangeLobbyMemberTeam: move a player (the host any, others themselves).</summary>
        public static bool ChangeTeam(object ui, LobbyMember member, LobbyTeam team)
        {
            if (!Active || _code == null) return false;
            int id = member != null ? UserIdOf(member.UniversalID) : 0;
            if (id != 0) Teams(new[] { new KeyValuePair<int, LobbyTeam>(id, team) });
            return true;
        }

        /// <summary>CustomMatchLobby_Modal_UI.SwitchPlayerPosition: the two clicked slots (a player and an empty slot, or two players).</summary>
        public static bool Switch(object ui)
        {
            if (!Active || _code == null) return false;
            try
            {
                var t = typeof(CustomMatchLobby_Modal_UI);
                object first = t.GetField("_firstLobbyMemberClicked", F).GetValue(ui), second = t.GetField("_secondLobbyMemberClicked", F).GetValue(ui);
                LobbyMember m1 = Member(first), m2 = Member(second);
                LobbyTeam t1 = SlotTeam(first), t2 = SlotTeam(second);
                var moves = new List<KeyValuePair<int, LobbyTeam>>();
                if (m1 != null && t1 != t2) moves.Add(new KeyValuePair<int, LobbyTeam>(UserIdOf(m1.UniversalID), t2));
                if (m2 != null && t1 != t2) moves.Add(new KeyValuePair<int, LobbyTeam>(UserIdOf(m2.UniversalID), t1));
                if (moves.Count > 0) Teams(moves);
            }
            catch (Exception e) { Log.Error("ArenaHub custom: swap: " + (e.InnerException ?? e)); }
            Invoke(ui, "ResetMembersClicked");
            return true;
        }

        private static LobbyMember Member(object item)
        {
            if (item == null || (item is UnityEngine.Object && !(UnityEngine.Object)item)) return null;
            return item.GetType().GetProperty("ReferenceObject", F)?.GetValue(item, null) as LobbyMember;
        }

        private static LobbyTeam SlotTeam(object item)
        {
            if (item == null || (item is UnityEngine.Object && !(UnityEngine.Object)item)) return LobbyTeam.Lobby;
            return (LobbyTeam)item.GetType().GetProperty("LobbyTeam", F).GetValue(item, null);
        }

        private static void Teams(IEnumerable<KeyValuePair<int, LobbyTeam>> moves)
        {
            var parts = new List<string>();
            foreach (var mv in moves)
                if (mv.Key != 0) parts.Add("{\"userId\":" + mv.Key + ",\"team\":\"" + TeamName(mv.Value) + "\"}");
            if (parts.Count == 0) return;
            MainThreadDispatcher.StartCoroutine(Fire("POST", "/rooms/" + _code + "/teams", "{\"moves\":[" + string.Join(",", parts.ToArray()) + "]}", "mudar de time"));
        }

        /// <summary>The kick confirmation (LobbyMemberGUIItem.OnButtonClick_BanPlayer's "yes"): the host removes the player.</summary>
        public static bool Kick(object confirm)
        {
            if (!Active || _code == null) return false;
            try
            {
                var t = confirm.GetType();
                var member = t.GetField("lobbyMemberReference", F)?.GetValue(confirm) as LobbyMember;
                int id = member != null ? UserIdOf(member.UniversalID) : 0;
                if (id != 0) MainThreadDispatcher.StartCoroutine(Fire("POST", "/rooms/" + _code + "/kick", "{\"userId\":" + id + "}", "remover o jogador"));
                object guid = t.GetField("confirmWindowGuid", F)?.GetValue(confirm);
                if (guid is Guid) GameHubBehaviour.Hub.GuiScripts.ConfirmWindow.HideConfirmWindow((Guid)guid);
            }
            catch (Exception e) { Log.Error("ArenaHub custom: kick: " + (e.InnerException ?? e)); }
            return true;
        }

        /// <summary>CustomMatchLobby_Modal_UI.TrySendMatchConfiguration (arena chosen by the host): the room's arena.</summary>
        public static bool Arena(object ui, CustomMatchConfiguration cfg)
        {
            if (!Active || _code == null) return false;
            if (cfg == null) return true;
            _drafter = (int)cfg.CharacterSelectionConfigurationIndex;
            if (_room != null && cfg.ArenaIndex == _room.Info.arena) { Apply(_room, true); return true; } // only the draft mode changed
            MainThreadDispatcher.StartCoroutine(Fire("PATCH", "/rooms/" + _code, "{\"arena\":" + cfg.ArenaIndex + "}", "trocar a arena"));
            return true;
        }

        /// <summary>CustomMatchLobby_Modal_UI.StartCustomMatch: bots in the empty seats, then the room starts on ArenaHub.</summary>
        public static bool Start(object ui)
        {
            if (!Active || _code == null) return false;
            MainThreadDispatcher.StartCoroutine(StartRoom(_code));
            return true;
        }

        private static IEnumerator StartRoom(string code)
        {
            _starting = true;
            Waiting(true);
            int blue = 0, red = 0;
            if (_room != null)
                foreach (var m in _room.Members) { if (m.team == "blue") blue++; else if (m.team == "red") red++; }
            var bots = new Call("PATCH", "/rooms/" + code, "{\"blueBots\":" + Math.Max(0, 4 - blue) + ",\"redBots\":" + Math.Max(0, 4 - red) + "}");
            yield return bots.Send();
            if (bots.Error != null) { StartFailed(bots.Error); yield break; }
            var start = new Call("POST", "/rooms/" + code + "/start", null);
            yield return start.Send();
            if (start.Error != null) { StartFailed(start.Error); yield break; }
            Log.Info($"ArenaHub custom: room {code} starting ({blue} blue, {red} red, bots fill the rest)");
        }

        private static void StartFailed(string msg)
        {
            _starting = false;
            Waiting(false);
            Log.Error("ArenaHub custom: start: " + msg);
            Hint("Não foi possível iniciar: " + msg);
        }

        private static IEnumerator Connect(ConnDto c, MemberDto me)
        {
            Log.Info($"ArenaHub custom: match {c.matchId} at {c.host}:{c.port} (team {c.team}), knocking");
            string ip = null, error = null;
            bool done = false;
            var knock = new Thread(() =>
            {
                try { ip = Training.Knock(c.host, c.port, c.ticket); }
                catch (Exception e) { error = e.Message; }
                done = true;
            }) { IsBackground = true };
            knock.Start();
            while (!done) yield return null;
            if (error != null) { _starting = false; Waiting(false); Hint(error); yield break; }
            Rejoin.Remember(c.host, c.port, c.ticket);

            float boot = Training.ServerBootSeconds;
            Log.Info($"ArenaHub custom: let in, connecting to {ip}:{c.port} in {boot:0} s");
            yield return new WaitForSeconds(boot);
            CloseWindowForMatch();
            Entry.SetMatchChoice(me.car, string.IsNullOrEmpty(me.skin) ? "0" : me.skin, c.team);
            Training.FromMenu = true;
            var hub = GameHubBehaviour.Hub;
            hub.Server.ServerIp = ip;
            hub.Server.ServerPort = c.port;
            hub.Swordfish.Msg.ClientMatchId = Guid.NewGuid();
            hub.User.ConnectToServer(false, () => { Waiting(false); Hint("não consegui conectar ao servidor da partida"); }, null);
            JoinWatch.Start("ArenaHub custom");
        }

        /// <summary>The lobby window goes away for the match (the room stays: back in the menu it opens again).</summary>
        private static void CloseWindowForMatch()
        {
            Waiting(false);
            var ui = UnityEngine.Object.FindObjectOfType<CustomMatchLobby_Modal_UI>();
            if (ui != null) Invoke(ui, "ResolveModalWindow");
        }

        // ------------------------------------------------------------------ helpers

        private static void Hint(string msg)
        {
            try
            {
                var hint = new BaseHintContent("ArenaHub: " + msg, 6f, true, null, "SystemMessage");
                SingletonMonoBehaviour<PanelController>.Instance.ShowMessageHint(hint, StackableHintKind.None, HintColorScheme.System);
            }
            catch (Exception e) { Log.Error("ArenaHub custom: message: " + e.Message); }
        }

        /// <summary>A call whose answer is the room: the window is redrawn at once.</summary>
        private static IEnumerator Fire(string method, string path, string body, string what)
        {
            var call = new Call(method, path, body);
            yield return call.Send();
            if (call.Error != null) { Log.Error($"ArenaHub custom: {what}: {call.Error}"); Hint($"Não foi possível {what}: {call.Error}"); yield break; }
            if (_code == null) yield break;
            Room room = Parse(call.Text);
            if (room != null && room.Info.code == _code) Apply(room, true);
        }

        /// <summary>The room JSON: flat fields by JsonUtility; "members":[{...}] and "connection":{...} cut out and read alone.</summary>
        private static Room Parse(string text)
        {
            if (string.IsNullOrEmpty(text) || text[0] != '{') return null;
            var room = new Room { Info = JsonUtility.FromJson<RoomDto>(text) };
            int at = text.IndexOf("\"members\":[", StringComparison.Ordinal);
            if (at >= 0)
            {
                int end = text.IndexOf(']', at);
                for (int i = text.IndexOf('{', at); i >= 0 && i < end; i = text.IndexOf('{', i + 1))
                {
                    int close = text.IndexOf('}', i);
                    if (close < 0) break;
                    var m = JsonUtility.FromJson<MemberDto>(text.Substring(i, close - i + 1));
                    if (m != null) room.Members.Add(m);
                }
            }
            at = text.IndexOf("\"connection\":{", StringComparison.Ordinal);
            if (at >= 0)
            {
                int start = text.IndexOf('{', at), close = text.IndexOf('}', start);
                if (close > start) room.Connection = JsonUtility.FromJson<ConnDto>(text.Substring(start, close - start + 1));
            }
            return room.Members.Count > 0 ? room : null;
        }

        private class Call
        {
            private readonly string _method, _path, _body;
            public string Text, Error;
            public long Status;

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
                    Status = req.responseCode;
                    try { Text = ArenaHubStore.Finish(req); }
                    catch (Exception e) { Error = e.Message; }
                }
            }
        }
    }
}
