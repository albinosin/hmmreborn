using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using ClientAPI.Objects;
using HeavyMetalMachines;
using Pocketverse;
using UniRx;
using UnityEngine;
using UnityEngine.Networking;
using CharacterBag = HeavyMetalMachines.Swordfish.Player.CharacterBag;
using HeavyMetalMachines.Matches.Models;

namespace HmmReborn
{
    /// <summary>
    /// The game's profile screen (wins, defeats, most played cars, matches by role, kills, damage...) reads
    /// UserInfo.Characters, one ClientAPI Character per car whose Bag is a CharacterBag. Offline that list was empty;
    /// each time the main menu shows, it is rebuilt from ArenaHub's /me/game-profile (totals per car stored on the server).
    /// </summary>
    public static class Profile
    {
        [Serializable]
        private class CarDto
        {
            public int car, matches, victories, defeats, kills, deaths, damage, repair, distance, boosts, tackled, dropped, delivered;
        }

        private static bool _busy;

        public static void Refresh()
        {
            if (_busy || !ArenaHubStore.Active) return;
            _busy = true;
            MainThreadDispatcher.StartCoroutine(Run());
        }

        private static IEnumerator Run()
        {
            UnityWebRequest req = null;
            try { req = ArenaHubStore.Begin("GET", "/me/game-profile"); }
            catch (Exception e) { Log.Error("ArenaHub profile: " + e.Message); }
            if (req == null) { _busy = false; yield break; }
            using (req)
            {
                yield return req.SendWebRequest();
                try { Apply(Parse(ArenaHubStore.Finish(req))); }
                catch (Exception e) { Log.Error("ArenaHub profile: " + e.Message); }
            }
            _busy = false;
        }

        /// <summary>"cars":[{...},{...}]: each flat object is read alone (JsonUtility leaves nested mod types empty).</summary>
        private static Dictionary<int, CarDto> Parse(string text)
        {
            var cars = new Dictionary<int, CarDto>();
            int at = text.IndexOf("\"cars\":[", StringComparison.Ordinal);
            if (at < 0) return cars;
            int end = text.IndexOf(']', at);
            for (int i = text.IndexOf('{', at); i >= 0 && i < end; i = text.IndexOf('{', i + 1))
            {
                int close = text.IndexOf('}', i);
                if (close < 0) break;
                var c = JsonUtility.FromJson<CarDto>(text.Substring(i, close - i + 1));
                if (c != null) cars[c.car] = c;
            }
            return cars;
        }

        private static void Apply(Dictionary<int, CarDto> stats)
        {
            var hub = GameHubBehaviour.Hub;
            if (hub == null || hub.User == null || hub.InventoryColletion == null) return;
            var all = hub.InventoryColletion.AllCharactersByCharacterId;
            if (all == null || all.Count == 0) return;
            long playerId = hub.User.PlayerSF != null ? hub.User.PlayerSF.Id : 0;
            var list = new List<Character>();
            int matches = 0;
            foreach (var car in all)
            {
                CarDto s;
                stats.TryGetValue(car.Key, out s);
                var bag = new CharacterBag
                {
                    PlayerId = playerId,
                    CharacterId = car.Value.Id,
                };
                if (s != null)
                {
                    bag.MatchesCount = s.matches;
                    bag.WinsCount = s.victories;
                    bag.DefeatsCount = s.defeats;
                    bag.KillsCount = s.kills;
                    bag.DeathsCount = s.deaths;
                    bag.TotalDamage = s.damage;
                    bag.TotalRepair = s.repair;
                    bag.TravelledDistance = s.distance;
                    bag.SpeedBoostCount = s.boosts;
                    bag.BombStolenCount = s.tackled;
                    bag.BombLostCount = s.dropped;
                    bag.BombDeliveredCount = s.delivered;
                    matches += s.matches;
                }
                list.Add(new Character { Id = car.Key, PlayerId = playerId, Name = car.Value.Name, Bag = bag.ToString() });
            }
            hub.User.Characters = list.ToArray();
            Log.Info($"ArenaHub profile: {stats.Count} cars played, {matches} matches");
        }
            // ------------------------------------------------------------------ "Partidas" tab

        [Serializable]
        private class MatchDto
        {
            public int matchId, arena;
            public string startedAt, endedAt, car, result;
        }

        /// <summary>
        /// The profile's "Partidas" tab (MainMenuProfileMatches.LoadHistoryData) asked the official backend for the
        /// MatchHistory inventory's newest items and spun forever offline. Skipped: the window gets ArenaHub's matches
        /// as the same items (MatchHistoryItemBag) through its own success callback.
        /// </summary>
        public static bool LoadHistoryWindow(object window)
        {
            if (!ArenaHubStore.Active || window == null) return false;
            const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var type = window.GetType();
            if (type.GetField("_dataLoaded", F)?.GetValue(window) is bool loaded && loaded) return true;
            int max = type.GetField("GridPoolQuantity", F)?.GetValue(window) is int q && q > 0 ? q : 20;
            MainThreadDispatcher.StartCoroutine(FillHistoryWindow(window, max));
            return true;
        }

