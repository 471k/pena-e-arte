using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Money;

namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

/// <summary>
/// The "payment received" email (Phi, 11 Dec 2026): one per card charge, first payment and every renewal.
/// <para>Call it straight after <see cref="PokChargeRecorder.RecordAsync"/> answered
/// <see cref="PokChargeOutcome.Recorded"/>, before anything that can fail: POK's charge id is unique, so that answer comes
/// once per charge, and a repeated event or a retried job can't send a second email. Never throws (a cancelled job aside):
/// a payment is never left unprocessed because its email failed.</para>
/// </summary>
public static class PokPaymentReceivedEmail
{
    public const string Kind = "payment-received";
    private const string ActiveStatus = "active";

    /// <param name="paysTheCurrentPlan">False for a late charge on a subscription the studio has moved on from: the
    /// email then confirms the money and says nothing about what its plan does next.</param>
    public static async Task SendAsync(
        IAppDbContext db, INotificationService notifications, Guid studioId, PokSubscriptionEvent stored, PokEventBody body,
        PokSubscriptionInfo pokSubscription, bool paysTheCurrentPlan, DateTime now, ILogger logger, CancellationToken ct)
    {
        if (body.Charge?.Amount is not { } paid || paid <= 0m)
            return;

        try
        {
            Studio? studio = await db.Studios.AsNoTracking().FirstOrDefaultAsync(s => s.Id == studioId, ct);
            PokSubscriptionPlan? plan = await db.PokSubscriptionPlans.AsNoTracking()
                .FirstOrDefaultAsync(p => p.PokPlanId == stored.PokPlanId, ct);
            string? currency = body.Charge.CurrencyCode ?? plan?.Currency;
            if (studio is null || string.IsNullOrWhiteSpace(currency))
            {
                logger.LogWarning("POK payment email for studio {StudioId} skipped: no studio or no currency", studioId);
                return;
            }

            string amount = MoneyText.Format(paid, currency);
            string? planLabel = plan is not null && PokPlanCatalog.TierName(plan.PlanId) is { } tier
                ? PokBillingEmails.PlanLabel(tier, plan.BillingInterval)
                : null;
            string? periodEnd = paysTheCurrentPlan && pokSubscription.Status == ActiveStatus && pokSubscription.CurrentPeriodEnd is { } end
                ? PokBillingEmails.FormatDateIn(end, studio.Timezone)
                : null;

            await PokBillingEmails.SendAsync(db, notifications, studio,
                PokBillingEmails.PaymentReceivedSubject(amount, planLabel),
                PokBillingEmails.PaymentReceivedBody(studio.Name, amount, planLabel,
                    PokBillingEmails.FormatDateIn(stored.EventCreatedAt, studio.Timezone),
                    renewsOn: pokSubscription.CancelAtPeriodEnd ? null : periodEnd,
                    endsOn: pokSubscription.CancelAtPeriodEnd ? periodEnd : null),
                now, logger, Kind, ct);
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning("POK payment email for studio {StudioId}: not sent or not recorded ({ErrorType})",
                studioId, ex.GetType().Name);
        }
    }
}
