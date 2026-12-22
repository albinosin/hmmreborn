using System;
using System.Text;
using HeavyMetalMachines;

namespace HmmReborn
{
    /// <summary>
    /// Server: logs the game's Metal Pass level table once ("PASS TABLE: [...]", one line of JSON). The API reads it from
    /// this log and uses it to decide pass rewards and level purchases itself, so a player can't send made-up amounts.
    /// Each entry: {"xp":N,"free":{"kind":"SoftCurrency","arg":"100"},"premium":{...}} with xp the total XP of that level.
    /// </summary>
    public static class PassTable
    {
        private static bool _done;

        // Called once a second from Watchdog.Update.
        public static void Tick(HMMHub hub)
        {
            if (_done || !Entry.ServerMode) return;
            if (hub == null || hub.SharedConfigs == null) return;
            var levels = hub.SharedConfigs.Battlepass.Levels;
            if (levels == null || levels.Length == 0) return;
            _done = true;
            try
            {
                var sb = new StringBuilder("[");
                for (int i = 0; i < levels.Length; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append("{\"xp\":").Append(levels[i].XP)
                      .Append(",\"free\":").Append(Reward(levels[i].FreeRewards.Kind.ToString(), levels[i].FreeRewards.Argument))
                      .Append(",\"premium\":").Append(Reward(levels[i].PremiumRewards.Kind.ToString(), levels[i].PremiumRewards.Argument))
                      .Append('}');
                }
                sb.Append(']');
                Log.Info("PASS TABLE: " + sb);
            }
            catch (Exception e)
            {
                Log.Error("pass table: " + e.Message);
            }
        }

        private static string Reward(string kind, string arg) =>
            "{\"kind\":\"" + Esc(kind) + "\",\"arg\":\"" + Esc(arg) + "\"}";

        private static string Esc(string s) => (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");
    }
}
