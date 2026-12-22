using System.Security.Cryptography;
using System.Text;
using HmmReborn.Api.Contracts;
using HmmReborn.Api.Game;
using HmmReborn.Api.Rooms;
using Microsoft.Extensions.Options;

namespace HmmReborn.Api.Endpoints;

/// <summary>
/// Routes for the VPS's own processes (match servers, the future UDP gatekeeper), protected by the X-Server-Key header.
/// They're off while Game:ServerKey is empty.
/// </summary>
public static class InternalEndpoints
{
    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/internal").WithTags("Interno (servidor)").AddEndpointFilter(RequireServerKey);
        // Gatekeeper: which players (and IPs) may use this game port right now.
        g.MapGet("/ports/{port:int}/allowed", (int port, RoomService rooms) =>
            rooms.Allowed(port) is { } a ? Results.Ok(a) : Results.NotFound(new ErrorDto("Nenhuma partida nessa porta.")));
        // Match server (or admin): final result, updates wins/losses.
        g.MapPost("/matches/{id:int}/result", async (int id, MatchResultRequest req, MatchCoordinator matches) =>
            await matches.ReportResultAsync(id, req) ? Results.Ok() : Results.Conflict(new ErrorDto("Partida inexistente ou já encerrada.")));
        // Admin: give (or take, with negative values) test money.
        g.MapPost("/wallet/grant", StoreEndpoints.AdminGrant);
        // Admin: players' reports (same as GET /admin/reports).
        g.MapGet("/reports", ReportEndpoints.List);
        // Server panel (HmmReborn.Painel): live status, log and admin actions.
        PanelEndpoints.Map(g);
    }

    private static async ValueTask<object?> RequireServerKey(EndpointFilterInvocationContext ctx, EndpointFilterDelegate next)
    {
        string expected = ctx.HttpContext.RequestServices.GetRequiredService<IOptions<GameOptions>>().Value.ServerKey;
        string given = ctx.HttpContext.Request.Headers["X-Server-Key"].ToString();
        if (string.IsNullOrEmpty(expected) ||
            !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(given)))
            return Results.NotFound();
        return await next(ctx);
    }
}
