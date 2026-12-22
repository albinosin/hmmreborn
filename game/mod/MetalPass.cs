using System;
using System.Collections.Generic;
using System.Linq;
using Assets.ClientApiObjects;
using ClientAPI;
using HeavyMetalMachines.DataTransferObjects.Battlepass;
using HeavyMetalMachines.DataTransferObjects.Progression;
using HeavyMetalMachines.DataTransferObjects.Result;
using HeavyMetalMachines.Infra.ScriptableObjects;
using Pocketverse;
using UnityEngine;

namespace HmmReborn
{
    /// <summary>
    /// Metal Pass (battle pass) backed by ArenaHub: offline its purchases and reward claims went to dead Swordfish services
    /// and the progress never changed. Premium and levels are bought in the game's own buy window (the purchase goes
    /// through ArenaHubStore.Buy, which sends it here when that window was opened by the pass); claims give the level's
    /// reward from the game's level table (Fame, HC, items) on the API; the progress (XP, premium, claimed levels) comes
    /// from the API. Only when the ArenaHub launcher started the game (ArenaHubStore.Active).
    /// </summary>
    public static class MetalPass
    {
        private enum Intent { None, Premium, Levels }

        private static Intent _pending, _window;
        private static int _pendingLevels, _windowLevels;
        private static Guid _windowItem;

        // ---- the pass opened the buy window (prologues: the methods run on as usual)

        public static void PremiumRequested() { _pending = Intent.Premium; }

        public static void LevelsRequested(int levels) { _pending = Intent.Levels; _pendingLevels = levels; }

        /// <summary>ItemBuyWindow.ShowBuyWindow: remembers which item this window sells and whether the pass opened it.</summary>
        public static void BuyWindowShown(IItemType item, int quantity)
        {
            _window = _pending;
            _windowLevels = _pending == Intent.Levels ? Math.Max(_pendingLevels, quantity) : 0;
            _windowItem = item != null ? item.Id : Guid.Empty;
            _pending = Intent.None;
        }

        /// <summary>From ArenaHubStore.Buy. True = it was a pass purchase and it went through (throws with the API's message).</summary>
        public static bool TryBuy(Guid item, string currency)
        {
            if (_window == Intent.None || item != _windowItem) return false;
            Intent what = _window;
            _window = Intent.None;
            if (what == Intent.Premium)
            {
                Log.Info("ArenaHub pass: buying premium with " + currency);
                ArenaHubStore.Post("/store/pass/premium", "{\"currency\":\"" + currency + "\"}");
            }
            else
            {
                var levels = Levels();
                var progress = Progress();
                if (levels == null || progress == null) throw new Exception("Metal Pass ainda não carregou");
                int now = Config().GetLevelForXp(Math.Max(progress.CurrentXp, ArenaHubStore.PassXp));
                int target = Math.Min(now + Math.Max(1, _windowLevels), levels.Length - 1);
                int xp = levels[target].XP;
                Log.Info($"ArenaHub pass: buying {_windowLevels} level(s), {now} -> {target} (xp {xp}) with {currency}");
                ArenaHubStore.Post("/store/pass/levels", "{\"levels\":" + Math.Max(1, _windowLevels) + ",\"xp\":" + xp + ",\"currency\":\"" + currency + "\"}");
            }
            Apply();
            return true;
        }

        // ---- reward claims (replace BattlepassCustomWS.ClaimRewards / ClaimAllRewards)

        public static bool Claim(object state, int level, bool premium,
            SwordfishClientApi.ParameterizedCallback<string> ok, SwordfishClientApi.ErrorCallback error) =>
            ClaimMany(state, new List<KeyValuePair<int, bool>> { new KeyValuePair<int, bool>(level, premium) }, ok, error);

        public static bool ClaimAll(object state, List<ClaimRewardInfo> infos,
            SwordfishClientApi.ParameterizedCallback<string> ok, SwordfishClientApi.ErrorCallback error) =>
            ClaimMany(state, (infos ?? new List<ClaimRewardInfo>()).Select(i => new KeyValuePair<int, bool>(i.ClaimIndex, i.IsPremium)).ToList(), ok, error);

        private static bool ClaimMany(object state, List<KeyValuePair<int, bool>> claims,
            SwordfishClientApi.ParameterizedCallback<string> ok, SwordfishClientApi.ErrorCallback error)
        {
            if (!ArenaHubStore.Active) return false;
            try
            {
                var levels = Levels();
                if (levels == null) throw new Exception("Metal Pass ainda não carregou");
                foreach (var c in claims)
                {
                    if (c.Key < 0 || c.Key >= levels.Length) continue;
                    ProgressionReward reward = c.Value ? levels[c.Key].PremiumRewards : levels[c.Key].FreeRewards;
                    int fame = 0, hc = 0;
                    var items = new List<string>();
                    int amount;
                    switch (reward.Kind)
                    {
                        case ProgressionInfo.RewardKind.SoftCurrency: if (int.TryParse(reward.Argument, out amount)) fame = amount; break;
                        case ProgressionInfo.RewardKind.HardCurrency: if (int.TryParse(reward.Argument, out amount)) hc = amount; break;
                        case ProgressionInfo.RewardKind.ItemType:
                        case ProgressionInfo.RewardKind.SkinPurchasePermission:
                            try { items.Add(new Guid(reward.Argument).ToString("D")); } catch { }
                            break;
                    }
                    Log.Info($"ArenaHub pass: claiming level {c.Key} {(c.Value ? "premium" : "free")}: {reward.Kind} {reward.Argument}");
                    ArenaHubStore.Post("/store/pass/claim", "{\"level\":" + c.Key + ",\"premium\":" + (c.Value ? "true" : "false") +
                        ",\"fame\":" + fame + ",\"hc\":" + hc + ",\"items\":[" + string.Join(",", items.Select(i => "\"" + i + "\"").ToArray()) + "]}");
                }
                Apply();
                ArenaHubStore.GetBalance(UnityEngine.Object.FindObjectOfType<SwordfishStore>(), null); // the Fame/HC just won
                var success = new ClaimRewardsSuccess { ItemAddResults = new List<ItemAddResult>() };
                ok?.Invoke(state, new NetResult { Success = true, Msg = success.ToString() }.ToString());
            }
            catch (Exception e)
            {
                Log.Error("ArenaHub pass: claim failed: " + e.Message);
                Apply();
                error?.Invoke(state, e);
            }
            return true;
        }

