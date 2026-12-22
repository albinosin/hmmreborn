using System;
using System.Collections.Generic;
using System.Reflection;
using HeavyMetalMachines.CompetitiveMode.Matchmaking;
using HeavyMetalMachines.CompetitiveMode.Seasons;
using HeavyMetalMachines.CompetitiveMode.View.Matches;
using HeavyMetalMachines.CompetitiveMode.View.Matchmaking;
using HeavyMetalMachines.Matchmaking.Configuration;
using HeavyMetalMachines.Storyteller.Presenting;
using UniRx;
using UnityEngine;

namespace HmmReborn
{
    /// <summary>
    /// Main-menu screens that waited on Hoplon's server and broke offline:
    /// - Ranqueada "Agenda": the window asked for the ranked queue periods of the region and waited forever. Here it gets
    ///   a configuration with no periods (HmmReborn has no ranked queue yet): the days show as closed.
    /// - Espectador: the running-matches search answers null and CreateMatchesInfo threw; here an empty list.
    /// </summary>
    public static class RankedSchedule
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly MethodInfo InitDays = typeof(CompetitiveQueuePeriodsPresenter).GetMethod("InitializeQueueDays", Any);

        // ---------- season and schedule from the server (GET /ranked/config) ----------

        [Serializable] private class PeriodDto { public string open; public string close; }
        [Serializable] private class ConfigDto { public long seasonId; public string seasonStart; public string seasonEnd; public bool queueEnabled; }

        private static ConfigDto _config;
        private static List<QueuePeriod> _periods;
        private static float _fetchedAt = -999f;

        /// <summary>The server's ranked config; fetched once (blocking, it is small) and again every 10 minutes.</summary>
        private static bool Load()
        {
            if (!ArenaHubStore.Active) return false;
            if (_config != null && Time.realtimeSinceStartup - _fetchedAt < 600f) return true;
            try
            {
                string text = ArenaHubStore.Request("GET", "/ranked/config");
                var cfg = JsonUtility.FromJson<ConfigDto>(text);
                var periods = new List<QueuePeriod>();
                foreach (var p in JsonArray.Read<PeriodDto>(text, "periods"))
                    periods.Add(new QueuePeriod { OpenDateTimeUtc = Utc(p.open), CloseDateTimeUtc = Utc(p.close) });
                _config = cfg; _periods = periods; _fetchedAt = Time.realtimeSinceStartup;
                Log.Info("ranked: temporada " + cfg.seasonId + " " + cfg.seasonStart + " -> " + cfg.seasonEnd + ", " + periods.Count + " janelas");
            }
            catch (Exception e) { Log.Error("ranked: config: " + e.Message); }
            return _config != null;
        }

        private static DateTime Utc(string iso) =>
            DateTime.Parse(iso, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal);

        private static QueueConfiguration Queue(string queueName, string regionName) => new QueueConfiguration
        {
            QueueName = queueName ?? "Ranked",
            RegionName = regionName ?? "",
            QueuePeriods = _periods.ToArray(),
            LockedCharacters = new QueueConfigCharacterData[0],
            AvailableArenas = new QueueConfigArenaData[0],
        };

        private static bool _inSeason;
        private static readonly MethodInfo CreateSeasonMethod = typeof(FakeCompetitiveSeasonsProvider).GetMethod("CreateSeason", Any);

        /// <summary>FakeCompetitiveSeasonsProvider.CreateSeason (the offline season, dated 2019): same season, server dates and id.</summary>
        public static CompetitiveSeason Season(object provider, long id)
        {
            if (_inSeason || CreateSeasonMethod == null || !Load()) return null;
            _inSeason = true;
            try
            {
                var season = (CompetitiveSeason)CreateSeasonMethod.Invoke(provider, new object[] { id });
                DateTime start = Utc(_config.seasonStart), end = Utc(_config.seasonEnd);
                if (id <= 1) { season.StartDateTime = start; season.EndDateTime = end; }
                else { season.StartDateTime = end; season.EndDateTime = end.AddDays(90); } // next season: right after this one
                if (_config.seasonId > 0) season.Id = _config.seasonId + (id - 1);
                return season;
            }
            catch (Exception e) { Log.Error("ranked: season: " + e); return null; }
            finally { _inSeason = false; }
        }

        /// <summary>SwordfishQueueConfigurationProvider.Get: the ranked queue's periods from the server; null = the game's own query.</summary>
        public static UniRx.IObservable<QueueConfiguration> QueueConfig(object provider, string queueName, string regionName)
        {
            if (queueName != "Ranked" || !Load()) return null;
            return Observable.Return(Queue(queueName, regionName));
        }

        /// <summary>GetThenObservePlayerCompetitiveJoinability.IsPlayerNotInQueue: no ranked matchmaking yet, so JOGAR stays off.</summary>
        public static UniRx.IObservable<CompetitiveQueueJoinabilityResult> Joinable(object self)
        {
            if (!Load() || _config.queueEnabled) return null;
            return Observable.Return(new CompetitiveQueueJoinabilityResult
            {
                CanJoin = false,
                Reasons = new[] { CompetitiveQueueUnjoinabilityReason.QueueIsNotOpen },
            });
        }

        /// <summary>Replaces CompetitiveQueuePeriodsPresenter.UpdateQueueDays (the Agenda window); null = the game's own (server) query.</summary>
        public static UniRx.IObservable<Unit> QueueDays(object presenter, string regionName)
        {
            if (!ArenaHubStore.Active || InitDays == null) return null;
            try
            {
                if (!Load()) _periods = new List<QueuePeriod>();
                InitDays.Invoke(presenter, new object[] { Queue("Ranked", regionName) });
                Log.Info("ranked: agenda com " + _periods.Count + " janelas");
            }
            catch (Exception e) { Log.Error("ranked: schedule failed: " + e); }
            return Observable.ReturnUnit();
        }

        /// <summary>Replaces StorytellerPresenter.CreateMatchesInfo when the search gave no list (offline); null = the game's own.</summary>
        public static List<IStorytellerMatchInfo> SpectatorMatches(object presenter, object servers) =>
            servers == null ? new List<IStorytellerMatchInfo>() : null;
    }
}
