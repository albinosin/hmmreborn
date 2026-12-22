using System.Collections.Generic;
using System.Linq;
using HeavyMetalMachines.BotAI;
using UnityEngine;

namespace HmmReborn
{
    /// <summary>
    /// The map's path graph (BotAIPath.Nodes, used by the bots' pathfinding and the bomb's path distance) can come with
    /// dead entries in 4x4 arenas, which crash BotAIPathFind.Acquire and ApproximatedPathDistance.Load. A dead entry is
    /// either a real null or a destroyed node (Unity "fake null", whose managed Hash is still readable). Replace each
    /// with the live node of the same Hash from the loaded scenes; drop only what cannot be matched.
    /// </summary>
    internal static class BotPath
    {
        private static List<BotAINode> _statsFor;
        public static void Clean(object list)
        {
            var nodes = list as List<BotAINode>;
            if (nodes == null) { Log.Info("botpath: node list is null"); return; }

            int realNull = nodes.Count(n => ReferenceEquals(n, null));
            int destroyed = nodes.Count(n => !ReferenceEquals(n, null) && n == null);
            if (realNull == 0 && destroyed == 0)
            {
                Log.Info($"botpath: {nodes.Count} node(s), all live");
                if (!ReferenceEquals(_statsFor, nodes)) { _statsFor = nodes; try { BotNavGen.Stats(nodes); } catch (System.Exception e) { Log.Error("botnav stats: " + e); } }
                return;
            }
            // A map that shipped without its nodes: build a graph. The client builds the same one (same scene, same
            // casts), so its bomb path (HUD bomb distance) names nodes that exist.
            if (realNull == nodes.Count)
            {
                BotAIPath owner = Object.FindObjectsOfType<BotAIPath>().FirstOrDefault(p => ReferenceEquals(p.Nodes, nodes));
                if (owner != null)
                {
                    try { if (BotNavGen.Generate(owner, nodes)) return; }
                    catch (System.Exception e) { Log.Error("botnav: " + e); }
                }
            }

            // Live nodes in loaded scenes (FindObjectsOfTypeAll also returns prefabs: keep only scene objects).
            var live = Resources.FindObjectsOfTypeAll<BotAINode>().Where(n => n != null && n.gameObject.scene.isLoaded).ToList();
            var byHash = new Dictionary<int, BotAINode>();
            foreach (BotAINode n in live) byHash[n.Hash] = n;
            string scenes = string.Join(",", live.Select(n => n.gameObject.scene.name).Distinct().ToArray());
            var path = Object.FindObjectsOfType<BotAIPath>();
            string paths = string.Join(",", path.Select(p => $"{p.name}@{p.gameObject.scene.name}:{p.Kind}:{(p.Nodes == null ? -1 : p.Nodes.Count)}").ToArray());
            Log.Info($"botpath: {nodes.Count} node(s): {realNull} null, {destroyed} destroyed; live nodes in scenes: {live.Count} [{scenes}]; paths: {paths}");

            int fixedCount = 0;
            for (int i = 0; i < nodes.Count; i++)
            {
                BotAINode n = nodes[i];
                if (n != null) continue;
                BotAINode repl;
                if (!ReferenceEquals(n, null) && byHash.TryGetValue(n.Hash, out repl)) { nodes[i] = repl; fixedCount++; }
            }
            int removed = nodes.RemoveAll(n => n == null);

            int links = 0, relinked = 0;
            foreach (BotAINode n in nodes)
            {
                if (n.LinkedNodes == null) continue;
                for (int i = n.LinkedNodes.Count - 1; i >= 0; i--)
                {
                    BotAINode l = n.LinkedNodes[i];
                    if (l != null) continue;
                    BotAINode repl;
                    if (!ReferenceEquals(l, null) && byHash.TryGetValue(l.Hash, out repl)) { n.LinkedNodes[i] = repl; relinked++; continue; }
                    n.LinkedNodes.RemoveAt(i);
                    if (n.LinkKinds != null && i < n.LinkKinds.Count) n.LinkKinds.RemoveAt(i);
                    links++;
                }
            }
            Log.Info($"botpath: matched {fixedCount} by hash, removed {removed}; links relinked {relinked}, removed {links}; now {nodes.Count} node(s)");
        }
    }
}
