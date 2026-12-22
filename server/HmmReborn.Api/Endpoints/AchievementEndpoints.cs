using System.Security.Claims;
using HmmReborn.Api.Auth;
using HmmReborn.Api.Data;
using HmmReborn.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace HmmReborn.Api.Endpoints;

/// <summary>
/// Achievements shown on the site (the game's own were platform achievements, unlocked by the official servers).
/// They follow the game's objectives and come from the numbers every finished match already records, so they need no
/// table: progress is summed match by match, which also gives the date each tier was reached. Totals have three tiers
/// (bronze, silver, gold); feats in a single match have one. The game's "quadricide" and "level 5 with a car of every
/// role" aren't recorded by the server, so they're left out.
/// </summary>
public static class AchievementEndpoints
{
    public record AchievementDto(string Key, int[] Tiers, long Progress, int Reached, List<DateTime?> ReachedAt);
    public record AchievementsDto(string Username, int Matches, List<AchievementDto> Achievements);

    private record Row(int Kills, int Deaths, int Deliveries, int Damage, int Repair, int Distance, bool Won, DateTime At);

    private sealed record Def(string Key, int[] Tiers, Func<Row, long> Count, bool Feat = false);

    private static readonly Def[] Defs =
    {
        new("first-match", new[] { 1 }, _ => 1),
        new("wins", new[] { 5, 30, 100 }, r => r.Won ? 1 : 0),
        new("kills", new[] { 25, 150, 500 }, r => r.Kills),
        new("deliveries", new[] { 5, 30, 100 }, r => r.Deliveries),
        new("damage", new[] { 25_000, 150_000, 500_000 }, r => r.Damage),
        new("repair", new[] { 5_000, 30_000, 100_000 }, r => r.Repair),
        new("distance", new[] { 100_000, 600_000, 2_000_000 }, r => r.Distance),
        new("hat-trick", new[] { 1 }, r => r.Deliveries >= 3 ? 1 : 0, Feat: true),
        new("untouchable", new[] { 1 }, r => r.Deaths == 0 && r.Kills >= 10 ? 1 : 0, Feat: true),
    };

    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/achievements").WithTags("Conquistas");
        g.MapGet("", (ClaimsPrincipal p, AppDbContext db) => For(db, p.UserId())).RequireAuthorization();
        g.MapGet("/{username}", async (string username, AppDbContext db) =>
        {
            string norm = username.Trim().ToUpperInvariant();
            var id = await db.Users.Where(u => u.UsernameNormalized == norm && !u.IsBanned).Select(u => (int?)u.Id).FirstOrDefaultAsync();
            return id == null ? Results.NotFound(new Contracts.ErrorDto("Jogador não encontrado.")) : await For(db, id.Value);
        });
    }

    private static async Task<IResult> For(AppDbContext db, int userId)
    {
        string name = await db.Users.Where(u => u.Id == userId).Select(u => u.Username).FirstOrDefaultAsync() ?? "";
        var rows = await db.MatchPlayers.AsNoTracking()
            .Where(mp => mp.UserId == userId && mp.Match!.Status == MatchStatus.Finished && mp.Match.EndedAt != null)
            .OrderBy(mp => mp.Match!.EndedAt)
            .Select(mp => new Row(mp.Kills ?? 0, mp.Deaths ?? 0, mp.Deliveries ?? 0, mp.Damage ?? 0, mp.Repair ?? 0, mp.Distance ?? 0,
                mp.Match!.WinnerTeam != null && mp.Match.WinnerTeam == mp.Team, mp.Match.EndedAt!.Value))
            .ToListAsync();

        var list = new List<AchievementDto>();
        foreach (var d in Defs)
        {
            long total = 0;
            var at = new List<DateTime?>(d.Tiers.Select(_ => (DateTime?)null));
            foreach (var r in rows)
            {
                total += d.Count(r);
                for (int i = 0; i < d.Tiers.Length; i++)
                    if (at[i] == null && total >= d.Tiers[i]) at[i] = r.At;
            }
            list.Add(new AchievementDto(d.Key, d.Tiers, total, at.Count(x => x != null), at));
        }
        return Results.Ok(new AchievementsDto(name, rows.Count, list));
    }
}
