namespace Pena_e_Arte.Domain.Entities;

/// <summary>
/// What one person did with a conversation for themselves: marked it unread, or closed it. The other participant never
/// sees either. No row means neither.
/// </summary>
public class ConversationState : TenantEntity
{
    private ConversationState() { }

    public Guid ConversationId { get; private set; }
    public Guid UserId { get; private set; }
    public DateTime? MarkedUnreadAt { get; private set; }
    public DateTime? ClosedAt { get; private set; }

    public static ConversationState Create(Guid studioId, Guid conversationId, Guid userId) =>
        new() { StudioId = studioId, ConversationId = conversationId, UserId = userId };

    public void MarkUnread(DateTime now) => MarkedUnreadAt = now;

    public void ClearUnreadMark() => MarkedUnreadAt = null;

    public void Close(DateTime now) => ClosedAt = now;

    public void Reopen() => ClosedAt = null;

    /// <summary>Closed until somebody writes again: a message from either side after the closing opens it by itself.</summary>
    public bool IsClosed(DateTime? lastMessageAt) =>
        ClosedAt is { } closedAt && (lastMessageAt is null || lastMessageAt <= closedAt);
}
