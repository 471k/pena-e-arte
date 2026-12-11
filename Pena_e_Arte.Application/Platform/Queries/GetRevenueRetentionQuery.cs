using System.Globalization;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Platform.Revenue;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Money;

namespace Pena_e_Arte.Application.Platform.Queries;

public record GetRevenueRetentionQuery : IRequest<RevenueRetentionResponse>;

/// <summary>
/// GRR/NRR for the last COMPLETED calendar month (a ratio over a half-finished month reads
/// near 100% early on and drifts down, so it is never measured mid-month): start MRR is the
/// ledger's MRR at the last instant of the month before that, and only movements inside the
/// measured month by subscriptions that were already billing at its start count — New and
/// Reactivation are excluded, and so is any expansion/contraction/churn by a subscription that
/// itself only started in that month (it isn't part of the "existing customers" the rate is
/// measured against).
/// <para>MRR2 (11 Dec 2026): one rate over euro and lek customers together, lek converted at the newest stored Bank of
/// Albania rate. The same rate converts the start and the movements, so the rate moving is never read as customers
/// leaving. With lek in the figures and no usable rate there is no percentage (never one worked out with 0 or with a
/// made-up rate), and the response says why.</para>
/// </summary>
public class GetRevenueRetentionHandler(IAppDbContext db, IExchangeRateProvider rates)
    : IRequestHandler<GetRevenueRetentionQuery, RevenueRetentionResponse>
{
    public async Task<RevenueRetentionResponse> Handle(GetRevenueRetentionQuery query, CancellationToken ct)
    {
        List<SubscriptionRevenueEvent> events = await db.SubscriptionRevenueEvents.ToListAsync(ct);

        DateTime now = DateTime.UtcNow;
        DateTime currentMonthStart = new(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        DateTime periodStart = currentMonthStart.AddMonths(-1);
        DateTime startOfPeriod = periodStart.AddTicks(-1);

        decimal startEuro = RevenueLedgerRules.MrrAt(events, startOfPeriod);
        decimal startLek = RevenueLedgerRules.MrrAt(events, startOfPeriod, MrrCurrency.Lek);
        if (startEuro == 0m && startLek == 0m)
            return new RevenueRetentionResponse(null, null, 0m, periodStart);

        HashSet<Guid> cohort = RevenueLedgerRules.BillingSubscriptionsAt(events, startOfPeriod);
        List<SubscriptionRevenueEvent> periodEvents = events
            .Where(e =>
                e.OccurredAt >= periodStart && e.OccurredAt < currentMonthStart
                && cohort.Contains(e.SubscriptionId))
            .ToList();

        // Lek is in the figures when a customer paid in lek at the start, or moved to lek during the month.
        bool hasLek = startLek > 0m || periodEvents.Any(e => e.Currency == MrrRules.LekCurrency);
        ExchangeRateSnapshot? rate = hasLek
            ? await rates.GetLatestAsync(ReferenceAmount.BaseCurrency, ReferenceAmount.ReferenceCurrency, ct)
            : null;
        if (hasLek && !MrrEuroTotal.IsUsable(rate))
            return new RevenueRetentionResponse(null, null, startEuro, periodStart, RateMissing: true);

        // Without lek there is nothing to divide, so the 1 is never applied to an amount.
        decimal lekPerEuro = rate?.Rate ?? 1m;
        decimal startMrr = startEuro + startLek / lekPerEuro;
        MrrMovementTotals periodMovements = RevenueLedgerRules.MovementsInEuro(periodEvents, lekPerEuro);

        // Contraction/Churn are already negative, so adding them subtracts.
        double grr = (double)((startMrr + periodMovements.Contraction + periodMovements.Churn) / startMrr);
        double nrr = (double)((startMrr + periodMovements.Expansion + periodMovements.Contraction + periodMovements.Churn) / startMrr);

        return new RevenueRetentionResponse(
            grr, nrr, Math.Round(startMrr, 2, MidpointRounding.AwayFromZero), periodStart,
            LekRate: rate?.Rate,
            LekRateDate: rate?.RateDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            LekRateIsStale: rate?.IsStale ?? false);
    }
}
