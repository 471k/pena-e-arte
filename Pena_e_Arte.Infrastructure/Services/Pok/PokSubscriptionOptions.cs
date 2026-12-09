namespace Pena_e_Arte.Infrastructure.Services.Pok;

/// <summary>
/// Configuration for TattooOS's own billing through POK Subscriptions (W1). Holds no secret: the platform
/// merchant's API key lives in the secrets store at "{CredentialsPathPrefix}/{merchantId}" (fields keyId and
/// keySecret), and each plan's webhook secret at the path stored on its PokSubscriptionPlan row. The POK host
/// is the shared <see cref="PokOptions.BaseUrl"/>.
/// </summary>
public class PokSubscriptionOptions
{
    public const string Section = "PokSubscriptions";

    /// <summary>The POK merchant new subscriptions are created under. Empty = POK subscriptions are not set
    /// up in this environment (every create fails closed; webhooks for known plans are still accepted).</summary>
    public string? ActiveMerchantId { get; init; }

    public string CredentialsPathPrefix { get; init; } = "platform/pok-merchants";

    /// <summary>Where POK sends subscription events. Empty = derived from <see cref="PokOptions.WebhookCallbackBaseUrl"/>
    /// + <c>/api/v1/webhooks/pok/subscriptions</c>. Set it to reach a local API through a tunnel.</summary>
    public string? WebhookUrl { get; init; }

    /// <summary>Where POK sends the owner after paying. Empty = <c>App:BaseUrl</c> + <c>/billing/pok-return</c>.</summary>
    public string? RedirectUrl { get; init; }

    /// <summary>Where POK sends the owner after a failed payment. Empty = <c>App:BaseUrl</c> +
    /// <c>/billing/pok-return?failed=1</c>.</summary>
    public string? FailRedirectUrl { get; init; }

    /// <summary>S4-auto: an upgrade is charged to the card POK saved for the studio's current subscription, without
    /// POK's checkout page (<c>ISavedCardPlanChange</c>). False unless set; false in every environment until Phi
    /// switches it on. Off = plan changes behave exactly as before.</summary>
    public bool SavedCardPlanChangeEnabled { get; init; }
}
