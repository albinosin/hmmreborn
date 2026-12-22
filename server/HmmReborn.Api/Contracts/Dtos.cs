namespace HmmReborn.Api.Contracts;

// ---- auth ----
/// <summary>Web: from the site (not a game session). Email: optional, for account recovery later.</summary>
public record RegisterRequest(string Username, string Password, string? Email = null, bool Web = false);
public record LoginRequest(string Username, string Password, bool Web = false);
public record AuthResponse(string Token, DateTime ExpiresAt, ProfileDto User);

// ---- profile ----
public record ProfileDto(int Id, string Username, string Role, DateTime CreatedAt, string? FavoriteCar,
    int MatchesPlayed, int Wins, int Losses, int Xp, int Level, int Fame, int Hc);
public record UpdateProfileRequest(string? FavoriteCar);
public record LeaderboardEntry(int Rank, string Username, int Wins, int Losses, int MatchesPlayed, int Level);
public record MatchHistoryEntry(int MatchId, DateTime StartedAt, DateTime? EndedAt, int Arena, string Team,
    string? Car, string? WinnerTeam, string Result);

// ---- rooms ----
public record CreateRoomRequest(string Name, string? Password, int? Arena, int? ScoreToWin, bool? IsPrivate, bool? InGame = null);
public record JoinRoomRequest(string? Password, bool? InGame = null);
/// <summary>Host moves players between teams (blue, red, spec) at once, e.g. a swap. Anyone may move only themselves.</summary>
public record TeamMove(int UserId, string Team);
public record SetTeamsRequest(List<TeamMove> Moves);
public record UpdateMemberRequest(string? Team, string? Car, string? Skin, bool? Ready);
public record UpdateRoomRequest(string? Name, int? Arena, int? ScoreToWin, int? BlueBots, int? RedBots, string? BotDifficulty);
public record KickRequest(int UserId);

/// <summary>InGame: joined from the game's own "Partida Customizada" screen, the game connects by itself (not the launcher).</summary>
public record RoomMemberDto(int UserId, string Username, string Team, string? Car, string? Skin, bool Ready, bool IsHost, bool InGame = false);
public record RoomSummaryDto(string Code, string Name, string HostUsername, int Players, int MaxPlayers,
    bool HasPassword, int Arena, string Status);
public record RoomDto(string Code, string Name, int HostUserId, bool HasPassword, bool IsPrivate, int Arena, int ScoreToWin,
    int BlueBots, int RedBots, string BotDifficulty, string Status, int Revision, List<RoomMemberDto> Members,
    GameConnection? Connection, bool Training = false);
/// <summary>
/// Where the launcher points the game: HMM.exe ... --reborn-team=Team [Server] IP=Host Port=Port. Before starting the
/// game, the launcher sends "AHKNOCK1 &lt;Ticket&gt;" in a UDP packet to Host:Port so the gatekeeper lets its IP through.
/// </summary>
public record GameConnection(int MatchId, string Host, int Port, string Ticket, string Team, int ScoreToWin);

// ---- challenges ----
public record CreateChallengeRequest(string ToUsername, string? Message);
public record ChallengeDto(int Id, string From, string To, string? Message, string Status, DateTime CreatedAt,
    DateTime ExpiresAt, string? RoomCode);

// ---- internal (match server / orchestrator) ----
public record MatchResultRequest(string? WinnerTeam, List<MatchPlayerResult>? Players);
/// <summary>A player's numbers for one match. UserId, or Username when it comes from the server log.</summary>
public record MatchPlayerResult(int UserId, int? Kills, int? Deaths, int? Deliveries, int? Damage = null, int? Repair = null,
    int? Distance = null, int? Boosts = null, int? Tackled = null, int? Dropped = null, string? Car = null, string? Username = null,
    string? Missions = null, bool Left = false);
public record AllowedPlayersDto(int MatchId, int Port, List<AllowedPlayer> Players);
public record AllowedPlayer(int UserId, string Username, string? Ip, string Team, List<string> KnockedIps);

// ---- store (test money) ----
public record StoreDto(int Fame, int Hc, int SkinPriceFame, int SkinPriceHc, List<string> Owned, bool DevGrants,
    int ItemPriceFame, int ItemPriceHc, List<string> Equipped,
    int PassXp, bool PassPremium, List<int> PassFreeClaimed, List<int> PassPremiumClaimed,
    DateTime SeasonStart, DateTime SeasonEnd, List<MissionDto> Missions, List<MissionDoneDto> MissionsCompleted);
/// <summary>An active Metal Pass mission: index in the game's mission list, progress of each objective, seen in the pass screen.</summary>
public record MissionDto(int Index, List<float> Values, bool Seen);
public record MissionDoneDto(int Index, int Objective);
/// <summary>Metal Pass premium, paid like any item (fame or hc).</summary>
/// <summary>Training from the game's menu: arena (the game's index), the car and skin to drive, bot difficulty.</summary>
public record TrainingRequest(int Arena, string? Car, string? Skin, string? Difficulty);
/// <summary>Where the game connects (knock the gatekeeper with the ticket first).</summary>
public record TrainingDto(int MatchId, string Host, int Port, string Ticket, string Team, string? Car, string Skin);
/// <summary>Casual queue: the car and skin to drive.</summary>
public record QueueJoinRequest(string? Car, string? Skin);
/// <summary>State: none, waiting, starting, match (connect with Match) or error. BotsInSeconds: until bots fill the match.</summary>
/// <param name="Accepted">While State is "found": ids of the players who accepted (the window's green skulls).</param>
public record QueueDto(string State, int Players, int WaitedSeconds, int BotsInSeconds, TrainingDto? Match, string? Error, int Humans = 0,
    List<string>? Accepted = null, int AcceptSeconds = 0, int AcceptLeft = 0);
