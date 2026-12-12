using System.Globalization;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Platform.Revenue;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Money;
using Pena_e_Arte.Contracts.Responses;

namespace Pena_e_Arte.Application.Platform.Queries;

public record GetPlatformStatsQuery : IRequest<PlatformStatsResponse>;

public class GetPlatformStatsHandler(
    IAppDbContext db, IExchangeRateProvider rates, ILogger<GetPlatformStatsHandler> logger)
    : IRequestHandler<GetPlatformStatsQuery, PlatformStatsResponse>
{
    public async Task<PlatformStatsResponse> Handle(GetPlatformStatsQuery query, CancellationToken ct)
    {
        DateTime now = DateTime.UtcNow;
        DateTime monthStart = new(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        DateTime lastMonth = monthStart.AddMonths(-1);

        // Status counts, not revenue — a broader read than MrrInputLoader's (it also needs
        // studios that have never had a Subscription row, e.g. legacy/edge-case data). Loaded
        // once here and handed to MrrInputLoader below (it needs the identical Include chain)
        // so the admin dashboard doesn't run two near-duplicate studios queries per load.
        // IgnoreQueryFilters approved: usage #4 — platform KPI aggregate, AdminOnly. See architecture.md.
        List<Studio> studios = await db.Studios
            .IgnoreQueryFilters()
            .Include(s => s.Subscription)
                .ThenInclude(sub => sub!.Plan)
                    .ThenInclude(plan => plan!.Prices)
            .ToListAsync(ct);

        // Suspended = manually deactivated by admin (IsActive = false). These studios are still
        // in the DB but invisible on the platform. They are NOT included in any subscription bucket.
        int suspendedStudios = studios.Count(s => !s.IsActive);

        // All subsequent counts operate only on active studios (IsActive = true).
        List<Studio> active = studios.Where(s => s.IsActive).ToList();

        int totalStudios = studios.Count;
        int activeSubscriptions = active.Count(s => s.Subscription?.Status == SubscriptionStatus.Active);
        // Counts what access lets in, no more (28 Nov, run 2 item K). SubscriptionAccessService reads only the
        // Subscription row, and TenantMiddleware answers 402 on every request when it is missing (data corruption),
        // whatever Studio.TrialExpiresAt says. Such a studio used to be counted here as trialing, so the dashboard
        // reported a studio the platform refuses as a healthy trial. It now falls in no status bucket (it is still
        // in TotalStudios), the same as before for any studio whose row is missing.
        int trialStudios = active.Count(s => s.Subscription?.Status == SubscriptionStatus.Trialing);
        int gracePeriodStudios = active.Count(s => s.Subscription?.Status == SubscriptionStatus.GracePeriod);
        int pastDueStudios = active.Count(s => s.Subscription?.Status == SubscriptionStatus.PastDue);
        int cancelledStudios = active.Count(s => s.Subscription?.Status == SubscriptionStatus.Cancelled);

        List<SubscriptionRevenueInput> inputs = await MrrInputLoader.LoadAsync(db, ct, studios);

        decimal mrr = MrrRules.MrrAt(inputs, now, now);
        decimal lastMonthMrr = MrrRules.MrrAt(inputs, MrrRules.EndOfMonth(lastMonth), now);
        double? mrrGrowthPercent = (double?)DisplayNumbers.PercentChange(mrr, lastMonthMrr);

        decimal atRiskMrr = MrrRules.AtRiskMrr(inputs);
        decimal scheduledChurnMrr = MrrRules.ScheduledChurnMrr(inputs);
        decimal pausedMrr = MrrRules.PausedMrr(inputs);
        int payingStudios = MrrRules.PayingStudios(inputs);

        // B9: subscriptions billed in lek, by the same rules, in lek. Never added to the euro figures above.
        decimal lekMrr = MrrRules.MrrAt(inputs, now, now, MrrCurrency.Lek);
        decimal lekLastMonthMrr = MrrRules.MrrAt(inputs, MrrRules.EndOfMonth(lastMonth), now, MrrCurrency.Lek);
        int lekPayingStudios = MrrRules.PayingStudios(inputs, MrrCurrency.Lek);
        LekRevenueResponse lek = new(
            lekMrr,
            (double?)DisplayNumbers.PercentChange(lekMrr, lekLastMonthMrr),
            lekPayingStudios,
            MrrRules.AtRiskMrr(inputs, MrrCurrency.Lek),
            MrrRules.ScheduledChurnMrr(inputs, MrrCurrency.Lek),
            MrrRules.PausedMrr(inputs, MrrCurrency.Lek));

        // The euro total: lek converted at the newest stored Bank of Albania rate, the one clients of Albanian EUR
        // studios already see lek amounts at. No usable rate, no total (never 0, never a made-up rate). Both months
        // of the growth figure use this one rate, so it shows subscriptions changing and not the rate moving.
        ExchangeRateSnapshot? rate = await rates.GetLatestAsync(
            ReferenceAmount.BaseCurrency, ReferenceAmount.ReferenceCurrency, ct);
        EuroTotalRevenueResponse? euroTotal = null;
        if (rate is not null && MrrEuroTotal.IsUsable(rate))
        {
            decimal totalMrr = MrrEuroTotal.Of(mrr, lekMrr, rate.Rate);
            decimal totalLastMonthMrr = MrrEuroTotal.Of(lastMonthMrr, lekLastMonthMrr, rate.Rate);
            // RUN8 Phase 7: the lek total (the headline) at the same rate; its growth keeps both months at that rate too.
            decimal lekTotalMrr = MrrEuroTotal.LekOf(mrr, lekMrr, rate.Rate);
            decimal lekTotalLastMonthMrr = MrrEuroTotal.LekOf(lastMonthMrr, lekLastMonthMrr, rate.Rate);
            euroTotal = new EuroTotalRevenueResponse(
                totalMrr,
                (double?)DisplayNumbers.PercentChange(totalMrr, totalLastMonthMrr),
                payingStudios + lekPayingStudios,
                rate.Rate,
                rate.RateDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                rate.Source,
                rate.IsStale,
                lekTotalMrr,
                (double?)DisplayNumbers.PercentChange(lekTotalMrr, lekTotalLastMonthMrr));
        }

        int conversionDenominator = activeSubscriptions + trialStudios + gracePeriodStudios;
        // PB7: the exact share, not rounded here. The dashboard turns it into a percentage and rounds that once;
        // rounding to four places first and to one place there could move the shown figure by 0.1.
        double trialConversionRate = conversionDenominator > 0
            ? (double)activeSubscriptions / conversionDenominator
            : 0;

        int newStudiosThisMonth = studios.Count(s => s.CreatedAt >= monthStart);

        int fallbackCount = inputs.Count(i => i.Subscription.BilledUnitAmount is null && i.Subscription.PlanId is not null);
        // Lek is counted since B9, so "excluded" now means a currency that is neither EUR nor ALL.
        int currencyExcludedCount = inputs.Count(i => MrrRules.IsBilledInUncountedCurrency(i.Subscription));
        if (fallbackCount > 0 || currencyExcludedCount > 0)
        {
            logger.LogInformation(
                "MRR computed with {FallbackCount} subscription(s) on the pre-snapshot PlanPrice fallback " +
                "and {CurrencyExcludedCount} excluded for a currency that is neither EUR nor ALL",
                fallbackCount, currencyExcludedCount);
        }

        decimal discountsThisMonth = await db.SubscriptionInvoicePayments
            .Where(p => p.PaidAt >= monthStart)
            .SumAsync(p => p.DiscountAmount, ct);

        // A7 — "Refunds this month". Only Succeeded rows count as an actual cash outflow;
        // Pending/Failed haven't (yet, or ever) actually left the account. For a bank transfer (W1 S4b) Pending means
        // owed, so it stays out too. EUR only: an ALL refund added to euros would be meaningless (B9 left this figure as
        // it was; lek refunds are listed, in lek, on the dashboard's Refunds card).
        decimal refundsThisMonth = await db.SubscriptionRefunds
            .Where(r => r.Status == RefundStatus.Succeeded && r.CreatedAt >= monthStart && r.Currency == "eur")
            .SumAsync(r => r.Amount, ct);

        // W1 S4b: owed, counted separately (never as paid).
        IQueryable<Domain.Entities.SubscriptionRefund> owedRefunds = db.SubscriptionRefunds
            .Where(r => r.Method == RefundMethod.BankTransfer && r.Status == RefundStatus.Pending && r.Amount > 0m);
        int refundsOwedCount = await owedRefunds.CountAsync(ct);
        DateTime? oldestOwedAt = refundsOwedCount > 0 ? await owedRefunds.MinAsync(r => (DateTime?)r.CreatedAt, ct) : null;
        int? refundsOwedOldestDays = oldestOwedAt is { } oldest ? Math.Max(0, (int)(now - oldest).TotalDays) : null;

        return new PlatformStatsResponse(
            totalStudios,
            activeSubscriptions,
            trialStudios,
            gracePeriodStudios,
            pastDueStudios,
            cancelledStudios,
            suspendedStudios,
            mrr,
            mrrGrowthPercent,
            trialConversionRate,
            newStudiosThisMonth,
            payingStudios,
            atRiskMrr,
            scheduledChurnMrr,
            pausedMrr,
            discountsThisMonth,
            refundsThisMonth,
            refundsOwedCount,
            refundsOwedOldestDays,
            lek,
            euroTotal,
            currencyExcludedCount);
    }
}
