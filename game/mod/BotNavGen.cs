using System.Collections.Generic;
using System.Linq;
using HeavyMetalMachines.BotAI;
using HeavyMetalMachines.Combat;
using HeavyMetalMachines.Utils.Bezier;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace HmmReborn
{
    /// <summary>
    /// Prototype: builds a bot path graph for an arena whose BotAIPath came without nodes (Arena_NewSacrifice in the
    /// Steam build). Samples the arena on a grid with downward raycasts, keeps flat floor points with room for a car,
    /// links grid neighbours that see each other, keeps the largest connected piece and puts the nodes in the path's
    /// list, so BotAIPathFind.Acquire indexes them as if they came with the map.
    /// Also logs the shape of the graphs that did come with the maps (Stats), to tune the numbers below.
    /// </summary>
    internal static class BotNavGen
    {
        const int Scenery = 9, BombBlocker = 19, RedBlocker = 22, BluBlocker = 24;
        static int WallMask => (1 << Scenery) | (1 << BombBlocker);
        // Floor: anything solid but cars, projectiles, triggers and UI.
        static int FloorMask => ~((1 << 5) | (1 << 8) | (1 << 10) | (1 << 11) | (1 << 13) | (1 << 14) | (1 << 15) | (1 << 16) | (1 << 17)
                                 | (1 << 18) | (1 << 20) | (1 << 21) | (1 << 23) | (1 << 27) | (1 << 29) | (1 << 30) | (1 << 31));

        public static float NodeHeight = 1f;   // above the floor hit
        public static float Clearance = 2.5f;  // free radius for a car
        public const int MaxNodes = 950;       // BotAIPathFind.Acquire refuses 1000+

        public static bool Generate(BotAIPath path, List<BotAINode> nodes)
        {
            Scene scene = path.gameObject.scene;
            Bounds? b = null;
            foreach (GameObject root in scene.GetRootGameObjects())
            foreach (Collider c in root.GetComponentsInChildren<Collider>(true))
            {
                if (c.isTrigger || c.gameObject.layer != Scenery) continue;
                if (b == null) b = c.bounds; else { Bounds x = b.Value; x.Encapsulate(c.bounds); b = x; }
            }
            if (b == null) { Log.Error("botnav: no scenery colliders in " + scene.name); return false; }
            Bounds area = b.Value;
            Log.Info($"botnav: {scene.name} scenery bounds {area.min} .. {area.max}");

            // The goals sit on the track: the graph is the floor piece that reaches them (not a roof or a decor platform).
            var goals = Object.FindObjectsOfType<BombTargetTrigger>().Select(g => g.transform.position).ToList();
            Log.Info("botnav: goals " + (goals.Count == 0 ? "none" : string.Join(" ", goals.Select(g => g.ToString("F0")).ToArray())));

            for (int g = 0; g < goals.Count; g++) Probe("goal " + g, goals[g], area);
            if (goals.Count == 2) Probe("middle", (goals[0] + goals[1]) * 0.5f, area);

            for (float step = 5f; step < 40f; step *= 1.25f)
            {
                List<Vector3> pts; List<int>[] links;
                if (goals.Count > 0) SamplePlane(area, goals.Average(g => g.y), step, out pts, out links);
                else Sample(area, step, out pts, out links);
                List<int> keep = Pick(pts, links, goals);
                Log.Info($"botnav: step {step:F1}: {pts.Count} floor point(s), chosen piece {keep.Count}" +
                         (keep.Count > 0 ? $", y {keep.Min(k => pts[k].y):F1}..{keep.Max(k => pts[k].y):F1}" : ""));
                if (keep.Count > MaxNodes) continue;
                if (keep.Count < 20) { Log.Error("botnav: too few nodes, giving up"); return false; }
                Build(path, nodes, pts, links, keep, step);
                return true;
            }
            Log.Error("botnav: could not fit the graph under " + MaxNodes + " nodes");
            return false;
        }

        const int MaxLevels = 8;

        // Every floor level of each grid column: cast down, then again from just under each hit (a mesh collider answers
        // a ray only once, so RaycastAll would miss the track under a roof of the same mesh).
        static void Sample(Bounds area, float step, out List<Vector3> pts, out List<int>[] links)
        {
            int nx = Mathf.CeilToInt(area.size.x / step) + 1, nz = Mathf.CeilToInt(area.size.z / step) + 1;
            var cols = new List<int>[nx, nz];
            pts = new List<Vector3>();
            float top = area.max.y + 20f, bottom = area.min.y - 20f;
            for (int i = 0; i < nx; i++)
            for (int j = 0; j < nz; j++)
            {
                var from = new Vector3(area.min.x + i * step, top, area.min.z + j * step);
                for (int lv = 0; lv < MaxLevels * 3 && from.y > bottom; lv++)
                {
                    RaycastHit hit;
                    if (!Physics.Raycast(from, Vector3.down, out hit, from.y - bottom, FloorMask, QueryTriggerInteraction.Ignore)) break;
                    from = hit.point + Vector3.down * 0.05f;
                    if (hit.normal.y < 0.8f) continue; // wall top edges, slopes too steep, undersides
                    int layer = hit.collider.gameObject.layer;
                    if (layer == BombBlocker || layer == RedBlocker || layer == BluBlocker) continue;
                    Vector3 p = hit.point + Vector3.up * NodeHeight;
                    if (Blocked(p)) continue;
                    if (cols[i, j] == null) cols[i, j] = new List<int>();
                    if (cols[i, j].Count >= MaxLevels) break;
                    cols[i, j].Add(pts.Count);
                    pts.Add(p);
                }
            }
            var l = new List<int>[pts.Count];
            for (int k = 0; k < l.Length; k++) l[k] = new List<int>();
            int[,] dirs = { { 1, 0 }, { 0, 1 }, { 1, 1 }, { 1, -1 } };
            Vector3 lift = Vector3.up * 1f;
            for (int i = 0; i < nx; i++)
            for (int j = 0; j < nz; j++)
            {
                if (cols[i, j] == null) continue;
                for (int d = 0; d < 4; d++)
                {
                    int ii = i + dirs[d, 0], jj = j + dirs[d, 1];
                    if (ii < 0 || jj < 0 || ii >= nx || jj >= nz || cols[ii, jj] == null) continue;
                    foreach (int a in cols[i, j])
                    foreach (int c in cols[ii, jj])
                    {
                        Vector3 pa = pts[a], pc = pts[c];
                        if (Mathf.Abs(pa.y - pc.y) > step * 0.5f) continue; // a ledge or another level, not a ramp
                        if (Physics.Linecast(pa + lift, pc + lift, WallMask, QueryTriggerInteraction.Ignore)) continue;
                        l[a].Add(c); l[c].Add(a);
                    }
                }
            }
            links = l;
        }

        // Arenas without a floor collider (the cars drive on a plane): grid points at the goals' height with room for a car,
        // linked when the segment is clear both ways (a single-sided mesh wall is missed from inside, so one way leaks).
        static void SamplePlane(Bounds area, float y, float step, out List<Vector3> pts, out List<int>[] links)
        {
            int nx = Mathf.CeilToInt(area.size.x / step) + 1, nz = Mathf.CeilToInt(area.size.z / step) + 1;
            var index = new int[nx, nz];
            pts = new List<Vector3>();
            for (int i = 0; i < nx; i++)
            for (int j = 0; j < nz; j++)
            {
                index[i, j] = -1;
                var p = new Vector3(area.min.x + i * step, y + NodeHeight, area.min.z + j * step);
                if (Blocked(p)) continue;
                index[i, j] = pts.Count;
                pts.Add(p);
            }
            var l = new List<int>[pts.Count];
            for (int k = 0; k < l.Length; k++) l[k] = new List<int>();
            int[,] dirs = { { 1, 0 }, { 0, 1 }, { 1, 1 }, { 1, -1 } };
            for (int i = 0; i < nx; i++)
            for (int j = 0; j < nz; j++)
            {
                int a = index[i, j];
                if (a < 0) continue;
                for (int d = 0; d < 4; d++)
                {
                    int ii = i + dirs[d, 0], jj = j + dirs[d, 1];
                    if (ii < 0 || jj < 0 || ii >= nx || jj >= nz) continue;
                    int c = index[ii, jj];
                    if (c < 0) continue;
                    if (Physics.Linecast(pts[a], pts[c], WallMask, QueryTriggerInteraction.Ignore)) continue;
                    if (Physics.Linecast(pts[c], pts[a], WallMask, QueryTriggerInteraction.Ignore)) continue;
                    l[a].Add(c); l[c].Add(a);
                }
            }
            links = l;
        }

        // Room for a car: short rays up and sideways must not hit a wall. Rays (unlike CheckSphere) ignore a collider they
        // start inside, so a huge box around the arena doesn't reject the whole track.
        static readonly Vector3[] Around = { Vector3.forward, Vector3.back, Vector3.left, Vector3.right };
        static bool Blocked(Vector3 p)
        {
            Vector3 c = p + Vector3.up * 1f;
            if (Physics.Raycast(p, Vector3.up, 3f, WallMask, QueryTriggerInteraction.Ignore)) return true;
            foreach (Vector3 d in Around)
            {
                if (Physics.Raycast(c, d, Clearance, WallMask, QueryTriggerInteraction.Ignore)) return true;
                if (Physics.Raycast(c + d * Clearance, -d, Clearance, WallMask, QueryTriggerInteraction.Ignore)) return true; // seen from outside
            }
            return false;
        }

        // What a downward cast meets at (x, z), and why each hit is or isn't a floor point.
        static void Probe(string what, Vector3 at, Bounds area)
        {
            var from = new Vector3(at.x, area.max.y + 20f, at.z);
            float bottom = area.min.y - 20f;
            var sb = new System.Text.StringBuilder("botnav: column at " + what + " (" + at.x.ToString("F0") + "," + at.z.ToString("F0") + "):");
            for (int i = 0; i < 16 && from.y > bottom; i++)
            {
                RaycastHit hit;
                if (!Physics.Raycast(from, Vector3.down, out hit, from.y - bottom, FloorMask, QueryTriggerInteraction.Ignore)) break;
                from = hit.point + Vector3.down * 0.05f;
                int layer = hit.collider.gameObject.layer;
                Vector3 p = hit.point + Vector3.up * NodeHeight;
                string why = hit.normal.y < 0.8f ? "steep" : (layer == BombBlocker || layer == RedBlocker || layer == BluBlocker) ? "blocker"
                           : Blocked(p) ? "no room" : "FLOOR";
                sb.Append($" [y {hit.point.y:F1} L{layer} n{hit.normal.y:F2} {hit.collider.name} {hit.collider.GetType().Name} {why}]");
            }
            Log.Info(sb.ToString());
        }

        static List<List<int>> Pieces(int n, List<int>[] links)
        {
            var seen = new bool[n];
            var all = new List<List<int>>();
            for (int s = 0; s < n; s++)
            {
                if (seen[s]) continue;
                var cur = new List<int> { s };
                seen[s] = true;
                for (int k = 0; k < cur.Count; k++)
                    foreach (int o in links[cur[k]])
                        if (!seen[o]) { seen[o] = true; cur.Add(o); }
                all.Add(cur);
            }
            return all;
        }

        // The piece nearest to the goals (sum over goals of the closest node); the largest one when there are no goals.
        static List<int> Pick(List<Vector3> pts, List<int>[] links, List<Vector3> goals)
        {
            List<int> best = new List<int>();
            float bestScore = float.MaxValue;
            foreach (var piece in Pieces(pts.Count, links))
            {
                if (piece.Count < 20) continue;
                float score = 0;
                foreach (Vector3 g in goals) score += piece.Min(k => (pts[k] - g).sqrMagnitude);
                if (goals.Count == 0) score = -piece.Count;
                if (score < bestScore - 1f || (Mathf.Abs(score - bestScore) <= 1f && piece.Count > best.Count)) { best = piece; bestScore = score; }
            }
            return best;
        }

        static void Build(BotAIPath path, List<BotAINode> nodes, List<Vector3> pts, List<int>[] links, List<int> keep, float step)
        {
            var root = new GameObject("HmmReborn_BotNav");
            SceneManager.MoveGameObjectToScene(root, path.gameObject.scene);
            var made = new Dictionary<int, BotAINode>();
            int hash = FirstHash;
            foreach (int k in keep)
            {
                var go = new GameObject("BotNavNode" + made.Count);
                go.transform.SetParent(root.transform, false);
                go.transform.position = pts[k];
                BotAINode n = go.AddComponent<BotAINode>();
                n.position = pts[k];
                n.Hash = hash++;
                n.Range = step;
                n.LinkedNodes = new List<BotAINode>();
                n.LinkKinds = new List<BotAINode.NodeLinkKind>();
                made[k] = n;
            }
            int linkCount = 0;
            foreach (int k in keep)
                foreach (int o in links[k])
                {
                    BotAINode other;
                    if (!made.TryGetValue(o, out other)) continue;
                    made[k].LinkedNodes.Add(other);
                    made[k].LinkKinds.Add(BotAINode.NodeLinkKind.Standard);
                    linkCount++;
                }
            nodes.Clear();
            nodes.AddRange(made.Values);
            Log.Info($"botnav: built {nodes.Count} node(s), {linkCount} directed link(s), step {step:F1}");
        }

        public const int FirstHash = 7100000;

        /// <summary>
        /// Start of ApproximatedPathDistance.Load (server and client): the map's bomb path (from goal to goal, used by the bots'
        /// BombScanner) names nodes by hash; on a generated graph none of them exist, Load threw KeyNotFound and every
        /// DistanceToGoal then threw. Rebuilds the data with the game's own baking code (CalculateDistances: a path
        /// from one goal to the other over the graph) before Load reads it.
        /// </summary>
        public static void FixBombPath(ApproximatedPathDistance apd, List<BotAINode> nodes, ApproximatedPathDistanceData data)
        {
            if (apd == null || nodes == null || data == null) return;
            BotPath.Clean(nodes); // runs before the CleanPathNodes prologue: make sure the graph is generated first
            if (!nodes.Any(n => n != null && n.Hash >= FirstHash)) return;
            var have = new HashSet<int>(nodes.Where(n => n != null).Select(n => n.Hash));
            if (data.PathIndex != null && data.PathIndex.Length > 0 && data.PathIndex.All(have.Contains)) return;
            try
            {
                BotAIPath owner = Object.FindObjectsOfType<BotAIPath>().FirstOrDefault(p => ReferenceEquals(p.Nodes, nodes));
                if (owner == null) { Log.Error("botnav: bomb path: no BotAIPath owns the generated nodes"); return; }
                apd.Path.Clear();
                apd.Segments.Clear();
                apd.CalculateDistances(owner);
                var path = apd.Path.ToList();
                if (path.Count < 2) { Log.Error("botnav: bomb path: no path between the goals (" + path.Count + " node(s))"); apd.Path.Clear(); apd.Segments.Clear(); return; }
                data.PathIndex = path.Select(n => n.Hash).ToArray();
                data.SegmentKeys = apd.Segments.Keys.ToArray();
                data.SegmentValues = data.SegmentKeys.Select(k => apd.Segments[k]).ToArray();
                float len = 0;
                for (int i = 1; i < path.Count; i++) len += Vector3.Distance(path[i - 1].position, path[i].position);
                Log.Info($"botnav: bomb path rebuilt: {path.Count} node(s), {len:F0} m, from {path[0].position:F0} to {path[path.Count - 1].position:F0}");
                apd.Path.Clear();   // Load fills them again from the data
                apd.Segments.Clear();
            }
            catch (System.Exception e)
            {
                Log.Error("botnav: bomb path: " + e);
                apd.Path.Clear();
                apd.Segments.Clear();
            }
        }

        /// <summary>Shape of a graph that came with the map: spacing, ranges, kinds, height over the floor.</summary>
        public static void Stats(List<BotAINode> nodes)
        {
            if (nodes.Count == 0) return;
            var dist = new List<float>();
            var req = new Dictionary<string, int>();
            var kinds = new Dictionary<string, int>();
            var floorLayers = new Dictionary<int, int>();
            var over = new List<float>();
            int links = 0;
            foreach (BotAINode n in nodes)
            {
                string r = n.RequirementKind.ToString();
                req[r] = req.TryGetValue(r, out int rc) ? rc + 1 : 1;
                if (n.LinkKinds != null) foreach (var k in n.LinkKinds) { string s = k.ToString(); kinds[s] = kinds.TryGetValue(s, out int kc) ? kc + 1 : 1; }
                if (n.LinkedNodes != null) foreach (BotAINode o in n.LinkedNodes) if (o != null) { dist.Add(Vector3.Distance(n.position, o.position)); links++; }
                RaycastHit hit;
                if (Physics.Raycast(n.position + Vector3.up * 5f, Vector3.down, out hit, 50f, FloorMask, QueryTriggerInteraction.Ignore))
                {
                    over.Add(n.position.y - hit.point.y);
                    int L = hit.collider.gameObject.layer;
                    floorLayers[L] = floorLayers.TryGetValue(L, out int fc) ? fc + 1 : 1;
                }
            }
            dist.Sort(); over.Sort();
            float Med(List<float> v) => v.Count == 0 ? -1 : v[v.Count / 2];
            string D(Dictionary<string, int> d) => string.Join(",", d.Select(kv => kv.Key + "=" + kv.Value).ToArray());
            var xs = nodes.Select(n => n.position).ToList();
            Log.Info($"botnav stats: {nodes.Count} nodes, {links} links; link length min {(dist.Count > 0 ? dist[0] : -1):F1} med {Med(dist):F1} max {(dist.Count > 0 ? dist[dist.Count - 1] : -1):F1}; " +
                     $"range {string.Join(",", nodes.Select(n => n.Range.ToString("F1")).Distinct().Take(6).ToArray())}; req {D(req)}; kinds {D(kinds)}; " +
                     $"height over floor med {Med(over):F2}; floor layers {string.Join(",", floorLayers.Select(kv => kv.Key + "=" + kv.Value).ToArray())}; " +
                     $"x {xs.Min(p => p.x):F0}..{xs.Max(p => p.x):F0} y {xs.Min(p => p.y):F1}..{xs.Max(p => p.y):F1} z {xs.Min(p => p.z):F0}..{xs.Max(p => p.z):F0}");
        }
    }
}
