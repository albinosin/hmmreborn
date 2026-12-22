using System;
using System.Collections;
using System.Collections.Generic;
using HeavyMetalMachines.News.Business;
using UniRx;
using UnityEngine;

namespace HmmReborn
{
    /// <summary>
    /// Banners of the main menu ("News" panel). The game took them from Hoplon's marketing service (or, offline, from a
    /// fixed test list on heavymetalmachines.com, a dead domain): both "Não foi possível carregar a imagem". Here they come
    /// from the HmmReborn API (GET /news/banners); a click opens the banner's link, as in the game.
    /// </summary>
    public static class NewsBanners
    {
        [Serializable] private class BannerDto { public string image; public string link; }

        /// <summary>Replaces INewsGetRecommendation.GetRecommendationItems (real and mocked); null = the game's own.</summary>
        public static UniRx.IObservable<List<NewsRecommendationItem>> Get()
        {
            if (!ArenaHubStore.Active) return null;
            return Observable.FromCoroutine<List<NewsRecommendationItem>>(observer => Fetch(observer));
        }

        private static IEnumerator Fetch(UniRx.IObserver<List<NewsRecommendationItem>> observer)
        {
            var items = new List<NewsRecommendationItem>();
            using (var req = ArenaHubStore.Begin("GET", "/news/banners"))
            {
                yield return req.SendWebRequest();
                try
                {
                    foreach (var b in JsonArray.Read<BannerDto>(ArenaHubStore.Finish(req), "banners"))
                    {
                        if (b == null || string.IsNullOrEmpty(b.image)) continue;
                        string image = b.image.StartsWith("/") ? ArenaHubStore.Api + b.image : b.image;
                        items.Add(new NewsRecommendationItem { ImageUrl = image, LinkUrl = b.link ?? "" });
                    }
                    Log.Info($"news: {items.Count} banners from the API");
                }
                catch (Exception e) { Log.Error("news: banners failed: " + e.Message); }
            }
            observer.OnNext(items);
            observer.OnCompleted();
        }
    }
}
