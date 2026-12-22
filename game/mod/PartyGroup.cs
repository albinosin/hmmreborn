using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using ClientAPI;
using ClientAPI.Matchmaking.Automatch;
using ClientAPI.Objects;
using ClientAPI.Service.Interfaces;
using ClientAPI.SteamP2PMessages;
using Pocketverse;
using UniRx;
using UnityEngine;

namespace HmmReborn
{
    /// <summary>
    /// The game's group ("grupo"), bound in place of the offline SkipSwordfishGroup (patcher: BindTo IGroup). The official
    /// game kept groups peer to peer over Swordfish; here the HmmReborn API holds them (/groups). Every game polls its group
    /// and turns what changed into the events the game's GroupManager already handles (invite received, member joined,
    /// left, owner changed...), so the game's own group panel, invite popup and buttons work as they did. Players are
    /// "arenahub:id" (see <see cref="Friends"/>). Bound transient: every instance shares the static state below.
    /// When the owner queues, the members' games follow them into the queue (<see cref="Casual.Follow"/>).
    /// </summary>
    public class PartyGroup : IGroup
    {
        [Serializable] private class MemberDto { public int id; public string username; }
        [Serializable] private class GroupDto { public string id; public int ownerId; public MemberDto[] members; public MemberDto[] invited; }
        [Serializable] private class InviteDto { public string groupId; public int fromId; public string fromName; public string bag; public int secondsLeft; }
        [Serializable] private class StateDto { public int me; public GroupDto group; public InviteDto[] invites; public string queue; }
        [Serializable] private class InviteRequest { public string groupId; public int userId; public string bag; public int milliseconds; }
        [Serializable] private class UserRequest { public int userId; }

        private const float PollSeconds = 2f;

        private static bool _polling, _pollNow;
        private static StateDto _last;
        private static Group _group;                         // the current group as the game sees it (null = none)
        private static readonly HashSet<int> SentInvites = new HashSet<int>();
        private static readonly HashSet<string> Refused = new HashSet<string>(); // invites this game refused itself
        private static readonly Dictionary<string, string> Names = new Dictionary<string, string>();

        private static EventHandler<GroupMessageEventArgs> _bagUpdated, _groupIsFull, _groupUndone, _groupUpdated, _inviteAccepted,
            _inviteCancelled, _inviteReceived, _inviteRejected, _joinAccepted, _joinCanceled, _joinReceived, _memberLeft,
            _memberRemoved, _messageReceived, _newMember, _newOwner, _suggestion;
        private static EventHandler<GroupErrorEventArgs> _groupError;
        private static EventHandler<GroupMessageRejectJoinGroupEventArgs> _joinRejected;

        public event EventHandler<GroupMessageEventArgs> BagUpdated { add { _bagUpdated += value; } remove { _bagUpdated -= value; } }
        public event EventHandler<GroupErrorEventArgs> GroupError { add { _groupError += value; } remove { _groupError -= value; } }
        public event EventHandler<GroupMessageEventArgs> GroupIsFull { add { _groupIsFull += value; } remove { _groupIsFull -= value; } }
        public event EventHandler<GroupMessageEventArgs> GroupUndone { add { _groupUndone += value; } remove { _groupUndone -= value; } }
        public event EventHandler<GroupMessageEventArgs> GroupUpdated { add { _groupUpdated += value; } remove { _groupUpdated -= value; } }
        public event EventHandler<GroupMessageEventArgs> InviteAccepted { add { _inviteAccepted += value; } remove { _inviteAccepted -= value; } }
        public event EventHandler<GroupMessageEventArgs> InviteCancelled { add { _inviteCancelled += value; } remove { _inviteCancelled -= value; } }
        public event EventHandler<GroupMessageEventArgs> InviteReceived { add { _inviteReceived += value; EnsurePolling(); } remove { _inviteReceived -= value; } }
        public event EventHandler<GroupMessageEventArgs> InviteRejected { add { _inviteRejected += value; } remove { _inviteRejected -= value; } }
        public event EventHandler<GroupMessageEventArgs> JoinGroupRequestAccepted { add { _joinAccepted += value; } remove { _joinAccepted -= value; } }
        public event EventHandler<GroupMessageEventArgs> JoinGroupRequestCanceled { add { _joinCanceled += value; } remove { _joinCanceled -= value; } }
        public event EventHandler<GroupMessageEventArgs> JoinGroupRequestReceived { add { _joinReceived += value; } remove { _joinReceived -= value; } }
        public event EventHandler<GroupMessageRejectJoinGroupEventArgs> JoinGroupRequestRejected { add { _joinRejected += value; } remove { _joinRejected -= value; } }
        public event EventHandler<GroupMessageEventArgs> MemberLeft { add { _memberLeft += value; } remove { _memberLeft -= value; } }
        public event EventHandler<GroupMessageEventArgs> MemberRemoved { add { _memberRemoved += value; } remove { _memberRemoved -= value; } }
        public event EventHandler<GroupMessageEventArgs> MessageReceived { add { _messageReceived += value; } remove { _messageReceived -= value; } }
        public event EventHandler<GroupMessageEventArgs> NewMember { add { _newMember += value; } remove { _newMember -= value; } }
        public event EventHandler<GroupMessageEventArgs> NewOwner { add { _newOwner += value; } remove { _newOwner -= value; } }
        public event EventHandler<GroupMessageEventArgs> SuggestionReceived { add { _suggestion += value; } remove { _suggestion -= value; } }

