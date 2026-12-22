using System.Security.Claims;
using HmmReborn.Api.Auth;
using HmmReborn.Api.Contracts;
using HmmReborn.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace HmmReborn.Api.Endpoints;

/// <summary>
/// The in-game ranking screen (Ranqueada > Ranking). The score comes from the hidden skill rating (Game/SkillRating,
/// changed by queue matches against people), cut into the game's offline divisions (Bronze 0-999, Prata 1000-1999,
/// Ouro 2000+; 5 subdivisions of 200 points each).
/// </summary>
public static class RankingEndpoints
{
    public const int MaxScore = 2999;

    public static void Map(WebApplication app)
    {
        app.MapGet("/ranking", Ranking).WithTags("Perfil").RequireAuthorization();
    }

    /// <summary>top: global list size. ids: only these players (the friends list); self=true adds the caller.</summary>
    private static async Task<IResult> Ranking(ClaimsPrincipal p, AppDbContext db, int? top, string? ids, bool? self)
    {
        int me = p.UserId(), n = Math.Clamp(top ?? 100, 1, 200);
        var all = await db.Users.AsNoTracking()
            .Where(u => !u.IsBanned)
            .Select(u => new { u.Id, u.Username, u.Wins, u.MatchesPlayed, u.Xp, u.Mmr })
            .ToListAsync();
        var ordered = all
            .Select(u => new { u.Id, u.Username, Score = Game.SkillRating.Score(u.Mmr), u.Wins, u.Xp })
            .OrderByDescending(u => u.Score).ThenByDescending(u => u.Wins).ThenBy(u => u.Id)
            .Select((u, i) => new RankingEntryDto(u.Id, u.Username, i + 1, u.Score, u.Score / 1000, u.Score % 1000 / 200, ProfileEndpoints.Level(u.Xp)))
            .ToList();

        IEnumerable<RankingEntryDto> list;
        if (ids != null || self == true)
        {
            var wanted = new HashSet<int>((ids ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(s => int.TryParse(s, out int v) ? v : 0).Where(v => v > 0));
            if (self == true) wanted.Add(me);
            list = ordered.Where(r => wanted.Contains(r.Id));
        }
        else
        {
            var played = new HashSet<int>(all.Where(u => u.MatchesPlayed > 0).Select(u => u.Id));
            list = ordered.Where(r => played.Contains(r.Id) || r.Id == me).Take(n);
        }
        return Results.Ok(new RankingDto(me, list.ToList()));
    }
}
