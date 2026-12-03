namespace Pena_e_Arte.Domain.Exceptions;

/// <summary>
/// POK refused a Subscriptions API request itself (a 4xx other than 401, which is retried with a new token):
/// for example the subscription is no longer pending, the plan is archived, or subscriptions are not enabled
/// for the merchant (serverStatusCode 12008409). Carries the HTTP status and POK's serverStatusCode so the
/// caller can decide; never POK's message text, which can echo customer details (CLAUDE.md rule 3).
/// Unhandled, it maps to 503 like an outage: a refusal the caller did not expect is not the user's fault.
/// </summary>
public sealed class PokSubscriptionRequestRejectedException(int httpStatus, long? serverStatusCode)
    : ServiceUnavailableException($"POK refused the subscription request ({httpStatus}{(serverStatusCode is null ? "" : $", {serverStatusCode}")}).")
{
    /// <summary>POK's code when Subscriptions are not switched on for the merchant.</summary>
    public const long SubscriptionsNotEnabled = 12008409;

    /// <summary>Another charge or confirmation of this subscription is running; nothing was charged.</summary>
    public const long ChargeInProgress = 99553423;

    public int HttpStatus { get; } = httpStatus;
    public long? ServerStatusCode { get; } = serverStatusCode;
}
