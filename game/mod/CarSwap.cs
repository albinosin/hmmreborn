using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Assets.ClientApiObjects;
using Assets.ClientApiObjects.Components;
using HeavyMetalMachines;
using HeavyMetalMachines.AI;
using HeavyMetalMachines.Audio;
using HeavyMetalMachines.BotAI;
using HeavyMetalMachines.Car;
using HeavyMetalMachines.CharacterHelp.Presenting;
using HeavyMetalMachines.Characters;
using HeavyMetalMachines.Combat;
using HeavyMetalMachines.Combat.Gadget;
using HeavyMetalMachines.Combat.GadgetScript;
using HeavyMetalMachines.DataTransferObjects.Battlepass;
using HeavyMetalMachines.Frontend;
using HeavyMetalMachines.HMMChat;
using HeavyMetalMachines.Infra.Context;
using HeavyMetalMachines.Match;
using HeavyMetalMachines.Pipeline;
using HeavyMetalMachines.Render;
using HeavyMetalMachines.VFX;
using Hoplon.Unity.Loading;
using Pocketverse;
using SharedUtils.Loading;
using UnityEngine;
using CharacterInfo = HeavyMetalMachines.Characters.CharacterInfo;

namespace HmmReborn
{
    /// <summary>
    /// Mid-match car and skin changes (/car, /skin), the preload of every car during the loading screen, and the
    /// server-to-client chat protocol the mod's features share. A swapped car keeps its object, id and stats; only what
    /// the game derives from the CharacterInfo (gadgets, model, colliders, handling, HP, bot goals) is rebuilt in place.
    /// </summary>
    public class CarSwap : MonoBehaviour, IDynamicAssetListener<UnityEngine.Object>
    {
        private const string Marker = "@@hmmreborn:";
        private const float PreloadTimeout = 60f;
        private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private static CarSwap _instance;
        private static readonly System.Random Rng = new System.Random();

        private struct Swap
        {
            public int CarId;
            public int CharacterId;
            public Guid Skin;
        }

        // ---- per loading screen
        private static Future _preload;
        private static bool _preloadStarted;
        private static float _preloadStartTime;
        private static readonly HashSet<string> Waiting = new HashSet<string>();
        private static readonly Dictionary<int, Swap> Pending = new Dictionary<int, Swap>();
        private static readonly List<Swap> ClientQueue = new List<Swap>();
        private static readonly Dictionary<string, string> TypedSkin = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<int, int> SeenDeath = new Dictionary<int, int>();
        private static BombScoreboardState? _lastPhase;
        private static float _autoChatAt = -1f;
        private static bool _autoChatDone;

        // ---- per process: a skin model only has to be loaded once
        private static readonly HashSet<string> SkinLoading = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Gadget fields of CombatObject/CharacterInfo with their slot, in the order the factory creates them.
        private static readonly string[][] GadgetTable =
        {
            new[] { "CustomGadget0", "CustomGadget0" }, new[] { "CustomGadget1", "CustomGadget1" },
            new[] { "CustomGadget2", "CustomGadget2" }, new[] { "GenericGadget", "GenericGadget" },
            new[] { "BoostGadget", "BoostGadget" }, new[] { "PassiveGadget", "PassiveGadget" },
            new[] { "TrailGadget", "TrailGadget" }, new[] { "OutOfCombatGadget", "OutOfCombatGadget" },
            new[] { "DmgUpgrade", "DmgUpgrade" }, new[] { "HPUpgrade", "HPUpgrade" }, new[] { "EPUpgrade", "EPUpgrade" },
            new[] { "BombGadget", "BombGadget" }, new[] { "RespawnGadget", "RespawnGadget" },
            new[] { "TakeOffGadget", "TakeoffGadget" }, new[] { "KillGadget", "KillGadget" },
            new[] { "BombExplosionGadget", "BombExplosionGadget" }, new[] { "SprayGadget", "SprayGadget" },
            new[] { "GridHighlightGadget", "GridHighlightGadget" },
        };

        // ================================================================== lifetime

        public static void Attach(HMMHub hub)
        {
            if (hub == null) return;
            _instance = hub.GetComponent<CarSwap>() ?? hub.gameObject.AddComponent<CarSwap>();
        }

        public static void OnLoadingStarted()
        {
            _preload = null;
            _preloadStarted = false;
            Waiting.Clear();
            Pending.Clear();
            ClientQueue.Clear();
            TypedSkin.Clear();
            SeenDeath.Clear();
            _lastPhase = null;
            _autoChatAt = -1f;
            _autoChatDone = false;
            Cooldowns.Reset();
            CarChoice.WriteSkinListOnce(GameHubBehaviour.Hub);
        }

        // ================================================================== game access

        private static Dictionary<int, CharacterInfo> Infos
        {
            get
            {
                FieldInfo f = typeof(PlayerCarFactory).GetField("_characterInfos", AnyStatic);
                return f == null ? null : f.GetValue(null) as Dictionary<int, CharacterInfo>;
            }
        }

        private static PlayerCarFactory Factory
        {
            get
            {
                FieldInfo f = typeof(PlayerCarFactory).GetField("_instance", AnyStatic);
                return f == null ? null : f.GetValue(null) as PlayerCarFactory;
            }
        }

        private static object Get(object target, string field)
        {
            if (target == null) return null;
            for (Type t = target.GetType(); t != null; t = t.BaseType)
            {
                FieldInfo f = t.GetField(field, AnyInstance | BindingFlags.DeclaredOnly);
                if (f != null) return f.GetValue(target);
            }
            throw new MissingFieldException(target.GetType().Name, field);
        }

        private static void Set(object target, string field, object value)
        {
            for (Type t = target.GetType(); t != null; t = t.BaseType)
            {
                FieldInfo f = t.GetField(field, AnyInstance | BindingFlags.DeclaredOnly);
                if (f == null) continue;
                f.SetValue(target, value);
                return;
            }
            throw new MissingFieldException(target.GetType().Name, field);
        }

        private static object Call(object target, string method, params object[] args)
        {
            for (Type t = target.GetType(); t != null; t = t.BaseType)
            {
                MethodInfo m = t.GetMethods(AnyInstance | BindingFlags.DeclaredOnly)
                    .FirstOrDefault(x => x.Name == method && x.GetParameters().Length == args.Length);
                if (m != null) return m.Invoke(target, args);
            }
            throw new MissingMethodException(target.GetType().Name, method);
        }

        private static CollectionScriptableObject Collection => GameHubBehaviour.Hub == null ? null : GameHubBehaviour.Hub.InventoryColletion;

        private static IItemType CarItem(int carId)
        {
            IItemType item;
            CollectionScriptableObject c = Collection;
            return c != null && c.AllCharactersByCharacterId != null && c.AllCharactersByCharacterId.TryGetValue(carId, out item) ? item : null;
        }

        private static string CarName(int carId)
        {
            IItemType item = CarItem(carId);
            return item != null ? CarChoice.DisplayName(item) : "#" + carId;
        }

