using System;
using System.Collections.Generic;
using System.Linq;
using HeavyMetalMachines;
using HeavyMetalMachines.Bank;
using HeavyMetalMachines.Combat;
using HeavyMetalMachines.Combat.Gadget;
using HeavyMetalMachines.Frontend;
using HeavyMetalMachines.HMMChat;
using HeavyMetalMachines.Match;
using Pocketverse;
using UnityEngine;

namespace HmmReborn
{
    /// <summary>
    /// The in-match upgrade shop of the 2017 game (GarageController + HudGarageShopController), brought back on the server.
    /// The current game still has every car's upgrades (GadgetBehaviour.Upgrades: names, prices, values), the call that
    /// applies one and tells every client (GadgetBehaviour.Upgrade -> level dispatcher), the shop settings asset
    /// (HudGarageShopSettings) and the scrap each player earns; only the shop was cut. Same rules as 2017:
    /// - only inside your team's garage (the GarageController trigger at each base);
    /// - an upgrade costs UpgradeInstance.CurrentPrice(), paid from the player's scrap;
    /// - each gadget holds at most HudGarageShopSettings.GetGadgetMaxQuantity upgrades (Gadget0/1, Ultimate, Generic);
    /// - selling one bought during this garage visit gives everything back ("buyback"); otherwise
    ///   price x NonBuybackRefundModifier. Leaving the garage ends the visit.
    /// On: --reborn-upgrades (API Game:Upgrades). For now bought with chat: /up lists, /up N buys, /sell N sells.
    /// </summary>
    public static class UpgradeShop
    {
        public class Offer
        {
            public int Number;
            public int Row;        // 0 skill 1, 1 skill 2, 2 ultimate, 3 machine (the 2017 window's rows)
            public int Index;      // position in its row
            public GadgetSlot Slot;
            public GadgetBehaviour Gadget;
            public GadgetBehaviour.UpgradeInstance Upgrade;
            public string Name => Upgrade.Info.Name;
        }

        private static HudGarageShopSettings _settings;
        private static bool _settingsSearched;
        // Per player (by name): upgrades bought during the current garage visit, as "slot:name".
        private static readonly Dictionary<string, HashSet<string>> Buyback = new Dictionary<string, HashSet<string>>();
        private static readonly Dictionary<string, bool> WasInGarage = new Dictionary<string, bool>();

        private static readonly GadgetSlot[] ShopSlots =
        {
            GadgetSlot.CustomGadget0, GadgetSlot.CustomGadget1, GadgetSlot.CustomGadget2, GadgetSlot.BoostGadget,
            GadgetSlot.GenericGadget, GadgetSlot.PassiveGadget, GadgetSlot.RespawnGadget,
        };

        public static bool On => HmmReborn.Entry.ServerMode && HmmReborn.Entry.Upgrades;

        /// <summary>The 2017 window's rows, and the HudGarageShopSettings slot that caps each (Gadget0, Gadget1, Ultimate, Generic).</summary>
        public static int RowOf(GadgetSlot slot) =>
            slot == GadgetSlot.CustomGadget0 ? 0 : slot == GadgetSlot.CustomGadget1 ? 1 : slot == GadgetSlot.CustomGadget2 ? 2 : 3;
        public static readonly GadgetSlot[] RowCapSlot = { GadgetSlot.CustomGadget0, GadgetSlot.CustomGadget1, GadgetSlot.CustomGadget2, GadgetSlot.GenericGadget };

        /// <summary>Most upgrades a row may hold (0 = no cap).</summary>
        public static int RowMax(int row)
        {
            int max;
            HudGarageShopSettings s = Settings();
            return s != null && s.GetGadgetMaxQuantity(RowCapSlot[row], out max) && max > 0 ? max : 0;
        }

        public static int RowBought(List<Offer> list, int row) => list.Count(o => o.Row == row && o.Upgrade.Level > 0);

