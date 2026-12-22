using HmmReborn.Api.Admin;
using HmmReborn.Api.Auth;
using HmmReborn.Api.Data;
using HmmReborn.Api.Game;
using HmmReborn.Api.Rooms;
using Microsoft.EntityFrameworkCore;

namespace HmmReborn.Api.Endpoints;

/// <summary>
/// What the site shows without login: players online and what they are doing, matches being played now, totals and
/// the ranking. No room codes, room names or anything private; built at most every 10 s so visitors don't hit the DB.
/// </summary>
public static class PublicEndpoints
{
    public record PublicPlayer(string Name, string State);
    public record PublicMatch(int Arena, string Mode, DateTime StartedAt, int Players);
    public record PublicRank(int Rank, string Name, int Score, int Division, int Level, int Wins, int Losses,
        int Kills, int Deliveries, string? Car);
    public record PublicStatus(DateTime Time, int Online, int Registered, int MatchesToday, int PeakToday,
        List<PublicPlayer> Players, List<PublicMatch> Live, List<PublicRank> Ranking);

    private static readonly SemaphoreSlim Lock = new(1, 1);
    private static PublicStatus? _cached;

    public static void Map(WebApplication app)
    {
        app.MapGet("/public/status", Status).WithTags("Site");
    }

    private static async Task<IResult> Status(AppDbContext db, SessionStore sessions, QueueService queue, RoomService rooms, PeakTracker peak)
    {
        if (_cached is { } c && DateTime.UtcNow - c.Time < TimeSpan.FromSeconds(10)) return Results.Ok(c);
        await Lock.WaitAsync();
        try
        {
            if (_cached is { } c2 && DateTime.UtcNow - c2.Time < TimeSpan.FromSeconds(10)) return Results.Ok(c2);
            _cached = await Build(db, sessions, queue, rooms, peak);
            return Results.Ok(_cached);
        }
        finally { Lock.Release(); }
    }

    private static async Task<PublicStatus> Build(AppDbContext db, SessionStore sessions, QueueService queue, RoomService rooms, PeakTracker peak)
    {
        var now = DateTime.UtcNow;
        var active = sessions.Active();
        var roomList = rooms.Snapshot();
        var queued = queue.Snapshot().Select(q => q.Id).ToHashSet();
        var roomOf = roomList.SelectMany(r => r.Members.Select(m => (m.Id, r))).GroupBy(x => x.Id).ToDictionary(x => x.Key, x => x.First().r);
        var ids = active.Select(a => a.UserId).ToList();
        var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id) && !u.IsBanned).ToDictionaryAsync(u => u.Id, u => u.Username);
        var players = active.Where(a => names.ContainsKey(a.UserId)).Select(a =>
        {
            string state = "menu";
            if (roomOf.TryGetValue(a.UserId, out var r))
                state = r.Status == "playing" ? (r.Training ? "treino" : "partida") : "sala";
            else if (queued.Contains(a.UserId)) state = "fila";
            return new PublicPlayer(names[a.UserId], state);
        }).OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();

        var matchIds = roomList.Where(r => r.Status == "playing" && r.MatchId != null).Select(r => r.MatchId!.Value).ToList();
        var started = await db.Matches.AsNoTracking().Where(m => matchIds.Contains(m.Id)).ToDictionaryAsync(m => m.Id, m => m.StartedAt);
        var live = roomList.Where(r => r.Status == "playing").Select(r => new PublicMatch(r.Arena,
                r.Training ? "treino" : r.Private ? "personalizada" : "partida",
                r.MatchId is int id && started.TryGetValue(id, out var s) ? DateTime.SpecifyKind(s, DateTimeKind.Utc) : r.CreatedAt,
                r.Members.Count))
            .OrderBy(m => m.StartedAt).ToList();

        var localMidnight = DateTime.Now.Date.ToUniversalTime();
        int matchesToday = await db.Matches.CountAsync(m => m.StartedAt >= localMidnight);
        int registered = await db.Users.CountAsync(u => !u.IsBanned);

        var users = await db.Users.AsNoTracking().Where(u => !u.IsBanned && u.MatchesPlayed > 0)
            .Select(u => new { u.Id, u.Username, u.Mmr, u.Wins, u.Losses, u.Xp, u.FavoriteCar }).ToListAsync();
        var userIds = users.Select(u => u.Id).ToList();
        var totals = await db.MatchPlayers.AsNoTracking().Where(mp => userIds.Contains(mp.UserId))
            .GroupBy(mp => mp.UserId)
            .Select(g => new { g.Key, Kills = g.Sum(x => x.Kills ?? 0), Deliveries = g.Sum(x => x.Deliveries ?? 0) })
            .ToDictionaryAsync(x => x.Key);
        var ranking = users
            .Select(u => new { u, Score = SkillRating.Score(u.Mmr) })
            .OrderByDescending(x => x.Score).ThenByDescending(x => x.u.Wins).ThenBy(x => x.u.Id)
            .Take(50)
            .Select((x, i) => new PublicRank(i + 1, x.u.Username, x.Score, x.Score / 1000, ProfileEndpoints.Level(x.u.Xp),
                x.u.Wins, x.u.Losses, totals.TryGetValue(x.u.Id, out var t) ? t.Kills : 0,
                totals.TryGetValue(x.u.Id, out var t2) ? t2.Deliveries : 0, x.u.FavoriteCar))
            .ToList();

        return new PublicStatus(now, players.Count, registered, matchesToday, Math.Max(peak.Today, players.Count), players, live, ranking);
    }
}
