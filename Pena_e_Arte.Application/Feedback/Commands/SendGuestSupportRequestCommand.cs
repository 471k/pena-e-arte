using MediatR;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.SupportAssistant;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Feedback.Commands;

/// <summary>A visitor asks for a person and leaves an address for the answer (SUPPORT-ASSISTANT 17.1). There only while
/// visitors' support is switched on; it always goes to the TattooOS team.</summary>
/// <param name="Consent">"We'll use this email only to answer this request" is ticked.</param>
public record SendGuestSupportRequestCommand(string Text, string Email, bool Consent, Guid? ConversationId, SupportGuest Guest)
    : IRequest<SupportRequestSentResponse>;

public class SendGuestSupportRequestHandler(
    IAppDbContext db,
    ISupportSettings settings,
    INotificationService notifications,
    IAppSettings appSettings,
    TimeProvider clock,
    ILogger<SendGuestSupportRequestHandler> logger)
    : IRequestHandler<SendGuestSupportRequestCommand, SupportRequestSentResponse>
{
    public async Task<SupportRequestSentResponse> Handle(SendGuestSupportRequestCommand command, CancellationToken ct)
    {
        // Not SupportAvailability: a person answers this, so neither the AI's key nor its ceiling matters.
        if (!settings.GuestEnabled) throw new NotFoundException("SupportRequest", "off");
        if (command.ConversationId is Guid chatId)
            await SupportRequestChat.RequireAsync(db, SupportCaller.Visitor(command.Guest), chatId, clock.GetUtcNow().UtcDateTime, ct);

        FeedbackReport report = FeedbackReport.CreateFromGuest(command.Email, command.Text, command.ConversationId);
        await SupportRequestNotifier.SaveAndTellReaderAsync(
            db, notifications, appSettings, clock, report, ownerEmail: null, logger, ct);

        return new SupportRequestSentResponse(report.Id, SupportReference.For(report.Id), report.RoutedTo.ToString());
    }
}
