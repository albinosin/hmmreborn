namespace HmmReborn.Api.Game;

/// <summary>
/// The game's group ("grupo"): friends who queue together and play on the same team. The official game kept groups
/// peer to peer over Swordfish; here the API holds them in memory and each game polls its state (GET /groups) and
/// turns the changes into the game's own group events. The owner invites, the invited accept or refuse; the owner can
/// cancel invites, remove members and hand the group over. A group lasts while it has two members (or one member with
/// invites out); players whose game stopped polling drop out after <see cref="Gone"/>.
/// </summary>
public class PartyService(ILogger<PartyService> log)
{
    public const int MaxMembers = Rooms.Teams.TeamSize;
    private static readonly TimeSpan Gone = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan DefaultInvite = TimeSpan.FromSeconds(50);

    public class Member
    {
        public int UserId;
        public string Username = "";
        public DateTime LastSeen = DateTime.UtcNow;
    }

    public class Invite
    {
        public Guid GroupId;
        public int UserId, FromId;
        public string Username = "", FromName = "", Bag = "";
        public DateTime ExpiresAt;
    }

    public class Party
    {
        public Guid Id;
        public int OwnerId;
        public readonly List<Member> Members = new();
        public readonly Dictionary<int, Invite> Invites = new();
    }

    private readonly object _gate = new();
    private readonly Dictionary<Guid, Party> _parties = new();

    /// <summary>The ids of the player's group (owner first), or null when they are alone.</summary>
    public List<int>? MembersOf(int userId)
    {
        lock (_gate)
        {
            var p = Find(userId);
            if (p == null || p.Members.Count < 2) return null;
            return p.Members.OrderByDescending(m => m.UserId == p.OwnerId).Select(m => m.UserId).ToList();
        }
    }

    public int? OwnerOf(int userId)
    {
        lock (_gate) { return Find(userId)?.OwnerId; }
    }

    public string? InviteMember(int me, string myName, Guid groupId, int toId, string toName, string? bag, int? ms)
    {
        if (toId == me) return "Você não pode convidar a si mesmo.";
        lock (_gate)
        {
            Sweep();
            var p = Find(me);
            if (p != null && p.OwnerId != me) return "Só o líder do grupo pode convidar.";
            if (Find(toId) is { } other && other != p) return toName + " já está em outro grupo.";
            if (p == null)
            {
                if (groupId == Guid.Empty || _parties.ContainsKey(groupId)) groupId = Guid.NewGuid();
                p = new Party { Id = groupId, OwnerId = me };
                p.Members.Add(new Member { UserId = me, Username = myName });
                _parties[p.Id] = p;
                log.LogInformation("group {Group}: created by {User}", p.Id, myName);
            }
            if (p.Members.Any(m => m.UserId == toId)) return toName + " já está no grupo.";
            if (!p.Invites.ContainsKey(toId) && p.Members.Count + p.Invites.Count >= MaxMembers) return "O grupo está cheio.";
            var life = ms is > 5000 and < 300000 ? TimeSpan.FromMilliseconds(ms.Value) : DefaultInvite;
            p.Invites[toId] = new Invite
            {
                GroupId = p.Id, UserId = toId, Username = toName, FromId = me, FromName = myName, Bag = bag ?? "", ExpiresAt = DateTime.UtcNow + life,
            };
            log.LogInformation("group {Group}: {User} invited {To}", p.Id, myName, toName);
            return null;
        }
    }

    public string? Accept(int me, string myName, Guid groupId)
    {
        lock (_gate)
        {
            Sweep();
            if (!_parties.TryGetValue(groupId, out var p) || !p.Invites.Remove(me)) return "O convite não existe mais.";
            if (Find(me) is { } current && current != p) { Remove(current, me, "accepted another group"); }
            if (p.Members.Count >= MaxMembers) return "O grupo está cheio.";
            p.Members.Add(new Member { UserId = me, Username = myName });
            foreach (var other in _parties.Values) other.Invites.Remove(me); // one group at a time
            log.LogInformation("group {Group}: {User} joined ({N} members)", p.Id, myName, p.Members.Count);
            return null;
        }
    }

