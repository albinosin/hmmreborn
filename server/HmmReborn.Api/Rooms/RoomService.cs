using System.Security.Cryptography;
using HmmReborn.Api.Contracts;
using HmmReborn.Api.Game;
using Microsoft.Extensions.Options;

namespace HmmReborn.Api.Rooms;

public static class Teams
{
    public const string Blue = "blue", Red = "red", Spectator = "spec";
    public const int TeamSize = 4, SpectatorSlots = 2;
    public static bool IsPlaying(string t) => t == Blue || t == Red;
    public static bool Valid(string t) => IsPlaying(t) || t == Spectator;
}

public enum RoomStatus { Lobby, Starting, Playing }

public class RoomMember
{
    public int UserId;
    public string Username = "";
    public string Team = Teams.Blue;
    public string? Car, Skin;
    public bool Ready;
    public string? Ip;
    /// <summary>In the room through the game's "Partida Customizada" screen: the game connects itself, the launcher stays out.</summary>
    public bool InGame;
    public DateTime LastSeen = DateTime.UtcNow;
    /// <summary>Per-match secret the launcher "knocks" with on the game port, so the gatekeeper lets its IP through.</summary>
    public string? Ticket;
    public readonly HashSet<string> KnockedIps = new();
}

public class Room
{
    public string Code = "";
    public string Name = "";
    /// <summary>"Treinamento" from the game's menu: the game itself connects, the launcher leaves it alone.</summary>
    public bool Training;
    public int HostUserId;
    public string? Password;
    public bool IsPrivate;
    public int Arena = 1, ScoreToWin = 3, BlueBots, RedBots;
    public string BotDifficulty = "auto";
    public RoomStatus Status = RoomStatus.Lobby;
    public int Revision = 1;
    public int? MatchId, Port;
    public DateTime CreatedAt = DateTime.UtcNow;
    public readonly List<RoomMember> Members = new();

    public int Count(string team) => Members.Count(m => m.Team == team);
}

/// <summary>Result of a room operation: the room (on success) or an error message and HTTP status.</summary>
public record RoomResult(RoomDto? Room, string? Error = null, int Status = 200)
{
    public static RoomResult Fail(string error, int status = 400) => new(null, error, status);
}

/// <summary>What the API needs to start a match after <see cref="RoomService.BeginStart"/>.</summary>
public record StartPlan(string Code, int Port, int Arena, int ScoreToWin, int BlueBots, int RedBots, string BotDifficulty,
    List<RoomMember> Players);

/// <summary>
/// Rooms live in memory: they're short-lived, and a restart of the API simply empties them. Every operation takes one lock,
/// which is plenty for the traffic of a community server and keeps the rules easy to get right.
/// </summary>
public class RoomService(IOptions<GameOptions> options, ILogger<RoomService> log)
{
    private const string CodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"; // no 0/O, 1/I
    private static readonly string[] Difficulties = { "easy", "medium", "hard", "auto" };
    private readonly GameOptions _game = options.Value;
    private readonly object _gate = new();
    private readonly Dictionary<string, Room> _rooms = new();
    private readonly HashSet<int> _usedPorts = new();

    // ---- queries ----

    public List<RoomSummaryDto> List()
    {
        lock (_gate)
        {
            return _rooms.Values.Where(r => !r.IsPrivate)
                .OrderBy(r => r.Status).ThenByDescending(r => r.CreatedAt)
                .Select(r => new RoomSummaryDto(r.Code, r.Name, HostName(r), r.Members.Count(m => Teams.IsPlaying(m.Team)),
                    Teams.TeamSize * 2, r.Password != null, r.Arena, r.Status.ToString().ToLowerInvariant()))
                .ToList();
        }
    }

    /// <summary>The room as <paramref name="userId"/> sees it; a member's call also counts as a heartbeat.</summary>
    public RoomResult Get(string code, int userId)
    {
        lock (_gate)
        {
            if (!_rooms.TryGetValue(Norm(code), out var r)) return RoomResult.Fail("Sala não encontrada.", 404);
            var me = r.Members.FirstOrDefault(m => m.UserId == userId);
            if (me != null) me.LastSeen = DateTime.UtcNow;
            else if (r.IsPrivate) return RoomResult.Fail("Sala não encontrada.", 404);
            return new RoomResult(ToDto(r, userId));
        }
    }

