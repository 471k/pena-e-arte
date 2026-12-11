using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Platform.Revenue;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Application.Billing;

/// <summary>A cancellation quote and what produced it. <see cref="Yearly"/> and <see cref="Invoice"/> are set
/// only when a refund formula applies and a POK charge could be quoted against.</summary>
public sealed record CancellationQuote(
    CancellationQuoteResponse Response, YearlyRefundQuote? Yearly, SubscriptionInvoicePayment? Invoice);

/// <summary>
/// One place that builds the owner's cancellation quote, shared by GET /billing/subscription/cancel/quote and
/// the cancel command (E05b-2, O07). The command rebuilds the quote at execution and compares it with the one
/// the owner confirmed (<see cref="Matches"/>), so "the number shown is the number refunded" is enforced, not
/// assumed. The refund formula itself stays in <see cref="YearlyRefundCalculator"/>, untouched.
/// </summary>
public static class CancellationQuotes
{
    /// <summary>W5: a paid plan activated by the TattooOS team, settled in cash or by transfer: a billed amount above
    /// zero on a row that isn't billed through POK (the admin's "Cash", PokSubscriptionStates.BilledBy). The Free plan
    /// (billed 0) isn't one. Callers reach this only for rows not billed on POK: POK-billed rows take the POK path of
    /// the owner cancel first, and the cash period-end move selects "no POK id". W9: a row that still carries a Stripe
    /// subscription id (never in production) is read as a cash plan too; there is no Stripe refund formula any more.</summary>
    public static bool IsCashBilledPaidPlan(Subscription subscription) =>
        subscription.BilledUnitAmount is > 0m;

    /// <summary>W1 S4b: the latest succeeded POK charge of the subscription (the refund's invoice), or null.</summary>
    public static Task<SubscriptionInvoicePayment?> LatestPokChargeAsync(
        IAppDbContext db, Guid subscriptionId, CancellationToken ct) =>
        db.SubscriptionInvoicePayments
            .Where(p => p.SubscriptionId == subscriptionId && p.PokChargeId != null)
            .OrderByDescending(p => p.PaidAt)
            .ThenByDescending(p => p.CreatedAt)
            .FirstOrDefaultAsync(ct);

    /// <summary>W1 S4b (S4-2): the yearly formula on a POK charge, unchanged (<see cref="YearlyRefundCalculator"/>; the
    /// monthly price at purchase is the charge's MonthlyReferencePrice, which S5a sets to the offer's monthly price for an
    /// offer plan). Null when an input is missing: a missing reference price is never read as 0, which would refund
    /// the whole year.</summary>
    public static YearlyRefundQuote? PokYearlyQuote(SubscriptionInvoicePayment? charge, DateTime now) =>
        charge is { PeriodStart: not null, MonthlyReferencePrice: not null }
            ? YearlyRefundCalculator.QuoteFor(charge, now)
            : null;

    /// <summary>W1 S4b: a yearly POK card plan ends now, with the formula refund owed (bank transfer). Null when the refund
    /// can't be worked out (<see cref="PokYearlyQuote"/>); the caller refuses.</summary>
    public static CancellationQuote? BuildPokYearly(SubscriptionInvoicePayment? charge, DateTime now) =>
        PokYearlyQuote(charge, now) is { } yearly && charge is not null
            ? new CancellationQuote(
                new CancellationQuoteResponse(
                    "Yearly", yearly.RefundAmount, yearly.MonthsUsed, now, yearly.AmountPaid,
                    yearly.MonthlyReferencePrice, charge.Id),
                yearly,
                charge)
            : null;

    /// <summary>RUN8 HN4-FIX (D21 + Finance 14 Nov, confirmed 10 Dec): a yearly plan's first payment comes back in full only
    /// within this many days of that payment. After that the §8 yearly formula applies (<see cref="BuildPokYearly"/>).</summary>
    public const int YearlyFirstPaymentRefundDays = 30;

