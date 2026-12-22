using System;
using System.Collections.Generic;
using System.Linq;
using Assets.ClientApiObjects;
using HeavyMetalMachines;
using HeavyMetalMachines.Customization;
using HeavyMetalMachines.DataTransferObjects.Battlepass;
using HeavyMetalMachines.HMMChat;
using HeavyMetalMachines.Match;
using Pocketverse;
using UnityEngine;

namespace HmmReborn
{
    /// <summary>
    /// Quick spray swap in a match: F1/F2/F3 pick spray 1/2/3 of the player's list, "/spray" in chat moves to the next,
    /// "/spray N" picks one, "/sprays" lists them. The server tells everyone the keys in chat when a match starts.
    /// The car's spray gadget always paints the player's "Spray" customization slot, and every client reads that slot
    /// from the player's PlayerData when it draws the paint (CustomizationTextureVFX). So the server changes its own copy
    /// and tells every client the new spray ("spray:ADDRESS:GUID" chat marker); the next paint shows it for everyone.
    /// Choices: the sprays the player equipped in the garage (Spray, ExtraSpray1-4) plus the game's free ones. Nothing
    /// the player doesn't own.
    /// </summary>
    public static class SprayPick
    {
        private static readonly KeyCode[] Keys = { KeyCode.F1, KeyCode.F2, KeyCode.F3 };
        public const string KeysText = "F1, F2 e F3";
        private static readonly PlayerCustomizationSlot[] Equipped =
        {
            PlayerCustomizationSlot.Spray, PlayerCustomizationSlot.ExtraSpray1, PlayerCustomizationSlot.ExtraSpray2,
            PlayerCustomizationSlot.ExtraSpray3, PlayerCustomizationSlot.ExtraSpray4,
        };

        // Server: each player's choices, read once (before the first swap changes the Spray slot).
        private static readonly Dictionary<string, List<Guid>> Choices = new Dictionary<string, List<Guid>>();
        private static List<Guid> _free;
        private static float _nextKey;
        private static float _gameSince; // server: when this match's Game state began (0 = not in game)
        private static bool _announced;

        // ---------------------------------------------------------------- server

        /// <summary>"/spray" = next, "/spray list" = the choices, "/spray N" = that one.</summary>
        public static void Chat(ChatService chat, PlayerData player, string arg)
        {
            List<Guid> list = ChoicesFor(player);
            if (list.Count == 0) { CarSwap.Say(chat, player, "Nenhum spray disponível."); return; }
            if (arg.Equals("list", StringComparison.OrdinalIgnoreCase) || arg == "?")
            {
                Guid now = player.Customizations.GetGuidBySlot(PlayerCustomizationSlot.Spray);
                CarSwap.Say(chat, player, $"Sprays ([ffcc00]{KeysText}[-] escolhem os 3 primeiros, /spray NÚMERO escolhe qualquer um):");
                for (int i = 0; i < list.Count; i += 4)
                    CarSwap.Say(chat, player, string.Join(", ", list.Skip(i).Take(4).Select((g, k) =>
                        (g == now ? "[ffcc00]" : "") + (i + k + 1) + " " + Name(g) + (g == now ? "[-]" : "")).ToArray()));
                return;
            }
            int pick;
            if (arg.Length == 0)
            {
                int at = list.IndexOf(player.Customizations.GetGuidBySlot(PlayerCustomizationSlot.Spray));
                pick = (at + 1) % list.Count;
            }
            else if (int.TryParse(arg, out pick) && pick >= 1 && pick <= list.Count) pick--;
            else { CarSwap.Say(chat, player, $"Use /spray NÚMERO de 1 a {list.Count} (/spray list mostra os nomes)."); return; }

            Guid spray = list[pick];
            player.Customizations.SetGuidAndSlot(PlayerCustomizationSlot.Spray, spray);
            CarSwap.Broadcast(chat, $"spray:{player.PlayerAddress}:{spray:D}");
            CarSwap.Say(chat, player, $"[ffcc00]Spray: {Name(spray)} ({pick + 1}/{list.Count})[-]");
            Log.Info($"SPRAY {player.Name} -> {Name(spray)}");
        }

        private static List<Guid> ChoicesFor(PlayerData player)
        {
            List<Guid> list;
            if (Choices.TryGetValue(player.Name, out list)) return list;
            list = new List<Guid>();
            foreach (PlayerCustomizationSlot s in Equipped)
            {
                Guid g = player.Customizations.GetGuidBySlot(s);
                if (g != Guid.Empty && !list.Contains(g) && IsSpray(g)) list.Add(g);
            }
            foreach (Guid g in Free()) if (!list.Contains(g)) list.Add(g);
            Choices[player.Name] = list;
            return list;
        }

