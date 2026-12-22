using System.Security.Claims;
using System.Text.RegularExpressions;
using HmmReborn.Api.Auth;
using HmmReborn.Api.Contracts;
using HmmReborn.Api.Data;
using HmmReborn.Api.Domain;
using HmmReborn.Api.Game;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace HmmReborn.Api.Endpoints;

/// <summary>
/// Test economy: Fame (earned in matches) and HC, both fake money with no real purchase anywhere.
/// Items: skins are "carId:skinNumber" as in game/kit/skins.txt (skin 0, the original, is always owned); any other game
/// item (emotes, sprays, portraits...) is "g:" + the game's item type id, sold from the game's own store (the mod).
/// </summary>
public class ShopOptions
{
    public const string Section = "Store";
    public int StartingFame { get; set; } = 1000;
    public int StartingHc { get; set; } = 0;
    public int SkinPriceFame { get; set; } = 1500;
    public int SkinPriceHc { get; set; } = 300;
    /// <summary>Other game items ("g:..."): emotes, sprays, portraits, effects.</summary>
    public int ItemPriceFame { get; set; } = 800;
    public int ItemPriceHc { get; set; } = 150;
    public int FamePerMatch { get; set; } = 100;
    public int FamePerWin { get; set; } = 100;
    /// <summary>"Pegar dinheiro de teste" button. Off on the VPS unless you want friends to test the store.</summary>
    public bool DevGrants { get; set; }
    public int DevGrantFame { get; set; } = 10000;
    public int DevGrantHc { get; set; } = 1000;
    /// <summary>Metal Pass XP for playing a match / extra for winning.</summary>
    public int PassXpPerMatch { get; set; } = 2000;
    public int PassXpPerWin { get; set; } = 1000;
    /// <summary>Metal Pass season: first day (missions unlock "StartAfterDays" after it, new ones on Tuesdays) and length
    /// in days (0 = until a week after the last mission unlocks).</summary>
    public DateTime SeasonStart { get; set; } = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
    public int SeasonDays { get; set; }
    /// <summary>Most a single reward claim can give (the reward table is the game's; this caps a forged claim).</summary>
    public int MaxClaimFame { get; set; } = 10000;
    public int MaxClaimHc { get; set; } = 1000;
    /// <summary>Store "Pacotes" tab: where a click on a Cash pack takes the player (the site sells them).</summary>
    public string CashUrl { get; set; } = "https://hmmreborn.online";
    /// <summary>ISO code the game formats the prices with.</summary>
    public string CashCurrency { get; set; } = "BRL";
    /// <summary>The packs shown; empty = the game's own (amounts of the official store, no price shown).</summary>
    public List<CashPackDto>? CashPacks { get; set; }
}

public static partial class StoreEndpoints
{
    [GeneratedRegex(@"^\d{1,6}:\d{1,4}$")]
    private static partial Regex SkinFormat();
    [GeneratedRegex(@"^g:[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$")]
    private static partial Regex GameItemFormat();

