using System.Security.Claims;
using HmmReborn.Api.Auth;
using HmmReborn.Api.Contracts;
using HmmReborn.Api.Data;
using HmmReborn.Api.Game;
using HmmReborn.Api.Rooms;

namespace HmmReborn.Api.Endpoints;

public static class RoomEndpoints
{
    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/rooms").WithTags("Salas").RequireAuthorization();
        g.MapGet("/", (RoomService rooms) => Results.Ok(rooms.List()));
        g.MapGet("/mine", (ClaimsPrincipal p, RoomService rooms) =>
            rooms.RoomOf(p.UserId()) is { } code ? ToResult(rooms.Get(code, p.UserId())) : Results.NoContent());
        g.MapPost("/", (CreateRoomRequest req, ClaimsPrincipal p, HttpContext http, RoomService rooms) =>
            ToResult(rooms.Create(p.UserId(), p.Username(), Ip(http), req), created: true));
        g.MapGet("/{code}", (string code, ClaimsPrincipal p, RoomService rooms) => ToResult(rooms.Get(code, p.UserId())));
        g.MapPost("/{code}/join", (string code, JoinRoomRequest? req, ClaimsPrincipal p, HttpContext http, RoomService rooms) =>
            ToResult(rooms.Join(code, p.UserId(), p.Username(), Ip(http), req?.Password, req?.InGame ?? false)));
        g.MapPost("/{code}/teams", (string code, SetTeamsRequest req, ClaimsPrincipal p, RoomService rooms) =>
            ToResult(rooms.SetTeams(code, p.UserId(), req.Moves)));
        g.MapPost("/{code}/leave", (string code, ClaimsPrincipal p, RoomService rooms) => ToResult(rooms.Leave(code, p.UserId())));
        g.MapPatch("/{code}/me", UpdateMe);

        // host only
        g.MapPatch("/{code}", (string code, UpdateRoomRequest req, ClaimsPrincipal p, RoomService rooms) =>
            ToResult(rooms.UpdateRoom(code, p.UserId(), req)));
        g.MapPost("/{code}/kick", (string code, KickRequest req, ClaimsPrincipal p, RoomService rooms) =>
            ToResult(rooms.Kick(code, p.UserId(), req.UserId)));
        g.MapPost("/{code}/start", Start);
        g.MapPost("/{code}/end", End);
    }

    private static async Task<IResult> UpdateMe(string code, UpdateMemberRequest req, ClaimsPrincipal p, RoomService rooms, AppDbContext db)
    {
        int id = p.UserId();
        if (!string.IsNullOrWhiteSpace(req.Skin) && req.Skin.Trim() != "0")
        {
            string? car = req.Car ?? rooms.Get(code, id).Room?.Members.FirstOrDefault(m => m.UserId == id)?.Car;
            if (string.IsNullOrWhiteSpace(car)) return Results.BadRequest(new ErrorDto("Escolha o carro antes da skin."));
            string item = StoreEndpoints.SkinItem(car, req.Skin);
            if (!StoreEndpoints.ValidItem(item)) return Results.BadRequest(new ErrorDto("Skin inválida."));
            if (!await StoreEndpoints.Owns(db, id, item))
                return Results.Json(new ErrorDto("Você não tem essa skin. Compre na Loja."), statusCode: 403);
        }
        return ToResult(rooms.UpdateMember(code, id, req));
    }

    private static async Task<IResult> Start(string code, ClaimsPrincipal p, RoomService rooms, MatchCoordinator matches)
    {
        var (plan, result) = rooms.BeginStart(code, p.UserId());
        if (plan == null) return ToResult(result);
        try
        {
            await matches.StartAsync(plan);
        }
        catch (Exception e)
        {
            rooms.BackToLobby(plan.Code);
            return Results.Json(new ErrorDto("Não foi possível iniciar o servidor da partida: " + e.Message), statusCode: 500);
        }
        return ToResult(rooms.Get(plan.Code, p.UserId()));
    }

    private static async Task<IResult> End(string code, ClaimsPrincipal p, RoomService rooms, MatchCoordinator matches)
    {
        var view = rooms.Get(code, p.UserId());
        if (view.Room == null) return ToResult(view);
        if (view.Room.HostUserId != p.UserId()) return Results.Json(new ErrorDto("Só o dono da sala pode fazer isso."), statusCode: 403);
        if (view.Room.Connection is not { } conn) return Results.Conflict(new ErrorDto("Não há partida em andamento."));
        await matches.CancelAsync(conn.MatchId);
        return ToResult(rooms.Get(code, p.UserId()));
    }

    public static IResult ToResult(RoomResult r, bool created = false)
    {
        if (r.Error != null) return Results.Json(new ErrorDto(r.Error), statusCode: r.Status);
        if (r.Room == null) return Results.NoContent();
        return created ? Results.Created($"/rooms/{r.Room.Code}", r.Room) : Results.Ok(r.Room);
    }

    public static string? Ip(HttpContext http) => http.Connection.RemoteIpAddress?.MapToIPv4().ToString();
}
