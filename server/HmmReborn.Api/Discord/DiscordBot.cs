using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HmmReborn.Api.Admin;
using HmmReborn.Api.Auth;
using HmmReborn.Api.Game;
using Microsoft.Extensions.Options;

namespace HmmReborn.Api.Discord;

/// <summary>Section "Discord". Empty BotToken = the bot is off. Channels and roles are found by name (tools/discord/setup_server.py makes them).</summary>
public sealed class DiscordOptions
{
    public const string Section = "Discord";
    public string BotToken { get; set; } = "";
    /// <summary>Server id; empty = the first server the bot is in.</summary>
    public string GuildId { get; set; } = "";
    public string StatusChannel { get; set; } = "status-servidor";
    public string RolesChannel { get; set; } = "cargos";
    /// <summary>Roles anyone can take or drop with the buttons in RolesChannel: role name -> button emoji.</summary>
    public Dictionary<string, string> SelfRoles { get; set; } = new() { ["Avisos de Partidas"] = "🎮", ["Eventos"] = "🏆" };
    public int StatusSeconds { get; set; } = 60;
}

/// <summary>
/// The HmmReborn Discord bot, inside the API (no separate process, no gateway connection):
/// - keeps one message in #status-servidor with the game server's state (players online, matches now, today's peak),
///   edited every StatusSeconds and set to offline when the API stops;
/// - keeps one message in #cargos with a button per SelfRoles role; Discord sends the clicks to POST /discord/interactions
///   (set as "Interactions Endpoint URL" in the Discord developer portal), checked with the application's public key.
/// </summary>
public sealed class DiscordBot(IOptions<DiscordOptions> options, SessionStore sessions, IMatchServerLauncher launcher,
    PeakTracker peak, ILogger<DiscordBot> log) : BackgroundService
{
    private static readonly HttpClient Http = new() { BaseAddress = new Uri("https://discord.com/api/v10/"), Timeout = TimeSpan.FromSeconds(15) };
    private readonly DiscordOptions _o = options.Value;
    private string? _guild, _statusChannel, _statusMessage, _botId;
    private readonly Dictionary<string, string> _roleIds = new(); // role id -> name, for the buttons
    public byte[]? PublicKey { get; private set; }
    public bool On => _o.BotToken.Length > 0;

    // ------------------------------------------------------------------ REST

    private async Task<JsonNode?> Call(HttpMethod method, string path, object? body = null, CancellationToken ct = default)
    {
        for (int attempt = 0; attempt < 4; attempt++)
        {
            using var req = new HttpRequestMessage(method, path);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bot", _o.BotToken);
            req.Headers.UserAgent.ParseAdd("DiscordBot (https://hmmreborn.online, 1.0)");
            if (body != null) req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
            using var res = await Http.SendAsync(req, ct);
            string text = await res.Content.ReadAsStringAsync(ct);
            if ((int)res.StatusCode == 429)
            {
                double wait = JsonNode.Parse(text)?["retry_after"]?.GetValue<double>() ?? 1;
                await Task.Delay(TimeSpan.FromSeconds(wait + 0.2), ct);
                continue;
            }
            if (!res.IsSuccessStatusCode) throw new InvalidOperationException($"Discord {method} {path}: {(int)res.StatusCode} {text[..Math.Min(text.Length, 200)]}");
            return text.Length == 0 ? null : JsonNode.Parse(text);
        }
        throw new InvalidOperationException("Discord: rate limited on " + path);
    }

    // ------------------------------------------------------------------ setup and loop

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!On) { log.LogInformation("Discord bot off (Discord:BotToken empty)"); return; }
        while (!ct.IsCancellationRequested)
        {
            try { await Setup(ct); break; }
            catch (OperationCanceledException) { return; }
            catch (Exception e) { log.LogWarning("Discord setup: {Error}", e.Message); }
            try { await Task.Delay(TimeSpan.FromMinutes(1), ct); } catch (OperationCanceledException) { return; }
        }
        while (!ct.IsCancellationRequested)
        {
            try { await UpdateStatus(true, ct); }
            catch (OperationCanceledException) { return; }
            catch (Exception e) { log.LogWarning("Discord status: {Error}", e.Message); }
            try { await Task.Delay(TimeSpan.FromSeconds(Math.Max(30, _o.StatusSeconds)), ct); } catch (OperationCanceledException) { break; }
        }
    }

    public override async Task StopAsync(CancellationToken ct)
    {
        if (On && _statusMessage != null)
            try { await UpdateStatus(false, ct); } catch (Exception e) { log.LogWarning("Discord status (offline): {Error}", e.Message); }
        await base.StopAsync(ct);
    }

    private async Task Setup(CancellationToken ct)
    {
        _botId = (await Call(HttpMethod.Get, "users/@me", ct: ct))!["id"]!.GetValue<string>();
        string key = (await Call(HttpMethod.Get, "applications/@me", ct: ct))!["verify_key"]!.GetValue<string>();
        PublicKey = Convert.FromHexString(key);
        _guild = _o.GuildId.Length > 0 ? _o.GuildId : (await Call(HttpMethod.Get, "users/@me/guilds", ct: ct))!.AsArray()[0]!["id"]!.GetValue<string>();

        var channels = (await Call(HttpMethod.Get, $"guilds/{_guild}/channels", ct: ct))!.AsArray();
        string? Channel(string name) => channels.FirstOrDefault(c => c!["name"]!.GetValue<string>() == name)?["id"]?.GetValue<string>();
        _statusChannel = Channel(_o.StatusChannel);
        string? rolesChannel = Channel(_o.RolesChannel);

        var roles = (await Call(HttpMethod.Get, $"guilds/{_guild}/roles", ct: ct))!.AsArray();
        foreach (var (name, _) in _o.SelfRoles)
            if (roles.FirstOrDefault(r => r!["name"]!.GetValue<string>() == name)?["id"]?.GetValue<string>() is { } id) _roleIds[id] = name;

        if (_statusChannel != null) _statusMessage = await MyMessage(_statusChannel, ct);
        if (rolesChannel != null && _roleIds.Count > 0) await RolesMessage(rolesChannel, ct);
        log.LogInformation("Discord bot on: status={Status} roles={Roles}", _statusChannel != null, _roleIds.Count);
    }

    private async Task<string?> MyMessage(string channel, CancellationToken ct)
    {
        var list = (await Call(HttpMethod.Get, $"channels/{channel}/messages?limit=20", ct: ct))!.AsArray();
        return list.FirstOrDefault(m => m!["author"]!["id"]!.GetValue<string>() == _botId)?["id"]?.GetValue<string>();
    }

    private async Task RolesMessage(string channel, CancellationToken ct)
    {
        var buttons = _roleIds.Select(r => new
        {
            type = 2, style = 2, label = r.Value, custom_id = "role:" + r.Key,
            emoji = new { name = _o.SelfRoles.GetValueOrDefault(r.Value, "🔔") },
        }).ToArray();
        var body = new
        {
            content = "**Escolha seus avisos**\nClique para receber o cargo. Clique de novo para tirar.\n\n" +
                      string.Join("\n", _roleIds.Values.Select(n => $"{_o.SelfRoles.GetValueOrDefault(n, "🔔")} **{n}**: " +
                          (n == "Eventos" ? "campeonatos e noites de jogo." : n == "Avisos de Partidas" ? "quando a galera estiver juntando partida." : "avisos."))),
            components = new[] { new { type = 1, components = buttons } },
            allowed_mentions = new { parse = Array.Empty<string>() },
        };
        string? id = await MyMessage(channel, ct);
        if (id == null) await Call(HttpMethod.Post, $"channels/{channel}/messages", body, ct);
        else await Call(HttpMethod.Patch, $"channels/{channel}/messages/{id}", body, ct);
    }

    private async Task UpdateStatus(bool online, CancellationToken ct)
    {
        if (_statusChannel == null) return;
        int players = sessions.Active().Count, matches = launcher.Running().Count;
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var embed = new
        {
            title = "Status do servidor",
            color = online ? 0x2ECC71 : 0xE74C3C,
            fields = online
                ? new object[]
                {
                    new { name = "Servidor", value = "🟢 Online", inline = true },
                    new { name = "Jogadores online", value = players.ToString(), inline = true },
                    new { name = "Partidas agora", value = matches.ToString(), inline = true },
                    new { name = "Pico de hoje", value = Math.Max(peak.Today, players).ToString(), inline = true },
                    new { name = "Atualizado", value = $"<t:{now}:R>", inline = true },
                }
                : new object[]
                {
                    new { name = "Servidor", value = "🔴 Offline (manutenção ou reinício)", inline = false },
                    new { name = "Desde", value = $"<t:{now}:R>", inline = false },
                },
            footer = new { text = "hmmreborn.online · atualiza a cada minuto" },
        };
        var body = new { content = "", embeds = new[] { embed } };
        if (_statusMessage == null)
            _statusMessage = (await Call(HttpMethod.Post, $"channels/{_statusChannel}/messages", body, ct))!["id"]!.GetValue<string>();
        else await Call(HttpMethod.Patch, $"channels/{_statusChannel}/messages/{_statusMessage}", body, ct);
    }

    // ------------------------------------------------------------------ interactions (button clicks)

    /// <summary>A click on a role button: gives or takes the role. Returns the private reply's text.</summary>
    public async Task<string> ToggleRole(string userId, string roleId, IEnumerable<string> hasRoles)
    {
        if (!_roleIds.TryGetValue(roleId, out string? name)) return "Esse botão não é mais usado.";
        bool has = hasRoles.Contains(roleId);
        await Call(has ? HttpMethod.Delete : HttpMethod.Put, $"guilds/{_guild}/members/{userId}/roles/{roleId}");
        return has ? $"Cargo **{name}** removido." : $"Cargo **{name}** adicionado! Você vai receber esses avisos.";
    }
}

