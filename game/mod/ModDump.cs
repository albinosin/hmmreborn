using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Assets.ClientApiObjects;
using Assets.ClientApiObjects.Components;
using HeavyMetalMachines;
using HeavyMetalMachines.Match;
using Hoplon.Unity.Loading;
using Pocketverse;
using SharedUtils.Loading;
using UnityEngine;

namespace HmmReborn
{
    /// <summary>
    /// Creator tools for cosmetic mods. --reborn-mod-dump=CAR (car name or number, or "all") writes, for every skin of
    /// that car, the renderers/materials/texture names and each main texture as PNG into mods\_dump\CAR\skin-N-NAME\,
    /// plus a mod.json.example ready to edit. It reads the skin models straight from the game content, so it works from
    /// the main menu as well as in a match. While the game runs it also writes mods\_dump\CAR\sounds.txt with every sound
    /// event that car played (what a sound "match" can target). "/mods shot" saves a screenshot of the match.
    /// </summary>
    internal static class ModDump
    {
        private const float SoundWriteInterval = 2f;

        private sealed class Job
        {
            public int CarId;
            public string CarName;
            public string Dir;
            public readonly List<KeyValuePair<int, IItemType>> Skins = new List<KeyValuePair<int, IItemType>>();
            public readonly HashSet<int> Done = new HashSet<int>();
            public readonly HashSet<string> Requested = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, int[]> Sounds = new Dictionary<string, int[]>(); // line -> count
            public bool SoundsDirty;
        }

        private static bool _started, _finishedLogged;
        private static float _nextTry, _nextSoundWrite;
        private static readonly Dictionary<int, Job> Jobs = new Dictionary<int, Job>();

        /// <summary>True while sound events should be recorded for a dumped car.</summary>
        internal static bool Recording => Jobs.Count > 0;

        internal static string DumpFolder => Path.Combine(CosmeticMods.ModsFolder, "_dump");

        // ================================================================== driver (CosmeticMods.Update)

        internal static void Tick()
        {
            if (Entry.ModDump == null) return;
            if (!_started)
            {
                if (Time.unscaledTime < _nextTry) return;
                _nextTry = Time.unscaledTime + 1f;
                if (!TryStart()) return;
            }
            foreach (Job job in Jobs.Values) Advance(job);
            if (!_finishedLogged && Jobs.Values.All(j => j.Done.Count == j.Skins.Count))
            {
                _finishedLogged = true;
                Log.Info("mod dump: textures done for " + string.Join(", ", Jobs.Values.Select(j => j.CarName).ToArray())
                         + " in " + DumpFolder + " (sounds.txt keeps growing while the game runs)");
            }
            if (Time.unscaledTime >= _nextSoundWrite)
            {
                _nextSoundWrite = Time.unscaledTime + SoundWriteInterval;
                foreach (Job job in Jobs.Values) WriteSounds(job);
            }
        }

        /// <summary>Waits for the car collection and the content index, then plans one job per car.</summary>
        private static bool TryStart()
        {
            HMMHub hub = GameHubBehaviour.Hub;
            CollectionScriptableObject coll = hub == null ? null : hub.InventoryColletion;
            if (coll == null || coll.AllCharactersByCharacterId == null || coll.AllCharactersByCharacterId.Count == 0) return false;
            if (Loading.Content == null || CarChoice.Shipped().Count == 0) return false;
            _started = true;

            var ids = new List<int>();
            if (Entry.ModDump.Equals("all", StringComparison.OrdinalIgnoreCase)) ids.AddRange(coll.AllCharactersByCharacterId.Keys.OrderBy(k => k));
            else
            {
                int id = CarChoice.Resolve(Entry.ModDump, coll.AllCharactersByCharacterId);
                if (id < 0) { Log.Error("mod dump: car '" + Entry.ModDump + "' not found"); return true; }
                ids.Add(id);
            }
            foreach (int id in ids)
            {
                IItemType car = coll.AllCharactersByCharacterId[id];
                var job = new Job { CarId = id, CarName = CarChoice.DisplayName(car) };
                job.Dir = Path.Combine(DumpFolder, Safe(job.CarName));
                List<IItemType> skins = CarChoice.SkinsOf(car.Id);
                for (int i = 0; i < skins.Count; i++) job.Skins.Add(new KeyValuePair<int, IItemType>(i, skins[i]));
                Directory.CreateDirectory(job.Dir);
                Jobs[id] = job;
                Log.Info("mod dump: " + job.CarName + " (car " + id + "), " + job.Skins.Count + " skin(s) -> " + job.Dir);
            }
            return true;
        }

