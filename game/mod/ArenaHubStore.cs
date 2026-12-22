using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using Assets.ClientApiObjects;
using HeavyMetalMachines.DataTransferObjects.Battlepass;
using HeavyMetalMachines.Items.DataTransferObjects;
using HeavyMetalMachines.Store.Business;
using HeavyMetalMachines.Store.Business.PurchaseStoreItem;
using Pocketverse;
using UniRx;
using UnityEngine;
using UnityEngine.Networking;

namespace HmmReborn
{
    /// <summary>
    /// The game's own store and wallet backed by an ArenaHub API (a community server), instead of the offline mode's
    /// fake data. On only when the ArenaHub launcher starts the game with ARENAHUB_API and ARENAHUB_TOKEN set.
    /// Skins are "carId:skinNumber" (the numbers of skins.txt / CarChoice.SkinsOf), any other item "g:" + its item type id;
    /// Fame = soft currency, HC = hard.
    /// Test money only: the API never charges anything real.
    /// </summary>
    public static class ArenaHubStore
    {
        [Serializable]
        private class StoreDto
        {
            public int fame, hc, skinPriceFame, skinPriceHc, itemPriceFame, itemPriceHc;
            public string[] owned, equipped;
            public bool devGrants;
            public int passXp;
            public bool passPremium;
            public int[] passFreeClaimed, passPremiumClaimed;
            public string seasonStart, seasonEnd;
            public MissionDto[] missions;
            public MissionDoneDto[] missionsCompleted;
        }

        [Serializable] internal class MissionDto { public int index; public float[] values; public bool seen; }
        [Serializable] internal class MissionDoneDto { public int index; public int objective; }

        [Serializable]
        private class ErrorDto { public string error; public string code; }

        private static string _api, _token;
        private static StoreDto _state;
        private static readonly HashSet<string> Owned = new HashSet<string>();
        private static Dictionary<Guid, string> _skinItems; // skin item type -> "car:n" (n > 0); defaults aren't sold

        public static bool Active => _api != null && _token != null && !Entry.ServerMode;

        /// <summary>The launcher gave the API but no token: the player signs in inside the game (GameLogin).</summary>
        /// <summary>Base address of the API (no trailing slash), null when unset.</summary>
        internal static string Api => _api;
        internal static bool NeedsLogin => _api != null && _token == null && !Entry.ServerMode;

        public static void Init()
        {
            _api = Env("ARENAHUB_API")?.TrimEnd('/');
            _token = Env("ARENAHUB_TOKEN");
            if (_api == null || Entry.ServerMode) return;
            Log.Info("ArenaHub store: API " + _api + (_token != null ? "" : " (login inside the game)"));
        }

        /// <summary>The token of the in-game login (GameLogin).</summary>
        internal static void SignIn(string token)
        {
            _token = token;
            _state = null;
        }

        internal static void SignOut()
        {
            _token = null;
            _state = null;
        }

        private static string Env(string name)
        {
            string v = Environment.GetEnvironmentVariable(name);
            return string.IsNullOrEmpty(v) ? null : v.Trim();
        }

        // ------------------------------------------------------------------ API

        /// <summary>Blocking call (store actions are rare and the game shows its own waiting window). Throws with the API's message.</summary>
        internal static void Post(string path, string body) => Call("POST", path, body);
        internal static int PassXp => _state != null ? _state.passXp : 0;
        internal static bool PassPremium => _state != null && _state.passPremium;
        internal static int[] PassFreeClaimed => _state?.passFreeClaimed ?? new int[0];
        internal static int[] PassPremiumClaimed => _state?.passPremiumClaimed ?? new int[0];
        internal static bool HasState => State() != null;
        internal static MissionDto[] PassMissions => _state?.missions ?? new MissionDto[0];
        internal static MissionDoneDto[] PassMissionsDone => _state?.missionsCompleted ?? new MissionDoneDto[0];
        internal static DateTime? SeasonStart => Date(_state?.seasonStart);
        internal static DateTime? SeasonEnd => Date(_state?.seasonEnd);

