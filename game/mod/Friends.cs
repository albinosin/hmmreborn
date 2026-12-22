using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using ClientAPI;
using ClientAPI.Objects;
using ClientAPI.Social.Friend.FriendEventArgs;
using HeavyMetalMachines.DataTransferObjects.Player;
using HeavyMetalMachines.Frontend;
using HeavyMetalMachines.Social.DataTransferObjects;
using Pocketverse;
using UniRx;
using UnityEngine;
using UnityEngine.Networking;

namespace HmmReborn
{
    /// <summary>
    /// Friends, through the HmmReborn API (/friends). The game runs on the offline Swordfish services
    /// (SkipSwordfishFriendService and SkipSwordfishCustomWS), which kept a fake list and never answered the custom calls;
    /// these hooks answer them from the API instead. Players are known by their API id (PlayerId) and "arenahub:id".
    /// </summary>
    public static class Friends
    {
        [Serializable] private class MeDto { public int me; }
        [Serializable] private class FriendDto { public int id; public string username; public bool online; }
        [Serializable] private class FoundDto { public int id; public string username; public string state; public int inviteId; public bool online; }
        [Serializable] private class InviteDto { public int id; public int fromId; public string fromName; public int toId; public string toName; public string createdAt; }
        [Serializable] private class SendDto { public int toUserId; }

        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static int _me;
        private static UserFriend[] _friends = new UserFriend[0];
        private static float _nextRefresh;
        private static bool _refreshing;
        private static readonly Dictionary<long, InviteDto> Invites = new Dictionary<long, InviteDto>();
        private static readonly HashSet<long> Seen = new HashSet<long>();
        private static bool _firstInvites = true;
        private static EventHandler<UserFriendEventArgs> _inviteReceived;
        private static object _service;

        // ---------- IFriend (SkipSwordfishFriendService) ----------

        /// <summary>IFriend.add_InviteReceived (empty in the offline service): keep the handler, raised when an invite arrives.</summary>
        public static bool InviteReceivedAdd(object self, EventHandler<UserFriendEventArgs> h)
        {
            _service = self;
            _inviteReceived = (EventHandler<UserFriendEventArgs>)Delegate.Combine(_inviteReceived, h);
            return true;
        }

        public static bool InviteReceivedRemove(object self, EventHandler<UserFriendEventArgs> h)
        {
            _inviteReceived = (EventHandler<UserFriendEventArgs>)Delegate.Remove(_inviteReceived, h);
            return true;
        }

        /// <summary>GetAllFriends: the game asks every second, so answer from the cache and refresh it every few seconds.</summary>
        public static bool GetAll(object self, object state, Guid userId, SwordfishClientApi.ParameterizedCallback<UserFriend[]> cb, SwordfishClientApi.ErrorCallback err)
        {
            if (!ArenaHubStore.Active) return false;
            _service = self;
            FriendChat.EnsurePolling();
            if (!_refreshing && Time.realtimeSinceStartup >= _nextRefresh) MainThreadDispatcher.StartCoroutine(Refresh());
            try { cb?.Invoke(state, _friends); } catch (Exception e) { Log.Error("friends: list callback: " + e.Message); }
            return true;
        }

        public static bool SendInvite(object self, object state, long toPlayerId, SwordfishClientApi.Callback cb, SwordfishClientApi.ErrorCallback err)
        {
            if (!ArenaHubStore.Active) return false;
            string body = JsonUtility.ToJson(new SendDto { toUserId = (int)toPlayerId });
            Run("POST", "/friends/invites", body, state, cb, err, "convite enviado para " + toPlayerId);
            return true;
        }

        public static bool Accept(object self, object state, long inviteId, SwordfishClientApi.Callback cb, SwordfishClientApi.ErrorCallback err)
        {
            if (!ArenaHubStore.Active) return false;
            Run("POST", "/friends/invites/" + inviteId + "/accept", null, state, cb, err, "convite " + inviteId + " aceito");
            return true;
        }

        public static bool Decline(object self, object state, long inviteId, SwordfishClientApi.Callback cb, SwordfishClientApi.ErrorCallback err)
        {
            if (!ArenaHubStore.Active) return false;
            Run("POST", "/friends/invites/" + inviteId + "/decline", null, state, cb, err, "convite " + inviteId + " recusado");
            return true;
        }

