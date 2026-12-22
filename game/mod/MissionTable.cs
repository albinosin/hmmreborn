using System;
using System.Text;
using HeavyMetalMachines;
using HeavyMetalMachines.DataTransferObjects.Battlepass;

namespace HmmReborn
{
    /// <summary>
    /// Server: logs the game's Metal Pass missions once ("MISSION TABLE: {...}", one line of JSON). The API reads it from
    /// this log and runs the missions itself (unlock days, slots, progress from the match stats, XP rewards).
    /// {"free":3,"premium":1,"missions":[{"name":..,"premium":bool,"day":N,"xp":N,"victory":F,"objectives":[{"kind":..,"target":N,"item":..,"role":N}]}]}
    /// </summary>
    public static class MissionTable
    {
        private static bool _done;

        // Called once a second from Watchdog.Update.
        public static void Tick(HMMHub hub)
        {
            if (_done || !Entry.ServerMode) return;
            if (hub == null || hub.SharedConfigs == null) return;
            MissionConfig cfg = hub.SharedConfigs.Battlepass.Mission;
            if (cfg.Missions == null || cfg.Missions.Length == 0) return;
            _done = true;
            try
            {
                var sb = new StringBuilder();
                sb.Append("{\"season\":").Append(hub.SharedConfigs.Battlepass.Season)
                  .Append(",\"free\":").Append(cfg.FreeSlotCount).Append(",\"premium\":").Append(cfg.PremiumSlotCount).Append(",\"missions\":[");
                for (int i = 0; i < cfg.Missions.Length; i++)
                {
                    Mission m = cfg.Missions[i];
                    if (i > 0) sb.Append(',');
                    sb.Append("{\"name\":\"").Append(Esc(m.IdentificationName)).Append("\",\"premium\":").Append(m.IsPremium > 0 ? "true" : "false")
                      .Append(",\"day\":").Append(m.StartAfterDays).Append(",\"xp\":").Append(m.XpReward)
                      .Append(",\"victory\":").Append(m.TargetVictoryModifier.ToString(System.Globalization.CultureInfo.InvariantCulture))
                      .Append(",\"objectives\":[");
                    Objectives[] objs = m.Objectives ?? new Objectives[0];
                    for (int j = 0; j < objs.Length; j++)
                    {
                        if (j > 0) sb.Append(',');
                        sb.Append("{\"kind\":\"").Append(objs[j].Objective).Append("\",\"target\":").Append(objs[j].Target)
                          .Append(",\"item\":\"").Append(Esc(objs[j].ItemId)).Append("\",\"role\":").Append(objs[j].DriverRoleKind)
                          .Append(",\"text\":\"").Append(Esc(objs[j].ObjectiveDraft)).Append("\"}");
                    }
                    sb.Append("]}");
                }
                sb.Append("]}");
                Log.Info("MISSION TABLE: " + sb);
            }
            catch (Exception e)
            {
                Log.Error("mission table: " + e.Message);
            }
        }

        private static string Esc(string s) => (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", " ").Replace("\r", "");
    }
}
