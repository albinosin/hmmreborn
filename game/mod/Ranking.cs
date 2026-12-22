using System;
using System.Collections.Generic;
using System.Linq;
using ClientAPI;
using System.Reflection;
using HeavyMetalMachines.CompetitiveMode.DataTransferObjects.Players;
using HeavyMetalMachines.CompetitiveMode.Divisions;
using HeavyMetalMachines.CompetitiveMode.Players;
using HeavyMetalMachines.Social.DataTransferObjects;
using HeavyMetalMachines.CompetitiveMode.DataTransferObjects.Ranking;
using Pocketverse;
using UniRx;
using UnityEngine;

namespace HmmReborn
{
    /// <summary>
    /// The ranking screen (Ranqueada > Ranking): its global and friends lists asked Hoplon's custom web services
    /// GetCompetitiveGlobalRanking / GetCompetitivePlayersRanking. Here they come from the HmmReborn API (GET /ranking),
    /// which scores players by their matches and cuts the score into the game's offline divisions.
    /// </summary>
    internal static class Ranking
    {
        [Serializable] private class MeDto { public int me; }
        [Serializable] private class EntryDto { public int id; public string username; public int position; public int score; public int division; public int subdivision; public int level; }

        public static void Global(object state, string args, SwordfishClientApi.ParameterizedCallback<string> cb, SwordfishClientApi.ErrorCallback err)
        {
            int top = 100;
            try { top = Math.Max(1, ((GlobalRankingParameters)(Hoplon.Serialization.JsonSerializeable<GlobalRankingParameters>)args).NumberOfPlayers); }
            catch (Exception e) { Log.Error("ranking: global args: " + e.Message); }
            Fetch("/ranking?top=" + top, "global", state, cb, err);
        }

        public static void Players(object state, string args, SwordfishClientApi.ParameterizedCallback<string> cb, SwordfishClientApi.ErrorCallback err)
        {
            long[] ids = new long[0];
            try { ids = ((PlayersRankingParameters)(Hoplon.Serialization.JsonSerializeable<PlayersRankingParameters>)args).PlayersIds ?? ids; }
            catch (Exception e) { Log.Error("ranking: players args: " + e.Message); }
            long mine = LocalPlayerId();
            // The local player comes as their game id (PlayerSF.Id), friends as their API id.
            string list = string.Join(",", ids.Where(i => i != mine && i > 0 && i < int.MaxValue).Select(i => i.ToString()).ToArray());
            Fetch("/ranking?self=true&ids=" + list, "amigos", state, cb, err);
        }

