using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Application.Platform.Queries;

/// <summary>
/// The platform admin's studio list, one page at a time (D08, 29 Nov 2026). AdminOnly, cross-tenant.
/// Replaces the page's old client-side merge of GET /api/v1/studios (every studio, 27 fields) with
/// GET /api/v1/platform/subscriptions (every studio again): search, filters, sort and paging all resolve in SQL.
/// Served by POST /api/v1/platform/studios/search, parameters in the body (AdminStudioListRequest says why).
/// </summary>
/// <param name="Search">Case-insensitive substring of the studio's name or slug, as the page always matched.</param>
/// <param name="Status">The EFFECTIVE status: "Suspended" for an inactive studio whatever its subscription says,
/// otherwise the subscription status or "NoSubscription". Null for all.</param>
/// <param name="Plan">A plan name, "none" for studios with no plan (no subscription, or one without a plan), or
/// null for all.</param>
/// <param name="Sort">"status" (default: the page's at-risk-first order, then name) or "name".</param>
/// <param name="Page">1-based. Null: page 1, or the focused studio's page when <paramref name="Focus"/> is set.</param>
/// <param name="Focus">A studio to land on when no page is given (the dashboard's at-risk link, and Back from a
/// studio on page 1). An explicit page always wins, as it did on the page.</param>
public record GetAdminStudioListQuery(
    string? Search = null,
    string? Status = null,
    string? Plan = null,
    string? Sort = null,
    int? Page = null,
    int PageSize = GetAdminStudioListQuery.DefaultPageSize,
    Guid? Focus = null) : IRequest<AdminStudioListResponse>
{
    public const int DefaultPageSize = 10;
    public const int MaxPageSize = 100;
    public const int MaxTextLength = 100;
    public const string PlanNone = "none";
    public const string SortStatus = "status";
    public const string SortName = "name";

    /// <summary>The effective statuses the filter accepts, exactly the page's status dropdown.</summary>
    public static readonly IReadOnlyList<string> FilterStatuses =
        ["Active", "Trialing", "GracePeriod", "PastDue", "Cancelled", "NoSubscription", "Suspended"];
}

public class GetAdminStudioListValidator : AbstractValidator<GetAdminStudioListQuery>
{
    public GetAdminStudioListValidator()
    {
        RuleFor(x => x.PageSize)
            .InclusiveBetween(1, GetAdminStudioListQuery.MaxPageSize)
            .WithMessage($"pageSize must be between 1 and {GetAdminStudioListQuery.MaxPageSize}: the list is served "
                + $"a page at a time and {GetAdminStudioListQuery.MaxPageSize} is its ceiling.");
        RuleFor(x => x.Page)
            .GreaterThanOrEqualTo(1).When(x => x.Page.HasValue)
            .WithMessage("page starts at 1.");
        RuleFor(x => x.Status)
            .Must(s => GetAdminStudioListQuery.FilterStatuses.Contains(s!)).When(x => !string.IsNullOrEmpty(x.Status))
            .WithMessage($"status must be one of: {string.Join(", ", GetAdminStudioListQuery.FilterStatuses)}.");
        RuleFor(x => x.Sort)
            .Must(s => s is GetAdminStudioListQuery.SortStatus or GetAdminStudioListQuery.SortName)
            .When(x => !string.IsNullOrEmpty(x.Sort))
            .WithMessage($"sort must be '{GetAdminStudioListQuery.SortStatus}' or '{GetAdminStudioListQuery.SortName}'.");
        RuleFor(x => x.Search).MaximumLength(GetAdminStudioListQuery.MaxTextLength);
        RuleFor(x => x.Plan).MaximumLength(GetAdminStudioListQuery.MaxTextLength);
        RuleFor(x => x.Focus).NotEqual(Guid.Empty).When(x => x.Focus.HasValue);
    }
}