    /// <summary>Every room, private ones too, with its members (server panel).</summary>
    public List<PanelRoomDto> Snapshot()
    {
        lock (_gate)
        {
            return _rooms.Values.OrderBy(r => r.Status).ThenBy(r => r.CreatedAt)
                .Select(r => new PanelRoomDto(r.Code, r.Name, HostName(r), r.Status.ToString().ToLowerInvariant(), r.Arena, r.Training,
                    r.IsPrivate, r.MatchId, r.Port, r.CreatedAt,
                    r.Members.Select(m => new PanelMemberDto(m.UserId, m.Username, m.Team, m.Ready)).ToList()))
                .ToList();
        }
    }

    public string? RoomOf(int userId)
    {
        lock (_gate) return FindMemberRoom(userId)?.Code;
    }

    // ---- membership ----

    public RoomResult Create(int userId, string username, string? ip, CreateRoomRequest req, bool training = false)
    {
        string name = (req.Name ?? "").Trim();
        if (name.Length is < 3 or > 32) return RoomResult.Fail("O nome da sala deve ter de 3 a 32 caracteres.");
        string? password = string.IsNullOrWhiteSpace(req.Password) ? null : req.Password.Trim();
        if (password is { Length: > 32 }) return RoomResult.Fail("Senha muito longa.");
        lock (_gate)
        {
            if (FindMemberRoom(userId) is { } current)
                return RoomResult.Fail($"Você já está na sala {current.Code}. Saia dela primeiro.", 409);
            if (_rooms.Count >= _game.MaxRooms) return RoomResult.Fail("O servidor atingiu o limite de salas. Tente mais tarde.", 503);
            var r = new Room
            {
                Code = NewCode(), Name = name, HostUserId = userId, Password = password, IsPrivate = req.IsPrivate ?? false,
                Arena = Math.Max(1, req.Arena ?? 1), ScoreToWin = Math.Clamp(req.ScoreToWin ?? 3, 1, 10), Training = training,
            };
            r.Members.Add(new RoomMember { UserId = userId, Username = username, Team = Teams.Blue, Ip = ip, InGame = req.InGame ?? false });
            _rooms[r.Code] = r;
            log.LogInformation("room {Code} created by {User}", r.Code, username);
            return new RoomResult(ToDto(r, userId));
        }
    }

    /// <summary>Room created for an accepted challenge: challenger on blue (host), challenged on red, private.</summary>
    public RoomResult CreateForChallenge(int fromId, string fromName, int toId, string toName)
    {
        lock (_gate)
        {
            if (FindMemberRoom(fromId) != null || FindMemberRoom(toId) != null)
                return RoomResult.Fail("Um dos jogadores já está em outra sala.", 409);
            if (_rooms.Count >= _game.MaxRooms) return RoomResult.Fail("O servidor atingiu o limite de salas.", 503);
            var r = new Room { Code = NewCode(), Name = $"{fromName} x {toName}", HostUserId = fromId, IsPrivate = true };
            r.Members.Add(new RoomMember { UserId = fromId, Username = fromName, Team = Teams.Blue });
            r.Members.Add(new RoomMember { UserId = toId, Username = toName, Team = Teams.Red });
            _rooms[r.Code] = r;
            return new RoomResult(ToDto(r, toId));
        }
    }

    /// <summary>The room's name (null when it is gone).</summary>
    public string? NameOf(string code)
    {
        lock (_gate) { return _rooms.TryGetValue(Norm(code), out var r) ? r.Name : null; }
    }

