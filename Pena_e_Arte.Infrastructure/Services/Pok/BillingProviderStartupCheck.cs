using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Infrastructure.Services.Pok;

/// <summary>
/// Refuses to start a misconfigured billing switch. <c>Billing:Provider</c> must be <c>Pok</c> or <c>None</c>
/// (W9, 9 Dec 2026: "Stripe" is no longer a value and is refused like any other text).
/// <para>A missing value is refused too, except in Development, where it reads as <c>None</c>: an environment that
/// forgot the setting must not come up silently with no way to pay.</para>
/// <para>In Pok mode the active merchant and the three POK URLs must be set, and the URLs must be absolute https (POK
/// can't call a localhost webhook, and an owner sent to one would be stranded). The message names the missing key,
/// never a value. None mode checks nothing else.</para>
/// </summary>
public static class BillingProviderStartupCheck
{
    public const string ValidValues = "'Pok' (studios pay their plan through POK Subscriptions) or 'None' (no paid checkout in this environment)";

    public static void Ensure(IServiceProvider services)
    {
        IConfiguration config = services.GetRequiredService<IConfiguration>();
        IHostEnvironment environment = services.GetRequiredService<IHostEnvironment>();
        string? raw = config[$"{BillingOptions.Section}:{nameof(BillingOptions.Provider)}"];
        if (BillingProviderSettings.Resolve(raw, environment.IsDevelopment()) is null)
            throw new InvalidOperationException(Refusal(raw));

        IBillingProviderSettings settings = services.GetRequiredService<IBillingProviderSettings>();
        List<string> problems = Problems(settings);
        if (problems.Count > 0)
            throw new InvalidOperationException(
                "Billing:Provider is Pok but the POK Subscriptions settings are incomplete: " + string.Join("; ", problems) + ".");
    }

    /// <summary>Why a configured value is refused. Names the two valid values; the refused text is not echoed.</summary>
    public static string Refusal(string? raw) =>
        string.IsNullOrWhiteSpace(raw)
            ? $"Billing:Provider is not set. Set it to {ValidValues}."
            : $"Billing:Provider has a value that is not valid. Set it to {ValidValues}. Stripe billing was removed.";

    /// <summary>The configuration problems in Pok mode (empty in None mode or when everything is set).</summary>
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
