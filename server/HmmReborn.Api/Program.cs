using System.Threading.RateLimiting;
using HmmReborn.Api.Auth;
using HmmReborn.Api.Data;
using HmmReborn.Api.Domain;
using HmmReborn.Api.Endpoints;
using HmmReborn.Api.Game;
using HmmReborn.Api.Rooms;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;

// ContentRootPath: as a Windows service the working directory is System32, so appsettings must come from the exe folder.
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, ContentRootPath = AppContext.BaseDirectory });
builder.Host.UseWindowsService(o => o.ServiceName = "ArenaHub"); // no-op when started from a console
var cfg = builder.Configuration;
// Last log lines for the server panel; as a service (no console) also to logs\api-yyyyMMdd.log.
var liveLog = new HmmReborn.Api.Admin.LiveLog(Microsoft.Extensions.Hosting.WindowsServices.WindowsServiceHelpers.IsWindowsService()
    ? (cfg["Logging:Dir"] is { Length: > 0 } logDir ? logDir : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "logs")))
    : null);
builder.Logging.AddProvider(liveLog);
builder.Services.AddSingleton(liveLog);
builder.Services.AddSingleton<HmmReborn.Api.Admin.MachineStats>();
builder.Services.AddSingleton<HmmReborn.Api.Admin.PeakTracker>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<HmmReborn.Api.Admin.PeakTracker>());
builder.Services.AddSingleton<HmmReborn.Api.Admin.BackupService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<HmmReborn.Api.Admin.BackupService>());
// Discord bot (status message + role buttons), off without Discord:BotToken
builder.Services.AddSingleton<HmmReborn.Api.Discord.DiscordBot>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<HmmReborn.Api.Discord.DiscordBot>());

// ---- options ----
builder.Services.Configure<JwtOptions>(cfg.GetSection(JwtOptions.Section));
builder.Services.Configure<GameOptions>(cfg.GetSection(GameOptions.Section));
builder.Services.Configure<ShopOptions>(cfg.GetSection(ShopOptions.Section));
builder.Services.Configure<NewsOptions>(cfg.GetSection(NewsOptions.Section));
builder.Services.Configure<RankedOptions>(cfg.GetSection(RankedOptions.Section));
builder.Services.Configure<HmmReborn.Api.Discord.DiscordOptions>(cfg.GetSection(HmmReborn.Api.Discord.DiscordOptions.Section));
var jwt = cfg.GetSection(JwtOptions.Section).Get<JwtOptions>() ?? new JwtOptions();
if (jwt.Key.Length < 32)
    throw new InvalidOperationException("Jwt:Key precisa ter pelo menos 32 caracteres. Em produção, defina a variável de ambiente Jwt__Key.");

// ---- database: Sqlite for local tests, MySql on the VPS ----
string provider = cfg["Database:Provider"] ?? "Sqlite";
string conn = cfg.GetConnectionString("Default") ?? "Data Source=arenahub.db";
builder.Services.AddDbContext<AppDbContext>(o =>
{
    if (provider.Equals("MySql", StringComparison.OrdinalIgnoreCase))
        o.UseMySql(conn, new MySqlServerVersion(new Version(cfg["Database:MySqlVersion"] ?? "8.0.36")));
    else
        o.UseSqlite(conn);
});

// ---- auth ----
builder.Services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();
builder.Services.AddSingleton<TokenService>();
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
{
    o.MapInboundClaims = false; // keep "sub" / "unique_name" as they are in the token
    o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidIssuer = jwt.Issuer,
        ValidAudience = jwt.Audience,
        IssuerSigningKey = jwt.SigningKey(),
        ValidateIssuerSigningKey = true,
        RoleClaimType = System.Security.Claims.ClaimTypes.Role,
        ClockSkew = TimeSpan.FromMinutes(1),
    };
    o.Events = new JwtBearerEvents
    {
        // One session per account: a token from an older login of the same account is refused.
        OnTokenValidated = ctx =>
        {
            var p = ctx.Principal!;
            if (!int.TryParse(p.FindFirst("sub")?.Value, out int id)) return Task.CompletedTask;
            var sessions = ctx.HttpContext.RequestServices.GetRequiredService<SessionStore>();
            string? sid = p.FindFirst(SessionStore.Claim)?.Value;
            if (sid == SessionStore.Web)
            {
                // Site login: never counts as the game being open, and can't play.
                if (!SessionStore.WebAllowed(ctx.HttpContext.Request.Path)) ctx.Fail("web token");
                return Task.CompletedTask;
            }
            if (!sessions.IsCurrent(id, p.FindFirst(SessionStore.Claim)?.Value))
            {
                ctx.HttpContext.Items[SessionStore.Replaced] = sessions.WasKicked(id) ? "kicked" : true;
                ctx.Fail(SessionStore.Replaced);
            }
            else if (ctx.HttpContext.Request.Path != "/auth/logout") sessions.Touch(id);
            return Task.CompletedTask;
        },
        OnChallenge = async ctx =>
        {
            if (!ctx.HttpContext.Items.ContainsKey(SessionStore.Replaced)) return;
            ctx.HandleResponse();
            ctx.Response.StatusCode = 401;
            bool kicked = ctx.HttpContext.Items[SessionStore.Replaced] is "kicked";
            await ctx.Response.WriteAsJsonAsync(new { error = kicked ? "Você foi desconectado pelo administrador." : "Sua conta entrou em outro computador.",
                code = SessionStore.Replaced });
        },
    };
});
builder.Services.AddSingleton<SessionStore>();
builder.Services.AddAuthorization();

