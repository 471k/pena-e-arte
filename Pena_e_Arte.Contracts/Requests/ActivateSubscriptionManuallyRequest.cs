namespace Pena_e_Arte.Contracts.Requests;

/// <summary>RUN17 (D1): <see cref="BillingDetails"/> is what the admin entered or confirmed for the tax invoice. Required
/// for a paid plan when the studio has no complete details yet; when given, it replaces what is stored.
/// <para>RUN18 add-on: <see cref="PaymentMethod"/> is how the studio paid, "Cash" or "BankTransfer"; required for a paid
/// plan. A cash payment is invoiced at once, a bank transfer within 72 hours.</para>
/// <para>CASH-PLANS: <see cref="ExpectedPeriodEnd"/> is the <c>CurrentPeriodEnd</c> the form showed, sent back as it came;
/// null when the studio had no subscription. When it no longer matches, nothing is recorded (409).</para></summary>
public record ActivateSubscriptionManuallyRequest(
    Guid PlanId, string? Note, UpdateBillingDetailsRequest? BillingDetails = null, string? PaymentMethod = null,
    DateTime? ExpectedPeriodEnd = null);
