namespace Pena_e_Arte.Domain.Enums;

/// <summary>
/// Who runs the studio owner's paid-plan checkout (config <c>Billing:Provider</c>). POK is the only payment provider
/// (W9, 9 Dec 2026: Stripe billing removed). <see cref="Pok"/> sends the owner to POK Subscriptions.
/// <see cref="None"/> is for an environment that can't reach POK Subscriptions (staging has no Vault and no POK
/// platform key; local development): the app runs as in Pok mode, but nothing paid can be bought.
/// Read from configuration only, never stored in a row.
/// </summary>
public enum BillingProvider
{
    None,
    Pok
}
