using System.Security.Claims;
using HmmReborn.Api.Auth;
using HmmReborn.Api.Contracts;
using HmmReborn.Api.Data;
using HmmReborn.Api.Game;
using HmmReborn.Api.Rooms;

namespace HmmReborn.Api.Endpoints;

/// <summary>
/// The game's "Treinamento" (Modos de Jogo): a match of the player alone with bots, started from the game's own menu
/// (the mod calls this and connects). It's a private room of one, filled with bots, started at once.
/// </summary>
public static class TrainingEndpoints
{
    public const string RoomPrefix = "Treino · ";

    public static void Map(WebApplication app)
    {
        app.MapPost("/training", Start).WithTags("Treinamento").RequireAuthorization();
    }

    private static async Task<IResult> Start(TrainingRequest req, ClaimsPrincipal p, HttpContext http, RoomService rooms,
        MatchCoordinator matches, AppDbContext db, QueueService queue, Microsoft.Extensions.Options.IOptions<GameOptions> game)
    {
        if (!game.Value.BotsAllowed(Math.Max(1, req.Arena)))
            return Results.BadRequest(new ErrorDto("Este mapa não tem caminho para bots nesta versão do jogo. Escolha outro mapa para treinar."));
        int id = p.UserId();
        string name = p.Username();

        // A launcher room blocks; a game-managed room left from the last time is dropped (its server stopped if empty).
        if (await queue.LeaveGameRoomAsync(id) is { } blocked) return Results.Conflict(new ErrorDto(blocked));

        string title = (RoomPrefix + name).Length > 32 ? (RoomPrefix + name)[..32] : RoomPrefix + name;
        var created = rooms.Create(id, name, RoomEndpoints.Ip(http), new CreateRoomRequest(title, null, Math.Max(1, req.Arena), 3, true), training: true);
        if (created.Room == null) return RoomEndpoints.ToResult(created);
        string code = created.Room.Code;

        var setup = rooms.UpdateRoom(code, id, new UpdateRoomRequest(null, null, null, Teams.TeamSize - 1, Teams.TeamSize, req.Difficulty ?? "auto"));
        if (setup.Error != null) { rooms.Leave(code, id); return RoomEndpoints.ToResult(setup); }

        string? car = string.IsNullOrWhiteSpace(req.Car) ? null : req.Car.Trim();
        string skin = (req.Skin ?? "0").Trim();
        if (car == null || !await StoreEndpoints.Owns(db, id, StoreEndpoints.SkinItem(car, skin))) skin = "0"; // only skins they have
        if (car != null) rooms.UpdateMember(code, id, new UpdateMemberRequest(null, car, skin, true));

        var (plan, result) = rooms.BeginStart(code, id);
        if (plan == null) { rooms.Leave(code, id); return RoomEndpoints.ToResult(result); }
        try
        {
            await matches.StartAsync(plan);
        }
        catch (Exception e)
        {
            rooms.BackToLobby(code);
            rooms.Leave(code, id);
            return Results.Json(new ErrorDto("Não foi possível iniciar o servidor do treino: " + e.Message), statusCode: 500);
        }
        var room = rooms.Get(code, id).Room;
        return room?.Connection is { } conn
            ? Results.Ok(new TrainingDto(conn.MatchId, conn.Host, conn.Port, conn.Ticket, conn.Team, car, skin))
            : Results.Json(new ErrorDto("O treino começou, mas a conexão não ficou pronta."), statusCode: 500);
    }
}