    public void Reject(int me, Guid groupId)
    {
        lock (_gate)
        {
            if (_parties.TryGetValue(groupId, out var p) && p.Invites.Remove(me))
            {
                log.LogInformation("group {Group}: invite refused by {User}", p.Id, me);
                DisbandIfEmpty(p);
            }
        }
    }

    public string? CancelInvite(int me, int userId)
    {
        lock (_gate)
        {
            var p = Find(me);
            if (p == null || p.OwnerId != me) return "Só o líder do grupo pode cancelar convites.";
            if (p.Invites.Remove(userId)) DisbandIfEmpty(p);
            return null;
        }
    }

    public void Leave(int me)
    {
        lock (_gate)
        {
            if (Find(me) is { } p) Remove(p, me, "left");
        }
    }

    public string? Kick(int me, int userId)
    {
        lock (_gate)
        {
            var p = Find(me);
            if (p == null || p.OwnerId != me) return "Só o líder do grupo pode remover jogadores.";
            if (userId == me) return "Para sair, use Sair do grupo.";
            if (p.Members.Any(m => m.UserId == userId)) Remove(p, userId, "removed");
            else if (p.Invites.Remove(userId)) DisbandIfEmpty(p);
            return null;
        }
    }

    public string? Transfer(int me, int userId)
    {
        lock (_gate)
        {
            var p = Find(me);
            if (p == null || p.OwnerId != me) return "Só o líder do grupo pode passar a liderança.";
            if (!p.Members.Any(m => m.UserId == userId)) return "Esse jogador não está no grupo.";
            p.OwnerId = userId;
            log.LogInformation("group {Group}: owner is now {User}", p.Id, userId);
            return null;
        }
    }

    /// <summary>The player's group and the invites they got; polling also keeps them in their group.</summary>
    public (Party? Group, List<Invite> Invites) Poll(int me)
    {
        lock (_gate)
        {
            Sweep();
            var p = Find(me);
            if (p != null) p.Members.First(m => m.UserId == me).LastSeen = DateTime.UtcNow;
            var invites = _parties.Values.SelectMany(x => x.Invites.Values).Where(i => i.UserId == me).ToList();
            return (p, invites);
        }
    }

    /// <summary>Copies a group for reading outside the lock.</summary>
    public static (Guid Id, int OwnerId, List<(int Id, string Name)> Members, List<(int Id, string Name)> Invited) Snapshot(Party p) =>
        (p.Id, p.OwnerId, p.Members.Select(m => (m.UserId, m.Username)).ToList(), p.Invites.Values.Select(i => (i.UserId, i.Username)).ToList());

    // ---- helpers (lock held) ----

    private Party? Find(int userId) => _parties.Values.FirstOrDefault(p => p.Members.Any(m => m.UserId == userId));

    private void Remove(Party p, int userId, string why)
    {
        p.Members.RemoveAll(m => m.UserId == userId);
        log.LogInformation("group {Group}: {User} {Why} ({N} left)", p.Id, userId, why, p.Members.Count);
        if (p.OwnerId == userId && p.Members.Count > 0)
        {
            p.OwnerId = p.Members[0].UserId;
            p.Invites.Clear(); // the invites were the old owner's
        }
        DisbandIfEmpty(p);
    }

    private void DisbandIfEmpty(Party p)
    {
        if (p.Members.Count >= 2 || (p.Members.Count == 1 && p.Invites.Count > 0)) return;
        _parties.Remove(p.Id);
        log.LogInformation("group {Group}: closed", p.Id);
    }

    private void Sweep()
    {
        DateTime now = DateTime.UtcNow;
        foreach (var p in _parties.Values.ToList())
        {
            foreach (var i in p.Invites.Values.Where(i => i.ExpiresAt <= now).ToList()) p.Invites.Remove(i.UserId);
            foreach (var m in p.Members.Where(m => now - m.LastSeen > Gone).ToList()) Remove(p, m.UserId, "timed out");
            if (_parties.ContainsKey(p.Id)) DisbandIfEmpty(p);
        }
    }
}
