namespace Pena_e_Arte.Contracts.Responses;

/// <summary>
/// One page of the platform admin's studio list (D08, 29 Nov 2026): studios merged with their
/// subscription, filtered, sorted and paged in SQL.
/// </summary>
/// <param name="Items">The rows on the page actually served.</param>
/// <param name="TotalCount">Rows matching the search and filters, across every page.</param>
/// <param name="UnfilteredCount">Every studio on the platform, whatever the filters. The list's header reads
/// "X of Y" and its empty state tells "none registered" from "none match" with it.</param>
/// <param name="Page">The page served: the requested one clamped to the last page, or, with a focus and no page,
/// the page holding the focused studio.</param>
/// <param name="PageSize">The page size used.</param>
public record AdminStudioListResponse(
    List<AdminStudioListItemResponse> Items,
    int TotalCount,
    int UnfilteredCount,
    int Page,
    int PageSize);

/// <summary>
/// What one row of the admin studio list renders, and nothing else: seven studio fields plus the five
/// subscription fields the row reads (its badge, plan, period line and trial date).
/// </summary>
/// <param name="SubscriptionStatus">The subscription's status, or "NoSubscription" when the studio has no
/// subscription row. Suspension is <paramref name="IsActive"/>, not a status here; the page shows "Suspended"
/// for an inactive studio whatever this says, as it always has.</param>
/// <param name="SubscriptionTrialExpiresAt">The subscription's trial end (the row prefers it to the studio's).</param>
/// <param name="CurrentPeriodEnd">Null when there is no subscription row.</param>
/// <param name="BilledBy">Who bills the plan now, as on the Subscriptions page: "Pok", "Cash" (paid in cash or by bank
/// transfer), or null when nothing is billed (Free, a trial, ended).</param>
/// <param name="PlanId">The plan the studio is on.</param>
public record AdminStudioListItemResponse(
    Guid Id,
    string Name,
    string Slug,
    string City,
    DateTime CreatedAt,
    DateTime TrialExpiresAt,
    bool IsActive,
    string SubscriptionStatus,
    string? PlanName,
    DateTime? SubscriptionTrialExpiresAt,
    DateTime? CurrentPeriodEnd,
    bool CancelAtPeriodEnd,
    string? BilledBy = null,
    Guid? PlanId = null);
