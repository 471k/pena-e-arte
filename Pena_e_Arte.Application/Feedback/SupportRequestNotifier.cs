using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.SupportAssistant;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Feedback;

/// <summary>
/// Saves a new support request and emails whoever reads it, the TattooOS team or the studio's owner, in the shape of
/// <c>ConductReportNotifier</c>: after the request is saved, and a failed email never fails the request.
/// </summary>
internal static class SupportRequestNotifier
{
    /// <param name="ownerEmail">The studio's owner. Used only when the request goes to them.</param>
    public static async Task SaveAndTellReaderAsync(
        IAppDbContext db, INotificationService notifications, IAppSettings appSettings, TimeProvider clock,
        FeedbackReport report, string? ownerEmail, ILogger logger, CancellationToken ct, SupportScreenshots? screenshots = null)
    {
        // The time is saved with the request, so a reply written at once doesn't send a second email (SupportReplyEmailJob).
        report.SetSupportEmailedAt(clock.GetUtcNow().UtcDateTime);
        db.FeedbackReports.Add(report);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch when (screenshots is not null)
        {
            await screenshots.DeleteCopiesAsync(report.AttachmentUrls);
            throw;
        }

        if (await TrySendAsync(notifications, appSettings, report, ownerEmail, logger)) return;

        // No email went out, so the requester's next reply may send one straight away. The request itself is saved: nothing
        // here may fail it.
        try
        {
            report.SetSupportEmailedAt(null);
            await db.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "New support request {FeedbackReportId}: the time of the failed email was not taken back", report.Id);
        }
    }

    private static async Task<bool> TrySendAsync(
        INotificationService notifications, IAppSettings appSettings, FeedbackReport report, string? ownerEmail, ILogger logger)
    {
        bool isForTheOwner = report.RoutedTo == SupportRoute.StudioOwner && !string.IsNullOrWhiteSpace(ownerEmail);
        SupportRequestEmail email = isForTheOwner
            ? SupportRequestEmails.NewRequestForOwner(report.Id, report.SubmitterRole, report.StudioName, appSettings.BaseUrl)
            : SupportRequestEmails.NewRequest(report.Id, report.SubmitterRole, report.StudioName, appSettings.BaseUrl);
        try
        {
            // Not the request's token: the row is saved, so closing the page now must not lose the email.
            await notifications.SendEmailAsync(
                isForTheOwner ? ownerEmail! : PlatformContacts.SupportEmail, email.Subject, email.Body, CancellationToken.None);
            return true;
        }
        catch (Exception ex)
        {
            // No PII: ids only, never the role, the studio's name, an address or the text.
            logger.LogError(ex, "New support request {FeedbackReportId} (studio {StudioId}, for {SupportReader}): the email about it failed",
                report.Id, report.StudioId, report.RoutedTo);
            return false;
        }
    }
}
