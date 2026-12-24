namespace Pena_e_Arte.Domain.Entities;

/// <summary>
/// One chat with the assistant. It belongs to a signed-in person (<see cref="UserId"/>) or to a visitor's browser session
/// (<see cref="GuestSessionHash"/>, never the token itself), and every read asks for that owner: there is no tenant filter,
/// because a visitor has no studio and a person's chat is theirs in every studio. Deleted 7 days after it began.
/// </summary>
public class SupportConversation
{
    public static readonly TimeSpan KeepFor = TimeSpan.FromDays(7);

    /// <summary>The person's messages and the answers together.</summary>
    public const int MaxMessages = 50;

    private SupportConversation() { }

    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid? StudioId { get; private set; }
    public Guid? UserId { get; private set; }
    public string? GuestSessionHash { get; private set; }

    /// <summary>The audiences the person had when the chat began, separated by commas. A record for the figures: each
    /// message is answered with the audiences of its own request.</summary>
    public string Audiences { get; private set; } = string.Empty;
    public DateTime CreatedAt { get; private set; }
    public DateTime ExpiresAt { get; private set; }

    public List<SupportMessage> Messages { get; private set; } = [];

    public static SupportConversation ForUser(Guid userId, Guid? studioId, IEnumerable<string> audiences, DateTime now) =>
        new() { UserId = userId, StudioId = studioId, Audiences = string.Join(',', audiences), CreatedAt = now, ExpiresAt = now + KeepFor };

    public static SupportConversation ForGuest(string sessionHash, IEnumerable<string> audiences, DateTime now) =>
        new() { GuestSessionHash = sessionHash, Audiences = string.Join(',', audiences), CreatedAt = now, ExpiresAt = now + KeepFor };
}
