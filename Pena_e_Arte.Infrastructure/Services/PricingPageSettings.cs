using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pena_e_Arte.Application.Public;

namespace Pena_e_Arte.Infrastructure.Services;

/// <summary>Config section <c>Pricing</c> (D29 step 1). <c>ShowCancelExportLine</c>: false unless set (not a secret).</summary>
public class PricingPageOptions
{
    public const string Section = "Pricing";

    public bool ShowCancelExportLine { get; init; }
}

/// <summary>Reads <see cref="PricingPageOptions"/>.</summary>
public sealed class PricingPageSettings(IOptions<PricingPageOptions> options) : IPricingPageSettings
{
    public bool ShowCancelExportLine => options.Value.ShowCancelExportLine;
}

public static class PricingPageRegistration
{
    /// <summary>Registers the options and <see cref="IPricingPageSettings"/> (everything off unless configured).</summary>
    public static IServiceCollection AddPricingPage(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<PricingPageOptions>(configuration.GetSection(PricingPageOptions.Section));
        services.AddSingleton<IPricingPageSettings, PricingPageSettings>();
        return services;
    }
}
