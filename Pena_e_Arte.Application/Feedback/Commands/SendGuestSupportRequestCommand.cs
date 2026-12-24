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
/// <param name="ScreenshotIds">Pictures that go with it. The request gets copies of its own.</param>
public record SendGuestSupportRequestCommand(
    string Text, string Email, bool Consent, Guid? ConversationId, SupportGuest Guest, IReadOnlyList<Guid>? ScreenshotIds = null)
    : IRequest<SupportRequestSentResponse>;

public class SendGuestSupportRequestHandler(
    IAppDbContext db,
    ISupportSettings settings,
    SupportScreenshots screenshots,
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
        SupportCaller visitor = SupportCaller.Visitor(command.Guest);
        if (command.ConversationId is Guid chatId)
            await SupportRequestChat.RequireAsync(db, visitor, chatId, clock.GetUtcNow().UtcDateTime, ct);

        List<string> pictures = await screenshots.CopyToRequestAsync(command.ScreenshotIds ?? [], visitor, ct);
        FeedbackReport report = FeedbackReport.CreateFromGuest(command.Email, command.Text, command.ConversationId, pictures);
        await SupportRequestNotifier.SaveAndTellReaderAsync(
            db, notifications, appSettings, clock, report, ownerEmail: null, logger, ct, screenshots);

        return new SupportRequestSentResponse(report.Id, SupportReference.For(report.Id), report.RoutedTo.ToString());
    }
}
