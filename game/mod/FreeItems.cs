using System;
using System.Collections.Generic;
using System.Linq;
using Assets.ClientApiObjects;
using HeavyMetalMachines.Customization;
using HeavyMetalMachines.DataTransferObjects.Battlepass;
using UnityEngine;

namespace HmmReborn
{
    /// <summary>
    /// Server: logs once the item ids every player has for free ("FREE ITEMS: [...]"): the game's courtesy items (default
    /// sprays, effects, portraits, avatars) and the emotes that ship with the game. The API reads it from this log and
    /// refuses to equip anything that is neither free nor bought.
    /// </summary>
    public static class FreeItems
    {
        private static bool _done;
        private static int _tries;

        // Called once a second from Watchdog.Update.
        public static void Tick()
        {
            if (_done || !Entry.ServerMode) return;
            if (++_tries > 120) { _done = true; Log.Error("free items: courtesy collection not found"); return; }
            try
            {
                CourtesyItemCollection[] found = Resources.FindObjectsOfTypeAll<CourtesyItemCollection>();
                List<ItemTypeScriptableObject> emotes = Emotes.List();
                if (found == null || found.Length == 0 || emotes.Count == 0) return;
                _done = true;
                var ids = new HashSet<Guid>();
                foreach (CourtesyItemCollection c in found)
                    foreach (PlayerCustomizationSlot slot in Enum.GetValues(typeof(PlayerCustomizationSlot)))
                    {
                        try { IItemType d = c.GetDefaultItem(slot); if (d != null) ids.Add(d.Id); } catch { }
                        try { IItemType[] all = c.GetItems(slot); if (all != null) foreach (IItemType i in all) if (i != null) ids.Add(i.Id); } catch { }
                    }
                foreach (ItemTypeScriptableObject e in emotes) ids.Add(e.Id);
                ids.Remove(Guid.Empty);
                Log.Info("FREE ITEMS: [" + string.Join(",", ids.Select(i => "\"" + i.ToString("D") + "\"").ToArray()) + "]");
            }
            catch (Exception e)
            {
                _done = true;
                Log.Error("free items: " + e.Message);
            }
        }
    }
}