        // ---------- actions ----------

        public Group CreateGroup(int maxMembers) => CreateGroup(Guid.NewGuid(), maxMembers);

        /// <summary>The game creates the group when its owner invites the first friend; the API learns it with that invite.</summary>
        public Group CreateGroup(Guid groupId, int maxMembers)
        {
            EnsurePolling();
            if (_group != null) return _group;
            SentInvites.Clear();
            _group = new Group(groupId, new List<GroupMember> { Member(Friends.Me, MyName(), groupId, true, 0) });
            Log.Info("group: created " + groupId);
            return _group;
        }

        public void InviteMember(Guid groupId, string universalUserId) => InviteMember(groupId, universalUserId, 50000, null);
        public void InviteMember(Guid groupId, string universalUserId, int millisecondsBeforeExpiring) => InviteMember(groupId, universalUserId, millisecondsBeforeExpiring, null);

        public void InviteMember(Guid groupId, string universalUserId, int millisecondsBeforeExpiring, string bag)
        {
            int to = Friends.IdOf(universalUserId);
            if (to == 0) { Error("InviteMember", "jogador desconhecido: " + universalUserId); return; }
            SentInvites.Add(to);
            Log.Info("group: inviting " + to + " to " + groupId + (string.IsNullOrEmpty(bag) ? " (no bag)" : ""));
            Post("/groups/invite", JsonUtility.ToJson(new InviteRequest { groupId = groupId.ToString(), userId = to, bag = bag ?? "", milliseconds = millisecondsBeforeExpiring }), "InviteMember");
        }

        public void AcceptInvite(Guid groupId) => AcceptInvite(groupId, null);

        public void AcceptInvite(Guid groupId, string bag)
        {
            Log.Info("group: accepting " + groupId);
            Post("/groups/" + groupId + "/accept", null, "AcceptInvite");
        }

        public void RejectInvite(Guid groupId, string reason)
        {
            Log.Info("group: refusing " + groupId + " (" + reason + ")");
            Refused.Add(groupId.ToString());
            Post("/groups/" + groupId + "/reject", null, "RejectInvite");
        }

        public void CancelInvite(Guid groupId, string universalUserId)
        {
            int to = Friends.IdOf(universalUserId);
            SentInvites.Remove(to);
            Post("/groups/cancel", JsonUtility.ToJson(new UserRequest { userId = to }), "CancelInvite");
        }

        public void Remove(Guid groupId, string universalId) =>
            Post("/groups/kick", JsonUtility.ToJson(new UserRequest { userId = Friends.IdOf(universalId) }), "Remove");

        public void TransferOwnership(Guid groupId, string transferOwnerUniversalId) =>
            Post("/groups/owner", JsonUtility.ToJson(new UserRequest { userId = Friends.IdOf(transferOwnerUniversalId) }), "TransferOwnership");

        /// <summary>The player left (GroupManager.LeaveGroup): the game already cleared its side.</summary>
        public void Leave(Guid groupId)
        {
            Log.Info("group: leaving " + groupId);
            _group = null;
            SentInvites.Clear();
            Post("/groups/leave", null, "Leave");
        }

