using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Domain.Entities;

/// <summary>
/// One POK subscription plan that TattooOS bills studios on (W1, Flow B: studio pays the platform).
/// POK plans are frozen price templates (amount, currency, frequency, trial, totalCycles can never
/// change, and every other field freezes as soon as one subscription exists on the plan, even a
/// pending one), so TattooOS keeps one row per (tier, interval, currency, founding) per POK merchant
/// and creates a new POK plan, never edits one, when a price changes.
///
/// Platform-wide catalogue row: no tenant query filter (same as <see cref="Plan"/> and
/// <see cref="PlanPrice"/>). The plan's webhook secret is never stored here: it lives in the
/// secrets store at <see cref="WebhookSecretPath"/> (CLAUDE.md rule 4).
/// </summary>
public class PokSubscriptionPlan
{
    public Guid Id { get; init; } = Guid.NewGuid();

    /// <summary>The TattooOS tier this POK plan bills.</summary>
    public Guid PlanId { get; set; }

    public BillingInterval BillingInterval { get; set; }

    /// <summary>ISO 4217, upper case: "ALL" or "EUR" (the only currencies POK subscriptions accept).</summary>
    public string Currency { get; set; } = "ALL";

    /// <summary>What POK charges per cycle, in the currency's main unit (POK's own unit).</summary>
    public decimal Amount { get; set; }

    /// <summary>Founding plans end after a fixed number of charges (POK totalCycles, 12 for the
    /// founding offer); null means open-ended.</summary>
    public int? TotalCycles { get; set; }

    public bool IsFounding { get; set; }

    /// <summary>W1 S5a: a launch-offer plan (80% off the standard price, its own frozen POK plan). Checkout sells it only
    /// while <c>LaunchOffer:EndsAtUtc</c> is in the future; a subscription started on it keeps renewing at its price
    /// until the step-up (S5b). False on every standard row.</summary>
    public bool IsLaunchOffer { get; set; }

    /// <summary>The POK merchant this plan was created under. Every POK call for subscriptions on
    /// this plan goes to this merchant, so studios can be moved to another merchant (the future
    /// company account) one re-subscription at a time.</summary>
    public string PokMerchantId { get; set; } = string.Empty;

    /// <summary>POK's plan id (a UUID string).</summary>
    public string PokPlanId { get; set; } = string.Empty;

    /// <summary>Secrets-store path of this plan's webhook secret, read as "{path}:webhookSecret".</summary>
    public string WebhookSecretPath { get; set; } = string.Empty;

    /// <summary>False once archived at POK: existing subscriptions keep renewing, new ones are refused.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>Set by the creator from its TimeProvider.</summary>
    public DateTime CreatedAt { get; init; }
    public DateTime? ArchivedAt { get; set; }

    public Plan Plan { get; set; } = null!;
}
