using System.Globalization;
using System.Net;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

/// <summary>Why a POK-billed studio moved to Free, for the owner's email.</summary>
public enum PokFreeDropReason
{
    /// <summary>POK <c>canceled</c> (period-end cancel took effect, or an immediate cancel).</summary>
    Cancelled,

    /// <summary>POK <c>unpaid</c>: every retry failed.</summary>
    PaymentsFailed,

    /// <summary>POK <c>expired</c>: a fixed-length plan ran out (founding, S5).</summary>
    Ended,
}

/// <summary>
/// The owner emails of POK card billing (W1 S3, Phase 4): inline HTML in English, like PastDueReminderJob, one
/// <see cref="NotificationLog"/> row per send. Values put into the HTML are encoded. The address is never logged.
/// Links go to the app's Billing page, as every billing email does.
/// </summary>
public static class PokBillingEmails
{
    public const string BillingUrl = "https://app.tattooos.co/billing";
    public const string SubscribeUrl = "https://app.tattooos.co/billing/subscribe";

    public const string CardExpiringSubject = "Your card for TattooOS expires soon";
    public const string NowOnFreeSubject = "Your studio is now on the Free plan";

    public static string CancellationScheduledSubject(string planName, DateTime endsOn) =>
        $"Your {planName} plan ends on {FormatDate(endsOn)}";

    public static string CardExpiringBody(string studioName) => Wrap(
        "Your card expires soon",
        studioName,
        "The card that pays your TattooOS subscription expires soon. Add your new card on the Billing page so your " +
        "next payment goes through.",
        BillingUrl, "Update card");

    public static string CancellationScheduledBody(string studioName, string planName, DateTime endsOn) => Wrap(
        $"Your {Encode(planName)} plan ends on {FormatDate(endsOn)}",
        studioName,
        $"Your subscription was cancelled and won't renew. Your plan ends on {FormatDate(endsOn)}. You keep " +
        $"everything on the {Encode(planName)} plan until then. After that your studio moves to the Free plan: your " +
        "data stays, and you can choose a plan again on Billing from that date.",
        BillingUrl, "Open Billing");

    /// <summary>W1 S4b (Terms §8(f)-(g)): the refund TattooOS owes after a card plan was cancelled, repeated in this email.
    /// No bank details are asked for here or stored in the app: support contacts the owner (§0.3 item 1).</summary>
    public static string RefundOwedSubject(string amount) => $"Your refund of {amount}";

    public static string RefundOwedBody(string studioName, string amount) => Wrap(
        $"Refund of {Encode(amount)} owed",
        studioName,
        $"Your card plan was cancelled, and we owe you a refund of {Encode(amount)}. We pay it by bank transfer, to an " +
        "account in your studio's own name, within 14 days of the cancellation. Our support team will contact you for " +
        "the account to send it to. Please don't send bank details by email before we contact you.",
        BillingUrl, "Open Billing");

    public static string NowOnFreeBody(string studioName, PokFreeDropReason reason) => Wrap(
        "Your studio is now on the Free plan",
        studioName,
        reason switch
        {
            PokFreeDropReason.PaymentsFailed =>
                "We couldn't take your subscription payment, and every retry failed, so your studio has moved to the " +
                "Free plan. Your data stays. Subscribe again to get your plan back.",
            PokFreeDropReason.Ended =>
                "Your subscription has ended, so your studio has moved to the Free plan. Your data stays. Subscribe " +
                "again to get your plan back.",
            _ =>
                "Your subscription was cancelled, so your studio has moved to the Free plan. Your data stays. " +
                "Subscribe again to get your plan back.",
        },
        SubscribeUrl, "Subscribe again");

    /// <summary>PastDueReminderJob's body for a POK-billed studio: access stays on while POK retries (D16).</summary>
    /// <param name="nextRetryOn">W1 S4 (S4-8): POK's next try, already a date in the studio's time zone
    /// (<see cref="FormatDateIn"/>); null when POK hasn't said.</param>
    public static string PastDueReminderBody(string studioName, int daysPastDue, string? nextRetryOn = null) => Wrap(
        $"Your subscription payment is {daysPastDue} day{(daysPastDue == 1 ? "" : "s")} overdue",
        studioName,
        "We couldn't take your latest TattooOS subscription payment. Your studio keeps working while POK tries the " +
        (nextRetryOn is null
            ? "card again over the next week. "
            : $"card again: the next try is on {Encode(nextRetryOn)}. ") +
        "Update your card or retry the payment on the Billing page. If every try fails, your studio moves to the Free plan.",
        BillingUrl, "Update card");

    /// <summary>Sends one email to the studio owner and adds its <see cref="NotificationLog"/> row; the caller saves.
    /// A send failure is logged (studio id only) and recorded as unsuccessful; it never throws.</summary>
    public static async Task SendAsync(
        IAppDbContext db, INotificationService notifications, Studio studio, string subject, string body,
        DateTime now, ILogger logger, string kind, CancellationToken ct)
    {
        bool success = false;
        if (!string.IsNullOrWhiteSpace(studio.OwnerEmail))
        {
            try
            {
                await notifications.SendEmailAsync(studio.OwnerEmail, subject, body, ct);
                success = true;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "POK billing email {EmailKind} failed for studio {StudioId}", kind, studio.Id);
            }
        }
        else
        {
            logger.LogWarning("POK billing email {EmailKind} skipped for studio {StudioId}: no owner address", kind, studio.Id);
        }

        db.NotificationLogs.Add(new NotificationLog
        {
            StudioId = studio.Id,
            RecipientId = studio.Id,
            RecipientType = NotificationRecipientType.Studio,
            Channel = NotificationChannel.Email,
            Subject = subject,
            Body = body,
            SentAt = now,
            IsSuccess = success,
        });
    }

    internal static string FormatDate(DateTime date) => date.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);

    /// <summary>A UTC instant as a date in the studio's time zone ("12 December 2026"); UTC when the zone is unknown.</summary>
    public static string FormatDateIn(DateTime utc, string? timeZoneId)
    {
        DateTime local = DateTime.SpecifyKind(utc, DateTimeKind.Utc);
        if (!string.IsNullOrWhiteSpace(timeZoneId) && TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out TimeZoneInfo? zone))
            local = TimeZoneInfo.ConvertTimeFromUtc(local, zone);
        return FormatDate(local);
    }

    private static string Encode(string value) => WebUtility.HtmlEncode(value);

    private static string Wrap(string heading, string studioName, string paragraph, string url, string button) =>
        $"""
        <!DOCTYPE html>
        <html>
        <body style="font-family:sans-serif;color:#222;max-width:600px;margin:auto">
          <h2>{heading}</h2>
          <p>Hi {Encode(studioName)} team,</p>
          <p>{paragraph}</p>
          <p style="margin:2em 0">
            <a href="{url}"
               style="background:#1a1a1a;color:#fff;padding:12px 24px;text-decoration:none;border-radius:4px">
              {button} →
            </a>
          </p>
          <hr/>
          <p style="font-size:0.85em;color:#666">TattooOS — Studio Management Platform</p>
        </body>
        </html>
        """;
}
