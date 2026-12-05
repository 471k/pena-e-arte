using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Notifications.Queries;
using Pena_e_Arte.Application.Notifications;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Money;

namespace Pena_e_Arte.Application.Payments.Commands;

/// <param name="RefundAmount">What this refund gave back. Before C-14 the email and SMS always
/// stated the payment's whole amount, so a client refunded 234 of 1,234 was told "a refund of
/// 1,234". Null (older callers) falls back to the total refunded so far, then to the amount.</param>
public record SendPaymentRefundedNotificationCommand(Guid PaymentId, decimal? RefundAmount = null) : IRequest<Unit>;

public class SendPaymentRefundedNotificationHandler(
    IAppDbContext db,
    IEmailRenderer emailRenderer,
    INotificationService notifications,
    INotificationPreferenceService prefs,
    ISmsAllowance smsAllowance,
    IRealtimeNotifier realtime,
    ILogger<SendPaymentRefundedNotificationHandler> logger)
    : IRequestHandler<SendPaymentRefundedNotificationCommand, Unit>
{
    public async Task<Unit> Handle(SendPaymentRefundedNotificationCommand command, CancellationToken ct)
    {
        Payment? payment = await db.Payments
            .Include(p => p.Client)
            .Include(p => p.Appointment)
            .FirstOrDefaultAsync(p => p.Id == command.PaymentId, ct);

        if (payment is null)
        {
            logger.LogWarning("Payment {@PaymentId} not found for refunded notification",
                command.PaymentId);
            return Unit.Value;
        }

        Studio? studio = await db.Studios
            .FirstOrDefaultAsync(s => s.Id == payment.StudioId, ct);

        if (studio is null)
        {
            logger.LogWarning(
                "Studio {@StudioId} not found for payment refunded notification of payment {@PaymentId}",
                payment.StudioId, payment.Id);
            return Unit.Value;
        }

        decimal refunded = command.RefundAmount ?? payment.RefundedAmount ?? payment.Amount;
        // Albanian EUR studios: the refund's lek is the refunded euros at the rate frozen when the client
        // paid, never today's rate (spec D5).
        decimal? refundedLek = payment.ReferenceRate is decimal rate ? ReferenceAmount.ToWholeLek(refunded, rate) : null;
        string amountFormatted = MoneyText.FormatWithReference(
            refunded, payment.Currency, refundedLek, payment.ReferenceCurrency, approximate: false);
        string? exchangeRateLine = payment is { ReferenceRate: decimal frozenRate, ReferenceRateDate: DateOnly rateDate }
            ? MoneyText.BankOfAlbaniaRateLine(frozenRate, rateDate)
            : null;

        bool emailEnabled = await prefs.IsEnabledAsync(
            studio.Id, NotificationType.PaymentRefunded, NotificationChannel.Email, ct);
        bool smsEnabled = await prefs.IsEnabledAsync(
            studio.Id, NotificationType.PaymentRefunded, NotificationChannel.Sms, ct);

        // Email to client
        string emailSubject = "Refund processed";
        string emailBody = emailRenderer.RenderPaymentRefunded(
            payment.Client.FirstName,
            amountFormatted,
            studio.ShowPlatformBranding,
            exchangeRateLine);

        NotificationLog? emailLog = null;
        if (emailEnabled)
        {
            bool emailSuccess = true;
            try
            {
                await notifications.SendEmailAsync(payment.Client.Email, emailSubject, emailBody, ct);
                logger.LogInformation(
                    "Payment refunded email sent for payment {@PaymentId}",
                    payment.Id);
            }
            catch (Exception ex)
            {
                emailSuccess = false;
                logger.LogWarning(ex,
                    "Failed to send payment refunded email for payment {@PaymentId}",
                    payment.Id);
            }

            emailLog = new()
            {
                StudioId = studio.Id,
                RecipientId = payment.ClientId,
                RecipientType = NotificationRecipientType.Client,
                Channel = NotificationChannel.Email,
                Subject = emailSubject,
                Body = emailBody,
                SentAt = DateTime.UtcNow,
                IsSuccess = emailSuccess,
            };
            db.NotificationLogs.Add(emailLog);
            await db.SaveChangesAsync(ct);
        }

        // SMS to client
        if (smsEnabled && payment.Client.Phone is not null
            && await smsAllowance.CheckOrFallBackAsync(new SmsFallback(
                studio.Id, "PaymentRefunded", AlreadyEmailed: emailEnabled, payment.Client.Email, emailSubject, emailBody,
                payment.ClientId, NotificationRecipientType.Client, payment.AppointmentId), ct))
        {
            string smsBody =
                $"Hi {payment.Client.FirstName}, a refund of {amountFormatted} " +
                $"has been processed. Allow 3-5 business days for it to appear.";

            bool smsSuccess = true;
            try
            {
                await notifications.SendSmsAsync(payment.Client.Phone, smsBody, ct);
            }
            catch (Exception ex)
            {
                smsSuccess = false;
                logger.LogWarning(ex,
                    "Failed to send payment refunded SMS for payment {@PaymentId}",
                    payment.Id);
            }

            db.NotificationLogs.Add(new NotificationLog
            {
                StudioId = studio.Id,
                RecipientId = payment.ClientId,
                RecipientType = NotificationRecipientType.Client,
                Channel = NotificationChannel.Sms,
                Subject = null,
                Body = smsBody,
                SentAt = DateTime.UtcNow,
                IsSuccess = smsSuccess,
            });
            await db.SaveChangesAsync(ct);
            await smsAllowance.InvalidateSmsUsageAsync(studio.Id, ct);
        }

        if (emailLog is not null)
        {
            await realtime.NotifyStudioAsync(
                studio.Id, "NotificationReceived",
                GetNotificationsHandler.Map(emailLog, $"{payment.Client.FirstName} {payment.Client.LastName}"), ct);
        }

        return Unit.Value;
    }
}
