using HmmReborn.Api.Domain;

namespace HmmReborn.Api.Game;

/// <summary>
/// Who abandons a queue match with other people in it (left and didn't come back in the server's 90 s) may not join the
/// queue for a while: 5 min the first time, then 15, 30 and 60 min. The count is forgotten a day after the last one.
/// Matches against bots only, training and custom rooms don't count.
/// </summary>
public static class LeaverPenalty
{
    private static readonly TimeSpan[] Steps =
        { TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(60) };
    private static readonly TimeSpan Forget = TimeSpan.FromHours(24);

    /// <summary>Records one abandon and returns how long the queue is blocked.</summary>
    public static TimeSpan Apply(User u, DateTime now)
    {
        if (u.LastLeaveAt == null || now - u.LastLeaveAt.Value > Forget) u.Leaves = 0;
        u.Leaves++;
        u.LastLeaveAt = now;
        var ban = Steps[Math.Min(u.Leaves, Steps.Length) - 1];
        u.QueueBanUntil = now + ban;
        return ban;
    }

    /// <summary>Minutes left of the player's block (rounded up), or 0.</summary>
    public static int MinutesLeft(DateTime? until, DateTime now) =>
        until is { } t && t > now ? (int)Math.Ceiling((t - now).TotalMinutes) : 0;
}
