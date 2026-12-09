using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Infrastructure.Services.Pok;

/// <summary>
/// Config section <c>Billing</c>. <c>Provider</c> = <c>Pok</c> or <c>None</c> (W9, 9 Dec 2026: Stripe billing removed).
/// There is no default outside Development: an environment must say which one it is
/// (<see cref="BillingProviderStartupCheck"/>). In Development a missing value reads as <c>None</c>.
/// </summary>
public class BillingOptions
{
    public const string Section = "Billing";

    /// <summary>Empty = not set.</summary>
    public string Provider { get; init; } = string.Empty;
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
    IAppSettings app,
    IHostEnvironment environment) : IBillingProviderSettings
{
    public const string WebhookPath = "/api/v1/webhooks/pok/subscriptions";
    public const string ReturnPath = "/billing/pok-return";

    public BillingProvider Provider => Resolve(billing.Value.Provider, environment.IsDevelopment())
        ?? throw new InvalidOperationException(BillingProviderStartupCheck.Refusal(billing.Value.Provider));

    public string? ActiveMerchantId =>
        string.IsNullOrWhiteSpace(pokSubscriptions.Value.ActiveMerchantId) ? null : pokSubscriptions.Value.ActiveMerchantId.Trim();

    public string SecretsPathPrefix => pokSubscriptions.Value.CredentialsPathPrefix.TrimEnd('/');

    public string WebhookUrl => Explicit(pokSubscriptions.Value.WebhookUrl) ?? Join(pok.Value.WebhookCallbackBaseUrl, WebhookPath);

    public string RedirectUrl => Explicit(pokSubscriptions.Value.RedirectUrl) ?? Join(AppBaseUrl(), ReturnPath);

    public string FailRedirectUrl => Explicit(pokSubscriptions.Value.FailRedirectUrl) ?? Join(AppBaseUrl(), ReturnPath + "?failed=1");

    /// <summary>
    /// The provider a configured value means. A missing or blank value is <see cref="BillingProvider.None"/> in
    /// Development only; anywhere else it is null (not valid), and so is any other text ("Stripe" included).
    /// </summary>
    public static BillingProvider? Resolve(string? value, bool isDevelopment) =>
        string.IsNullOrWhiteSpace(value)
            ? (isDevelopment ? BillingProvider.None : null)
            : ParseProvider(value);

    /// <summary>Case-insensitive; null for anything that is not one of the two names (empty and numbers included).</summary>
    public static BillingProvider? ParseProvider(string? value) =>
        Enum.TryParse(value?.Trim(), ignoreCase: true, out BillingProvider parsed) && Enum.IsDefined(parsed) && !int.TryParse(value, out _)
            ? parsed
            : null;

    private string AppBaseUrl() => app.BaseUrl;

    private static string? Explicit(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string Join(string? baseUrl, string path) =>
        string.IsNullOrWhiteSpace(baseUrl) ? string.Empty : baseUrl.Trim().TrimEnd('/') + path;
}
