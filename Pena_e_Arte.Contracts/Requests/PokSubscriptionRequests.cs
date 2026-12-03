namespace Pena_e_Arte.Contracts.Requests;

/// <summary>POST /api/v1/billing/subscription/pok-checkout (W1 S2). <see cref="BillingInterval"/>: Monthly or Yearly.</summary>
public record CreatePokCheckoutRequest(Guid PlanId, string BillingInterval);

/// <summary>POST /api/v1/billing/subscription/pok-checkout/finalize: the id POK appended to the return URL.</summary>
public record FinalizePokCheckoutRequest(string SubscriptionId);