public class GetAdminStudioListHandler(IAppDbContext db)
    : IRequestHandler<GetAdminStudioListQuery, AdminStudioListResponse>
{
    public async Task<AdminStudioListResponse> Handle(GetAdminStudioListQuery query, CancellationToken ct)
    {
        // Studio and Subscription carry no global query filter (AppDbContext lists none for them), so this reads
        // every studio, suspended ones included, with no IgnoreQueryFilters(). The endpoint is AdminOnly.
        IQueryable<Ranked> filtered = WithRank(Filter(db.Studios.AsNoTracking(), query));
        bool sortByName = query.Sort == GetAdminStudioListQuery.SortName;

        int totalCount = await filtered.CountAsync(ct);
        bool anyFilter = !string.IsNullOrWhiteSpace(query.Search)
            || !string.IsNullOrEmpty(query.Status) || !string.IsNullOrEmpty(query.Plan);
        int unfilteredCount = anyFilter ? await db.Studios.CountAsync(ct) : totalCount;

        int lastPage = Math.Max(1, (int)Math.Ceiling(totalCount / (double)query.PageSize));
        int requestedPage = query.Page
            ?? (query.Focus is Guid focus ? await PageOfAsync(filtered, focus, sortByName, query.PageSize, ct) : 1);
        int page = Math.Min(requestedPage, lastPage);

        List<Row> rows = await Order(filtered, sortByName)
            .Skip((page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(x => new Row(
                x.Studio.Id, x.Studio.Name, x.Studio.Slug, x.Studio.City, x.Studio.CreatedAt, x.Studio.TrialExpiresAt,
                x.Studio.IsActive,
                x.Studio.Subscription,
                x.Studio.Subscription != null && x.Studio.Subscription.Plan != null ? x.Studio.Subscription.Plan.Name : null,
                // CASH-PLANS: the POK plan row the subscription points at, for who bills it. In this query: the page stays one read.
                db.PokSubscriptionPlans.FirstOrDefault(p =>
                    x.Studio.Subscription != null && p.Id == x.Studio.Subscription.PokSubscriptionPlanId)))
            .ToListAsync(ct);

        List<AdminStudioListItemResponse> items = rows.Select(r => new AdminStudioListItemResponse(
            r.Id, r.Name, r.Slug, r.City, r.CreatedAt, r.TrialExpiresAt, r.IsActive,
            r.Subscription?.Status.ToString() ?? "NoSubscription",
            r.PlanName, r.Subscription?.TrialExpiresAt, r.Subscription?.CurrentPeriodEnd,
            r.Subscription?.CancelAtPeriodEnd ?? false,
            r.Subscription is null ? null : PokSubscriptionStates.BilledBy(r.Subscription, r.PokPlan),
            r.Subscription?.PlanId)).ToList();

        return new AdminStudioListResponse(items, totalCount, unfilteredCount, page, query.PageSize);
    }

    private static IQueryable<Studio> Filter(IQueryable<Studio> studios, GetAdminStudioListQuery query)
    {
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            string term = query.Search.Trim().ToLowerInvariant();
            studios = studios.Where(s => s.Name.ToLower().Contains(term) || s.Slug.ToLower().Contains(term));
        }

        studios = query.Status switch
        {
            null or "" => studios,
            "Suspended" => studios.Where(s => !s.IsActive),
            "NoSubscription" => studios.Where(s => s.IsActive && s.Subscription == null),
            _ => FilterBySubscriptionStatus(studios, Enum.Parse<SubscriptionStatus>(query.Status)),
        };

        if (query.Plan == GetAdminStudioListQuery.PlanNone)
        {
            studios = studios.Where(s => s.Subscription == null || s.Subscription.Plan == null);
        }
        else if (!string.IsNullOrEmpty(query.Plan))
        {
            string plan = query.Plan;
            studios = studios.Where(s => s.Subscription != null && s.Subscription.Plan != null
                && s.Subscription.Plan.Name == plan);
        }

        return studios;
    }

    // The validator has already limited Status to FilterStatuses, so every value reaching here parses.
    private static IQueryable<Studio> FilterBySubscriptionStatus(IQueryable<Studio> studios, SubscriptionStatus status) =>
        studios.Where(s => s.IsActive && s.Subscription != null && s.Subscription.Status == status);

    /// <summary>
    /// Each studio with its rank in the page's at-risk-first order, which used to be STATUS_SORT_ORDER in
    /// AdminStudioListPage.tsx and is now a SQL CASE: Suspended 0, PastDue 1, GracePeriod 2, Trialing 3, Active 4,
    /// NoSubscription 5, Cancelled 6. The page's "Unknown" 7 is gone with the failure it stood for (one query either
    /// returns or the page shows its error state); its "?? 9" fallback is the ELSE, for a status added later.
    /// The only place the order is written down: the sort and the focus arithmetic both compose on it.
    /// </summary>
    private static IQueryable<Ranked> WithRank(IQueryable<Studio> studios) =>
        studios.Select(s => new Ranked
        {
            Studio = s,
            Rank = !s.IsActive ? 0
                : s.Subscription == null ? 5
                : s.Subscription.Status == SubscriptionStatus.PastDue ? 1
                : s.Subscription.Status == SubscriptionStatus.GracePeriod ? 2
                : s.Subscription.Status == SubscriptionStatus.Trialing ? 3
                : s.Subscription.Status == SubscriptionStatus.Active ? 4
                : s.Subscription.Status == SubscriptionStatus.Cancelled ? 6
                : 9,
        });

    /// <summary>
    /// Status order: rank, then name, as on the page. Name order: name. The id then makes the order total, so a
    /// page boundary never splits two same-named studios differently from one call to the next.
    /// </summary>
    private static IOrderedQueryable<Ranked> Order(IQueryable<Ranked> rows, bool sortByName) =>
        sortByName
            ? rows.OrderBy(x => x.Studio.Name).ThenBy(x => x.Studio.Id)
            : rows.OrderBy(x => x.Rank).ThenBy(x => x.Studio.Name).ThenBy(x => x.Studio.Id);

    /// <summary>
    /// The page holding <paramref name="focusId"/> under the current filters and sort, or 1 when the filters leave
    /// it out (as the page did). Counts the rows ordered strictly before it, in SQL, then places it among any rows
    /// that tie with it on (rank, name), ordered by id exactly as <see cref="Order"/> orders them. Name comparison
    /// and equality use the column's collation, the same one ORDER BY uses, so the arithmetic agrees with the list.
    /// </summary>
    private static async Task<int> PageOfAsync(
        IQueryable<Ranked> filtered, Guid focusId, bool sortByName, int pageSize, CancellationToken ct)
    {
        FocusKey? focus = await filtered
            .Where(x => x.Studio.Id == focusId)
            .Select(x => new FocusKey(x.Studio.Name, x.Rank))
            .SingleOrDefaultAsync(ct);
        if (focus is null) return 1;

        string focusName = focus.Name;
        int focusRank = focus.Rank;
        IQueryable<Ranked> peers = sortByName ? filtered : filtered.Where(x => x.Rank == focusRank);

        int before = await peers.CountAsync(x => string.Compare(x.Studio.Name, focusName) < 0, ct);
        if (!sortByName) before += await filtered.CountAsync(x => x.Rank < focusRank, ct);
        List<Guid> ties = await peers
            .Where(x => x.Studio.Name == focusName)
            .OrderBy(x => x.Studio.Id)
            .Select(x => x.Studio.Id)
            .ToListAsync(ct);

        int index = before + ties.IndexOf(focusId);
        return index / pageSize + 1;
    }

    private sealed class Ranked
    {
        public Studio Studio { get; init; } = null!;
        public int Rank { get; init; }
    }

    private sealed record FocusKey(string Name, int Rank);

    private sealed record Row(
        Guid Id, string Name, string Slug, string City, DateTime CreatedAt, DateTime TrialExpiresAt, bool IsActive,
        Subscription? Subscription, string? PlanName, PokSubscriptionPlan? PokPlan);
}