        /// <summary>Cars that can be swapped to: loaded by the factory and known to the collection.</summary>
        private static Dictionary<int, IItemType> Swappable()
        {
            var result = new Dictionary<int, IItemType>();
            Dictionary<int, CharacterInfo> infos = Infos;
            CollectionScriptableObject c = Collection;
            if (infos == null || c == null || c.AllCharactersByCharacterId == null) return result;
            foreach (KeyValuePair<int, IItemType> kv in c.AllCharactersByCharacterId)
                if (infos.ContainsKey(kv.Key)) result[kv.Key] = kv.Value;
            return result;
        }

        /// <summary>The car's default skin is written as Guid.Empty everywhere, as the game does for bots.</summary>
        private static Guid NormalSkin(Guid carItemId, Guid skin)
        {
            if (skin == Guid.Empty) return Guid.Empty;
            try
            {
                IItemType def = Collection.GetDefaultSkin(carItemId);
                if (def != null && def.Id == skin) return Guid.Empty;
            }
            catch { }
            return skin;
        }

        private static Guid WornSkin(PlayerData p)
        {
            IItemType car = CarItem(p.CharacterId);
            Guid skin = p.Customizations == null ? Guid.Empty : p.Customizations.GetGuidBySlot(PlayerCustomizationSlot.Skin);
            return car == null ? skin : NormalSkin(car.Id, skin);
        }

        private static string SkinLabel(int carId, Guid skin)
        {
            IItemType car = CarItem(carId);
            if (car == null) return "Original";
            if (skin == Guid.Empty) return CarChoice.SkinName(Collection.GetDefaultSkin(car.Id));
            IItemType item;
            return Collection.TryGet(skin, out item) ? CarChoice.SkinName(item) : "Original";
        }

        /// <summary>The player's skin for a car: typed /skin wish, else the login wish, resolved for that car.</summary>
        private static Guid SkinFor(PlayerData p, int carId)
        {
            if (p == null || p.IsBot) return Guid.Empty;
            IItemType car = CarItem(carId);
            if (car == null) return Guid.Empty;
            string wish;
            if (p.Name == null || !TypedSkin.TryGetValue(p.Name, out wish)) wish = CarChoice.SkinWish(p);
            if (wish == null) return Guid.Empty;
            IItemType skin = CarChoice.ResolveSkin(wish, car.Id);
            return skin == null ? Guid.Empty : NormalSkin(car.Id, skin.Id);
        }

        private static string SkinAsset(int carId, Guid skin)
        {
            IItemType car = CarItem(carId);
            if (car == null) return null;
            var item = Collection.GetSkinItemTypeScriptableObjectByGuid(car.Id, skin);
            SkinPrefabItemTypeComponent comp = item == null ? null : item.GetComponent<SkinPrefabItemTypeComponent>();
            return comp == null ? null : comp.SkinPrefabName;
        }

        /// <summary>
        /// True when the skin model can be instantiated now. Otherwise starts loading it (once) and returns false.
        /// A model missing from the content index counts as ready: the rebuild then fails and logs why.
        /// </summary>
        private static bool SkinReady(string asset)
        {
            if (string.IsNullOrEmpty(asset)) return true;
            Content c = Loading.Content == null ? null : Loading.Content.GetAsset(asset);
            if (c == null || c.HasAsset) return true;
            if (SkinLoading.Add(asset))
            {
                Log.Info("loading skin model " + asset);
                var token = new LoadingToken(typeof(CarSwap));
                token.AddLoadable(Loading.GetResourceLoadable(c));
                Loading.Engine.LoadToken(token, result => Log.Info("skin model " + asset + " loaded: " + result));
            }
            return false;
        }

        // ================================================================== preload (hook #26)

        public static Future CarPreCache(Guid charItemTypeId, Guid skin, bool isCurrentPlayer)
        {
            Future original = PlayerCarFactory.CarPreCache(charItemTypeId, skin, isCurrentPlayer);
            try
            {
                if (!_preloadStarted)
                {
                    _preloadStarted = true;
                    StartPreload();
                }
                // The loading screen awaits each original future; hanging ours under it makes it wait for the extra
                // cars too, so their gadget assets are queued before the loading token runs.
                if (_preload != null && !_preload.IsDone && original != null) original.DependsOn(_preload);
            }
            catch (Exception e) { Log.Error("car preload failed to start: " + e); }
            return original;
        }

        private static void StartPreload()
        {
            HMMHub hub = GameHubBehaviour.Hub;
            if (_instance == null) Attach(hub);
            _preload = new Future();
            _preloadStartTime = Time.unscaledTime;
            Waiting.Clear();
            Dictionary<int, CharacterInfo> infos = Infos;
            CollectionScriptableObject coll = Collection;
            int asked = 0;
            if (coll != null && coll.AllCharactersByCharacterId != null)
            {
                foreach (KeyValuePair<int, IItemType> car in coll.AllCharactersByCharacterId.OrderBy(kv => kv.Key))
                {
                    try
                    {
                        if (infos != null && infos.ContainsKey(car.Key)) continue;
                        IItemType def = coll.GetDefaultSkin(car.Value.Id);
                        SkinPrefabItemTypeComponent skin = def == null ? null : def.GetComponent<SkinPrefabItemTypeComponent>();
                        if (skin != null && !string.IsNullOrEmpty(skin.SkinPrefabName)) hub.Resources.PreCachePrefab(skin.SkinPrefabName, 1);
                        string name = car.Value.GetComponent<CharacterItemTypeComponent>().AssetPrefix + "_MainAttributes";
                        // Registered before asking: a cached asset may call back before GetAssetAsync returns.
                        Waiting.Add(name);
                        asked++;
                        if (!Loading.GenericAssetManager.GetAssetAsync(name, _instance))
                        {
                            Waiting.Remove(name);
                            Log.Error("car preload: no asset " + name);
                        }
                    }
                    catch (Exception e) { Log.Error("car preload: " + car.Key + " failed: " + e.Message); }
                }
            }
            Log.Info("car preload: loading " + asked + " extra cars");
            if (Waiting.Count == 0) FinishPreload(true);
        }

        public void OnAssetLoaded(string name, UnityEngine.Object asset)
        {
            try
            {
                var info = asset as CharacterInfo;
                if (info == null) Log.Error("car preload: " + name + " is not a CharacterInfo");
                else
                {
                    Call(Factory, "PreCacheCharacterInfoGadgets", info);
                    Dictionary<int, CharacterInfo> infos = Infos;
                    if (infos != null && !infos.ContainsKey(info.CharacterId)) infos[info.CharacterId] = info;
                }
            }
            catch (Exception e) { Log.Error("car preload: " + name + " failed: " + e); }
            finally
            {
                if (Waiting.Remove(name) && Waiting.Count == 0) FinishPreload(true);
            }
        }

        private static void FinishPreload(bool ok)
        {
            if (_preload == null || _preload.IsDone) return;
            // Completed with a plain result in both cases: an exception on this future would travel up to the
            // loading screen and abort it, while a slow or missing car only means it cannot be swapped to.
            _preload.Result = ok;
            if (ok) Log.Info("car preload: done, swappable cars: " + Swappable().Count);
        }