        // ---- progress from the API

        private static BattlepassConfig Config() => GameHubBehaviour.Hub.SharedConfigs.Battlepass;

        private static ProgressionLevel[] Levels()
        {
            var hub = GameHubBehaviour.Hub;
            return hub == null || hub.SharedConfigs == null ? null : hub.SharedConfigs.Battlepass.Levels;
        }

        private static BattlepassProgressScriptableObject Holder() =>
            Resources.FindObjectsOfTypeAll<BattlepassProgressScriptableObject>().FirstOrDefault(s => s.Progress != null);

        private static BattlepassProgress Progress() => Holder()?.Progress;

        /// <summary>Puts the ArenaHub progress into the game's (and tells the pass screens).</summary>
        public static void Apply()
        {
            if (!ArenaHubStore.Active) return;
            try
            {
                var holder = Holder();
                var levels = Levels();
                if (holder == null || levels == null || !ArenaHubStore.HasState) return;
                BattlepassProgress p = holder.Progress;
                p.CurrentXp = ArenaHubStore.PassXp;
                p.Level = Config().GetLevelForXp(p.CurrentXp);
                if (ArenaHubStore.PassPremium && !p.HasPremium()) { p.PremiumPurchaseDate = DateTime.UtcNow; p.PremiumPurchaseXp = p.CurrentXp; }
                if (!ArenaHubStore.PassPremium) p.PremiumPurchaseDate = DateTime.MinValue;
                p.FreeLevelsClaimed = Flags(levels.Length, ArenaHubStore.PassFreeClaimed);
                p.PremiumLevelsClaimed = Flags(levels.Length, ArenaHubStore.PassPremiumClaimed);
                p.MissionProgresses = ArenaHubStore.PassMissions.Select(m => new MissionProgress
                {
                    MissionIndex = m.index, Seen = m.seen,
                    CurrentProgressValue = (m.values ?? new float[0]).Select(v => new MissionProgressValue { CurrentValue = v }).ToArray(),
                }).ToList();
                p.MissionsCompleted = ArenaHubStore.PassMissionsDone.Select(m => new MissionCompleted
                {
                    MissionIndex = m.index, ObjectiveCompletedIndex = m.objective, CurrentProgressValue = new MissionProgressValue[0],
                }).ToList();
                holder.UpdateBattlepassProgress(p);
                Log.Info($"ArenaHub pass: xp {p.CurrentXp} level {p.Level} premium {p.HasPremium()}");
            }
            catch (Exception e)
            {
                Log.Error("ArenaHub pass: apply failed: " + e.Message);
            }
        }

        // ---- season and missions

        /// <summary>Replaces SkipSwordfishGetBattlepassSeasonProvider.GetSeason (offline: MinValue..MaxValue, so the pass
        /// showed "2912101 dias"): the season dates from the API. Null = the game's own.</summary>
        public static HeavyMetalMachines.Battlepass.BattlepassSeason Season()
        {
            if (!ArenaHubStore.Active || !ArenaHubStore.HasState) return null;
            DateTime? start = ArenaHubStore.SeasonStart, end = ArenaHubStore.SeasonEnd;
            if (start == null || end == null) return null;
            return new HeavyMetalMachines.Battlepass.BattlepassSeason { StartSeasonDateTime = start.Value, EndSeasonDateTime = end.Value };
        }

        /// <summary>Replaces BattlepassCustomWS.MarkMissionsAsSeen (the "new missions" mark): true = handled.</summary>
        public static bool MissionsSeen(object state, SwordfishClientApi.ParameterizedCallback<string> ok, SwordfishClientApi.ErrorCallback error)
        {
            if (!ArenaHubStore.Active) return false;
            try
            {
                ArenaHubStore.Post("/store/pass/missions/seen", "{}");
                Apply();
                // BattlepassComponent.OnMarkMissionsSuccess hands Msg to UserInfo.SetBattlepassProgress: it must be the
                // progress (empty = null progress, and the pass screens break).
                BattlepassProgress progress = Progress();
                if (progress == null) throw new Exception("Metal Pass ainda não carregou");
                ok?.Invoke(state, new NetResult { Success = true, Msg = progress.ToString() }.ToString());
            }
            catch (Exception e)
            {
                Log.Error("ArenaHub pass: missions seen failed: " + e.Message);
                error?.Invoke(state, e);
            }
            return true;
        }

        private static bool[] Flags(int n, int[] set)
        {
            var flags = new bool[n];
            foreach (int i in set) if (i >= 0 && i < n) flags[i] = true;
            return flags;
        }
    }
}