        /// <summary>The official game left its group when a match started; here the group stays for the next match.</summary>
        public void LeaveAllGroups() => Log.Info("group: LeaveAllGroups ignored (the group lasts across matches)");

        // ---------- reads ----------

        public Group GetCurrentGroup() => _group;
        public Group[] GetCurrentGroups() => _group != null ? new[] { _group } : new Group[0];
        public Group GetGroup(Guid groupId) => _group != null && _group.Id == groupId ? _group : null;
        public GroupMember[] GetMembers(Guid groupId) => GetGroup(groupId)?.Members.ToArray() ?? new GroupMember[0];
        public GroupMember GetMember(Guid groupId, string universalUserId) => GetGroup(groupId)?.Members.FirstOrDefault(m => m.UniversalID == universalUserId);
        public GroupMember GetCurrentMember(Guid groupId) => GetMember(groupId, GetUniversalUserId());
        public GroupMember GetOwner(Guid groupId) => GetGroup(groupId)?.Members.FirstOrDefault(m => m.IsOwner);
        public string GetUniversalUserId() => GameHubBehaviour.Hub?.User?.UniversalId;
        public SwordfishImage GetMemberAvatarImage(string universalUserId, int width, int height) => null;

        public Dictionary<Guid, string> GetCurrentInvites()
        {
            var d = new Dictionary<Guid, string>();
            if (_last?.invites != null)
                foreach (var i in _last.invites) { Guid g; if (TryGuid(i.groupId, out g)) d[g] = Friends.UniversalId(i.fromId); }
            return d;
        }

        public List<string> GetCurrentInvitesSent(Guid groupId) => SentInvites.Select(Friends.UniversalId).ToList();
        public bool IsCurrentInviteSent(Guid groupId, string universalId) => SentInvites.Contains(Friends.IdOf(universalId));

        // ---------- not used here ----------

        public void Initialize() => EnsurePolling();
        public void Clear() { }
        public void Stop() { }
        public void Terminate() { }
        public void PublishCurrentSession() { }
        public void UnpublishCurrentSession() { }
        public void UpdateBag(Guid groupId, string bag) { }
        public void SendMessage(Guid groupId, string text) { }
        public void SendMessage(Guid groupId, string text, string bag) { }
        public void SuggestMember(Guid groupId, string universalId) { }
        public void SuggestMember(Guid groupId, string universalId, string bag) { }
        public void RequestJoinGroup(string groupOwnerUniversalId, Guid groupId, int millisecondsBeforeExpiring, string bag) { }
        public void AcceptRequestJoinGroup(string newMemberUniversalId, Guid groupId, string bag) { }
        public void RejectRequestJoinGroup(string rejectedMemberUniversalId, Guid groupId, string reason, string bag) { }
        public void CreateGroupFromAutomatch(GroupCreationAutomatchEventArgs creationAutomatch, SwordfishClientApi.ParameterizedCallback<Group> successCallback, SwordfishClientApi.ErrorCallback errorCallback) { }

        // ---------- polling ----------

        internal static void EnsurePolling()
        {
            if (_polling || !ArenaHubStore.Active || Entry.ServerMode) return;
            _polling = true;
            MainThreadDispatcher.StartCoroutine(Poll());
        }

        private static IEnumerator Poll()
        {
            float next = 0f;
            while (true)
            {
                while (!_pollNow && Time.realtimeSinceStartup < next) yield return null;
                _pollNow = false;
                next = Time.realtimeSinceStartup + PollSeconds;
                if (string.IsNullOrEmpty(GameHubBehaviour.Hub?.User?.UniversalId)) continue;
                string text = null;
                yield return Friends.Call("GET", "/groups", null, t => text = t, e => Log.Error("group: poll: " + e.Message));
                if (text == null) continue;
                try { Apply(JsonUtility.FromJson<StateDto>(text)); }
                catch (Exception e) { Log.Error("group: " + e); }
            }
        }

