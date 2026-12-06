using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;

namespace Pena_e_Arte.Application.Reports.Queries;

/// <summary>W6: the owner's stored monthly summaries, newest first, the last 12 (tenant filtered).</summary>
public record GetMonthlySummariesQuery : IRequest<IReadOnlyList<OwnerMonthlySummaryResponse>>;

public class GetMonthlySummariesHandler(IAppDbContext db)
    : IRequestHandler<GetMonthlySummariesQuery, IReadOnlyList<OwnerMonthlySummaryResponse>>
{
    public async Task<IReadOnlyList<OwnerMonthlySummaryResponse>> Handle(GetMonthlySummariesQuery query, CancellationToken ct)
    {
        var rows = await db.OwnerMonthlyReports
            .AsNoTracking()
            .OrderByDescending(r => r.Month)
            .Take(12)
            .Select(r => new
            {
                r.Month,
                r.DepositsKeptCount,
                r.DepositsKeptAmount,
                r.Currency,
                r.DepositsOtherCurrencyCount,
                r.AfterHoursBookingsCount,
                r.RemindersSentSms,
                r.RemindersSentEmail,
                r.GeneratedAt,
            })
            .ToListAsync(ct);

        return rows
            .Select(r => new OwnerMonthlySummaryResponse(
                r.Month.ToString("yyyy-MM"),
                r.DepositsKeptCount,
                r.DepositsKeptAmount,
                r.Currency,
                r.DepositsOtherCurrencyCount,
                r.AfterHoursBookingsCount,
                r.RemindersSentSms,
                r.RemindersSentEmail,
                r.GeneratedAt))
            .ToList();
    }
}

// Required by the "no endpoint without a validator" rule, even with no properties.
public class GetMonthlySummariesValidator : AbstractValidator<GetMonthlySummariesQuery>;
