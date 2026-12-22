using System;
using HeavyMetalMachines;
using HeavyMetalMachines.Match;
using HeavyMetalMachines.ReportSystem.DataTransferObjects;
using HeavyMetalMachines.VFX;
using Pocketverse;
using UniRx;
using UnityEngine;

namespace HmmReborn
{
    /// <summary>
    /// The game's "Denunciar" window: offline, SkipSwordfishReportCreator waited a second and said "sent". Now the report
    /// goes to the API (POST /reports) with the reported player's name in the match (remembered when the window opened,
    /// ReportSystemPresenter.Show), the motives, the text and the match time.
    /// </summary>
    internal static class Reports
    {
        [Serializable] private class ReportRequest { public string target; public int motives; public string text; public int matchSeconds; }

        private static string _target;
        private static long _targetId;

        /// <summary>ReportSystemPresenter.Show(player): who the window is about. Never skips.</summary>
        internal static bool Show(PlayerData player)
        {
            _target = player?.Name;
            _targetId = player != null ? player.PlayerId : 0;
            return false;
        }

        /// <summary>IReportCreator.CreateReport (offline one): sends it; true once the API took it. Null = the game's own.</summary>
        internal static IObservable<bool> Create(ReportRequestBag bag)
        {
            if (!ArenaHubStore.Active || Entry.ServerMode || bag == null) return null;
            string target = bag.TargetPlayerId == _targetId ? _target : null;
            if (target == null)
                foreach (var p in GameHubBehaviour.Hub.Players.PlayersAndBots)
                    if (p != null && p.PlayerId == bag.TargetPlayerId) { target = p.Name; break; }
            var w = bag.WindowBag;
            string body = JsonUtility.ToJson(new ReportRequest
            {
                target = target ?? "", motives = w != null ? w.Motives : 0, text = w?.ReportText ?? "", matchSeconds = w != null ? (int)w.MatchTime : 0,
            });
            var done = new AsyncSubject<bool>();
            Log.Info("report: reporting " + target + " (motives " + (w != null ? w.Motives : 0) + ")");
            MainThreadDispatcher.StartCoroutine(Friends.Call("POST", "/reports", body, t =>
            {
                Log.Info("report: sent");
                done.OnNext(true);
                done.OnCompleted();
            }, e =>
            {
                Log.Error("report: " + e.Message);
                try
                {
                    var hint = new BaseHintContent(e.Message, 6f, true, null, "SystemMessage");
                    SingletonMonoBehaviour<PanelController>.Instance.ShowMessageHint(hint, StackableHintKind.None, HintColorScheme.System);
                }
                catch (Exception ex) { Log.Error("report: could not show the message: " + ex.Message); }
                done.OnNext(false);
                done.OnCompleted();
            }));
            return done;
        }
    }
}
