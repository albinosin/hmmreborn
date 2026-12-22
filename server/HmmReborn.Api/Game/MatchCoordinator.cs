using HmmReborn.Api.Contracts;
using HmmReborn.Api.Data;
using HmmReborn.Api.Domain;
using HmmReborn.Api.Endpoints;
using HmmReborn.Api.Rooms;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace HmmReborn.Api.Game;

/// <summary>Starts and ends matches: database rows, player stats, the match server and the room state.</summary>
public class MatchCoordinator(IServiceScopeFactory scopes, RoomService rooms, IMatchServerLauncher launcher,
    IOptions<GameOptions> game, IOptions<ShopOptions> store, MissionTable missions, ILogger<MatchCoordinator> log)
{
    public async Task<int> StartAsync(StartPlan plan)
    {
        int matchId;
        using (var scope = scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var match = new Match
            {
                RoomCode = plan.Code, Arena = plan.Arena, Port = plan.Port, Status = MatchStatus.Starting,
                Players = plan.Players.Select(m => new MatchPlayer { UserId = m.UserId, Team = m.Team, Car = m.Car }).ToList(),
            };
            db.Matches.Add(match);
            await db.SaveChangesAsync();
            matchId = match.Id;
        }

        try
        {
            await launcher.StartAsync(new MatchLaunch(matchId, plan, game.Value.ServerPortFor(plan.Port), await EquippedAsync(plan), await MissionsAsync(plan)));
        }
        catch (Exception e)
        {
            log.LogError(e, "match {Match} failed to start", matchId);
            await EndAsync(matchId, MatchStatus.Aborted, null, null);
            throw;
        }

        using (var scope = scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Matches.Where(m => m.Id == matchId).ExecuteUpdateAsync(s => s.SetProperty(m => m.Status, MatchStatus.Playing));
        }
        rooms.MarkPlaying(plan.Code, matchId);
        return matchId;
    }

    private async Task<Dictionary<string, string>> MissionsAsync(StartPlan plan)
    {
        var result = new Dictionary<string, string>();
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        foreach (var m in plan.Players.Where(m => Teams.IsPlaying(m.Team)))
            if (await Missions.ForServerAsync(db, m.UserId, missions.Data) is { Length: > 0 } s) result[m.Username] = s;
        return result;
    }

    private async Task<Dictionary<string, List<string>>> EquippedAsync(StartPlan plan)
    {
        var result = new Dictionary<string, List<string>>();
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        foreach (var m in plan.Players.Where(m => Teams.IsPlaying(m.Team)))
            result[m.Username] = await StoreEndpoints.EquippedOf(db, m.UserId);
        return result;
    }

    /// <summary>Result sent by the match server (future mod hook) or an admin.</summary>
    public Task<bool> ReportResultAsync(int matchId, MatchResultRequest req)
    {
        string? winner = req.WinnerTeam?.Trim().ToLowerInvariant();
        if (winner != null && !Teams.IsPlaying(winner)) winner = null;
        return EndAsync(matchId, MatchStatus.Finished, winner, req.Players);
    }

    /// <summary>The match server ended the match because every human left ("state=Abandoned"): a defeat for them,
    /// without the match's Fame and XP.</summary>
    public Task<bool> ReportAbandonedAsync(int matchId, MatchResultRequest req)
    {
        string? winner = req.WinnerTeam?.Trim().ToLowerInvariant();
        if (winner != null && !Teams.IsPlaying(winner)) winner = null;
        return EndAsync(matchId, MatchStatus.Finished, winner, req.Players, everyoneLeft: true);
    }

    /// <summary>The host ends the match from the lobby (e.g. the server hung, or "log" test mode).</summary>
    public async Task<bool> CancelAsync(int matchId)
    {
        bool ended = await EndAsync(matchId, MatchStatus.Aborted, null, null);
        launcher.Stop(matchId); // its exit then finds the match already ended: no-op
        return ended;
    }

    /// <summary>
    /// The only player left the match before its end (back to the menu): it counts as a defeat. The match ends with the
    /// other team as winner, with the car and numbers the server logged so far, and its server is stopped.
    /// </summary>
    public async Task<bool> AbandonAsync(int matchId, int userId)
    {
        string? team;
        using (var scope = scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            team = await db.MatchPlayers.Where(mp => mp.MatchId == matchId && mp.UserId == userId).Select(mp => mp.Team).FirstOrDefaultAsync();
        }
        if (team is not (Teams.Blue or Teams.Red)) return await CancelAsync(matchId);
        string winner = team == Teams.Blue ? Teams.Red : Teams.Blue;
        log.LogInformation("match {Match}: user {User} abandoned, counts as a defeat", matchId, userId);
        bool ended = await EndAsync(matchId, MatchStatus.Finished, winner, launcher.LiveStats(matchId), leaverId: userId);
        launcher.Stop(matchId);
        return ended;
    }

    /// <summary>The server process ended. If no result came before, the match ends without a winner and gives nothing
    /// (otherwise starting a match and closing it would earn Fame and XP without playing).</summary>
    public Task<bool> ServerExitedAsync(int matchId, bool failedToStart) =>
        EndAsync(matchId, failedToStart ? MatchStatus.Aborted : MatchStatus.Finished, null, null, rewards: false);

    /// <param name="rewards">False: the match is recorded but nobody's stats, Fame or XP change.</param>
    /// <param name="leaverId">The player who abandoned: the defeat counts, without the match's Fame and XP.</param>
    private async Task<bool> EndAsync(int matchId, MatchStatus status, string? winner, List<MatchPlayerResult>? results,
        bool rewards = true, int? leaverId = null, bool everyoneLeft = false)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var match = await db.Matches.Include(m => m.Players).ThenInclude(p => p.User).FirstOrDefaultAsync(m => m.Id == matchId);
            if (match == null || match.Status is MatchStatus.Finished or MatchStatus.Aborted) return false; // already ended

            match.Status = status;
            match.EndedAt = DateTime.UtcNow;
            match.WinnerTeam = status == MatchStatus.Finished ? winner : null;

            // Abandons count against the queue only in queue matches with other people in them.
            bool penalize = match.Players.Count(x => x.User != null) >= 2
                && rooms.NameOf(match.RoomCode)?.StartsWith(QueueService.RoomPrefix) == true;
            var rated = new List<(User User, string Team, bool Left)>();
            if (status == MatchStatus.Finished && rewards)
            {
                foreach (var p in match.Players)
                {
                    var r = results?.FirstOrDefault(x => x.UserId != 0 ? x.UserId == p.UserId
                        : p.User != null && string.Equals(x.Username, p.User.Username, StringComparison.OrdinalIgnoreCase));
                    if (r != null)
                    {
                        p.Kills = r.Kills; p.Deaths = r.Deaths; p.Deliveries = r.Deliveries;
                        p.Damage = r.Damage; p.Repair = r.Repair; p.Distance = r.Distance;
                        p.Boosts = r.Boosts; p.Tackled = r.Tackled; p.Dropped = r.Dropped;
                        if (r.Car != null) p.Car = r.Car; // the car actually driven (the match may swap cars)
                    }
                    if (p.User == null) continue;
                    p.User.MatchesPlayed++;
                    bool left = everyoneLeft || p.UserId == leaverId || r?.Left == true;
                    if (penalize && Teams.IsPlaying(p.Team)) rated.Add((p.User, p.Team, left));
                    if (left)
                    {
                        if (winner != null && p.Team != winner) p.User.Losses++;
                        if (penalize)
                        {
                            var ban = LeaverPenalty.Apply(p.User, DateTime.UtcNow);
                            log.LogInformation("match {Match}: {User} abandoned (#{N} today), queue blocked for {Min} min",
                                matchId, p.User.Username, p.User.Leaves, (int)ban.TotalMinutes);
                        }
                        continue;
                    }
                    p.User.Xp += ProfileEndpoints.XpPerMatch;
                    p.User.Fame += store.Value.FamePerMatch;
                    bool won = winner != null && p.Team == winner;
                    await StoreEndpoints.AddPassXp(db, p.UserId, store.Value.PassXpPerMatch + (won ? store.Value.PassXpPerWin : 0));
                    await Missions.ApplyAsync(db, p.UserId, r?.Missions, missions.Data, store.Value);
                    if (winner == null) continue;
                    if (won) { p.User.Wins++; p.User.Xp += ProfileEndpoints.XpPerWin; p.User.Fame += store.Value.FamePerWin; }
                    else p.User.Losses++;
                }
            }
            if (rated.Count > 0) SkillRating.Apply(rated, match.WinnerTeam, log, matchId);
            await db.SaveChangesAsync();
            rooms.FreePort(match.Port);
            if (rooms.RoomOfMatch(matchId) is { } code) rooms.BackToLobby(code);
            log.LogInformation("match {Match} ended: {Status}, winner {Winner}", matchId, status, winner ?? "-");
            return true;
        }
        catch (Exception e)
        {
            log.LogError(e, "could not end match {Match}", matchId);
            return false;
        }
    }
}
