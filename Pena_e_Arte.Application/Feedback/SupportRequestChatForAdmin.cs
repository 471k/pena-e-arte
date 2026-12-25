using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;

namespace Pena_e_Arte.Application.Feedback;

/// <summary>The chat behind a request, for the admin: only through the request, and only while the chat lives.</summary>
internal static class SupportRequestChatForAdmin
{
    public static async Task<(FeedbackReport Request, SupportConversation Chat)> LoadAsync(
        IAppDbContext db, Guid requestId, DateTime now, CancellationToken ct)
    {
        FeedbackReport request = await db.FeedbackReports.FirstOrDefaultAsync(r => r.Id == requestId, ct)
            ?? throw new NotFoundException(nameof(FeedbackReport), requestId);
        SupportConversation chat = await db.SupportConversations.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == request.SupportConversationId && c.ExpiresAt > now, ct)
            ?? throw new NotFoundException(nameof(SupportConversation), requestId);
        return (request, chat);
    }
}
