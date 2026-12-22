using System.Security.Claims;
using HmmReborn.Api.Auth;
using HmmReborn.Api.Contracts;
using HmmReborn.Api.Data;
using HmmReborn.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace HmmReborn.Api.Endpoints;

/// <summary>
/// The game's "Denunciar" window (end of match / scoreboard). A report needs a match the two played together (the
/// reporter's latest one with the target, in the last day); one report per player, target and match. Admins see the
/// latest reports and the most reported players (GET /admin/reports, or /internal/reports with the server key);
/// banning stays a manual decision (Users.IsBanned).
/// </summary>
public static class ReportEndpoints
{
    private static readonly string[] MotiveNames = { "assédio", "ofensivo", "desrespeito", "má conduta", "inapropriado" };

    public static void Map(WebApplication app)
    {
        app.MapPost("/reports", Create).WithTags("Denúncias").RequireAuthorization();
        app.MapGet("/admin/reports", List).WithTags("Denúncias").RequireAuthorization(p => p.RequireRole(Roles.Admin));
    }

    private static async Task<IResult> Create(ReportRequest req, ClaimsPrincipal p, AppDbContext db, ILoggerFactory logs)
    {
        int me = p.UserId();
        string name = (req.Target ?? "").Trim();
        if (name.Length == 0) return Results.BadRequest(new ErrorDto("Jogador não informado."));
        string norm = name.ToUpperInvariant();
        var target = await db.Users.Where(u => u.UsernameNormalized == norm).Select(u => new { u.Id, u.Username }).FirstOrDefaultAsync();
        if (target == null) return Results.NotFound(new ErrorDto("Jogador não encontrado."));
        if (target.Id == me) return Results.BadRequest(new ErrorDto("Você não pode denunciar a si mesmo."));

        var since = DateTime.UtcNow.AddDays(-1);
        int? match = await db.MatchPlayers
            .Where(mp => mp.UserId == me && mp.Match!.StartedAt >= since
                && db.MatchPlayers.Any(o => o.MatchId == mp.MatchId && o.UserId == target.Id))
            .OrderByDescending(mp => mp.MatchId).Select(mp => (int?)mp.MatchId).FirstOrDefaultAsync();
        if (match == null) return Results.Conflict(new ErrorDto("Só dá para denunciar quem jogou com você."));
        if (await db.PlayerReports.AnyAsync(r => r.ReporterId == me && r.TargetId == target.Id && r.MatchId == match))
            return Results.Ok(); // already reported in this match: the game shows the same thanks

        string text = (req.Text ?? "").Trim();
        db.PlayerReports.Add(new PlayerReport
        {
            ReporterId = me, TargetId = target.Id, MatchId = match, Motives = req.Motives & 31,
            Text = text.Length > 500 ? text[..500] : text, MatchSeconds = Math.Max(0, req.MatchSeconds),
        });
        await db.SaveChangesAsync();
        logs.CreateLogger("Reports").LogInformation("report: {Reporter} reported {Target} in match {Match} ({Motives})",
            p.Username(), target.Username, match, string.Join(", ", Motives(req.Motives)));
        return Results.Ok();
    }

    /// <summary>The latest reports and the players most reported in the last 30 days.</summary>
    public static async Task<IResult> List(AppDbContext db, int? top)
    {
        int n = Math.Clamp(top ?? 50, 1, 500);
        var since = DateTime.UtcNow.AddDays(-30);
        var most = await db.PlayerReports.Where(r => r.CreatedAt >= since)
            .GroupBy(r => r.TargetId)
            .Select(g => new { Id = g.Key, Reports = g.Count(), Reporters = g.Select(r => r.ReporterId).Distinct().Count(), Last = g.Max(r => r.CreatedAt) })
            .OrderByDescending(x => x.Reporters).ThenByDescending(x => x.Reports).Take(n).ToListAsync();
        var ids = most.Select(m => m.Id).ToList();
        var users = await db.Users.Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => new { u.Username, u.IsBanned });
        var latest = await db.PlayerReports.OrderByDescending(r => r.Id).Take(n)
            .Select(r => new { r.Id, r.CreatedAt, Reporter = r.Reporter!.Username, Target = r.Target!.Username, r.MatchId, r.Motives, r.Text, r.MatchSeconds })
            .ToListAsync();
        return Results.Ok(new ReportsDto(
            most.Select(m => new ReportedPlayerDto(m.Id, users.GetValueOrDefault(m.Id)?.Username ?? "?", users.GetValueOrDefault(m.Id)?.IsBanned ?? false,
                m.Reports, m.Reporters, m.Last)).ToList(),
            latest.Select(r => new ReportDto(r.Id, r.CreatedAt, r.Reporter, r.Target, r.MatchId, Motives(r.Motives), r.Text, r.MatchSeconds)).ToList()));
    }

    private static List<string> Motives(int flags) =>
        Enumerable.Range(0, MotiveNames.Length).Where(i => (flags & (1 << i)) != 0).Select(i => MotiveNames[i]).ToList();
}
