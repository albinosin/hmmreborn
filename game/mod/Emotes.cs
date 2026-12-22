using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Assets.ClientApiObjects;
using Assets.ClientApiObjects.Components;
using HeavyMetalMachines;
using HeavyMetalMachines.Bank;
using HeavyMetalMachines.Combat;
using HeavyMetalMachines.Combat.Gadget;
using HeavyMetalMachines.DataTransferObjects.Battlepass;
using HeavyMetalMachines.Items.DataTransferObjects;
using HeavyMetalMachines.Match;
using Pocketverse;
using UnityEngine;

namespace HmmReborn
{
    /// <summary>
    /// The in-match emote wheel. Each car has four emote gadgets, but what they show comes from the player's emote
    /// customization slots, which the backend used to fill and offline stay empty. The client picks four
    /// (--reborn-emotes, default the first four), fills its own inventory slots and sends the choice with the login;
    /// the server fills the player's slots, which every client reads to show someone's emote.
    /// </summary>
    public static class Emotes
    {
        public static readonly PlayerCustomizationSlot[] Slots =
        {
            PlayerCustomizationSlot.Emote, PlayerCustomizationSlot.ExtraEmote1,
            PlayerCustomizationSlot.ExtraEmote2, PlayerCustomizationSlot.ExtraEmote3,
        };

        private static List<ItemTypeScriptableObject> _list;
        private static readonly Dictionary<string, string> Wishes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private static bool _failed;
        private static bool _clientApplied;
        private static bool _gadgetsLogged;
        private static float _nextUses;
        private static string _lastUses;
        private static float _autoStart = -1f;
        private static int _autoNext;

        public static string LoginField => Entry.Emotes == null ? null : Entry.Emotes.Replace(',', '.');

        /// <summary>Every shipped emote ordered by item name; the position is the emote number.</summary>
        public static List<ItemTypeScriptableObject> List()
        {
            if (_list != null) return _list;
            HMMHub hub = GameHubBehaviour.Hub;
            CollectionScriptableObject coll = hub == null ? null : hub.InventoryColletion;
            if (coll == null || coll.AllItemTypes == null || coll.AllItemTypes.Count == 0) return new List<ItemTypeScriptableObject>();
            HashSet<string> shipped = CarChoice.Shipped();
            var list = new List<ItemTypeScriptableObject>();
            foreach (ItemTypeScriptableObject item in coll.AllItemTypes.Values)
            {
                if (item == null) continue;
                EmoteItemTypeComponent comp = null;
                try { comp = item.GetComponent<EmoteItemTypeComponent>(); } catch { }
                if (comp == null || string.IsNullOrEmpty(comp.spriteSheetName) || !shipped.Contains(comp.spriteSheetName)) continue;
                list.Add(item);
            }
            list.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
            _list = list;
            Log.Info("emotes: " + list.Count + " shipped: " + string.Join(", ", list.Select((e, i) => i + "=" + e.Name).ToArray()));
            try
            {
                string text = string.Concat(list.Select((e, i) => i + "\t" + e.Name + "\r\n").ToArray());
                File.WriteAllText(Path.Combine(Log.GameFolder(), "hmmreborn-emotes.txt"), text);
            }
            catch (Exception e) { Log.Error("emote list failed: " + e.Message); }
            return _list;
        }

