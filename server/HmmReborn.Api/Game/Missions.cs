using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using HmmReborn.Api.Contracts;
using HmmReborn.Api.Data;
using HmmReborn.Api.Domain;
using HmmReborn.Api.Endpoints;
using Microsoft.EntityFrameworkCore;

namespace HmmReborn.Api.Game;

public record MissionObjectiveDef(string Kind, int Target, string Item, int Role, string Text);
/// <summary>A game mission: unlocks Day days after the season starts, gives Xp of Metal Pass when done.</summary>
public record MissionDef(string Name, bool Premium, int Day, int Xp, float Victory, List<MissionObjectiveDef> Objectives);
/// <summary>The game's mission list and how many free / premium missions a player can have at once.</summary>
public record MissionTableData(int Season, int Free, int Premium, List<MissionDef> Missions);

/// <summary>
/// The game's Metal Pass missions. The match server's mod logs them ("MISSION TABLE: {...}", see game/mod/MissionTable.cs);
/// the launcher hands that line here and it's kept in missions.json next to the API (a copy ships with it).
/// </summary>
public partial class MissionTable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly string _file;
    private readonly ILogger<MissionTable> _log;
    private volatile MissionTableData? _data;

    /// <summary>The singleton (for the store state, built in many endpoints).</summary>
    public static MissionTable? Current { get; private set; }

    public MissionTable(IConfiguration cfg, ILogger<MissionTable> log)
    {
        _log = log;
        Current = this;
        _file = cfg["Store:MissionTableFile"] is { Length: > 0 } f ? f : Path.Combine(AppContext.BaseDirectory, "missions.json");
        try
        {
            if (File.Exists(_file) && Parse(File.ReadAllText(_file)) is { Missions.Count: > 0 } d) _data = d;
        }
        catch (Exception e) { log.LogWarning("missions.json unreadable: {Error}", e.Message); }
        if (_data == null) log.LogWarning("No mission table yet: Metal Pass missions are off until a match server logs it");
    }

    public MissionTableData? Data => _data;

    [GeneratedRegex(@"MISSION TABLE: (\{.*\})\s*$")]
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
            if (json == null || Parse(json) is not { Missions.Count: > 0 } data) return;
            string text = JsonSerializer.Serialize(data, Json);
            if (_data != null && JsonSerializer.Serialize(_data, Json) == text) return;
            _data = data;
            File.WriteAllText(_file, text);
            _log.LogInformation("Mission table updated: {Count} missions", data.Missions.Count);
        }
        catch (Exception e) { _log.LogWarning("Mission table from {Path}: {Error}", path, e.Message); }
    }

    private static MissionTableData? Parse(string json) => JsonSerializer.Deserialize<MissionTableData>(json, Json);
}

/// <summary>
/// Metal Pass missions of each player, as the official servers ran them: a mission unlocks on its day of the season and
/// waits in a queue; up to Free free missions (and Premium premium ones, with the premium pass) are active at once; the
/// match server measures them with the game's own mission validator (game/mod/Missions.cs) and a finished mission gives
/// its Metal Pass XP and frees the slot for the next one in the queue.
/// </summary>
public static class Missions
{
    public static DateTime SeasonStart(ShopOptions o) => DateTime.SpecifyKind(o.SeasonStart, DateTimeKind.Utc);

    public static DateTime SeasonEnd(ShopOptions o, MissionTableData? t)
    {
        int days = o.SeasonDays > 0 ? o.SeasonDays : (t == null || t.Missions.Count == 0 ? 70 : t.Missions.Max(m => m.Day) + 7);
        return SeasonStart(o).AddDays(days);
    }

    private static bool Unlocked(MissionDef m, ShopOptions o, DateTime now) => SeasonStart(o).AddDays(m.Day) <= now;

