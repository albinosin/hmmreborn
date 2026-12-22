using System;
using System.Collections.Generic;
using System.Text;
using Assets.ClientApiObjects;
using Assets.ClientApiObjects.Components;
using HeavyMetalMachines;
using Pocketverse;

namespace HmmReborn
{
    /// <summary>
    /// Server: logs once what the store can sell ("STORE CATALOG: [...]"), in the API's item format: "car:n" for the car
    /// skins and "g:guid" for the cars themselves and the cosmetics (sprays, emotes, effects, portraits, avatars) that exist in the game. Each entry:
    /// {"item":..,"kind":"skin|car|spray|emote|vfx|portrait|avatar","listed":bool}, listed = the original game had it on sale
    /// (offline the game puts everything on sale; the API sells the whole catalog and ignores "listed" for now).
    /// The API refuses to sell anything else: made-up ids, pass items, currencies.
    /// </summary>
    public static class StoreCatalog
    {
        private static bool _done;

        // Called once a second from Watchdog.Update.
        public static void Tick()
        {
            if (_done || !Entry.ServerMode) return;
            var hub = GameHubBehaviour.Hub;
            if (hub == null || hub.InventoryColletion == null || hub.InventoryColletion.AllItemTypes.Count == 0) return;
            Dictionary<Guid, string> skins = ArenaHubStore.SkinItems();
            if (skins == null) return;
            _done = true;
            try
            {
                var sb = new StringBuilder("[");
                var count = new Dictionary<string, int>();
                foreach (var item in hub.InventoryColletion.AllItemTypes.Values)
                {
                    if (item == null || item.Deleted) continue;
                    string id, kind;
                    if (skins.TryGetValue(item.Id, out id)) kind = "skin";
                    else if ((kind = Kind(item)) != null) id = "g:" + item.Id.ToString("D");
                    else continue;
                    if (sb.Length > 1) sb.Append(',');
                    sb.Append("{\"item\":\"").Append(id).Append("\",\"kind\":\"").Append(kind)
                      .Append("\",\"listed\":").Append(item.IsPurchasable ? "true" : "false").Append('}');
                    int n; count.TryGetValue(kind, out n); count[kind] = n + 1;
                }
                sb.Append(']');
                var parts = new List<string>();
                foreach (var c in count) parts.Add(c.Key + "=" + c.Value);
                Log.Info("store catalog: " + string.Join(", ", parts.ToArray()));
                Log.Info("STORE CATALOG: " + sb);
            }
            catch (Exception e)
            {
                Log.Error("store catalog: " + e.Message);
            }
        }

        private static string Kind(ItemTypeScriptableObject item)
        {
            if (Has<CharacterItemTypeComponent>(item)) return "car";
            if (Has<SprayItemTypeComponent>(item)) return "spray";
            if (Has<EmoteItemTypeComponent>(item)) return "emote";
            if (Has<VfxItemTypeComponent>(item)) return "vfx";
            if (Has<PortraitItemTypeComponent>(item)) return "portrait";
            if (Has<AvatarItemTypeComponent>(item)) return "avatar";
            return null;
        }

        private static bool Has<T>(ItemTypeScriptableObject item) where T : ItemTypeComponent
        {
            try { return item.GetComponent<T>() != null; }
            catch { return false; }
        }
    }
}