    public RoomResult Join(string code, int userId, string username, string? ip, string? password, bool inGame = false)
    {
        lock (_gate)
        {
            if (!_rooms.TryGetValue(Norm(code), out var r)) return RoomResult.Fail("Sala não encontrada.", 404);
            var existing = r.Members.FirstOrDefault(m => m.UserId == userId);
            if (existing != null)
            {
                existing.Ip = ip ?? existing.Ip;
                existing.InGame = inGame;
                existing.LastSeen = DateTime.UtcNow;
                return new RoomResult(ToDto(r, userId));
            }
            if (FindMemberRoom(userId) is { } other)
                return RoomResult.Fail($"Você já está na sala {other.Code}. Saia dela primeiro.", 409);
            if (r.Status != RoomStatus.Lobby) return RoomResult.Fail("A partida desta sala já começou.", 409);
            if (r.Password != null && !SameText(r.Password, password)) return RoomResult.Fail("Senha incorreta.", 403);

            string? team = r.Count(Teams.Blue) <= r.Count(Teams.Red)
                ? (r.Count(Teams.Blue) < Teams.TeamSize ? Teams.Blue : r.Count(Teams.Red) < Teams.TeamSize ? Teams.Red : null)
                : (r.Count(Teams.Red) < Teams.TeamSize ? Teams.Red : r.Count(Teams.Blue) < Teams.TeamSize ? Teams.Blue : null);
            team ??= r.Count(Teams.Spectator) < Teams.SpectatorSlots ? Teams.Spectator : null;
            if (team == null) return RoomResult.Fail("A sala está cheia.", 409);

            r.Members.Add(new RoomMember { UserId = userId, Username = username, Team = team, Ip = ip, InGame = inGame });
            Changed(r);
            return new RoomResult(ToDto(r, userId));
        }
    }

    public RoomResult Leave(string code, int userId)
    {
        lock (_gate)
        {
            if (!_rooms.TryGetValue(Norm(code), out var r)) return RoomResult.Fail("Sala não encontrada.", 404);
            if (r.Members.RemoveAll(m => m.UserId == userId) == 0) return RoomResult.Fail("Você não está nesta sala.", 404);
            AfterRemoval(r);
            return new RoomResult(null);
        }
    }

    public RoomResult UpdateMember(string code, int userId, UpdateMemberRequest req)
    {
        lock (_gate)
        {
            if (!TryMember(code, userId, out var r, out var me, out var fail)) return fail!;
            if (r.Status != RoomStatus.Lobby) return RoomResult.Fail("Não dá para mudar isso durante a partida.", 409);
            if (req.Team != null && req.Team != me.Team)
            {
                string t = req.Team.Trim().ToLowerInvariant();
                if (!Teams.Valid(t)) return RoomResult.Fail("Time inválido: use blue, red ou spec.");
                int limit = t == Teams.Spectator ? Teams.SpectatorSlots : Teams.TeamSize;
                if (r.Count(t) >= limit) return RoomResult.Fail("Esse time está cheio.", 409);
                me.Team = t;
                me.Ready = false;
            }
            if (req.Car != null)
            {
                string? car = Clip(req.Car, 32);
                if (car != me.Car && req.Skin == null) me.Skin = "0";
                me.Car = car;
                me.Ready = req.Ready ?? false;
            }
            if (req.Skin != null) me.Skin = Clip(req.Skin, 16);
            if (req.Ready != null) me.Ready = req.Ready.Value;
            me.LastSeen = DateTime.UtcNow;
            Changed(r);
            return new RoomResult(ToDto(r, userId));
        }
    }

    public RoomResult UpdateRoom(string code, int userId, UpdateRoomRequest req)
    {
        lock (_gate)
        {
            if (!TryHost(code, userId, out var r, out var fail)) return fail!;
            if (r.Status != RoomStatus.Lobby) return RoomResult.Fail("Não dá para mudar a sala durante a partida.", 409);
            if (req.Name != null)
            {
                string n = req.Name.Trim();
                if (n.Length is < 3 or > 32) return RoomResult.Fail("O nome da sala deve ter de 3 a 32 caracteres.");
                r.Name = n;
            }
            if (req.Arena != null) r.Arena = Math.Max(1, req.Arena.Value);
            if (req.ScoreToWin != null) r.ScoreToWin = Math.Clamp(req.ScoreToWin.Value, 1, 10);
            if (req.BlueBots != null) r.BlueBots = Math.Clamp(req.BlueBots.Value, 0, Teams.TeamSize);
            if (req.RedBots != null) r.RedBots = Math.Clamp(req.RedBots.Value, 0, Teams.TeamSize);
            if (req.BotDifficulty != null)
            {
                string d = req.BotDifficulty.Trim().ToLowerInvariant();
                if (!Difficulties.Contains(d)) return RoomResult.Fail("Dificuldade inválida: easy, medium, hard ou auto.");
                r.BotDifficulty = d;
            }
            Changed(r);
            return new RoomResult(ToDto(r, userId));
        }
    }

