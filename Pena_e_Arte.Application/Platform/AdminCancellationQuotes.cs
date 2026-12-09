using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Application.Billing;
using Pena_e_Arte.Application.Platform.Revenue;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;

namespace Pena_e_Arte.Application.Platform;

/// <summary>What one admin cancellation refunds under one rule. Invoice is null when no refund applies.</summary>
public sealed record AdminCancellationOutcome(
    bool RefundApplies, decimal RefundAmount, int? MonthsUsed, RefundRule Rule, SubscriptionInvoicePayment? Invoice);

/// <summary>
/// The admin cancellation's consequence, built in one place for both the quote the admin reviews and the command that
/// carries it out (slice 8 phase 3, D03), so "the refund shown is the refund issued" is enforced rather than assumed.
/// The owner-side equivalent is <see cref="CancellationQuotes"/>; the two differ because an admin cancel is immediate
/// and can override the formula. The formula itself stays in <see cref="YearlyRefundCalculator"/>.
/// </summary>
public static class AdminCancellationQuotes
{
    public static readonly IReadOnlySet<SubscriptionStatus> Cancellable = new HashSet<SubscriptionStatus>
    {
        SubscriptionStatus.Active,
        SubscriptionStatus.PastDue,
        SubscriptionStatus.Trialing,
        SubscriptionStatus.GracePeriod,
    };

    /// <summary>The override as sent: null (the formula), or the NAME AdminFull / AdminNone in any case. Names only:
    /// Enum.TryParse would also accept "1" or "2" and silently map a number to a refund rule.</summary>
    public static bool TryParseOverride(string? text, out RefundRule? rule)
    {
        rule = null;
        if (text is null) return true;
        if (string.Equals(text, nameof(RefundRule.AdminFull), StringComparison.OrdinalIgnoreCase))
        {
            rule = RefundRule.AdminFull;
            return true;
        }
        if (string.Equals(text, nameof(RefundRule.AdminNone), StringComparison.OrdinalIgnoreCase))
        {
            rule = RefundRule.AdminNone;
            return true;
        }
        return false;
    }

    /// <summary>A subscription that is not billed through POK (a trial, Free, or a plan the team activated after a
    /// cash or transfer payment): there is no charge to refund against, so nothing is refunded and no refund row is
    /// written, whatever the override. W9 (9 Dec 2026): the Stripe yearly-invoice formula that used to live here went
    /// with Stripe billing.</summary>
    public static AdminCancellationOutcome Outcome(RefundRule? overrideRule) =>
        new(false, 0m, null, overrideRule ?? RefundRule.YearlyFormula, null);

    public static AdminCancellationQuoteResponse Build(Subscription subscription)
    {
        AdminCancellationOutcome formula = Outcome(null);
        return new AdminCancellationQuoteResponse(
            subscription.Status.ToString(),
            subscription.Plan?.Name,
            subscription.BillingInterval.ToString(),
            // BilledThroughStripe: always false since W9. Kept for browser tabs on a bundle from before W9.
            false,
            formula.RefundApplies,
            subscription.BilledCurrency,
            formula.RefundAmount,
            0m,
            formula.MonthsUsed,
            null,
            null,
            "None");
    }

    /// <summary>
    /// W1 S4b: a POK card plan, cancelled now on POK; any refund is owed by bank transfer (POK refunds nothing). The
    /// refund is against the latest POK charge (<see cref="CancellationQuotes.LatestPokChargeAsync"/>): AdminFull = that
    /// charge in full, AdminNone = nothing (recorded). The default: yearly = the formula
    /// (<see cref="CancellationQuotes.PokYearlyQuote"/>; a charge it can't be worked out from is refused, never read as a
    /// full refund), monthly = nothing and no refund row. No charge at all: nothing to refund under any rule.
    /// </summary>
    public static AdminCancellationOutcome PokOutcome(
        Subscription subscription, SubscriptionInvoicePayment? charge, RefundRule? overrideRule, DateTime now)
    {
        if (charge is null)
            return new AdminCancellationOutcome(false, 0m, null, overrideRule ?? RefundRule.YearlyFormula, null);

        return overrideRule switch
        {
            RefundRule.AdminFull => new AdminCancellationOutcome(true, charge.AmountPaid, null, RefundRule.AdminFull, charge),
            RefundRule.AdminNone => new AdminCancellationOutcome(true, 0m, null, RefundRule.AdminNone, charge),
            _ when subscription.BillingInterval == BillingInterval.Yearly =>
                CancellationQuotes.PokYearlyQuote(charge, now) is YearlyRefundQuote q
                    ? new AdminCancellationOutcome(true, q.RefundAmount, q.MonthsUsed, RefundRule.YearlyFormula, charge)
                    : throw new ConflictException(PokBilledSubscription.AdminRefundCannotBeWorkedOut),
            _ => new AdminCancellationOutcome(true, 0m, null, RefundRule.YearlyFormula, charge),
        };
    }

    /// <summary>W1 S4b: whether a POK admin cancel writes a refund row: yearly always (the formula, or the override);
    /// monthly only for an override (AdminFull owed, AdminNone recorded).</summary>
    public static bool PokWritesRefund(Subscription subscription, AdminCancellationOutcome outcome, RefundRule? overrideRule) =>
        outcome.Invoice is not null && (subscription.BillingInterval == BillingInterval.Yearly || overrideRule is not null);

    public static AdminCancellationQuoteResponse BuildPok(Subscription subscription, SubscriptionInvoicePayment? charge, DateTime now)
    {
        AdminCancellationOutcome formula = PokOutcome(subscription, charge, null, now);
        return new AdminCancellationQuoteResponse(
            subscription.Status.ToString(),
            subscription.Plan?.Name,
            subscription.BillingInterval.ToString(),
            false,
            formula.RefundApplies,
            charge?.Currency ?? subscription.BilledCurrency,
            formula.RefundAmount,
            charge?.AmountPaid ?? 0m,
            formula.MonthsUsed,
            charge?.AmountPaid,
            charge?.Id,
            "Pok");
    }
}
