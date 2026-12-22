using System.Security.Claims;
using HmmReborn.Api.Auth;
using HmmReborn.Api.Contracts;
using HmmReborn.Api.Data;
using HmmReborn.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace HmmReborn.Api.Endpoints;

public static class ProfileEndpoints
{
    public const int XpPerMatch = 20, XpPerWin = 30, XpPerLevel = 500;

    public static int Level(int xp) => 1 + xp / XpPerLevel;

    public static ProfileDto ToDto(User u) => new(u.Id, u.Username, u.Role, u.CreatedAt, u.FavoriteCar,
        u.MatchesPlayed, u.Wins, u.Losses, u.Xp, Level(u.Xp), u.Fame, u.Hc);

    public static void Map(WebApplication app)
    {
        var me = app.MapGroup("/me").WithTags("Perfil").RequireAuthorization();
        me.MapGet("/", GetMe);
        me.MapPatch("/", UpdateMe);
        me.MapGet("/matches", MyMatches);
        me.MapGet("/game-profile", (ClaimsPrincipal p, AppDbContext db) => GameProfile(p.UserId(), db));

        var pub = app.MapGroup("/players").WithTags("Perfil").RequireAuthorization();
        pub.MapGet("/{username}", GetPlayer);
        pub.MapGet("/{username}/game-profile", async (string username, AppDbContext db) =>
        {
            string norm = username.Trim().ToUpperInvariant();
            var u = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.UsernameNormalized == norm);
            return u == null ? Results.NotFound(new ErrorDto("Jogador não encontrado.")) : await GameProfile(u.Id, db);
        });
        app.MapGet("/leaderboard", Leaderboard).WithTags("Perfil").RequireAuthorization();
    }

    private static async Task<IResult> GetMe(ClaimsPrincipal p, AppDbContext db)
    {
        var u = await db.Users.FindAsync(p.UserId());
        return u == null ? Results.NotFound() : Results.Ok(ToDto(u));
    }

    private static async Task<IResult> UpdateMe(UpdateProfileRequest req, ClaimsPrincipal p, AppDbContext db)
    {
        var u = await db.Users.FindAsync(p.UserId());
        if (u == null) return Results.NotFound();
        if (req.FavoriteCar != null)
        {
            string car = req.FavoriteCar.Trim();
            if (car.Length > 32) return Results.BadRequest(new ErrorDto("Nome de carro muito longo."));
            u.FavoriteCar = car.Length == 0 ? null : car;
        }
        await db.SaveChangesAsync();
        return Results.Ok(ToDto(u));
    }

    private static async Task<IResult> GetPlayer(string username, AppDbContext db)
    {
        string norm = username.Trim().ToUpperInvariant();
        var u = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.UsernameNormalized == norm);
        return u == null ? Results.NotFound(new ErrorDto("Jogador não encontrado.")) : Results.Ok(ToDto(u));
    }

    private static async Task<IResult> Leaderboard(AppDbContext db, int? top)
    {
        int n = Math.Clamp(top ?? 50, 1, 100);
        var rows = await db.Users.AsNoTracking()
            .Where(u => !u.IsBanned && u.MatchesPlayed > 0)
            .OrderByDescending(u => u.Wins).ThenByDescending(u => u.Xp).ThenBy(u => u.Id)
            .Take(n)
            .Select(u => new { u.Username, u.Wins, u.Losses, u.MatchesPlayed, u.Xp })
            .ToListAsync();
        return Results.Ok(rows.Select((r, i) => new LeaderboardEntry(i + 1, r.Username, r.Wins, r.Losses, r.MatchesPlayed, Level(r.Xp))));
    }

    /// <summary>The player's matches, newest first. decided=true: only finished matches with a winner and the car driven
    /// (the game's profile shows only victories and defeats, and abandoned matches would fill its list).</summary>
    private static async Task<IResult> MyMatches(ClaimsPrincipal p, AppDbContext db, int? take, bool? decided)
    {
        int id = p.UserId(), n = Math.Clamp(take ?? 20, 1, 100);
        var q = db.MatchPlayers.AsNoTracking().Where(mp => mp.UserId == id);
        if (decided == true)
            q = q.Where(mp => mp.Match!.Status == MatchStatus.Finished && mp.Match.WinnerTeam != null && mp.Car != null);
        var rows = await q
            .OrderByDescending(mp => mp.MatchId)
            .Take(n)
            .Select(mp => new { mp.MatchId, mp.Match!.StartedAt, mp.Match.EndedAt, mp.Match.Arena, mp.Team, mp.Car, mp.Match.WinnerTeam, mp.Match.Status })
            .ToListAsync();
        return Results.Ok(rows.Select(r => new MatchHistoryEntry(r.MatchId, r.StartedAt, r.EndedAt, r.Arena, r.Team, r.Car, r.WinnerTeam,
            r.Status != MatchStatus.Finished ? r.Status.ToString().ToLowerInvariant()
            : r.WinnerTeam == null ? "draw" : r.WinnerTeam == r.Team ? "win" : "loss")));
    }

    /// <summary>The game's profile screen: totals per car over finished matches.</summary>
    private static async Task<IResult> GameProfile(int userId, AppDbContext db)
    {
        var rows = await db.MatchPlayers.AsNoTracking()
            .Where(mp => mp.UserId == userId && mp.Match!.Status == MatchStatus.Finished && mp.Car != null)
            .Select(mp => new { mp.Car, mp.Team, mp.Match!.WinnerTeam, mp.Kills, mp.Deaths, mp.Deliveries,
                mp.Damage, mp.Repair, mp.Distance, mp.Boosts, mp.Tackled, mp.Dropped })
            .ToListAsync();
        var cars = rows.Where(r => int.TryParse(r.Car, out _)).GroupBy(r => int.Parse(r.Car!)).OrderBy(g => g.Key)
            .Select(g => new CarProfileDto(g.Key, g.Count(),
                g.Count(r => r.WinnerTeam != null && r.WinnerTeam == r.Team),
                g.Count(r => r.WinnerTeam != null && r.WinnerTeam != r.Team),
                g.Sum(r => r.Kills ?? 0), g.Sum(r => r.Deaths ?? 0), g.Sum(r => r.Damage ?? 0), g.Sum(r => r.Repair ?? 0),
                g.Sum(r => r.Distance ?? 0), g.Sum(r => r.Boosts ?? 0), g.Sum(r => r.Tackled ?? 0), g.Sum(r => r.Dropped ?? 0),
                g.Sum(r => r.Deliveries ?? 0), g.Count(r => r.Damage != null)))
            .ToArray();
        return Results.Ok(new GameProfileDto(cars));
    }
}