// ---- site (browser) access: only the site's own addresses (Site:Origins, e.g. ["https://seudominio.com"]; empty = local dev) ----
string[] siteOrigins = cfg.GetSection("Site:Origins").Get<string[]>() is { Length: > 0 } so
    ? so : new[] { "http://localhost:5173", "http://127.0.0.1:5173" };
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins(siteOrigins).AllowAnyHeader().AllowAnyMethod()));

// ---- rate limits: login/register per IP ----
int authPerMinute = cfg.GetValue("RateLimit:AuthPerMinute", 10);
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("auth", http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "?",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = authPerMinute, Window = TimeSpan.FromMinutes(1) }));
});

// ---- rooms and matches ----
builder.Services.AddSingleton<RoomService>();
builder.Services.AddHostedService<RoomJanitor>();
builder.Services.AddSingleton<MatchCoordinator>();
builder.Services.AddSingleton<PartyService>();
builder.Services.AddSingleton<QueueService>();
builder.Services.AddSingleton<PassTable>();
builder.Services.AddSingleton<FreeItems>();
builder.Services.AddSingleton<StoreCatalog>();
builder.Services.AddSingleton<MissionTable>();
builder.Services.AddSingleton<PresenceService>();
builder.Services.AddSingleton<ChatService>();
builder.Services.AddHostedService<QueueMatchmaker>();
builder.Services.AddHostedService<UdpGatekeeper>();
if ((cfg["Game:Launcher"] ?? "log").Equals("process", StringComparison.OrdinalIgnoreCase))
    builder.Services.AddSingleton<IMatchServerLauncher, ProcessMatchServerLauncher>();
else
    builder.Services.AddSingleton<IMatchServerLauncher, LoggingMatchServerLauncher>();

// ---- behind a reverse proxy (Caddy/IIS on the same machine) ----
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    // Only the local proxy is trusted (the defaults: loopback).
});

// ---- swagger ----
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(o =>
{
    o.SwaggerDoc("v1", new OpenApiInfo { Title = "ArenaHub API", Version = "v1", Description = "Contas, salas, desafios e partidas." });
    var scheme = new OpenApiSecurityScheme
    {
        Name = "Authorization", Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT", In = ParameterLocation.Header,
        Description = "Cole o token recebido em /auth/login.",
        Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" },
    };
    o.AddSecurityDefinition("Bearer", scheme);
    o.AddSecurityRequirement(new OpenApiSecurityRequirement { [scheme] = Array.Empty<string>() });
});

var app = builder.Build();

app.UseForwardedHeaders();
if (cfg.GetValue("Swagger:Enabled", app.Environment.IsDevelopment()))
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
app.UseCors();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

// Creates the tables on first start and adds tables/columns added since (SQLite and MySQL).
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    SchemaUpgrade.Run(db, scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Schema"));
}

// wwwroot: main-menu banner images (see NewsEndpoints), loaded by the game without a token.
app.UseStaticFiles();

app.MapGet("/health", () => Results.Ok(new { status = "ok", time = DateTime.UtcNow })).WithTags("Status");
AuthEndpoints.Map(app);
ProfileEndpoints.Map(app);
RoomEndpoints.Map(app);
ChallengeEndpoints.Map(app);
StoreEndpoints.Map(app);
TrainingEndpoints.Map(app);
QueueEndpoints.Map(app);
GroupEndpoints.Map(app);
ReportEndpoints.Map(app);
AchievementEndpoints.Map(app);
LauncherEndpoints.Map(app);
PublicEndpoints.Map(app);
InternalEndpoints.Map(app);
NewsEndpoints.Map(app);
FriendEndpoints.Map(app);
ChatEndpoints.Map(app);
RankingEndpoints.Map(app);
RankedEndpoints.Map(app);
HmmReborn.Api.Discord.DiscordEndpoints.Map(app);

app.Run();

public partial class Program { }