        private static void Advance(Job job)
        {
            foreach (KeyValuePair<int, IItemType> s in job.Skins)
            {
                if (job.Done.Contains(s.Key)) continue;
                SkinPrefabItemTypeComponent comp = null;
                try { comp = s.Value.GetComponent<SkinPrefabItemTypeComponent>(); } catch { }
                string asset = comp == null ? null : comp.SkinPrefabName;
                if (string.IsNullOrEmpty(asset)) { job.Done.Add(s.Key); Log.Error("mod dump: skin " + s.Key + " has no model"); continue; }
                Content c = Loading.Content.GetAsset(asset);
                if (c == null) { job.Done.Add(s.Key); Log.Error("mod dump: model " + asset + " is not in the content index"); continue; }
                if (!c.HasAsset)
                {
                    if (job.Requested.Add(asset))
                    {
                        var token = new LoadingToken(typeof(ModDump));
                        token.AddLoadable(Loading.GetResourceLoadable(c));
                        Loading.Engine.LoadToken(token, result => Log.Info("mod dump: model " + asset + " loaded: " + result));
                    }
                    continue;
                }
                job.Done.Add(s.Key);
                UnityEngine.Object loaded = c.Asset;
                GameObject model = loaded as GameObject ?? (loaded is Component ? ((Component)loaded).gameObject : null);
                if (model == null) { Log.Error("mod dump: " + asset + " is a " + (loaded == null ? "null" : loaded.GetType().FullName) + ", not a model"); continue; }
                try { DumpSkin(job, s.Key, CarChoice.SkinName(s.Value), asset, model); }
                catch (Exception e) { Log.Error("mod dump: skin " + s.Key + " failed: " + e); }
            }
        }

        // ================================================================== textures

        private static void DumpSkin(Job job, int number, string skinName, string asset, GameObject prefab)
        {
            if (prefab == null) { Log.Error("mod dump: " + asset + " is not a model"); return; }
            string dir = Path.Combine(job.Dir, "skin-" + number.ToString("00") + "-" + Safe(skinName));
            Directory.CreateDirectory(dir);
            var list = new StringBuilder();
            list.Append("Car: ").Append(job.CarName).Append(" (car ").Append(job.CarId).Append(")\r\n");
            list.Append("Skin ").Append(number).Append(": ").Append(skinName).Append(" (model ").Append(asset).Append(")\r\n\r\n");
            list.Append("Each line: renderer > material [shader] main=property:texture WxH, then the other textures.\r\n");
            list.Append("A texture \"match\" in mod.json is a part of the material name or of the main texture name.\r\n\r\n");

            var written = new Dictionary<Texture, string>();
            var examples = new List<string>();
            foreach (Renderer r in prefab.GetComponentsInChildren<Renderer>(true))
            {
                Material[] mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    Material m = mats[i];
                    if (m == null) continue;
                    string prop;
                    Texture main = CosmeticMods.MainTexture(m, out prop);
                    list.Append(PathOf(r.transform, prefab.transform)).Append(" > ").Append(m.name)
                        .Append(" [").Append(m.shader != null ? m.shader.name : "?").Append("]");
                    list.Append(" main=").Append(prop ?? "-").Append(':').Append(main != null ? main.name + " " + main.width + "x" + main.height : "-");
                    try
                    {
                        foreach (string p in m.GetTexturePropertyNames())
                        {
                            if (p == prop) continue;
                            Texture t = m.GetTexture(p);
                            if (t != null) list.Append("  ").Append(p).Append(':').Append(t.name);
                        }
                    }
                    catch { }
                    list.Append("\r\n");
                    if (main == null || written.ContainsKey(main)) continue;
                    string file = Safe(main.name.Length > 0 ? main.name : m.name) + ".png";
                    string error = SavePng(main, Path.Combine(dir, file));
                    written[main] = error == null ? file : null;
                    if (error != null) list.Append("    (PNG not written: ").Append(error).Append(")\r\n");
                    else examples.Add("    { \"match\": \"" + Json(main.name) + "\", \"file\": \"" + Json(file) + "\" }");
                }
            }
            File.WriteAllText(Path.Combine(dir, "materials.txt"), list.ToString(), Encoding.UTF8);
            File.WriteAllText(Path.Combine(dir, "mod.json.example"),
                "{\r\n  \"name\": \"My " + Json(job.CarName) + " paint\",\r\n  \"author\": \"me\",\r\n  \"version\": \"1.0\",\r\n"
                + "  \"car\": \"" + Json(job.CarName) + "\",\r\n  \"skin\": \"" + number + "\",\r\n  \"textures\": [\r\n"
                + string.Join(",\r\n", examples.ToArray()) + "\r\n  ],\r\n  \"sounds\": [],\r\n  \"enabled\": true\r\n}\r\n", Encoding.UTF8);
            Log.Info("mod dump: " + job.CarName + " skin " + number + " " + skinName + ": " + written.Count(kv => kv.Value != null) + " texture(s) -> " + dir);
        }

