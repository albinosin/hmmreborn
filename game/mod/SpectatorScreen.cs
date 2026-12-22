using System;
using System.Collections;
using System.Reflection;
using HeavyMetalMachines.Spectator;

namespace HmmReborn
{
    /// <summary>
    /// Main menu "Espectador": GetSpectatorQueueFilter.Get looks up the queue filter of (platform, crossplay) in a table of
    /// the game; offline that pair is not in the table, KeyNotFoundException, and the screen breaks. Here: the exact entry,
    /// else one of the same platform, else the first one.
    /// </summary>
    public static class SpectatorScreen
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly FieldInfo Table = typeof(GetSpectatorQueueFilter).GetField("_table", Any);
        private static readonly FieldInfo Registry = typeof(SpectatorQueueFilterTable).GetField("Registry", Any);
        private static readonly FieldInfo HostPlatform = typeof(GetSpectatorQueueFilter).GetField("_getHostPlatform", Any);
        private static readonly FieldInfo Crossplay = typeof(GetSpectatorQueueFilter).GetField("_isCrossplayEnabled", Any);
        private static bool _logged;

        private static object Call(object target, string method) => target?.GetType().GetMethod(method, Type.EmptyTypes)?.Invoke(target, null);

        /// <summary>Replaces GetSpectatorQueueFilter.Get; null = the game's own lookup.</summary>
        public static CrossplayPlatformQueueSettings QueueFilter(object self)
        {
            try
            {
                var table = Table?.GetValue(self);
                var registry = table == null ? null : Registry?.GetValue(table) as IEnumerable;
                if (registry == null) return null;
                object platform = Call(HostPlatform?.GetValue(self), "GetCurrent");
                object crossplay = Call(Crossplay?.GetValue(self), "Get");

                CrossplayPlatformQueueSettings first = null, samePlatform = null;
                foreach (var pair in registry)
                {
                    var t = pair.GetType();
                    var key = t.GetProperty("Key")?.GetValue(pair, null);
                    var value = t.GetProperty("Value")?.GetValue(pair, null) as CrossplayPlatformQueueSettings;
                    if (value == null) continue;
                    if (first == null) first = value;
                    if (!(key is CrossplayPlatformQueueKey k) || platform == null || !Equals(k.Platform, platform)) continue;
                    if (crossplay is bool c && k.IsCrossplayEnabled == c) return value;   // exact entry: the game's own answer
                    if (samePlatform == null) samePlatform = value;
                }
                var pick = samePlatform ?? first;
                if (!_logged) { _logged = true; Log.Info("spectator: queue filter " + (samePlatform != null ? "of platform " + platform : "first entry") + (pick == null ? " (none)" : "")); }
                return pick;
            }
            catch (Exception e) { Log.Error("spectator: queue filter failed: " + e.Message); return null; }
        }
    }
}
