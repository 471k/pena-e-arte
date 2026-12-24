using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.SupportAssistant;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;

namespace Pena_e_Arte.Application.Feedback;

/// <summary>The chat a support request comes from, by its owner only.</summary>
internal static class SupportRequestChat
{
    /// <summary>404 for a chat that is someone else's, or gone.</summary>
    public static async Task RequireAsync(IAppDbContext db, SupportCaller caller, Guid chatId, DateTime now, CancellationToken ct)
    {
        if (!await db.SupportConversations.Of(caller, now).AnyAsync(c => c.Id == chatId, ct))
            throw new NotFoundException(nameof(SupportConversation), chatId);
    }

    /// <summary>Whether anything said in it keeps the request away from the studio. The person may have taken those words out
    /// of the request's own text, so the chat counts too.</summary>
    public static async Task<bool> IsForTheTeamOnlyAsync(
        IAppDbContext db, SupportRules rules, SupportCaller caller, Guid chatId, DateTime now, CancellationToken ct)
    {
        await RequireAsync(db, caller, chatId, now, ct);
        List<string?> topics = await db.SupportMessages
            .Where(m => m.ConversationId == chatId && m.SensitiveCategory != null)
            .Select(m => m.SensitiveCategory)
            .ToListAsync(ct);
        return topics.SelectMany(t => t!.Split(',')).Any(rules.IsTeamOnlyTopic);
    }
}
