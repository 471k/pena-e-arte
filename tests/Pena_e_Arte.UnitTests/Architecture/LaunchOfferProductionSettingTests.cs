using System.Globalization;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Infrastructure.Services.Pok;
using Xunit;

namespace Pena_e_Arte.UnitTests.Architecture;

/// <summary>
/// The launch offer's end in production is a hand-written line in the production overlay
/// (<c>LaunchOffer__EndsAtUtc</c>). It is an approved day, not the one the default rule gives. This reads the line from
/// the manifest and checks it against that day, so neither the setting nor the Terms can move without the other, and a
/// value the API would refuse at start-up fails here instead of in a deploy.
/// </summary>
public class LaunchOfferProductionSettingTests
{
    /// <summary>The offer's last day in Tirana, approved by Phi and Legal on 24 Dec 2026 (LAUNCH-OFFER-END). It is an
    /// exception to <see cref="LaunchOfferEnd.FromLaunchDay"/>, which gave 7 January. The Terms name the same day.</summary>
    private static readonly DateOnly ApprovedLastDayTirane = new(2027, 1, 25);

    [Fact]
    public void The_production_end_is_midnight_after_the_approved_last_day()
    {
        TimeZoneInfo tirane = TimeZoneInfo.FindSystemTimeZoneById(LaunchOfferEnd.TiraneTimeZoneId);
        DateTime midnightAfter = TimeZoneInfo.ConvertTimeToUtc(
            ApprovedLastDayTirane.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified), tirane);

        DateTime? end = new LaunchOfferSettings { EndsAtUtc = ReadProductionEnd() }.ParseEndsAtUtc();

        end.Should().Be(midnightAfter);
        end.Should().Be(new DateTime(2027, 1, 25, 23, 0, 0, DateTimeKind.Utc));
        end!.Value.Kind.Should().Be(DateTimeKind.Utc);
    }

    [Fact]
    public void The_offer_is_open_through_its_last_day_in_Tirana_and_closed_from_midnight()
    {
        ILaunchOffer offer = new LaunchOffer(Options.Create(new LaunchOfferSettings { EndsAtUtc = ReadProductionEnd() }));
        TimeZoneInfo tirane = TimeZoneInfo.FindSystemTimeZoneById(LaunchOfferEnd.TiraneTimeZoneId);
        DateOnly lastDay = ApprovedLastDayTirane;

        DateTime lastMinute = TimeZoneInfo.ConvertTimeToUtc(
            lastDay.ToDateTime(new TimeOnly(23, 59), DateTimeKind.Unspecified), tirane);
        DateTime midnightAfter = TimeZoneInfo.ConvertTimeToUtc(
            lastDay.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified), tirane);

        offer.IsOpen(lastMinute).Should().BeTrue("the page names this day as the offer's last day");
        offer.IsOpen(midnightAfter).Should().BeFalse();
    }

    [Fact]
    public void The_terms_name_the_same_last_day_as_the_setting()
    {
        string terms = File.ReadAllText(Path.Combine(
            FindRepoRoot(), "frontend", "src", "features", "public", "legal", "platformTermsContent.ts"));

        terms.Should().Contain($"subscribe by {ApprovedLastDayTirane.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)}");
    }

    private static string ReadProductionEnd()
    {
        string path = Path.Combine(FindRepoRoot(), "k8s", "overlays", "production", "api-config-patch.yaml");
        Match match = Regex.Match(File.ReadAllText(path), @"^\s{2}LaunchOffer__EndsAtUtc:\s*""([^""]+)""", RegexOptions.Multiline);
        match.Success.Should().BeTrue("the production overlay should set LaunchOffer__EndsAtUtc");
        return match.Groups[1].Value;
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "Pena_e_Arte.Application")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repo root not found.");
    }
}
