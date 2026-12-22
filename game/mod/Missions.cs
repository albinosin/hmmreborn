using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HeavyMetalMachines;
using HeavyMetalMachines.Bank;
using HeavyMetalMachines.Battlepass;
using HeavyMetalMachines.DataTransferObjects.Battlepass;
using HeavyMetalMachines.DataTransferObjects.Progression;
using HeavyMetalMachines.Match;

namespace HmmReborn
{
    /// <summary>
    /// Server, at the end of the match: measures each player's Metal Pass missions with the game's own validator
    /// (BattlepassMissionValidator, what the official server ran in ServerRelay.GetRewardsFor) and logs one line per
    /// player for the API: "MISSION PROGRESS: active=index:v0,v1;index:v0 completed=index/objective;... name=PLAYER".
    /// The active missions come from the API in ARENAHUB_MISSIONS_FILE ("username TAB index:v0,v1;index:v0").
    /// </summary>
    public static class Missions
    {
        private static bool _measured;

        public static void Measure(HMMHub hub)
        {
            if (_measured || !Entry.ServerMode || hub == null || hub.Players == null || hub.SharedConfigs == null) return;
            _measured = true;
            try
            {
                Dictionary<string, string> wanted = Read();
                if (wanted.Count == 0) return;
                Mission[] list = hub.SharedConfigs.Battlepass.Mission.Missions;
                if (list == null || list.Length == 0) return;
                var validator = new BattlepassMissionValidator();
                foreach (PlayerData p in hub.Players.PlayersAndBots)
                {
                    string entries;
                    if (p == null || p.IsBot || p.IsNarrator || p.CharacterInstance == null || !wanted.TryGetValue(p.Name, out entries)) continue;
                    var stats = p.CharacterInstance.GetBitComponent<PlayerStats>();
                    if (stats == null) continue;
                    var progress = new BattlepassProgress { MissionProgresses = Parse(entries, list), MissionsCompleted = new List<MissionCompleted>() };
                    if (progress.MissionProgresses.Count == 0) continue;
                    var active = progress.MissionProgresses.ToList(); // the validator may take the completed ones out
                    stats.MissionsCompletedIndex.Clear();
                    try
                    {
                        validator.ValidateMissionCompletion(list, progress, stats, hub.MatchHistory, hub.Players, hub.InventoryColletion);
                    }
                    catch (Exception e)
                    {
                        Log.Error($"missions: {p.Name}: {e.Message}");
                        continue;
                    }
                    string done = string.Join(";", stats.MissionsCompletedIndex.Select(c => c.MissionIndex + "/" + c.ObjectiveCompletedIndex).ToArray());
                    Log.Info($"MISSION PROGRESS: active={Format(active)} completed={done} name={p.Name}");
                }
            }
            catch (Exception e)
            {
                Log.Error("missions: " + e.Message);
            }
        }

        private static Dictionary<string, string> Read()
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string file = Environment.GetEnvironmentVariable("ARENAHUB_MISSIONS_FILE");
            if (string.IsNullOrEmpty(file) || !System.IO.File.Exists(file)) return result;
            foreach (string line in System.IO.File.ReadAllLines(file))
            {
                int tab = line.IndexOf('\t');
                if (tab > 0) result[line.Substring(0, tab)] = line.Substring(tab + 1);
            }
            return result;
        }

        private static List<MissionProgress> Parse(string entries, Mission[] list)
        {
            var result = new List<MissionProgress>();
            foreach (string entry in entries.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] kv = entry.Split(new[] { ':' }, 2);
                int index;
                if (kv.Length != 2 || !int.TryParse(kv[0], out index) || index < 0 || index >= list.Length) continue;
                int n = list[index].Objectives == null ? 0 : list[index].Objectives.Length;
                string[] values = kv[1].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                var progress = new MissionProgressValue[n];
                for (int i = 0; i < n; i++)
                {
                    float v = 0f;
                    if (i < values.Length) float.TryParse(values[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v);
                    progress[i] = new MissionProgressValue { CurrentValue = v };
                }
                result.Add(new MissionProgress { MissionIndex = index, CurrentProgressValue = progress, Seen = true });
            }
            return result;
        }

        private static string Format(List<MissionProgress> list) =>
            string.Join(";", list.Select(m => m.MissionIndex + ":" + string.Join(",",
                (m.CurrentProgressValue ?? new MissionProgressValue[0]).Select(v => v.CurrentValue.ToString("0.###", CultureInfo.InvariantCulture)).ToArray())).ToArray());
    }
}