        private static void CheckPreloadTimeout()
        {
            if (_preload == null || _preload.IsDone || Time.unscaledTime - _preloadStartTime < PreloadTimeout) return;
            Log.Error("car preload: timed out waiting for " + string.Join(", ", Waiting.ToArray()));
            Waiting.Clear();
            FinishPreload(false);
        }

        // ================================================================== chat protocol

        internal static void Say(ChatService chat, PlayerData to, string text)
        {
            if (chat == null || to == null || to.IsBot) return;
            chat.DispatchReliable(new[] { to.PlayerAddress }).ClientReceiveMessage(false, Marker + "say:" + text, 0);
        }

        internal static void SayAll(ChatService chat, string text) => Broadcast(chat, "say:" + text);

        internal static void Broadcast(ChatService chat, string body)
        {
            HMMHub hub = GameHubBehaviour.Hub;
            if (chat == null || hub == null || hub.AddressGroups == null) return;
            chat.DispatchReliable(hub.AddressGroups.GetGroup(0)).ClientReceiveMessage(false, Marker + body, 0);
        }

        // Hook #75: start of ChatService.ClientReceiveMessage. True = handled here, never shown as a player message.
        public static bool ClientChat(object chatService, string msg)
        {
            if (msg == null || !msg.StartsWith(Marker, StringComparison.Ordinal)) return false;
            string body = msg.Substring(Marker.Length);
            try
            {
                if (body.StartsWith("say:", StringComparison.Ordinal))
                {
                    string text = body.Substring(4);
                    Log.Info("chat> " + text);
                    var chat = chatService as ChatService;
                    if (chat != null) chat.ClientReceiveLogMessage(text);
                }
                else if (body.StartsWith("swap:", StringComparison.Ordinal))
                {
                    string[] p = body.Substring(5).Split(':');
                    var swap = new Swap
                    {
                        CarId = int.Parse(p[0], CultureInfo.InvariantCulture),
                        CharacterId = int.Parse(p[1], CultureInfo.InvariantCulture),
                        Skin = p.Length > 2 && p[2].Length > 0 ? new Guid(p[2]) : Guid.Empty,
                    };
                    // Never rebuild inside the network callback; Update picks it up.
                    ClientQueue.Add(swap);
                }
                else if (body.StartsWith("spray:", StringComparison.Ordinal)) SprayPick.ClientApply(body.Substring(6));
                else if (body.StartsWith("load:", StringComparison.Ordinal)) SkinReady(body.Substring(5));
            }
            catch (Exception e) { Log.Error("bad car message '" + msg + "': " + e); }
            return true;
        }

        // ================================================================== client chat commands (hook #131)

        // Start of ChatService.ClientSendMessage(isGroup, text): commands that only concern this player's game run here and
        // are never sent to the match server. True = handled.
        public static bool ClientCommand(object chatService, string text)
        {
            if (Entry.ServerMode || text == null) return false;
            string t = text.Trim();
            int space = t.IndexOf(' ');
            string cmd = (space < 0 ? t : t.Substring(0, space)).ToLowerInvariant();
            string arg = space < 0 ? "" : t.Substring(space + 1).Trim();
            if (cmd != "/mods" && cmd != "/mod") return false;
            try { CosmeticMods.Command(chatService as ChatService, arg); }
            catch (Exception e) { Log.Error("/mods failed: " + e); }
            return true;
        }

        // ================================================================== server chat commands (hook #127)

        private static readonly HashSet<string> Commands = new HashSet<string>
        {
            "/car", "/cars", "/skin", "/skins", "/ballspeed", "/spray", "/sprays", "/up", "/sell", "/upbuy", "/upsell",
        };

        public static bool ServerChat(object chatService, string msg)
        {
            HMMHub hub = GameHubBehaviour.Hub;
            if (msg == null || hub == null || hub.Net == null || !hub.Net.IsServer()) return false;
            string text = msg.Trim();
            int space = text.IndexOf(' ');
            string cmd = (space < 0 ? text : text.Substring(0, space)).ToLowerInvariant();
            string arg = space < 0 ? "" : text.Substring(space + 1).Trim();
            if (!Commands.Contains(cmd)) return false;
            try
            {
                var chat = chatService as ChatService;
                if (chat == null) return true;
                PlayerData player = hub.Players.GetPlayerByAddress(chat.Sender);
                if (player == null || player.IsNarrator) return true;
                switch (cmd)
                {
                    case "/ballspeed": BallSpeed.Chat(chat, player, arg); break;
                    case "/up": case "/sell": case "/upbuy": case "/upsell": UpgradeShop.Chat(chat, player, cmd, arg); break;
                    case "/sprays": SprayPick.Chat(chat, player, "list"); break;
                    case "/spray": SprayPick.Chat(chat, player, arg); break;
                    case "/skins": ListSkins(chat, player); break;
                    case "/skin": if (arg.Length == 0) ListSkins(chat, player); else RequestSkin(hub, chat, player, arg); break;
                    case "/cars": ListCars(chat, player); break;
                    case "/car": if (arg.Length == 0) ListCars(chat, player); else RequestCar(hub, chat, player, arg); break;
                }
            }
            catch (Exception e) { Log.Error("car command failed: " + e); }
            return true;
        }

        private static int NextCar(PlayerData p)
        {
            Swap s;
            return Pending.TryGetValue(p.PlayerCarId, out s) ? s.CharacterId : p.CharacterId;
        }

        private static void ListCars(ChatService chat, PlayerData p)
        {
            Say(chat, p, "You drive [ffcc00]" + CarName(p.CharacterId) + "[-]. Type /car NAME or /car NUMBER (or /car random) to swap when you next die or between rounds:");
            List<string> entries = Swappable().OrderBy(kv => CarChoice.DisplayName(kv.Value), StringComparer.OrdinalIgnoreCase)
                .Select(kv => kv.Key + " " + CarChoice.DisplayName(kv.Value)).ToList();
            for (int i = 0; i < entries.Count; i += 6) Say(chat, p, string.Join(", ", entries.Skip(i).Take(6).ToArray()));
            Say(chat, p, "Skins: /skins lists your car's skins, /skin NUMBER (or /skin random) changes it.");
        }

        private static void ListSkins(ChatService chat, PlayerData p)
        {
            int car = NextCar(p);
            IItemType item = CarItem(car);
            Say(chat, p, "Skins for " + CarName(car) + " (type /skin NUMBER, /skin random, or /skin 0 for the original):");
            if (item == null) return;
            List<IItemType> skins = CarChoice.SkinsOf(item.Id);
            Guid worn = WornSkin(p); // only highlighted when the listed car is the one being driven
            var entries = new List<string>();
            for (int i = 0; i < skins.Count; i++)
            {
                string e = i + " " + CarChoice.SkinName(skins[i]);
                if (car == p.CharacterId && NormalSkin(item.Id, skins[i].Id) == worn) e = "[ffcc00]" + e + "[-]";
                entries.Add(e);
            }
            for (int i = 0; i < entries.Count; i += 4) Say(chat, p, string.Join(", ", entries.Skip(i).Take(4).ToArray()));
        }

