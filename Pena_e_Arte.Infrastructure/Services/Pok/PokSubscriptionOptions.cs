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
}
