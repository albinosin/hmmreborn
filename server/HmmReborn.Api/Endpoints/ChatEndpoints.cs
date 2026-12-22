using System.Collections.Concurrent;
using System.Security.Claims;
using HmmReborn.Api.Auth;
using HmmReborn.Api.Contracts;
using HmmReborn.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace HmmReborn.Api.Endpoints;

/// <summary>
/// Private chat between friends, for the game's social panel (the mod sends and polls). Kept in memory only, like the
/// original game's chat: a restart of the API drops the messages that weren't read yet.
/// </summary>
public class ChatService
{
    private static readonly TimeSpan Keep = TimeSpan.FromHours(1);
    private const int MaxPerUser = 200;
    private long _nextId;
    private readonly ConcurrentDictionary<int, List<ChatMessageDto>> _inbox = new();

    public ChatMessageDto Add(int from, string fromName, int to, string message, string? bag)
    {
        var m = new ChatMessageDto(Interlocked.Increment(ref _nextId), from, fromName, to, message, bag ?? "", DateTime.UtcNow);
        var box = _inbox.GetOrAdd(to, _ => new List<ChatMessageDto>());
        lock (box)
        {
            box.Add(m);
            box.RemoveAll(x => DateTime.UtcNow - x.SentAt > Keep);
            if (box.Count > MaxPerUser) box.RemoveRange(0, box.Count - MaxPerUser);
        }
        return m;
    }

    public List<ChatMessageDto> After(int user, long after)
    {
        if (!_inbox.TryGetValue(user, out var box)) return new();
        lock (box) return box.Where(m => m.Id > after).ToList();
    }

    public long LastId => Interlocked.Read(ref _nextId);
}

public record ChatMessageDto(long Id, int FromId, string FromName, int ToId, string Message, string Bag, DateTime SentAt);
public record ChatSendDto(int ToUserId, string? Message, string? Bag);
public record ChatInboxDto(long Last, List<ChatMessageDto> Messages);

public static class ChatEndpoints
{
    public const int MaxLength = 300;

    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/chat").WithTags("Chat").RequireAuthorization();
        g.MapPost("", Send);
        g.MapGet("", Inbox);
    }

    // Only to friends; the text is trimmed and cut at MaxLength.
    private static async Task<IResult> Send(ChatSendDto dto, ClaimsPrincipal p, AppDbContext db, ChatService chat, PresenceService presence)
    {
        int me = p.UserId();
        presence.Touch(me);
        string text = (dto.Message ?? "").Trim();
        if (text.Length == 0) return Results.BadRequest(new ErrorDto("Mensagem vazia."));
        if (text.Length > MaxLength) text = text[..MaxLength];
        if (!await db.Friendships.AnyAsync(f => f.UserId == me && f.FriendId == dto.ToUserId))
            return Results.BadRequest(new ErrorDto("Só dá para conversar com amigos."));
        string name = await db.Users.Where(u => u.Id == me).Select(u => u.Username).FirstAsync();
        // The game's small metadata JSON; anything bigger is dropped (messages are kept in memory).
        string? bag = dto.Bag is { Length: <= 1024 } b ? b : null;
        var m = chat.Add(me, name, dto.ToUserId, text, bag);
        return Results.Ok(m);
    }

    // Messages to me after the given id. after = -1 (first call): nothing old, just the current last id to start from.
    private static IResult Inbox(long? after, ClaimsPrincipal p, ChatService chat, PresenceService presence)
    {
        int me = p.UserId();
        presence.Touch(me);
        if (after is null or < 0) return Results.Ok(new ChatInboxDto(chat.LastId, new()));
        var list = chat.After(me, after.Value);
        return Results.Ok(new ChatInboxDto(list.Count > 0 ? list.Max(m => m.Id) : Math.Max(after.Value, 0), list));
    }
}
