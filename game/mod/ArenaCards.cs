using System;
using System.Linq;
using HeavyMetalMachines;
using HeavyMetalMachines.Arena;
using HeavyMetalMachines.Frontend.ArenaSelector;
using HeavyMetalMachines.Localization;
using Pocketverse;
using UnityEngine;

namespace HmmReborn
{
    /// <summary>
    /// The arena draw ("roleta") after the match is found: its cards come from LegacyArenaSelectorCardsProvider.Get.
    /// Offline (SkipSwordfish) the player counts as level 1, so every arena with a higher unlock level was a locked card;
    /// with a single unlocked card the game skips the spin and shows that card (not necessarily the drawn arena), and
    /// the spin only stops on the drawn arena's card, so an arena missing from the list spun forever. Here: no card is
    /// locked and the drawn arena always has one.
    /// </summary>
    public static class ArenaCards
    {
        private static bool _inside;

        /// <summary>Replaces LegacyArenaSelectorCardsProvider.Get; null = the game's own (also while we call it).</summary>
        public static ArenaCardInfo[] Get(object provider, Sprite[] sprites)
        {
            if (_inside || !ArenaHubStore.Active) return null;
            ArenaCardInfo[] cards;
            _inside = true;
            try { cards = ((LegacyArenaSelectorCardsProvider)provider).Get(sprites); }
            catch (Exception e) { Log.Error("arena draw: cards failed: " + e.Message); return null; }
            finally { _inside = false; }
            try
            {
                for (int i = 0; i < cards.Length; i++) cards[i].Locked = false;
                HMMHub hub = GameHubBehaviour.Hub;
                int target = hub.Match.ArenaIndex;
                if (!cards.Any(c => c.ArenaIndex == target))
                {
                    IGameArenaInfo arena = hub.ArenaConfig.GetArenaByIndex(target);
                    var card = new ArenaCardInfo
                    {
                        NameText = Language.Get(arena.DraftName, TranslationContext.MainMenuGui),
                        ImageSprite = sprites != null && target < sprites.Length ? sprites[target] : null,
                        ArenaIndex = target,
                        UnlockLevelText = "0",
                    };
                    cards = cards.Concat(new[] { card }).ToArray();
                    Log.Info($"arena draw: arena {target} was not in the cards, added");
                }
                Log.Info($"arena draw: {cards.Length} cards ({string.Join(", ", cards.Select(c => c.ArenaIndex.ToString()).ToArray())}), drawn {target}");
            }
            catch (Exception e) { Log.Error("arena draw: fixing the cards failed: " + e.Message); }
            return cards;
        }
    }
}
