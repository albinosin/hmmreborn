using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using ClientAPI.Objects;
using HeavyMetalMachines.Frontend;
using UniRx;
using UnityEngine;

namespace HmmReborn
{
    /// <summary>
    /// The store's "Pacotes" (Cash) tab. The game asked Hoplon's billing server for the Cash packs, sold through Steam;
    /// that server is gone, so the tab waited forever. Here the packs come from the HmmReborn API (GET /store/cash-packs)
    /// and use the game's own card art (bg_cash_01..06 in cash_content.hmm). A click opens the site, which sells them.
    /// </summary>
    public static class CashShop
    {
        [Serializable] private class PackDto { public int amount; public int bonus; public float price; public float basePrice; public string image; }
        [Serializable] private class PacksDto { public string url; public string currency; public PackDto[] packs; }

        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly MethodInfo Success = typeof(ShopCashGUI).GetMethod("OnGetHardCurrencyProductsSuccess", Any);
        private static readonly MethodInfo Empty = typeof(ShopCashGUI).GetMethod("SetEmptyStoreFeedback", Any);
        private static readonly FieldInfo Pool = typeof(ShopCashGUI).GetField("ShopCashItemPool", Any);
        private static readonly FieldInfo PriceGroup = typeof(ShopCashItem).GetField("PriceValueGroupGameObject", Any);
        private static readonly FieldInfo Serial = typeof(ShopCashItem).GetField("SerialHardCurrencyProductId", Any);

        private static string _url = "https://hmmreborn.online";
        private static PacksDto _last;

        private static readonly FieldInfo Enabled = typeof(ShopCashGUI).GetField("EnableCashShop", Any);

        /// <summary>Start of ShopCashGUI.Awake: the tab ships turned off (EnableCashShop = false), so it never loaded; turn it on. Always false (Awake goes on).</summary>
        public static bool Awake(ShopCashGUI gui)
        {
            if (ArenaHubStore.Active && Enabled != null) Enabled.SetValue(gui, true);
            return false;
        }

        /// <summary>Replaces ShopCashGUI.LoadItens: true = handled (the billing server is not called).</summary>
        public static bool Load(ShopCashGUI gui)
        {
            if (!ArenaHubStore.Active) return false;
            MainThreadDispatcher.StartCoroutine(Fetch(gui));
            return true;
        }

        private static IEnumerator Fetch(ShopCashGUI gui)
        {
            PacksDto dto = null;
            using (var req = ArenaHubStore.Begin("GET", "/store/cash-packs"))
            {
                yield return req.SendWebRequest();
                try
                {
                    string text = ArenaHubStore.Finish(req);
                    dto = JsonUtility.FromJson<PacksDto>(text);
                    if (dto != null) dto.packs = JsonArray.Read<PackDto>(text, "packs").ToArray();
                }
                catch (Exception e) { Log.Error("cash shop: packs failed: " + e.Message); }
            }
            if (gui == null) yield break;
            try
            {
                if (dto == null || dto.packs == null || dto.packs.Length == 0) { Log.Info("cash shop: no packs from the API"); Empty.Invoke(gui, null); yield break; }
                if (!string.IsNullOrEmpty(dto.url)) _url = dto.url;
                _last = dto;
                string iso = dto.currency != null && dto.currency.Length == 3 ? dto.currency.ToUpperInvariant() : "BRL";
                var products = new HardCurrencyProduct[dto.packs.Length];
                for (int i = 0; i < dto.packs.Length; i++)
                {
                    var p = dto.packs[i];
                    float basePrice = p.basePrice > p.price ? p.basePrice : p.price;
                    products[i] = new HardCurrencyProduct
                    {
                        Id = Guid.NewGuid(),
                        Name = (p.amount + p.bonus) + " Cash",
                        Description = "",
                        Images = new[] { new HardCurrencyProductImage { Type = "in-game", Url = string.IsNullOrEmpty(p.image) ? "bg_cash_0" + Math.Min(i + 1, 6) : p.image } },
                        Amount = p.amount,
                        Bonus = p.bonus,
                        Value = p.price,
                        BaseValue = basePrice,
                        IsPromo = basePrice > p.price,
                        IsActiveInStore = true,
                        SerialHardCurrencyProductID = i + 1,
                    };
                }
                Success.Invoke(gui, new object[] { null, new HardCurrencyProducts { CurrencyCultureName = iso, HardCurrencyProduct = products } });
                HideFreePrices(gui);
                Log.Info($"cash shop: {products.Length} packs, click opens {_url}");
            }
            catch (Exception e) { Log.Error("cash shop: show failed: " + e); }
        }

        /// <summary>Packs without a price (0) show only the Cash amount, not "R$ 0,00".</summary>
        private static void HideFreePrices(ShopCashGUI gui)
        {
            if (_last == null || Pool == null || PriceGroup == null || Serial == null) return;
            var pool = Pool.GetValue(gui) as ShopCashItem[];
            if (pool == null) return;
            foreach (var card in pool)
            {
                if (card == null) continue;
                int i = (int)Serial.GetValue(card) - 1;
                if (i < 0 || i >= _last.packs.Length || _last.packs[i].price > 0) continue;
                var go = PriceGroup.GetValue(card) as GameObject;
                if (go != null) go.SetActive(false);
            }
        }

        /// <summary>Replaces ShopCashGUI.OnClickCashItem (a Steam purchase): opens the site instead.</summary>
        public static bool Click(ShopCashGUI gui, int index)
        {
            if (!ArenaHubStore.Active) return false;
            Log.Info("cash shop: opening " + _url);
            Application.OpenURL(_url);
            return true;
        }
    }
}