    public static bool IsSkin(string item) => SkinFormat().IsMatch(item);
    public static bool ValidItem(string item) => IsSkin(item) || GameItemFormat().IsMatch(item);
    public static string SkinItem(string car, string skin) => $"{car.Trim()}:{skin.Trim()}";
    public static bool IsFree(string item) => item.EndsWith(":0");

    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/store").WithTags("Loja").RequireAuthorization();
        g.MapGet("/", (ClaimsPrincipal p, AppDbContext db, IOptions<ShopOptions> o) => State(p.UserId(), db, o.Value));
        g.MapPost("/buy", Buy);
        g.MapPost("/dev-grant", DevGrant);
        g.MapPut("/equip", Equip);
        g.MapPost("/pass/premium", PassPremium);
        g.MapPost("/pass/levels", PassLevels);
        g.MapPost("/pass/claim", PassClaim);
        g.MapPost("/pass/missions/seen", async (ClaimsPrincipal p, AppDbContext db, IOptions<ShopOptions> o) =>
        {
            await Missions.MarkSeenAsync(db, p.UserId(), MissionTable.Current?.Data);
            return await State(p.UserId(), db, o.Value);
        });
        g.MapGet("/cash-packs", (IOptions<ShopOptions> o) => Results.Ok(CashPacks(o.Value)));
    }

    // ---------------------------------------------------------------- Cash packs

    /// <summary>Amounts of the official Cash packs (PlayStation Store listing); art bg_cash_01..04 of the game.</summary>
    private static readonly CashPackDto[] DefaultCashPacks =
    {
        new(1300, 0, 0, 0, "bg_cash_01"), new(3400, 0, 0, 0, "bg_cash_02"),
        new(7100, 0, 0, 0, "bg_cash_03"), new(15200, 0, 0, 0, "bg_cash_04"),
    };

    public static CashPacksDto CashPacks(ShopOptions o) =>
        new(o.CashUrl, o.CashCurrency, o.CashPacks is { Count: > 0 } list ? list : DefaultCashPacks.ToList());

    // ---------------------------------------------------------------- Metal Pass

    private static async Task<PassProgress> PassOf(AppDbContext db, int userId)
    {
        // One not saved yet in this same context first (the match end gives pass XP twice before SaveChanges: per match
        // and per mission; querying only the database added a second row with the same key and the save failed).
        var p = db.PassProgress.Local.FirstOrDefault(x => x.UserId == userId)
                ?? await db.PassProgress.FirstOrDefaultAsync(x => x.UserId == userId);
        if (p == null) { p = new PassProgress { UserId = userId }; db.PassProgress.Add(p); }
        return p;
    }

    /// <summary>Takes <paramref name="price"/> of the currency in one statement (no double spending); false = not enough.</summary>
    private static async Task<bool> Debit(AppDbContext db, int id, string currency, int price) =>
        (currency == "fame"
            ? await db.Users.Where(u => u.Id == id && u.Fame >= price).ExecuteUpdateAsync(s => s.SetProperty(u => u.Fame, u => u.Fame - price))
            : await db.Users.Where(u => u.Id == id && u.Hc >= price).ExecuteUpdateAsync(s => s.SetProperty(u => u.Hc, u => u.Hc - price))) > 0;

    private static IResult NotEnough(string currency) =>
        Results.Json(new ErrorDto(currency == "fame" ? "Fama insuficiente." : "HC insuficiente."), statusCode: 402);

    private static string? Currency(string? c) => (c ?? "").Trim().ToLowerInvariant() is "fame" or "hc" ? c!.Trim().ToLowerInvariant() : null;

    private static async Task<IResult> PassPremium(PassPremiumRequest req, ClaimsPrincipal p, AppDbContext db, IOptions<ShopOptions> opt)
    {
        int id = p.UserId();
        string? currency = Currency(req.Currency);
        if (currency == null) return Results.BadRequest(new ErrorDto("Moeda inválida: use fame ou hc."));
        await using var tx = await db.Database.BeginTransactionAsync();
        var pass = await PassOf(db, id);
        if (pass.Premium) return Results.Conflict(new ErrorDto("Você já tem o Metal Pass premium."));
        if (!await Debit(db, id, currency, currency == "fame" ? opt.Value.ItemPriceFame : opt.Value.ItemPriceHc)) return NotEnough(currency);
        pass.Premium = true;
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return await State(id, db, opt.Value);
    }

    private static async Task<IResult> PassLevels(PassLevelsRequest req, ClaimsPrincipal p, AppDbContext db, IOptions<ShopOptions> opt, PassTable table)
    {
        int id = p.UserId();
        string? currency = Currency(req.Currency);
        if (currency == null) return Results.BadRequest(new ErrorDto("Moeda inválida: use fame ou hc."));
        if (req.Levels is < 1 or > 200) return Results.BadRequest(new ErrorDto("Quantidade de níveis inválida."));
        if (!table.Loaded) return Results.Json(new ErrorDto("Metal Pass indisponível no momento. Tente mais tarde."), statusCode: 503);
        await using var tx = await db.Database.BeginTransactionAsync();
        var pass = await PassOf(db, id);
        // The server picks the target from the game's table (the client's "xp" is ignored) and charges the levels gained.
        int now = table.LevelFor(pass.Xp), target = Math.Min(now + req.Levels, table.Levels.Count - 1);
        if (target <= now) return Results.Conflict(new ErrorDto("Você já está no nível máximo."));
        int price = (target - now) * (currency == "fame" ? opt.Value.ItemPriceFame : opt.Value.ItemPriceHc);
        if (!await Debit(db, id, currency, price)) return NotEnough(currency);
        pass.Xp = Math.Max(pass.Xp, table.Levels[target].Xp);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return await State(id, db, opt.Value);
    }

    /// <summary>
    /// Claims a level's reward. The reward comes from the game's table on the server (PassTable): the amounts and items the
    /// client sends are ignored, and only levels the player's XP reached can be claimed.
    /// </summary>
    private static async Task<IResult> PassClaim(PassClaimRequest req, ClaimsPrincipal p, AppDbContext db, IOptions<ShopOptions> opt, PassTable table)
    {
        var o = opt.Value;
        int id = p.UserId();
        if (!table.Loaded) return Results.Json(new ErrorDto("Metal Pass indisponível no momento. Tente mais tarde."), statusCode: 503);
        if (req.Level < 0 || req.Level >= table.Levels.Count) return Results.BadRequest(new ErrorDto("Nível inválido."));
        var level = table.Levels[req.Level];
        var reward = req.Premium ? level.Premium : level.Free;
        int fame = Math.Min(reward.Fame, o.MaxClaimFame), hc = Math.Min(reward.Hc, o.MaxClaimHc);
        var items = reward.Item is { } rewardItem ? new List<string> { "g:" + rewardItem } : new List<string>();

        await using var tx = await db.Database.BeginTransactionAsync();
        var pass = await PassOf(db, id);
        if (req.Premium && !pass.Premium) return Results.Json(new ErrorDto("Essa recompensa é do Metal Pass premium."), statusCode: 403);
        if (pass.Xp < level.Xp) return Results.Json(new ErrorDto("Você ainda não chegou a esse nível."), statusCode: 403);
        var claimed = PassProgress.Levels(req.Premium ? pass.PremiumClaimed : pass.FreeClaimed);
        if (claimed.Contains(req.Level)) return Results.Conflict(new ErrorDto("Recompensa já resgatada."));
        claimed.Add(req.Level);
        string list = string.Join(",", claimed.OrderBy(x => x));
        if (req.Premium) pass.PremiumClaimed = list; else pass.FreeClaimed = list;
        if (fame > 0 || hc > 0)
            await db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(s => s
                .SetProperty(u => u.Fame, u => u.Fame + fame).SetProperty(u => u.Hc, u => u.Hc + hc));
        var have = await db.OwnedItems.Where(x => x.UserId == id && items.Contains(x.ItemId)).Select(x => x.ItemId).ToListAsync();
        foreach (string item in items.Except(have))
            db.OwnedItems.Add(new OwnedItem { UserId = id, ItemId = item, PaidCurrency = "pass", Price = 0 });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return await State(id, db, o);
    }

    /// <summary>After a match (MatchCoordinator): Metal Pass XP.</summary>
    public static async Task AddPassXp(AppDbContext db, int userId, int xp)
    {
        var pass = await PassOf(db, userId);
        pass.Xp += xp;
    }

    /// <summary>The game's customization slots (PlayerCustomizationSlot) a player can fill.</summary>
    public static readonly HashSet<int> Slots = new() { 1, 2, 3, 4, 5, 21, 22, 23, 24, 40, 41, 42, 43, 44, 59, 60, 61 };

    /// <summary>"slot=itemTypeId" entries, as the game mod and the match server read them.</summary>
    public static async Task<List<string>> EquippedOf(AppDbContext db, int userId) =>
        (await db.EquippedItems.AsNoTracking().Where(x => x.UserId == userId).OrderBy(x => x.Slot)
            .Select(x => new { x.Slot, x.ItemId }).ToListAsync()).Select(x => $"{x.Slot}={x.ItemId}").ToList();

    private static async Task<IResult> Equip(EquipRequest req, ClaimsPrincipal p, AppDbContext db, IOptions<ShopOptions> o, FreeItems free)
    {
        int id = p.UserId();
        if (!Slots.Contains(req.Slot)) return Results.BadRequest(new ErrorDto("Slot inválido."));
        string item = (req.Item ?? "").Trim().ToLowerInvariant();
        var current = await db.EquippedItems.FirstOrDefaultAsync(x => x.UserId == id && x.Slot == req.Slot);
        if (item.Length == 0 || item == Guid.Empty.ToString())
        {
            if (current != null) db.EquippedItems.Remove(current);
        }
        else
        {
            if (!Guid.TryParseExact(item, "D", out _)) return Results.BadRequest(new ErrorDto("Item inválido."));
            // Only what the player has: the game's free items (courtesy items, shipped emotes) and what was bought or won here.
            if (!free.IsFree(item) && !await db.OwnedItems.AnyAsync(x => x.UserId == id && x.ItemId == "g:" + item))
                return Results.Json(new ErrorDto("Você não tem esse item."), statusCode: StatusCodes.Status403Forbidden);
            if (current == null) db.EquippedItems.Add(new EquippedItem { UserId = id, Slot = req.Slot, ItemId = item });
            else current.ItemId = item;
        }
        await db.SaveChangesAsync();
        return await State(id, db, o.Value);
    }

    public static async Task<bool> Owns(AppDbContext db, int userId, string item) =>
        IsFree(item) || await db.OwnedItems.AnyAsync(x => x.UserId == userId && x.ItemId == item);

    private static async Task<IResult> State(int userId, AppDbContext db, ShopOptions o)
    {
        var u = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == userId);
        if (u == null) return Results.NotFound();
        var owned = await db.OwnedItems.AsNoTracking().Where(x => x.UserId == userId).OrderBy(x => x.Id).Select(x => x.ItemId).ToListAsync();
        var pass = await db.PassProgress.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == userId) ?? new PassProgress();
        var table = MissionTable.Current?.Data;
        await Missions.RefillAsync(db, userId, pass.Premium, table, o);
        var (missions, done) = await Missions.StateAsync(db, userId, table);
        return Results.Ok(new StoreDto(u.Fame, u.Hc, o.SkinPriceFame, o.SkinPriceHc, owned, o.DevGrants, o.ItemPriceFame, o.ItemPriceHc,
            await EquippedOf(db, userId), pass.Xp, pass.Premium, PassProgress.Levels(pass.FreeClaimed), PassProgress.Levels(pass.PremiumClaimed),
            Missions.SeasonStart(o), Missions.SeasonEnd(o, table), missions, done));
    }

    private static async Task<IResult> Buy(BuyRequest req, ClaimsPrincipal p, AppDbContext db, IOptions<ShopOptions> opt, StoreCatalog catalog, FreeItems free)
    {
        var o = opt.Value;
        int id = p.UserId();
        string item = (req.Item ?? "").Trim().ToLowerInvariant();
        if (!ValidItem(item)) return Results.BadRequest(new ErrorDto("Item inválido."));
        if (IsFree(item)) return Results.Conflict(new ErrorDto("A skin original já é sua."));
        if (item.StartsWith("g:") && free.Loaded && free.IsFree(item[2..])) return Results.Conflict(new ErrorDto("Esse item já é seu."));
        // Only what the game's store offers (car skins and cosmetics); before the catalog is known, skins only.
        if (catalog.Loaded ? !catalog.Sells(item) : !IsSkin(item))
            return Results.Json(new ErrorDto("Esse item não está à venda."), statusCode: StatusCodes.Status403Forbidden);
        string currency = (req.Currency ?? "").Trim().ToLowerInvariant();
        bool skin = IsSkin(item);
        int price = currency switch
        {
            "fame" => skin ? o.SkinPriceFame : o.ItemPriceFame,
            "hc" => skin ? o.SkinPriceHc : o.ItemPriceHc,
            _ => -1,
        };
        if (price < 0) return Results.BadRequest(new ErrorDto("Moeda inválida: use fame ou hc."));
        if (await Owns(db, id, item)) return Results.Conflict(new ErrorDto(skin ? "Você já tem essa skin." : "Você já tem esse item."));

        await using var tx = await db.Database.BeginTransactionAsync();
        // Conditional debit in one statement: two purchases at once can't spend the same money.
        int rows = currency == "fame"
            ? await db.Users.Where(u => u.Id == id && u.Fame >= price).ExecuteUpdateAsync(s => s.SetProperty(u => u.Fame, u => u.Fame - price))
            : await db.Users.Where(u => u.Id == id && u.Hc >= price).ExecuteUpdateAsync(s => s.SetProperty(u => u.Hc, u => u.Hc - price));
        if (rows == 0)
            return Results.Json(new ErrorDto(currency == "fame" ? "Fama insuficiente." : "HC insuficiente."), statusCode: 402);
        db.OwnedItems.Add(new OwnedItem { UserId = id, ItemId = item, PaidCurrency = currency, Price = price });
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException) { return Results.Conflict(new ErrorDto("Você já tem esse item.")); } // tx rolls back the debit
        await tx.CommitAsync();
        return await State(id, db, o);
    }

    private static async Task<IResult> DevGrant(ClaimsPrincipal p, AppDbContext db, IOptions<ShopOptions> opt)
    {
        var o = opt.Value;
        if (!o.DevGrants) return Results.NotFound(new ErrorDto("Dinheiro de teste desligado neste servidor."));
        int id = p.UserId();
        await db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(s => s
            .SetProperty(u => u.Fame, u => u.Fame + o.DevGrantFame)
            .SetProperty(u => u.Hc, u => u.Hc + o.DevGrantHc));
        return await State(id, db, o);
    }

    /// <summary>Admin (X-Server-Key): give or take money from a player.</summary>
    public static async Task<IResult> AdminGrant(GrantRequest req, AppDbContext db, IOptions<ShopOptions> opt)
    {
        string norm = (req.Username ?? "").Trim().ToUpperInvariant();
        var u = await db.Users.FirstOrDefaultAsync(x => x.UsernameNormalized == norm);
        if (u == null) return Results.NotFound(new ErrorDto("Jogador não encontrado."));
        u.Fame = Math.Max(0, u.Fame + req.Fame);
        u.Hc = Math.Max(0, u.Hc + req.Hc);
        await db.SaveChangesAsync();
        return await State(u.Id, db, opt.Value);
    }
}
