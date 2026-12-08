namespace Pena_e_Arte.Contracts.Requests;

/// <summary>POST /api/v1/billing/subscription/pok-checkout (W1 S2). <see cref="BillingInterval"/>: Monthly or Yearly.</summary>
public record CreatePokCheckoutRequest(Guid PlanId, string BillingInterval);

/// <summary>POST /api/v1/billing/subscription/pok-checkout/finalize: the id POK appended to the return URL.</summary>
public record FinalizePokCheckoutRequest(string SubscriptionId);

/// <summary>W1 S4c: change the plan of a card plan paid through POK, sending back the quote the owner confirmed
/// (GET /billing/subscription/pok-change/quote). Kind "Upgrade" (now: a new checkout) or "Downgrade" (at the period end).
/// The server rebuilds the quote and refuses (409) if anything differs.</summary>
public record ChangePokPlanRequest(
    Guid PlanId, string BillingInterval, string Kind, decimal NewPrice, decimal RefundAmount, Guid? RefundChargeId,
    DateTime EffectiveAt);
