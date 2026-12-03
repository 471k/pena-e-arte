using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Domain.Interfaces;

/// <summary>
/// The billing switch and the POK Subscriptions settings the Application layer needs (W1 S2). Read per request, so a
/// config change takes effect on the next pod start without code changes. Holds no secret: the merchant id is not
/// secret, but it is only ever set from the out-of-band <c>tattooos-api-secrets</c> Secret, never from a repo file.
/// </summary>
public interface IBillingProviderSettings
{
    BillingProvider Provider { get; }

    /// <summary>The POK merchant new plans and subscriptions go to; null when not set up in this environment.</summary>
    string? ActiveMerchantId { get; }

    /// <summary>Vault path prefix for platform POK secrets (<c>{prefix}/{merchantId}</c> holds the key; each plan's
    /// webhook secret lives at <c>{prefix}/{merchantId}/plans/{pokPlanId}</c>).</summary>
    string SecretsPathPrefix { get; }

    /// <summary>Absolute URL POK sends every subscription event to (the signed webhook). Empty when it can't be resolved.</summary>
    string WebhookUrl { get; }

    /// <summary>Where POK sends the owner after a successful checkout (<c>?subscriptionId=…</c> is appended).</summary>
    string RedirectUrl { get; }

    /// <summary>Where POK sends the owner after a failed checkout (<c>?subscriptionId=…</c> is appended).</summary>
    string FailRedirectUrl { get; }
}