    /// <summary>Moves players between teams in one step (a swap of a blue and a red player fits even with full teams).</summary>
    public RoomResult SetTeams(string code, int userId, List<TeamMove> moves)
    {
        lock (_gate)
        {
            if (!TryMember(code, userId, out var r, out _, out var fail)) return fail!;
            if (r.Status != RoomStatus.Lobby) return RoomResult.Fail("Não dá para mudar isso durante a partida.", 409);
            if (moves == null || moves.Count == 0) return new RoomResult(ToDto(r, userId));
            if (r.HostUserId != userId && moves.Any(m => m.UserId != userId))
                return RoomResult.Fail("Só o dono da sala pode mudar outros jogadores de time.", 403);
            var next = r.Members.ToDictionary(m => m.UserId, m => m.Team);
            foreach (var mv in moves)
            {
                string t = (mv.Team ?? "").Trim().ToLowerInvariant();
                if (!Teams.Valid(t)) return RoomResult.Fail("Time inválido: use blue, red ou spec.");
                if (!next.ContainsKey(mv.UserId)) return RoomResult.Fail("Jogador não está na sala.", 404);
                next[mv.UserId] = t;
            }
            foreach (var t in new[] { Teams.Blue, Teams.Red, Teams.Spectator })
                if (next.Values.Count(v => v == t) > (t == Teams.Spectator ? Teams.SpectatorSlots : Teams.TeamSize))
                    return RoomResult.Fail("Esse time está cheio.", 409);
            foreach (var m in r.Members)
                if (m.Team != next[m.UserId]) { m.Team = next[m.UserId]; if (!m.InGame) m.Ready = false; }
            Changed(r);
            return new RoomResult(ToDto(r, userId));
        }
    }

    public RoomResult Kick(string code, int hostId, int targetId)
    {
        lock (_gate)
        {
            if (!TryHost(code, hostId, out var r, out var fail)) return fail!;
            if (targetId == hostId) return RoomResult.Fail("Use 'sair' para deixar a sala.");
            if (r.Members.RemoveAll(m => m.UserId == targetId) == 0) return RoomResult.Fail("Jogador não está na sala.", 404);
            AfterRemoval(r);
            return new RoomResult(ToDto(r, hostId));
        }
    }

    // ---- match lifecycle ----

    /// <summary>Checks the room can start, reserves a game port and moves it to Starting.</summary>
    public (StartPlan? Plan, RoomResult Result) BeginStart(string code, int hostId)
    {
        lock (_gate)
        {
            if (!TryHost(code, hostId, out var r, out var fail)) return (null, fail!);
            if (r.Status != RoomStatus.Lobby) return (null, RoomResult.Fail("A partida já está começando.", 409));
            var players = r.Members.Where(m => Teams.IsPlaying(m.Team)).ToList();
            if (players.Count == 0) return (null, RoomResult.Fail("Precisa de pelo menos um jogador num time."));
            var notReady = players.Where(m => !m.Ready && m.UserId != hostId).Select(m => m.Username).ToList();
            if (notReady.Count > 0) return (null, RoomResult.Fail("Ainda não estão prontos: " + string.Join(", ", notReady), 409));
            if (!_game.BotsAllowed(r.Arena) && r.BlueBots + r.RedBots > 0)
            {
                log.LogInformation("room {Code}: arena {Arena} has no bot path, starting without its {Bots} bot(s)", r.Code, r.Arena, r.BlueBots + r.RedBots);
                r.BlueBots = r.RedBots = 0;
                if (r.Count(Teams.Blue) == 0 || r.Count(Teams.Red) == 0) return (null, RoomResult.Fail(GameOptions.NoBotsMessage));
            }
            int blue = r.Count(Teams.Blue) + r.BlueBots, red = r.Count(Teams.Red) + r.RedBots;
            if (blue > Teams.TeamSize || red > Teams.TeamSize)
                return (null, RoomResult.Fail("Jogadores + bots passam de 4 num time. Reduza os bots."));
            if (blue == 0 || red == 0) return (null, RoomResult.Fail("Cada time precisa de pelo menos um carro (jogador ou bot)."));

            int? port = null;
            for (int p = _game.PortRangeStart; p <= _game.PortRangeEnd; p++)
                if (!_usedPorts.Contains(p)) { port = p; break; }
            if (port == null) return (null, RoomResult.Fail("Todos os servidores de partida estão ocupados. Tente em instantes.", 503));

            _usedPorts.Add(port.Value);
            r.Port = port;
            r.Status = RoomStatus.Starting;
            foreach (var m in r.Members)
            {
                m.LastSeen = DateTime.UtcNow;
                m.Ticket = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
                m.KnockedIps.Clear();
            }
            Changed(r);
            var plan = new StartPlan(r.Code, port.Value, r.Arena, r.ScoreToWin, r.BlueBots, r.RedBots, r.BotDifficulty,
                players.Select(m => new RoomMember { UserId = m.UserId, Username = m.Username, Team = m.Team, Car = m.Car, Skin = m.Skin, Ip = m.Ip }).ToList());
            return (plan, new RoomResult(ToDto(r, hostId)));
        }
    }