        private static DateTime? Date(string s)
        {
            DateTime d;
            return !string.IsNullOrEmpty(s) && DateTime.TryParse(s, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out d)
                ? DateTime.SpecifyKind(d, DateTimeKind.Utc) : (DateTime?)null;
        }

        private static StoreDto Call(string method, string path, string body = null)
        {
            var dto = JsonUtility.FromJson<StoreDto>(Request(method, path, body));
            Apply(dto);
            return dto;
        }

        /// <summary>Env var of the ArenaHub launcher (car and skin for training...), null when unset.</summary>
        internal static string Setting(string name) => Env(name);

        /// <summary>Blocking API call, the response's text. Throws with the API's message.</summary>
        internal static string Request(string method, string path, string body = null)
        {
            using (var req = Begin(method, path, body))
            {
                var op = req.SendWebRequest();
                DateTime until = DateTime.UtcNow.AddSeconds(11);
                while (!op.isDone && DateTime.UtcNow < until) System.Threading.Thread.Sleep(5);
                if (!op.isDone) throw new Exception("o servidor do ArenaHub não respondeu");
                return Finish(req);
            }
        }

        /// <summary>A request to the ArenaHub API, not sent yet (a coroutine yields on its SendWebRequest).</summary>
        internal static UnityWebRequest Begin(string method, string path, string body = null)
        {
            var req = new UnityWebRequest(_api + path, method);
            req.downloadHandler = new DownloadHandlerBuffer();
            if (body != null)
            {
                req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body));
                req.SetRequestHeader("Content-Type", "application/json");
            }
            if (_token != null) req.SetRequestHeader("Authorization", "Bearer " + _token);
            req.timeout = 10;
            return req;
        }

        /// <summary>The body of a finished request; throws with the API's message on errors.</summary>
        internal static string Finish(UnityWebRequest req)
        {
            string text = req.downloadHandler.text;
            if (req.isNetworkError) throw new Exception("sem conexão com o ArenaHub: " + req.error);
            if (req.responseCode < 200 || req.responseCode >= 300)
            {
                string msg = null;
                ErrorDto err = null;
                try { err = JsonUtility.FromJson<ErrorDto>(text); msg = err?.error; } catch { }
                if (req.responseCode == 401 && err?.code == "session_replaced") SessionKicked.Show(msg);
                throw new Exception(msg ?? ("erro " + req.responseCode + " do ArenaHub"));
            }
            return text;
        }

        private static void Apply(StoreDto dto)
        {
            _state = dto;
            Owned.Clear();
            if (dto.owned != null) foreach (string i in dto.owned) Owned.Add(i);
        }

        private static StoreDto State()
        {
            if (_state != null) return _state;
            try { return Call("GET", "/store"); }
            catch (Exception e) { Log.Error("ArenaHub store: " + e.Message); return null; }
        }

        // ------------------------------------------------------------------ skins

        internal static Dictionary<Guid, string> SkinItems()
        {
            if (_skinItems != null) return _skinItems;
            var hub = GameHubBehaviour.Hub;
            if (hub == null || hub.InventoryColletion == null || hub.InventoryColletion.AllCharactersByCharacterId.Count == 0) return null;
            var map = new Dictionary<Guid, string>();
            foreach (var car in hub.InventoryColletion.AllCharactersByCharacterId)
            {
                List<IItemType> skins = CarChoice.SkinsOf(car.Value.Id);
                for (int i = 1; i < skins.Count; i++) map[skins[i].Id] = car.Key + ":" + i;
            }
            Log.Info($"ArenaHub store: {map.Count} skins for sale");
            return _skinItems = map;
        }

        private static string GameItem(Guid itemTypeId) => "g:" + itemTypeId.ToString("D").ToLowerInvariant();

        /// <summary>
        /// Skins: 1 / 0 from ArenaHub. Other items: 1 when bought on ArenaHub, else -1 (the game decides, as offline).
        /// </summary>
        public static int Owns(Guid itemTypeId)
        {
            if (!Active) return -1;
            var map = SkinItems();
            if (map == null || State() == null) return -1; // API down: keep the offline behavior
            string item;
            if (map.TryGetValue(itemTypeId, out item)) return Owned.Contains(item) ? 1 : 0;
            return Owned.Contains(GameItem(itemTypeId)) ? 1 : -1;
        }

        /// <summary>Item types bought on ArenaHub that aren't skins (emotes, sprays...), for the garage.</summary>
        public static List<Guid> OwnedGameItems()
        {
            var list = new List<Guid>();
            if (!Active || State() == null) return list;
            foreach (string i in Owned)
                if (i.StartsWith("g:", StringComparison.Ordinal))
                    try { list.Add(new Guid(i.Substring(2))); } catch { }
            return list;
        }

        private static bool IsSkin(Guid itemTypeId)
        {
            var map = SkinItems();
            return map != null && map.ContainsKey(itemTypeId);
        }

        public static int SoftPrice(int offline, StoreItem item) =>
            Active && State() != null ? (IsSkin(item.Id) ? _state.skinPriceFame : _state.itemPriceFame) : offline;
        public static int HardPrice(int offline, StoreItem item) =>
            Active && State() != null ? (IsSkin(item.Id) ? _state.skinPriceHc : _state.itemPriceHc) : offline;

        // ------------------------------------------------------------------ purchase

        public static UniRx.IObservable<PurchaseResult> Buy(SoftCurrencyPurchase purchase, string currency)
        {
            try
            {
                if (MetalPass.TryBuy(purchase.StoreItemId, currency)) return Observable.Return(new PurchaseResult
                {
                    PurchasedItem = new Item { Id = DateTime.UtcNow.Ticks, ItemTypeId = purchase.StoreItemId, Quantity = 1, InventoryId = purchase.InventoryId },
                });
                var map = SkinItems();
                string item;
                if (map == null || !map.TryGetValue(purchase.StoreItemId, out item)) item = GameItem(purchase.StoreItemId);
                Log.Info($"ArenaHub store: buying {item} with {currency}");
                Call("POST", "/store/buy", "{\"item\":\"" + item + "\",\"currency\":\"" + currency + "\"}");
                var result = new PurchaseResult
                {
                    PurchasedItem = new Item
                    {
                        Id = DateTime.UtcNow.Ticks, ItemTypeId = purchase.StoreItemId, Quantity = 1, InventoryId = purchase.InventoryId,
                    },
                };
                return Observable.Return(result);
            }
            catch (Exception e)
            {
                Log.Error("ArenaHub store: purchase failed: " + e.Message);
                return Observable.Throw<PurchaseResult>(e);
            }
        }

        // ------------------------------------------------------------------ equipped (garage)

        /// <summary>
        /// Replaces BattlepassCustomWS.SaveCustomizationsSelected (garage equip/unequip; offline it called a dead server):
        /// saves the slot on ArenaHub and answers the game like Swordfish did. True = handled.
        /// </summary>
        public static bool SaveEquipped(CustomizationBagAdapter bag, object state,
            ClientAPI.SwordfishClientApi.ParameterizedCallback<string> ok, ClientAPI.SwordfishClientApi.ErrorCallback error)
        {
            if (!Active || bag == null) return false;
            try
            {
                string item = bag.TypeId == Guid.Empty ? "" : bag.TypeId.ToString("D");
                Call("PUT", "/store/equip", "{\"slot\":" + (int)bag.Slot + ",\"item\":\"" + item + "\"}");
                Log.Info($"ArenaHub store: slot {bag.Slot} = {(item == "" ? "nothing" : item)}");
                ok?.Invoke(state, new HeavyMetalMachines.DataTransferObjects.Result.NetResult { Success = true }.ToString());
            }
            catch (Exception e)
            {
                Log.Error("ArenaHub store: equip failed: " + e.Message);
                error?.Invoke(state, e);
            }
            return true;
        }

        /// <summary>"slot=id" entries → slots. Match client: ARENAHUB_EQUIPPED from the launcher; menu: the API.</summary>
        public static Dictionary<PlayerCustomizationSlot, Guid> Equipped()
        {
            string env = Env("ARENAHUB_EQUIPPED");
            if (env != null) return Parse(env.Split(';'));
            if (Active && State() != null && _state.equipped != null) return Parse(_state.equipped);
            return null;
        }

        private static Dictionary<PlayerCustomizationSlot, Guid> Parse(IEnumerable<string> entries)
        {
            var map = new Dictionary<PlayerCustomizationSlot, Guid>();
            var types = GameHubBehaviour.Hub?.InventoryColletion?.AllItemTypes;
            foreach (string e in entries)
            {
                int eq = e.IndexOf('=');
                int slot;
                if (eq <= 0 || !int.TryParse(e.Substring(0, eq), out slot)) continue;
                Guid id;
                try { id = new Guid(e.Substring(eq + 1).Trim()); } catch { continue; }
                if (types != null && !types.ContainsKey(id)) continue; // not in this game build
                map[(PlayerCustomizationSlot)slot] = id;
            }
            return map;
        }

        /// <summary>Puts the ArenaHub slots over <paramref name="c"/>; emotes only when the game ships their art.</summary>
        public static int ApplyEquipped(CustomizationContent c, Dictionary<PlayerCustomizationSlot, Guid> map)
        {
            if (c == null || map == null) return 0;
            int n = 0;
            foreach (var kv in map)
            {
                bool emote = (int)kv.Key >= 40 && (int)kv.Key <= 44;
                if (emote && !Emotes.List().Exists(i => i.Id == kv.Value)) continue;
                c.SetGuidAndSlot(kv.Key, kv.Value);
                n++;
            }
            return n;
        }

        // Match server: ARENAHUB_EQUIPPED_FILE, written by the API ("username TAB slot=id;slot=id" per line).
        private static Dictionary<string, string[]> _serverEquipped;

        public static void ApplyEquippedOnServer(string playerName, CustomizationContent c)
        {
            if (_serverEquipped == null)
            {
                _serverEquipped = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
                string file = Env("ARENAHUB_EQUIPPED_FILE");
                try
                {
                    if (file != null && System.IO.File.Exists(file))
                        foreach (string line in System.IO.File.ReadAllLines(file))
                        {
                            int tab = line.IndexOf('\t');
                            if (tab > 0) _serverEquipped[line.Substring(0, tab)] = line.Substring(tab + 1).Split(';');
                        }
                }
                catch (Exception e) { Log.Error("ArenaHub equipped file: " + e.Message); }
            }
            string[] entries;
            if (playerName == null || !_serverEquipped.TryGetValue(playerName, out entries)) return;
            Log.Info($"ArenaHub: {playerName} wears {ApplyEquipped(c, Parse(entries))} items from the garage");
        }

        // ------------------------------------------------------------------ balance

        private static readonly FieldInfo SoftField = typeof(SwordfishStore).GetField("_softCurrency", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo HardField = typeof(SwordfishStore).GetField("_hardCurrency", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly MethodInfo BalancesDone = typeof(SwordfishStore).GetMethod("OnGetBalancesDone", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        /// <summary>Replaces SwordfishStore.GetBalance (the offline wallet calls a dead server): true = handled.</summary>
        public static bool GetBalance(SwordfishStore store, Action done)
        {
            if (!Active || store == null) return false;
            try
            {
                var s = Call("GET", "/store"); // fresh: after a purchase, or the Fame from the last match
                SoftField.SetValue(store, s.fame);
                HardField.SetValue(store, (long)s.hc);
                BalancesDone.Invoke(store, new object[] { done });
                Log.Info($"ArenaHub store: balance Fame={s.fame} HC={s.hc}, {Owned.Count} skins owned");
            }
            catch (Exception e)
            {
                Log.Error("ArenaHub store: balance failed: " + e.Message);
                done?.Invoke();
            }
            return true;
        }

        /// <summary>Main menu shown: show the ArenaHub balance.</summary>
        public static void OnState(object state)
        {
            if (!Active || state.GetType().Name.IndexOf("MainMenu", StringComparison.Ordinal) < 0) return;
            GetBalance(UnityEngine.Object.FindObjectOfType<SwordfishStore>(), null);
            var inv = GameHubBehaviour.Hub?.User?.Inventory;
            if (inv != null && inv.Customizations != null) ApplyEquipped(inv.Customizations, Equipped());
            MetalPass.Apply();
            Profile.Refresh();
        }
    }
}