        /// <summary>GetPlayerCompetitiveState / GetPlayersCompetitiveState: each player's rank, from the same scores.</summary>
        public static void States(bool many, object state, string args, SwordfishClientApi.ParameterizedCallback<string> cb, SwordfishClientApi.ErrorCallback err)
        {
            long mine = LocalPlayerId();
            var ids = new List<long>();
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(
                         System.Text.RegularExpressions.Regex.Replace(args ?? "", @"""SeasonId""\s*:\s*-?\d+", ""), @"-?\d+"))
                ids.Add(long.Parse(m.Value));
            string list = string.Join(",", ids.Where(i => i != mine && i > 0 && i < int.MaxValue).Select(i => i.ToString()).ToArray());
            MainThreadDispatcher.StartCoroutine(Friends.Call("GET", "/ranking?self=true&ids=" + list, null, text =>
            {
                int me = JsonUtility.FromJson<MeDto>(text).me;
                var byId = new Dictionary<long, EntryDto>();
                foreach (var r in JsonArray.Read<EntryDto>(text, "players")) byId[r.id == me ? mine : r.id] = r;
                var states = new List<SerializablePlayerCompetitiveState>();
                foreach (long id in ids)
                {
                    EntryDto r;
                    byId.TryGetValue(id, out r);
                    var rank = new SerializableCompetitiveRank { Score = r?.score ?? 0, Division = r?.division ?? 0, Subdivision = r?.subdivision ?? 0 };
                    states.Add(new SerializablePlayerCompetitiveState
                    {
                        PlayerId = id,
                        Status = SerializablePlayerCompetitiveStatus.Ranked,
                        CurrentRank = rank,
                        HighestRank = new SerializableCompetitiveRank { Score = rank.Score, Division = rank.Division, Subdivision = rank.Subdivision },
                        CalibrationMatchesResults = new bool[0],
                    });
                }
                Log.Info("ranking: estado de " + states.Count + " jogador(es)");
                cb?.Invoke(state, many
                    ? new SerializablePlayerCompetitiveStateCollection { States = states.ToArray() }.ToString()
                    : (states.Count > 0 ? states[0] : new SerializablePlayerCompetitiveState { CalibrationMatchesResults = new bool[0] }).ToString());
            }, e => { Log.Error("ranking: estado: " + e.Message); err?.Invoke(state, e); }));
        }

        /// <summary>GetPlayerProfileInfo (player tooltip / mini profile): name, level and rank from the API; no team, no car stats.</summary>
        public static void Profile(object state, string args, SwordfishClientApi.ParameterizedCallback<string> cb, SwordfishClientApi.ErrorCallback err)
        {
            long id; long.TryParse((args ?? "").Trim('"'), out id);
            long mine = LocalPlayerId();
            string query = id == mine ? "/ranking?self=true&ids=" : "/ranking?ids=" + id;
            MainThreadDispatcher.StartCoroutine(Friends.Call("GET", query, null, text =>
            {
                EntryDto r = JsonArray.Read<EntryDto>(text, "players").FirstOrDefault();
                if (r == null) { err?.Invoke(state, new Exception("jogador " + id + " não encontrado")); return; }
                var rank = new SerializableCompetitiveRank { Score = r.score, Division = r.division, Subdivision = r.subdivision };
                var info = new SerializablePlayerProfileInfo
                {
                    PlayerInfo = new SerializablePlayerInfo
                    {
                        PlayerId = id, PlayerNickname = r.username, PlayerTag = r.id, PlayerLevel = Math.Max(1, r.level),
                        UniversalId = id == mine ? (GameHubBehaviour.Hub?.User?.UniversalId ?? "") : "arenahub:" + r.id,
                        PublisherId = 1, // Steam: shows the nickname, no platform user name lookup
                    },
                    PlayerCompetitiveState = new SerializablePlayerCompetitiveState
                    {
                        PlayerId = id, Status = SerializablePlayerCompetitiveStatus.Ranked, CurrentRank = rank,
                        HighestRank = new SerializableCompetitiveRank { Score = r.score, Division = r.division, Subdivision = r.subdivision },
                        CalibrationMatchesResults = new bool[0],
                    },
                    PlayerCharactersStats = new SerializablePlayerProfileCharacterStats[0],
                };
                Log.Info("ranking: perfil de " + r.username);
                cb?.Invoke(state, info.ToString());
            }, e => { Log.Error("ranking: perfil: " + e.Message); err?.Invoke(state, e); }));
        }

        /// <summary>FilterRankingForCrossplay: with crossplay off it kept only PlayStation players (empty list on PC); keep everyone.</summary>
        public static PlayerCompetitiveRankingPosition[] KeepAll(object self, PlayerCompetitiveRankingPosition[] list) => list;

        private static void Fetch(string path, string what, object state, SwordfishClientApi.ParameterizedCallback<string> cb, SwordfishClientApi.ErrorCallback err)
        {
            MainThreadDispatcher.StartCoroutine(Friends.Call("GET", path, null, text =>
            {
                int me = JsonUtility.FromJson<MeDto>(text).me;
                var rows = new List<SerializablePlayerCompetitiveRankingPosition>();
                foreach (var r in JsonArray.Read<EntryDto>(text, "players"))
                {
                    bool isMe = r.id == me;
                    rows.Add(new SerializablePlayerCompetitiveRankingPosition
                    {
                        PlayerId = isMe ? LocalPlayerId() : r.id,
                        UniversalId = isMe ? (GameHubBehaviour.Hub?.User?.UniversalId ?? "") : "arenahub:" + r.id,
                        PlayerName = r.username,
                        Position = r.position,
                        PlayerTag = r.id, // unique: the game keys each row's context menu by tag
                        Publisher = "steam",
                        IsCrossplayEnable = false,
                        Rank = new SerializableCompetitiveRank { Score = r.score, Division = r.division, Subdivision = r.subdivision },
                    });
                }
                Log.Info("ranking: " + what + ": " + rows.Count + " jogadores");
                cb?.Invoke(state, new SerializablePlayerCompetitiveRankingPositionCollection { RankingsPositions = rows.ToArray() }.ToString());
            }, e => { Log.Error("ranking: " + what + ": " + e.Message); err?.Invoke(state, e); }));
        }

        // ---------- ranking list screen (CompetitiveRankingListPresenter) ----------

        /// <summary>UpdateNicknames: the names already come from the API; skip the per-player nickname lookup.</summary>
        public static UniRx.IObservable<PlayerCompetitiveRankingPosition[]> SkipNicknames(object self, PlayerCompetitiveRankingPosition[] ranks)
        {
            Log.Info("ranking: lista com " + (ranks?.Length ?? 0) + " jogadores");
            return Observable.Return(ranks ?? new PlayerCompetitiveRankingPosition[0]);
        }

        private static readonly FieldInfo DivisionsField = typeof(HeavyMetalMachines.CompetitiveMode.View.Ranking.CompetitiveRankingListPresenter)
            .GetField("_getCompetitiveDivisions", BindingFlags.Instance | BindingFlags.NonPublic);

        /// <summary>AddRankingsToScroller: keep every rank inside the season's divisions (the badge looks them up by index). Never skips.</summary>
        public static bool BeforeScroller(object self, PlayerCompetitiveRankingPosition[] ranks)
        {
            try
            {
                var divisions = (DivisionsField?.GetValue(self) as IGetCompetitiveDivisions)?.Get();
                int n = divisions?.Length ?? 0;
                Log.Info("ranking: temporada com " + n + " divisões");
                if (ranks == null) return false;
                foreach (var r in ranks)
                {
                    if (r?.Rank == null) continue;
                    if (n == 0) { r.Rank.TopPlacementPosition = (int)r.Position; continue; } // no divisions: use the top badge
                    r.Rank.Division = Mathf.Clamp(r.Rank.Division, 0, n - 1);
                    int subs = divisions[r.Rank.Division]?.Subdivisions?.Length ?? 0;
                    r.Rank.Subdivision = subs > 0 ? Mathf.Clamp(r.Rank.Subdivision, 0, subs - 1) : 0;
                }
            }
            catch (Exception e) { Log.Error("ranking: divisões: " + e); }
            return false;
        }

        public static void Trace(string step) => Log.Info("ranking: " + step);

        private static long LocalPlayerId()
        {
            var u = GameHubBehaviour.Hub?.User;
            return u?.PlayerSF != null ? u.PlayerSF.Id : -1;
        }
    }
}
