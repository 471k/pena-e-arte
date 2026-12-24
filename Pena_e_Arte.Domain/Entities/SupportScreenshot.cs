namespace Pena_e_Arte.Domain.Entities;

/// <summary>
/// A picture somebody attached in the Help window, covered and drawn again in their browser before it was uploaded. It belongs
/// to a signed-in person or to a visitor's session, like a <see cref="SupportConversation"/>, so there is no tenant filter:
/// every read asks for that owner (<c>SupportScreenshots</c>). The file and this row go after 7 days; a request keeps a copy
/// of its own.
/// </summary>
public class SupportScreenshot
{
    public static readonly TimeSpan KeepFor = TimeSpan.FromDays(7);

    private SupportScreenshot() { }

    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid? UserId { get; private set; }
    public string? GuestSessionHash { get; private set; }

    /// <summary>The stored reference of the file, in the private folder <c>support-screenshots</c>. Never logged.</summary>
    public string ImageUrl { get; private set; } = string.Empty;
    public DateTime CreatedAt { get; private set; }
    public DateTime ExpiresAt { get; private set; }

    /// <summary>When it went out with a chat message. It can do that once.</summary>
    public DateTime? UsedInChatAt { get; private set; }

    /// <summary>When it was copied to a request. It can do that once, also after the chat.</summary>
    public DateTime? SentToPersonAt { get; private set; }

    public static SupportScreenshot Create(Guid? userId, string? guestSessionHash, string imageUrl, DateTime now) =>
        new() { UserId = userId, GuestSessionHash = guestSessionHash, ImageUrl = imageUrl, CreatedAt = now, ExpiresAt = now + KeepFor };

    public void UseInChat(DateTime at) => UsedInChatAt = at;

    public void SendToPerson(DateTime at) => SentToPersonAt = at;

    /// <summary>The same file under a new reference (the move to private storage). No other change.</summary>
    public void ReplaceImage(string reference) => ImageUrl = reference;
}
