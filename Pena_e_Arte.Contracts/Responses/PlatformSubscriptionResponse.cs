namespace Pena_e_Arte.Contracts.Responses;

public record PlatformSubscriptionResponse(
    Guid StudioId,
    string StudioName,
    string StudioSlug,
    Guid? SubscriptionId,
    string Status,
    string? PlanName,
    DateTime? TrialExpiresAt,
    DateTime CurrentPeriodEnd,
    bool IsSuspended,
    bool CancelAtPeriodEnd = false,
    DateTime? PastDueSince = null,
    bool DunningExcludedManually = false,
    // W1 S3: who bills the studio now ("Pok" or "Cash"; null = nothing billed: Free, a trial, ended; W9: never "Stripe"), and its
    // POK subscription by 8-character prefix with the local POK state (pending, active, past_due, cancelling).
    string? BilledBy = null,
    string? PokSubscriptionPrefix = null,
    string? PokState = null,
    // CASH-PLANS: the plan the studio is on, so "Record payment" starts with it chosen.
    Guid? PlanId = null,
    // CASH-PLANS: a month paid in cash or by bank transfer that ended with no payment recorded: when it ended, and the
    // day the studio moves to Free if none is (both UTC). An excluded plan has the first and not the second.
    DateTime? CashUnpaidSince = null,
    DateTime? CashMovesToFreeOn = null);
