using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Assets.ClientApiObjects;
using HeavyMetalMachines;
using HeavyMetalMachines.HMMChat;
using HeavyMetalMachines.Match;
using HeavyMetalMachines.VFX;
using Pocketverse;
using UnityEngine;

namespace HmmReborn
{
    /// <summary>
    /// Cosmetic car mods (docs/mods/especificacao.md): folders under &lt;game&gt;\mods\, each with a mod.json naming a car,
    /// optionally one skin, replacement textures and replacement sounds. Purely visual/audible and only on this player's
    /// screen. Read once when the hub starts; "/mods reload" reads them again. Never active on match servers.
    /// This class owns loading, the /mods command and textures; CosmeticSounds owns sounds, ModDump the dump tool.
    /// </summary>
    public class CosmeticMods : MonoBehaviour
    {
        internal const int MaxTextureSize = 4096;
        private const float ApplyInterval = 0.5f;
        private static readonly string[] TextureExtensions = { ".png", ".jpg", ".jpeg" };
        private static readonly string[] SoundExtensions = { ".wav", ".ogg", ".mp3" };

        internal sealed class TextureRule
        {
            public string Match;       // lower case
            public string File;        // full path
            public Texture2D Texture;  // loaded at mod load, null when it failed
            public int Applied;        // material slots replaced so far (for /mods)
        }

        internal sealed class SoundRule
        {
            public string Match;       // lower case
            public string File;        // full path
            public float Volume = 1f;
            public bool PitchByRpm = true;
            public int Played;         // replacements so far (for /mods)
            public int Unattributed;   // matching sounds that were not tied to any car (not supported)
            public string Error;       // set when FMOD could not open the file
        }

        internal sealed class Mod
        {
            public string Folder;      // folder name (sort key)
            public string Dir;
            public string Name, Author, Version;
            public string CarWish, SkinWish;
            public int CarId = -1;     // resolved lazily, once the game's car collection is loaded
            public bool CarResolved;
            public int Skin = -1;      // -1 = any
            public readonly List<TextureRule> Textures = new List<TextureRule>();
            public readonly List<SoundRule> Sounds = new List<SoundRule>();
            public readonly List<string> Errors = new List<string>();
            public bool Usable => CarResolved && CarId >= 0;
        }

        private static CosmeticMods _instance;
        private static readonly List<Mod> Loaded = new List<Mod>();
        private static readonly List<string> FolderErrors = new List<string>();
        private static bool _loadedOnce;
        private static int _generation; // bumped on reload: material clones of an older generation are rebuilt

        // Textures applied to live cars: original materials per renderer, so a reload can restore them.
        private static readonly Dictionary<Renderer, Material[]> Originals = new Dictionary<Renderer, Material[]>();
        // One clone per (original material, texture rule): shared by every car using that material.
        private static readonly Dictionary<string, Material> Clones = new Dictionary<string, Material>();
        private static readonly HashSet<Material> OurClones = new HashSet<Material>();
        private float _nextApply;

        internal static IList<Mod> Mods => Loaded;
        internal static string ModsFolder => Path.Combine(Log.GameFolder(), "mods");

        // ================================================================== lifetime

        /// <summary>HMMHub.Start (client only): load the mods once and start applying them.</summary>
        public static void Attach(HMMHub hub)
        {
            if (Entry.ServerMode || hub == null) return;
            if (_instance == null) _instance = hub.GetComponent<CosmeticMods>() ?? hub.gameObject.AddComponent<CosmeticMods>();
            if (!_loadedOnce)
            {
                _loadedOnce = true;
                Load();
            }
        }

        private void Update()
        {
            if (Entry.ServerMode) return;
            try { ModDump.Tick(); } catch (Exception e) { Log.Error("mod dump: " + e); }
            if (Time.unscaledTime < _nextApply) return;
            _nextApply = Time.unscaledTime + ApplyInterval;
            try { ApplyToAllCars(); } catch (Exception e) { Log.Error("mods: apply failed: " + e); }
        }

        private void LateUpdate()
        {
            if (Entry.ServerMode) return;
            try { CosmeticSounds.Tick(); } catch (Exception e) { Log.Error("mods: sound update failed: " + e); }
        }

        // ================================================================== loading

