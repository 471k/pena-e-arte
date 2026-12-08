using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;

namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

public enum PokPlanChangeKind
{
    /// <summary>A higher plan, or monthly → yearly on the same plan: now (D15).</summary>
    Upgrade,

    /// <summary>A lower plan, or yearly → monthly: at the period end (S4-4).</summary>
    Downgrade,
}

/// <summary>W1 S4c: the refund owed for the unused part of the current charge when the owner upgrades.</summary>
public sealed record PokUpgradeRefund(
    SubscriptionInvoicePayment Charge, decimal Amount, RefundRule Rule, int MonthsUsed, decimal MonthlyReferencePrice,
    int? UnusedDays, int? DaysInPeriod);

/// <summary>W1 S4c: a plan change worked out for one target plan; the GET returns <see cref="Response"/>, the POST rebuilds
/// it and compares (<see cref="PokPlanChanges.Matches"/>).</summary>
public sealed record PokPlanChangeQuote(
    PokPlanChangeKind Kind, PokPlanChangeQuoteResponse Response, PokSubscriptionPlan PlanRow, PokUpgradeRefund? Refund);

/// <summary>
/// W1 S4c (D15, S4-4): the rules for changing a card plan paid through POK, shared by the quote, the change command and
/// the tests. POK has no plan-change endpoint (Part 15 S18), so an upgrade is a new POK subscription paid in full, and a
/// downgrade is a cancel at the period end followed by a new checkout. Tiers rank Solo &lt; Studio &lt; Studio Plus.
/// </summary>
public static class PokPlanChanges
{
    public const string AlreadyOnPlan = "Your studio is already on this plan.";
    public const string NotOnPok = "Changing plan here is for card plans paid through POK.";
    public const string NeedsActivePlan =
        "Your plan can be changed once the failed payment is paid. Update your card or retry the payment first.";
    public const string QuoteChanged =
        "What changing plan does has changed since you looked, so nothing was changed. Check the new figures and confirm again.";

    /// <summary>The refund for the current plan couldn't be worked out (a charge missing its period or its monthly price):
    /// refused rather than guessed.</summary>
    public const string RefundCannotBeWorkedOut =
        "We couldn't work out the refund for your current plan, so nothing was changed. Write to support and we'll " +
        "change it for you.";

    public static string AlreadyEnding(DateTime endsOn) =>
        $"Your plan already ends on {endsOn:d MMM yyyy}, and POK can't change that before it does. You can choose a plan again from that date.";

    /// <summary>1 Solo, 2 Studio, 3 Studio Plus; 0 for any other plan.</summary>
    public static int Rank(Guid planId) =>
        planId == PokPlanCatalog.SoloPlanId ? 1
        : planId == PokPlanCatalog.StudioPlanId ? 2
        : planId == PokPlanCatalog.StudioPlusPlanId ? 3
        : 0;

    /// <summary>Upgrade or downgrade; null when nothing would change. Yearly → monthly always waits for the end of the paid
    /// year (S4-4), even to a higher plan; a higher plan otherwise is an upgrade, a lower one a downgrade; on the same plan,
    /// monthly → yearly is an upgrade.</summary>
    public static PokPlanChangeKind? Classify(
        Guid currentPlanId, BillingInterval currentInterval, Guid targetPlanId, BillingInterval targetInterval)
    {
        if (currentPlanId == targetPlanId && currentInterval == targetInterval)
            return null;
        if (currentInterval == BillingInterval.Yearly && targetInterval == BillingInterval.Monthly)
            return PokPlanChangeKind.Downgrade;
        int current = Rank(currentPlanId);
        int target = Rank(targetPlanId);
        if (target != current)
            return target > current ? PokPlanChangeKind.Upgrade : PokPlanChangeKind.Downgrade;
        return PokPlanChangeKind.Upgrade; // same plan, monthly → yearly
    }

    /// <summary>
    /// The refund owed for the unused part of <paramref name="charge"/> at <paramref name="now"/>. Monthly (H-new-2,
    /// Desktop's reading, flagged): amount paid × unused whole days ÷ days in the period, rounded down to the currency's
    /// smallest unit. The period runs from the charge's start (else one month before the period end) to the row's period
    /// end. Yearly: the yearly formula, unchanged (<see cref="CancellationQuotes.PokYearlyQuote"/>). Null when it can't be
    /// worked out (no charge, or a yearly charge missing its inputs).
    /// </summary>
    public static PokUpgradeRefund? UpgradeRefund(Subscription subscription, SubscriptionInvoicePayment? charge, DateTime now)
    {
        if (charge is null)
            return null;

        if (subscription.BillingInterval == BillingInterval.Yearly)
        {
            return CancellationQuotes.PokYearlyQuote(charge, now) is { } yearly
                ? new PokUpgradeRefund(charge, yearly.RefundAmount, RefundRule.YearlyFormula, yearly.MonthsUsed,
                    yearly.MonthlyReferencePrice, null, null)
                : null;
        }

        DateTime end = subscription.CurrentPeriodEnd;
        DateTime start = charge.PeriodStart ?? end.AddMonths(-1);
        int daysInPeriod = (int)Math.Round((end - start).TotalDays, MidpointRounding.AwayFromZero);
        if (daysInPeriod < 1)
            return null;
        int unusedDays = Math.Clamp((int)Math.Floor((end - now).TotalDays), 0, daysInPeriod);
        decimal amount = PokCurrencies.RoundDown(charge.AmountPaid * unusedDays / daysInPeriod, charge.Currency);
        return new PokUpgradeRefund(charge, amount, RefundRule.UpgradeUnusedDays, 0, 0m, unusedDays, daysInPeriod);
    }

