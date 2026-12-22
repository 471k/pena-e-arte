using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Messaging;

/// <summary>Reads and changes what one person did with their conversations (marked unread, closed).</summary>
internal static class ConversationStates
{
    public const string ChangedEvent = "ConversationChanged";

    /// <summary>The caller's states for these conversations, in one query. A conversation without a row isn't in it.</summary>
    public static Task<Dictionary<Guid, ConversationState>> ForAsync(
        IAppDbContext db, Guid userId, List<Guid> conversationIds, CancellationToken ct) =>
        db.ConversationStates.AsNoTracking()
            .Where(s => s.UserId == userId && conversationIds.Contains(s.ConversationId))
            .ToDictionaryAsync(s => s.ConversationId, ct);

    /// <summary>Changes the caller's own state and tells their other tabs and devices. Never the other participant.</summary>
    public static async Task ChangeAsync(
        IAppDbContext db, IRealtimeNotifier realtime, Conversation conversation, Guid userId,
        Action<ConversationState> change, CancellationToken ct)
    {
        ConversationState? state = await FindAsync(db, conversation.Id, userId, ct);
        if (state is null)
        {
            ConversationState created = ConversationState.Create(conversation.StudioId, conversation.Id, userId);
            change(created);
            db.ConversationStates.Add(created);
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (Exception ex) when (SaveFailure.Is(ex))
            {
                // Another tab of the same person made the row at the same moment (unique index): change theirs.
                db.ConversationStates.Remove(created);
                state = await FindAsync(db, conversation.Id, userId, ct);
                if (state is null) throw;
            }
        }

        if (state is not null)
        {
            change(state);
            await db.SaveChangesAsync(ct);
        }

        await realtime.NotifyUserAsync(userId, ChangedEvent, new { conversation.Id }, ct);
    }

    private static Task<ConversationState?> FindAsync(
        IAppDbContext db, Guid conversationId, Guid userId, CancellationToken ct) =>
        db.ConversationStates.FirstOrDefaultAsync(s => s.ConversationId == conversationId && s.UserId == userId, ct);
}
