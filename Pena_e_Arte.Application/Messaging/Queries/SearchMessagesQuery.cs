using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Messaging.Queries;

/// <summary>The caller's own messages that hold the text, newest first, closed conversations included.</summary>
public record SearchMessagesQuery(SearchMessagesRequest Request) : IRequest<List<MessageSearchResultResponse>>;

public class SearchMessagesHandler(IAppDbContext db, ICurrentUser user)
    : IRequestHandler<SearchMessagesQuery, List<MessageSearchResultResponse>>
{
    public const int MaxResults = 20;

    public async Task<List<MessageSearchResultResponse>> Handle(SearchMessagesQuery query, CancellationToken ct)
    {
        // Letters with a mark count as one character here, as they do in the stored text.
        string term = query.Request.Q.Trim().Normalize();

        // Only conversations the caller is part of: an owner doesn't read what an artist and a client write to each other.
        IQueryable<Guid> mine = db.Conversations
            .Where(c => c.ParticipantAUserId == user.UserId || c.ParticipantBUserId == user.UserId)
            .Select(c => c.Id);

        // Contains is a LIKE with "%" and "_" escaped, and the column's collation ignores case and accents.
        var found = await db.ChatMessages.AsNoTracking()
            .Where(m => mine.Contains(m.ConversationId) && m.Body.Contains(term))
            .OrderByDescending(m => m.CreatedAt)
            .Take(MaxResults)
            .Select(m => new { m.Id, m.ConversationId, m.CreatedAt, m.SenderUserId, m.Body })
            .ToListAsync(ct);

        return [.. found.Select(m => new MessageSearchResultResponse(
            m.ConversationId, m.Id, m.CreatedAt, m.SenderUserId == user.UserId, MessageSnippet.Around(m.Body, term)))];
    }
}