public static class DiscordEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapPost("/discord/interactions", async (HttpRequest req, DiscordBot bot, ILogger<DiscordBot> log) =>
        {
            if (!bot.On || bot.PublicKey == null) return Results.StatusCode(503);
            using var ms = new MemoryStream();
            await req.Body.CopyToAsync(ms);
            byte[] body = ms.ToArray();
            string sig = req.Headers["X-Signature-Ed25519"].ToString(), ts = req.Headers["X-Signature-Timestamp"].ToString();
            byte[] sigBytes;
            try { sigBytes = Convert.FromHexString(sig); } catch { return Results.Unauthorized(); }
            if (ts.Length == 0 || !Ed25519.Verify(bot.PublicKey, [.. Encoding.UTF8.GetBytes(ts), .. body], sigBytes))
                return Results.Unauthorized();

            var doc = JsonNode.Parse(body)!;
            int type = doc["type"]!.GetValue<int>();
            if (type == 1) return Results.Json(new { type = 1 }); // PING (Discord checks the URL)
            if (type == 3 && doc["data"]?["custom_id"]?.GetValue<string>() is { } id && id.StartsWith("role:"))
            {
                string text;
                try
                {
                    var member = doc["member"];
                    string user = member!["user"]!["id"]!.GetValue<string>();
                    var roles = member["roles"]!.AsArray().Select(r => r!.GetValue<string>()).ToList();
                    text = await bot.ToggleRole(user, id[5..], roles);
                }
                catch (Exception e)
                {
                    log.LogWarning("Discord role button: {Error}", e.Message);
                    text = "Não consegui mudar seu cargo agora. Tente de novo em instantes.";
                }
                return Results.Json(new { type = 4, data = new { content = text, flags = 64 } }); // private reply
            }
            return Results.Json(new { type = 4, data = new { content = "Comando desconhecido.", flags = 64 } });
        }).WithTags("Discord").ExcludeFromDescription();
    }
}
