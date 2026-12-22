using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace HmmReborn.Painel;

/// <summary>
/// Where the API is and its server key. On the server machine it reads them from the API's own config
/// (..\api\appsettings.Production.json next to the panel); otherwise from painel.json (the key encrypted for this
/// Windows user), filled in through <see cref="ConnectionForm"/>.
/// </summary>
public sealed class Connection
{
    public string Api { get; }
    private readonly HttpClient _http;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static string SavedFile => Path.Combine(AppContext.BaseDirectory, "painel.json");

    public Connection(string api, string key)
    {
        Api = api.TrimEnd('/');
        _http = new HttpClient { BaseAddress = new Uri(Api + "/"), Timeout = TimeSpan.FromSeconds(10) };
        _http.DefaultRequestHeaders.Add("X-Server-Key", key);
    }

    public static Connection? Load()
    {
        try
        {
            if (File.Exists(SavedFile))
            {
                var j = JsonNode.Parse(File.ReadAllText(SavedFile))!;
                string api = (string?)j["api"] ?? "", key = (string?)j["key"] ?? "";
                if (api.Length > 0 && key.Length > 0)
                    return new Connection(api, Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(key), null, DataProtectionScope.CurrentUser)));
            }
        }
        catch { }
        foreach (string dir in new[] { Path.Combine(AppContext.BaseDirectory, "..", "api"), AppContext.BaseDirectory })
        {
            string f = Path.Combine(dir, "appsettings.Production.json");
            if (!File.Exists(f)) continue;
            try
            {
                var j = JsonNode.Parse(File.ReadAllText(f))!;
                string? key = (string?)j["Game"]?["ServerKey"];
                string urls = (string?)j["Urls"] ?? "http://127.0.0.1:5080";
                if (!string.IsNullOrEmpty(key)) return new Connection(urls.Split(';')[0].Replace("0.0.0.0", "127.0.0.1").Replace("*", "127.0.0.1"), key);
            }
            catch { }
        }
        return null;
    }

    public static void Save(string api, string key)
    {
        var data = Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(key), null, DataProtectionScope.CurrentUser));
        File.WriteAllText(SavedFile, new JsonObject { ["api"] = api, ["key"] = data }.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    public async Task<T> Get<T>(string path) => (await Send(HttpMethod.Get, path)).Deserialize<T>(Json)!;

    public async Task Post(string path) => await Send(HttpMethod.Post, path);

    public async Task<JsonNode?> PostJson(string path) => await Send(HttpMethod.Post, path);

    private async Task<JsonNode?> Send(HttpMethod method, string path)
    {
        using var res = await _http.SendAsync(new HttpRequestMessage(method, path.TrimStart('/')));
        string body = await res.Content.ReadAsStringAsync();
        if (res.StatusCode == System.Net.HttpStatusCode.NotFound && body.Length == 0)
            throw new ApiException("A API recusou a chave do servidor (ou é uma versão antiga sem o painel).");
        if (!res.IsSuccessStatusCode)
        {
            string? msg = null;
            try { msg = (string?)JsonNode.Parse(body)?["error"]; } catch { }
            throw new ApiException(msg ?? $"Erro {(int)res.StatusCode} na API.");
        }
        return body.Length == 0 ? null : JsonNode.Parse(body);
    }
}

public sealed class ApiException(string message) : Exception(message);

// ---- what the API sends (PanelEndpoints, ReportEndpoints) ----
public record OnlineDto(int Id, string Username, string State, string? Room, int IdleSeconds);
public record QueueDto(int Id, string Username, string State, int WaitedSeconds, int? PartyOwner, int Mmr);
public record MemberDto(int Id, string Username, string Team, bool Ready);
public record RoomDto(string Code, string Name, string Host, string Status, int Arena, bool Training, bool Private,
    int? MatchId, int? Port, DateTime CreatedAt, List<MemberDto> Members);
public record ServerDto(int MatchId, int Pid, int Port, int PublicPort, DateTime StartedAt, double Cpu, long MemoryMb);
public record StatusDto(DateTime Time, long UptimeSeconds, double Cpu, long MemTotalMb, long MemUsedMb, int PeakToday,
    int MatchesToday, string? LastBackup, List<OnlineDto> Online, List<QueueDto> Queue, List<RoomDto> Rooms,
    List<ServerDto> Servers, long LastLog);
public record LogLine(long Seq, DateTime Time, string Level, string Source, string Message);
public record ReportDto(int Id, DateTime CreatedAt, string Reporter, string Target, int? MatchId, List<string> Motives, string Text, int MatchSeconds);
public record ReportedPlayerDto(int Id, string Username, bool Banned, int Reports, int Reporters, DateTime Last);
public record ReportsDto(List<ReportedPlayerDto> MostReported, List<ReportDto> Latest);
