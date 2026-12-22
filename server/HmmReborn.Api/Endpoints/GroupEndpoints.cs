using System.Security.Claims;
using HmmReborn.Api.Auth;
using HmmReborn.Api.Contracts;
using HmmReborn.Api.Data;
using HmmReborn.Api.Game;
using Microsoft.EntityFrameworkCore;

namespace HmmReborn.Api.Endpoints;

/// <summary>The game's group (see <see cref="PartyService"/>): the game polls GET /groups and sends the player's actions.</summary>
public static class GroupEndpoints
{
    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/groups").WithTags("Grupo").RequireAuthorization();
        g.MapGet("", (ClaimsPrincipal p, PartyService parties, QueueService queue, PresenceService presence) =>
        {
            int me = p.UserId();
            presence.Touch(me);
            var (group, invites) = parties.Poll(me);
            GroupDto? dto = null;
            string? queued = null;
            if (group != null)
            {
                var s = PartyService.Snapshot(group);
                dto = new GroupDto(s.Id.ToString(), s.OwnerId,
                    s.Members.Select(m => new GroupMemberDto(m.Id, m.Name)).ToList(),
                    s.Invited.Select(m => new GroupMemberDto(m.Id, m.Name)).ToList());
                queued = queue.StateOf(s.OwnerId);
            }
            var list = invites.Select(i => new GroupInviteDto(i.GroupId.ToString(), i.FromId, i.FromName, i.Bag,
                Math.Max(0, (int)(i.ExpiresAt - DateTime.UtcNow).TotalSeconds))).ToList();
            return Results.Ok(new GroupStateDto(me, dto, list, queued));
        });
        g.MapPost("/invite", async (GroupInviteRequest req, ClaimsPrincipal p, AppDbContext db, PartyService parties, QueueService queue) =>
        {
            int me = p.UserId();
            var to = await db.Users.Where(u => u.Id == req.UserId).Select(u => new { u.Id, u.Username }).FirstOrDefaultAsync();
            if (to == null) return Results.NotFound(new ErrorDto("Jogador não encontrado."));
            if (!await db.Friendships.AnyAsync(f => f.UserId == me && f.FriendId == to.Id))
                return Results.Conflict(new ErrorDto("Só dá para convidar amigos para o grupo."));
            if (queue.StateOf(me) != null) return Results.Conflict(new ErrorDto("Saia da fila para convidar."));
            Guid.TryParse(req.GroupId, out var groupId);
            var error = parties.InviteMember(me, p.Username(), groupId, to.Id, to.Username, req.Bag, req.Milliseconds);
            return error == null ? Results.NoContent() : Results.Conflict(new ErrorDto(error));
        });
        g.MapPost("/{id:guid}/accept", (Guid id, ClaimsPrincipal p, PartyService parties) =>
            parties.Accept(p.UserId(), p.Username(), id) is { } error ? Results.Conflict(new ErrorDto(error)) : Results.NoContent());
        g.MapPost("/{id:guid}/reject", (Guid id, ClaimsPrincipal p, PartyService parties) =>
        {
            parties.Reject(p.UserId(), id);
            return Results.NoContent();
        });
        g.MapPost("/cancel", (GroupUserRequest req, ClaimsPrincipal p, PartyService parties) =>
            parties.CancelInvite(p.UserId(), req.UserId) is { } error ? Results.Conflict(new ErrorDto(error)) : Results.NoContent());
        g.MapPost("/kick", (GroupUserRequest req, ClaimsPrincipal p, PartyService parties) =>
            parties.Kick(p.UserId(), req.UserId) is { } error ? Results.Conflict(new ErrorDto(error)) : Results.NoContent());
        g.MapPost("/owner", (GroupUserRequest req, ClaimsPrincipal p, PartyService parties) =>
            parties.Transfer(p.UserId(), req.UserId) is { } error ? Results.Conflict(new ErrorDto(error)) : Results.NoContent());
        g.MapPost("/leave", (ClaimsPrincipal p, PartyService parties) =>
        {
            parties.Leave(p.UserId());
            return Results.NoContent();
        });
    }
}
