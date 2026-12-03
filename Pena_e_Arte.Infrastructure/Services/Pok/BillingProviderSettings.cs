using Microsoft.Extensions.Options;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Infrastructure.Services.Pok;

/// <summary>Config section <c>Billing</c> (W1 S2). <c>Provider</c> = <c>Stripe</c> (default) or <c>Pok</c>.</summary>
public class BillingOptions
{
    public const string Section = "Billing";

    public string Provider { get; init; } = nameof(BillingProvider.Stripe);
}

/// <summary>
/// Resolves the billing switch and the POK URLs. An explicit <c>PokSubscriptions:*Url</c> wins (a tunnel in a local
/// test); otherwise the URLs come from the hosts this environment already has: the webhook from
/// <c>Pok:WebhookCallbackBaseUrl</c> (the same public host the deposit webhook uses) and the owner's return page from
/// <c>App:BaseUrl</c>. An empty result means "not resolvable here"; <see cref="BillingProviderStartupCheck"/> refuses
/// to start in Pok mode then.
/// </summary>
public sealed class BillingProviderSettings(
    IOptions<BillingOptions> billing,
    IOptions<PokSubscriptionOptions> pokSubscriptions,
    IOptions<PokOptions> pok,
    IAppSettings app) : IBillingProviderSettings
{
    public const string WebhookPath = "/api/v1/webhooks/pok/subscriptions";
    public const string ReturnPath = "/billing/pok-return";

    public BillingProvider Provider => ParseProvider(billing.Value.Provider)
        ?? throw new InvalidOperationException("Billing:Provider must be Stripe or Pok.");

    public string? ActiveMerchantId =>
        string.IsNullOrWhiteSpace(pokSubscriptions.Value.ActiveMerchantId) ? null : pokSubscriptions.Value.ActiveMerchantId.Trim();

    public string SecretsPathPrefix => pokSubscriptions.Value.CredentialsPathPrefix.TrimEnd('/');

    public string WebhookUrl => Explicit(pokSubscriptions.Value.WebhookUrl) ?? Join(pok.Value.WebhookCallbackBaseUrl, WebhookPath);

    public string RedirectUrl => Explicit(pokSubscriptions.Value.RedirectUrl) ?? Join(AppBaseUrl(), ReturnPath);

    public string FailRedirectUrl => Explicit(pokSubscriptions.Value.FailRedirectUrl) ?? Join(AppBaseUrl(), ReturnPath + "?failed=1");

    /// <summary>Case-insensitive; null for anything else (empty included, which is not the same as the default).</summary>
    public static BillingProvider? ParseProvider(string? value) =>
        Enum.TryParse(value?.Trim(), ignoreCase: true, out BillingProvider parsed) && Enum.IsDefined(parsed) && !int.TryParse(value, out _)
            ? parsed
            : null;

    private string AppBaseUrl() => app.BaseUrl;

    private static string? Explicit(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string Join(string? baseUrl, string path) =>
        string.IsNullOrWhiteSpace(baseUrl) ? string.Empty : baseUrl.Trim().TrimEnd('/') + path;
}
