namespace Pena_e_Arte.Domain.Entities;

/// <summary>
/// One verified POK subscription webhook event (W1). Stored before it is processed so that:
/// - a repeat delivery is recognised by <see cref="EventId"/> (unique index) and ignored: POK can send
///   the same event more than once, and a manual resend carries the same id;
/// - processing runs after the 2xx answer (POK wants one within 10 seconds) and can be retried;
/// - an event that could not be processed can be replayed from <see cref="RawBody"/>.
///
/// POK's subscription event body carries only ids, status, period dates, our own metadata and, on charge
/// events, amount, currency and failure reason (docs 25 Nov 2026: no customer fields), so the raw body
/// holds no personal data. Platform-wide row: no tenant query filter, like <see cref="Subscription"/>.
/// </summary>
public class PokSubscriptionEvent
{
    public Guid Id { get; init; } = Guid.NewGuid();

    /// <summary>POK's event id (X-RPay-Event-Id, same as the body's "id").</summary>
    public string EventId { get; set; } = string.Empty;

    /// <summary>e.g. "subscription.charged".</summary>
    public string EventType { get; set; } = string.Empty;

    public string PokSubscriptionId { get; set; } = string.Empty;
    public string PokPlanId { get; set; } = string.Empty;

    /// <summary>The subscription status POK reported in this event. Events can arrive out of order:
    /// processing decides the current state from this and <see cref="EventCreatedAt"/>, never from arrival order.</summary>
    public string? SubscriptionStatus { get; set; }

    /// <summary>When POK created the event (body "createdAt").</summary>
    public DateTime EventCreatedAt { get; set; }

    /// <summary>Set by the receiver from its TimeProvider.</summary>
    public DateTime ReceivedAt { get; init; }

    /// <summary>The exact body POK sent, for replay.</summary>
    public string RawBody { get; set; } = string.Empty;

    /// <summary>Null until processed (successfully or as deliberately ignored).</summary>
    public DateTime? ProcessedAt { get; set; }

    public int ProcessingAttempts { get; set; }

    /// <summary>Short machine-readable reason of the last failed attempt (never a message from POK, never PII).</summary>
    public string? LastError { get; set; }
}
