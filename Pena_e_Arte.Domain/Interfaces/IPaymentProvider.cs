using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Domain.Interfaces;

/// <summary>
/// What a payment provider can do. Business/UI logic gates on these capabilities rather than
/// silently degrading to a lowest-common-denominator behaviour across providers.
/// </summary>
public sealed record PaymentProviderCapabilities(
    bool SupportsAuthCapture,
    bool SupportsHoldExpiry,
    IReadOnlyCollection<string> SupportedCurrencies,
    /// <summary>Which environment this provider is actually configured against (e.g. "staging" /
    /// "production" for POK), or null for a provider with no such concept. The client-side widget
    /// must target the same environment as the backend it's talking to, or POK 401s — so the
    /// frontend reads this from the backend rather than guessing independently from its own build
    /// mode, which can drift out of sync with the backend's actual configured host.</summary>
    string? Environment = null,
    /// <summary>The platform kill switch for card payments (go-live blocker C-13,
    /// <c>Payments:CardDepositsEnabled</c>). False makes GetPaymentCapabilitiesQuery report
    /// provider_disabled and CardCurrencyGuard refuse every new card payment; capturing, refunding
    /// or releasing payments already taken keeps working. Defaults to true so providers and test
    /// doubles that don't read the switch are unaffected.</summary>
    bool CardPaymentsEnabled = true,
    /// <summary>Saved cards (<c>Payments:SavedCardsEnabled</c>, backlog C-9): adding a card and paying
    /// a deposit with one. Defaults to false, unlike CardPaymentsEnabled, so a provider or test double
    /// that doesn't set it never offers saved cards.</summary>
    bool SavedCardsEnabled = false,
    /// <summary>Buying gift cards and packages online (<c>Payments:GiftCardAndPackageSalesEnabled</c>,
    /// go-live backlog C-3). Defaults to false, like SavedCardsEnabled, so a provider or test double that
    /// doesn't set it never sells either.</summary>
    bool GiftCardAndPackageSalesEnabled = false);

/// <summary>
/// Everything a provider needs to open a hold. A request object, not a growing positional
/// parameter list, because provider needs differ (POK needs StudioId to resolve per-tenant
/// credentials and route the URL; a platform-wide provider would ignore it) — see ADR-0001
/// "Consequences for the codebase" #2.
/// </summary>
public sealed record PaymentHoldRequest(
    Guid StudioId,
    Guid PaymentId,
    /// <summary>Major units, already rounded to Currency's ISO 4217 minor unit (see
    /// CurrencyCatalog.Round) — e.g. 50.00 for EUR, 5000 for ALL, 12.345 for KWD. The provider
    /// converts to whatever wire format its own API expects (see IPaymentProvider's remarks);
    /// callers never do that conversion themselves.</summary>
    decimal Amount,
    string Currency,
    /// <summary>How long the hold stays payable before it self-expires. Only meaningful when
    /// Capabilities.SupportsHoldExpiry is true; a provider without it ignores this and the
    /// caller must not rely on server-side expiry.</summary>
    int? HoldDurationMinutes = null,
    /// <summary>True charges the card as soon as the client pays (no hold to capture later):
    /// card deposits since go-live decision C-4 (2026-10-22, "charge at booking"). False keeps
    /// the authorise-then-capture hold.</summary>
    bool CaptureImmediately = false);

/// <summary>
/// Provider-neutral payment operations for Flow A (client → studio). Replaces the deleted,
/// Stripe-aggregator-specific <c>IStripePaymentService</c> (which routed every charge through the
/// platform's own Stripe account — the Article 4(g) exposure Amendment A required deleted, not
/// migrated). Every method takes <c>studioId</c> explicitly rather than resolving it from ambient
/// tenant context: <c>PaymentReconciliationJob</c> runs cross-tenant with
/// <c>IgnoreQueryFilters()</c>, so there is no ambient tenant to resolve from, and POK needs the
/// studio to resolve per-tenant credentials (ADR-0001 — each studio issues its own keyId/keySecret,
/// there is no platform-level key).
/// </summary>
public interface IPaymentProvider
{
    /// <summary>What this provider supports — gate business/UI logic on this, never assume.</summary>
    PaymentProviderCapabilities Capabilities { get; }

    /// <summary>
    /// Creates an authorization hold (auth without capture) for the given amount. Returns the
    /// provider's own reference id (stored as <c>Payment.ProviderReferenceId</c>) and a
    /// client-facing token the front end uses to complete the payment — a Stripe PaymentIntent
    /// client secret, or a POK sdkOrder id. Not necessarily a cryptographic secret, which is why
    /// it's persisted into <c>Payment.ClientToken</c> rather than a field named ClientSecret.
    /// </summary>
    Task<(string ProviderReferenceId, string ClientToken)> CreatePaymentHoldAsync(
        PaymentHoldRequest request, CancellationToken ct);

    /// <summary>Captures a previously-authorized hold.</summary>
    Task CaptureAsync(Guid studioId, string providerReferenceId, CancellationToken ct);

    /// <summary>Captures part of a previously-authorized hold (at most the authorized amount); the
    /// provider releases the uncaptured remainder. Amount is major units, already rounded to the
    /// currency's ISO 4217 minor unit — the same convention as PaymentHoldRequest.Amount; the
    /// provider converts to its own wire format.</summary>
    Task CaptureAsync(Guid studioId, string providerReferenceId, decimal amount, string currency, CancellationToken ct);

    /// <summary>Cancels/releases a hold that was never captured.</summary>
    Task CancelAsync(Guid studioId, string providerReferenceId, CancellationToken ct);

    /// <summary>Returns the payment's normalized status, or null if unknown/not found.</summary>
    Task<PaymentProviderStatus?> GetStatusAsync(Guid studioId, string providerReferenceId, CancellationToken ct);

    /// <summary>Refunds part or all of a captured payment. The amount is always explicit, even for
    /// a full refund: POK production rejects a refund without one (400, seen 28 Oct 2026).
    /// Amount is major units, already rounded to currency's ISO 4217 minor unit — the same
    /// convention as PaymentHoldRequest.Amount; the provider converts to its own wire format.
    /// Returns the refund id.</summary>
    Task<string> RefundAsync(Guid studioId, string providerReferenceId, decimal amount, string currency, CancellationToken ct);
}