        private static void RequestSkin(HMMHub hub, ChatService chat, PlayerData p, string wish)
        {
            int car = NextCar(p);
            IItemType item = CarItem(car);
            IItemType skin = item == null ? null : CarChoice.ResolveSkin(wish, item.Id);
            if (skin == null)
            {
                Say(chat, p, "No skin of " + CarName(car) + " matches '" + wish + "'. Type /skins for the list.");
                return;
            }
            if (p.Name != null) TypedSkin[p.Name] = wish;
            Guid id = NormalSkin(item.Id, skin.Id);
            if (car == p.CharacterId && id == WornSkin(p))
            {
                Pending.Remove(p.PlayerCarId);
                Say(chat, p, "You already wear " + CarChoice.SkinName(skin) + ".");
                return;
            }
            Queue(chat, p, car, id);
            Log.Info("SKIN request " + p.Name + " " + CarName(car) + " -> " + skin.Name);
            Say(chat, p, "Your " + CarName(car) + " gets the [ffcc00]" + CarChoice.SkinName(skin) + "[-] skin when you next die or between rounds.");
        }

        private static void RequestCar(HMMHub hub, ChatService chat, PlayerData p, string wish)
        {
            Dictionary<int, IItemType> cars = Swappable();
            int id;
            if (wish.Equals("random", StringComparison.OrdinalIgnoreCase))
            {
                List<int> others = cars.Keys.Where(k => k != p.CharacterId).ToList();
                id = others.Count == 0 ? -1 : others[Rng.Next(others.Count)];
            }
            else id = CarChoice.Resolve(wish, cars);
            if (id < 0)
            {
                Say(chat, p, "No car matches '" + wish + "'. Type /cars for the list.");
                return;
            }
            if (id == p.CharacterId)
            {
                Pending.Remove(p.PlayerCarId);
                Say(chat, p, "You already drive " + CarName(id) + ".");
                return;
            }
            Queue(chat, p, id, SkinFor(p, id));
            Log.Info("SWAP request " + p.Name + " " + CarName(p.CharacterId) + " -> " + CarName(id));
            Say(chat, p, "You'll switch to [ffcc00]" + CarName(id) + "[-] when you next die or between rounds.");
        }

        /// <summary>A newer request for the same car replaces the older one. Skin models start loading right away.</summary>
        private static void Queue(ChatService chat, PlayerData p, int carId, Guid skin)
        {
            Pending[p.PlayerCarId] = new Swap { CarId = p.PlayerCarId, CharacterId = carId, Skin = skin };
            if (skin == Guid.Empty) return;
            string asset = SkinAsset(carId, skin);
            if (!SkinReady(asset)) Broadcast(chat, "load:" + asset);
        }

        // ================================================================== per frame

        private void Update()
        {
            CheckPreloadTimeout();
            HMMHub hub = GameHubBehaviour.Hub;
            if (hub == null || hub.State == null || hub.State.Current == null) return;
            if (hub.State.Current.StateKind != GameState.GameStateKind.Game) return;
            try
            {
                if (hub.Net.IsServer()) ServerUpdate(hub);
                else ClientUpdate(hub);
                Cooldowns.Enforce(hub);
            }
            catch (Exception e)
            {
                Log.Error("car swap update failed: " + e);
                Pending.Clear();
                ClientQueue.Clear();
            }
        }

        private static void ServerUpdate(HMMHub hub)
        {
            BombScoreboardState phase = hub.BombManager.CurrentBombGameState;
            if (Entry.Chaos) Chaos(hub, phase);
            _lastPhase = phase;
            if (Pending.Count == 0) return;

            foreach (Swap swap in Pending.Values.ToList())
            {
                PlayerData p = hub.Players.GetPlayerOrBotsByObjectId(swap.CarId);
                if (p == null) { Pending.Remove(swap.CarId); continue; }
                SpawnController spawn = p.CharacterInstance == null ? null : p.CharacterInstance.GetBitComponent<SpawnController>();
                if (spawn == null) continue; // asked during loading

                // Dead long enough that the kill effects are over, and not about to respawn; or parked at the start
                // line during the between-rounds countdown.
                bool dead = spawn.State == SpawnStateKind.Unspawned
                            && hub.GameTime.GetPlaybackTime() - spawn.UnspawnTime >= 500
                            && spawn.GetDeathTimeRemainingMillis() > 500;
                bool betweenRounds = phase == BombScoreboardState.Shop && spawn.State == SpawnStateKind.Spawned;
                if (!dead && !betweenRounds) continue;
                if (!SkinReady(SkinAsset(swap.CharacterId, swap.Skin))) continue;

                Pending.Remove(swap.CarId);
                int oldCar = p.CharacterId;
                if (!Rebuild(hub, p, swap.CharacterId, swap.Skin)) continue;
                if (oldCar != swap.CharacterId) ReorderGrid(hub, p.Team, phase);
                Broadcast(hub.Chat, "swap:" + swap.CarId + ":" + swap.CharacterId + ":" + swap.Skin.ToString("D"));
                if (p.IsBot) continue;
                if (oldCar != swap.CharacterId) SayAll(hub.Chat, p.Name + " swapped " + CarName(oldCar) + " for [ffcc00]" + CarName(swap.CharacterId) + "[-]");
                else Say(hub.Chat, p, "Skin changed to [ffcc00]" + SkinLabel(swap.CharacterId, swap.Skin) + "[-].");
            }
        }

        private static void ClientUpdate(HMMHub hub)
        {
            if (Entry.AutoChat != null && !_autoChatDone && hub.Match != null && hub.Match.State == MatchData.MatchState.MatchStarted)
            {
                if (_autoChatAt < 0f) _autoChatAt = Time.unscaledTime + 3f;
                else if (Time.unscaledTime >= _autoChatAt)
                {
                    _autoChatDone = true;
                    foreach (string line in Entry.AutoChat) hub.Chat.ClientSendMessage(false, line);
                    Log.Info("autochat sent: " + string.Join(" | ", Entry.AutoChat));
                }
            }

            if (ClientQueue.Count == 0) return;
            List<Swap> now = ClientQueue.ToList();
            ClientQueue.Clear();
            foreach (Swap swap in now)
            {
                PlayerData p = hub.Players.GetPlayerOrBotsByObjectId(swap.CarId);
                if (p == null) { Log.Error("car swap: no player with car " + swap.CarId); continue; }
                if (p.CharacterId == swap.CharacterId && p.Character != null && p.Character.CharacterId == swap.CharacterId && WornSkin(p) == swap.Skin) continue;
                // The server sends a car's next swap at least one death later, so waiting here cannot reorder swaps.
                if (!SkinReady(SkinAsset(swap.CharacterId, swap.Skin))) { ClientQueue.Add(swap); continue; }
                if (!Rebuild(hub, p, swap.CharacterId, swap.Skin)) continue;
                RefreshPortraits(hub, p);
                if (p.IsCurrentPlayer) RefreshOwnHud(hub, p);
            }
        }