        /// <summary>Copies any texture (usually compressed and not readable) through the GPU into a PNG.</summary>
        internal static string SavePng(Texture tex, string path)
        {
            if (!(tex is Texture2D)) return "not a 2D texture";
            RenderTexture rt = RenderTexture.GetTemporary(tex.width, tex.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default);
            RenderTexture previous = RenderTexture.active;
            try
            {
                Graphics.Blit(tex, rt);
                RenderTexture.active = rt;
                var copy = new Texture2D(tex.width, tex.height, TextureFormat.RGBA32, false);
                copy.ReadPixels(new Rect(0, 0, tex.width, tex.height), 0, 0);
                copy.Apply();
                File.WriteAllBytes(path, copy.EncodeToPNG());
                UnityEngine.Object.Destroy(copy);
                return null;
            }
            catch (Exception e) { return e.Message; }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        // ================================================================== sounds

        /// <summary>CosmeticSounds hooks: a sound event that a car played (or that no car owns: car null).</summary>
        internal static void Heard(PlayerData car, AudioEventAsset asset, string kind)
        {
            if (car == null || Jobs.Count == 0) return;
            Job job;
            if (!Jobs.TryGetValue(car.CharacterId, out job)) return;
            string line = (asset.Path ?? "?") + "\t" + asset.name + "\t" + kind + "\t" + (asset.IsOneShot ? "one-shot" : "loop")
                          + "\t" + (asset.Localizable ? "voice" : "sfx");
            int[] count;
            if (!job.Sounds.TryGetValue(line, out count)) { count = new int[1]; job.Sounds[line] = count; }
            count[0]++;
            job.SoundsDirty = true;
        }

        private static void WriteSounds(Job job)
        {
            if (!job.SoundsDirty) return;
            job.SoundsDirty = false;
            try
            {
                var sb = new StringBuilder();
                sb.Append("Sound events played by ").Append(job.CarName).Append(" in this session (any skin, any player).\r\n");
                sb.Append("A sound \"match\" in mod.json is a part of the event path or of the asset name.\r\n");
                sb.Append("follow = plays on the car (loops supported), point = one-shot at a spot near the car.\r\n\r\n");
                sb.Append("event path\tasset name\tkind\ttype\tvolume group\ttimes\r\n");
                foreach (KeyValuePair<string, int[]> kv in job.Sounds.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
                    sb.Append(kv.Key).Append('\t').Append(kv.Value[0]).Append("\r\n");
                File.WriteAllText(Path.Combine(job.Dir, "sounds.txt"), sb.ToString(), Encoding.UTF8);
            }
            catch (Exception e) { Log.Error("mod dump: sounds.txt: " + e.Message); }
        }

        // ================================================================== screenshot

        /// <summary>Renders the main game camera into mods\_dump\shot-*.png. Returns the file, or null.</summary>
        internal static string Screenshot()
        {
            try
            {
                Camera cam = Camera.main;
                if (cam == null) cam = Camera.allCameras.Where(c => c.enabled && c.targetTexture == null).OrderBy(c => c.depth).FirstOrDefault();
                if (cam == null) { Log.Error("mods: screenshot: no camera"); return null; }
                int w = Screen.width > 64 ? Screen.width : 1280, h = Screen.height > 64 ? Screen.height : 720;
                var rt = new RenderTexture(w, h, 24);
                RenderTexture old = cam.targetTexture, active = RenderTexture.active;
                cam.targetTexture = rt;
                cam.Render();
                cam.targetTexture = old;
                RenderTexture.active = rt;
                var img = new Texture2D(w, h, TextureFormat.RGB24, false);
                img.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                img.Apply();
                RenderTexture.active = active;
                Directory.CreateDirectory(DumpFolder);
                string file = Path.Combine(DumpFolder, "shot-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".png");
                File.WriteAllBytes(file, img.EncodeToPNG());
                UnityEngine.Object.Destroy(img);
                UnityEngine.Object.Destroy(rt);
                Log.Info("mods: screenshot " + file + " (" + cam.name + " " + w + "x" + h + ")");
                return file;
            }
            catch (Exception e) { Log.Error("mods: screenshot failed: " + e); return null; }
        }

        // ================================================================== helpers

        private static string PathOf(Transform t, Transform root)
        {
            var parts = new List<string>();
            for (Transform x = t; x != null && x != root; x = x.parent) parts.Add(x.name);
            parts.Reverse();
            return parts.Count == 0 ? root.name : string.Join("/", parts.ToArray());
        }

        private static string Safe(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s ?? "")
                sb.Append(char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.' ? c : (c == ' ' ? '_' : '-'));
            string r = sb.ToString().Trim('.', '-');
            return r.Length == 0 ? "unnamed" : r;
        }

        private static string Json(string s) => (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");
    }
}