        private static IEnumerator FillHistoryWindow(object window, int count)
        {
            var items = new List<Item>();
            UnityWebRequest req = null;
            try { req = ArenaHubStore.Begin("GET", "/me/matches?decided=true&take=" + Math.Min(count, 100)); }
            catch (Exception e) { Log.Error("ArenaHub history: " + e.Message); }
            if (req != null)
            {
                using (req)
                {
                    yield return req.SendWebRequest();
                    try
                    {
                        string text = ArenaHubStore.Finish(req);
                        var all = GameHubBehaviour.Hub.InventoryColletion;
                        long playerId = GameHubBehaviour.Hub.User.PlayerSF != null ? GameHubBehaviour.Hub.User.PlayerSF.Id : 0;
                        for (int i = text.IndexOf('{'); i >= 0; i = text.IndexOf('{', i + 1))
                        {
                            int close = text.IndexOf('}', i);
                            if (close < 0) break;
                            var m = JsonUtility.FromJson<MatchDto>(text.Substring(i, close - i + 1));
                            int car;
                            if (m == null || (m.result != "win" && m.result != "loss") || !int.TryParse(m.car, out car)) continue;
                            if (!all.AllCharactersByCharacterId.ContainsKey(car)) continue;
                            Guid carId = all.AllCharactersByCharacterId[car].Id;
                            var skin = all.GetDefaultSkin(carId);
                            DateTime when;
                            try { when = DateTime.Parse(string.IsNullOrEmpty(m.endedAt) ? m.startedAt : m.endedAt, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal); }
                            catch { when = DateTime.UtcNow; }
                            var bag = new HeavyMetalMachines.Swordfish.Player.MatchHistoryItemBag
                            {
                                PlayerId = playerId,
                                CharacterId = car,
                                SkinId = (skin != null ? skin.Id : Guid.Empty).ToString(),
                                MatchId = m.matchId.ToString(),
                                GameMode = 0, // MatchKind.PvP
                                MatchResult = m.result == "win" ? 1 : 0, // MatchData.MatchResult
                                Date = when.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture),
                                ArenaIndex = m.arena,
                                AlliesPlayerIds = new long[0],
                                EnemiesPlayerIds = new long[0],
                            };
                            items.Add(new Item { Id = m.matchId, Bag = bag.ToString() });
                        }
                        Log.Info($"ArenaHub history: {items.Count} matches for the profile");
                    }
                    catch (Exception e) { Log.Error("ArenaHub history: " + e.Message); }
                }
            }
            try
            {
                const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                window.GetType().GetMethod("ClientApiInventoryOnGetMatchHistorySuccess", F)?.Invoke(window, new object[] { null, items.ToArray() });
            }
            catch (Exception e) { Log.Error("ArenaHub history: window: " + (e.InnerException ?? e).Message); }
        }

        /// <summary>
        /// SwordfishMatchRecordProvider.Get (the profile's match list) read an inventory of the official backend and never
        /// answered offline (endless spinner). Now: the player's last finished matches from ArenaHub's /me/matches.
        /// </summary>
        public static UniRx.IObservable<MatchRecord[]> MatchRecords(int count)
        {
            if (!ArenaHubStore.Active) return null;
            var result = new AsyncSubject<MatchRecord[]>();
            MainThreadDispatcher.StartCoroutine(FetchMatches(Math.Max(1, Math.Min(count, 100)), result));
            return result;
        }

        private static IEnumerator FetchMatches(int count, AsyncSubject<MatchRecord[]> result)
        {
            var records = new List<MatchRecord>();
            UnityWebRequest req = null;
            try { req = ArenaHubStore.Begin("GET", "/me/matches?decided=true&take=" + count); }
            catch (Exception e) { Log.Error("ArenaHub history: " + e.Message); }
            if (req != null)
            {
                using (req)
                {
                    yield return req.SendWebRequest();
                    try
                    {
                        string text = ArenaHubStore.Finish(req);
                        var all = GameHubBehaviour.Hub.InventoryColletion;
                        for (int i = text.IndexOf('{'); i >= 0; i = text.IndexOf('{', i + 1))
                        {
                            int close = text.IndexOf('}', i);
                            if (close < 0) break;
                            var m = JsonUtility.FromJson<MatchDto>(text.Substring(i, close - i + 1));
                            int car;
                            if (m == null || (m.result != "win" && m.result != "loss") || !int.TryParse(m.car, out car)) continue;
                            if (!all.AllCharactersByCharacterId.ContainsKey(car)) continue;
                            Guid carId = all.AllCharactersByCharacterId[car].Id;
                            string icon = null;
                            try
                            {
                                var skin = all.GetDefaultSkin(carId);
                                icon = HeavyMetalMachines.Frontend.HudUtils.GetCarSkinSpriteName(all, carId, skin != null ? skin.Id : Guid.Empty);
                            }
                            catch { }
                            DateTime when;
                            try { when = DateTime.Parse(string.IsNullOrEmpty(m.endedAt) ? m.startedAt : m.endedAt, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal); }
                            catch { when = DateTime.UtcNow; }
                            records.Add(new MatchRecord
                            {
                                PlayedCharacterId = carId,
                                PlayedCharacterWithSkinIconName = icon,
                                ArenaIndex = m.arena,
                                GameMode = GameMode.PvP,
                                Result = m.result == "win" ? MatchResult.Victory : MatchResult.Defeat,
                                AcquiredMedal = MatchMedal.None,
                                DateTimeUtc = when,
                            });
                        }
                        Log.Info($"ArenaHub history: {records.Count} matches");
                    }
                    catch (Exception e) { Log.Error("ArenaHub history: " + e.Message); }
                }
            }
            result.OnNext(records.ToArray());
            result.OnCompleted();
        }
    }
}
