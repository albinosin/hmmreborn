using HmmReborn.Api.Contracts;
using HmmReborn.Api.Data;
using HmmReborn.Api.Endpoints;
using HmmReborn.Api.Rooms;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace HmmReborn.Api.Game;

/// <summary>
/// The game's "Partida Normal" (casual 4x4) queue, played from the game's own menu. Players wait in memory; every tick
/// the matchmaker takes 8 of them into a match, or, once the oldest has waited <see cref="GameOptions.QueueBotFill"/>,
/// everyone waiting plus bots for the empty seats. A match is an ordinary private room flagged as game-managed (the
/// launcher leaves it alone). As in the official game, the match is first offered ("found"): everyone has
/// <see cref="GameOptions.QueueAcceptTime"/> to accept the "Partida encontrada" window, and only then the server starts;
/// who refuses or lets it time out leaves the queue, the others go back to it in their place. The game polls, knocks
/// the gatekeeper and connects.
/// </summary>
public class QueueService(IOptions<GameOptions> options, RoomService rooms, MatchCoordinator matches,
    PartyService parties, IServiceScopeFactory scopes, ILogger<QueueService> log)
{
    public const string RoomPrefix = "Normal · ";
    private const int MatchSize = Teams.TeamSize * 2;
    private static readonly int[] DefaultArenas = { 2, 3, 4 };
    private static readonly TimeSpan KeepResult = TimeSpan.FromMinutes(2);

    private class Entry
    {
        public int UserId;
        public string Username = "";
        public string? Ip, Car;
        public string Skin = "0";
        public DateTime JoinedAt = DateTime.UtcNow, LastSeen = DateTime.UtcNow;
        public string State = "waiting"; // waiting -> found -> starting -> match | error; found -> declined | waiting
        public Offer? Offer;
        public TrainingDto? Match;
        public string? Error;
        public int Humans;
        /// <summary>The player's group (owner first) when they queued with one: they are matched together, on one team.</summary>
        public List<int>? Party;
        public string? Team;
        /// <summary>Skill rating when they joined (Game/SkillRating).</summary>
        public int Mmr = SkillRating.Start;
    }

    /// <summary>A match offered to a group: who accepted / refused, until when.</summary>
    private class Offer
    {
        public List<Entry> Group = new();
        public DateTime Deadline;
        public readonly HashSet<int> Accepted = new(), Declined = new();
    }

    private readonly GameOptions _game = options.Value;
    private readonly object _gate = new();
    private readonly Dictionary<int, Entry> _entries = new();

    /// <summary>Joins (or rejoins) the queue. A finished game-managed room of the player is left; any other room blocks.</summary>
    public async Task<(QueueDto? Queue, string? Error)> JoinAsync(int userId, string username, string? ip, QueueJoinRequest req)
    {
        if (await LeaveGameRoomAsync(userId) is { } blocked) return (null, blocked);
        var (banned, mmr) = await CheckAsync(userId);
        if (banned != null) return (null, banned);
        lock (_gate)
        {
            if (_entries.TryGetValue(userId, out var old) && old.State == "starting")
                return (null, "Sua partida já está sendo criada.");
            if (old?.State == "found") { old.Offer?.Declined.Add(userId); old.Offer = null; }
            var party = parties.MembersOf(userId);
            Entry? owner = null;
            if (party != null && party[0] != userId)
            {
                // A member follows the owner into the queue (their game sees the owner queued through GET /groups).
                if (!_entries.TryGetValue(party[0], out owner) || owner.State != "waiting" || owner.Party == null || !owner.Party.Contains(userId))
                    return (null, "Só o líder do grupo pode entrar na fila.");
            }
            var e = new Entry
            {
                UserId = userId, Username = username, Ip = ip,
                Car = string.IsNullOrWhiteSpace(req.Car) ? null : req.Car.Trim()[..Math.Min(32, req.Car.Trim().Length)],
                Skin = string.IsNullOrWhiteSpace(req.Skin) ? "0" : req.Skin.Trim()[..Math.Min(16, req.Skin.Trim().Length)],
            };
            e.Mmr = mmr;
            if (owner != null) { e.Party = owner.Party; e.JoinedAt = owner.JoinedAt; }
            else if (party != null) e.Party = party;
            _entries[userId] = e;
            log.LogInformation("queue: {User} joined{Group} ({N} waiting)", username,
                e.Party != null ? $" with group of {e.Party.Count}" : "", Waiting().Count);
            return (Dto(e), null);
        }
    }

    /// <summary>The reason the player (or someone of their group) may not queue now: they abandoned a match.</summary>
    private async Task<(string? Banned, int Mmr)> CheckAsync(int userId)
    {
        var ids = parties.MembersOf(userId) ?? new List<int> { userId };
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTime.UtcNow;
        int mmr = SkillRating.Of(await db.Users.Where(u => u.Id == userId).Select(u => u.Mmr).FirstOrDefaultAsync());
        var banned = await db.Users.Where(u => ids.Contains(u.Id) && u.QueueBanUntil != null && u.QueueBanUntil > now)
            .Select(u => new { u.Id, u.Username, u.QueueBanUntil }).ToListAsync();
        if (banned.FirstOrDefault(u => u.Id == userId) is { } me)
            return ($"Você abandonou uma partida e só pode voltar à fila em {LeaverPenalty.MinutesLeft(me.QueueBanUntil, now)} min.", mmr);
        if (banned.FirstOrDefault() is { } other)
            return ($"{other.Username} abandonou uma partida e só pode voltar à fila em {LeaverPenalty.MinutesLeft(other.QueueBanUntil, now)} min.", mmr);
        return (null, mmr);
    }

    /// <summary>
    /// Before a new match from the game's menu: a room of the launcher blocks (friends may be in it), but a game-managed
    /// room (training or casual) is left. The player is in the menu, so they aren't in that match any more; if nobody else
    /// is, its server is stopped. Returns the reason when blocked.
    /// </summary>
    /// <param name="abandon">The player had joined the match (a defeat); false when they refused the "match found" window.</param>
    public async Task<string?> LeaveGameRoomAsync(int userId, bool abandon = true)
    {
        if (rooms.RoomOf(userId) is not { } code) return null;
        var view = rooms.Get(code, userId).Room;
        if (view == null) return null;
        if (!view.Training) return $"Você está na sala {code}. Saia dela no launcher para jogar.";
        if (view.Members.Count == 1 && view.Connection is { } conn)
        {
            log.LogInformation("room {Code}: {User} went back to the menu, stopping match {Match}", code, userId, conn.MatchId);
            if (abandon) await matches.AbandonAsync(conn.MatchId, userId);
            else await matches.CancelAsync(conn.MatchId);
        }
        rooms.Leave(code, userId);
        return null;
    }

    /// <summary>The player's queue state; polling also keeps them in the queue.</summary>
    public QueueDto Poll(int userId)
    {
        lock (_gate)
        {
            if (!_entries.TryGetValue(userId, out var e)) return new QueueDto("none", Waiting().Count, 0, 0, null, null);
            e.LastSeen = DateTime.UtcNow;
            return Dto(e);
        }
    }

    /// <summary>"Aceitar" in the "Partida encontrada" window. False when there is no offer to accept.</summary>
    public bool Accept(int userId)
    {
        lock (_gate)
        {
            if (!_entries.TryGetValue(userId, out var e) || e.State != "found" || e.Offer == null) return false;
            e.LastSeen = DateTime.UtcNow;
            e.Offer.Accepted.Add(userId);
            log.LogInformation("queue: {User} accepted ({N}/{Total})", e.Username, e.Offer.Accepted.Count, e.Offer.Group.Count);
            return true;
        }
    }

    /// <summary>Who is in the queue now (server panel).</summary>
    public List<PanelQueueDto> Snapshot()
    {
        lock (_gate)
        {
            var now = DateTime.UtcNow;
            return _entries.Values.OrderBy(e => e.JoinedAt)
                .Select(e => new PanelQueueDto(e.UserId, e.Username, e.State, (int)(now - e.JoinedAt).TotalSeconds,
                    e.Party?.Count > 1 ? e.Party[0] : null, e.Mmr))
                .ToList();
        }
    }

    public void Leave(int userId)
    {
        lock (_gate)
        {
            if (_entries.TryGetValue(userId, out var e) && e.State == "found" && e.Offer != null)
            {
                e.Offer.Declined.Add(userId); // "Recusar": the next tick closes the offer
                log.LogInformation("queue: {User} refused the match", e.Username);
                return;
            }
            if (e != null && e.State != "starting")
            {
                _entries.Remove(userId);
                log.LogInformation("queue: {User} left", e.Username);
                if (e.Party != null && e.State == "waiting") LeaveParty(e.Party, "O grupo saiu da fila.");
            }
        }
    }

    /// <summary>One matchmaking pass: drops players who stopped polling, then forms and starts the matches it can.</summary>
    public async Task TickAsync()
    {
        var groups = new List<List<Entry>>();
        lock (_gate)
        {
            DateTime now = DateTime.UtcNow;
            foreach (var e in _entries.Values.ToList())
            {
                bool gone = e.State == "waiting" ? now - e.LastSeen > _game.QueueTimeout
                    : e.State is not ("starting" or "found") && now - e.LastSeen > KeepResult;
                if (gone) _entries.Remove(e.UserId);
            }
            // Offers: everyone accepted -> start; someone refused or the time ran out -> the others wait again.
            foreach (var offer in _entries.Values.Where(e => e.State == "found" && e.Offer != null).Select(e => e.Offer!).Distinct().ToList())
            {
                if (offer.Group.All(e => offer.Accepted.Contains(e.UserId) && !offer.Declined.Contains(e.UserId)))
                {
                    foreach (var e in offer.Group) { e.State = "starting"; e.Offer = null; }
                    groups.Add(offer.Group);
                    continue;
                }
                if (offer.Declined.Count == 0 && now < offer.Deadline) continue;
                bool Ok(Entry x) => offer.Accepted.Contains(x.UserId) && !offer.Declined.Contains(x.UserId);
                foreach (var e in offer.Group)
                {
                    e.Offer = null;
                    e.LastSeen = now;
                    if (!Ok(e)) { e.State = "declined"; e.Error = "Partida recusada."; }
                    else if (e.Party != null && offer.Group.Any(x => x.Party == e.Party && !Ok(x))) { e.State = "left"; e.Error = "Alguém do seu grupo recusou a partida."; }
                    else e.State = "waiting"; // keeps its place (JoinedAt)
                }
                log.LogInformation("queue: match offer closed ({Accepted}/{Total} accepted)", offer.Accepted.Count, offer.Group.Count);
            }
            // A group whose members changed (someone left it) leaves the queue: its owner queues again.
            foreach (var e in Waiting().Where(e => e.Party != null && e.Party[0] == e.UserId))
            {
                var current = parties.MembersOf(e.UserId);
                if (current == null || !current.SequenceEqual(e.Party!)) LeaveParty(e.Party!, "O grupo mudou: entre na fila de novo.");
            }
            // Units: a player alone, or a whole group (ready once every member followed the owner in).
            var units = Waiting().GroupBy(e => e.Party?[0] ?? e.UserId)
                .Select(u => u.ToList())
                .Where(u => u[0].Party == null || u.Count == u[0].Party!.Count)
                .OrderBy(u => u.Min(e => e.JoinedAt)).ToList();
            var offers = new List<List<Entry>>();
            while (FormFull(units, now) is { } used)
            {
                offers.Add(used.SelectMany(u => u).ToList());
                foreach (var u in used) units.Remove(u);
            }
            if (units.Count > 0 && now - units[0].Min(e => e.JoinedAt) >= _game.QueueBotFill && Take(units, units, MatchSize) is { Count: > 0 } some)
                offers.Add(some.SelectMany(u => u).ToList());
            foreach (var g in offers)
            {
                var offer = new Offer { Group = g, Deadline = now + _game.QueueAcceptTime };
                foreach (var e in g) { e.State = "found"; e.Offer = offer; e.Humans = g.Count; e.LastSeen = now; }
                log.LogInformation("queue: match found for {Players}, waiting for them to accept", string.Join(", ", g.Select(e => e.Username)));
            }
        }
        foreach (var g in groups) await StartAsync(g);
    }

    private async Task StartAsync(List<Entry> group)
    {
        var host = group[0];
        string? code = null;
        try
        {
            var arenas = _game.QueueArenas is { Length: > 0 } a ? a : DefaultArenas;
            if (group.Count < MatchSize && arenas.Any(_game.BotsAllowed)) arenas = arenas.Where(_game.BotsAllowed).ToArray(); // bots fill seats
            int arena = arenas[Random.Shared.Next(arenas.Length)];
            string title = RoomPrefix + host.Username;
            if (title.Length > 32) title = title[..32];

            var created = rooms.Create(host.UserId, host.Username, host.Ip, new CreateRoomRequest(title, null, arena, 3, true), training: true);
            if (created.Room == null) throw new InvalidOperationException(created.Error);
            code = created.Room.Code;
            foreach (var e in group.Skip(1))
            {
                var joined = rooms.Join(code, e.UserId, e.Username, e.Ip, null);
                if (joined.Room == null) throw new InvalidOperationException($"{e.Username}: {joined.Error}");
            }

            // Teams as packed (a group together); the room put everyone in by turns (before "ready": a move clears it).
            var teams = rooms.SetTeams(code, host.UserId, group.Select(e => new TeamMove(e.UserId, e.Team ?? Teams.Blue)).ToList());
            if (teams.Error != null) throw new InvalidOperationException(teams.Error);

            using (var scope = scopes.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                foreach (var e in group)
                {
                    if (e.Car == null || !await StoreEndpoints.Owns(db, e.UserId, StoreEndpoints.SkinItem(e.Car, e.Skin))) e.Skin = "0";
                    rooms.UpdateMember(code, e.UserId, new UpdateMemberRequest(null, e.Car, e.Car != null ? e.Skin : null, true));
                }
            }

            var view = rooms.Get(code, host.UserId).Room!;
            int blue = view.Members.Count(m => m.Team == Teams.Blue), red = view.Members.Count(m => m.Team == Teams.Red);
            var setup = rooms.UpdateRoom(code, host.UserId, new UpdateRoomRequest(null, null, null, Teams.TeamSize - blue, Teams.TeamSize - red, "auto"));
            if (setup.Error != null) throw new InvalidOperationException(setup.Error);

            var (plan, result) = rooms.BeginStart(code, host.UserId);
            if (plan == null) throw new InvalidOperationException(result.Error);
            await matches.StartAsync(plan);

            lock (_gate)
            {
                foreach (var e in group)
                {
                    var conn = rooms.Get(code, e.UserId).Room?.Connection;
                    e.LastSeen = DateTime.UtcNow;
                    if (conn == null) { e.State = "error"; e.Error = "A partida começou, mas a conexão não ficou pronta."; continue; }
                    e.State = "match";
                    e.Match = new TrainingDto(conn.MatchId, conn.Host, conn.Port, conn.Ticket, conn.Team, e.Car, e.Skin);
                }
            }
            log.LogInformation("queue: match in room {Code} (arena {Arena}) for {Players} + {Bots} bot(s)",
                code, arena, group.Count, MatchSize - group.Count);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "queue: could not start a match for {Players}", string.Join(", ", group.Select(e => e.Username)));
            if (code != null)
            {
                rooms.BackToLobby(code);
                foreach (var e in group) rooms.Leave(code, e.UserId);
            }
            lock (_gate)
            {
                foreach (var e in group)
                {
                    e.State = "error";
                    e.Error = "Não foi possível iniciar a partida: " + ex.Message;
                    e.LastSeen = DateTime.UtcNow;
                }
            }
        }
    }

    // ---- helpers (call with the lock held) ----

    /// <summary>A player's id in the accept window (any text; one per player).</summary>
    private static string PlayerKey(int userId) => "p" + userId;

    /// <summary>The player's queue state for their group's members (null when not queued or finished).</summary>
    public string? StateOf(int userId)
    {
        lock (_gate)
        {
            return _entries.TryGetValue(userId, out var e) && e.State is "waiting" or "found" or "starting" or "match" ? e.State : null;
        }
    }

    /// <summary>
    /// A full match (8 players) of similar skill: for each unit from the one waiting longest, the units whose rating is
    /// within a window that widens with its wait (<see cref="SkillWindow"/>). Null when none can be formed yet.
    /// </summary>
    private static List<List<Entry>>? FormFull(List<List<Entry>> units, DateTime now)
    {
        foreach (var anchor in units)
        {
            int window = SkillWindow(now - anchor.Min(e => e.JoinedAt));
            double r = UnitRating(anchor);
            var near = units.Where(u => u == anchor || Math.Abs(UnitRating(u) - r) <= window).ToList();
            if (near.Sum(u => u.Count) < MatchSize) continue;
            if (Take(near, new List<List<Entry>> { anchor }, MatchSize) is { } full && full.Sum(u => u.Count) == MatchSize) return full;
        }
        return null;
    }

    /// <summary>Rating difference accepted for a player who waited <paramref name="waited"/>: 200, +10 a second.</summary>
    private static int SkillWindow(TimeSpan waited) => 200 + (int)(waited.TotalSeconds * 10);

    private static double UnitRating(List<Entry> u) => u.Average(e => e.Mmr);

    /// <summary>
    /// Takes, in order (starting with <paramref name="first"/>), the units that still allow two teams of at most four
    /// (a group stays together), up to <paramref name="max"/> players, and gives everyone a team so that the teams'
    /// strength (bots in the empty seats) is as close as possible. Null when not even the first ones fit.
    /// </summary>
    private static List<List<Entry>>? Take(List<List<Entry>> units, List<List<Entry>> first, int max)
    {
        var chosen = new List<List<Entry>>();
        foreach (var u in first.Concat(units.Where(x => !first.Contains(x))))
        {
            if (chosen.Sum(c => c.Count) + u.Count > max) continue;
            chosen.Add(u);
            if (Balance(chosen, assign: false) == null) chosen.Remove(u);
            if (chosen.Sum(c => c.Count) == max) break;
        }
        return chosen.Count > 0 && Balance(chosen, assign: true) != null ? chosen : null;
    }

    /// <summary>
    /// The split of the units into blue and red (at most four each) with the closest team strength; with
    /// <paramref name="assign"/>, sets everyone's team. Null when no split fits.
    /// </summary>
    private static double? Balance(List<List<Entry>> units, bool assign)
    {
        int n = units.Count, best = -1;
        double bestGap = double.MaxValue;
        for (int mask = 0; mask < 1 << n; mask++)
        {
            var blue = Enumerable.Range(0, n).Where(i => (mask & 1 << i) != 0).SelectMany(i => units[i]).ToList();
            var red = Enumerable.Range(0, n).Where(i => (mask & 1 << i) == 0).SelectMany(i => units[i]).ToList();
            if (blue.Count > Teams.TeamSize || red.Count > Teams.TeamSize) continue;
            double gap = Math.Abs(SkillRating.TeamRating(blue.Select(e => e.Mmr)) - SkillRating.TeamRating(red.Select(e => e.Mmr)))
                + Math.Abs(blue.Count - red.Count) * 0.01; // same strength: prefer even numbers of people
            if (gap < bestGap) { bestGap = gap; best = mask; }
        }
        if (best < 0) return null;
        if (assign)
            for (int i = 0; i < n; i++)
                foreach (var e in units[i]) e.Team = (best & 1 << i) != 0 ? Teams.Blue : Teams.Red;
        return bestGap;
    }

    /// <summary>Takes a group's waiting players out of the queue; their games show <paramref name="why"/>.</summary>
    private void LeaveParty(List<int> party, string why)
    {
        foreach (var id in party)
            if (_entries.TryGetValue(id, out var x) && x.State == "waiting" && x.Party == party)
            {
                x.State = "left";
                x.Error = why;
                x.LastSeen = DateTime.UtcNow;
            }
    }

    private List<Entry> Waiting() => _entries.Values.Where(e => e.State == "waiting").OrderBy(e => e.JoinedAt).ToList();

    private QueueDto Dto(Entry e)
    {
        var waiting = Waiting();
        int waited = (int)(DateTime.UtcNow - e.JoinedAt).TotalSeconds;
        int botsIn = waiting.Count == 0 ? 0
            : Math.Max(0, (int)Math.Ceiling((_game.QueueBotFill - (DateTime.UtcNow - waiting[0].JoinedAt)).TotalSeconds));
        if (e.State == "found" && e.Offer is { } o)
            return new QueueDto(e.State, waiting.Count, waited, botsIn, null, null, e.Humans,
                o.Accepted.Where(id => !o.Declined.Contains(id)).Select(PlayerKey).ToList(),
                (int)_game.QueueAcceptTime.TotalSeconds, Math.Max(0, (int)Math.Ceiling((o.Deadline - DateTime.UtcNow).TotalSeconds)));
        return new QueueDto(e.State, waiting.Count, waited, botsIn, e.Match, e.Error, e.Humans);
    }
}

public class QueueMatchmaker(QueueService queue, ILogger<QueueMatchmaker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        while (await timer.WaitForNextTickAsync(stop))
        {
            try { await queue.TickAsync(); }
            catch (Exception e) { log.LogError(e, "queue tick failed"); }
        }
    }
}
