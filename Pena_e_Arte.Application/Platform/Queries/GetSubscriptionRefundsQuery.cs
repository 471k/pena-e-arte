using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Application.Platform.Queries;

/// <summary>
/// W1 S4b: the admin Refunds list. "ToPay": refunds owed by bank transfer (Pending, above zero), oldest first, so the
/// next one due is on top. "Paid": bank transfers marked paid in the last 90 days, newest first. Failed Stripe refunds
/// keep their own query (<see cref="GetFailedSubscriptionRefundsQuery"/>). Capped like that one: a capped list says so.
/// </summary>
public record GetSubscriptionRefundsQuery(string Tab) : IRequest<SubscriptionRefundsResponse>
{
    public const string ToPay = "ToPay";
    public const string Paid = "Paid";
    public const int Limit = 100;
    public const int PaidWindowDays = 90;

    /// <summary>Terms §8(f): paid within 14 days of confirming the cancellation.</summary>
    public const int DueWithinDays = 14;
}

public class GetSubscriptionRefundsValidator : AbstractValidator<GetSubscriptionRefundsQuery>
{
    public GetSubscriptionRefundsValidator()
    {
        RuleFor(x => x.Tab).Must(t => t is GetSubscriptionRefundsQuery.ToPay or GetSubscriptionRefundsQuery.Paid)
            .WithMessage("Tab must be ToPay or Paid.");
    }
}

public class GetSubscriptionRefundsHandler(IAppDbContext db, TimeProvider clock)
    : IRequestHandler<GetSubscriptionRefundsQuery, SubscriptionRefundsResponse>
{
    public async Task<SubscriptionRefundsResponse> Handle(GetSubscriptionRefundsQuery query, CancellationToken ct)
    {
        // SubscriptionRefund and Studio carry no tenant query filter (see GetFailedSubscriptionRefundsQuery): this
        // AdminOnly read needs no IgnoreQueryFilters.
        DateTime paidSince = clock.GetUtcNow().UtcDateTime.AddDays(-GetSubscriptionRefundsQuery.PaidWindowDays);
        bool toPay = query.Tab == GetSubscriptionRefundsQuery.ToPay;
        IQueryable<SubscriptionRefund> rows = db.SubscriptionRefunds.Where(r => r.Method == RefundMethod.BankTransfer);
        rows = toPay
            ? rows.Where(r => r.Status == RefundStatus.Pending && r.Amount > 0m)
            : rows.Where(r => r.Status == RefundStatus.Succeeded && r.PaidAt != null && r.PaidAt >= paidSince);

        int total = await rows.CountAsync(ct);

        // Ordered and capped on the refunds themselves, then projected; the studio name is a correlated lookup, so no
        // join can disturb the order.
        IOrderedQueryable<SubscriptionRefund> ordered = toPay
            ? rows.OrderBy(r => r.CreatedAt).ThenBy(r => r.Id)
            : rows.OrderByDescending(r => r.PaidAt).ThenByDescending(r => r.Id);

        List<SubscriptionRefundListItemResponse> items = await ordered
            .Take(GetSubscriptionRefundsQuery.Limit)
            .Select(r => new SubscriptionRefundListItemResponse(
                r.Id,
                r.StudioId,
                db.Studios.Where(s => s.Id == r.StudioId).Select(s => s.Name).FirstOrDefault() ?? string.Empty,
                r.Amount,
                r.Currency,
                r.Rule.ToString(),
                r.Method.ToString(),
                r.Status.ToString(),
                r.CreatedAt,
                r.CreatedAt.AddDays(GetSubscriptionRefundsQuery.DueWithinDays),
                r.PaidAt,
                r.TransferReference))
            .ToListAsync(ct);

        return new SubscriptionRefundsResponse(items, total);
    }
}