        private static void Load()
        {
            Loaded.Clear();
            FolderErrors.Clear();
            string root = ModsFolder;
            if (!Directory.Exists(root))
            {
                Log.Info("mods: no mods folder (" + root + ")");
                return;
            }
            IEnumerable<string> dirs;
            try { dirs = Directory.GetDirectories(root).OrderBy(d => Path.GetFileName(d), StringComparer.OrdinalIgnoreCase).ToList(); }
            catch (Exception e) { FolderErrors.Add("cannot read the mods folder: " + e.Message); Log.Error("mods: " + e.Message); return; }

            foreach (string dir in dirs)
            {
                string folder = Path.GetFileName(dir);
                if (folder.StartsWith("_", StringComparison.Ordinal) || folder.StartsWith(".", StringComparison.Ordinal)) continue; // _dump etc.
                string json = Path.Combine(dir, "mod.json");
                if (!File.Exists(json)) { FolderErrors.Add(folder + ": no mod.json, skipped"); continue; }
                Mod mod = null;
                try { mod = ReadMod(dir, json); }
                catch (Exception e) { FolderErrors.Add(folder + ": " + e.Message + ", skipped"); }
                if (mod != null) Loaded.Add(mod);
            }
            foreach (string err in FolderErrors) Log.Error("mods: " + err);
            foreach (Mod m in Loaded)
            {
                Log.Info("mods: loaded '" + m.Name + "' (" + m.Folder + ") car=" + m.CarWish + " skin=" + (m.SkinWish ?? "any")
                         + " textures=" + m.Textures.Count(t => t.Texture != null) + "/" + m.Textures.Count + " sounds=" + m.Sounds.Count);
                foreach (string err in m.Errors) Log.Error("mods: " + m.Folder + ": " + err);
            }
            Log.Info("mods: " + Loaded.Count + " mod(s) loaded from " + root);
        }

        private static Mod ReadMod(string dir, string jsonPath)
        {
            var root = ModJson.Parse(File.ReadAllText(jsonPath)) as Dictionary<string, object>;
            if (root == null) throw new FormatException("mod.json must hold one { } object");
            if (!ModJson.Bool(root, "enabled", true)) throw new Exception("disabled (\"enabled\": false)");
            var mod = new Mod
            {
                Folder = Path.GetFileName(dir),
                Dir = dir,
                Name = ModJson.Str(root, "name") ?? Path.GetFileName(dir),
                Author = ModJson.Str(root, "author") ?? "?",
                Version = ModJson.Str(root, "version") ?? "?",
                CarWish = ModJson.Str(root, "car"),
            };
            if (string.IsNullOrEmpty(mod.CarWish)) throw new FormatException("\"car\" is missing");
            string skin = ModJson.Str(root, "skin");
            if (!string.IsNullOrEmpty(skin) && !skin.Equals("any", StringComparison.OrdinalIgnoreCase))
            {
                int n;
                if (!int.TryParse(skin.Trim().TrimStart('#'), out n) || n < 0) throw new FormatException("\"skin\" must be \"any\" or a skin number, not '" + skin + "'");
                mod.Skin = n;
                mod.SkinWish = n.ToString();
            }

            foreach (Dictionary<string, object> t in ModJson.Objects(root, "textures"))
            {
                string match = ModJson.Str(t, "match"), file = ModJson.Str(t, "file");
                string err = CheckEntry(dir, match, file, TextureExtensions, out string full);
                if (err != null) { mod.Errors.Add("texture '" + match + "': " + err); continue; }
                var rule = new TextureRule { Match = match.ToLowerInvariant(), File = full };
                rule.Texture = LoadTexture(full, out err);
                if (rule.Texture == null) { mod.Errors.Add("texture '" + match + "' (" + file + "): " + err); continue; }
                mod.Textures.Add(rule);
            }
            foreach (Dictionary<string, object> s in ModJson.Objects(root, "sounds"))
            {
                string match = ModJson.Str(s, "match"), file = ModJson.Str(s, "file");
                string err = CheckEntry(dir, match, file, SoundExtensions, out string full);
                if (err != null) { mod.Errors.Add("sound '" + match + "': " + err); continue; }
                float volume = ModJson.Num(s, "volume", 1f);
                mod.Sounds.Add(new SoundRule
                {
                    Match = match.ToLowerInvariant(),
                    File = full,
                    Volume = Mathf.Clamp(volume, 0f, 4f),
                    PitchByRpm = ModJson.Bool(s, "pitchByRpm", true),
                });
            }
            if (mod.Textures.Count == 0 && mod.Sounds.Count == 0 && mod.Errors.Count == 0) mod.Errors.Add("no textures and no sounds: nothing to do");
            return mod;
        }

