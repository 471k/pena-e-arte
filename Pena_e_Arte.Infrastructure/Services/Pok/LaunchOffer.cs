using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pena_e_Arte.Application.Billing.PokSubscriptions;

namespace Pena_e_Arte.Infrastructure.Services.Pok;

/// <summary>
/// Config section <c>LaunchOffer</c> (W1 S5a). <c>EndsAtUtc</c>: an ISO 8601 UTC instant with a <c>Z</c> suffix
/// (e.g. <c>2027-02-15T23:00:00Z</c>); absent or empty = no offer. Kept as text and parsed here, because the default
/// binder turns a "Z" time into machine-local time. <c>PercentOff</c>: shown next to the offer prices (default 80).
/// </summary>
public class LaunchOfferSettings
{
    public const string Section = "LaunchOffer";

    public string? EndsAtUtc { get; init; }

    public int PercentOff { get; init; } = 80;

    /// <summary>S5b: the move of offer subscribers to the standard price after the offer. False unless set (Phi's go,
    /// after Legal's notice text L14); false in appsettings.json and in no overlay.</summary>
    public bool StepUpEnabled { get; init; }

    /// <summary>The parsed end, or null when not set. Throws on a value that isn't a Z-suffixed UTC instant.</summary>
    public DateTime? ParseEndsAtUtc()
    {
        if (string.IsNullOrWhiteSpace(EndsAtUtc))
            return null;

        string raw = EndsAtUtc.Trim();
        if (!raw.EndsWith('Z')
            || !DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime parsed)
            || parsed.Kind != DateTimeKind.Utc)
        {
            throw new InvalidOperationException(
                "LaunchOffer:EndsAtUtc must be an ISO 8601 UTC instant ending in 'Z' (for example 2027-02-15T23:00:00Z).");
        }

        return parsed;
    }
}

/// <summary>Reads <see cref="LaunchOfferSettings"/> (validated at startup by <see cref="LaunchOfferStartupCheck"/>).</summary>
public sealed class LaunchOffer(IOptions<LaunchOfferSettings> options) : ILaunchOffer
{
    public DateTime? EndsAtUtc => options.Value.ParseEndsAtUtc();

    public int PercentOff => options.Value.PercentOff;

    public bool IsOpen(DateTime nowUtc) => EndsAtUtc is { } end && nowUtc < end;
}

/// <summary>Reads <see cref="LaunchOfferSettings.StepUpEnabled"/> (S5b; false unless set).</summary>
public sealed class LaunchOfferStepUpSwitch(IOptions<LaunchOfferSettings> options) : ILaunchOfferStepUpSwitch
{
    public bool Enabled => options.Value.StepUpEnabled;
}

/// <summary>
/// Refuses to start with a malformed launch-offer setting (W1 S5a): a set <c>LaunchOffer:EndsAtUtc</c> must be a
/// Z-suffixed UTC instant, and <c>PercentOff</c> must be 1-99 (it is shown publicly). Nothing is required: absent =
/// no offer, so every deployment without the setting starts exactly as before.
/// </summary>
public static class LaunchOfferStartupCheck
{
    public static void Ensure(IServiceProvider services)
    {
        LaunchOfferSettings settings = services.GetRequiredService<IOptions<LaunchOfferSettings>>().Value;
        settings.ParseEndsAtUtc();
        if (settings.PercentOff is < 1 or > 99)
            throw new InvalidOperationException("LaunchOffer:PercentOff must be between 1 and 99.");
    }

    /// <summary>Registers the settings and <see cref="ILaunchOffer"/>.</summary>
    public static IServiceCollection AddLaunchOffer(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<LaunchOfferSettings>(configuration.GetSection(LaunchOfferSettings.Section));
        services.AddSingleton<ILaunchOffer, LaunchOffer>();
        return services;
    }
}
