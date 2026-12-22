using System;
using System.Collections.Generic;
using HeavyMetalMachines;
using HeavyMetalMachines.Combat;
using HeavyMetalMachines.Infra.Context;
using HeavyMetalMachines.Match;
using Pocketverse;
using UnityEngine;

namespace HmmReborn
{
    /// <summary>
    /// Server: a car that took no damage for Entry.RepairDelay seconds during the delivery phase repairs a flat amount
    /// (or a percentage of its max HP) per second until full or hit again. The game's own out-of-combat gadget slot
    /// only holds a dummy gadget nowadays. "Hit" is the game's after-damage event, which covers every HP damage kind
    /// (also shield-absorbed and self damage) but not temporary HP simply draining away.
    /// </summary>
    public class OutOfCombatRepair : MonoBehaviour
    {
        private sealed class Car
        {
            public CombatObject Combat;
            public PlayerData Player;
            public int LastHit;
            public bool Repairing;
            public bool FullLogged;
            public CombatObject.PosDamageListener Handler;
        }

        private readonly Dictionary<CombatObject, Car> _cars = new Dictionary<CombatObject, Car>();
        private int _lastNow = -1;
        private int _now;

        public static void Attach(HMMHub hub)
        {
            if (!Entry.ServerMode || Entry.RepairDelay < 0 || hub == null) return;
            if (hub.gameObject.GetComponent<OutOfCombatRepair>() != null) return;
            hub.gameObject.AddComponent<OutOfCombatRepair>();
            Log.Info("out-of-combat repair: " + Entry.RepairRate + " after " + Entry.RepairDelay + "s without damage");
        }

        private void Update()
        {
            HMMHub hub = GameHubBehaviour.Hub;
            if (hub == null || hub.Players == null || hub.State == null || hub.State.Current == null) return;
            if (hub.State.Current.StateKind != GameState.GameStateKind.Game)
            {
                Forget();
                return;
            }
            try { Tick(hub); }
            catch (Exception e)
            {
                Log.Error("out-of-combat repair failed: " + e);
                Forget();
            }
        }

        private void Tick(HMMHub hub)
        {
            _now = hub.GameTime.GetPlaybackTime();
            float dt = _lastNow < 0 ? 0f : Mathf.Max(0, _now - _lastNow) / 1000f;
            _lastNow = _now;
            bool delivery = hub.BombManager != null && hub.BombManager.CurrentBombGameState == BombScoreboardState.BombDelivery;
            int delayMs = (int)(Entry.RepairDelay * 1000f);

            foreach (PlayerData p in hub.Players.PlayersAndBots)
            {
                if (p == null || p.CharacterInstance == null) continue;
                CombatObject combat = p.CharacterInstance.GetBitComponent<CombatObject>();
                if (combat == null || combat.Data == null) continue;
                Car car;
                if (!_cars.TryGetValue(combat, out car))
                {
                    // The CombatObject survives car swaps, so one subscription per car object is enough.
                    car = new Car { Combat = combat, Player = p, LastHit = _now };
                    car.Handler = (causer, taker, mod, amount, eventId) => OnHit(car, causer);
                    combat.ListenToPosDamageTaken += car.Handler;
                    _cars[combat] = car;
                }
                car.Player = p;
                CombatData data = combat.Data;
                SpawnController spawn = combat.SpawnController;
                bool usable = delivery && combat.IsAlive() && data.HP > 0 && spawn != null && spawn.State == SpawnStateKind.Spawned;
                if (!usable)
                {
                    // Death, respawn and round changes restart the delay.
                    car.Repairing = false;
                    car.LastHit = _now;
                    continue;
                }
                int max = data.HPMax;
                if (_now - car.LastHit >= delayMs && data.HP < max && !Unhealable(combat))
                {
                    if (!car.Repairing)
                    {
                        car.Repairing = true;
                        car.FullLogged = false;
                        Log.Info("OOC start " + p.Name + " hp=" + data.HP.ToString("0") + "/" + max);
                    }
                    float rate = Entry.RepairPercentPerSecond > 0 ? max * Entry.RepairPercentPerSecond / 100f : Entry.RepairHpPerSecond;
                    data.HP = Mathf.Min(max, data.HP + rate * dt);
                    if (data.HP >= max && !car.FullLogged)
                    {
                        car.FullLogged = true;
                        Log.Info("OOC full " + p.Name + " hp=" + max);
                    }
                }
                else if (data.HP < max)
                {
                    car.Repairing = false;
                }
            }
        }

        private static bool Unhealable(CombatObject combat)
        {
            var attrs = combat.Attributes;
            return attrs != null && (attrs.CurrentStatus & StatusKind.HpUnhealable) != 0;
        }

        private void OnHit(Car car, CombatObject causer)
        {
            try
            {
                if (car.Repairing)
                {
                    string by = causer == null ? "?" : causer == car.Combat ? "itself" : causer.name;
                    CombatData d = car.Combat.Data;
                    Log.Info("OOC stop " + (car.Player != null ? car.Player.Name : "?") + " hp="
                             + (d != null ? d.HP.ToString("0") + "/" + d.HPMax : "?") + " (hit by " + by + ")");
                }
                car.Repairing = false;
                car.LastHit = _now;
                HMMHub hub = GameHubBehaviour.Hub;
                if (hub != null && hub.GameTime != null) car.LastHit = hub.GameTime.GetPlaybackTime();
            }
            catch (Exception e) { Log.Error("out-of-combat repair hit failed: " + e.Message); }
        }

        private void Forget()
        {
            foreach (Car car in _cars.Values)
            {
                try { if (car.Combat != null) car.Combat.ListenToPosDamageTaken -= car.Handler; } catch { }
            }
            _cars.Clear();
            _lastNow = -1;
        }
    }
}
