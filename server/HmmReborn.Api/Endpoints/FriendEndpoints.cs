using System.Collections.Concurrent;
using System.Security.Claims;
using HmmReborn.Api.Auth;
using HmmReborn.Api.Contracts;
using HmmReborn.Api.Data;
using HmmReborn.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace HmmReborn.Api.Endpoints;

/// <summary>Who is online: the game asks for its friends list every few seconds, each call marks the player as seen.</summary>
public class PresenceService
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(45);
    private readonly ConcurrentDictionary<int, DateTime> _seen = new();

    public void Touch(int userId) => _seen[userId] = DateTime.UtcNow;
    public bool IsOnline(int userId) => _seen.TryGetValue(userId, out var at) && DateTime.UtcNow - at < Timeout;
}

/// <summary>
/// Friends of the game's social panel (the game's own screens, through the mod): list, search by name or id, invites
/// (send, accept, decline, cancel) and removal. A player's id here is their account id (the game's PlayerId).
/// </summary>
public static class FriendEndpoints
{
    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/friends").WithTags("Amigos").RequireAuthorization();
        g.MapGet("", List);
        g.MapGet("/search", Search);
        g.MapGet("/invites", Invites);
        g.MapPost("/invites", SendInvite);
        g.MapPost("/invites/{id:int}/accept", Accept);
        g.MapPost("/invites/{id:int}/decline", Decline);
        g.MapDelete("/invites/{id:int}", Cancel);
        g.MapDelete("/{friendId:int}", Remove);
    }

    private static async Task<IResult> List(ClaimsPrincipal p, AppDbContext db, PresenceService presence)
    {
        int me = p.UserId();
        presence.Touch(me);
        var friends = await db.Friendships.Where(f => f.UserId == me)
            .OrderBy(f => f.Friend!.Username)
            .Select(f => new { f.FriendId, f.Friend!.Username }).ToListAsync();
        return Results.Ok(new FriendsDto(me, friends.Select(f => new FriendDto(f.FriendId, f.Username, presence.IsOnline(f.FriendId))).ToList()));
    }

    private static async Task<IResult> Search(string? name, int? id, ClaimsPrincipal p, AppDbContext db, PresenceService presence)
    {
        int me = p.UserId();
        IQueryable<User> q = db.Users.Where(u => u.Id != me && !u.IsBanned);
        if (id is > 0) q = q.Where(u => u.Id == id);
        else if (!string.IsNullOrWhiteSpace(name))
        {
            string n = name.Trim().ToUpperInvariant();
            q = q.Where(u => u.UsernameNormalized.Contains(n));
        }
        else return Results.Ok(new PlayerSearchDto(new()));

        var users = await q.OrderBy(u => u.Username.Length).ThenBy(u => u.Username).Take(20)
            .Select(u => new { u.Id, u.Username }).ToListAsync();
        var ids = users.Select(u => u.Id).ToList();
        var friends = await db.Friendships.Where(f => f.UserId == me && ids.Contains(f.FriendId)).Select(f => f.FriendId).ToListAsync();
        var invites = await db.FriendInvites
            .Where(i => (i.FromUserId == me && ids.Contains(i.ToUserId)) || (i.ToUserId == me && ids.Contains(i.FromUserId)))
            .ToListAsync();

        var list = users.Select(u =>
        {
            var sent = invites.FirstOrDefault(i => i.FromUserId == me && i.ToUserId == u.Id);
            var got = invites.FirstOrDefault(i => i.ToUserId == me && i.FromUserId == u.Id);
            string state = friends.Contains(u.Id) ? "friend" : got != null ? "invited-me" : sent != null ? "invited" : "can-invite";
            return new PlayerFoundDto(u.Id, u.Username, state, (sent ?? got)?.Id ?? 0, presence.IsOnline(u.Id));
        }).ToList();
        return Results.Ok(new PlayerSearchDto(list));
    }

    private static async Task<IResult> Invites(ClaimsPrincipal p, AppDbContext db)
    {
        int me = p.UserId();
        var list = await db.FriendInvites.Where(i => i.ToUserId == me || i.FromUserId == me)
            .OrderBy(i => i.Id)
            .Select(i => new InviteDto(i.Id, i.FromUserId, i.FromUser!.Username, i.ToUserId, i.ToUser!.Username, i.CreatedAt))
            .ToListAsync();
        return Results.Ok(new InvitesDto(me, list));
    }

    private static async Task<IResult> SendInvite(SendInviteRequest req, ClaimsPrincipal p, AppDbContext db)
    {
        int me = p.UserId();
        if (req.ToUserId == me) return Results.BadRequest(new ErrorDto("Você não pode se adicionar."));
        var to = await db.Users.FirstOrDefaultAsync(u => u.Id == req.ToUserId && !u.IsBanned);
        if (to == null) return Results.NotFound(new ErrorDto("Jogador não encontrado."));
        if (await db.Friendships.AnyAsync(f => f.UserId == me && f.FriendId == to.Id))
            return Results.Conflict(new ErrorDto("Vocês já são amigos."));

        // They had already invited me: inviting back is accepting.
        var reverse = await db.FriendInvites.FirstOrDefaultAsync(i => i.FromUserId == to.Id && i.ToUserId == me);
        if (reverse != null)
        {
            await MakeFriends(db, me, to.Id, reverse);
            return Results.Ok(new SendInviteResult("friends", reverse.Id));
        }
        var existing = await db.FriendInvites.FirstOrDefaultAsync(i => i.FromUserId == me && i.ToUserId == to.Id);
        if (existing != null) return Results.Ok(new SendInviteResult("invited", existing.Id));

        var invite = new FriendInvite { FromUserId = me, ToUserId = to.Id };
        db.FriendInvites.Add(invite);
        await db.SaveChangesAsync();
        return Results.Ok(new SendInviteResult("invited", invite.Id));
    }

    private static async Task<IResult> Accept(int id, ClaimsPrincipal p, AppDbContext db)
    {
        int me = p.UserId();
        var invite = await db.FriendInvites.FirstOrDefaultAsync(i => i.Id == id && i.ToUserId == me);
        if (invite == null) return Results.NotFound(new ErrorDto("Convite não encontrado."));
        await MakeFriends(db, me, invite.FromUserId, invite);
        return Results.NoContent();
    }

    private static async Task<IResult> Decline(int id, ClaimsPrincipal p, AppDbContext db)
    {
        int n = await db.FriendInvites.Where(i => i.Id == id && i.ToUserId == p.UserId()).ExecuteDeleteAsync();
        return n > 0 ? Results.NoContent() : Results.NotFound(new ErrorDto("Convite não encontrado."));
    }

    private static async Task<IResult> Cancel(int id, ClaimsPrincipal p, AppDbContext db)
    {
        int n = await db.FriendInvites.Where(i => i.Id == id && i.FromUserId == p.UserId()).ExecuteDeleteAsync();
        return n > 0 ? Results.NoContent() : Results.NotFound(new ErrorDto("Convite não encontrado."));
    }

    private static async Task<IResult> Remove(int friendId, ClaimsPrincipal p, AppDbContext db)
    {
        int me = p.UserId();
        int n = await db.Friendships.Where(f => (f.UserId == me && f.FriendId == friendId) || (f.UserId == friendId && f.FriendId == me))
            .ExecuteDeleteAsync();
        return n > 0 ? Results.NoContent() : Results.NotFound(new ErrorDto("Vocês não são amigos."));
    }

    /// <summary>Both rows of the friendship, and the invites between the two gone.</summary>
    private static async Task MakeFriends(AppDbContext db, int a, int b, FriendInvite invite)
    {
        db.FriendInvites.Remove(invite);
        if (!await db.Friendships.AnyAsync(f => f.UserId == a && f.FriendId == b)) db.Friendships.Add(new Friendship { UserId = a, FriendId = b });
        if (!await db.Friendships.AnyAsync(f => f.UserId == b && f.FriendId == a)) db.Friendships.Add(new Friendship { UserId = b, FriendId = a });
        await db.SaveChangesAsync();
        await db.FriendInvites.Where(i => (i.FromUserId == a && i.ToUserId == b) || (i.FromUserId == b && i.ToUserId == a)).ExecuteDeleteAsync();
    }
}