    public void MarkPlaying(string code, int matchId)
    {
        lock (_gate)
        {
            if (!_rooms.TryGetValue(code, out var r) || r.Status != RoomStatus.Starting) return;
            r.MatchId = matchId;
            r.Status = RoomStatus.Playing;
            Changed(r);
        }
    }

    /// <summary>Back to the lobby after a match ends or fails to start: frees the port, everyone un-readies.</summary>
    public void BackToLobby(string code)
    {
        lock (_gate)
        {
            if (!_rooms.TryGetValue(code, out var r)) return;
            Release(r);
            r.Status = RoomStatus.Lobby;
            foreach (var m in r.Members) { m.Ready = m.InGame; m.LastSeen = DateTime.UtcNow; m.Ticket = null; m.KnockedIps.Clear(); }
            Changed(r);
        }
    }

    public void FreePort(int port)
    {
        lock (_gate) _usedPorts.Remove(port);
    }

    public string? RoomOfMatch(int matchId)
    {
        lock (_gate) return _rooms.Values.FirstOrDefault(r => r.MatchId == matchId)?.Code;
    }

    /// <summary>Players allowed on a game port: for the UDP gatekeeper in front of the match servers.</summary>
    public AllowedPlayersDto? Allowed(int port)
    {
        lock (_gate)
        {
            var r = _rooms.Values.FirstOrDefault(x => x.Port == port && x.Status != RoomStatus.Lobby);
            if (r == null) return null;
            return new AllowedPlayersDto(r.MatchId ?? 0, port,
                r.Members.Select(m => new AllowedPlayer(m.UserId, m.Username, m.Ip, m.Team, m.KnockedIps.ToList())).ToList());
        }
    }

    /// <summary>A launcher knocked on <paramref name="port"/> with its ticket: let <paramref name="ip"/> through.</summary>
    public bool TryKnock(int port, string ticket, string ip)
    {
        lock (_gate)
        {
            var r = _rooms.Values.FirstOrDefault(x => x.Port == port && x.Status != RoomStatus.Lobby);
            var m = r?.Members.FirstOrDefault(x => x.Ticket != null && SameText(x.Ticket, ticket));
            if (m == null) return false;
            m.KnockedIps.Add(ip);
            m.LastSeen = DateTime.UtcNow;
            return true;
        }
    }

    /// <summary>May packets from <paramref name="ip"/> reach the match server on <paramref name="port"/>?</summary>
    public bool IsAllowed(int port, string ip)
    {
        lock (_gate)
        {
            var r = _rooms.Values.FirstOrDefault(x => x.Port == port && x.Status != RoomStatus.Lobby);
            return r != null && r.Members.Any(m => m.KnockedIps.Contains(ip));
        }
    }

