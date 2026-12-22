using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HeavyMetalMachines.Combat;
using HeavyMetalMachines.Combat.Gadget;
using HeavyMetalMachines.Match;

namespace HmmReborn
{
    /// <summary>
    /// The lobby's car stats: max HP, acceleration and damage as percentages, for every car or per car
    /// (--reborn-car-stats="default:H,M,D;CAR:H,M,D"). Server and clients both compute max HP, so both need the same value.
    /// </summary>
    public static class CarStats
    {
        public const int MinPct = 10;
        public const int MaxPct = 300;

        private struct Pct
        {
            public int Hp, Move, Damage;
            public bool IsDefault => Hp == 100 && Move == 100 && Damage == 100;
            public override string ToString() => "hp=" + Hp + "% move=" + Move + "% dmg=" + Damage + "%";
        }

        private static readonly Pct Normal = new Pct { Hp = 100, Move = 100, Damage = 100 };
        private static Pct _default = Normal;
        private static readonly Dictionary<string, Pct> PerCar = new Dictionary<string, Pct>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<CombatData> LoggedHp = new HashSet<CombatData>();

        public static bool Active { get; private set; }

        public static void Configure(string compact)
        {
            _default = Normal;
            PerCar.Clear();
            foreach (string entry in (compact ?? "").Split(';'))
            {
                string[] kv = entry.Split(':');
                if (kv.Length != 2) continue;
                string[] nums = kv[1].Split(',');
                if (nums.Length != 3) continue;
                var pct = new Pct { Hp = Number(nums[0]), Move = Number(nums[1]), Damage = Number(nums[2]) };
                string key = kv[0].Trim();
                if (key.Equals("default", StringComparison.OrdinalIgnoreCase)) _default = pct;
                else if (key.Length > 0) PerCar[key] = pct;
            }
            Active = !_default.IsDefault || PerCar.Count > 0;
            Log.Info("car stats: every car " + _default + string.Concat(PerCar.Select(kv => ", " + kv.Key + " " + kv.Value).ToArray()));
        }

        private static int Number(string s)
        {
            int n;
            if (!int.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) n = 100;
            return Math.Max(MinPct, Math.Min(MaxPct, n));
        }

        /// <summary>By car id, then by the CharacterInfo asset name, else the default. Not a player car: 100%.</summary>
        private static Pct For(CombatObject combat)
        {
            PlayerData p = combat == null ? null : combat.Player;
            if (p == null) return Normal;
            Pct pct;
            if (PerCar.TryGetValue(p.CharacterId.ToString(CultureInfo.InvariantCulture), out pct)) return pct;
            if (p.Character != null && PerCar.TryGetValue(p.Character.name, out pct)) return pct;
            return _default;
        }

        // ------------------------------------------------------------------ hooks

        // CombatData.get_HPMax, after reading the level bonus: add the extra HP to that bonus.
        public static float LevelHpMax(float level, object combatData)
        {
            if (!Active) return level;
            var data = combatData as CombatData;
            if (data == null || data.Info == null) return level;
            Pct pct = For(data.Combat);
            if (pct.Hp == 100) return level;
            float bonus = data.Info.HPMax * (pct.Hp - 100) / 100f;
            if (LoggedHp.Add(data))
            {
                PlayerData p = data.Combat == null ? null : data.Combat.Player;
                Log.Info("car stats: " + (p != null ? p.Name : "?") + " (car " + (p != null ? p.CharacterId : -1) + ") max HP "
                         + data.Info.HPMax + " " + (bonus >= 0 ? "+" : "") + bonus.ToString("0", CultureInfo.InvariantCulture));
            }
            return level + bonus;
        }

        // CarMovement.MovementFixedUpdate: forward/back acceleration only (brakes, grip and drift keep the game's values).
        public static float ScaleAcceleration(float accel, object movement)
        {
            if (!Active) return accel;
            var m = movement as HeavyMetalMachines.Car.CarMovement;
            if (m == null) return accel;
            Pct pct = For(m.GetComponent<CombatObject>());
            return pct.Move == 100 ? accel : accel * pct.Move / 100f;
        }

        // Start of CombatController.ApplyInstant, before armour and the game's own bonuses.
        public static float ScaleDamage(float amount, object modifier, object causer)
        {
            if (!Active) return amount;
            var mod = modifier as ModifierInstance;
            var c = causer as CombatObject;
            if (mod == null || mod.Info == null || c == null || c.Player == null) return amount;
            EffectKind effect = mod.Info.Effect;
            if (effect != EffectKind.HPPureDamage && effect != EffectKind.HPPureDamageNL
                && effect != EffectKind.HPLightDamage && effect != EffectKind.HPHeavyDamage) return amount;
            if (HoldsBall(c)) return amount; // ball hits stay as they are
            Pct pct = For(c);
            if (pct.Damage == 100) return amount;
            float result = amount * pct.Damage / 100f;
            if (Entry.LogDamage)
                Log.Info("DAMAGE " + c.Player.Name + " " + effect + " " + amount.ToString("0.##", CultureInfo.InvariantCulture)
                         + " x" + pct.Damage + "% = " + result.ToString("0.##", CultureInfo.InvariantCulture));
            return result;
        }

        private static bool HoldsBall(CombatObject c)
        {
            if (c.IsCarryingBomb) return true;
            var bomb = c.BombGadget as BombGadget;
            return bomb != null && bomb.CurrentState != BombGadget.State.Disabled;
        }
    }
}
