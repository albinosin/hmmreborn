using System.Text.Json;
using System.Text.RegularExpressions;

namespace HmmReborn.Api.Game;

/// <summary>A store entry: Item in the API's format ("car:n" or "g:guid"), Kind (skin, spray, emote...), Listed = on sale in the original game.</summary>
public record CatalogItem(string Item, string Kind, bool Listed);

/// <summary>
/// What the store can sell: the cars, their skins and the game's cosmetics. The match server's mod logs it ("STORE CATALOG: [...]",
/// see game/mod/StoreCatalog.cs); the launcher hands that line here and it's kept in storecatalog.json (a copy ships with the API).
/// </summary>
public partial class StoreCatalog
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly string _file;
    private readonly ILogger<StoreCatalog> _log;
    private volatile Dictionary<string, CatalogItem> _items = new();

    public StoreCatalog(IConfiguration cfg, ILogger<StoreCatalog> log)
    {
        _log = log;
        _file = cfg["Store:CatalogFile"] is { Length: > 0 } f ? f : Path.Combine(AppContext.BaseDirectory, "storecatalog.json");
        try
        {
            if (File.Exists(_file) && Parse(File.ReadAllText(_file)) is { Count: > 0 } items) _items = items;
        }
        catch (Exception e) { log.LogWarning("storecatalog.json unreadable: {Error}", e.Message); }
        if (_items.Count == 0) log.LogWarning("No store catalog yet: game item purchases are refused until a match server logs it");
    }

    public bool Loaded => _items.Count > 0;

    /// <summary>True when the store sells the item (API format, lower case).</summary>
    public bool Sells(string item) => _items.ContainsKey(item);

    [GeneratedRegex(@"STORE CATALOG: (\[.*\])\s*$")]
    private static partial Regex CatalogLine();

    /// <summary>A match server log: takes the catalog from it when it has one (and keeps it if it changed).</summary>
    public void TakeFromLog(string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            string? line, json = null;
            while ((line = reader.ReadLine()) != null)
                if (CatalogLine().Match(line) is { Success: true } m) { json = m.Groups[1].Value; break; }
            if (json == null || Parse(json) is not { Count: > 0 } items) return;
            if (items.Count == _items.Count && items.All(kv => _items.TryGetValue(kv.Key, out var old) && old == kv.Value)) return;
            _items = items;
            File.WriteAllText(_file, JsonSerializer.Serialize(items.Values.OrderBy(i => i.Item, StringComparer.Ordinal), Json));
            _log.LogInformation("Store catalog updated: {Count} items", items.Count);
        }
        catch (Exception e) { _log.LogWarning("Store catalog from {Path}: {Error}", path, e.Message); }
    }

    private static Dictionary<string, CatalogItem>? Parse(string json) =>
        JsonSerializer.Deserialize<List<CatalogItem>>(json, Json)?
            .Where(i => !string.IsNullOrEmpty(i.Item))
            .Select(i => i with { Item = i.Item.Trim().ToLowerInvariant() })
            .GroupBy(i => i.Item).ToDictionary(g => g.Key, g => g.First());
}
