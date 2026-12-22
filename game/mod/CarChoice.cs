using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Assets.ClientApiObjects;
using Assets.ClientApiObjects.Components;
using HeavyMetalMachines;
using HeavyMetalMachines.Configuring.Instances;
using HeavyMetalMachines.Localization;
using HeavyMetalMachines.Match;
using Pocketverse;

namespace HmmReborn
{
    /// <summary>
    /// Car, skin, team and emotes chosen before the match instead of in a pick screen. The client appends its choices to
    /// the login name ("name#car#skin#team#emotes"); the server strips them before the game sees the name and applies
    /// them. Also gives bots the host's chosen cars, frees spectator seats, and owns the canonical skin numbering
    /// (SkinsOf) shared by skins.txt, the chat commands and the API's "carId:skinNumber" store ids.
    /// </summary>
    public static class CarChoice
    {
        private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly System.Random Rng = new System.Random();

        // Wishes from the login, per player name, kept for the process lifetime (the server runs one match).
        private static readonly Dictionary<string, string> CarWish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, string> SkinWishes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, string> TeamWish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // Bot picks per team, to keep random bots on different cars.
        private static readonly Dictionary<string, int> BotPicks = new Dictionary<string, int>();

        private static bool _carsLogged;
        private static bool _skinListWritten;
        private static int _lastNarratorSeat = -1;
        private static HashSet<string> _shipped;

        // ------------------------------------------------------------------ client

        // Before AuthenticationSerializer writes the login name.
        public static string LoginName(string name)
        {
            string[] fields = { Entry.Car, Entry.Skin, Entry.Team, Emotes.LoginField };
            int last = -1;
            for (int i = 0; i < fields.Length; i++) if (fields[i] != null) last = i;
            if (last < 0) return name;
            var sb = new StringBuilder(name);
            for (int i = 0; i <= last; i++) sb.Append('#').Append(fields[i] ?? "");
            return sb.ToString();
        }

        // UserInfo.InternalConnectToServer(narrator, ...): spectators log in as the game's narrator.
        public static bool Narrator(bool narrator)
        {
            if (!narrator && Entry.Spectate) Log.Info("connecting as a spectator (narrator)");
            return narrator || Entry.Spectate;
        }

        // ------------------------------------------------------------------ server: login

        // AuthenticationManager.FakeAuthentication(username, ...): the game only ever sees the real name.
        public static string TakeFromLogin(string login)
        {
            if (login == null) return null;
            int hash = login.IndexOf('#');
            if (hash < 0) return login;
            string name = login.Substring(0, hash);
            string[] parts = login.Substring(hash + 1).Split('#');
            string car = parts.Length > 0 ? parts[0] : "";
            string skin = parts.Length > 1 ? parts[1] : "";
            string team = parts.Length > 2 ? parts[2] : "";
            if (car.Length > 0) CarWish[name] = car;
            if (skin.Length > 0) SkinWishes[name] = skin;
            if (team == "red" || team == "blue") TeamWish[name] = team;
            if (parts.Length > 3 && parts[3].Length > 0) Emotes.Wish(name, parts[3]);
            Log.Info("player " + name + " wants car '" + car + "' skin '" + skin + "' team '" + team + "'");
            return name;
        }

        // Start of AuthenticationManager.FakeRequest: the team wish decides the side the game puts the player on.
        public static void ChooseTeam(object authManager, string username)
        {
            string team;
            if (authManager == null || username == null || !TeamWish.TryGetValue(username, out team)) return;
            FieldInfo f = authManager.GetType().GetField("_nextPlayerOnRedTeam", AnyInstance);
            if (f == null) { Log.Error("team wish: _nextPlayerOnRedTeam not found"); return; }
            f.SetValue(authManager, team == "red");
        }

        // Start of AuthenticationManager.FakeNarrator: the game counts narrator logins up only (two seats, addresses 100
        // and 101), so after two logins nobody could watch again. Point the counter at the lowest seat that is free now.
        public static void FreeNarratorSeats(object authManager)
        {
            HMMHub hub = GameHubBehaviour.Hub;
            if (authManager == null || hub == null || hub.Players == null) return;
            List<PlayerData> narrators = hub.Players.Narrators ?? new List<PlayerData>();
            int seat = 2;
            for (int n = 0; n < 2; n++)
            {
                if (narrators.Any(p => p != null && p.PlayerAddress == 100 + n)) continue;
                seat = n;
                break;
            }
            FieldInfo f = authManager.GetType().GetField("_narratorCount", AnyInstance);
            if (f == null) { Log.Error("spectator seats: _narratorCount not found"); return; }
            f.SetValue(authManager, seat);
            if (seat != _lastNarratorSeat)
            {
                _lastNarratorSeat = seat;
                Log.Info("spectator seats: " + narrators.Count + " watching, next seat " + (seat < 2 ? (100 + seat).ToString() : "none"));
            }
        }

