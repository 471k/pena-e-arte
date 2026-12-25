using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pena_e_Arte.Application.Legal;

namespace Pena_e_Arte.Infrastructure.Services.Legal;

/// <summary>
/// Config section <c>PolicyNotice</c> (PRIVACY-NOTICE). <c>EffectiveDate</c>: <c>yyyy-MM-dd</c>, a date in Tirana; absent or
/// empty = switched off. Set in no overlay until Phi gives the date.
/// </summary>
public class PolicyNoticeOptions
{
    public const string Section = "PolicyNotice";
    public const string DateFormat = "yyyy-MM-dd";

    public string? EffectiveDate { get; init; }

    public bool EmailsEnabled { get; init; }

    public int MaxEmailsPerDay { get; init; } = 40;

    public int PlatformDailyCeiling { get; init; } = 60;

    /// <summary>The parsed date, or null when not set. Throws on anything else.</summary>
    public DateOnly? ParseEffectiveDate()
    {
        if (string.IsNullOrWhiteSpace(EffectiveDate))
            return null;

        return DateOnly.TryParseExact(EffectiveDate.Trim(), DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date)
            ? date
            : throw new InvalidOperationException(
                $"PolicyNotice:EffectiveDate must be a date written as {DateFormat} (for example 2027-01-20).");
    }
}

/// <summary>Reads <see cref="PolicyNoticeOptions"/> (checked at startup by <see cref="PolicyNoticeStartupCheck"/>).</summary>
public sealed class PolicyNoticeSettings(IOptions<PolicyNoticeOptions> options) : IPolicyNoticeSettings
{
    public DateOnly? EffectiveDate => options.Value.ParseEffectiveDate();

    public bool EmailsEnabled => options.Value.EmailsEnabled;

    public int MaxEmailsPerDay => options.Value.MaxEmailsPerDay;

    public int PlatformDailyCeiling => options.Value.PlatformDailyCeiling;
}

/// <summary>
/// Refuses to start on a setting that can't be meant. A date that is close or past is fine: the server has to start again
/// after the change day too, and the job itself decides whether there is still time to send.
/// </summary>
public static class PolicyNoticeStartupCheck
{
    public static void Ensure(IServiceProvider services)
    {
        PolicyNoticeOptions options = services.GetRequiredService<IOptions<PolicyNoticeOptions>>().Value;
        DateOnly? date = options.ParseEffectiveDate();
        if (options.EmailsEnabled && date is null)
            throw new InvalidOperationException("PolicyNotice:EmailsEnabled needs PolicyNotice:EffectiveDate.");
        if (options.MaxEmailsPerDay < 1)
            throw new InvalidOperationException("PolicyNotice:MaxEmailsPerDay must be at least 1.");
        if (options.PlatformDailyCeiling < 0)
            throw new InvalidOperationException("PolicyNotice:PlatformDailyCeiling can't be negative (0 = no ceiling).");
    }

    /// <summary>Registers the settings and <see cref="IPolicyNoticeSettings"/>.</summary>
    public static IServiceCollection AddPolicyNotice(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<PolicyNoticeOptions>(configuration.GetSection(PolicyNoticeOptions.Section));
        services.AddSingleton<IPolicyNoticeSettings, PolicyNoticeSettings>();
        return services;
    }
}
