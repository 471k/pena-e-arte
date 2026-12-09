using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Application.Platform.Queries;

/// <summary>
/// #596 (d): the admin's read-only list of launch-offer subscribers in the S5b step-up: the studio, its plan, when the
/// notice was sent, the earliest move and the state. Optionally one state; paged; the next move first.
/// </summary>
public record GetLaunchOfferStepUpsQuery(string? State = null, int Page = 1, int PageSize = 20)
    : IRequest<LaunchOfferStepUpsResponse>
{
    public const int MaxPageSize = 100;
}

public class GetLaunchOfferStepUpsValidator : AbstractValidator<GetLaunchOfferStepUpsQuery>
{
    public GetLaunchOfferStepUpsValidator()
    {
        RuleFor(x => x.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.PageSize).InclusiveBetween(1, GetLaunchOfferStepUpsQuery.MaxPageSize);
        RuleFor(x => x.State)
            .Must(s => string.IsNullOrEmpty(s) || Enum.GetNames<LaunchOfferStepUpState>().Contains(s, StringComparer.Ordinal))
            .WithMessage("State must be one of: " + string.Join(", ", Enum.GetNames<LaunchOfferStepUpState>()) + ".");
    }
}

public class GetLaunchOfferStepUpsHandler(IAppDbContext db)
    : IRequestHandler<GetLaunchOfferStepUpsQuery, LaunchOfferStepUpsResponse>
{
    public async Task<LaunchOfferStepUpsResponse> Handle(GetLaunchOfferStepUpsQuery query, CancellationToken ct)
    {
        // LaunchOfferStepUp, PokSubscriptionPlan, Plan and Studio carry no tenant query filter (platform scope, like
        // the refunds list): this AdminOnly read needs no IgnoreQueryFilters.
        IQueryable<LaunchOfferStepUp> rows = db.LaunchOfferStepUps.AsNoTracking();
        if (!string.IsNullOrEmpty(query.State))
        {
            LaunchOfferStepUpState state = Enum.Parse<LaunchOfferStepUpState>(query.State);
            rows = rows.Where(s => s.State == state);
        }

        int total = await rows.CountAsync(ct);

        // Ordered and paged on the rows themselves, then projected with correlated lookups (no join disturbs the order).
        // A row without a notice yet (null NotBefore) sorts last.
        List<Row> page = await rows
            .OrderBy(s => s.NotBefore == null)
            .ThenBy(s => s.NotBefore)
            .ThenBy(s => s.CreatedAt)
            .ThenBy(s => s.Id)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(s => new Row(
                s.Id,
                s.StudioId,
                db.Studios.Where(st => st.Id == s.StudioId).Select(st => st.Name).FirstOrDefault(),
                db.PokSubscriptionPlans.Where(p => p.Id == s.OfferPokSubscriptionPlanId)
                    .Select(p => db.Plans.Where(pl => pl.Id == p.PlanId).Select(pl => pl.Name).FirstOrDefault())
                    .FirstOrDefault(),
                db.PokSubscriptionPlans.Where(p => p.Id == s.OfferPokSubscriptionPlanId)
                    .Select(p => (BillingInterval?)p.BillingInterval).FirstOrDefault(),
                s.State,
                s.NoticeSentAt,
                s.NotBefore,
                s.DueAt,
                s.StandardAmount,
                s.Currency,
                s.Outcome))
            .ToListAsync(ct);

        // Enum names are written here, not in SQL.
        List<LaunchOfferStepUpListItemResponse> items = page.Select(r => new LaunchOfferStepUpListItemResponse(
            r.Id, r.StudioId, r.StudioName ?? string.Empty, r.PlanName ?? string.Empty, r.Interval?.ToString() ?? string.Empty,
            r.State.ToString(), r.NoticeSentAt, r.EarliestMove, r.DueAt, r.StandardAmount, r.Currency, r.Outcome)).ToList();

        return new LaunchOfferStepUpsResponse(items, total, query.Page, query.PageSize);
    }

    private sealed record Row(
        Guid Id, Guid StudioId, string? StudioName, string? PlanName, BillingInterval? Interval, LaunchOfferStepUpState State,
        DateTime? NoticeSentAt, DateTime? EarliestMove, DateTime? DueAt, decimal StandardAmount, string Currency, string? Outcome);
}
