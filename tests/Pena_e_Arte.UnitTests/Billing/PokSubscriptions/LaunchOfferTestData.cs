using System.Globalization;
using Microsoft.Extensions.Options;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Infrastructure.Services.Pok;

namespace Pena_e_Arte.UnitTests.Billing.PokSubscriptions;

/// <summary>W1 S5a: the real <see cref="LaunchOffer"/> over in-memory settings, so the tests exercise its open/closed rule.</summary>
internal static class LaunchOfferTestData
{
    /// <summary>No <c>LaunchOffer:EndsAtUtc</c>: the offer is off everywhere (every deployment today).</summary>
    public static ILaunchOffer Off { get; } = new LaunchOffer(Options.Create(new LaunchOfferSettings()));

    /// <summary>An offer configured to end at <paramref name="endsAtUtc"/>, written the way the config carries it ("...Z").</summary>
    public static ILaunchOffer EndingAt(DateTime endsAtUtc, int percentOff = 80) =>
        new LaunchOffer(Options.Create(new LaunchOfferSettings
        {
            EndsAtUtc = endsAtUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            PercentOff = percentOff,
        }));
}
