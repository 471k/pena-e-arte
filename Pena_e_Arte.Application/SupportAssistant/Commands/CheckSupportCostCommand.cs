using System.Globalization;
using System.Net;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.SupportAssistant.Commands;

/// <summary>
/// The assistant's cost this UTC month (P18): one email to TattooOS when it reaches the alert, one more when it reaches the
/// ceiling and the assistant pauses. Run by <c>PlatformAlertsJob</c> every five minutes, after its own reminders, and
/// recorded like them: the notice row is the record that the email went.
/// </summary>
public record CheckSupportCostCommand : IRequest;

public class CheckSupportCostHandler(
    IAppDbContext db, ISupportFigures figures, ISupportSettings settings, INotificationService notifications, TimeProvider clock,
    ILogger<CheckSupportCostHandler> logger)
    : IRequestHandler<CheckSupportCostCommand>
{
    public const string AlertKind = "platform-alert-assistant-cost";
    public const string PausedKind = "platform-alert-assistant-paused";

    public async Task Handle(CheckSupportCostCommand command, CancellationToken ct)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        decimal cost = await figures.MonthCostAsync(DateOnly.FromDateTime(now), ct);
        if (cost < settings.CostAlertUsd) return;

        string month = now.ToString("MMMM yyyy", CultureInfo.InvariantCulture);
        await SendOnceAsync(AlertKind, $"The assistant has cost ${Dollars(settings.CostAlertUsd)} in {month}",
            $"The assistant has cost ${Dollars(cost)} so far in {month}. At ${Dollars(settings.CostCeilingUsd)} it pauses until the month ends.",
            now, ct);
        if (cost >= settings.CostCeilingUsd)
            await SendOnceAsync(PausedKind, $"The assistant is paused until the end of {month}",
                $"The assistant has cost ${Dollars(cost)} in {month} and reached its ceiling of ${Dollars(settings.CostCeilingUsd)}. " +
                "Until the month ends (UTC), people see the Help articles and can still write to a person.",
                now, ct);
    }

    private static string Dollars(decimal amount) => amount.ToString("0.##", CultureInfo.InvariantCulture);

    private async Task SendOnceAsync(string kind, string subject, string text, DateTime now, CancellationToken ct)
    {
        DateTime monthStart = new(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        // IgnoreQueryFilters approved: usage #70 (the admin notice rows carry no one studio's scope). See architecture.md.
        bool sent = await db.NotificationLogs.IgnoreQueryFilters()
            .AnyAsync(n => n.RecipientType == NotificationRecipientType.Admin && n.Kind == kind && n.SentAt >= monthStart, ct);
        if (sent) return;

        string body = $"<html><body style=\"font-family:sans-serif;color:#222;max-width:600px;margin:auto\"><p>{WebUtility.HtmlEncode(text)}</p></body></html>";
        bool delivered = false;
        try
        {
            await notifications.SendEmailAsync(PlatformContacts.SupportEmail, subject, body, ct);
            delivered = true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Platform alert {Kind}: the email failed", kind);
        }

        db.NotificationLogs.Add(new NotificationLog
        {
            RecipientType = NotificationRecipientType.Admin,
            Channel = NotificationChannel.Email,
            Subject = subject,
            Body = body,
            SentAt = now,
            IsSuccess = delivered,
            Kind = kind,
        });
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Platform alert {Kind} sent, email delivered {Delivered}", kind, delivered);
    }
}
