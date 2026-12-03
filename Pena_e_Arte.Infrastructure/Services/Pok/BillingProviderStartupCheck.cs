using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Infrastructure.Services.Pok;

/// <summary>
/// Refuses to start a misconfigured billing switch (W1 S2). <c>Billing:Provider</c> must be Stripe or Pok. In Pok mode
/// the active merchant and the three POK URLs must be set, and the URLs must be absolute https (POK can't call a
/// localhost webhook, and an owner sent to one would be stranded). The message names the missing key, never a value.
/// Stripe mode checks nothing else, so today's deployments start exactly as before.
/// </summary>
public static class BillingProviderStartupCheck
{
    public static void Ensure(IServiceProvider services)
    {
        IConfiguration config = services.GetRequiredService<IConfiguration>();
        string? raw = config[$"{BillingOptions.Section}:{nameof(BillingOptions.Provider)}"];
        if (raw is not null && BillingProviderSettings.ParseProvider(raw) is null)
            throw new InvalidOperationException("Billing:Provider must be 'Stripe' or 'Pok'.");

        IBillingProviderSettings settings = services.GetRequiredService<IBillingProviderSettings>();
        List<string> problems = Problems(settings);
        if (problems.Count > 0)
            throw new InvalidOperationException(
                "Billing:Provider is Pok but the POK Subscriptions settings are incomplete: " + string.Join("; ", problems) + ".");
    }

    /// <summary>The configuration problems in Pok mode (empty in Stripe mode or when everything is set).</summary>
    public static List<string> Problems(IBillingProviderSettings settings)
    {
        List<string> problems = [];
        if (settings.Provider != BillingProvider.Pok)
            return problems;

        if (settings.ActiveMerchantId is null)
            problems.Add("PokSubscriptions:ActiveMerchantId is empty");
        CheckUrl(settings.WebhookUrl, "PokSubscriptions:WebhookUrl (or Pok:WebhookCallbackBaseUrl)", problems);
        CheckUrl(settings.RedirectUrl, "PokSubscriptions:RedirectUrl (or App:BaseUrl)", problems);
        CheckUrl(settings.FailRedirectUrl, "PokSubscriptions:FailRedirectUrl (or App:BaseUrl)", problems);
        return problems;
    }

    private static void CheckUrl(string value, string key, List<string> problems)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) || uri.Scheme != Uri.UriSchemeHttps || uri.IsLoopback)
            problems.Add($"{key} must resolve to an absolute https URL that is not localhost");
    }
}