        public static bool Cancel(object self, object state, long inviteId, SwordfishClientApi.Callback cb, SwordfishClientApi.ErrorCallback err)
        {
            if (!ArenaHubStore.Active) return false;
            Run("DELETE", "/friends/invites/" + inviteId, null, state, cb, err, "convite " + inviteId + " cancelado");
            return true;
        }

        public static bool Remove(object self, object state, long friendPlayerId, SwordfishClientApi.Callback cb, SwordfishClientApi.ErrorCallback err)
        {
            if (!ArenaHubStore.Active) return false;
            Run("DELETE", "/friends/" + friendPlayerId, null, state, cb, err, "amigo " + friendPlayerId + " removido");
            return true;
        }

        private static void Run(string method, string path, string body, object state, SwordfishClientApi.Callback cb, SwordfishClientApi.ErrorCallback err, string done)
        {
            MainThreadDispatcher.StartCoroutine(Call(method, path, body, text =>
            {
                Log.Info("friends: " + done);
                _nextRefresh = 0; // the list changed: refresh on the next ask
                RaiseListChanged();
                cb?.Invoke(state);
            }, e =>
            {
                Log.Error("friends: " + method + " " + path + ": " + e.Message);
                err?.Invoke(state, e);
            }));
        }

        private static void RaiseListChanged()
        {
            if (_service == null) return;
            var f = _service.GetType().GetField("FriendListChanged", Any);
            try { (f?.GetValue(_service) as EventHandler)?.Invoke(_service, EventArgs.Empty); }
            catch (Exception e) { Log.Error("friends: FriendListChanged: " + e.Message); }
        }

        private static IEnumerator Refresh()
        {
            _refreshing = true;
            string friends = null, invites = null;
            yield return Call("GET", "/friends", null, t => friends = t, e => Log.Error("friends: list: " + e.Message));
            yield return Call("GET", "/friends/invites", null, t => invites = t, e => Log.Error("friends: invites: " + e.Message));
            _nextRefresh = Time.realtimeSinceStartup + 8f;
            _refreshing = false;
            try
            {
                if (friends != null)
                {
                    _me = JsonUtility.FromJson<MeDto>(friends).me;
                    var list = new List<UserFriend>();
                    foreach (var f in JsonArray.Read<FriendDto>(friends, "friends")) list.Add(ToUserFriend(f));
                    _friends = list.ToArray();
                }
                if (invites != null) UpdateInvites(invites);
            }
            catch (Exception e) { Log.Error("friends: refresh: " + e); }
        }

        private static void UpdateInvites(string text)
        {
            _me = JsonUtility.FromJson<MeDto>(text).me;
            Invites.Clear();
            var fresh = new List<InviteDto>();
            foreach (var i in JsonArray.Read<InviteDto>(text, "invites"))
            {
                Invites[i.id] = i;
                if (i.toId == _me && Seen.Add(i.id) && !_firstInvites) fresh.Add(i);
            }
            _firstInvites = false; // invites that were already there load with the friends window, not as news
            foreach (var i in fresh)
            {
                Log.Info("friends: convite recebido de " + i.fromName);
                var uf = Friend(i.fromId, i.fromName, false, FriendStatus.Pending);
                try { _inviteReceived?.Invoke(_service, new UserFriendEventArgs(uf, i.id)); }
                catch (Exception e) { Log.Error("friends: InviteReceived: " + e.Message); }
            }
        }

        // ---------- custom web services (SkipSwordfishCustomWS.ExecuteCustomWSWithReturn) ----------

