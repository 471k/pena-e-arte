using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;

namespace Pena_e_Arte.Application.Feedback.Queries;

/// <summary>
/// What the chat behind a request looked like, without a word of it (D11): when, what became of each question, which articles,
/// tokens and time. That a message was serious shows as "escalated"; which kind it was is never told.
/// </summary>
public record GetSupportChatFiguresQuery(Guid RequestId) : IRequest<SupportChatFiguresResponse>;

public class GetSupportChatFiguresHandler(IAppDbContext db, TimeProvider clock)
    : IRequestHandler<GetSupportChatFiguresQuery, SupportChatFiguresResponse>
{
    public async Task<SupportChatFiguresResponse> Handle(GetSupportChatFiguresQuery query, CancellationToken ct)
    {
        (_, SupportConversation chat) = await SupportRequestChatForAdmin.LoadAsync(db, query.RequestId, clock.GetUtcNow().UtcDateTime, ct);

        // The columns by name, so the text isn't even read.
        var answers = await db.SupportMessages.AsNoTracking()
            .Where(m => m.ConversationId == chat.Id && m.Sender == SupportMessage.FromAssistant)
            .OrderBy(m => m.Number)
            .Select(m => new { m.CreatedAt, m.Outcome, m.CitedSectionIds, m.InputTokens, m.OutputTokens, m.LatencyMs, m.Helpful })
            .ToListAsync(ct);

        List<Guid> cited = answers.SelectMany(a => a.CitedSectionIds).Distinct().ToList();
        Dictionary<Guid, string> titles = await db.SupportArticleSections.AsNoTracking()
            .Where(s => cited.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, s => s.Title, ct);

        return new SupportChatFiguresResponse(chat.CreatedAt, chat.ExpiresAt, answers
            .Select(a => new SupportChatAnswerFigures(
                a.CreatedAt, a.Outcome ?? string.Empty,
                // An article that was changed since has new sections: its old ones have no title any more.
                a.CitedSectionIds.Select(id => titles.GetValueOrDefault(id)).OfType<string>().Distinct().ToList(),
                a.InputTokens, a.OutputTokens, a.LatencyMs, a.Helpful))
            .ToList());
    }
}