        /// <summary>The entry needs a match and a file of a supported type that sits inside the mod's own folder.</summary>
        private static string CheckEntry(string dir, string match, string file, string[] extensions, out string full)
        {
            full = null;
            if (string.IsNullOrEmpty(match) || match.Trim().Length == 0) return "\"match\" is missing";
            if (string.IsNullOrEmpty(file)) return "\"file\" is missing";
            if (Path.IsPathRooted(file) || file.Replace('\\', '/').Split('/').Contains("..")) return "\"file\" must be inside the mod folder";
            string ext = Path.GetExtension(file).ToLowerInvariant();
            if (!extensions.Contains(ext)) return "file type " + ext + " is not supported (use " + string.Join(", ", extensions) + ")";
            full = Path.Combine(dir, file);
            if (!File.Exists(full)) return "file " + file + " not found";
            return null;
        }

        private static Texture2D LoadTexture(string path, out string error)
        {
            error = null;
            try
            {
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true);
                if (!tex.LoadImage(File.ReadAllBytes(path), true))
                {
                    Destroy(tex);
                    error = "not a valid PNG/JPG image";
                    return null;
                }
                if (tex.width > MaxTextureSize || tex.height > MaxTextureSize)
                {
                    error = "image is " + tex.width + "x" + tex.height + ", the limit is " + MaxTextureSize + "x" + MaxTextureSize;
                    Destroy(tex);
                    return null;
                }
                tex.name = "mod:" + Path.GetFileName(path);
                return tex;
            }
            catch (Exception e)
            {
                error = e.Message;
                return null;
            }
        }

        // ================================================================== reload

        internal static void Reload()
        {
            RestoreAllTextures();
            CosmeticSounds.StopAll(true);
            foreach (Mod m in Loaded)
                foreach (TextureRule t in m.Textures)
                    if (t.Texture != null) Destroy(t.Texture);
            foreach (Material c in OurClones) if (c != null) Destroy(c);
            OurClones.Clear();
            Clones.Clear();
            _generation++;
            Load();
            ApplyToAllCars();
        }

        private static void RestoreAllTextures()
        {
            foreach (KeyValuePair<Renderer, Material[]> kv in Originals)
                if (kv.Key != null) kv.Key.sharedMaterials = kv.Value;
            Originals.Clear();
        }

        // ================================================================== cars and skins

        private static CollectionScriptableObject Collection => GameHubBehaviour.Hub == null ? null : GameHubBehaviour.Hub.InventoryColletion;

        /// <summary>Resolves "car" of every mod once the game's car list exists.</summary>
        private static void ResolveCars()
        {
            CollectionScriptableObject coll = Collection;
            if (coll == null || coll.AllCharactersByCharacterId == null || coll.AllCharactersByCharacterId.Count == 0) return;
            foreach (Mod m in Loaded)
            {
                if (m.CarResolved) continue;
                m.CarResolved = true;
                m.CarId = CarChoice.Resolve(m.CarWish, coll.AllCharactersByCharacterId);
                if (m.CarId < 0)
                {
                    m.Errors.Add("car '" + m.CarWish + "' not found (use the name or number from skins.txt)");
                    Log.Error("mods: " + m.Folder + ": car '" + m.CarWish + "' not found");
                    continue;
                }
                int skins = SkinCount(m.CarId);
                if (m.Skin >= 0 && skins > 0 && m.Skin >= skins)
                {
                    m.Errors.Add("skin " + m.Skin + " does not exist for this car (0.." + (skins - 1) + ")");
                    Log.Error("mods: " + m.Folder + ": skin " + m.Skin + " does not exist");
                }
                Log.Info("mods: " + m.Folder + " is for car " + m.CarId + " " + CarLabel(m.CarId) + (m.Skin >= 0 ? " skin " + m.Skin : ""));
            }
        }

        internal static string CarLabel(int carId)
        {
            CollectionScriptableObject coll = Collection;
            IItemType item;
            return coll != null && coll.AllCharactersByCharacterId != null && coll.AllCharactersByCharacterId.TryGetValue(carId, out item)
                ? CarChoice.DisplayName(item) : "#" + carId;
        }

        private static int SkinCount(int carId)
        {
            CollectionScriptableObject coll = Collection;
            IItemType item;
            if (coll == null || !coll.AllCharactersByCharacterId.TryGetValue(carId, out item)) return 0;
            return CarChoice.SkinsOf(item.Id).Count;
        }

