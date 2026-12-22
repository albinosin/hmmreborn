using System.Text.RegularExpressions;
using HmmReborn.Api.Auth;
using HmmReborn.Api.Contracts;
using HmmReborn.Api.Data;
using HmmReborn.Api.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace HmmReborn.Api.Endpoints;

public static partial class AuthEndpoints
{
    [GeneratedRegex("^[A-Za-z0-9_]{3,16}$")]
    private static partial Regex UsernameRule();
    [GeneratedRegex(@"^[^\s@]+@[^\s@]+\.[^\s@]+$")]
    private static partial Regex EmailRule();

    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/auth").WithTags("Auth").RequireRateLimiting("auth");
        g.MapPost("/register", Register);
        g.MapPost("/login", Login);
        g.MapPost("/logout", Logout).RequireAuthorization();
    }

    private static async Task<IResult> Register(RegisterRequest req, AppDbContext db, IPasswordHasher<User> hasher, TokenService tokens, SessionStore sessions,
        Microsoft.Extensions.Options.IOptions<ShopOptions> store)
    {
        string username = (req.Username ?? "").Trim();
        if (!UsernameRule().IsMatch(username))
            return Results.BadRequest(new ErrorDto("O nome deve ter de 3 a 16 caracteres: letras, números ou _."));
        if ((req.Password ?? "").Length < 8)
            return Results.BadRequest(new ErrorDto("A senha deve ter pelo menos 8 caracteres."));

        string? email = string.IsNullOrWhiteSpace(req.Email) ? null : req.Email.Trim().ToLowerInvariant();
        if (email != null && (email.Length > 254 || !EmailRule().IsMatch(email)))
            return Results.BadRequest(new ErrorDto("Informe um e-mail válido."));

        string norm = username.ToUpperInvariant();
        if (await db.Users.AnyAsync(u => u.UsernameNormalized == norm))
            return Results.Conflict(new ErrorDto("Esse nome já está em uso."));
        if (email != null && await db.Users.AnyAsync(u => u.Email == email))
            return Results.Conflict(new ErrorDto("Este e-mail já tem uma conta."));

        var user = new User { Username = username, UsernameNormalized = norm, LastLoginAt = DateTime.UtcNow,
            Fame = store.Value.StartingFame, Hc = store.Value.StartingHc, Email = email };
        user.PasswordHash = hasher.HashPassword(user, req.Password!);
        user.SessionId = Guid.NewGuid().ToString("N");
        db.Users.Add(user);
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException) { return Results.Conflict(new ErrorDto("Esse nome já está em uso.")); }
        sessions.Remember(user);

        var (token, expires) = tokens.Create(user, req.Web);
        return Results.Ok(new AuthResponse(token, expires, ProfileEndpoints.ToDto(user)));
    }

    private static async Task<IResult> Login(LoginRequest req, AppDbContext db, IPasswordHasher<User> hasher, TokenService tokens, SessionStore sessions)
    {
        string id = (req.Username ?? "").Trim();
        string norm = id.ToUpperInvariant(), mail = id.ToLowerInvariant();
        // Name or e-mail (names can't contain '@').
        var user = id.Contains('@')
            ? await db.Users.FirstOrDefaultAsync(u => u.Email == mail)
            : await db.Users.FirstOrDefaultAsync(u => u.UsernameNormalized == norm);
        // Same message for unknown user and wrong password, so names can't be probed.
        if (user == null) return Results.Json(new ErrorDto("Nome ou senha incorretos."), statusCode: 401);
        var check = hasher.VerifyHashedPassword(user, user.PasswordHash, req.Password ?? "");
        if (check == PasswordVerificationResult.Failed)
            return Results.Json(new ErrorDto("Nome ou senha incorretos."), statusCode: 401);
        if (user.IsBanned) return Results.Json(new ErrorDto("Esta conta está suspensa."), statusCode: 403);

        if (req.Web)
        {
            // Site login: leaves the game session alone (a running game stays signed in).
            if (check == PasswordVerificationResult.SuccessRehashNeeded)
            {
                user.PasswordHash = hasher.HashPassword(user, req.Password!);
                await db.SaveChangesAsync();
            }
            var (webToken, webExpires) = tokens.Create(user, web: true);
            return Results.Ok(new AuthResponse(webToken, webExpires, ProfileEndpoints.ToDto(user)));
        }

        // One session per account: refused while another game is signed in with it (it sends a heartbeat every 10 s).
        if (sessions.InUse(user.Id))
            return Results.Conflict(new ErrorDto("Esta conta já está conectada em outro computador. Se o jogo foi fechado agora, tente de novo em 30 segundos."));

        if (check == PasswordVerificationResult.SuccessRehashNeeded)
            user.PasswordHash = hasher.HashPassword(user, req.Password!);
        user.LastLoginAt = DateTime.UtcNow;
        sessions.Begin(user); // older tokens of this account stop working
        await db.SaveChangesAsync();

        var (token, expires) = tokens.Create(user);
        return Results.Ok(new AuthResponse(token, expires, ProfileEndpoints.ToDto(user)));
    }

    /// <summary>The game is closing: frees the account for a login elsewhere.</summary>
    private static IResult Logout(System.Security.Claims.ClaimsPrincipal p, SessionStore sessions)
    {
        sessions.End(p.UserId(), p.FindFirst(SessionStore.Claim)?.Value);
        return Results.NoContent();
    }
}
