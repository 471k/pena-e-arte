using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.SupportAssistant.Commands;

/// <summary>Begins a chat with the assistant.</summary>
/// <param name="Guest">Null for a signed-in person.</param>
public record StartSupportConversationCommand(SupportGuest? Guest) : IRequest<SupportConversationResponse>;

public class StartSupportConversationHandler(
    IAppDbContext db, ICurrentUser user, ICurrentTenant tenant, SupportAvailability availability, ISupportContent content,
    ISupportFigures figures, TimeProvider clock)
    : IRequestHandler<StartSupportConversationCommand, SupportConversationResponse>
{
    public async Task<SupportConversationResponse> Handle(StartSupportConversationCommand command, CancellationToken ct)
    {
        availability.RequireSwitchedOn(isGuest: command.Guest is not null);
        DateTime now = clock.GetUtcNow().UtcDateTime;

        SupportCaller caller = SupportCaller.Of(command.Guest, user, tenant);
        string? newToken = null;
        // A visitor keeps their token for a second chat, so the day's limit stays theirs. A token that never came from here
        // (no living chat has it) is replaced, not adopted.
        if (caller.IsGuest && !await db.SupportConversations.Of(caller, now).AnyAsync(ct))
        {
            newToken = SupportCaller.NewSessionToken();
            caller = SupportCaller.Visitor(new SupportGuest(newToken, caller.IpAddress));
        }

        SupportConversation chat = caller.UserId is Guid userId
            ? SupportConversation.ForUser(userId, caller.StudioId, caller.Audiences, now)
            : SupportConversation.ForGuest(caller.GuestSessionHash!, caller.Audiences, now);
        db.SupportConversations.Add(chat);
        await db.SaveChangesAsync(ct);
        await figures.AddAsync(DateOnly.FromDateTime(now), caller.MainAudience, new SupportFigureChange { Conversations = 1 }, ct);

        return new SupportConversationResponse(
            chat.Id, newToken ?? command.Guest?.SessionToken, SupportReplies.Text(content, SupportReplies.Greeting));
    }
}