    /// <summary>Drops members whose launcher stopped polling, and empty rooms. Called by <see cref="RoomJanitor"/>.</summary>
    public void Sweep()
    {
        lock (_gate)
        {
            DateTime now = DateTime.UtcNow;
            foreach (var r in _rooms.Values.ToList())
            {
                // During a match nobody is dropped for not polling (the match end frees them; MatchTimeout is only a safety
                // net): removing a member closes the gatekeeper to their packets and drops them from the running match.
                TimeSpan timeout = r.Status == RoomStatus.Lobby ? _game.LobbyTimeout : _game.MatchTimeout;
                int removed = r.Members.RemoveAll(m => now - m.LastSeen > timeout);
                if (removed > 0)
                {
                    log.LogInformation("room {Code}: {N} member(s) timed out", r.Code, removed);
                    AfterRemoval(r);
                }
            }
        }
    }

    // ---- helpers (call with the lock held) ----

    private void AfterRemoval(Room r)
    {
        if (r.Members.Count == 0)
        {
            // A match may still be running on the port: it stays reserved until FreePort (match end or server exit).
            if (r.Status == RoomStatus.Lobby) Release(r);
            _rooms.Remove(r.Code);
            log.LogInformation("room {Code} closed (empty)", r.Code);
            return;
        }
        if (r.Members.All(m => m.UserId != r.HostUserId))
            r.HostUserId = r.Members[0].UserId; // longest-standing member becomes host
        Changed(r);
    }

    private void Release(Room r)
    {
        if (r.Port is int p) _usedPorts.Remove(p);
        r.Port = null;
        r.MatchId = null;
    }

    private bool TryMember(string code, int userId, out Room room, out RoomMember me, out RoomResult? fail)
    {
        room = null!; me = null!; fail = null;
        if (!_rooms.TryGetValue(Norm(code), out var r)) { fail = RoomResult.Fail("Sala não encontrada.", 404); return false; }
        var m = r.Members.FirstOrDefault(x => x.UserId == userId);
        if (m == null) { fail = RoomResult.Fail("Você não está nesta sala.", 403); return false; }
        room = r; me = m;
        return true;
    }

    private bool TryHost(string code, int userId, out Room room, out RoomResult? fail)
    {
        if (!TryMember(code, userId, out room, out _, out fail)) return false;
        if (room.HostUserId != userId) { fail = RoomResult.Fail("Só o dono da sala pode fazer isso.", 403); return false; }
        return true;
    }

    private Room? FindMemberRoom(int userId) => _rooms.Values.FirstOrDefault(r => r.Members.Any(m => m.UserId == userId));

    private static void Changed(Room r) => r.Revision++;

    private string HostName(Room r) => r.Members.FirstOrDefault(m => m.UserId == r.HostUserId)?.Username ?? "?";

    private RoomDto ToDto(Room r, int viewerId)
    {
        var me = r.Members.FirstOrDefault(m => m.UserId == viewerId);
        GameConnection? conn = me != null && r.Status == RoomStatus.Playing && r.Port is int p && r.MatchId is int id
            ? new GameConnection(id, _game.PublicHost, p, me.Ticket ?? "", me.Team, r.ScoreToWin)
            : null;
        return new RoomDto(r.Code, r.Name, r.HostUserId, r.Password != null, r.IsPrivate, r.Arena, r.ScoreToWin,
            r.BlueBots, r.RedBots, r.BotDifficulty, r.Status.ToString().ToLowerInvariant(), r.Revision,
            r.Members.Select(m => new RoomMemberDto(m.UserId, m.Username, m.Team, m.Car, m.Skin, m.Ready, m.UserId == r.HostUserId, m.InGame)).ToList(),
            conn, r.Training);
    }

    private string NewCode()
    {
        while (true)
        {
            string c = new(Enumerable.Range(0, 6).Select(_ => CodeAlphabet[RandomNumberGenerator.GetInt32(CodeAlphabet.Length)]).ToArray());
            if (!_rooms.ContainsKey(c)) return c;
        }
    }

    private static string Norm(string code) => (code ?? "").Trim().ToUpperInvariant();

    private static string? Clip(string s, int max)
    {
        s = s.Trim();
        return s.Length == 0 ? null : s.Length > max ? s[..max] : s;
    }

    private static bool SameText(string a, string? b) =>
        b != null && CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(a), System.Text.Encoding.UTF8.GetBytes(b.Trim()));
}

public class RoomJanitor(RoomService rooms) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        while (await timer.WaitForNextTickAsync(stop)) rooms.Sweep();
    }
}
