using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Platform.Revenue;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Application.Billing;

/// <summary>A cancellation quote and what produced it. <see cref="Yearly"/> and <see cref="Invoice"/> are set
/// only when a refund formula applies and an invoice could be quoted against.</summary>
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
    /// <summary>A3: only a Yearly, Stripe-billed subscription has a refund formula. Monthly card-billed and
    /// cash-billed (always Monthly in this system) are never refunded, by design.</summary>
    public static bool HasRefundFormula(Subscription subscription) =>
        subscription.BillingInterval == BillingInterval.Yearly && subscription.StripeSubscriptionId is not null;

    /// <summary>W5: a paid plan activated by the TattooOS team, settled in cash or by transfer: no Stripe subscription
    /// and a billed amount above zero (the admin's "Cash", PokSubscriptionStates.BilledBy). The Free plan (billed 0)
    /// isn't one. POK-billed rows never reach the owner cancel (409) or the cash period-end move (no POK id).</summary>
    public static bool IsCashBilledPaidPlan(Subscription subscription) =>
        subscription.StripeSubscriptionId is null && subscription.BilledUnitAmount is > 0m;

    /// <summary>The invoice a yearly refund is computed from: the latest paid Stripe one. Null when no formula applies.
    /// POK charge rows (W1 S3, no Stripe invoice) are never quoted here: POK refund quotes are S4's.</summary>
    public static Task<SubscriptionInvoicePayment?> LatestInvoiceAsync(
        IAppDbContext db, Subscription subscription, CancellationToken ct) =>
        HasRefundFormula(subscription)
            ? db.SubscriptionInvoicePayments
                .Where(p => p.SubscriptionId == subscription.Id && p.StripeInvoiceId != null)
                .OrderByDescending(p => p.PaidAt)
                .FirstOrDefaultAsync(ct)
            : Task.FromResult<SubscriptionInvoicePayment?>(null);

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
    /// offer plan). Null when an input is missing: unlike the Stripe path, a missing reference price is never read as 0,
    /// which would refund the whole year.</summary>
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

    /// <summary>
    /// W1 S4d (D21, dormant): the studio's first paid period, i.e. its only succeeded POK charge ever, when no first-month
    /// refund was ever recorded for it. Null otherwise (a second charge, an earlier first-month refund, no charge). Studio
    /// wide, so cancelling, resubscribing and cancelling again never qualifies twice; and because the refund points at
    /// that one charge, the unique charge index on subscription_refunds turns a race into "already recorded".
    /// </summary>
    public static async Task<SubscriptionInvoicePayment?> FirstMonthChargeAsync(
        IAppDbContext db, Guid studioId, CancellationToken ct)
    {
        List<SubscriptionInvoicePayment> charges = await db.SubscriptionInvoicePayments
            .Where(p => p.StudioId == studioId && p.PokChargeId != null && p.AmountPaid > 0m)
            .OrderBy(p => p.PaidAt)
            .Take(2)
            .ToListAsync(ct);
        if (charges.Count != 1)
            return null;
        bool refundedBefore = await db.SubscriptionRefunds
            .AnyAsync(r => r.StudioId == studioId && r.Rule == RefundRule.FirstMonth, ct);
        return refundedBefore ? null : charges[0];
    }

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

    public static CancellationQuote Build(Subscription subscription, SubscriptionInvoicePayment? invoice, DateTime now)
    {
        if (!HasRefundFormula(subscription))
        {
            // Card-billed monthly and (W5) a cash/transfer paid plan keep access to the end of the paid period
            // (cancel at period end); a cash plan whose period has already run out (past due) ends now. Anything
            // else without a Stripe subscription (the Free plan) still ends today, as CancelMySubscriptionHandler
            // does, so the quote never promises a period end the cancellation won't honour.
            DateTime accessEnd = subscription.StripeSubscriptionId is not null ? subscription.CurrentPeriodEnd
                : IsCashBilledPaidPlan(subscription) ? (subscription.CurrentPeriodEnd > now ? subscription.CurrentPeriodEnd : now)
                : now;
            return new CancellationQuote(
                new CancellationQuoteResponse("Monthly", 0m, null, accessEnd, null, null, null), null, null);
        }

        YearlyRefundQuote? yearly = YearlyRefundCalculator.QuoteFor(invoice, now);
        return yearly is null || invoice is null
            ? new CancellationQuote(new CancellationQuoteResponse("Yearly", 0m, null, now, null, null, null), null, null)
            : new CancellationQuote(
                new CancellationQuoteResponse(
                    "Yearly", yearly.RefundAmount, yearly.MonthsUsed, now, yearly.AmountPaid,
                    yearly.MonthlyReferencePrice, invoice.Id),
                yearly,
                invoice);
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
