using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace HmmReborn.Api.Game;

/// <summary>A Metal Pass reward as the game defines it: Kind is the game's RewardKind name, Arg its argument.</summary>
public record PassReward(string Kind, string Arg)
{
    [JsonIgnore] public int Fame => Kind == "SoftCurrency" && int.TryParse(Arg, out int n) ? Math.Max(0, n) : 0;
    [JsonIgnore] public int Hc => Kind == "HardCurrency" && int.TryParse(Arg, out int n) ? Math.Max(0, n) : 0;
    /// <summary>Item type id (game Guid, "D" format) for item and skin rewards, else null.</summary>
    [JsonIgnore] public string? Item => (Kind == "ItemType" || Kind == "SkinPurchasePermission") && Guid.TryParse(Arg, out var g) ? g.ToString("D") : null;
}

/// <summary>Total XP to reach the level, and its two rewards.</summary>
public record PassLevel(int Xp, PassReward Free, PassReward Premium);

/// <summary>
/// The game's Metal Pass level table, so the API decides rewards and level purchases instead of trusting the game client.
/// The match server's mod logs it ("PASS TABLE: [...]", see game/mod/PassTable.cs); the launcher hands that line here and
/// it's kept in battlepass.json next to the API (a copy ships with it).
/// </summary>
public partial class PassTable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly string _file;
    private readonly ILogger<PassTable> _log;
    private volatile IReadOnlyList<PassLevel> _levels = Array.Empty<PassLevel>();

    public PassTable(IConfiguration cfg, ILogger<PassTable> log)
    {
        _log = log;
        _file = cfg["Store:PassTableFile"] is { Length: > 0 } f ? f : Path.Combine(AppContext.BaseDirectory, "battlepass.json");
        try
        {
            if (File.Exists(_file) && Parse(File.ReadAllText(_file)) is { Count: > 0 } levels) _levels = levels;
        }
        catch (Exception e) { log.LogWarning("battlepass.json unreadable: {Error}", e.Message); }
        if (_levels.Count == 0) log.LogWarning("No Metal Pass table yet: pass claims and level purchases are refused until a match server logs it");
    }

    public IReadOnlyList<PassLevel> Levels => _levels;
    public bool Loaded => _levels.Count > 0;

    /// <summary>The level a total XP reaches (0 = none yet).</summary>
    public int LevelFor(int xp)
    {
        var levels = _levels;
        int level = 0;
        for (int i = 0; i < levels.Count; i++) if (levels[i].Xp <= xp) level = i;
        return level;
    }

    [GeneratedRegex(@"PASS TABLE: (\[.*\])\s*$")]
    private static partial Regex TableLine();

    /// <summary>A match server log: takes the table from it when it has one (and keeps it if it changed).</summary>
    public void TakeFromLog(string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            string? line, json = null;
            while ((line = reader.ReadLine()) != null)
                if (TableLine().Match(line) is { Success: true } m) { json = m.Groups[1].Value; break; }
            if (json == null || Parse(json) is not { Count: > 0 } levels) return;
            if (levels.SequenceEqual(_levels)) return;
            _levels = levels;
            File.WriteAllText(_file, JsonSerializer.Serialize(levels, Json));
            _log.LogInformation("Metal Pass table updated: {Count} levels", levels.Count);
        }
        catch (Exception e) { _log.LogWarning("Metal Pass table from {Path}: {Error}", path, e.Message); }
    }

    private static List<PassLevel>? Parse(string json) => JsonSerializer.Deserialize<List<PassLevel>>(json, Json);
}
