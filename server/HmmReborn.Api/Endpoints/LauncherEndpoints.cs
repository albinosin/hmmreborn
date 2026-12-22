using HmmReborn.Api.Auth;

namespace HmmReborn.Api.Endpoints;

/// <summary>
/// What the launcher (client\launcher) shows before the game opens, without login: the banners of its front page and how
/// many players have the game open. Banners: section "Launcher:Banners" of the config (Image: a full URL or a path of
/// this API, e.g. "/banners/x.jpg"; Link: opened in the browser); empty = one banner of the server.
/// </summary>
public static class LauncherEndpoints
{
    public record LauncherBanner(string Image, string? Title = null, string? Text = null, string? Link = null);
    /// <summary>Reactors: the arena reactors mode is on (Game:Reactors); the game reads it to show them.</summary>
    public record LauncherInfo(int Online, List<LauncherBanner> Banners, bool Reactors, bool Upgrades);

    private static readonly LauncherBanner[] Defaults =
    {
        new("/banners/hmmreborn.jpg", "Bem-vindo ao HMM Reborn", "O mundo ensandeceu de novo! Entre, monte seu time e corra para a arena."),
    };

    public static void Map(WebApplication app)
    {
        app.MapGet("/launcher", (IConfiguration cfg, SessionStore sessions, Microsoft.Extensions.Options.IOptions<Game.GameOptions> game) =>
        {
            var list = cfg.GetSection("Launcher:Banners").Get<List<LauncherBanner>>();
            return Results.Ok(new LauncherInfo(sessions.Active().Count, list is { Count: > 0 } ? list : Defaults.ToList(), game.Value.Reactors, game.Value.Upgrades));
        }).WithTags("Launcher");
    }
}
