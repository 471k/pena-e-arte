using Microsoft.Extensions.Logging;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Feedback;

/// <summary>
/// Emails the TattooOS team about a new support request, in the shape of <c>ConductReportNotifier</c>: straight to
/// <see cref="PlatformContacts.SupportEmail"/>, after the request is saved, and a failed email never fails the request.
/// </summary>
internal static class SupportRequestNotifier
{
    /// <returns>Whether the email went out.</returns>
    public static async Task<bool> TrySendNewRequestAsync(
        INotificationService notifications, IAppSettings appSettings, FeedbackReport report, ILogger logger)
    {
        SupportRequestEmail email = SupportRequestEmails.NewRequest(
            report.Id, report.SubmitterRole, report.StudioName, appSettings.BaseUrl);
        try
        {
            // Not the request's token: the row is saved, so closing the page now must not lose the email.
            await notifications.SendEmailAsync(
                PlatformContacts.SupportEmail, email.Subject, email.Body, CancellationToken.None);
            return true;
        }
        catch (Exception ex)
        {
            // No PII: ids only, never the role, the studio's name or the text.
            logger.LogError(ex, "New support request {FeedbackReportId} (studio {StudioId}): the email to the team failed",
                report.Id, report.StudioId);
            return false;
        }
    }
}
