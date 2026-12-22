namespace HmmReborn.Api.Game;

public class GameOptions
{
    public const string Section = "Game";

    /// <summary>Address the launchers point the game at (domain or IP of the VPS), e.g. jogo.seudominio.com.</summary>
    public string PublicHost { get; set; } = "127.0.0.1";

    /// <summary>UDP ports for match servers: one match per port, so the range size is the number of simultaneous matches.</summary>
    public int PortRangeStart { get; set; } = 9700;
    public int PortRangeEnd { get; set; } = 9709;

    public int MaxRooms { get; set; } = 50;
    public TimeSpan LobbyTimeout { get; set; } = TimeSpan.FromSeconds(60);
    /// <summary>
    /// Members of a room whose match is running are never dropped for not polling (the game is in front; queue and
    /// training rooms have no polling launcher at all): the match end frees them. This is only a safety net for a match
    /// that never reported its end. It used to be 10 min and drop queue players mid-match: the room closed, the UDP
    /// gatekeeper stopped forwarding their packets and the game timed out.
    /// </summary>
    public TimeSpan MatchTimeout { get; set; } = TimeSpan.FromHours(3);

    /// <summary>Casual queue: arenas a match is drawn from (game indexes; default 2, 3, 4).</summary>
    public int[]? QueueArenas { get; set; }
    /// <summary>Arenas whose bot path graph is missing in this game build (bots stand still): no bots there. Default: none (the mod builds the missing graph, e.g. Sacrifice).</summary>
    public int[]? NoBotArenas { get; set; }
    public bool BotsAllowed(int arena) => !(NoBotArenas is { Length: > 0 } a ? a : DefaultNoBotArenas).Contains(arena);
    private static readonly int[] DefaultNoBotArenas = { };
    public const string NoBotsMessage = "Este mapa não tem caminho para bots nesta versão do jogo. Escolha outro mapa ou coloque jogadores nos dois times.";

    /// <summary>Casual queue: after the oldest player waited this long, the match starts with bots in the empty seats.</summary>
    public TimeSpan QueueBotFill { get; set; } = TimeSpan.FromSeconds(30);
    /// <summary>Casual queue: a player whose game stopped polling for this long leaves the queue.</summary>
    public TimeSpan QueueTimeout { get; set; } = TimeSpan.FromSeconds(20);
    /// <summary>Casual queue: time everyone has to accept the "Partida encontrada" window (the official game: 30 s).</summary>
    public TimeSpan QueueAcceptTime { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// "log": only logs the server command line (start it by hand; good for testing the API without the game).
    /// "process": starts HMM.exe headless from <see cref="InstanceDir"/> for every match.
    /// </summary>
    public string Launcher { get; set; } = "log";

    /// <summary>The patched game copy on the VPS, the folder with HMM.exe.</summary>
    public string InstanceDir { get; set; } = "";

    /// <summary>Seconds the match server stays up after the match ends (--reborn-end-quit).</summary>
    public int EndQuitSeconds { get; set; } = 30;
    /// <summary>Arena reactors (game/mod/ArenaReactors.cs): match servers get --reborn-reactors and the players' game
    /// learns it from GET /launcher. Off by default (prototype).</summary>
    public bool Reactors { get; set; }
    /// <summary>The 2017 in-match upgrade shop (game/mod/UpgradeShop.cs): match servers get --reborn-upgrades. Off by default.</summary>
    public bool Upgrades { get; set; }

    /// <summary>
    /// UDP gatekeeper: the API listens on the public game ports and forwards only packets from IPs that knocked with
    /// their match ticket. The match servers then listen on public port + <see cref="InternalPortOffset"/> (keep those
    /// ports closed in the firewall).
    /// </summary>
    public bool GatekeeperEnabled { get; set; } = true;
    public int InternalPortOffset { get; set; } = 100;
    public int GatekeeperIdleSeconds { get; set; } = 60;

    public int ServerPortFor(int publicPort) => GatekeeperEnabled ? publicPort + InternalPortOffset : publicPort;

    /// <summary>Key the match servers / orchestrator send in X-Server-Key to the /internal routes. Empty = routes disabled.</summary>
    public string ServerKey { get; set; } = "";
}