        /// <summary>Price of the next level (buy) and of the current one (what selling it is worth before the refund cut).</summary>
        public static int BuyPrice(GadgetBehaviour.UpgradeInstance u)
        {
            int[] p = u.Info.LevelPrices;
            return p == null || p.Length == 0 ? 0 : p[Mathf.Clamp(u.Level, 0, p.Length - 1)];
        }
        public static int SellPrice(GadgetBehaviour.UpgradeInstance u)
        {
            int[] p = u.Info.LevelPrices;
            return p == null || p.Length == 0 || u.Level <= 0 ? 0 : p[Mathf.Clamp(u.Level - 1, 0, p.Length - 1)];
        }

        public static HudGarageShopSettings Settings()
        {
            if (_settingsSearched) return _settings;
            _settingsSearched = true;
            HudGarageShopSettings[] all = Resources.FindObjectsOfTypeAll<HudGarageShopSettings>();
            _settings = all != null && all.Length > 0 ? all[0] : null;
            Log.Info(_settings == null ? "upgrades: no HudGarageShopSettings (no limits, refund 50%)"
                : $"upgrades: refund x{_settings.NonBuybackRefundModifier}, max g0={_settings.Gadget0MaxQuantity} g1={_settings.Gadget1MaxQuantity} ult={_settings.UltimateMaxQuantity} generic={_settings.GenericMaxQuantity}");
            return _settings;
        }

        public static float RefundModifier => Settings() != null ? Settings().NonBuybackRefundModifier : 0.5f;

        /// <summary>Every upgrade the player's car can buy, numbered from 1 (an upgrade shared by two slots once).</summary>
        public static List<Offer> List(CombatObject combat)
        {
            var list = new List<Offer>();
            var seen = new HashSet<string>();
            foreach (GadgetSlot slot in ShopSlots)
            {
                GadgetBehaviour g;
                try { g = combat.GetGadget(slot); } catch { continue; }
                if (g == null || g.Upgrades == null) continue;
                foreach (GadgetBehaviour.UpgradeInstance u in g.Upgrades)
                {
                    if (u == null || u.Info == null || !u.Available || u.MaxLevel <= 0) continue;
                    if (!g.IsUpgradeInShop(u.Info.Name) || Internal(u) || !seen.Add(u.Info.Name)) continue;
                    int row = RowOf(slot);
                    list.Add(new Offer { Number = list.Count + 1, Row = row, Index = list.Count(o => o.Row == row), Slot = slot, Gadget = g, Upgrade = u });
                }
            }
            return list;
        }

        /// <summary>
        /// Upgrades the current game uses as switches inside a skill (Gran Torino's "grantorino_bullet_upgrade", the
        /// "*_INSTANCE_*" ones), left-overs ("DELETEME") and free ones: never sold. The 2017 shop's upgrades are named
        /// CAR_NN (MUSTANG_12) or GENERIC_N and cost hundreds.
        /// </summary>
        private static bool Internal(GadgetBehaviour.UpgradeInstance u)
        {
            string n = u.Info.Name ?? "";
            int[] p = u.Info.LevelPrices;
            if (p == null || p.Length == 0 || p.Max() <= 1) return true;
            if (n.Length == 0 || char.IsLower(n[0])) return true;
            return n.IndexOf("INSTANCE", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("INTANCE", StringComparison.OrdinalIgnoreCase) >= 0
                || n.StartsWith("DELETEME", StringComparison.OrdinalIgnoreCase);
        }

        // ---------------------------------------------------------------- garage

        /// <summary>Is the car inside its own team's garage (the GarageController's trigger)?</summary>
        /// <summary>The current GarageController has no trigger any more, only its point (the team's base): this is the area around it.</summary>
        public const float GarageRadius = 75f;

        public static float FlatDistance(Vector3 a, Vector3 b) => Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z));

        public static bool InGarage(CombatObject combat)
        {
            if (combat == null) return false;
            Vector3 pos = combat.transform.position;
            foreach (GarageController g in UnityEngine.Object.FindObjectsOfType<GarageController>())
            {
                if (g.Team != combat.Team) continue;
                Collider c = g.GetComponent<Collider>() ?? g.GetComponentInChildren<Collider>();
                if (c != null)
                {
                    Bounds b = c.bounds;
                    b.Expand(new Vector3(2f, 20f, 2f)); // the car's pivot can sit above or below a flat trigger
                    if (b.Contains(pos)) return true;
                }
                else if (FlatDistance(g.transform.position, pos) < GarageRadius) return true;
            }
            return false;
        }

