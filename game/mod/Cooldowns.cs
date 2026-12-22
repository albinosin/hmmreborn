using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HeavyMetalMachines;
using HeavyMetalMachines.Combat;
using HeavyMetalMachines.Combat.Gadget;
using HeavyMetalMachines.Combat.GadgetScript;
using HeavyMetalMachines.Match;
using UnityEngine;

namespace HmmReborn
{
    /// <summary>
    /// The lobby's "ability cooldowns" (--reborn-cooldown=SECONDS on server and clients): the three weapons and the boost
    /// of every car recharge in that time; the game's cooldown reductions still apply on top. Classic gadgets keep a
    /// per-car Upgradeable copy of the cooldown (changed here; the shared GadgetInfo is never touched); scripted gadgets
    /// read theirs through StartCooldownBlock.GetCooldown (hook ScriptCooldown).
    /// </summary>
    public static class Cooldowns
    {
        private static readonly FieldInfo CooldownField =
            typeof(GadgetBehaviour).GetField("_cooldown", BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly GadgetSlot[] AbilitySlots =
            { GadgetSlot.CustomGadget0, GadgetSlot.CustomGadget1, GadgetSlot.CustomGadget2, GadgetSlot.BoostGadget };

        private static readonly HashSet<int> MatchCars = new HashSet<int>();
        private static float _next;

        private static bool On => Entry.Cooldown > 0f;

        /// <summary>Every frame of the Game state from CarSwap (both sides); does its work every 0.5 s.</summary>
        public static void Enforce(HMMHub hub)
        {
            if (!On || hub == null || hub.Players == null || Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 0.5f;
            float target = Entry.Cooldown;
            foreach (PlayerData p in hub.Players.PlayersAndBots)
            {
                if (p == null || p.CharacterInstance == null) continue;
                CombatObject combat = p.CharacterInstance.GetBitComponent<CombatObject>();
                if (combat == null || combat.Id == null) continue;
                if (MatchCars.Add(combat.Id.ObjId))
                    Log.Info("cooldowns " + target.ToString("0.##", CultureInfo.InvariantCulture) + "s for " + p.Name + " (car " + combat.Id.ObjId + ")");
                foreach (GadgetSlot slot in AbilitySlots) Apply(combat.GetGadget(slot), target);
            }
        }

        /// <summary>
        /// Re-checked continuously so cars rebuilt by a /car swap get the value too. Level 0 makes the getter return
        /// Value. When the in-match upgrade shop is on, a bought cooldown upgrade raises the level; forcing it back to 0
        /// every half second would silently undo the purchase, so then only the base value is set and the level is left
        /// to the shop.
        /// </summary>
        private static void Apply(GadgetBehaviour gadget, float target)
        {
            if (gadget == null || CooldownField == null) return;
            var up = CooldownField.GetValue(gadget) as Upgradeable;
            if (up == null) return;
            bool keepLevel = Entry.Upgrades;
            if (up.Value == target && (keepLevel || up.Level == 0)) return;
            up.Value = target;
            if (!keepLevel) up.Level = 0;
        }

        // StartCooldownBlock.GetCooldown(baseCooldown, context): baseCooldown replaced for the ability slots of match cars.
        public static float ScriptCooldown(float cooldown, object context)
        {
            if (!On || MatchCars.Count == 0) return cooldown;
            var ctx = context as IHMMGadgetContext;
            if (ctx == null) return cooldown;
            var owner = ctx.Owner as CombatObject;
            if (owner == null || owner.Id == null || !MatchCars.Contains(owner.Id.ObjId)) return cooldown;
            int slot = ctx.Id;
            foreach (GadgetSlot s in AbilitySlots)
                if ((int)s == slot) return Entry.Cooldown;
            return cooldown; // emotes, quick chat and the rest keep their own
        }

        /// <summary>A new match (loading screen) forgets the cars of the previous one.</summary>
        internal static void Reset() => MatchCars.Clear();
    }
}