        // ================================================================== chaos test mode (server)

        private static void Chaos(HMMHub hub, BombScoreboardState phase)
        {
            bool roundStart = phase == BombScoreboardState.Shop && _lastPhase.HasValue && _lastPhase.Value != BombScoreboardState.Shop;
            if (_lastPhase == BombScoreboardState.Shop && phase != BombScoreboardState.Shop) LogStartLine(hub);
            Dictionary<int, IItemType> cars = Swappable();
            foreach (PlayerData p in hub.Players.PlayersAndBots)
            {
                if (p == null || p.CharacterInstance == null) continue;
                SpawnController spawn = p.CharacterInstance.GetBitComponent<SpawnController>();
                if (spawn == null) continue;
                bool newDeath = false;
                if (spawn.State == SpawnStateKind.Unspawned)
                {
                    int seen;
                    newDeath = !SeenDeath.TryGetValue(p.PlayerCarId, out seen) || seen != spawn.UnspawnTime;
                    SeenDeath[p.PlayerCarId] = spawn.UnspawnTime;
                }
                if (!newDeath && !roundStart) continue;
                if (Pending.ContainsKey(p.PlayerCarId)) continue;
                IEnumerable<int> pool = Entry.ChaosCars != null && Entry.ChaosCars.Length > 0 ? Entry.ChaosCars : (IEnumerable<int>)cars.Keys;
                List<int> choices = pool.Where(id => id != p.CharacterId && cars.ContainsKey(id)).Distinct().ToList();
                if (choices.Count == 0) continue;
                int pick = choices[Rng.Next(choices.Count)];
                Queue(hub.Chat, p, pick, SkinFor(p, pick));
            }
        }

        private static void LogStartLine(HMMHub hub)
        {
            LevelSpawn level = UnityEngine.Object.FindObjectOfType<LevelSpawn>();
            var parts = new List<string>();
            foreach (PlayerData p in hub.Players.PlayersAndBots.Where(x => x != null && x.CharacterInstance != null).OrderBy(x => x.Team).ThenBy(x => x.GridIndex))
            {
                string off = "?";
                try
                {
                    Transform start = level == null ? null : level.GetStart(p);
                    if (start != null) off = Vector3.Distance(start.position, p.CharacterInstance.transform.position).ToString("0.0", CultureInfo.InvariantCulture);
                }
                catch { }
                parts.Add(p.Team + "" + p.GridIndex + "=" + p.Name + "(" + p.GetCharacterRole() + ",off=" + off + ")");
            }
            Log.Info("CHAOS start line: " + string.Join(" ", parts.ToArray()));
        }

        // ================================================================== grid order (server)

        private static int RoleRank(DriverRoleKind role)
        {
            switch (role)
            {
                case DriverRoleKind.Carrier: return 0;
                case DriverRoleKind.Support: return 1;
                case DriverRoleKind.Tackler: return 2;
                default: return 3;
            }
        }

        /// <summary>
        /// The game hands out start/respawn slots by role once, at car selection, and each spawn controller keeps its
        /// slot. A car change can change the role, so the team's slots are handed out again the same way.
        /// </summary>
        private static void ReorderGrid(HMMHub hub, TeamKind team, BombScoreboardState phase)
        {
            LevelSpawn level = UnityEngine.Object.FindObjectOfType<LevelSpawn>();
            List<PlayerData> players = hub.Players.PlayersAndBots
                .Where(p => p != null && p.Team == team && p.GridIndex >= 0)
                .OrderBy(p => RoleRank(p.GetCharacterRole())).ThenBy(p => p.IsBot ? 1 : 0).ThenBy(p => p.GridIndex).ToList();
            var changed = new List<PlayerData>();
            for (int i = 0; i < players.Count; i++)
            {
                if (players[i].GridIndex == i) continue;
                players[i].GridIndex = i;
                changed.Add(players[i]);
            }
            foreach (PlayerData p in changed)
            {
                if (level == null || p.CharacterInstance == null) continue;
                SpawnController spawn = p.CharacterInstance.GetBitComponent<SpawnController>();
                if (spawn == null) continue;
                spawn.StartPosition = level.GetStart(p);
                spawn.SpawnPosition = level.GetSpawn(p);
                if (phase != BombScoreboardState.Shop || spawn.State != SpawnStateKind.Spawned || spawn.StartPosition == null) continue;
                CombatObject combat = p.CharacterInstance.GetBitComponent<CombatObject>();
                if (combat != null && combat.Movement != null)
                    combat.Movement.ForcePositionAndRotation(spawn.StartPosition.position, spawn.StartPosition.rotation);
            }
            Log.Info("GRID " + team + ": " + string.Join(" ", players.Select((p, i) => i + "=" + p.Name + "(" + p.GetCharacterRole() + ")").ToArray()));
        }

        // ================================================================== rebuild (server and clients)