        /// <summary>Server, once a second: a player who left the garage ends the visit (no more full refunds).</summary>
        public static void Tick(HMMHub hub)
        {
            if (!On || hub?.Players == null) return;
            foreach (PlayerData p in hub.Players.Players)
            {
                CombatObject c = Combat(p);
                if (c == null) continue;
                bool inside = InGarage(c);
                bool was;
                if (WasInGarage.TryGetValue(p.Name, out was) && was && !inside && Buyback.ContainsKey(p.Name)) Buyback[p.Name].Clear();
                WasInGarage[p.Name] = inside;
            }
        }

        // ---------------------------------------------------------------- buy / sell

        private static CombatObject Combat(PlayerData p) =>
            p?.CharacterInstance == null ? null : p.CharacterInstance.GetBitComponent<CombatObject>();

        private static PlayerStats Stats(PlayerData p) =>
            p?.CharacterInstance == null ? null : p.CharacterInstance.GetBitComponent<PlayerStats>();

        private static bool LimitReached(List<Offer> list, Offer e, out int max)
        {
            max = RowMax(e.Row);
            return max > 0 && RowBought(list, e.Row) >= max;
        }

        public enum Result { Ok, NotInGarage, NoSuchUpgrade, Maxed, Limit, NoFunds, NotBought }

        public static Result Buy(PlayerData player, string id, out Offer entry, out int cost)
        {
            entry = null; cost = 0;
            CombatObject combat = Combat(player);
            PlayerStats stats = Stats(player);
            if (combat == null || stats == null) return Result.NoSuchUpgrade;
            if (!InGarage(combat)) return Result.NotInGarage;
            List<Offer> list = List(combat);
            entry = Find(list, id);
            if (entry == null) return Result.NoSuchUpgrade;
            if (entry.Upgrade.Level >= entry.Upgrade.MaxLevel) return Result.Maxed;
            int max;
            if (entry.Upgrade.Level == 0 && LimitReached(list, entry, out max)) return Result.Limit;
            cost = BuyPrice(entry.Upgrade);
            if (stats.Scrap < cost) return Result.NoFunds;

            stats.AddScrap(-cost, true, ScrapBank.ScrapReason.none);
            stats.TotalScrapCollected += cost; // spending isn't income
            stats.ScrapSpent += cost;
            entry.Gadget.Upgrade(entry.Name);
            HashSet<string> visit;
            if (!Buyback.TryGetValue(player.Name, out visit)) Buyback[player.Name] = visit = new HashSet<string>();
            visit.Add(entry.Slot + ":" + entry.Name);
            Log.Info($"UPGRADE BUY {player.Name} {entry.Slot} {entry.Name} level={entry.Upgrade.Level} cost={cost} scrap={stats.Scrap}");
            return Result.Ok;
        }

        public static Result Sell(PlayerData player, string id, out Offer entry, out int refund)
        {
            entry = null; refund = 0;
            CombatObject combat = Combat(player);
            PlayerStats stats = Stats(player);
            if (combat == null || stats == null) return Result.NoSuchUpgrade;
            if (!InGarage(combat)) return Result.NotInGarage;
            entry = Find(List(combat), id);
            if (entry == null) return Result.NoSuchUpgrade;
            if (entry.Upgrade.Level <= 0) return Result.NotBought;
            int price = SellPrice(entry.Upgrade); // what the level being sold cost
            if (!entry.Gadget.Downgrade(entry.Name)) return Result.NotBought;

            HashSet<string> visit;
            bool buyback = Buyback.TryGetValue(player.Name, out visit) && visit.Remove(entry.Slot + ":" + entry.Name);
            refund = buyback ? price : Mathf.RoundToInt(price * RefundModifier);
            stats.AddScrap(refund, true, buyback ? ScrapBank.ScrapReason.sellUpgradeBuyback : ScrapBank.ScrapReason.sellUpgrade);
            stats.TotalScrapCollected -= refund;
            stats.ScrapSpent -= refund;
            Log.Info($"UPGRADE SELL {player.Name} {entry.Slot} {entry.Name} level={entry.Upgrade.Level} refund={refund} buyback={buyback} scrap={stats.Scrap}");
            return Result.Ok;
        }

