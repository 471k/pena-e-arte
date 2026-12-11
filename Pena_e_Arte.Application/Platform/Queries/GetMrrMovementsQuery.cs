using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Platform.Revenue;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;

namespace Pena_e_Arte.Application.Platform.Queries;

public record GetMrrMovementsQuery(int Months = 12) : IRequest<List<MrrMovementsDataPointResponse>>;

/// <summary>
/// Monthly New/Expansion/Reactivation/Contraction/Churn totals, straight from the revenue
/// ledger. Unlike the MRR trend there is no estimated-mode fallback — a month that predates the
/// ledger has no events, so it reads as all zeros (indistinguishable from a genuinely quiet
/// month, which is acceptable: the platform pre-dates the ledger by design).
/// <para>MRR2 (11 Dec 2026): one set of totals per currency, each in its own currency, never added together.</para>
/// </summary>
public class GetMrrMovementsHandler(IAppDbContext db)
    : IRequestHandler<GetMrrMovementsQuery, List<MrrMovementsDataPointResponse>>
{
    public async Task<List<MrrMovementsDataPointResponse>> Handle(GetMrrMovementsQuery query, CancellationToken ct)
    {
        int months = Math.Clamp(query.Months, 1, 24);

        List<SubscriptionRevenueEvent> events = await db.SubscriptionRevenueEvents.ToListAsync(ct);

        DateTime now = DateTime.UtcNow;
        var result = new List<MrrMovementsDataPointResponse>(months);

        for (int i = months - 1; i >= 0; i--)
        {
            DateTime monthStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(-i);
            DateTime nextMonthStart = monthStart.AddMonths(1);

            List<SubscriptionRevenueEvent> monthEvents =
                events.Where(e => e.OccurredAt >= monthStart && e.OccurredAt < nextMonthStart).ToList();
            MrrMovementTotals euro = RevenueLedgerRules.MovementsFor(monthEvents);
            MrrMovementTotals lek = RevenueLedgerRules.MovementsFor(monthEvents, MrrCurrency.Lek);

            result.Add(new MrrMovementsDataPointResponse(
                monthStart.ToString("yyyy-MM"),
                euro.New, euro.Expansion, euro.Reactivation, euro.Contraction, euro.Churn, euro.Net, euro.CurrencyChange,
                new MrrMovementAmountsResponse(
                    lek.New, lek.Expansion, lek.Reactivation, lek.Contraction, lek.Churn, lek.Net, lek.CurrencyChange)));
        }

        return result;
    }
}
