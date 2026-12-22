using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using HmmReborn.Api.Domain;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace HmmReborn.Api.Auth;

public class JwtOptions
{
    public const string Section = "Jwt";
    public string Issuer { get; set; } = "arenahub";
    public string Audience { get; set; } = "arenahub-launcher";
    /// <summary>HMAC key, at least 32 characters. Set it with the Jwt__Key environment variable in production.</summary>
    public string Key { get; set; } = "";
    public int ExpiresHours { get; set; } = 72;

    public SymmetricSecurityKey SigningKey() => new(Encoding.UTF8.GetBytes(Key));
}

public class TokenService(IOptions<JwtOptions> options)
{
    private readonly JwtOptions _o = options.Value;

    /// <param name="web">Site login: not a game session (see SessionStore.Web).</param>
    public (string Token, DateTime ExpiresAt) Create(User user, bool web = false)
    {
        DateTime expires = DateTime.UtcNow.AddHours(_o.ExpiresHours);
        var claims = new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new Claim(JwtRegisteredClaimNames.UniqueName, user.Username),
            new Claim(ClaimTypes.Role, user.Role),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            new Claim(SessionStore.Claim, web ? SessionStore.Web : user.SessionId ?? ""),
        };
        var token = new JwtSecurityToken(
            issuer: _o.Issuer,
            audience: _o.Audience,
            claims: claims,
            expires: expires,
            signingCredentials: new SigningCredentials(_o.SigningKey(), SecurityAlgorithms.HmacSha256));
        return (new JwtSecurityTokenHandler().WriteToken(token), expires);
    }
}

public static class ClaimsExtensions
{
    /// <summary>The logged-in user's id (the token's "sub").</summary>
    public static int UserId(this ClaimsPrincipal p) =>
        int.Parse(p.FindFirstValue(JwtRegisteredClaimNames.Sub) ?? p.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? throw new InvalidOperationException("no user id in token"));

    public static string Username(this ClaimsPrincipal p) =>
        p.FindFirstValue(JwtRegisteredClaimNames.UniqueName) ?? p.FindFirstValue(ClaimTypes.Name) ?? "";
}

/// <summary>
/// One session per account: each login gets a new SessionId (stored on the user) and tokens of older logins are refused
/// (see Program.cs, OnTokenValidated). The ids are cached here so requests don't read the database.
/// </summary>
public class SessionStore(IServiceScopeFactory scopes)
{
    public const string Claim = "sid";
    /// <summary>Error code in the 401 body when the account signed in somewhere else.</summary>
    public const string Replaced = "session_replaced";
    /// <summary>"sid" of a site login: it doesn't take the game session and may only use the site's endpoints.</summary>
    public const string Web = "web";
    private static readonly string[] WebPaths = { "/me", "/players", "/leaderboard", "/ranking", "/ranked", "/auth/logout" };
    public static bool WebAllowed(PathString path) => WebPaths.Any(p => path.StartsWithSegments(p));
    /// <summary>A game sends a request at least every 10 s (heartbeat), so a session quiet for this long is a closed game.</summary>
    public static readonly TimeSpan Alive = TimeSpan.FromSeconds(30);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, string> _current = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, DateTime> _seen = new();

    /// <summary>Another game is signed in with this account right now (its session was used in the last 30 s).</summary>
    public bool InUse(int userId) => _seen.TryGetValue(userId, out var t) && DateTime.UtcNow - t < Alive;

    /// <summary>Accounts with the game open now (server panel).</summary>
    public List<(int UserId, DateTime LastSeen)> Active()
    {
        var since = DateTime.UtcNow - Alive;
        return _seen.Where(kv => kv.Value >= since).Select(kv => (kv.Key, kv.Value)).ToList();
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, byte> _kicked = new();

    /// <summary>The admin disconnected the account (server panel): its token stops working until it signs in again.</summary>
    public void Kick(int userId)
    {
        _current[userId] = "kicked";
        _seen.TryRemove(userId, out _);
        _kicked[userId] = 0;
    }

    public bool WasKicked(int userId) => _kicked.ContainsKey(userId);

    /// <summary>The game closed ("/auth/logout"): the account can sign in elsewhere at once.</summary>
    public void End(int userId, string? sid)
    {
        if (IsCurrent(userId, sid)) _seen.TryRemove(userId, out _);
    }

    /// <summary>Starts a new session for the user (save the user afterwards).</summary>
    public void Begin(User user)
    {
        user.SessionId = Guid.NewGuid().ToString("N");
        _current[user.Id] = user.SessionId;
        _kicked.TryRemove(user.Id, out _);
        _seen[user.Id] = DateTime.UtcNow;
    }

    /// <summary>A valid request of the current session: keeps it marked as in use.</summary>
    public void Touch(int userId) => _seen[userId] = DateTime.UtcNow;

    /// <summary>Saved login: remember the id after SaveChanges gave the user its Id.</summary>
    public void Remember(User user) { if (user.SessionId != null) _current[user.Id] = user.SessionId; }

    public bool IsCurrent(int userId, string? sid)
    {
        if (string.IsNullOrEmpty(sid)) return false;
        if (!_current.TryGetValue(userId, out var cur))
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<HmmReborn.Api.Data.AppDbContext>();
            cur = db.Users.Where(u => u.Id == userId).Select(u => u.SessionId).FirstOrDefault() ?? "";
            _current[userId] = cur;
        }
        return cur == sid;
    }
}
