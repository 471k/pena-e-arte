namespace Pena_e_Arte.Domain.Enums;

/// <summary>
/// Who runs the studio owner's paid-plan checkout (config <c>Billing:Provider</c>, W1 S2). <see cref="Stripe"/> is the
/// default and leaves today's Stripe flow exactly as it is; <see cref="Pok"/> sends the owner to POK Subscriptions.
/// </summary>
public enum BillingProvider
{
    Stripe,
    Pok
}