        /// <summary>Turns the difference between the last two answers into the game's group events.</summary>
        private static void Apply(StateDto now)
        {
            Friends.Me = now.me;
            int me = now.me;
            var prev = _last;
            _last = now;
            foreach (var m in All(now.group)) Names[Friends.UniversalId(m.id)] = m.username;

            // Invites this player got.
            var before = prev?.invites ?? new InviteDto[0];
            var current = now.invites ?? new InviteDto[0];
            foreach (var i in current.Where(i => before.All(b => b.groupId != i.groupId)))
            {
                Guid g;
                if (!TryGuid(i.groupId, out g)) continue;
                Log.Info("group: invite from " + i.fromName + " to " + g);
                var e = Args(g, i.fromId, GroupMessageType.Invite, Member(i.fromId, i.fromName, g, true, 0));
                Set(e, "Bag", i.bag);
                Raise(_inviteReceived, "InviteReceived", e);
            }
            foreach (var i in before.Where(b => current.All(c => c.groupId != b.groupId)))
            {
                Guid g;
                if (!TryGuid(i.groupId, out g) || Refused.Remove(i.groupId) || Has(now.group) && now.group.id == i.groupId) continue;
                Log.Info("group: invite from " + i.fromName + " is gone");
                Raise(_inviteCancelled, "InviteCancelled", Args(g, i.fromId, GroupMessageType.InviteCancelled, Member(Friends.Me, MyName(), g, false, 1)));
            }

            bool had = prev != null && Has(prev.group), has = Has(now.group);
            if (had && (!has || prev.group.id != now.group.id))
            {
                Guid old = Guid.Empty;
                bool shown = _group != null && TryGuid(prev.group.id, out old) && _group.Id == old;
                _group = null;
                SentInvites.Clear();
                if (shown)
                {
                    Log.Info("group: " + prev.group.id + " is over");
                    Raise(_groupUndone, "GroupUndone", Args(old, me, GroupMessageType.GroupUndone, null));
                }
                had = false;
            }
            if (!has) return;

            Guid gid;
            if (!TryGuid(now.group.id, out gid)) return;
            _group = Build(now.group, gid);

            // What the game knew before: the last answer, or (just joined) only the owner and the invites sent.
            GroupDto was = had ? prev.group : new GroupDto
            {
                ownerId = now.group.ownerId,
                members = now.group.ownerId == me ? new[] { new MemberDto { id = me, username = MyName() } } : new MemberDto[0],
                invited = SentInvites.Select(id => new MemberDto { id = id }).ToArray(),
            };
            bool changed = !had;
            bool owner = now.group.ownerId == me;
            if (!had && !owner)
            {
                Log.Info("group: joined " + gid + " (" + now.group.members.Length + " members)");
                Raise(_groupUpdated, "GroupUpdated", Args(gid, now.group.ownerId, GroupMessageType.Update, null));
            }
            foreach (var m in Arr(now.group.members).Where(m => m.id != me && Arr(was.members).All(w => w.id != m.id)))
            {
                var gm = Find(gid, m.id);
                SentInvites.Remove(m.id);
                changed = true;
                if (owner && Arr(was.invited).Any(w => w.id == m.id))
                {
                    Log.Info("group: " + m.username + " accepted");
                    Raise(_inviteAccepted, "InviteAccepted", Args(gid, m.id, GroupMessageType.Accept, gm));
                }
                else
                {
                    Log.Info("group: " + m.username + " joined");
                    Raise(_newMember, "NewMember", Args(gid, m.id, GroupMessageType.NemMember, gm));
                }
            }
            foreach (var m in Arr(was.members).Where(m => m.id != me && Arr(now.group.members).All(n => n.id != m.id)))
            {
                changed = true;
                Log.Info("group: " + m.username + " left");
                Raise(_memberLeft, "MemberLeft", Args(gid, m.id, GroupMessageType.Leave, Member(m.id, m.username, gid, false, 0)));
            }
            if (owner)
                foreach (var m in Arr(was.invited).Where(w => Arr(now.group.invited).All(n => n.id != w.id) && Arr(now.group.members).All(n => n.id != w.id)))
                {
                    changed = true;
                    SentInvites.Remove(m.id);
                    string name;
                    Names.TryGetValue(Friends.UniversalId(m.id), out name);
                    Log.Info("group: invite to " + (name ?? m.id.ToString()) + " refused or expired");
                    Raise(_inviteRejected, "InviteRejected", Args(gid, m.id, GroupMessageType.Reject, Member(m.id, name ?? m.username ?? "", gid, false, 0)));
                }
            if (had && prev.group.ownerId != now.group.ownerId)
            {
                changed = true;
                Log.Info("group: owner is now " + now.group.ownerId);
                Raise(_newOwner, "NewOwner", Args(gid, now.group.ownerId, GroupMessageType.Elected, Find(gid, now.group.ownerId)));
            }
            if (changed && had) Raise(_groupUpdated, "GroupUpdated", Args(gid, now.group.ownerId, GroupMessageType.Update, null));

            // The owner queued: the members' games join the queue with them.
            if (!owner && now.queue == "waiting") Casual.Follow();
        }