    /// <summary>
    /// The POK plan row a checkout for this plan sells right now (shared with <see cref="CreatePokSubscriptionCheckoutHandler"/>):
    /// the launch-offer row while the offer is open and one exists, else the standard row; never an offer row for a
    /// missing standard one; never a founding row. The oldest row wins if a duplicate exists. Null when none.
    /// </summary>
    public static async Task<PokSubscriptionPlan?> SellableRowAsync(
        IAppDbContext db, string merchant, Guid planId, BillingInterval interval, string currency, bool offerOpen,
        CancellationToken ct)
    {
        List<PokSubscriptionPlan> candidates = await db.PokSubscriptionPlans.AsNoTracking()
            .Where(p => p.PokMerchantId == merchant && p.PlanId == planId && p.BillingInterval == interval
                && p.Currency == currency && !p.IsFounding && p.IsActive)
            .OrderBy(p => p.CreatedAt)
            .ToListAsync(ct);
        PokSubscriptionPlan? offerPlan = offerOpen ? candidates.FirstOrDefault(p => p.IsLaunchOffer) : null;
        return offerPlan ?? candidates.FirstOrDefault(p => !p.IsLaunchOffer);
    }

    /// <summary>
    /// Works out the change for a studio billed on POK (<paramref name="subscription"/> Active, not ending). Refuses with
    /// the message the owner sees: the same plan, a plan not sold on the active merchant, or (upgrade) a refund that
    /// can't be worked out.
    /// </summary>
    public static async Task<PokPlanChangeQuote> BuildAsync(
        IAppDbContext db, Subscription subscription, string merchant, string currency, Guid targetPlanId,
        BillingInterval targetInterval, bool offerOpen, DateTime now, CancellationToken ct)
    {
        PokPlanChangeKind kind = (subscription.PlanId is { } currentPlanId
                ? Classify(currentPlanId, subscription.BillingInterval, targetPlanId, targetInterval)
                : PokPlanChangeKind.Upgrade)
            ?? throw new BusinessRuleViolationException(AlreadyOnPlan);

        if (!PokPlanCatalog.All.Any(d => d.PlanId == targetPlanId))
            throw new BusinessRuleViolationException("This plan can't be bought by card.");

        PokSubscriptionPlan row = await SellableRowAsync(db, merchant, targetPlanId, targetInterval, currency, offerOpen, ct)
            ?? throw new BusinessRuleViolationException("This plan isn't available yet. Please try again later or contact us.");
        string planName = PokPlanCatalog.TierName(targetPlanId) ?? "plan";

        if (kind == PokPlanChangeKind.Downgrade)
        {
            return new PokPlanChangeQuote(kind, new PokPlanChangeQuoteResponse(
                kind.ToString(), targetPlanId, planName, targetInterval.ToString(), row.Amount, row.Currency,
                row.IsLaunchOffer, subscription.CurrentPeriodEnd, 0m, null, null, null, null, null), row, null);
        }

        SubscriptionInvoicePayment? charge = await CancellationQuotes.LatestPokChargeAsync(db, subscription.Id, ct);
        PokUpgradeRefund refund = UpgradeRefund(subscription, charge, now)
            ?? throw new ConflictException(RefundCannotBeWorkedOut);

        return new PokPlanChangeQuote(kind, new PokPlanChangeQuoteResponse(
            kind.ToString(), targetPlanId, planName, targetInterval.ToString(), row.Amount, row.Currency,
            row.IsLaunchOffer, now, refund.Amount, refund.Rule.ToString(), refund.Charge.Id, refund.UnusedDays,
            refund.DaysInPeriod, refund.Rule == RefundRule.YearlyFormula ? refund.MonthsUsed : null), row, refund);
    }

    /// <summary>The owner's confirmation equals the quote rebuilt now: kind, price, refund and charge; for a downgrade the
    /// date too (an upgrade's date is "now").</summary>
    public static bool Matches(PokPlanChangeQuote quote, Contracts.Requests.ChangePokPlanRequest confirmed) =>
        string.Equals(quote.Kind.ToString(), confirmed.Kind, StringComparison.OrdinalIgnoreCase)
        && quote.Response.NewPrice == confirmed.NewPrice
        && quote.Response.RefundAmount == confirmed.RefundAmount
        && quote.Response.RefundChargeId == confirmed.RefundChargeId
        && (quote.Kind == PokPlanChangeKind.Upgrade
            || Math.Abs((quote.Response.EffectiveAt - confirmed.EffectiveAt.ToUniversalTime()).TotalSeconds) < 1);
}