        /// <summary>The skin number (skins.txt numbering) a player's car wears now; 0 = the original.</summary>
        internal static int SkinNumber(PlayerData p)
        {
            CollectionScriptableObject coll = Collection;
            IItemType car;
            if (p == null || coll == null || !coll.AllCharactersByCharacterId.TryGetValue(p.CharacterId, out car)) return 0;
            Guid worn = p.Customizations == null ? Guid.Empty : p.Customizations.GetGuidBySlot(HeavyMetalMachines.DataTransferObjects.Battlepass.PlayerCustomizationSlot.Skin);
            if (worn == Guid.Empty) return 0;
            List<IItemType> skins = CarChoice.SkinsOf(car.Id);
            for (int i = 0; i < skins.Count; i++) if (skins[i].Id == worn) return i;
            return 0;
        }

        /// <summary>Mods that apply to this car and skin, in folder order (later ones win).</summary>
        internal static List<Mod> ModsFor(int carId, int skin)
        {
            var list = new List<Mod>();
            foreach (Mod m in Loaded)
                if (m.Usable && m.CarId == carId && (m.Skin < 0 || m.Skin == skin)) list.Add(m);
            return list;
        }

        internal static bool AnySounds => Loaded.Any(m => m.Sounds.Count > 0);

        // ================================================================== textures on live cars

        private static bool InMatch(HMMHub hub) =>
            hub != null && hub.State != null && hub.State.Current != null && hub.State.Current.StateKind == GameState.GameStateKind.Game
            && hub.Players != null && hub.Players.PlayersAndBots != null;

        private static void ApplyToAllCars()
        {
            if (Loaded.Count == 0) return;
            ResolveCars();
            HMMHub hub = GameHubBehaviour.Hub;
            if (!InMatch(hub)) return;
            foreach (PlayerData p in hub.Players.PlayersAndBots) ApplyToCar(p);
        }

        /// <summary>CarSwap.Rebuild on this client: the model was rebuilt, apply right away instead of at the next tick.</summary>
        public static void CarChanged(PlayerData p)
        {
            if (Entry.ServerMode || Loaded.Count == 0) return;
            try
            {
                ResolveCars();
                ApplyToCar(p);
            }
            catch (Exception e) { Log.Error("mods: apply after car swap failed: " + e); }
        }

        /// <summary>
        /// Idempotent: every material slot of every renderer of the car's model either keeps its original material, or
        /// gets the clone of that material with the winning rule's texture. Renderers that an effect switched back to an
        /// original material are fixed on the next tick.
        /// </summary>
        private static void ApplyToCar(PlayerData p)
        {
            if (p == null || p.CharacterInstance == null) return;
            List<Mod> mods = ModsFor(p.CharacterId, SkinNumber(p));
            // Cars without mods may still carry our clones (the car or skin changed): give the originals back.
            Transform model = Model(p);
            if (model == null) return;
            Renderer[] renderers = model.GetComponentsInChildren<Renderer>(true);
            var rules = mods.SelectMany(m => m.Textures).Where(t => t.Texture != null).ToList();
            foreach (Renderer r in renderers)
            {
                if (r == null) continue;
                Material[] current = r.sharedMaterials;
                Material[] original;
                bool known = Originals.TryGetValue(r, out original) && original.Length == current.Length;
                if (!known) original = (Material[])current.Clone();
                // Slots the game changed since we stored them (not one of our clones) become the new originals.
                for (int i = 0; i < current.Length; i++)
                    if (current[i] != null && !OurClones.Contains(current[i])) original[i] = current[i];

                Material[] wanted = new Material[original.Length];
                bool changed = false;
                for (int i = 0; i < original.Length; i++)
                {
                    TextureRule rule = rules.Count == 0 ? null : Winner(rules, original[i]);
                    wanted[i] = rule == null ? original[i] : CloneFor(original[i], rule);
                    if (wanted[i] != current[i]) changed = true;
                }
                if (rules.Count == 0 && !known) continue; // never touched, nothing to do
                Originals[r] = original;
                if (!changed) continue;
                r.sharedMaterials = wanted;
                if (rules.Count == 0) Originals.Remove(r);
            }
        }

        internal static Transform Model(PlayerData p)
        {
            Identifiable car = p.CharacterInstance;
            if (car == null) return null;
            var spawn = car.GetBitComponent<HeavyMetalMachines.Combat.SpawnController>();
            return spawn != null && spawn.Renderer != null ? spawn.Renderer : car.transform;
        }

        /// <summary>The last rule whose match is part of the material's name or its main texture's name.</summary>
        private static TextureRule Winner(List<TextureRule> rules, Material m)
        {
            if (m == null) return null;
            string matName = (m.name ?? "").ToLowerInvariant();
            Texture main = MainTexture(m, out _);
            string texName = main == null ? "" : (main.name ?? "").ToLowerInvariant();
            for (int i = rules.Count - 1; i >= 0; i--)
                if (matName.Contains(rules[i].Match) || (texName.Length > 0 && texName.Contains(rules[i].Match))) return rules[i];
            return null;
        }

