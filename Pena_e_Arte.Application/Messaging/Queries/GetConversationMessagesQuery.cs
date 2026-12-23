using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Messaging.Commands;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Messaging.Queries;

public record GetConversationMessagesQuery(Guid ConversationId, Guid? Before, int Take)
    : IRequest<List<ChatMessageResponse>>;

public class GetConversationMessagesHandler(IAppDbContext db, ICurrentUser user, IR2Service r2)
    : IRequestHandler<GetConversationMessagesQuery, List<ChatMessageResponse>>
{
    public async Task<List<ChatMessageResponse>> Handle(GetConversationMessagesQuery query, CancellationToken ct)
    {
        await ConversationAccessGuard.LoadParticipantConversationAsync(db, query.ConversationId, user.UserId, ct);

        int take = Math.Clamp(query.Take <= 0 ? 30 : query.Take, 1, 100);
        IQueryable<ChatMessage> q = db.ChatMessages.Where(m => m.ConversationId == query.ConversationId);

        if (query.Before is { } beforeId)
        {
            // Scoped to this conversation — without it, a cursor id borrowed from a
            // DIFFERENT conversation the caller has no access to would still resolve (its
            // row exists, just under another ConversationId), leaking that other
            // conversation's message timing/existence via the resulting page boundary.
            ChatMessage? cursor = await db.ChatMessages
                .FirstOrDefaultAsync(m => m.Id == beforeId && m.ConversationId == query.ConversationId, ct);
            if (cursor is not null) q = q.Where(m => m.CreatedAt < cursor.CreatedAt);
        }

        List<ChatMessage> page = await q.OrderByDescending(m => m.CreatedAt).Take(take).ToListAsync(ct);
        page.Reverse(); // return oldest-first within the page, newest page fetched first

        // One query for every appointment the page references (none when it references none).
        Dictionary<Guid, MessageAppointmentLabelResponse> labels =
            await MessageAppointmentLabels.ResolveAsync(db, page.Select(m => m.AppointmentId), ct);
        ILookup<Guid, ChatMessagePhoto> photos = await ReadPhotosAsync(page, ct);
        return page
            .Select(m => SendChatMessageHandler.Map(m) with
            {
                Appointment = MessageAppointmentLabels.For(labels, m.AppointmentId),
                Photos = m.PhotoCount == 0 ? null : photos[m.Id]
                    .Select(p => new ChatMessagePhotoResponse(p.Id, r2.GetReadUrl(p.ImageUrl), p.Width, p.Height)).ToList(),
            })
            .ToList();
    }

    /// <summary>One query for the page's photos, and none for a page without.</summary>
    private async Task<ILookup<Guid, ChatMessagePhoto>> ReadPhotosAsync(List<ChatMessage> page, CancellationToken ct)
    {
        List<Guid> withPhotos = page.Where(m => m.PhotoCount > 0).Select(m => m.Id).ToList();
        List<ChatMessagePhoto> photos = withPhotos.Count == 0 ? [] : await db.ChatMessagePhotos.AsNoTracking()
            .Where(p => withPhotos.Contains(p.ChatMessageId)).OrderBy(p => p.Position).ToListAsync(ct);
        return photos.ToLookup(p => p.ChatMessageId);
    }
}