        // ------------------------------------------------------------------ server: skip character selection

        // Replaces the config read of the slot's car in SkipSwordfishServerExecuteCharacterSelection.GetCharacterId.
        public static int CharacterIndex(IConfigLoader config, ConfigInstance inst, PlayerData player, object selection)
        {
            int fallback = config.GetIntValue(inst);
            try
            {
                Dictionary<int, IItemType> cars = CarsOf(selection);
                if (cars == null) return fallback;
                if (!_carsLogged)
                {
                    _carsLogged = true;
                    Log.Info("cars: " + string.Join(", ", cars.OrderBy(kv => kv.Key).Select(kv => kv.Key + "=" + Names(kv.Value)).ToArray()));
                }
                WriteSkinListOnce(GameHubBehaviour.Hub);
                if (player == null) return fallback;
                if (player.IsBot) return BotCar(player, cars, fallback);

                Log.Info("player " + player.Name + " is " + player.Team + " #" + (player.TeamSlot + 1));
                try { Emotes.ApplyToPlayer(player); } catch (Exception e) { Log.Error("emotes at pick failed: " + e.Message); }
                string wish;
                if (player.Name == null || !CarWish.TryGetValue(player.Name, out wish)) return fallback;
                int id = Resolve(wish, cars);
                if (id >= 0) return id;
                Log.Error("unknown car '" + wish + "' for " + player.Name + "; using slot default " + fallback);
            }
            catch (Exception e) { Log.Error("car choice failed: " + e); }
            return fallback;
        }

        private static Dictionary<int, IItemType> CarsOf(object selection)
        {
            object coll = null;
            if (selection != null)
            {
                FieldInfo f = selection.GetType().GetField("_collectionScriptableObject", AnyInstance);
                coll = f == null ? null : f.GetValue(selection);
            }
            var c = coll as CollectionScriptableObject;
            if (c == null)
            {
                HMMHub hub = GameHubBehaviour.Hub;
                c = hub == null ? null : hub.InventoryColletion;
            }
            return c == null ? null : c.AllCharactersByCharacterId;
        }

        private static int BotCar(PlayerData bot, Dictionary<int, IItemType> cars, int fallback)
        {
            string[] list = bot.Team == TeamKind.Red ? Entry.RedBotCars : bot.Team == TeamKind.Blue ? Entry.BluBotCars : null;
            if (list == null) return fallback;
            HMMHub hub = GameHubBehaviour.Hub;
            List<PlayerData> teamBots = hub.Players.Bots.Where(b => b != null && b.Team == bot.Team).OrderBy(b => b.TeamSlot).ToList();
            int index = teamBots.IndexOf(bot);
            if (index < 0) index = teamBots.FindIndex(b => b.TeamSlot == bot.TeamSlot);
            string wish = list.Length == 1 && IsRandom(list[0]) ? list[0] : index >= 0 && index < list.Length ? list[index] : null;
            if (wish == null || wish.Equals("default", StringComparison.OrdinalIgnoreCase)) return fallback;

            string teamKey = bot.Team + ":";
            int id;
            if (IsRandom(wish))
            {
                var taken = new HashSet<int>(BotPicks.Where(kv => kv.Key.StartsWith(teamKey) && kv.Key != teamKey + bot.Name).Select(kv => kv.Value));
                List<int> free = cars.Keys.Where(k => !taken.Contains(k)).ToList();
                if (free.Count == 0) free = cars.Keys.ToList();
                id = free[Rng.Next(free.Count)];
            }
            else
            {
                id = Resolve(wish, cars);
                if (id < 0)
                {
                    Log.Error("unknown bot car '" + wish + "' for " + bot.Name + "; using slot default " + fallback);
                    return fallback;
                }
            }
            BotPicks[teamKey + bot.Name] = id;
            Log.Info("bot " + bot.Name + " (" + bot.Team + " #" + (index + 1) + ") gets car " + id);
            return id;
        }

        // Replaces the config read of the slot's skin in GetSkinId: the game takes the car's skin with this item name.
        public static string SkinItemName(IConfigLoader config, ConfigInstance inst, PlayerData player, Guid characterId)
        {
            string fallback = config.GetValue(inst);
            try
            {
                string wish = SkinWish(player);
                if (wish == null) return fallback;
                IItemType skin = ResolveSkin(wish, characterId);
                if (skin == null)
                {
                    Log.Error("unknown skin '" + wish + "' for " + player.Name + "; using the default skin");
                    return fallback;
                }
                Log.Info("player " + player.Name + " gets skin " + skin.Name + " (" + SkinName(skin) + ")");
                return skin.Name;
            }
            catch (Exception e)
            {
                Log.Error("skin choice failed: " + e);
                return fallback;
            }
        }