        private static List<Guid> Free()
        {
            if (_free != null) return _free;
            var ids = new List<Guid>();
            try
            {
                foreach (CourtesyItemCollection c in Resources.FindObjectsOfTypeAll<CourtesyItemCollection>())
                {
                    try { IItemType d = c.GetDefaultItem(PlayerCustomizationSlot.Spray); if (d != null && !ids.Contains(d.Id)) ids.Add(d.Id); } catch { }
                    try { IItemType[] all = c.GetItems(PlayerCustomizationSlot.Spray); if (all != null) foreach (IItemType i in all) if (i != null && !ids.Contains(i.Id)) ids.Add(i.Id); } catch { }
                }
            }
            catch (Exception e) { Log.Error("spray: free list " + e.Message); }
            ids.RemoveAll(g => g == Guid.Empty || !IsSpray(g));
            _free = ids;
            Log.Info($"spray: {ids.Count} free sprays");
            return ids;
        }

        private static ItemTypeScriptableObject Item(Guid id)
        {
            var all = GameHubBehaviour.Hub?.InventoryColletion?.AllItemTypes;
            ItemTypeScriptableObject item;
            return all != null && all.TryGetValue(id, out item) ? item : null;
        }

        private static bool IsSpray(Guid id)
        {
            ItemTypeScriptableObject item = Item(id);
            if (item == null) return false;
            try { return item.GetComponent<Assets.ClientApiObjects.Components.SprayItemTypeComponent>() != null; }
            catch { return false; }
        }

        private static string Name(Guid id)
        {
            ItemTypeScriptableObject item = Item(id);
            if (item == null) return "?";
            string n = item.Name ?? "?";
            if (n.StartsWith("Spray_", StringComparison.OrdinalIgnoreCase)) n = n.Substring(6);
            return n.Replace('_', ' ');
        }

        // ---------------------------------------------------------------- client

        /// <summary>"spray:ADDRESS:GUID" from the server: that player's next paint uses this spray.</summary>
        public static void ClientApply(string body)
        {
            string[] p = body.Split(':');
            byte address = byte.Parse(p[0]);
            Guid spray = new Guid(p[1]);
            PlayerData player = GameHubBehaviour.Hub.Players.GetPlayerByAddress(address);
            if (player == null) { Log.Info("spray: no player " + address); return; }
            player.Customizations.SetGuidAndSlot(PlayerCustomizationSlot.Spray, spray);
            Log.Info($"spray: {player.Name} now {Name(spray)}");
        }

        /// <summary>Client, every frame from Watchdog: F1/F2/F3 ask the server for spray 1/2/3.</summary>
        public static void Tick(HMMHub hub)
        {
            if (Entry.ServerMode || Entry.Headless || hub == null || hub.State.Current == null) return;
            if (hub.State.Current.StateKind != GameState.GameStateKind.Game) return;
            if (UICamera.inputHasFocus || Time.unscaledTime < _nextKey) return;
            for (int i = 0; i < Keys.Length; i++)
            {
                if (!Input.GetKeyDown(Keys[i])) continue;
                _nextKey = Time.unscaledTime + 0.3f;
                try { hub.Chat.DispatchReliable(new byte[0]).ReceiveMessage(false, "/spray " + (i + 1)); }
                catch (Exception e) { Log.Error("spray key: " + e.Message); }
                return;
            }
        }

        /// <summary>Server, once a second: ~8 s into each match (everyone has loaded), tell the players the shortcuts.</summary>
        public static void ServerTick(HMMHub hub)
        {
            if (!Entry.ServerMode || hub == null || hub.State.Current == null) return;
            if (hub.State.Current.StateKind != GameState.GameStateKind.Game) { _gameSince = 0f; _announced = false; return; }
            if (_gameSince == 0f) _gameSince = Time.unscaledTime;
            if (_announced || Time.unscaledTime - _gameSince < 8f) return;
            _announced = true;
            try
            {
                CarSwap.SayAll(hub.Chat, $"[ffcc00]Sprays: aperte {KeysText} para trocar de spray na hora (ou /spray NÚMERO no chat; /sprays lista todos).[-]");
                if (Entry.Reactors)
                    CarSwap.SayAll(hub.Chat, "[ffcc00]Reatores ativos: fique no círculo de um reator sem inimigos por ~2s para explodi-lo e afetar os inimigos perto.[-]");
                Log.Info("spray: shortcuts announced");
            }
            catch (Exception e) { Log.Error("spray announce: " + e.Message); }
        }
    }
}
