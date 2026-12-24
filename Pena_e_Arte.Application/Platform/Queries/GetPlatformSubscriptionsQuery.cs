using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Billing;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;

namespace Pena_e_Arte.Application.Platform.Queries;

/// <summary>
/// Every studio with its subscription, cross-tenant (AdminOnly). StudioId narrows it to one studio, so the
/// admin studio detail page reads one row instead of downloading the whole platform's (D08).
/// </summary>
public record GetPlatformSubscriptionsQuery(Guid? StudioId = null) : IRequest<List<PlatformSubscriptionResponse>>;

public class GetPlatformSubscriptionsValidator : AbstractValidator<GetPlatformSubscriptionsQuery>
{
    public GetPlatformSubscriptionsValidator() =>
        RuleFor(x => x.StudioId).NotEqual(Guid.Empty).When(x => x.StudioId.HasValue);
}

public class GetPlatformSubscriptionsHandler(IAppDbContext db, TimeProvider clock)
    : IRequestHandler<GetPlatformSubscriptionsQuery, List<PlatformSubscriptionResponse>>
{
    public async Task<List<PlatformSubscriptionResponse>> Handle(
        GetPlatformSubscriptionsQuery query, CancellationToken ct)
    {
        // IgnoreQueryFilters approved: usage #5 — all subscriptions cross-tenant, AdminOnly. See architecture.md.
        List<Domain.Entities.Studio> studios = await db.Studios
            .IgnoreQueryFilters()
            .Where(s => query.StudioId == null || s.Id == query.StudioId)
            .Include(s => s.Subscription)
                .ThenInclude(sub => sub!.Plan)
            .OrderBy(s => s.Name)
            .ToListAsync(ct);

        // W1 S3: the POK plan rows the listed subscriptions point at (no tenant filter on this table), for "Billed by".
        List<Guid> planRowIds = studios.Select(s => s.Subscription?.PokSubscriptionPlanId)
            .OfType<Guid>().Distinct().ToList();
        Dictionary<Guid, Domain.Entities.PokSubscriptionPlan> pokPlans = await db.PokSubscriptionPlans.AsNoTracking()
            .Where(p => planRowIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, ct);
        DateTime now = clock.GetUtcNow().UtcDateTime;

        // CASH-PLANS: asked only when a listed plan is past its end without POK; the rule itself runs in SQL.
        List<Guid> maybeUnpaid = studios.Select(s => s.Subscription).OfType<Domain.Entities.Subscription>()
            .Where(s => UnpaidCashPlan.MayBeUnpaid(s, now)).Select(s => s.Id).ToList();
        HashSet<Guid> unpaid = maybeUnpaid.Count == 0
            ? []
            : (await db.Subscriptions.AsNoTracking().WhereUnpaidCashPlan(db, now)
                .Where(s => maybeUnpaid.Contains(s.Id)).Select(s => s.Id).ToListAsync(ct)).ToHashSet();

        return studios.Select(s => new PlatformSubscriptionResponse(
            s.Id,
            s.Name,
            s.Slug,
            s.Subscription?.Id,
            s.Subscription?.Status.ToString() ?? "NoSubscription",
            s.Subscription?.Plan?.Name,
            s.Subscription?.TrialExpiresAt,
            s.Subscription?.CurrentPeriodEnd ?? DateTime.MinValue,
            !s.IsActive,
            s.Subscription?.CancelAtPeriodEnd ?? false,
            s.Subscription?.PastDueSince,
            s.Subscription?.DunningExcludedManually ?? false,
            s.Subscription is null ? null : PokSubscriptionStates.BilledBy(s.Subscription, PokPlanOf(s.Subscription, pokPlans)),
            PokIds.PrefixOrNull(s.Subscription?.PokSubscriptionId),
            s.Subscription is null ? null : PokSubscriptionStates.Describe(s.Subscription, PokPlanOf(s.Subscription, pokPlans), now),
            s.Subscription?.PlanId,
            IsUnpaid(s.Subscription, unpaid) ? s.Subscription!.CurrentPeriodEnd : null,
            IsUnpaid(s.Subscription, unpaid) && !s.Subscription!.DunningExcludedManually
                ? UnpaidCashPlan.MovesToFreeOn(s.Subscription, now) : null)).ToList();
    }

    private static bool IsUnpaid(Domain.Entities.Subscription? subscription, HashSet<Guid> unpaid) =>
        subscription is not null && unpaid.Contains(subscription.Id);

    private static Domain.Entities.PokSubscriptionPlan? PokPlanOf(
        Domain.Entities.Subscription subscription, Dictionary<Guid, Domain.Entities.PokSubscriptionPlan> plans) =>
        subscription.PokSubscriptionPlanId is { } id && plans.TryGetValue(id, out Domain.Entities.PokSubscriptionPlan? plan) ? plan : null;
}
