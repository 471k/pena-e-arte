using System.Globalization;
using System.Net;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Money;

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

    /// <param name="timeZoneId">RUN8 YRCX1: the studio's time zone, so the day matches the "Payment received" email's
    /// (<see cref="FormatDateIn"/>); null = UTC.</param>
    public static string CancellationScheduledSubject(string planName, DateTime endsOn, string? timeZoneId = null) =>
        $"Your {planName} plan ends on {FormatDateIn(endsOn, timeZoneId)}";

    public static string CardExpiringBody(string studioName) => Wrap(
        "Your card expires soon",
        studioName,
        "The card that pays your TattooOS subscription expires soon. Add your new card on the Billing page so your " +
        "next payment goes through.",
        BillingUrl, "Update card");

    /// <param name="cancelNowRefund">RUN8 YRCX1 (Terms §8(b), proposed §8(h)): a yearly plan only, today's formula refund,
    /// already formatted with its currency. Null (monthly, or a refund of 0 from month 10) leaves the sentence out.</param>
    public static string CancellationScheduledBody(
        string studioName, string planName, DateTime endsOn, string? timeZoneId = null, string? cancelNowRefund = null) => Wrap(
        $"Your {Encode(planName)} plan ends on {FormatDateIn(endsOn, timeZoneId)}",
        studioName,
        $"Your subscription was cancelled and won't renew. Your plan ends on {FormatDateIn(endsOn, timeZoneId)}. You keep " +
        $"everything on the {Encode(planName)} plan until then. After that your studio moves to the Free plan: your " +
        "data stays, and you can choose a plan again on Billing from that date." +
        (cancelNowRefund is null ? string.Empty
            : " " + CancelNowSentence(Encode(cancelNowRefund))),
        BillingUrl, "Open Billing");

    /// <summary>RUN8 YRCX1: a yearly plan set to end (cancelled on POK's page) can still be ended at once in TattooOS,
    /// with the §8(b) formula refund. <paramref name="refund"/> is already formatted (and encoded, in HTML).</summary>
    public static string CancelNowSentence(string refund) =>
        $"Changed your mind about waiting? Cancel in TattooOS instead: your plan ends today and we refund {refund} by " +
        "bank transfer (Settings → Billing).";

    /// <summary>What a card payment for TattooOS is called on the payer's bank statement: the seller's registered name at
    /// POK, with no mention of TattooOS (read off the statement of the real payment of 11 Dec 2026). Change it if the POK
    /// business that bills subscriptions ever changes.</summary>
    public const string BankStatementName = "ALI KREKU TIRANA ALB";

    /// <summary>Phi, 11 Dec 2026: the owner's confirmation of one card payment, first or renewal. POK's own receipt to a
    /// subscriber has never arrived (staging 3 Dec, production 11 Dec), so without this the owner hears nothing.</summary>
    /// <param name="amount">Already formatted with its currency (<see cref="MoneyText.Format"/>).</param>
    /// <param name="plan">"Solo (monthly)" (<see cref="PlanLabel"/>); null when POK's plan is not one of ours.</param>
    public static string PaymentReceivedSubject(string amount, string? plan) =>
        $"Payment received: {amount} for TattooOS{(plan is null ? "" : $" {plan}")}";

    /// <param name="paidOn">The day of the charge, a date in the studio's time zone (<see cref="FormatDateIn"/>).</param>
    /// <param name="renewsOn">The day of the next charge, when the plan renews; null when it doesn't or isn't known.</param>
    /// <param name="endsOn">The day a plan set to end stops; null when it isn't.</param>
    // TODO(legal): the "not a tax invoice" wording mirrors the PDF payment receipt's; Legal confirms it with L20.
    public static string PaymentReceivedBody(
        string studioName, string amount, string? plan, string paidOn, string? renewsOn, string? endsOn) => Wrap(
        "Payment received",
        studioName,
        $"Thank you. On {Encode(paidOn)} we received your card payment of {Encode(amount)} for " +
        (plan is null ? "your TattooOS plan. " : $"TattooOS {Encode(plan)}. ") +
        (endsOn is not null ? $"Your plan ends on {Encode(endsOn)} and won't renew. "
            : renewsOn is not null ? $"Your plan renews on {Encode(renewsOn)}, and the same card is charged then. You can " +
              "change or cancel your plan on the Billing page. "
            : string.Empty) +
        $"TattooOS payments are made to Ali Kreku, so on your bank statement this payment appears as {BankStatementName}. " +
        "This email confirms your payment. It isn't a tax invoice.",
        BillingUrl, "Open Billing");

    /// <summary>W1 S4b (Terms §8(f)-(g)): the refund TattooOS owes after a card plan was cancelled, repeated in this email.
    /// No bank details are asked for here or stored in the app: support contacts the owner (§0.3 item 1).</summary>
    public static string RefundOwedSubject(string amount) => $"Your refund of {amount}";

    /// <param name="forUpgrade">W1 S4c: owed for the unused part of the previous plan after an upgrade.</param>
    public static string RefundOwedBody(string studioName, string amount, bool forUpgrade = false) => Wrap(
        $"Refund of {Encode(amount)} owed",
        studioName,
        (forUpgrade
            ? $"You moved to a higher plan, and we owe you a refund of {Encode(amount)} for the unused part of your " +
              "previous plan. We pay it by bank transfer, to an account in your studio's own name, within 14 days of the " +
              "change. "
            : $"Your card plan was cancelled, and we owe you a refund of {Encode(amount)}. We pay it by bank transfer, to " +
              "an account in your studio's own name, within 14 days of the cancellation. ") +
        "Our support team will contact you for the account to send it to. Please don't send bank details by email " +
        "before we contact you.",
        BillingUrl, "Open Billing");

    /// <summary>S4-auto: an upgrade was charged to the saved card. No POK page was shown, so this is the owner's record
    /// of the charge: the plan, the amount and the day.</summary>
    public static string SavedCardChargedSubject(string newPlan) => $"Your plan is now {newPlan}";

    /// <param name="chargedOn">The day of the charge, already a date in the studio's time zone (<see cref="FormatDateIn"/>).</param>
    public static string SavedCardChargedBody(string studioName, string newPlan, string amount, string chargedOn) => Wrap(
        $"Your plan is now {Encode(newPlan)}",
        studioName,
        $"You changed your plan on the Billing page. On {Encode(chargedOn)} we charged {Encode(amount)} to the card " +
        $"saved for your previous plan, and {Encode(newPlan)} started at once. Your previous plan has stopped. If a " +
        "refund is owed for its unused part, a separate email says how much.",
        BillingUrl, "Open Billing");

    // ── S4-auto: a plan paid with the saved card at the period end ──────────────────────────────────────────

    /// <summary>The change was scheduled: the amount and the date, before anything is charged.</summary>
    public static string ScheduledChargeSubject(string newPlan, DateTime endsOn, PokChargeNotice notice) =>
        notice.Kind == PokPeriodEndChargeKind.StepUp
            ? $"Your {newPlan} plan moves to the standard price on {FormatDate(endsOn)}"
            : PlanChangeScheduledSubject(newPlan, endsOn);

    public static string ScheduledChargeBody(
        string studioName, string currentPlan, string newPlan, DateTime endsOn, PokChargeNotice notice)
    {
        string amount = Encode(MoneyText.Format(notice.Amount, notice.Currency));
        string day = FormatDate(endsOn);
        string plan = Encode(newPlan);
        const string stop = "You can stop the automatic charge on the Billing page before that date. If you stop it, your " +
            "studio moves to the Free plan and Billing asks you to confirm the plan with your card. If the card can't be " +
            "charged, you keep your current plan while we try again for up to a week. Your data stays.";
        string paragraph = (notice.Kind, notice.Automatic) switch
        {
            (PokPeriodEndChargeKind.StepUp, true) =>
                $"The launch offer has ended. Your plan at the offer price ends on {day}, and you keep everything on it " +
                $"until then. On that date we charge the standard price of {amount} to the card saved for your plan, and " +
                $"{plan} continues. {stop}",
            (PokPeriodEndChargeKind.StepUp, false) =>
                $"The launch offer has ended. Your plan at the offer price ends on {day}, and you keep everything on it " +
                "until then. POK can't move a card plan to another price, so on that date your studio moves to the Free " +
                $"plan and Billing asks you to confirm {plan} at the standard price of {amount} with your card. Your data stays.",
            _ =>
                $"Your {Encode(currentPlan)} plan won't renew: it ends on {day}, and you keep everything on it until then. " +
                $"On that date we charge {amount} to the card saved for your current plan, and {plan} starts. {stop}",
        };
        return Wrap(
            notice.Kind == PokPeriodEndChargeKind.StepUp
                ? $"Your {plan} plan moves to the standard price on {day}"
                : $"Your plan changes to {plan} on {day}",
            studioName, paragraph, BillingUrl, "Open Billing");
    }

    public static string ScheduledChargeReminderSubject(string newPlan, DateTime endsOn, bool tomorrow) =>
        tomorrow
            ? $"Tomorrow, {FormatDate(endsOn)}: we charge your saved card for {newPlan}"
            : $"In a week, {FormatDate(endsOn)}: we charge your saved card for {newPlan}";

    /// <param name="amount">Already formatted with its currency (<see cref="MoneyText.Format"/>).</param>
    public static string ScheduledChargeReminderBody(string studioName, string newPlan, DateTime endsOn, string amount) => Wrap(
        $"We charge your saved card on {FormatDate(endsOn)}",
        studioName,
        $"Your current plan ends on {FormatDate(endsOn)}. On that date we charge {Encode(amount)} to your saved card, " +
        $"and {Encode(newPlan)} starts. You can stop the automatic charge on the Billing page before that date. If you " +
        "stop it, your studio moves to the Free plan until you confirm the plan with your card. If the card can't be " +
        "charged, you keep your current plan while we try again for up to a week. Your data stays.",
        BillingUrl, "Open Billing");

    public static string PeriodEndChargedSubject(string newPlan) => $"We charged your saved card for {newPlan}";

    /// <param name="chargedOn">The day of the charge, already a date in the studio's time zone (<see cref="FormatDateIn"/>).</param>
    public static string PeriodEndChargedBody(string studioName, string newPlan, string amount, string chargedOn) => Wrap(
        $"Your {Encode(newPlan)} plan is active",
        studioName,
        $"As scheduled, on {Encode(chargedOn)} we charged {Encode(amount)} to your saved card. Your {Encode(newPlan)} " +
        "plan is active.",
        BillingUrl, "Open Billing");

    public static string PeriodEndChargeFailedSubject(string newPlan) => $"Confirm your {newPlan} plan with your card";

    /// <param name="outcome">The row's outcome code: why the card was not charged (never a POK message).</param>
    public static string PeriodEndChargeFailedBody(string studioName, string newPlan, string amount, string? outcome) => Wrap(
        $"Confirm your {Encode(newPlan)} plan with your card",
        studioName,
        (outcome switch
        {
            "PriceChanged" or "OfferEnded" =>
                $"We did not charge your saved card for {Encode(newPlan)}, because its price has changed since you confirmed it. ",
            "Overdue" =>
                $"We did not charge your saved card for {Encode(newPlan)}, because the charge could not run on the day your previous plan ended. ",
            "RetriesFailed" =>
                $"We tried to charge {Encode(amount)} to your saved card for {Encode(newPlan)} several times over a week, and the card was not charged. ",
            _ => $"We tried to charge {Encode(amount)} to your saved card for {Encode(newPlan)}, and the card was not charged. ",
        }) +
        "Your previous plan has ended, so your studio is on the Free plan for now. Confirm " +
        $"{Encode(newPlan)} with your card on Billing to start it. Your data stays.",
        BillingUrl, "Confirm with your card");

    /// <summary>#596 (b): a period-end charge failed and the studio keeps its plan until <paramref name="keptUntil"/>.
    /// Sent when the retries begin and after each one that fails. Same subject as the failure email.</summary>
    /// <param name="outcome">The row's outcome code: why the card was not charged (never a POK message).</param>
    /// <param name="nextTry">The day the card is tried again, a date in the studio's time zone; null when it is not tried
    /// again (the price changed: only the owner can confirm it).</param>
    /// <param name="keptUntil">The last day of the kept plan, a date in the studio's time zone.</param>
    public static string PeriodEndChargeRetryBody(
        string studioName, string newPlan, string amount, string? outcome, string? nextTry, string keptUntil) => Wrap(
        $"Confirm your {Encode(newPlan)} plan with your card",
        studioName,
        (outcome switch
        {
            "PriceChanged" or "OfferEnded" =>
                $"We did not charge your saved card for {Encode(newPlan)}, because its price has changed since you confirmed it. ",
            _ => $"We tried to charge {Encode(amount)} to your saved card for {Encode(newPlan)}, and the card was not charged. ",
        }) +
        $"You keep your current plan until {Encode(keptUntil)}. " +
        (nextTry is null ? string.Empty : $"We try your card again on {Encode(nextTry)}. ") +
        $"You can also confirm {Encode(newPlan)} with your card on Billing now. If it isn't paid by " +
        $"{Encode(keptUntil)}, your studio moves to the Free plan. Your data stays.",
        BillingUrl, "Confirm with your card");

    // ── S5b: the step-up after the launch offer ─────────────────────────────────────────────────────────────

    // RUN16: counsel's signed 3.2 (16 Dec 2026), verbatim (claude-shared/legal/lawyer-pack-terms-update-2026-12-16-signed.md).
    // It says the card is charged and nothing needs doing, so it is sent only when the saved-card charge applies
    // (RunLaunchOfferStepUpHandler checks). {date} is the renewal the move applies to, a day in Europe/Tirane.
    public const string LaunchOfferStepUpNoticeSubjectText = "Your TattooOS price changes on {date}";

    public const string LaunchOfferStepUpNoticeText =
        "Your launch-offer price for {plan}, {offer price} a {period}, ends. From your renewal on {date} the price is " +
        "{standard price} a {period}, charged to the card you use now. You don’t need to do anything to keep your plan. " +
        "To change plan or cancel before then, go to Settings → Billing; nothing is charged if you cancel before {date}. " +
        "This follows clause 6 of our Platform Terms.";

    /// <param name="renewalDay">The renewal the move applies to, already a date in Europe/Tirane (<see cref="FormatDateIn"/>).</param>
    public static string LaunchOfferStepUpNoticeSubject(string renewalDay) =>
        LaunchOfferStepUpNoticeSubjectText.Replace("{date}", renewalDay, StringComparison.Ordinal);

    /// <param name="plan">The tier's name ("Solo").</param>
    /// <param name="renewalDay">The renewal the move applies to, already a date in Europe/Tirane (<see cref="FormatDateIn"/>).</param>
    public static string LaunchOfferStepUpNoticeBody(
        string studioName, string plan, string offerAmount, string standardAmount, BillingInterval interval, string renewalDay) => Wrap(
        Encode(LaunchOfferStepUpNoticeSubject(renewalDay)),
        studioName,
        LaunchOfferStepUpNoticeText
            .Replace("{plan}", Encode(plan), StringComparison.Ordinal)
            .Replace("{offer price}", Encode(offerAmount), StringComparison.Ordinal)
            .Replace("{standard price}", Encode(standardAmount), StringComparison.Ordinal)
            .Replace("{period}", interval == BillingInterval.Yearly ? "year" : "month", StringComparison.Ordinal)
            .Replace("{date}", Encode(renewalDay), StringComparison.Ordinal),
        BillingUrl, "Open Billing");

    /// <summary>W1 S4c (S4-4): "Studio (monthly)", the plan a scheduled change moves to.</summary>
    public static string PlanLabel(string planName, BillingInterval interval) =>
        $"{planName} ({(interval == BillingInterval.Yearly ? "yearly" : "monthly")})";

    /// <summary>W1 S4c: a downgrade (or yearly → monthly) was scheduled for the period end.</summary>
    public static string PlanChangeScheduledSubject(string newPlan, DateTime endsOn) =>
        $"Your plan changes to {newPlan} on {FormatDate(endsOn)}";

    public static string PlanChangeScheduledBody(string studioName, string currentPlan, string newPlan, DateTime endsOn) => Wrap(
        $"Your plan changes to {Encode(newPlan)} on {FormatDate(endsOn)}",
        studioName,
        $"Your {Encode(currentPlan)} plan won't renew: it ends on {FormatDate(endsOn)}, and you keep everything on it " +
        $"until then. POK can't move a card plan to another price, so on that date your studio moves to the Free plan " +
        $"and Billing asks you to confirm {Encode(newPlan)} with your card. Your data stays. This can't be undone " +
        "before that date.",
        BillingUrl, "Open Billing");

    /// <summary>W1 S4c: reminders before a scheduled change; the date keeps each subject unique, so one is sent per change.</summary>
    public static string PlanChangeReminderSubject(string newPlan, DateTime endsOn, bool tomorrow) =>
        tomorrow
            ? $"Tomorrow, {FormatDate(endsOn)}: confirm your {newPlan} plan"
            : $"In a week, {FormatDate(endsOn)}: your plan changes to {newPlan}";

    public static string PlanChangeReminderBody(string studioName, string currentPlan, string newPlan, DateTime endsOn) => Wrap(
        $"Your plan changes to {Encode(newPlan)} on {FormatDate(endsOn)}",
        studioName,
        $"Your {Encode(currentPlan)} plan ends on {FormatDate(endsOn)}. Then your studio moves to the Free plan until " +
        $"you confirm {Encode(newPlan)} with your card on Billing: it takes a minute, and your data stays.",
        BillingUrl, "Open Billing");

    /// <summary>W1 S4c: the scheduled change's day: the current plan has ended, and the new one waits for a card.</summary>
    public static string PlanReadySubject(string newPlan) => $"Your {newPlan} plan is ready: confirm with your card";

    public static string PlanReadyBody(string studioName, string newPlan) => Wrap(
        $"Your {Encode(newPlan)} plan is ready",
        studioName,
        $"Your previous plan has ended, so your studio is on the Free plan for now. Confirm {Encode(newPlan)} with your " +
        "card on Billing to start it. Your data stays.",
        BillingUrl, "Confirm with your card");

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

    /// <summary>The layout of every billing email to an owner. The heading and the paragraph are HTML already.</summary>
    internal static string Wrap(string heading, string studioName, string paragraph, string url, string button) =>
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
