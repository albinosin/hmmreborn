using System.Security.Claims;
using HmmReborn.Api.Auth;
using HmmReborn.Api.Contracts;
using HmmReborn.Api.Data;
using HmmReborn.Api.Domain;
using HmmReborn.Api.Rooms;
using Microsoft.EntityFrameworkCore;

namespace HmmReborn.Api.Endpoints;

/// <summary>"Player A challenges player B": B accepts and both land in a private room, A on blue (host), B on red.</summary>
public static class ChallengeEndpoints
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);
    private const int MaxPendingSent = 5;

    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/challenges").WithTags("Desafios").RequireAuthorization();
        g.MapGet("/", List);
        g.MapPost("/", Create);
        g.MapPost("/{id:int}/accept", Accept);
        g.MapPost("/{id:int}/decline", (int id, ClaimsPrincipal p, AppDbContext db) => Close(id, p, db, ChallengeStatus.Declined));
        g.MapPost("/{id:int}/cancel", (int id, ClaimsPrincipal p, AppDbContext db) => Close(id, p, db, ChallengeStatus.Cancelled));
    }

    private static ChallengeDto ToDto(Challenge c) => new(c.Id, c.FromUser?.Username ?? "?", c.ToUser?.Username ?? "?", c.Message,
        c.Status.ToString().ToLowerInvariant(), c.CreatedAt, c.ExpiresAt, c.RoomCode);

    private static async Task ExpireOld(AppDbContext db)
    {
        DateTime now = DateTime.UtcNow;
        await db.Challenges.Where(c => c.Status == ChallengeStatus.Pending && c.ExpiresAt < now)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Status, ChallengeStatus.Expired));
    }

    /// <summary>Pending challenges sent and received, plus the ones accepted in the last 10 minutes.</summary>
    private static async Task<IResult> List(ClaimsPrincipal p, AppDbContext db)
    {
        await ExpireOld(db);
        int me = p.UserId();
        DateTime recent = DateTime.UtcNow - Lifetime;
        var rows = await db.Challenges.AsNoTracking().Include(c => c.FromUser).Include(c => c.ToUser)
            .Where(c => (c.FromUserId == me || c.ToUserId == me)
                && (c.Status == ChallengeStatus.Pending || (c.Status == ChallengeStatus.Accepted && c.CreatedAt > recent)))
            .OrderByDescending(c => c.CreatedAt)
            .ToListAsync();
        return Results.Ok(new
        {
            received = rows.Where(c => c.ToUserId == me).Select(ToDto),
            sent = rows.Where(c => c.FromUserId == me).Select(ToDto),
        });
    }

    private static async Task<IResult> Create(CreateChallengeRequest req, ClaimsPrincipal p, AppDbContext db)
    {
        await ExpireOld(db);
        int me = p.UserId();
        string norm = (req.ToUsername ?? "").Trim().ToUpperInvariant();
        var to = await db.Users.FirstOrDefaultAsync(u => u.UsernameNormalized == norm);
        if (to == null || to.IsBanned) return Results.NotFound(new ErrorDto("Jogador não encontrado."));
        if (to.Id == me) return Results.BadRequest(new ErrorDto("Você não pode desafiar a si mesmo."));
        string? msg = string.IsNullOrWhiteSpace(req.Message) ? null : req.Message.Trim();
        if (msg is { Length: > 140 }) return Results.BadRequest(new ErrorDto("Mensagem muito longa (máx. 140)."));

        var pending = db.Challenges.Where(c => c.FromUserId == me && c.Status == ChallengeStatus.Pending);
        if (await pending.CountAsync() >= MaxPendingSent)
            return Results.Json(new ErrorDto($"Você já tem {MaxPendingSent} desafios pendentes."), statusCode: 429);
        if (await pending.AnyAsync(c => c.ToUserId == to.Id))
            return Results.Conflict(new ErrorDto("Você já desafiou esse jogador. Aguarde a resposta."));

        var ch = new Challenge { FromUserId = me, ToUserId = to.Id, Message = msg, ExpiresAt = DateTime.UtcNow + Lifetime };
        db.Challenges.Add(ch);
        await db.SaveChangesAsync();
        await db.Entry(ch).Reference(c => c.FromUser).LoadAsync();
        await db.Entry(ch).Reference(c => c.ToUser).LoadAsync();
        return Results.Created($"/challenges/{ch.Id}", ToDto(ch));
    }

    private static async Task<IResult> Accept(int id, ClaimsPrincipal p, AppDbContext db, RoomService rooms)
    {
        await ExpireOld(db);
        var ch = await db.Challenges.Include(c => c.FromUser).Include(c => c.ToUser).FirstOrDefaultAsync(c => c.Id == id);
        if (ch == null || ch.ToUserId != p.UserId()) return Results.NotFound(new ErrorDto("Desafio não encontrado."));
        if (ch.Status != ChallengeStatus.Pending)
            return Results.Conflict(new ErrorDto($"Este desafio não está mais pendente ({ch.Status.ToString().ToLowerInvariant()})."));

        var room = rooms.CreateForChallenge(ch.FromUserId, ch.FromUser!.Username, ch.ToUserId, ch.ToUser!.Username);
        if (room.Room == null) return RoomEndpoints.ToResult(room);
        ch.Status = ChallengeStatus.Accepted;
        ch.RoomCode = room.Room.Code;
        await db.SaveChangesAsync();
        return Results.Ok(new { challenge = ToDto(ch), room = room.Room });
    }

    private static async Task<IResult> Close(int id, ClaimsPrincipal p, AppDbContext db, ChallengeStatus to)
    {
        var ch = await db.Challenges.Include(c => c.FromUser).Include(c => c.ToUser).FirstOrDefaultAsync(c => c.Id == id);
        int me = p.UserId();
        bool allowed = ch != null && (to == ChallengeStatus.Declined ? ch.ToUserId == me : ch.FromUserId == me);
        if (!allowed) return Results.NotFound(new ErrorDto("Desafio não encontrado."));
        if (ch!.Status != ChallengeStatus.Pending) return Results.Conflict(new ErrorDto("Este desafio não está mais pendente."));
        ch.Status = to;
        await db.SaveChangesAsync();
        return Results.Ok(ToDto(ch));
    }
}