        private static bool Rebuild(HMMHub hub, PlayerData player, int characterId, Guid skin)
        {
            CharacterInfo info;
            Dictionary<int, CharacterInfo> infos = Infos;
            IItemType carItem = CarItem(characterId);
            string oldName = player.Character != null ? player.Character.name : "?";
            if (infos == null || !infos.TryGetValue(characterId, out info) || info == null || carItem == null)
            {
                Log.Error("car swap: car " + characterId + " is not loaded, " + player.Name + " keeps " + oldName);
                return false;
            }
            float startTime = Time.realtimeSinceStartup;
            try
            {
                bool server = hub.Net.IsServer();
                bool client = hub.Net.IsClient() || hub.Net.IsTest();

                // 1. collect
                PlayerCarFactory factory = Factory;
                var container = (Zenject.DiContainer)Get(factory, "_container");
                Identifiable car = player.CharacterInstance;
                CarComponentHub carHub = car.GetComponent<CarComponentHub>();
                CombatObject combat = car.GetBitComponent<CombatObject>();
                CarMovement movement = car.GetBitComponent<CarMovement>();
                TurretMovement turret = car.GetBitComponent<TurretMovement>();
                SpawnController spawn = car.GetBitComponent<SpawnController>();
                CombatFeedback feedback = car.GetBitComponent<CombatFeedback>();
                CharacterInfo old = player.Character;

                // 2. player data
                player.SetCharacter(carItem.Id, Collection);
                player.Character = info;
                if (player.Customizations != null) player.Customizations.SetGuidAndSlot(PlayerCustomizationSlot.Skin, skin);

                // 3. remove gadgets
                var effectSlot = GadgetSlot.EffectBehaviourGadget;
                IHMMGadgetContext effect = RemoveGadgets(combat, server, effectSlot);

                // 4. colliders
                SwapColliders(car, old, info);

                // 5. old model
                Transform model = spawn.Renderer;
                bool wasActive = model == null || model.gameObject.activeSelf;
                // Clients hide a dead car by moving its model far up instead of deactivating it.
                bool wasHidden = model != null && model.localPosition.y > 5000f;
                if (model != null)
                {
                    if (client && car.IsOwner && carHub.carGenerator != null) Collision(feedback, carHub.carGenerator, false);
                    TryCall(carHub.carAudioController, "DeactivateListeners");
                    TryCall(carHub.VoiceOverController, "DeactivateListeners");
                    if (server)
                    {
                        // Suspension groups only drop their round-change listener in OnDestroy on clients. A server
                        // never destroyed a car before, so a stale one would throw on every phase change and stop the
                        // listeners after it from running.
                        foreach (CarSuspensionGroup g in model.GetComponentsInChildren<CarSuspensionGroup>(true)) DropPhaseListener(hub, g);
                    }
                    UnityEngine.Object.DestroyImmediate(model.gameObject);
                    if (client) PruneOverlays();
                }

                // 6. new model
                string asset = SkinAsset(characterId, skin);
                Content content = string.IsNullOrEmpty(asset) ? null : Loading.Content.GetAsset(asset);
                if (content == null || content.Asset == null) throw new InvalidOperationException("skin model '" + asset + "' is not loaded");
                GameObject go = container.InstantiatePrefab(content.Asset, car.transform);
                CarSkin carSkin = go.GetComponent<CarSkin>();
                if (carSkin != null) carSkin.SetSkin(asset, hub.Net.IsTest() || (client && hub.Players.CurrentPlayerTeam == player.Team));
                go.transform.localPosition = Vector3.zero;
                go.transform.localRotation = Quaternion.identity;
                LayerManager.SetLayerRecursively(go.transform, player.Team == TeamKind.Red ? LayerManager.Layer.PlayerRed : LayerManager.Layer.PlayerBlu);
                car.name = string.Format("[{1}]{0}", player.GetCharacter(), player.PlayerAddress);
                go.name = string.Format("Res[{1}]{0}", player.GetCharacterAssetPrefix(), player.PlayerAddress);
                spawn.Renderer = go.transform;
                var cache = Get(car, "__components") as IDictionary;
                if (cache != null) cache.Clear();

                // 7. wiring
                CarGenerator generator = go.GetComponent<CarGenerator>();
                CDummy dummy = go.GetComponentInChildren<CDummy>();
                carHub.carGenerator = generator;
                carHub.dummy = dummy;
                combat.Dummy = dummy;
                RetargetDummyBodies(combat);
                if (generator != null)
                {
                    generator.carComponentHub = carHub;
                    if (generator.suspensionGroup != null) generator.suspensionGroup.CarMovement = movement;
                    generator.transform.localPosition = Vector3.zero;
                    generator.SetParentCarTemplate(carHub.transform);
                    if (client)
                    {
                        CarMovementFeedback moveFeedback = generator.GetComponent<CarMovementFeedback>();
                        carHub.carMovementFeedback = moveFeedback;
                        if (moveFeedback != null)
                        {
                            Set(moveFeedback, "_carMovement", movement);
                            Set(moveFeedback, "_carAudioController", car.GetBitComponent<CarAudioController>());
                        }
                        if (car.IsOwner) Collision(feedback, generator, true);
                    }
                    if (generator.carWheelsController != null) generator.carWheelsController.CarMovement = movement;
                }

                // 8. data
                movement.Char = info;
                if (turret != null) turret.TurretConfiguration = info.TurretMovementConfiguration;
                combat.Data.SetInfo(info.Combat);

                // 9. gadgets
                List<KeyValuePair<GadgetBehaviour, GadgetInfo>> created = AddGadgets(hub, factory, container, car, combat, info, effect, effectSlot);

                // 10. a dead car's new gadgets must learn it is dead: they missed the unspawn the old ones got, and a
                // toggle gadget that thinks the car is alive can loop forever against a destroy-on-death effect.
                if (spawn.State == SpawnStateKind.Unspawned)
                    foreach (KeyValuePair<GadgetBehaviour, GadgetInfo> g in created)
                        g.Key.OnObjectUnspawned(new UnspawnEvent(car.transform.position, SpawnReason.Death, -1, car.ObjId));

                // 11. server
                if (server)
                {
                    Call(movement, "Start"); // center of mass and mesh validator depth come from the car info
                    foreach (Animator a in go.GetComponentsInChildren<Animator>(true)) UnityEngine.Object.Destroy(a);
                    UpdateAi(factory, carHub, combat, player);
                    if (spawn.State != SpawnStateKind.Unspawned) combat.Data.HP = combat.Data.HPMax;
                }

                // 12. client
                if (client)
                {
                    carHub.RenderTransform = go.transform;
                    carHub.ArtReference = go.GetComponent<ArtReference>();
                    carHub.carAudioController = car.GetBitComponent<CarAudioController>();
                    if (carHub.carAudioController != null) carHub.carAudioController.Initialize(carHub);
                    carHub.VoiceOverController = car.GetBitComponent<VoiceOverController>();
                    if (carHub.VoiceOverController != null) carHub.VoiceOverController.Initialize(carHub);
                    if (generator != null) generator.CreateCarAnimation(combat);
                    CosmeticMods.CarChanged(player); // the new model gets this player's cosmetic mods right away
                }

                // 13. keep the dead/alive look of the old model
                if (!wasActive) go.SetActive(false);
                if (wasHidden)
                {
                    Vector3 lp = go.transform.localPosition;
                    go.transform.localPosition = new Vector3(lp.x, 10000f, lp.z);
                }

                Log.Info("SWAP " + player.Name + " car=" + car.ObjId + " " + oldName + " -> " + info.name + " skin=" + asset
                         + " alive=" + (spawn.State != SpawnStateKind.Unspawned) + " state=" + spawn.State
                         + " in " + (int)((Time.realtimeSinceStartup - startTime) * 1000f) + "ms");
                return true;
            }
            catch (Exception e)
            {
                Log.Error("car swap " + player.Name + " -> " + info.name + " failed: " + e);
                return false;
            }
        }

        private static IHMMGadgetContext RemoveGadgets(CombatObject combat, bool server, GadgetSlot effectSlot)
        {
            foreach (string[] row in GadgetTable)
            {
                FieldInfo f = typeof(CombatObject).GetField(row[0]);
                var g = f.GetValue(combat) as GadgetBehaviour;
                if (g != null) UnityEngine.Object.DestroyImmediate(g); // its OnDestroy unhooks its combat listeners
                f.SetValue(combat, null);
            }
            var slots = Get(combat, "gadgetSlotDictionary") as IDictionary;
            if (slots != null) slots.Clear();

            var custom = (Dictionary<int, IHMMGadgetContext>)Get(combat, "_customGadgets");
            IHMMGadgetContext effect = null;
            foreach (KeyValuePair<int, IHMMGadgetContext> kv in custom.ToList())
            {
                // The effect-behaviour context does not depend on the car; keep it.
                if (kv.Key == (int)effectSlot) { effect = kv.Value; continue; }
                var gadget = kv.Value as BaseGadget;
                if (gadget == null) continue;
                var cg = gadget as CombatGadget;
                if (server && cg != null) Call(cg, "UnsubscribeEvents", cg.Events);
                gadget.CleanUp();
                var timer = Get(gadget, "_timer") as Component;
                if (timer != null) UnityEngine.Object.Destroy(timer.gameObject);
            }
            custom.Clear();
            if (combat.CustomGadgets != null) combat.CustomGadgets.Clear();
            if (effect != null) combat.AddGadget(effectSlot, effect);
            return effect;
        }

