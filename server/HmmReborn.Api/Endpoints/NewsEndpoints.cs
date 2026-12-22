using HmmReborn.Api.Contracts;
using Microsoft.Extensions.Options;

namespace HmmReborn.Api.Endpoints;

/// <summary>Banners of the game's main menu ("News" panel). Section "News" of the config.</summary>
public class NewsOptions
{
    public const string Section = "News";
    /// <summary>The banners shown, in order; empty = the default ones (wwwroot/banners). Image: a full URL, or a path of
    /// this API ("/banners/x.jpg", a .jpg or .png). Link: a URL opened in the browser, or "hmm://Cash" (Drivers, Skins,
    /// Battlepass...) for a screen of the game.</summary>
    public List<BannerDto>? Banners { get; set; }
}

public static class NewsEndpoints
{
    private static readonly BannerDto[] Defaults =
    {
        // 1st: lower-left card, 2nd: lower-center card, the rest rotate in the tall card (assets/make-banners.py).
        // "hmm://X" opens a screen of the game (NewsLinkSelector: Cash, Drivers, Skins, Battlepass...), anything else the browser.
        new("/banners/cash.jpg", "hmm://Cash"),
        new("/banners/offer.jpg", "hmm://Drivers"),
        new("/banners/hmmreborn.jpg", "https://hmmreborn.online"),
        new("/banners/pass.jpg", "hmm://Battlepass"),
    };

    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/news").WithTags("Notícias").RequireAuthorization();
        g.MapGet("/banners", (IOptions<NewsOptions> o) =>
            Results.Ok(new BannersDto(o.Value.Banners is { Count: > 0 } list ? list : Defaults.ToList())));
    }
}
