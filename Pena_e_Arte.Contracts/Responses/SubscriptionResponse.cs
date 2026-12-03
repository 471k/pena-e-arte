namespace Pena_e_Arte.Contracts.Responses;

public record SubscriptionResponse(
    Guid Id,
    Guid StudioId,
    Guid? PlanId,
    string BillingInterval,
    Guid? PendingPlanId,
    string? PendingBillingInterval,
    string Status,
    DateTime? TrialExpiresAt,
    DateTime CurrentPeriodEnd,
    DateTime GracePeriodEnd,
    string? StripeSubscriptionId,
    bool CancelAtPeriodEnd = false,
    // W1 S2, set only by GET /billing/subscription: who runs card checkout ("Stripe" or "Pok"); in Pok mode, the
    // currency the studio pays in by card (ALL or EUR; null = its currency doesn't qualify, ruling B) and its POK
    // subscription state: null = none; "pending" = a checkout was started but hasn't activated the studio (paid and
    // confirming, or abandoned); "active" = paying by card through POK.
    string BillingProvider = "Stripe",
    string? PokCurrency = null,
    string? PokSubscriptionState = null);