        /// <summary>Four emote ids for a wish like "3,7,0,12"; a missing or out-of-range number keeps the slot's default.</summary>
        public static Guid[] Resolve(string wish)
        {
            List<ItemTypeScriptableObject> list = List();
            string[] parts = (wish ?? "").Split(new[] { ',', '.', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var ids = new Guid[4];
            for (int i = 0; i < 4; i++)
            {
                int n;
                int pick = i < parts.Length && int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out n) && n >= 0 && n < list.Count ? n : i;
                ids[i] = pick < list.Count ? list[pick].Id : Guid.Empty;
            }
            return ids;
        }

        private static string NameOf(Guid id)
        {
            ItemTypeScriptableObject e = List().FirstOrDefault(i => i.Id == id);
            return e == null ? "-" : e.Name;
        }

        // ------------------------------------------------------------------ server

        public static void Wish(string name, string emotes)
        {
            if (name != null) Wishes[name] = emotes;
        }

        public static void ApplyToPlayer(PlayerData player)
        {
            if (player == null || player.IsBot || player.IsNarrator) return;
            try
            {
                string wish;
                if (player.Name == null || !Wishes.TryGetValue(player.Name, out wish)) wish = null;
                Guid[] ids = Resolve(wish);
                if (player.Customizations == null) player.Customizations = new CustomizationContent();
                for (int i = 0; i < 4; i++) player.Customizations.SetGuidAndSlot(Slots[i], ids[i]);
                ArenaHubStore.ApplyEquippedOnServer(player.Name, player.Customizations);
                Log.Info("player " + player.Name + " emotes " + (wish ?? "default") + " = " + string.Join(", ", ids.Select(NameOf).ToArray()));
            }
            catch (Exception e) { Log.Error("emotes for " + player.Name + " failed: " + e); }
        }

        // ------------------------------------------------------------------ once a second

        public static void Tick(HMMHub hub)
        {
            if (_failed || hub == null) return;
            try
            {
                if (Entry.ServerMode) ServerTick(hub);
                else ClientTick(hub);
            }
            catch (Exception e)
            {
                _failed = true;
                Log.Error("emotes failed: " + e);
            }
        }

        private static void ServerTick(HMMHub hub)
        {
            List<PlayerData> all = hub.Players == null ? null : hub.Players.PlayersAndBots;
            if (all == null || all.Count == 0 || all.Any(p => p == null || p.CharacterInstance == null)) return;
            List<PlayerData> humans = all.Where(p => !p.IsBot && !p.IsNarrator).ToList();
            if (!_gadgetsLogged)
            {
                _gadgetsLogged = true;
                foreach (PlayerData p in humans)
                {
                    CombatObject c = p.CharacterInstance.GetBitComponent<CombatObject>();
                    var parts = new List<string>();
                    for (int i = 0; i < 4; i++)
                    {
                        GadgetSlot slot = GadgetSlot.EmoteGadget0 + i;
                        bool has = c != null && c.HasGadgetContext((int)slot);
                        parts.Add(slot + "=" + (has && p.Customizations != null ? NameOf(p.Customizations.GetGuidBySlot(Slots[i])) : "none"));
                    }
                    Log.Info("emote gadgets of " + p.Name + " (" + (p.Character != null ? p.Character.name : "?") + "): " + string.Join(", ", parts.ToArray()));
                }
                _nextUses = Time.unscaledTime + 5f;
                return;
            }
            if (Time.unscaledTime < _nextUses) return;
            _nextUses = Time.unscaledTime + 5f;
            var sb = new System.Text.StringBuilder("emote uses");
            foreach (PlayerData p in humans)
            {
                PlayerStats st = p.CharacterInstance.GetBitComponent<PlayerStats>();
                sb.Append(' ').Append(p.Name).Append('=');
                for (int i = 0; i < 4; i++)
                {
                    if (i > 0) sb.Append('/');
                    sb.Append(st == null ? "?" : st.GetGadgetUses(GadgetSlot.EmoteGadget0 + i).ToString());
                }
            }
            string line = sb.ToString();
            if (line == _lastUses) return;
            _lastUses = line;
            Log.Info(line);
        }

        // ------------------------------------------------------------------ client

        private static void ClientTick(HMMHub hub)
        {
            if (Entry.Spectate) return;
            if (!_clientApplied)
            {
                if (hub.User == null || hub.User.Inventory == null) return;
                if (List().Count == 0) return;
                PlayerInventory inv = hub.User.Inventory;
                if (inv.Customizations == null) inv.Customizations = new CustomizationContent();
                Guid[] ids = Resolve(Entry.Emotes);
                for (int i = 0; i < 4; i++) inv.Customizations.SetGuidAndSlot(Slots[i], ids[i]);
                int garage = ArenaHubStore.ApplyEquipped(inv.Customizations, ArenaHubStore.Equipped());
                _clientApplied = true;
                Log.Info("my emotes: " + string.Join(", ", ids.Select(NameOf).ToArray()) + (garage > 0 ? " (" + garage + " items from the ArenaHub garage)" : ""));
            }
            if (Entry.AutoEmote) AutoEmote(hub);
        }

        /// <summary>Test aid: plays each of the four emotes once, 5 s into the match and 4 s apart.</summary>
        private static void AutoEmote(HMMHub hub)
        {
            if (_autoNext >= 4 || hub.Match == null || hub.Match.State != MatchData.MatchState.MatchStarted) return;
            PlayerData me = hub.Players == null ? null : hub.Players.CurrentPlayerData;
            PlayerController pc = me == null || me.CharacterInstance == null ? null : me.CharacterInstance.GetComponent<PlayerController>();
            if (pc == null) return;
            if (_autoStart < 0f) { _autoStart = Time.unscaledTime + 5f; return; }
            if (Time.unscaledTime < _autoStart + 4f * _autoNext) return;
            GadgetSlot slot = GadgetSlot.EmoteGadget0 + _autoNext;
            pc.AddGadgetCommand(slot);
            Log.Info("autoemote sent " + slot);
            _autoNext++;
        }
    }
}
