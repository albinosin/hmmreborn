using HmmReborn.Api.Domain;
using HmmReborn.Api.Endpoints;
using HmmReborn.Api.Rooms;

namespace HmmReborn.Api.Game;

/// <summary>
/// Hidden skill rating (MMR), Elo style. It changes only in queue matches with people on both teams: the team's
/// strength is the average of its four seats (bots count as <see cref="Bot"/>), and each player wins or loses points by
/// how surprising the result was (beating a stronger team gives more). The first <see cref="Placement"/> matches move
/// it faster. Leaving counts as a defeat. The ranking and its divisions come from it (<see cref="Score"/>), and the
/// queue uses it to match similar players and balance the teams.
/// </summary>
public static class SkillRating
{
    public const int Start = 1000, Bot = 1000, Min = 100, Placement = 10;
    private const int KNew = 40, K = 24;

    public static int Of(int? mmr) => mmr ?? Start;

    /// <summary>The ranking score (0-2999: Bronze, Prata, Ouro) of a rating: 1000 is Bronze, ~1200 Prata, ~1700 Ouro.</summary>
    public static int Score(int? mmr) => Math.Clamp((Of(mmr) - 700) * 2, 0, RankingEndpoints.MaxScore);

    /// <summary>Expected result (0-1) of a team rated <paramref name="a"/> against one rated <paramref name="b"/>.</summary>
    public static double Expected(double a, double b) => 1.0 / (1.0 + Math.Pow(10, (b - a) / 400.0));

    /// <summary>A team's strength: its players' ratings plus bots in the empty seats, averaged.</summary>
    public static double TeamRating(IEnumerable<int> ratings)
    {
        var list = ratings.ToList();
        return (list.Sum() + Math.Max(0, Teams.TeamSize - list.Count) * (double)Bot) / Teams.TeamSize;
    }

    /// <summary>
    /// Updates the ratings after a match won by <paramref name="winner"/>. Players: user, team, left (a defeat).
    /// Returns false when the match doesn't count (no winner, or people on one team only).
    /// </summary>
    public static bool Apply(List<(User User, string Team, bool Left)> players, string? winner, ILogger log, int matchId)
    {
        if (winner is not (Teams.Blue or Teams.Red)) return false;
        var blue = players.Where(p => p.Team == Teams.Blue).ToList();
        var red = players.Where(p => p.Team == Teams.Red).ToList();
        if (blue.Count == 0 || red.Count == 0) return false;
        double rb = TeamRating(blue.Select(p => Of(p.User.Mmr))), rr = TeamRating(red.Select(p => Of(p.User.Mmr)));
        var changes = new List<string>();
        foreach (var p in players)
        {
            bool isBlue = p.Team == Teams.Blue;
            double expected = isBlue ? Expected(rb, rr) : Expected(rr, rb);
            double result = !p.Left && p.Team == winner ? 1 : 0;
            int k = p.User.MmrMatches < Placement ? KNew : K;
            int delta = (int)Math.Round(k * (result - expected));
            int before = Of(p.User.Mmr);
            p.User.Mmr = Math.Max(Min, before + delta);
            p.User.MmrMatches++;
            changes.Add($"{p.User.Username} {before}->{p.User.Mmr}");
        }
        log.LogInformation("match {Match}: rating blue {Blue:0} vs red {Red:0}, {Changes}", matchId, rb, rr, string.Join(", ", changes));
        return true;
    }
}