        private static List<KeyValuePair<GadgetBehaviour, GadgetInfo>> AddGadgets(HMMHub hub, PlayerCarFactory factory, Zenject.DiContainer container,
            Identifiable car, CombatObject combat, CharacterInfo info, IHMMGadgetContext effect, GadgetSlot effectSlot)
        {
            var created = new List<KeyValuePair<GadgetBehaviour, GadgetInfo>>();
            foreach (string[] row in GadgetTable)
            {
                GadgetInfo gi;
                if (row[1] == "TakeoffGadget")
                {
                    int arena = hub.Match == null ? -1 : hub.Match.ArenaIndex;
                    gi = info.TakeoffGadgets != null && arena >= 0 && arena < info.TakeoffGadgets.Length ? info.TakeoffGadgets[arena] : null;
                }
                else gi = typeof(CharacterInfo).GetField(row[0]).GetValue(info) as GadgetInfo;
                if (gi == null) continue;
                var g = (GadgetBehaviour)container.InstantiateComponent(gi.GadgetType(), combat.Gadgets);
                g.Parent = car;
                g.Combat = combat;
                g.Slot = (GadgetSlot)Enum.Parse(typeof(GadgetSlot), row[1]);
                typeof(CombatObject).GetField(row[0]).SetValue(combat, g);
                created.Add(new KeyValuePair<GadgetBehaviour, GadgetInfo>(g, gi));
            }

            var custom = (Dictionary<int, IHMMGadgetContext>)Get(combat, "_customGadgets");
            custom.Clear();
            if (combat.CustomGadgets != null) combat.CustomGadgets.Clear();
            var contexts = new List<IHMMGadgetContext>();
            var used = new HashSet<int>();
            object dispatcher = Get(factory, "_eventDispatcher");
            object playback = Get(factory, "_server");
            object resolver = Get(factory, "_injectionResolver");
            if (info.CustomGadgets != null)
            {
                foreach (CombatGadget cg in info.CustomGadgets)
                {
                    if (cg == null) continue;
                    int slot = (int)cg.Slot;
                    if (!used.Add(slot))
                    {
                        Log.Error("car swap: slot " + cg.Slot + " used twice in " + info.name);
                        continue;
                    }
                    IHMMGadgetContext ctx = cg.CreateGadgetContext(slot, combat, (IGadgetEventDispatcher)dispatcher, hub.GetContext(),
                        (HeavyMetalMachines.Playback.IServerPlaybackDispatcher)playback, (Hoplon.DependencyInjection.IInjectionResolver)resolver);
                    combat.AddGadget(cg.Slot, ctx);
                    contexts.Add(ctx);
                }
            }
            foreach (IHMMGadgetContext ctx in contexts) TryCall(ctx, "RouteParametersGadgets");
            if (effect != null) combat.AddGadget(effectSlot, effect); // last, as the factory does
            foreach (KeyValuePair<GadgetBehaviour, GadgetInfo> g in created) g.Key.SetInfo(g.Value);
            return created;
        }

        /// <summary>
        /// Only children that are provably bare collider holders (a Transform plus one BoxCollider) are removed; a child
        /// with the same name that carries anything else belongs to someone else and is left alone.
        /// </summary>
        private static void SwapColliders(Identifiable car, CharacterInfo old, CharacterInfo info)
        {
            BoxCollider box = car.GetComponent<BoxCollider>();
            if (box != null && info.Collider != null)
            {
                box.size = info.Collider.Size;
                box.center = info.Collider.Center;
            }
            if (old != null && old.ExtraColliders != null)
            {
                foreach (CarCollider c in old.ExtraColliders)
                {
                    if (c == null) continue;
                    Transform t = car.transform.Find(c.Name);
                    if (t != null && t.GetComponents<Component>().Length == 2 && t.GetComponent<BoxCollider>() != null)
                        UnityEngine.Object.DestroyImmediate(t.gameObject);
                }
            }
            if (info.ExtraColliders == null) return;
            foreach (CarCollider c in info.ExtraColliders)
            {
                if (c == null) continue;
                var go = new GameObject(c.Name);
                go.transform.SetParent(car.transform, false);
                go.transform.localPosition = Vector3.zero;
                go.transform.rotation = car.transform.rotation;
                go.layer = car.gameObject.layer;
                BoxCollider b = go.AddComponent<BoxCollider>();
                b.center = c.Center;
                b.size = c.Size;
            }
        }

        private static void TryCall(object target, string method)
        {
            if (target == null || (target is UnityEngine.Object && (UnityEngine.Object)target == null)) return;
            MethodInfo m = target.GetType().GetMethod(method, AnyInstance, null, Type.EmptyTypes, null);
            if (m != null) m.Invoke(target, null); // not every build has every method
        }

        private static void Collision(CombatFeedback feedback, CarGenerator generator, bool add)
        {
            if (feedback == null || generator == null) return;
            EventInfo ev = typeof(CombatFeedback).GetEvent("OnCollisionEvent", AnyInstance);
            MethodInfo handler = typeof(CarGenerator).GetMethod("OnCarCollision", AnyInstance);
            if (ev == null || handler == null) return;
            Delegate d = Delegate.CreateDelegate(ev.EventHandlerType, generator, handler);
            MethodInfo accessor = add ? ev.GetAddMethod(true) : ev.GetRemoveMethod(true);
            accessor.Invoke(feedback, new object[] { d });
        }

        private static void DropPhaseListener(HMMHub hub, CarSuspensionGroup group)
        {
            EventInfo ev = typeof(BombManager).GetEvent("ListenToPhaseChange", AnyInstance);
            MethodInfo handler = typeof(CarSuspensionGroup).GetMethod("OnPhaseChanged", AnyInstance);
            if (ev == null || handler == null || hub.BombManager == null) return;
            Delegate d = Delegate.CreateDelegate(ev.EventHandlerType, group, handler);
            ev.GetRemoveMethod(true).Invoke(hub.BombManager, new object[] { d });
        }

        // ================================================================== leftovers of the destroyed model

