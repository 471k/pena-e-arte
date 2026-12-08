using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pena_e_Arte.Application.Billing.PokSubscriptions;

namespace Pena_e_Arte.Infrastructure.Services.Pok;

/// <summary>Config section <c>Billing:FirstMonthRefund</c> (W1 S4d). <c>Enabled</c>: false unless set (not a secret).</summary>
public class FirstMonthRefundSettings
{
    public const string Section = "Billing:FirstMonthRefund";

    public bool Enabled { get; init; }
}

/// <summary>Reads <see cref="FirstMonthRefundSettings"/>.</summary>
public sealed class FirstMonthRefund(IOptions<FirstMonthRefundSettings> options) : IFirstMonthRefund
{
    public bool Enabled => options.Value.Enabled;
}

public static class FirstMonthRefundRegistration
{
    /// <summary>Registers the settings and <see cref="IFirstMonthRefund"/> (off unless configured).</summary>
    public static IServiceCollection AddFirstMonthRefund(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<FirstMonthRefundSettings>(configuration.GetSection(FirstMonthRefundSettings.Section));
        services.AddSingleton<IFirstMonthRefund, FirstMonthRefund>();
        return services;
    }
}
