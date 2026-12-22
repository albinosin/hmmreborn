using System.Security.Claims;
using HmmReborn.Api.Auth;
using HmmReborn.Api.Contracts;
using HmmReborn.Api.Game;

namespace HmmReborn.Api.Endpoints;

/// <summary>The game's "Partida Normal" queue (see <see cref="QueueService"/>): join, poll until the match is ready, leave.</summary>
public static class QueueEndpoints
{
    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/queue").WithTags("Fila").RequireAuthorization();
        g.MapPost("/join", async (QueueJoinRequest req, ClaimsPrincipal p, HttpContext http, QueueService queue) =>
        {
            var (dto, error) = await queue.JoinAsync(p.UserId(), p.Username(), RoomEndpoints.Ip(http), req);
            return dto != null ? Results.Ok(dto) : Results.Conflict(new ErrorDto(error!));
        });
        g.MapGet("", (ClaimsPrincipal p, QueueService queue) => Results.Ok(queue.Poll(p.UserId())));
        // Refused the "match found" window: out of the queue and out of that match (stopped if nobody else is in it).
        g.MapPost("/decline", async (ClaimsPrincipal p, QueueService queue) =>
        {
            queue.Leave(p.UserId());
            await queue.LeaveGameRoomAsync(p.UserId(), abandon: false);
            return Results.NoContent();
        });
        // "Aceitar" in the "Partida encontrada" window: the match starts once everyone accepted.
        g.MapPost("/accept", (ClaimsPrincipal p, QueueService queue) =>
            queue.Accept(p.UserId()) ? Results.Ok(queue.Poll(p.UserId())) : Results.Conflict(new ErrorDto("Não há partida para aceitar.")));
        g.MapPost("/leave", (ClaimsPrincipal p, QueueService queue) =>
        {
            queue.Leave(p.UserId());
            return Results.NoContent();
        });
    }
}