        /// <summary>
        /// Gadget bodies that follow one of the car's dummies keep reading the destroyed model. A destroyed transform
        /// compares equal to null in Unity but is still a real reference; a real null means "never set up" and is skipped.
        /// </summary>
        private static void RetargetDummyBodies(CombatObject combat)
        {
            if (combat.Dummy == null) return;
            // The body type is internal to the game, so it is found by name.
            Type bodyType = typeof(CombatObject).Assembly.GetType("HeavyMetalMachines.Combat.GadgetScript.Body.AttachToDummyBodyMovement");
            if (bodyType == null) return;
            foreach (Component body in UnityEngine.Object.FindObjectsOfType(bodyType).OfType<Component>())
            {
                try
                {
                    if (!ReferenceEquals(Get(body, "_combatObject"), combat)) continue;
                    object dt = Get(body, "_dummyTransform");
                    if (ReferenceEquals(dt, null) || (UnityEngine.Object)dt != null) continue;
                    var kind = (CDummy.DummyKind)Get(body, "_dummyKind");
                    var custom = Get(body, "_customDummyName") as string;
                    Set(body, "_dummyTransform", combat.GetDummy(kind, custom));
                    Log.Info("car swap: gadget body " + body.name + " follows the new model");
                }
                catch (Exception e) { Log.Error("car swap: gadget body " + body.name + " retarget failed: " + e.Message); }
            }
        }

        /// <summary>Overlay effects keep the renderers they started on; drop the ones that died with the old model.</summary>
        private static void PruneOverlays()
        {
            foreach (SurfaceEffectVFX vfx in UnityEngine.Object.FindObjectsOfType<SurfaceEffectVFX>())
            {
                try
                {
                    var list = Get(vfx, "_rendererHolders") as IList;
                    if (list == null) continue;
                    for (int i = list.Count - 1; i >= 0; i--)
                    {
                        object holder = list[i];
                        FieldInfo f = holder == null ? null : holder.GetType().GetField("Renderer");
                        var r = f == null ? null : f.GetValue(holder) as UnityEngine.Object;
                        if (holder == null || r == null) list.RemoveAt(i);
                    }
                }
                catch (Exception e) { Log.Error("car swap: overlay cleanup failed: " + e.Message); }
            }
        }

        // ================================================================== bot AI (server)

        private static void UpdateAi(PlayerCarFactory factory, CarComponentHub carHub, CombatObject combat, PlayerData player)
        {
            var agent = carHub.AIAgent as HMMAgent;
            if (agent == null) return;
            object agentFactory = Get(factory, "_agentFactory");
            var goals = (BotAIGoal)Call(agentFactory, "GetGoals", player);
            agent.Goals = goals;
            if (agent.BotContext != null) agent.BotContext.BotParameters = goals;
            BotAIGoalManager manager = agent.GoalManager;
            if (manager != null)
            {
                manager.Goals = goals;
                if ((bool)Get(manager, "initialized"))
                {
                    // The goal manager caches one state per gadget at initialisation; rebuild it for the new gadgets.
                    GadgetData states = combat.GadgetStates;
                    var list = (IList)Activator.CreateInstance(Get(manager, "_gadgets").GetType());
                    list.Add(Call(manager, "CreateGadgetAIState", combat.CustomGadget2, goals.Gadget2, states.G2StateObject));
                    list.Add(Call(manager, "CreateGadgetAIState", combat.CustomGadget1, goals.Gadget1, states.G1StateObject));
                    list.Add(Call(manager, "CreateGadgetAIState", combat.CustomGadget0, goals.Gadget0, states.G0StateObject));
                    list.Add(Call(manager, "CreateGadgetAIState", combat.BoostGadget, goals.BoostGadget, states.GBoostStateObject));
                    Set(manager, "_gadgets", list);
                    Set(manager, "_bombGadget", Call(manager, "CreateGadgetAIState", combat.BombGadget, goals.BombGadget, states.BombStateObject));
                    Set(manager, "_myRole", player.GetCharacterRole());
                }
            }
            // Risky, undocumented tweak. The controller caches the longest range of the car's three weapons in this
            // field the first time it is read, and recomputes it only while it is 0 or less. Without the reset a bot
            // would keep judging attack distance with the old car's weapons.
            if (agent.Controller != null) Set(agent.Controller, "_maxDistanceSqr", 0f);
        }

        // ================================================================== client UI refresh

        private static IEnumerable<T> SceneObjects<T>() where T : Component =>
            UnityEngine.Resources.FindObjectsOfTypeAll<T>().Where(o => o != null && o.gameObject.scene.IsValid());

        private static void RefreshPortraits(HMMHub hub, PlayerData p)
        {
            try
            {
                IItemType item = CarItem(p.CharacterId);
                CombatObject combat = p.CharacterInstance.GetBitComponent<CombatObject>();
                if (item == null || combat == null) return;
                string icon = HudUtils.GetPlayerIconName(hub, item.Id, HudUtils.PlayerIconSize.Size64);
                int done = 0;
                foreach (HudPlayersObject o in SceneObjects<HudPlayersObject>())
                {
                    if (!ReferenceEquals(Get(o, "_combatObject"), combat) || o.Thumb == null) continue;
                    o.Thumb.SpriteName = icon;
                    done++;
                }
                foreach (HudTabPlayer o in SceneObjects<HudTabPlayer>())
                {
                    if (!ReferenceEquals(o.CombatObject, combat)) continue;
                    if (o.CharacterTexture != null) o.CharacterTexture.SpriteName = icon;
                    if (o.CharacterLabel != null) o.CharacterLabel.text = CarChoice.DisplayName(item);
                    done++;
                }
                string pixel = HudUtils.GetPlayerPixelArtIconName(hub, item.Id);
                foreach (HudMinimapPlayerObject o in SceneObjects<HudMinimapPlayerObject>())
                {
                    if ((int)Get(o, "_playerCarId") != p.PlayerCarId) continue;
                    var image = Get(o, "_iconImage") as HmmUiImage;
                    if (image != null) image.TryToLoadAsset(pixel);
                    done++;
                }
                if (done < 3) Log.Info("car swap: refreshed " + done + "/3 portraits of " + p.Name);
            }
            catch (Exception e) { Log.Error("car swap: portrait refresh failed: " + e); }
        }

        private static void RefreshOwnHud(HMMHub hub, PlayerData p)
        {
            try
            {
                IItemType item = CarItem(p.CharacterId);
                CombatObject combat = p.CharacterInstance.GetBitComponent<CombatObject>();
                UIGadgetConstructor ui;
                if (UIGadgetConstructor.TryToGetUiGadgetConstructor(out ui) && ui != null && combat != null)
                {
                    ui.CombatData = null;
                    ui.SetCombatDataAndPopulateUI(combat.Data);
                }
                if (item == null) return;
                if (hub.GuiScripts != null && hub.GuiScripts.DriverHelper != null) hub.GuiScripts.DriverHelper.Setup(item, hub.State.Current);
                GameGui gui = SceneObjects<GameGui>().FirstOrDefault();
                var presenter = gui == null ? null : Get(gui, "_characterHelpPresenter") as ICharacterHelpPresenter;
                if (presenter != null)
                {
                    presenter.Set(item.Id);
                    Log.Info("weapon details window now shows " + CarChoice.DisplayName(item));
                }
            }
            catch (Exception e) { Log.Error("car swap: HUD refresh failed: " + e); }
        }
    }
}
