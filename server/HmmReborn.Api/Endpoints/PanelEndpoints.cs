using System.Diagnostics;
using HmmReborn.Api.Admin;
using HmmReborn.Api.Auth;
using HmmReborn.Api.Contracts;
using HmmReborn.Api.Data;
using HmmReborn.Api.Domain;
using HmmReborn.Api.Game;
using HmmReborn.Api.Rooms;
using Microsoft.EntityFrameworkCore;

namespace HmmReborn.Api.Endpoints;

/// <summary>
/// The server panel (server\HmmReborn.Painel): what's happening now, the log, and the admin's actions. Under /internal,
/// so only with the server key (and Caddy doesn't let /internal in from outside on the VPS).
/// </summary>
public static class PanelEndpoints
{
    private static readonly DateTime Started = Process.GetCurrentProcess().StartTime.ToUniversalTime();

    public static void Map(RouteGroupBuilder internalGroup)
    {
        var g = internalGroup.MapGroup("/panel");
        g.MapGet("/status", Status);
        g.MapGet("/logs", (LiveLog live, long? after) => Results.Ok(live.Since(after ?? 0)));
        g.MapGet("/matches/{id:int}/log", MatchLog);
        g.MapPost("/matches/{id:int}/end", async (int id, MatchCoordinator matches, ILoggerFactory logs) =>
        {
            logs.CreateLogger("Panel").LogWarning("panel: ending match {Match}", id);
            return await matches.CancelAsync(id) ? Results.Ok() : Results.Conflict(new ErrorDto("A partida já tinha acabado."));
        });
        g.MapPost("/users/{id:int}/kick", (int id, AppDbContext db, SessionStore sessions, QueueService queue, RoomService rooms, ILoggerFactory logs) =>
            Kick(id, false, db, sessions, queue, rooms, logs));
        g.MapPost("/users/{id:int}/ban", (int id, AppDbContext db, SessionStore sessions, QueueService queue, RoomService rooms, ILoggerFactory logs) =>
            Kick(id, true, db, sessions, queue, rooms, logs));
        g.MapPost("/users/{id:int}/unban", async (int id, AppDbContext db, ILoggerFactory logs) =>
        {
            var u = await db.Users.FindAsync(id);
            if (u == null) return Results.NotFound(new ErrorDto("Jogador não encontrado."));
            u.IsBanned = false;
            await db.SaveChangesAsync();
            logs.CreateLogger("Panel").LogWarning("panel: {User} unbanned", u.Username);
            return Results.Ok();
        });
        g.MapPost("/backup", async (BackupService backup) =>
            await backup.RunAsync() is { } file ? Results.Ok(new { file }) : Results.Conflict(new ErrorDto("Backup automático só com SQLite.")));
    }

    private static async Task<IResult> Status(AppDbContext db, SessionStore sessions, QueueService queue, RoomService rooms,
        IMatchServerLauncher launcher, MachineStats machine, PeakTracker peak, BackupService backup, LiveLog live)
    {
        var now = DateTime.UtcNow;
        var active = sessions.Active();
        var roomList = rooms.Snapshot();
        var queueList = queue.Snapshot();
        var ids = active.Select(a => a.UserId).ToList();
        var names = await db.Users.Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Username);
        var roomOf = roomList.SelectMany(r => r.Members.Select(m => (m.Id, r))).GroupBy(x => x.Id).ToDictionary(x => x.Key, x => x.First().r);
        var queued = queueList.ToDictionary(q => q.Id);
        var online = active.Select(a =>
        {
            string state = "menu";
            string? room = null;
            if (roomOf.TryGetValue(a.UserId, out var r))
            {
                room = $"{r.Code} {r.Name}";
                state = r.Status == "playing" ? (r.Training ? "treino" : "partida") : r.Status == "starting" ? "iniciando" : "sala";
            }
            else if (queued.TryGetValue(a.UserId, out var q)) state = q.State == "waiting" ? "fila" : "fila: " + q.State;
            return new PanelOnlineDto(a.UserId, names.GetValueOrDefault(a.UserId) ?? $"#{a.UserId}", state, room, (int)(now - a.LastSeen).TotalSeconds);
        }).OrderBy(o => o.Username, StringComparer.OrdinalIgnoreCase).ToList();

        var localMidnight = DateTime.Now.Date.ToUniversalTime();
        int matchesToday = await db.Matches.CountAsync(m => m.StartedAt >= localMidnight);
        var (cpu, memTotal, memUsed) = machine.Sample();
        return Results.Ok(new PanelStatusDto(now, (long)(now - Started).TotalSeconds, cpu, memTotal, memUsed,
            Math.Max(peak.Today, online.Count), matchesToday, backup.Last, online, queueList, roomList, launcher.Running(), live.Last));
    }

    private static async Task<IResult> Kick(int id, bool ban, AppDbContext db, SessionStore sessions, QueueService queue, RoomService rooms, ILoggerFactory logs)
    {
        var u = await db.Users.FindAsync(id);
        if (u == null) return Results.NotFound(new ErrorDto("Jogador não encontrado."));
        if (ban) u.IsBanned = true;
        u.SessionId = null;
        await db.SaveChangesAsync();
        sessions.Kick(id);
        queue.Leave(id);
        if (rooms.RoomOf(id) is { } code) rooms.Leave(code, id);
        logs.CreateLogger("Panel").LogWarning(ban ? "panel: {User} banned and disconnected" : "panel: {User} disconnected", u.Username);
        return Results.Ok();
    }

    private static IResult MatchLog(int id, IMatchServerLauncher launcher, int? lines)
    {
        string? path = launcher.ModLogOf(id);
        if (path == null || !File.Exists(path)) return Results.NotFound(new ErrorDto("Essa partida não está rodando."));
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(fs);
        var all = new List<string>();
        while (reader.ReadLine() is { } l) all.Add(l);
        return Results.Ok(all.TakeLast(Math.Clamp(lines ?? 300, 1, 5000)).ToList());
    }
}
