using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.SupportAssistant;

/// <summary>What the request itself says about a visitor. Null for a signed-in person.</summary>
/// <param name="SessionToken">The token this browser got with its first chat.</param>
/// <param name="IpAddress">Counted by hash in Redis, never stored or logged.</param>
public sealed record SupportGuest(string? SessionToken, string? IpAddress);

/// <summary>
/// Who is asking. A signed-in person is their user id, their studio in this request and every role their token carries;
/// a visitor is the hash of a session token. Nothing here comes from what the browser says about itself.
/// </summary>
public sealed record SupportCaller(
    Guid? UserId, string? GuestSessionHash, string? IpAddress, Guid? StudioId, IReadOnlyList<string> Audiences)
{
    /// <summary>The widest role first: it names the row of the day's figures.</summary>
    private static readonly string[] WidestFirst =
        [SupportAudiences.Admin, SupportAudiences.Owner, SupportAudiences.Artist, SupportAudiences.Client, SupportAudiences.Guest];

    public bool IsGuest => UserId is null;
    public bool IsAdmin => Audiences.Contains(SupportAudiences.Admin);
    public string MainAudience => WidestFirst.First(Audiences.Contains);

    /// <summary>Works in a studio, so the studio's pool pays for the answer.</summary>
    public bool IsStudioTeam => StudioId is not null && (Audiences.Contains(SupportAudiences.Owner) || Audiences.Contains(SupportAudiences.Artist));

    /// <summary>A client or a visitor and nothing else: refunds, deposits and age go to a person (P16).</summary>
    public bool IsOnlyClientOrGuest => Audiences.All(a => a is SupportAudiences.Client or SupportAudiences.Guest);

    public static SupportCaller SignedIn(ICurrentUser user, ICurrentTenant tenant)
    {
        List<string> roles = user.Roles.Select(r => r.ToLowerInvariant())
            .Where(r => r != SupportAudiences.Guest && SupportAudiences.All.Contains(r))
            .Distinct().ToList();
        return new SupportCaller(user.UserId, null, null, tenant.StudioId == Guid.Empty ? null : tenant.StudioId,
            // The admin reads every article (D4).
            roles.Contains(SupportAudiences.Admin) ? SupportAudiences.All : roles);
    }

    public static SupportCaller Visitor(SupportGuest guest) =>
        new(null, guest.SessionToken is { Length: > 0 } token ? HashOf(token) : null, guest.IpAddress, null, [SupportAudiences.Guest]);

    public static SupportCaller Of(SupportGuest? guest, ICurrentUser user, ICurrentTenant tenant) =>
        guest is null ? SignedIn(user, tenant) : Visitor(guest);

    /// <summary>A new visitor's token: 256 random bits. Only <see cref="HashOf"/> of it is ever stored.</summary>
    public static string NewSessionToken() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));

    public static string HashOf(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}

/// <summary>The one way to a chat: by its owner, and only while it lives. Anything else isn't found.</summary>
public static class SupportChats
{
    public static IQueryable<SupportConversation> Of(this IQueryable<SupportConversation> chats, SupportCaller caller, DateTime now) =>
        caller.UserId is Guid userId
            ? chats.Where(c => c.UserId == userId && c.ExpiresAt > now)
            : chats.Where(c => c.UserId == null && c.GuestSessionHash != null && c.GuestSessionHash == caller.GuestSessionHash && c.ExpiresAt > now);

    /// <summary>The same for a picture.</summary>
    public static IQueryable<SupportScreenshot> Of(this IQueryable<SupportScreenshot> pictures, SupportCaller caller, DateTime now) =>
        caller.UserId is Guid userId
            ? pictures.Where(s => s.UserId == userId && s.ExpiresAt > now)
            : pictures.Where(s => s.UserId == null && s.GuestSessionHash != null && s.GuestSessionHash == caller.GuestSessionHash && s.ExpiresAt > now);
}

/// <summary>A visitor's session.</summary>
public static class SupportSessions
{
    /// <summary>
    /// The caller, with a new token when a visitor has none that counts. A visitor keeps their token for a second chat, so the
    /// day's limit stays theirs; one that never came from here (nothing living has it) is replaced, not adopted.
    /// </summary>
    public static async Task<(SupportCaller Caller, string? NewToken)> KnownOrNewAsync(
        IAppDbContext db, SupportCaller caller, DateTime now, CancellationToken ct)
    {
        if (!caller.IsGuest || await db.SupportConversations.Of(caller, now).AnyAsync(ct) || await db.SupportScreenshots.Of(caller, now).AnyAsync(ct))
            return (caller, null);
        string token = SupportCaller.NewSessionToken();
        return (SupportCaller.Visitor(new SupportGuest(token, caller.IpAddress)), token);
    }
}