        // ------------------------------------------------------------------ resolution helpers

        public static bool IsRandom(string s) =>
            s != null && (s.Equals("random", StringComparison.OrdinalIgnoreCase) || s.Equals("r", StringComparison.OrdinalIgnoreCase) || s == "?");

        internal static string Normalize(string s)
        {
            if (s == null) return "";
            var sb = new StringBuilder(s.Length);
            foreach (char c in s)
                if (c != ' ' && c != '_' && c != '\'' && c != '’' && c != '.') sb.Append(c);
            return sb.ToString().ToLowerInvariant();
        }

        /// <summary>Codename, plus "/display name" when the localised name exists and differs.</summary>
        public static string Names(IItemType car)
        {
            if (car == null) return "";
            string code = car.Name ?? "";
            try
            {
                var comp = car.GetComponent<CharacterItemTypeComponent>();
                string local = comp == null ? null : comp.GetCharacterLocalizedName();
                if (!string.IsNullOrEmpty(local) && local != code && !local.StartsWith("#")) return code + "/" + local;
            }
            catch { }
            return code;
        }

        public static string DisplayName(IItemType car)
        {
            string n = Names(car);
            int slash = n.IndexOf('/');
            return slash >= 0 ? n.Substring(slash + 1) : n;
        }

        public static int Resolve(string want, Dictionary<int, IItemType> cars)
        {
            if (want == null || cars == null) return -1;
            int id;
            if (int.TryParse(want.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out id)) return cars.ContainsKey(id) ? id : -1;
            string key = Normalize(want);
            if (key.Length == 0) return -1;
            foreach (KeyValuePair<int, IItemType> kv in cars.OrderBy(kv => kv.Key))
                if (Names(kv.Value).Split('/').Any(n => Normalize(n) == key)) return kv.Key;
            foreach (KeyValuePair<int, IItemType> kv in cars.OrderBy(kv => kv.Key))
                if (Normalize(Names(kv.Value)).Contains(key)) return kv.Key;
            return -1;
        }

        public static string SkinWish(PlayerData player)
        {
            string w;
            if (player == null || player.IsBot || player.Name == null) return null;
            return SkinWishes.TryGetValue(player.Name, out w) ? w : null;
        }

        /// <summary>Asset names of the shipped content index (some skins and emotes lost their bundles).</summary>
        internal static HashSet<string> Shipped()
        {
            if (_shipped != null) return _shipped;
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var content = Hoplon.Unity.Loading.Loading.Content;
                if (content != null && content.content != null)
                    foreach (var c in content.content)
                        if (c != null && !string.IsNullOrEmpty(c.AssetName)) set.Add(c.AssetName);
            }
            catch (Exception e) { Log.Error("content index failed: " + e.Message); }
            if (set.Count > 0) _shipped = set; // only cache a real index
            return set;
        }

