using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using ClientAPI.Objects;
using Hoplon.Localization.TranslationTable;
using HeavyMetalMachines.Localization;
using UniRx;
using UnityEngine;
using UnityEngine.Networking;

namespace HmmReborn
{
    /// <summary>
    /// The "Região" window and the region button of the main menu. The offline build listed two made-up regions with fixed
    /// pings (América do Sul 30 ms, América do Norte 150 ms) and its ChangeRegion did nothing. There is one server, so the
    /// window shows only "Brasil" (the South America spot of the map), with the round trip to the ArenaHub API as its
    /// ping, measured again by "Atualizar". Europe, China and North America are hidden.
    /// </summary>
    public static class Regions
    {
        private const string Key = "BR";
        private const string I18N = "REGION_SOUTH_AMERICA";
        private const string Label = "Brasil";
        private const int NoPing = 999999; // RegionController.INVALID_PING: the toggle shows its loading feedback

        private const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        private static readonly FieldInfo RegionsDict = typeof(RegionController).GetField("_regionsDictionary", F);
        private static readonly FieldInfo I18ToRegion = typeof(RegionController).GetField("_regionI18ToRegion", F);
        private static readonly FieldInfo HostIpToName = typeof(RegionController).GetField("hostIpToName", F);
        private static readonly FieldInfo RefreshList = typeof(RegionController).GetField("OnRefreshRegionList", F);
        private static readonly FieldInfo Waiting = typeof(RegionController).GetField("_waitingPingResults", F);
        private static readonly MethodInfo SetCurrent = typeof(RegionController).GetProperty("CurrentRegionServerPing", F).GetSetMethod(true);
        private static readonly FieldInfo TranslationData = typeof(TranslatedLanguage).GetField("_translationData", F);

        private static RegionServerPing _brasil;
        private static int _ping = NoPing;
        private static bool _measuring;

        /// <summary>Replaces RegionController.CreateDummyRegions (offline mode): true = handled.</summary>
        public static bool Create(RegionController rc)
        {
            try
            {
                Rename();
                if (_brasil == null)
                    _brasil = new RegionServerPing
                    {
                        Region = new RegionServer { RegionName = Key, RegionNameI18N = I18N, PingServerHostAddress = "127.0.0.1", IsRegionOnline = true },
                    };
                _brasil.Ping = _ping;
                var dict = (Dictionary<string, RegionServerPing>)RegionsDict.GetValue(rc);
                dict.Clear();
                dict[Key] = _brasil;
                var i18 = (Dictionary<string, string>)I18ToRegion.GetValue(rc);
                i18.Clear();
                i18[I18N] = Key;
                ((Dictionary<string, string>)HostIpToName.GetValue(rc))[Key] = Key;
                Publish(rc);
                Measure(rc);
                return true;
            }
            catch (Exception e)
            {
                Log.Error("regions: " + e);
                return false;
            }
        }

        /// <summary>Replaces RegionController.TryRequestRegionsPing ("Atualizar", opening the window): true = handled.</summary>
        public static bool RequestPing(RegionController rc)
        {
            if (_brasil == null) return false;
            Measure(rc);
            if (!_measuring) Publish(rc); // nothing to wait for: close the "waiting" window right away
            return true;
        }

        /// <summary>RegionGUI.SetupSelectedRegion prologue: hide the map spots of regions that don't exist.</summary>
        public static void HideOthers(RegionGUI gui)
        {
            if (gui == null || gui.Toggles == null) return;
            foreach (var t in gui.Toggles)
                if (t != null && t.ServerName != I18N && t.gameObject.activeSelf) t.gameObject.SetActive(false);
        }

        // Current region + the window's list (RegionGUI.OnServerRefreshed closes its "waiting" window).
        private static void Publish(RegionController rc)
        {
            if (rc == null) return;
            Waiting.SetValue(rc, false);
            SetCurrent.Invoke(rc, new object[] { _brasil }); // fires OnRegionServerChanged (menu button)
            var refresh = RefreshList.GetValue(rc) as Delegate;
            refresh?.DynamicInvoke(RegionsDict.GetValue(rc));
        }

        private static void Measure(RegionController rc)
        {
            if (_measuring || ArenaHubStore.Api == null) return;
            _measuring = true;
            MainThreadDispatcher.StartCoroutine(Ping(rc));
        }

        // Best of 3 GETs of /health: the first one also pays for the connection.
        private static IEnumerator Ping(RegionController rc)
        {
            long best = long.MaxValue;
            for (int i = 0; i < 3; i++)
            {
                using (var req = UnityWebRequest.Get(ArenaHubStore.Api + "/health"))
                {
                    req.timeout = 5;
                    var sw = Stopwatch.StartNew();
                    yield return req.SendWebRequest();
                    sw.Stop();
                    if (!req.isNetworkError && req.responseCode == 200) best = Math.Min(best, sw.ElapsedMilliseconds);
                }
            }
            _measuring = false;
            _ping = best == long.MaxValue ? NoPing : (int)Math.Max(1, best);
            Log.Info("regions: Brasil ping " + (_ping == NoPing ? "unreachable" : _ping + "ms"));
            if (_brasil != null) _brasil.Ping = _ping;
            if (rc != null) Publish(rc);
        }

        // "América do Sul" -> "Brasil" in the loaded translation (window spot and menu button read it).
        private static void Rename()
        {
            if (!(Language.MainTranslatedLanguage is TranslatedLanguage lang)) return;
            var data = TranslationData.GetValue(lang) as LocaleTranslationData;
            if (data?.Contexts != null && data.Contexts.TryGetValue(TranslationContext.Region.ContextName, out var ctx) && ctx?.Entries != null)
                ctx.Entries[I18N] = Label;
        }
    }
}