        public static bool CustomWS(object self, object state, string methodName, string args, SwordfishClientApi.ParameterizedCallback<string> cb, SwordfishClientApi.ErrorCallback err)
        {
            if (!ArenaHubStore.Active) return false;
            Log.Info("friends: ws " + methodName + "(" + args + ")");
            switch (methodName)
            {
                case "SearchFriendByName": Search("name=" + Uri.EscapeDataString(args ?? ""), state, cb, err); return true;
                case "SearchFriendByNamePaged":
                    {
                        string name = args;
                        try { name = ((SearchFriendsPagedConfiguration)(Hoplon.Serialization.JsonSerializeable<SearchFriendsPagedConfiguration>)args).SearchName; }
                        catch (Exception e) { Log.Error("friends: paged search args: " + e.Message); }
                        Search("name=" + Uri.EscapeDataString(name ?? ""), state, cb, err);
                        return true;
                    }
                case "SearchFriendByPlayerId":
                case "SearchFriendByTag": Search("id=" + Uri.EscapeDataString((args ?? "").Trim('"')), state, cb, err); return true;
                case "GetPendingInvites": InviteList(true, state, cb, err); return true;
                case "GetSentInvites": InviteList(false, state, cb, err); return true;
                case "GetSentInvite":
                    {
                        long to; long.TryParse((args ?? "").Trim('"'), out to);
                        MainThreadDispatcher.StartCoroutine(Call("GET", "/friends/invites", null, text =>
                        {
                            UpdateInvites(text);
                            InviteDto found = null;
                            foreach (var i in Invites.Values) if (i.fromId == _me && i.toId == to) found = i;
                            cb?.Invoke(state, found != null ? ToSerializable(found).ToString() : new SerializableInvite().ToString());
                        }, e => err?.Invoke(state, e)));
                        return true;
                    }
                case "GetInviteByInviteId":
                    {
                        long id; long.TryParse((args ?? "").Trim('"'), out id);
                        InviteDto known;
                        if (Invites.TryGetValue(id, out known)) { cb?.Invoke(state, ToSerializable(known).ToString()); return true; }
                        MainThreadDispatcher.StartCoroutine(Call("GET", "/friends/invites", null, text =>
                        {
                            UpdateInvites(text);
                            InviteDto i;
                            if (Invites.TryGetValue(id, out i)) cb?.Invoke(state, ToSerializable(i).ToString());
                            else err?.Invoke(state, new Exception("convite " + id + " não existe mais"));
                        }, e => err?.Invoke(state, e)));
                        return true;
                    }
                case "GetCompetitiveGlobalRanking": Ranking.Global(state, args, cb, err); return true;
                case "GetCompetitivePlayersRanking": Ranking.Players(state, args, cb, err); return true;
                case "GetPlayerCompetitiveState": Ranking.States(false, state, args, cb, err); return true;
                case "GetPlayersCompetitiveState": Ranking.States(true, state, args, cb, err); return true;
                case "GetPlayerProfileInfo": Ranking.Profile(state, args, cb, err); return true;
                case "GetRecentPlayers":
                    cb?.Invoke(state, new SerializableRecentPlayerCollection { RecentPlayers = new SerializableRecentPlayer[0] }.ToString());
                    return true;
            }
            return false;
        }

        private static void Search(string query, object state, SwordfishClientApi.ParameterizedCallback<string> cb, SwordfishClientApi.ErrorCallback err)
        {
            MainThreadDispatcher.StartCoroutine(Call("GET", "/friends/search?" + query, null, text =>
            {
                var results = new List<SerializableFriendSearch>();
                foreach (var p in JsonArray.Read<FoundDto>(text, "players"))
                {
                    var r = new SerializableFriendSearch
                    {
                        PlayerId = p.id,
                        UniversalId = UniversalId(p.id),
                        Nickname = p.username,
                        IsFriend = p.state == "friend",
                        AlreadyInvited = p.state == "invited",
                        HaveSendMeAnInvite = p.state == "invited-me",
                        IsCrossPlayEnable = false,
                        Publisher = "steam",
                    };
                    if (p.inviteId != 0)
                    {
                        bool mine = p.state == "invited";
                        r.Invite = ToSerializable(new InviteDto
                        {
                            id = p.inviteId,
                            fromId = mine ? _me : p.id, fromName = mine ? MyName() : p.username,
                            toId = mine ? p.id : _me, toName = mine ? p.username : MyName(),
                        });
                    }
                    results.Add(r);
                }
                Log.Info("friends: busca '" + query + "': " + results.Count + " jogadores");
                cb?.Invoke(state, new SerializableFriendSearchCollection { FriendSearches = results.ToArray(), PagesCount = 1 }.ToString());
            }, e => { Log.Error("friends: search: " + e.Message); err?.Invoke(state, e); }));
        }

