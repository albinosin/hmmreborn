namespace HmmReborn.Api.Domain;

public class User
{
    public int Id { get; set; }
    public string Username { get; set; } = "";
    /// <summary>Username in upper case, for unique, case-insensitive lookups.</summary>
    public string UsernameNormalized { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string Role { get; set; } = Roles.Player;
    public bool IsBanned { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastLoginAt { get; set; }
    /// <summary>The current login: tokens carry it as "sid", and a new login replaces it (one session per account).</summary>
    public string? SessionId { get; set; }
    /// <summary>Optional, lower case; for account recovery. Never shown to other players.</summary>
    public string? Email { get; set; }

    // Profile and stats
    public string? FavoriteCar { get; set; }
    public int MatchesPlayed { get; set; }
    public int Wins { get; set; }
    public int Losses { get; set; }
    /// <summary>Queue matches abandoned recently (see Game/LeaverPenalty): each one blocks the queue longer.</summary>
    public int Leaves { get; set; }
    /// <summary>Hidden skill rating (Game/SkillRating); null = never rated (counts as the starting rating).</summary>
    public int? Mmr { get; set; }
    public int MmrMatches { get; set; }
    public DateTime? LastLeaveAt { get; set; }
    /// <summary>Until when the player may not join the queue (abandoned a match).</summary>
    public DateTime? QueueBanUntil { get; set; }
    public int Xp { get; set; }

    // Test economy (no real money anywhere): Fame is earned in matches, HC only by grants.
    public int Fame { get; set; }
    public int Hc { get; set; }
}

/// <summary>An item a player bought in the store: "carId:skinNumber" (skin) or "g:" + game item type id.</summary>
public class OwnedItem
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }
    public string ItemId { get; set; } = "";
    public string PaidCurrency { get; set; } = "";
    public int Price { get; set; }
    public DateTime AcquiredAt { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// What a player wears in a customization slot of the game (PlayerCustomizationSlot: sprays 1 and 21-24, match effects
/// 2-5, emotes 40-44, skin 59, portrait 60, avatar 61). ItemId is the game's item type id. Set from the game's garage.
/// </summary>
public class EquippedItem
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }
    public int Slot { get; set; }
    public string ItemId { get; set; } = "";
}

/// <summary>
/// Metal Pass (the game's battle pass): XP (matches and bought levels), premium, and the levels whose free / premium
/// reward was claimed ("0,3,4": indexes of the game's level list). The game's level table stays in the game.
/// </summary>
public class PassProgress
{
    public int UserId { get; set; }
    public int Xp { get; set; }
    public bool Premium { get; set; }
    public string FreeClaimed { get; set; } = "";
    public string PremiumClaimed { get; set; } = "";

    public static List<int> Levels(string s) =>
        s.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).Distinct().OrderBy(x => x).ToList();
}

/// <summary>
/// A Metal Pass mission a player took (Index = position in the game's mission list, see Game/MissionTable.cs). Active
/// while CompletedAt is null; Values = progress of each objective ("3,0.5"), as the game's mission validator keeps it.
/// </summary>
public class UserMission
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }
    public int Season { get; set; }
    public int Index { get; set; }
    public string Values { get; set; } = "";
    public bool Seen { get; set; }
    public DateTime StartedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }
    public int ObjectiveCompleted { get; set; } = -1;
}

public static class Roles
{
    public const string Player = "player";
    public const string Admin = "admin";
}

public enum MatchStatus { Starting, Playing, Finished, Aborted }

public class Match
{
    public int Id { get; set; }
    public string RoomCode { get; set; } = "";
    public int Arena { get; set; }
    public int Port { get; set; }
    public MatchStatus Status { get; set; } = MatchStatus.Starting;
    public DateTime StartedAt { get; set; } = DateTime.UtcNow;
    public DateTime? EndedAt { get; set; }
    /// <summary>"blue", "red" or null (no winner / aborted).</summary>
    public string? WinnerTeam { get; set; }
    public List<MatchPlayer> Players { get; set; } = new();
}

public class MatchPlayer
{
    public int Id { get; set; }
    public int MatchId { get; set; }
    public Match? Match { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }
    public string Team { get; set; } = "";
    public string? Car { get; set; }
    public int? Kills { get; set; }
    public int? Deaths { get; set; }
    public int? Deliveries { get; set; }
    // From the match server's "MATCH STATS" line (null on older matches or when the server crashed).
    public int? Damage { get; set; }
    public int? Repair { get; set; }
    public int? Distance { get; set; }
    public int? Boosts { get; set; }
    public int? Tackled { get; set; }
    public int? Dropped { get; set; }
}

public enum ChallengeStatus { Pending, Accepted, Declined, Cancelled, Expired }

public class Challenge
{
    public int Id { get; set; }
    public int FromUserId { get; set; }
    public User? FromUser { get; set; }
    public int ToUserId { get; set; }
    public User? ToUser { get; set; }
    public string? Message { get; set; }
    public ChallengeStatus Status { get; set; } = ChallengeStatus.Pending;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAt { get; set; }
    /// <summary>Room created when the challenge was accepted.</summary>
    public string? RoomCode { get; set; }
}

/// <summary>A friendship, stored both ways (one row per side), so "my friends" is a single lookup.</summary>
public class Friendship
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public int FriendId { get; set; }
    public User? Friend { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>A pending friend invite (deleted when accepted, declined or cancelled).</summary>
/// <summary>A player reported by another from the game's report window (Endpoints/ReportEndpoints).</summary>
public class PlayerReport
{
    public int Id { get; set; }
    public int ReporterId { get; set; }
    public User? Reporter { get; set; }
    public int TargetId { get; set; }
    public User? Target { get; set; }
    /// <summary>The match both played (the reporter's latest with the target).</summary>
    public int? MatchId { get; set; }
    /// <summary>The game's ReportMotive flags: 1 harassment, 2 offensive, 4 disrespect, 8 bad conduct, 16 inappropriate.</summary>
    public int Motives { get; set; }
    public string Text { get; set; } = "";
    /// <summary>Seconds into the match when it was sent.</summary>
    public int MatchSeconds { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class FriendInvite
{
    public int Id { get; set; }
    public int FromUserId { get; set; }
    public User? FromUser { get; set; }
    public int ToUserId { get; set; }
    public User? ToUser { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