        // ---------- helpers ----------

        private static void Post(string path, string body, string feature)
        {
            EnsurePolling();
            MainThreadDispatcher.StartCoroutine(Friends.Call("POST", path, body, t => _pollNow = true, e =>
            {
                Error(feature, e.Message);
                _pollNow = true;
            }));
        }

        private static void Error(string feature, string message)
        {
            Log.Error("group: " + feature + ": " + message);
            try { _groupError?.Invoke(null, New<GroupErrorEventArgs>(new[] { typeof(string), typeof(string) }, feature, message)); }
            catch (Exception e) { Log.Error("group: GroupError: " + e.Message); }
        }

        private static void Raise(EventHandler<GroupMessageEventArgs> handler, string name, GroupMessageEventArgs e)
        {
            if (handler == null) { Log.Info("group: nobody listens to " + name); return; }
            foreach (EventHandler<GroupMessageEventArgs> h in handler.GetInvocationList())
            {
                try { h(null, e); }
                catch (Exception ex) { Log.Error("group: " + name + " (" + h.Method.DeclaringType?.Name + "." + h.Method.Name + "): " + ex); }
            }
        }

        private static GroupMessageEventArgs Args(Guid groupId, int fromId, GroupMessageType type, GroupMember member)
        {
            var e = New<GroupMessageEventArgs>(new[] { typeof(Guid), typeof(string), typeof(GroupMessageType), typeof(GroupMember) },
                groupId, Friends.UniversalId(fromId), type, member);
            Set(e, "CreatedAt", DateTime.UtcNow);
            if (_group != null && _group.Id == groupId) Set(e, "Members", _group.Members.ToList());
            return e;
        }

        /// <summary>The event args' constructors are internal to ClientAPI.</summary>
        private static T New<T>(Type[] types, params object[] args) =>
            (T)typeof(T).GetConstructor(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic,
                null, types, null).Invoke(args);

        private static void Set(object target, string property, object value)
        {
            try { target.GetType().GetProperty(property)?.GetSetMethod(true)?.Invoke(target, new[] { value }); }
            catch (Exception ex) { Log.Error("group: set " + property + ": " + ex.Message); }
        }

        private static Group Build(GroupDto g, Guid id)
        {
            var list = new List<GroupMember>();
            foreach (var m in Arr(g.members).OrderByDescending(m => m.id == g.ownerId))
                list.Add(Member(m.id, m.username, id, m.id == g.ownerId, list.Count));
            return new Group(id, list);
        }

        private static GroupMember Find(Guid groupId, int id) =>
            _group?.Members.FirstOrDefault(m => m.UniversalID == Friends.UniversalId(id)) ?? Member(id, "", groupId, false, 0);

        private static GroupMember Member(int id, string name, Guid groupId, bool owner, int sequential)
        {
            var b = new byte[8];
            BitConverter.GetBytes(id).CopyTo(b, 0);
            return new GroupMember
            {
                PlayerId = Friends.PlayerId(id),
                PlayerName = name,
                UserName = name,
                UniversalID = Friends.UniversalId(id),
                GroupId = groupId,
                IsOwner = owner,
                Sequential = sequential,
                Id = new Guid(0x48524542, 0, 0, b),
            };
        }

        private static string MyName() => GameHubBehaviour.Hub?.User?.Name ?? "";
        private static bool Has(GroupDto g) => g != null && !string.IsNullOrEmpty(g.id) && Arr(g.members).Length > 0;
        private static MemberDto[] Arr(MemberDto[] a) => a ?? new MemberDto[0];
        private static IEnumerable<MemberDto> All(GroupDto g) => g == null ? new MemberDto[0] : Arr(g.members).Concat(Arr(g.invited));

        private static bool TryGuid(string s, out Guid g)
        {
            g = Guid.Empty;
            if (string.IsNullOrEmpty(s)) return false;
            try { g = new Guid(s); return true; } catch { return false; }
        }
    }
}
