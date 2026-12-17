namespace Pena_e_Arte.Contracts.Requests;

/// <summary>RUN17 (D1): <see cref="BillingDetails"/> is what the admin entered or confirmed for the tax invoice. Required
/// for a paid plan when the studio has no complete details yet; when given, it replaces what is stored.</summary>
public record ActivateSubscriptionManuallyRequest(Guid PlanId, string? Note, UpdateBillingDetailsRequest? BillingDetails = null);
