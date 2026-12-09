using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Notifications;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Public.EmailPreferences;

/// <summary>
/// OPT2: reads the public email-preferences page from the signed link in a reminder or campaign email. Returns the
/// studio's name and the client's three switches: the two reminder emails (OPT1) and campaign emails
/// (<c>Client.MarketingOptIn</c>, the campaign opt-out the app already had). No other data: no name, no email.
/// An expired link returns the studio's name only. Side-effect free, so a link scanner opening it changes nothing.
/// </summary>
public record GetEmailPreferencesByLinkQuery(string Token) : IRequest<EmailPreferencesByLinkResponse>;

public class GetEmailPreferencesByLinkHandler(
    IAppDbContext db,
    ICurrentTenant tenant,
    IClientPreferenceLinkTokens tokens,
    ILogger<GetEmailPreferencesByLinkHandler> logger)
    : IRequestHandler<GetEmailPreferencesByLinkQuery, EmailPreferencesByLinkResponse>
{
    public async Task<EmailPreferencesByLinkResponse> Handle(GetEmailPreferencesByLinkQuery query, CancellationToken ct)
    {
        ClientPreferenceLinkCheck link = PreferenceLinkAccess.Verify(tokens, query.Token, logger);

        // Studio has no tenant filter; read by the verified id. Expired or not, the id is authentic.
        string? studioName = await db.Studios.AsNoTracking()
            .Where(s => s.Id == link.StudioId)
            .Select(s => s.Name)
            .FirstOrDefaultAsync(ct);
        if (studioName is null) throw Gone();

        if (link.Status == ClientPreferenceLinkStatus.Expired)
        {
            logger.LogInformation(
                "Preference link expired for client {ClientId} at studio {StudioId}", link.ClientId, link.StudioId);
            return new EmailPreferencesByLinkResponse(EmailPreferencesLinkStates.Expired, studioName, null, null, null);
        }

        Client? client = await PreferenceLinkAccess.FindClientAsync(db, tenant, link, ct);
        if (client is null)
        {
            logger.LogInformation(
                "Preference link for client {ClientId} at studio {StudioId}: client not found", link.ClientId, link.StudioId);
            throw Gone();
        }

        IReadOnlyDictionary<NotificationType, bool> reminders =
            await ClientReminderEmails.ReadAsync(db, client.UserId, client.Id, link.StudioId, ct);

        return new EmailPreferencesByLinkResponse(
            EmailPreferencesLinkStates.Active,
            studioName,
            reminders[NotificationType.AppointmentReminder],
            reminders[NotificationType.ManualReminder],
            client.MarketingOptIn);
    }

    private static NotFoundException Gone() => new("Email preferences", "link");
}

public class GetEmailPreferencesByLinkValidator : AbstractValidator<GetEmailPreferencesByLinkQuery>
{
    public GetEmailPreferencesByLinkValidator()
    {
        RuleFor(x => x.Token).PreferenceLinkToken();
    }
}