        /// <summary>
        /// The canonical skin numbering: default skin first, then every shipped, non-tutorial skin ordered by its Index
        /// and item name. The position is the skin number used everywhere (skins.txt, /skin, store ids). Never reorder.
        /// </summary>
        public static List<IItemType> SkinsOf(Guid characterId)
        {
            var result = new List<IItemType>();
            HMMHub hub = GameHubBehaviour.Hub;
            CollectionScriptableObject coll = hub == null ? null : hub.InventoryColletion;
            if (coll == null) return result;
            IItemType def = null;
            try { def = coll.GetDefaultSkin(characterId); } catch { }
            if (def != null) result.Add(def);
            List<Guid> ids;
            if (coll.CharacterToSkinGuids == null || !coll.CharacterToSkinGuids.TryGetValue(characterId, out ids) || ids == null) return result;
            HashSet<string> shipped = Shipped();
            var others = new List<KeyValuePair<int, IItemType>>();
            foreach (Guid id in ids)
            {
                IItemType item;
                if (!coll.TryGet(id, out item) || item == null) continue;
                if (def != null && item.Id == def.Id) continue;
                if ((item.Name ?? "").IndexOf("Tutorial", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                SkinPrefabItemTypeComponent comp = null;
                try { comp = item.GetComponent<SkinPrefabItemTypeComponent>(); } catch { }
                if (comp == null || string.IsNullOrEmpty(comp.SkinPrefabName) || !shipped.Contains(comp.SkinPrefabName)) continue;
                others.Add(new KeyValuePair<int, IItemType>(comp.Index, item));
            }
            result.AddRange(others.OrderBy(kv => kv.Key).ThenBy(kv => kv.Value.Name, StringComparer.Ordinal).Select(kv => kv.Value));
            return result;
        }

        public static string SkinName(IItemType skin)
        {
            if (skin == null) return "";
            try
            {
                var comp = skin.GetComponent<SkinPrefabItemTypeComponent>();
                string n = comp == null ? null : Language.Get(comp.CardSkinDraft, TranslationContext.Items);
                if (!string.IsNullOrEmpty(n) && !n.StartsWith("#")) return n;
            }
            catch { }
            return skin.Name;
        }

        public static IItemType ResolveSkin(string want, Guid characterId)
        {
            List<IItemType> list = SkinsOf(characterId);
            if (list.Count == 0 || want == null) return null;
            if (IsRandom(want)) return list.Count == 1 ? list[0] : list[1 + Rng.Next(list.Count - 1)];
            int n;
            if (int.TryParse(want.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return n >= 0 && n < list.Count ? list[n] : null;
            string key = Normalize(want);
            if (key.Length == 0) return null;
            IItemType exact = list.FirstOrDefault(s => Normalize(SkinName(s)) == key || Normalize(s.Name) == key);
            return exact ?? list.FirstOrDefault(s => Normalize(SkinName(s)).Contains(key));
        }

        // ------------------------------------------------------------------ hmmreborn-skins.txt

        /// <summary>
        /// Server, once per process, as soon as the item collection is loaded: the skin numbers of every car, written to
        /// hmmreborn-skins.txt next to HMM.exe (the kit's skins.txt is a copy of it). Called from several triggers
        /// (HMMHub.Start, every loading screen, the skip pick) because the real pick no longer runs CharacterIndex.
        /// </summary>
        public static void WriteSkinListOnce(HMMHub hub)
        {
            if (!Entry.ServerMode || _skinListWritten || hub == null) return;
            CollectionScriptableObject coll = hub.InventoryColletion;
            if (coll == null || coll.AllItemTypes == null || coll.AllItemTypes.Count == 0) return;
            Dictionary<int, IItemType> cars = coll.AllCharactersByCharacterId;
            if (cars == null || cars.Count == 0 || Shipped().Count == 0) return;
            _skinListWritten = true;
            try
            {
                var file = new StringBuilder();
                HashSet<string> shipped = Shipped();
                foreach (KeyValuePair<int, IItemType> car in cars.OrderBy(kv => kv.Key))
                {
                    string carName = DisplayName(car.Value);
                    List<IItemType> skins = SkinsOf(car.Value.Id);
                    var parts = new List<string>();
                    for (int i = 0; i < skins.Count; i++)
                    {
                        IItemType s = skins[i];
                        string name = SkinName(s);
                        var comp = s.GetComponent<SkinPrefabItemTypeComponent>();
                        parts.Add(i + "=" + name + " [" + s.Name + " " + (comp != null ? comp.SkinPrefabName : "?") + " " + (comp != null ? comp.Tier.ToString() : "?") + "]");
                        file.Append(car.Key).Append('\t').Append(Ascii(carName)).Append('\t').Append(i).Append('\t').Append(Ascii(name)).Append("\r\n");
                    }
                    int missing = 0;
                    List<Guid> ids;
                    if (coll.CharacterToSkinGuids != null && coll.CharacterToSkinGuids.TryGetValue(car.Value.Id, out ids) && ids != null)
                    {
                        foreach (Guid id in ids)
                        {
                            IItemType item;
                            if (!coll.TryGet(id, out item) || item == null) continue;
                            SkinPrefabItemTypeComponent comp = null;
                            try { comp = item.GetComponent<SkinPrefabItemTypeComponent>(); } catch { }
                            if (comp != null && !string.IsNullOrEmpty(comp.SkinPrefabName) && !shipped.Contains(comp.SkinPrefabName)) missing++;
                        }
                    }
                    Log.Info("skins " + car.Key + " " + carName + ": " + string.Join(", ", parts.ToArray()) + (missing > 0 ? " (+" + missing + " without a model)" : ""));
                }
                File.WriteAllText(Path.Combine(Log.GameFolder(), "hmmreborn-skins.txt"), file.ToString(), Encoding.ASCII);
            }
            catch (Exception e) { Log.Error("skin list failed: " + e); }
        }

        /// <summary>skins.txt is ASCII: the typographic apostrophe becomes ', accents are dropped, anything else '?'.</summary>
        private static string Ascii(string s)
        {
            if (s == null) return "";
            string d = s.Replace('’', '\'').Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder(d.Length);
            foreach (char c in d)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
                sb.Append(c < 128 ? c : '?');
            }
            return sb.ToString();
        }
    }
}