        private static Material CloneFor(Material original, TextureRule rule)
        {
            string key = original.GetInstanceID() + "|" + rule.GetHashCode() + "|" + _generation;
            Material clone;
            if (Clones.TryGetValue(key, out clone) && clone != null) return clone;
            string prop;
            Texture old = MainTexture(original, out prop);
            if (prop == null) return original; // a material without a main texture cannot take one
            clone = new Material(original) { name = original.name + " (mod)" };
            if (old != null)
            {
                // Keep the original sampling where possible.
                rule.Texture.wrapMode = old.wrapMode;
                rule.Texture.filterMode = old.filterMode;
                rule.Texture.anisoLevel = old.anisoLevel;
            }
            clone.SetTexture(prop, rule.Texture);
            Clones[key] = clone;
            OurClones.Add(clone);
            rule.Applied++;
            Log.Info("mods: texture " + Path.GetFileName(rule.File) + " -> material " + original.name + "." + prop
                     + " (was " + (old == null ? "none" : old.name + " " + old.width + "x" + old.height) + ")");
            return clone;
        }

        /// <summary>The material's main (albedo) texture property: _MainTex, else the first likely albedo name.</summary>
        internal static Texture MainTexture(Material m, out string property)
        {
            property = null;
            if (m == null) return null;
            if (m.HasProperty("_MainTex")) { property = "_MainTex"; return m.GetTexture("_MainTex"); }
            string[] names;
            try { names = m.GetTexturePropertyNames(); } catch { names = new string[0]; }
            foreach (string hint in new[] { "albedo", "diffuse", "basecolor", "base", "main", "color" })
                foreach (string n in names)
                    if (n.ToLowerInvariant().Contains(hint)) { property = n; return m.GetTexture(n); }
            return null;
        }

        // ================================================================== /mods

        /// <summary>"/mods", "/mods reload" and "/mods shot" typed in the match chat (never sent to the server).</summary>
        internal static void Command(ChatService chat, string arg)
        {
            arg = (arg ?? "").Trim().ToLowerInvariant();
            if (arg == "reload")
            {
                Reload();
                Say(chat, "Mods reloaded.");
                arg = "";
            }
            else if (arg == "shot")
            {
                string file = ModDump.Screenshot();
                Say(chat, file == null ? "Screenshot failed (see the log)." : "Screenshot saved: mods\\_dump\\" + Path.GetFileName(file));
                return;
            }
            else if (arg.Length > 0)
            {
                Say(chat, "Use /mods, /mods reload or /mods shot.");
                return;
            }
            ResolveCars();
            if (Loaded.Count == 0 && FolderErrors.Count == 0)
            {
                Say(chat, "No mods. Put mod folders in " + ModsFolder + " and type /mods reload.");
                return;
            }
            Say(chat, "[ffcc00]Mods[-]: " + Loaded.Count + " loaded (folder: mods). /mods reload reads them again.");
            foreach (string e in FolderErrors) Say(chat, "[ff6666]" + e + "[-]");
            if (AnySounds) Say(chat, "Sounds: " + CosmeticSounds.Status + ".");
            foreach (Mod m in Loaded)
            {
                string car = m.Usable ? CarLabel(m.CarId) : m.CarWish + " (?)";
                Say(chat, "[ffcc00]" + m.Name + "[-] " + m.Version + " by " + m.Author + " - " + car + (m.Skin >= 0 ? " skin " + m.Skin : " any skin")
                          + " - textures " + m.Textures.Count + " (used " + m.Textures.Sum(t => t.Applied) + "), sounds " + m.Sounds.Count
                          + " (played " + m.Sounds.Sum(s => s.Played) + ")");
                foreach (string e in m.Errors) Say(chat, "  [ff6666]" + e + "[-]");
                foreach (SoundRule s in m.Sounds)
                {
                    if (s.Error != null) Say(chat, "  [ff6666]sound '" + s.Match + "': " + s.Error + "[-]");
                    if (s.Unattributed > 0 && s.Played == 0)
                        Say(chat, "  [ff6666]sound '" + s.Match + "': matches " + s.Unattributed + " sound(s) not tied to a car (HUD, announcer, far hits): not supported yet[-]");
                }
            }
        }

        internal static void Say(ChatService chat, string text)
        {
            Log.Info("mods> " + text);
            if (chat != null) chat.ClientReceiveLogMessage(text);
        }
    }
}