    /// <summary>
    /// W1 S4d (D21, dormant): the studio's first paid period, i.e. its only succeeded POK charge ever, when no first-month
    /// refund was ever recorded for it. Null otherwise (a second charge, an earlier first-month refund, no charge). Studio
    /// wide, so cancelling, resubscribing and cancelling again never qualifies twice; and because the refund points at
    /// that one charge, the unique charge index on subscription_refunds turns a race into "already recorded".
    /// RUN8 HN4-FIX: a <b>yearly</b> plan qualifies only while <paramref name="now"/> is at most
    /// <see cref="YearlyFirstPaymentRefundDays"/> days after that charge's <c>PaidAt</c>; its one charge covers 12 months, so
    /// without the limit a yearly studio cancelling in month 11 would get the whole year back. Monthly is unchanged: its
    /// first period is its window. Both callers (the quote and the cancel) pass the same interval and clock, so they agree.
    /// </summary>
    public static async Task<SubscriptionInvoicePayment?> FirstMonthChargeAsync(
        IAppDbContext db, Guid studioId, BillingInterval interval, DateTime now, CancellationToken ct)
    {
        List<SubscriptionInvoicePayment> charges = await db.SubscriptionInvoicePayments
            .Where(p => p.StudioId == studioId && p.PokChargeId != null && p.AmountPaid > 0m)
            .OrderBy(p => p.PaidAt)
            .Take(2)
            .ToListAsync(ct);
        if (charges.Count != 1)
            return null;
        if (!WithinFirstPaymentWindow(interval, charges[0], now))
            return null;
        bool refundedBefore = await db.SubscriptionRefunds
            .AnyAsync(r => r.StudioId == studioId && r.Rule == RefundRule.FirstMonth, ct);
        return refundedBefore ? null : charges[0];
    }

    /// <summary>RUN8 HN4-FIX: monthly always (its first period is the window); yearly only up to and including
    /// <see cref="YearlyFirstPaymentRefundDays"/> days after the first payment.</summary>
    public static bool WithinFirstPaymentWindow(BillingInterval interval, SubscriptionInvoicePayment firstCharge, DateTime now) =>
        interval != BillingInterval.Yearly || now <= firstCharge.PaidAt.AddDays(YearlyFirstPaymentRefundDays);

    /// <summary>W1 S4d: the first charge in full, monthly or yearly (D21 "first paid month… unconditionally", read as the
    /// first charge, flagged), and the plan ends now. <see cref="CancellationQuoteResponse.Rule"/> = "FirstMonth" tells the
    /// dialog which sentence to show.</summary>
    public static CancellationQuote BuildPokFirstMonth(BillingInterval interval, SubscriptionInvoicePayment charge, DateTime now) =>
        new(new CancellationQuoteResponse(
                interval.ToString(), charge.AmountPaid, null, now, charge.AmountPaid, null, charge.Id,
                nameof(RefundRule.FirstMonth)),
            null,
            charge);

    /// <summary>W1 S4a (S4-1): a monthly POK card plan. No refund; access runs to POK's period end (the stored one, which
    /// every renewal moves forward). Checked by the cancel command with <see cref="Matches"/> like every other quote.</summary>
    public static CancellationQuote BuildPokMonthly(DateTime accessEnd) =>
        new(new CancellationQuoteResponse("Monthly", 0m, null, accessEnd, null, null, null), null, null);

    /// <summary>The quote for a plan that is not billed through POK: never a refund. (W5) A cash/transfer paid plan
    /// keeps access to the end of the paid period (cancel at period end); one whose period has already run out (past
    /// due) ends now. Anything else (the Free plan) ends today, as CancelMySubscriptionHandler does, so the quote
    /// never promises a period end the cancellation won't honour. The interval reads "Monthly" for every such quote,
    /// as it always has for a plan without a refund formula.</summary>
    public static CancellationQuote Build(Subscription subscription, DateTime now)
    {
        DateTime accessEnd = IsCashBilledPaidPlan(subscription) && subscription.CurrentPeriodEnd > now
            ? subscription.CurrentPeriodEnd
            : now;
        return new CancellationQuote(
            new CancellationQuoteResponse("Monthly", 0m, null, accessEnd, null, null, null), null, null);
    }

    /// <summary>
    /// Whether the quote the owner confirmed is still the quote: same interval, same refund, and the same
    /// inputs (amount paid, months used, invoice). The access end date isn't compared: for an immediate
    /// cancellation it is "now", which moves by itself without changing anything the owner agreed to.
    /// </summary>
    public static bool Matches(CancellationQuoteResponse current, CancelMySubscriptionRequest confirmed) =>
        current.BillingInterval == confirmed.BillingInterval
        && current.RefundAmount == confirmed.RefundAmount
        && current.MonthsUsed == confirmed.MonthsUsed
        && current.AmountPaid == confirmed.AmountPaid
        && current.InvoiceId == confirmed.InvoiceId;
}
