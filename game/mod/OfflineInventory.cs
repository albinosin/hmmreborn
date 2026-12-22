using System;
using System.Collections.Generic;
using System.Reflection;
using ClientAPI.Objects;
using HeavyMetalMachines;

namespace HmmReborn
{
    /// <summary>
    /// Offline (SkipSwordfish) the player has no Swordfish inventories, so PlayerInventory.Inventories is empty or has
    /// holes, and GetInventoryAdapterByKind threw or returned null. That broke the store's buy button ("Aguardando
    /// servidor..." forever, it needs the inventory id) and the garage's sprays/emotes pages. Here every kind always has
    /// an inventory: the real one when the game has it, else an empty one made once per kind.
    /// </summary>
    public static class OfflineInventory
    {
        private static readonly FieldInfo InventoriesField =
            typeof(PlayerInventory).GetField("Inventories", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly Dictionary<InventoryBag.InventoryKind, InventoryAdapter> Made = new Dictionary<InventoryBag.InventoryKind, InventoryAdapter>();

        /// <summary>Replaces PlayerInventory.GetInventoryAdapterByKind on the client (null = let the game run its own).</summary>
        public static InventoryAdapter AdapterByKind(PlayerInventory inventory, InventoryBag.InventoryKind kind)
        {
            if (Entry.ServerMode) return null;
            try
            {
                var all = InventoriesField?.GetValue(inventory) as InventoryAdapter[];
                if (all != null)
                    foreach (var a in all)
                    {
                        if (a == null || a.Inventory == null || string.IsNullOrEmpty(a.Inventory.Bag)) continue;
                        InventoryBag bag = null;
                        try { bag = (InventoryBag)(Hoplon.Serialization.JsonSerializeable<InventoryBag>)a.Inventory.Bag; } catch { }
                        if (bag != null && bag.Kind == kind) return Feed(a, kind);
                    }
            }
            catch (Exception e)
            {
                Log.Error("offline inventory lookup: " + e.Message);
            }

            InventoryAdapter made;
            if (Made.TryGetValue(kind, out made)) return Feed(made, kind);
            var inv = new Inventory { Id = 900000 + (int)kind, Name = "offline-" + kind };
            try { inv.Bag = new InventoryBag { Kind = kind }.ToString(); } catch { }
            made = new InventoryAdapter(inv, new Item[0]);
            Made[kind] = made;
            Log.Info($"offline inventory: made an empty {kind} inventory (id {inv.Id})");
            return Feed(made, kind);
        }

        // The garage (CustomizationInventoryComponent) lists a category from the items of the kind 3 and kind 14
        // inventories; ArenaHub purchases go in kind 3 only, so nothing shows twice.
        private const InventoryBag.InventoryKind PurchasesKind = (InventoryBag.InventoryKind)3;
        private static long _nextItemId = 7000000000L;

        /// <summary>Adds the items bought on ArenaHub (not skins: those go through HasItemOfType) that the inventory lacks.</summary>
        private static InventoryAdapter Feed(InventoryAdapter adapter, InventoryBag.InventoryKind kind)
        {
            if (kind != PurchasesKind || !ArenaHubStore.Active) return adapter;
            try
            {
                foreach (Guid type in ArenaHubStore.OwnedGameItems())
                {
                    bool has = false;
                    if (adapter.Items != null) foreach (var i in adapter.Items) if (i != null && i.ItemTypeId == type) { has = true; break; }
                    if (has) continue;
                    adapter.ConcatItem(new Item
                    {
                        Id = _nextItemId++, ItemTypeId = type, Quantity = 1,
                        InventoryId = adapter.Inventory != null ? adapter.Inventory.Id : 0, Bag = "",
                    });
                    Log.Info("ArenaHub store: " + type + " added to the garage");
                }
            }
            catch (Exception e)
            {
                Log.Error("ArenaHub store: garage items: " + e.Message);
            }
            return adapter;
        }
    }
}
