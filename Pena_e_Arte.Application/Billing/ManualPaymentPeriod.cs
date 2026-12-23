using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Application.Billing;

/// <summary>
/// CASH-PLANS (23 Dec 2026): which month a payment recorded by hand (cash or bank transfer) pays for. In one place: the
/// activation uses it, and "Invoices to issue" names the same month on the invoice.
/// <para>The next month of the plan the studio is already on starts where the last one ended, whether the payment came
/// early or a few days late: no day lost, no day given away. Only when that month would be over already does it start
/// with the payment. Everything else (another plan, from Free, from a trial, after an end) starts with the payment.</para>
/// <para>The admin's form shows the same dates before anything is saved (<c>manualPaymentPeriod.ts</c>). Both are tested
/// against <c>tests/Shared/manual-payment-periods.json</c>.</para>
/// </summary>
public static class ManualPaymentPeriod
{
    /// <summary>The month paid for. <paramref name="IsRenewal"/>: the next month of the same plan.</summary>
    public readonly record struct Month(bool IsRenewal, DateTime Start, DateTime End);

    /// <param name="current">The studio's subscription before the payment; null when it has none.</param>
    /// <param name="billedBy">Who bills it now (<see cref="PokSubscriptionStates.BilledBy"/>).</param>
    public static Month For(Subscription? current, string? billedBy, Guid planId, bool isPaidPlan, DateTime paidAt) =>
        current is { Status: SubscriptionStatus.Active } && billedBy == PokSubscriptionStates.PaidByHand
        && isPaidPlan && current.PlanId == planId
            ? Next(current.CurrentPeriodEnd, paidAt)
            : StartingNow(paidAt);

    /// <summary>The month after one that ended (or ends) at <paramref name="previousEnd"/>.</summary>
    private static Month Next(DateTime previousEnd, DateTime paidAt)
    {
        DateTime end = previousEnd.AddMonths(1);
        return end > paidAt ? new Month(true, previousEnd, end) : StartingNow(paidAt) with { IsRenewal = true };
    }

    private static Month StartingNow(DateTime paidAt) => new(false, paidAt, paidAt.AddMonths(1));

    /// <summary>
    /// When the month of each recorded payment starts, by ledger row id, read back from the ledger: a renewal is a manual
    /// row that follows another one on the same plan and the same subscription, with the studio still paying. The ledger
    /// has no column for the month, and needs none: a cash plan's period end changes only when a payment is recorded.
    /// A row that follows anything else starts with its own payment.
    /// </summary>
    public static Dictionary<Guid, DateTime> StartsOf(IEnumerable<SubscriptionRevenueEvent> ledger, string manualSource)
    {
        Dictionary<Guid, DateTime> starts = [];
        foreach (IGrouping<Guid, SubscriptionRevenueEvent> subscription in ledger.GroupBy(e => e.SubscriptionId))
        {
            (Guid? PlanId, DateTime End)? last = null;
            foreach (SubscriptionRevenueEvent row in subscription.OrderBy(e => e.OccurredAt).ThenBy(e => e.CreatedAt))
            {
                if (row.Source != manualSource || row.MrrAfter <= 0m)
                {
                    last = null;
                    continue;
                }

                Month month = last is { } before && row.MrrBefore > 0m && before.PlanId == row.PlanId
                    ? Next(before.End, row.OccurredAt)
                    : StartingNow(row.OccurredAt);
                starts[row.Id] = month.Start;
                last = (row.PlanId, month.End);
            }
        }

        return starts;
    }
}