        private static void InviteList(bool received, object state, SwordfishClientApi.ParameterizedCallback<string> cb, SwordfishClientApi.ErrorCallback err)
        {
            MainThreadDispatcher.StartCoroutine(Call("GET", "/friends/invites", null, text =>
            {
                UpdateInvites(text);
                var list = new List<SerializableInvite>();
                foreach (var i in Invites.Values)
                {
                    if (received ? i.toId == _me : i.fromId == _me) list.Add(ToSerializable(i));
                    if (received) Seen.Add(i.id);
                }
                string json = new SerializableInviteCollection { Invites = list.ToArray() }.ToString();
                Log.Info("friends: " + (received ? "recebidos" : "enviados") + " (eu=" + _me + "): " + list.Count + " " + json);
                cb?.Invoke(state, json);
            }, e => err?.Invoke(state, e)));
        }

        // ---------- models ----------

        private static SerializableInvite ToSerializable(InviteDto i)
        {
            DateTime at;
            if (!DateTime.TryParse(i.createdAt, out at)) at = DateTime.UtcNow;
            return new SerializableInvite { Id = i.id, CreatedAt = at, Sender = Person(i.fromId, i.fromName), Receiver = Person(i.toId, i.toName) };
        }

        private static SerializableInviteSender Person(int id, string name) => new SerializableInviteSender
        {
            PlayerId = PlayerId(id), UniversalId = UniversalId(id), Nickname = name, CrossPlayEnable = false, Publisher = "steam",
        };

        private static UserFriend ToUserFriend(FriendDto f) => Friend(f.id, f.username, f.online, FriendStatus.Accepted);

        private static UserFriend Friend(int id, string name, bool online, FriendStatus status)
        {
            // The game shows a friend as online only with a bag whose Status is not 0 (1 = in the main menu).
            string bag = new FriendBag { Status = online ? 1 : 0, CrossPlayEnable = false }.ToString();
            var b = new byte[8];
            BitConverter.GetBytes(id).CopyTo(b, 0);
            return new UserFriend
            {
                PlayerId = id,
                UniversalId = UniversalId(id),
                UniversalID = UniversalId(id),
                PlayerName = name,
                UserNickname = name,
                UserName = name,
                Status = status,
                State = online ? FriendState.Online : FriendState.Offline,
                Bag = online ? bag : null,
                Publisher = "steam",
                CrossPlayEnable = false,
                Id = new Guid(0x48524542, 0, 0, b), // stable per player
                IsRegisteredOnServer = true,
            };
        }

        /// <summary>The player's API id (learned from the friends or group answers).</summary>
        internal static int Me { get => _me; set { if (value != 0) _me = value; } }

        /// <summary>API id of a player's universal id ("arenahub:id", or the local player's own); 0 when unknown.</summary>
        internal static int IdOf(string universalId)
        {
            if (string.IsNullOrEmpty(universalId)) return 0;
            if (universalId == GameHubBehaviour.Hub?.User?.UniversalId) return _me;
            int id;
            return universalId.StartsWith("arenahub:") && int.TryParse(universalId.Substring(9), out id) ? id : 0;
        }

        internal static long PlayerId(int id)
        {
            var u = GameHubBehaviour.Hub?.User;
            return id == _me && u?.PlayerSF != null ? u.PlayerSF.Id : id;
        }

        internal static string UniversalId(int id)
        {
            var u = GameHubBehaviour.Hub?.User;
            return id == _me && u != null ? u.UniversalId : "arenahub:" + id;
        }

        private static string MyName() => GameHubBehaviour.Hub?.User?.Name ?? "";

        internal static IEnumerator Call(string method, string path, string body, Action<string> ok, Action<Exception> fail)
        {
            UnityWebRequest req = ArenaHubStore.Begin(method, path, body);
            yield return req.SendWebRequest();
            string text = null; Exception error = null;
            try { text = ArenaHubStore.Finish(req); } catch (Exception e) { error = e; }
            req.Dispose();
            try { if (error != null) fail(error); else ok(text); }
            catch (Exception e) { Log.Error("friends: " + path + ": " + e); }
        }
    }
}
