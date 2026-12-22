using System.Text.Json;
using System.Text.RegularExpressions;

namespace HmmReborn.Api.Game;

/// <summary>
/// The game items every player has for free (courtesy sprays, effects, portraits, avatars and the shipped emotes), so
/// equipping can be checked: an item must be free or owned. The match server's mod logs the list ("FREE ITEMS: [...]",
/// see game/mod/FreeItems.cs); the launcher hands that line here and it's kept in freeitems.json (a copy ships with the API).
/// </summary>
public partial class FreeItems
{
    private readonly string _file;
    private readonly ILogger<FreeItems> _log;
    private volatile HashSet<string> _items = new();

    public FreeItems(IConfiguration cfg, ILogger<FreeItems> log)
    {
        _log = log;
        _file = cfg["Store:FreeItemsFile"] is { Length: > 0 } f ? f : Path.Combine(AppContext.BaseDirectory, "freeitems.json");
        try
        {
            if (File.Exists(_file) && Parse(File.ReadAllText(_file)) is { Count: > 0 } items) _items = items;
        }
        catch (Exception e) { log.LogWarning("freeitems.json unreadable: {Error}", e.Message); }
        if (_items.Count == 0) log.LogWarning("No free item list yet: any item can be equipped until a match server logs it");
    }

    public bool Loaded => _items.Count > 0;

    /// <summary>True when the item (game Guid, "D" format, lower case) is free, or when the list isn't known yet.</summary>
    public bool IsFree(string item) => _items.Count == 0 || _items.Contains(item);

    [GeneratedRegex(@"FREE ITEMS: (\[.*\])\s*$")]
    private static partial Regex ListLine();

    /// <summary>A match server log: takes the list from it when it has one (and keeps it if it changed).</summary>
    public void TakeFromLog(string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            string? line, json = null;
            while ((line = reader.ReadLine()) != null)
                if (ListLine().Match(line) is { Success: true } m) { json = m.Groups[1].Value; break; }
            if (json == null || Parse(json) is not { Count: > 0 } items) return;
            if (items.SetEquals(_items)) return;
            _items = items;
            File.WriteAllText(_file, JsonSerializer.Serialize(items.OrderBy(i => i, StringComparer.Ordinal)));
            _log.LogInformation("Free item list updated: {Count} items", items.Count);
        }
        catch (Exception e) { _log.LogWarning("Free item list from {Path}: {Error}", path, e.Message); }
    }

    private static HashSet<string>? Parse(string json) =>
        JsonSerializer.Deserialize<List<string>>(json)?
            .Select(s => Guid.TryParse(s, out var g) ? g.ToString("D") : null).OfType<string>().ToHashSet();
}
