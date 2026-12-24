using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.SupportAssistant.Commands;

/// <summary>Thumbs up or down on one answer. A second vote replaces the first.</summary>
public record RateSupportMessageCommand(Guid MessageId, bool Helpful, SupportGuest? Guest) : IRequest;

public class RateSupportMessageHandler(
    IAppDbContext db, ICurrentUser user, ICurrentTenant tenant, SupportAvailability availability, ISupportFigures figures, TimeProvider clock)
    : IRequestHandler<RateSupportMessageCommand>
{
    public async Task Handle(RateSupportMessageCommand command, CancellationToken ct)
    {
        availability.RequireSwitchedOn(isGuest: command.Guest is not null);
        SupportCaller caller = SupportCaller.Of(command.Guest, user, tenant);

        SupportMessage message = await db.SupportConversations.Of(caller, clock.GetUtcNow().UtcDateTime)
            .SelectMany(c => c.Messages)
            .FirstOrDefaultAsync(m => m.Id == command.MessageId && m.Sender == SupportMessage.FromAssistant, ct)
            ?? throw new NotFoundException(nameof(SupportMessage), command.MessageId);

        if (message.Helpful == command.Helpful) return;
        bool? before = message.Helpful;
        message.Helpful = command.Helpful;
        await db.SaveChangesAsync(ct);

        // On the day of the answer, so that a changed vote takes the first one back where it was counted.
        await figures.AddAsync(DateOnly.FromDateTime(message.CreatedAt), caller.MainAudience, new SupportFigureChange
        {
            Helpful = (command.Helpful ? 1 : 0) - (before == true ? 1 : 0),
            NotHelpful = (command.Helpful ? 0 : 1) - (before == false ? 1 : 0),
        }, ct);
    }
}
