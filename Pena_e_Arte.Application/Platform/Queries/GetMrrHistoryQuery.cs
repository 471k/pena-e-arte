using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Platform.Revenue;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;

namespace Pena_e_Arte.Application.Platform.Queries;

public record GetMrrHistoryQuery(int Months = 12) : IRequest<List<MrrDataPointResponse>>;

public class GetMrrHistoryHandler(IAppDbContext db, ILogger<GetMrrHistoryHandler> logger)
    : IRequestHandler<GetMrrHistoryQuery, List<MrrDataPointResponse>>
{
    public async Task<List<MrrDataPointResponse>> Handle(GetMrrHistoryQuery query, CancellationToken ct)
    {
        int months = Math.Clamp(query.Months, 1, 24);

        List<SubscriptionRevenueInput> inputs = await MrrInputLoader.LoadAsync(db, ct);

        int fallbackCount = inputs.Count(i => i.Subscription.BilledUnitAmount is null && i.Subscription.PlanId is not null);
        // Lek is counted since B9 (MrrLek below), so "excluded" now means a currency that is neither EUR nor ALL.
        int currencyExcludedCount = inputs.Count(i => MrrRules.IsBilledInUncountedCurrency(i.Subscription));
        if (fallbackCount > 0 || currencyExcludedCount > 0)
        {
            logger.LogInformation(
                "MRR computed with {FallbackCount} subscription(s) on the pre-snapshot PlanPrice fallback " +
                "and {CurrencyExcludedCount} excluded for a currency that is neither EUR nor ALL",
                fallbackCount, currencyExcludedCount);
        }

        // Recorded history: months on or after the ledger's first event read the ledger; earlier
        // months keep Batch 2's reconstruction from current state, flagged as estimated. Loaded
        // once and reused across the loop, same as the reconstruction inputs above. MRR2: each currency from its own
        // first event, because euros were recorded before lek was.
        List<SubscriptionRevenueEvent> ledgerEvents = await db.SubscriptionRevenueEvents.ToListAsync(ct);
        DateTime? euroStart = RevenueLedgerRules.FirstEventAt(ledgerEvents, MrrCurrency.Eur);
        DateTime? lekStart = RevenueLedgerRules.FirstEventAt(ledgerEvents, MrrCurrency.Lek);

        DateTime now = DateTime.UtcNow;
        var result = new List<MrrDataPointResponse>(months);

        for (int i = months - 1; i >= 0; i--)
        {
            DateTime monthStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(-i);

            // D2: the current month is measured now; every earlier month at its own last moment.
            DateTime t = i == 0 ? now : MrrRules.EndOfMonth(monthStart);

            bool euroRecorded = t >= euroStart;
            bool lekRecorded = t >= lekStart;
            decimal mrr = euroRecorded
                ? RevenueLedgerRules.MrrAt(ledgerEvents, t)
                : MrrRules.MrrAt(inputs, t, now);
            // Returned in lek and never added to the euro figure.
            decimal mrrLek = lekRecorded
                ? RevenueLedgerRules.MrrAt(ledgerEvents, t, MrrCurrency.Lek)
                : MrrRules.MrrAt(inputs, t, now, MrrCurrency.Lek);

            result.Add(new MrrDataPointResponse(
                monthStart.ToString("yyyy-MM"), mrr, IsEstimated: !euroRecorded, mrrLek, IsLekEstimated: !lekRecorded));
        }

        return result;
    }
}