        /// <summary>An offer by number ("3") or by upgrade name ("MUSTANG_12", what the shop window sends).</summary>
        private static Offer Find(List<Offer> list, string id)
        {
            int n;
            if (int.TryParse(id, out n)) return list.FirstOrDefault(x => x.Number == n);
            return list.FirstOrDefault(x => string.Equals(x.Name, id, StringComparison.Ordinal));
        }

        // ---------------------------------------------------------------- chat (the window sends /upbuy NAME, /upsell NAME)

        private static string Label(Offer e)
        {
            string gadget = string.IsNullOrEmpty(e.Gadget.Info.Name) ? e.Slot.ToString() : e.Gadget.Info.Name;
            string level = e.Upgrade.Info.LevelNames != null && e.Upgrade.Info.LevelNames.Length > 0
                ? e.Upgrade.Info.LevelNames[Mathf.Clamp(e.Upgrade.Level - 1, 0, e.Upgrade.Info.LevelNames.Length - 1)] : "";
            return $"{gadget} [{e.Name}]" + (e.Upgrade.MaxLevel > 1 ? $" {e.Upgrade.Level}/{e.Upgrade.MaxLevel}" : "") + (level.Length > 0 && level != "1/1" ? " " + level : "");
        }

        /// <summary>"/up" lists, "/up N" buys, "/sell N" sells.</summary>
        public static void Chat(ChatService chat, PlayerData player, string cmd, string arg)
        {
            if (!On) { CarSwap.Say(chat, player, "A loja de melhorias está desligada neste servidor."); return; }
            CombatObject combat = Combat(player);
            PlayerStats stats = Stats(player);
            if (combat == null || stats == null) { CarSwap.Say(chat, player, "Espere seu carro entrar na partida."); return; }
            if (arg.Length == 0)
            {
                List<Offer> list = List(combat);
                CarSwap.Say(chat, player, $"[ffcc00]Loja de melhorias[-] (Scrap: [ffcc00]{stats.Scrap}[-]){(InGarage(combat) ? "" : " - entre na sua garagem para comprar")}. /up N compra, /sell N vende:");
                foreach (Offer e in list)
                    CarSwap.Say(chat, player, $"{e.Number}. {Label(e)} - " + (e.Upgrade.Level >= e.Upgrade.MaxLevel ? "[ffcc00]comprada[-]" : BuyPrice(e.Upgrade) + " Scrap"));
                return;
            }
            Offer entry;
            int amount;
            bool sell = cmd == "/sell" || cmd == "/upsell";
            bool quiet = cmd == "/upbuy" || cmd == "/upsell"; // from the window: it shows the result itself; only errors go to chat
            Result r = sell ? Sell(player, arg, out entry, out amount) : Buy(player, arg, out entry, out amount);
            int max = r == Result.Limit ? RowMax(entry.Row) : 0;
            if (quiet && r == Result.Ok) return;
            string msg;
            switch (r)
            {
                case Result.Ok: msg = sell ? $"[ffcc00]Vendeu {Label(entry)} (+{amount} Scrap). Scrap: {stats.Scrap}[-]" : $"[ffcc00]Comprou {Label(entry)} (-{amount} Scrap). Scrap: {stats.Scrap}[-]"; break;
                case Result.NotInGarage: msg = "Você precisa estar na garagem do seu time."; break;
                case Result.NoSuchUpgrade: msg = "Número inválido. Digite /up para ver a lista."; break;
                case Result.Maxed: msg = "Essa melhoria já está no máximo."; break;
                case Result.Limit: msg = $"Essa habilidade já tem {max} melhorias (o máximo). Venda uma para comprar outra."; break;
                case Result.NoFunds: msg = $"Scrap insuficiente: custa {amount}, você tem {stats.Scrap}."; break;
                default: msg = "Você não tem essa melhoria."; break;
            }
            CarSwap.Say(chat, player, msg);
        }
    }
}
