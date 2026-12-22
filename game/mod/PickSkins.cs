using System;
using System.Collections.Generic;
using System.Linq;
using Assets.ClientApiObjects;
using HeavyMetalMachines;
using HeavyMetalMachines.CharacterSelection.Server.Skins;
using HeavyMetalMachines.CharacterSelection.Skins;
using HeavyMetalMachines.Match;
using Pocketverse;
using Standard_Assets.Scripts.HMM.Match;

namespace HmmReborn
{
    /// <summary>
    /// Server, the game's pick screen (ExecuteServerCharacterSelection, bound by the patcher): offline the skins of every
    /// car come from SkipSwordfishEquippedSkinsProvider, an empty list, so each pick carried skin Guid.Empty and the
    /// winners screen (HudUtils.GetHudWinnerPlayertName) broke on it. Here: every car with its default skin, or the skin
    /// the player asked for when that car has it. The garage items and emotes, once applied by the skip pick
    /// (CarChoice.CharacterIndex), are applied when the picks reach the players (LegacySetMatchPlayersPicks.Set).
    /// </summary>
    public static class PickSkins
    {
        public static List<MatchClientEquippedSkins> Equipped()
        {
            var result = new List<MatchClientEquippedSkins>();
            try
            {
                HMMHub hub = GameHubBehaviour.Hub;
                CollectionScriptableObject collection = hub.InventoryColletion;
                Guid[] cars = collection.AllCharactersByCharacterId.Values.Select(c => c.Id).ToArray();
                foreach (PlayerData p in hub.Players.PlayersAndBots.Concat(hub.Players.Narrators))
                {
                    string wish = CarChoice.SkinWish(p);
                    var skins = new List<CharacterEquippedSkin>();
                    foreach (Guid car in cars)
                    {
                        IItemType skin = wish == null ? null : CarChoice.ResolveSkin(wish, car);
                        Guid id = skin != null ? skin.Id : collection.GetDefaultSkin(car)?.Id ?? Guid.Empty;
                        if (id != Guid.Empty) skins.Add(new CharacterEquippedSkin { CharacterId = car, SkinId = id });
                    }
                    result.Add(new MatchClientEquippedSkins { Client = p.ToMatchClient(), EquippedSkins = skins.ToArray() });
                }
                Log.Info($"pick: skins for {result.Count} player(s), {cars.Length} cars each");
            }
            catch (Exception e) { Log.Error("pick: equipped skins failed: " + e); }
            return result;
        }

        /// <summary>
        /// LegacySetMatchPlayersPicks.Set, before it writes car and skin: garage items and emotes of the humans, and a
        /// default skin for a pick without one. False = the game's Set runs.
        /// </summary>
        public static bool PicksArrived(PlayerMatchPick[] picks)
        {
            try
            {
                foreach (PlayerData p in GameHubBehaviour.Hub.Players.Players) Emotes.ApplyToPlayer(p);
                foreach (PlayerMatchPick pick in picks ?? new PlayerMatchPick[0])
                {
                    if (pick == null || pick.SkinId != Guid.Empty || pick.CharacterId == Guid.Empty) continue;
                    pick.SkinId = GameHubBehaviour.Hub.InventoryColletion.GetDefaultSkin(pick.CharacterId)?.Id ?? Guid.Empty;
                    Log.Info($"pick: {pick.Client.PlayerName} had no skin, default {pick.SkinId}");
                }
            }
            catch (Exception e) { Log.Error("pick: applying garage items failed: " + e); }
            return false;
        }
    }
}