    public static List<float> Values(string s) =>
        s.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(v => float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out float f) ? f : 0f).ToList();

    private static string Join(IEnumerable<float> v) => string.Join(",", v.Select(f => f.ToString("0.###", CultureInfo.InvariantCulture)));

    /// <summary>Fills the free (and, with premium, premium) slots with unlocked missions from the queue, in the game's order.</summary>
    public static async Task RefillAsync(AppDbContext db, int userId, bool premium, MissionTableData? t, ShopOptions o)
    {
        if (t == null) return;
        DateTime now = DateTime.UtcNow;
        if (now >= SeasonEnd(o, t)) return;
        var mine = await db.UserMissions.Where(x => x.UserId == userId && x.Season == t.Season).ToListAsync();
        var taken = mine.Select(x => x.Index).ToHashSet();
        foreach (bool prem in premium ? new[] { false, true } : new[] { false })
        {
            int slots = prem ? t.Premium : t.Free;
            int active = mine.Count(x => x.CompletedAt == null && x.Index < t.Missions.Count && t.Missions[x.Index].Premium == prem);
            for (int i = 0; i < t.Missions.Count && active < slots; i++)
            {
                var m = t.Missions[i];
                if (m.Premium != prem || taken.Contains(i) || !Unlocked(m, o, now)) continue;
                db.UserMissions.Add(new UserMission { UserId = userId, Season = t.Season, Index = i, Values = Join(m.Objectives.Select(_ => 0f)) });
                taken.Add(i);
                active++;
            }
        }
        await db.SaveChangesAsync();
    }

    public static async Task<(List<MissionDto> Active, List<MissionDoneDto> Done)> StateAsync(AppDbContext db, int userId, MissionTableData? t)
    {
        if (t == null) return (new(), new());
        var mine = await db.UserMissions.AsNoTracking().Where(x => x.UserId == userId && x.Season == t.Season).OrderBy(x => x.Index).ToListAsync();
        return (mine.Where(x => x.CompletedAt == null).Select(x => new MissionDto(x.Index, Values(x.Values), x.Seen)).ToList(),
                mine.Where(x => x.CompletedAt != null).Select(x => new MissionDoneDto(x.Index, x.ObjectiveCompleted)).ToList());
    }

    /// <summary>For the match server: "index:v0,v1;index:v0" of the player's active missions ("" = none).</summary>
    public static async Task<string> ForServerAsync(AppDbContext db, int userId, MissionTableData? t)
    {
        if (t == null) return "";
        var active = await db.UserMissions.AsNoTracking().Where(x => x.UserId == userId && x.Season == t.Season && x.CompletedAt == null)
            .OrderBy(x => x.Index).ToListAsync();
        return string.Join(";", active.Select(x => x.Index + ":" + x.Values));
    }

    /// <summary>
    /// After a match: the mod's "MISSION PROGRESS" for this player ("active=i:v,v;i:v completed=i/objective;i/objective").
    /// Updates the progress, completes missions (their XP goes to the pass) and refills the slots.
    /// </summary>
    public static async Task ApplyAsync(AppDbContext db, int userId, string? report, MissionTableData? t, ShopOptions o)
    {
        if (t == null || string.IsNullOrWhiteSpace(report)) return;
        var mine = await db.UserMissions.Where(x => x.UserId == userId && x.Season == t.Season && x.CompletedAt == null).ToListAsync();
        var byIndex = mine.ToDictionary(x => x.Index);
        var parts = report.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
            .ToDictionary(p => p[0], p => p[1]);
        if (parts.TryGetValue("active", out var active))
            foreach (var entry in active.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = entry.Split(':', 2);
                if (kv.Length != 2 || !int.TryParse(kv[0], out int i) || !byIndex.TryGetValue(i, out var um) || i >= t.Missions.Count) continue;
                var values = Values(kv[1]);
                int n = t.Missions[i].Objectives.Count;
                // Never backwards, never past the targets.
                var old = Values(um.Values);
                um.Values = Join(Enumerable.Range(0, n).Select(j =>
                    Math.Min(Math.Max(j < values.Count ? values[j] : 0f, j < old.Count ? old[j] : 0f), t.Missions[i].Objectives[j].Target)));
            }
        bool premium = (await db.PassProgress.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == userId))?.Premium ?? false;
        if (parts.TryGetValue("completed", out var completed))
            foreach (var entry in completed.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = entry.Split('/', 2);
                if (!int.TryParse(kv[0], out int i) || !byIndex.TryGetValue(i, out var um) || um.CompletedAt != null || i >= t.Missions.Count) continue;
                um.CompletedAt = DateTime.UtcNow;
                um.ObjectiveCompleted = kv.Length == 2 && int.TryParse(kv[1], out int obj) ? obj : 0;
                await StoreEndpoints.AddPassXp(db, userId, Math.Max(0, t.Missions[i].Xp));
            }
        await db.SaveChangesAsync();
        await RefillAsync(db, userId, premium, t, o);
    }

    public static async Task MarkSeenAsync(AppDbContext db, int userId, MissionTableData? t)
    {
        if (t == null) return;
        await db.UserMissions.Where(x => x.UserId == userId && x.Season == t.Season && x.CompletedAt == null && !x.Seen)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Seen, true));
    }
}