public record PassPremiumRequest(string? Currency);
/// <summary>Bought levels: <paramref name="Levels"/> × the item price; the game says the XP of the level reached.</summary>
public record PassLevelsRequest(int Levels, int Xp, string? Currency);
/// <summary>A level's free or premium reward, as the game's level table describes it (Fame, HC, items).</summary>
public record PassClaimRequest(int Level, bool Premium, int Fame, int Hc, List<string>? Items);
/// <summary>Garage: wear <paramref name="Item"/> (a game item type id) in <paramref name="Slot"/>; empty item = take it off.</summary>
public record EquipRequest(int Slot, string? Item);
public record BuyRequest(string? Item, string? Currency);
public record GrantRequest(string? Username, int Fame, int Hc);

public record ErrorDto(string Error);

public record CarProfileDto(int Car, int Matches, int Victories, int Defeats, int Kills, int Deaths, int Damage, int Repair,
    int Distance, int Boosts, int Tackled, int Dropped, int Delivered, int MatchesWithStats);
public record GameProfileDto(CarProfileDto[] Cars);

/// <summary>A Cash pack of the store "Pacotes" tab; Image = the game's card art (bg_cash_01..06), Price 0 = no price shown.</summary>
public record CashPackDto(int Amount, int Bonus, decimal Price, decimal BasePrice, string? Image);
public record CashPacksDto(string Url, string Currency, List<CashPackDto> Packs);

/// <summary>A main-menu banner: image (full URL or a path of this API) and the link a click opens.</summary>
public record BannerDto(string Image, string Link);
public record BannersDto(List<BannerDto> Banners);

// ---- friends (the game's social panel, through the mod) ----
public record FriendDto(int Id, string Username, bool Online);
public record FriendsDto(int Me, List<FriendDto> Friends);
/// <summary>State: "can-invite", "invited" (I sent), "invited-me" (they sent), "friend". InviteId: the invite between us, 0 = none.</summary>
public record PlayerFoundDto(int Id, string Username, string State, int InviteId, bool Online);
public record PlayerSearchDto(List<PlayerFoundDto> Players);
public record InviteDto(int Id, int FromId, string FromName, int ToId, string ToName, DateTime CreatedAt);
public record InvitesDto(int Me, List<InviteDto> Invites);
public record SendInviteRequest(int ToUserId);
/// <summary>Status: "invited", or "friends" when they had already invited me (accepted).</summary>
public record SendInviteResult(string Status, int InviteId);

/// <summary>Ranking screen: Position is global; Division 0-2 (Bronze, Prata, Ouro), Subdivision 0-4.</summary>
public record RankingEntryDto(int Id, string Username, int Position, int Score, int Division, int Subdivision, int Level);
public record RankingDto(int Me, List<RankingEntryDto> Players);

/// <summary>Ranqueada: season dates and queue periods, all UTC ISO-8601.</summary>
public record RankedPeriodDto(string Open, string Close);
public record RankedConfigDto(long SeasonId, string SeasonStart, string SeasonEnd, bool QueueEnabled, List<RankedPeriodDto> Periods);

// ---- the game's group (GroupEndpoints) ----
public record GroupMemberDto(int Id, string Username);
/// <summary>A group: its id (the game's Guid), owner and members, and who was invited and hasn't answered.</summary>
public record GroupDto(string Id, int OwnerId, List<GroupMemberDto> Members, List<GroupMemberDto> Invited);
/// <summary>An invite the player got. Bag: what the inviting game attached (its crossplay data).</summary>
public record GroupInviteDto(string GroupId, int FromId, string FromName, string Bag, int SecondsLeft);
/// <summary>Queue: the owner's queue state (waiting, found, starting, match...) so the members follow; null = not queued.</summary>
public record GroupStateDto(int Me, GroupDto? Group, List<GroupInviteDto> Invites, string? Queue);
public record GroupInviteRequest(string? GroupId, int UserId, string? Bag, int? Milliseconds);
public record GroupUserRequest(int UserId);

// ---- server panel (PanelEndpoints) ----
public record PanelOnlineDto(int Id, string Username, string State, string? Room, int IdleSeconds);
public record PanelQueueDto(int Id, string Username, string State, int WaitedSeconds, int? PartyOwner, int Mmr);
public record PanelMemberDto(int Id, string Username, string Team, bool Ready);
public record PanelRoomDto(string Code, string Name, string Host, string Status, int Arena, bool Training, bool Private,
    int? MatchId, int? Port, DateTime CreatedAt, List<PanelMemberDto> Members);
public record PanelServerDto(int MatchId, int Pid, int Port, int PublicPort, DateTime StartedAt, double Cpu, long MemoryMb);
public record PanelStatusDto(DateTime Time, long UptimeSeconds, double Cpu, long MemTotalMb, long MemUsedMb, int PeakToday,
    int MatchesToday, string? LastBackup, List<PanelOnlineDto> Online, List<PanelQueueDto> Queue, List<PanelRoomDto> Rooms,
    List<PanelServerDto> Servers, long LastLog);

// ---- reports (ReportEndpoints) ----
/// <summary>From the game's report window: who (their name in the match), the ReportMotive flags, text, match time.</summary>
public record ReportRequest(string? Target, int Motives, string? Text, int MatchSeconds);
public record ReportDto(int Id, DateTime CreatedAt, string Reporter, string Target, int? MatchId, List<string> Motives, string Text, int MatchSeconds);
/// <summary>A reported player: reports in the last 30 days, by how many different players, and the last one.</summary>
public record ReportedPlayerDto(int Id, string Username, bool Banned, int Reports, int Reporters, DateTime Last);
public record ReportsDto(List<ReportedPlayerDto> MostReported, List<ReportDto> Latest);
