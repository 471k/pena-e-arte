using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Infrastructure.Services.Pok;
using Xunit;

namespace Pena_e_Arte.UnitTests.Architecture;

/// <summary>
/// The launch offer's end in production is a hand-written line in the production overlay
/// (<c>LaunchOffer__EndsAtUtc</c>). The rule for it lives in code: <see cref="LaunchOfferEnd.FromLaunchDay"/>, 00:00
/// Europe/Tirane one month after the day production started billing through POK. This reads the line from the manifest
/// and checks it against the rule, so the value cannot be edited to something the rule does not give, and a value the
/// API would refuse at start-up fails here instead of in a deploy.
/// </summary>
public class LaunchOfferProductionSettingTests
{
    /// <summary>The day production started billing through POK (PR #531 went live), as a Tirana date.</summary>
    private static readonly DateOnly LaunchDayTirane = new(2026, 12, 8);

    [Fact]
    public void The_production_end_is_the_one_the_rule_gives_for_the_launch_day()
    {
        DateTime? end = new LaunchOfferSettings { EndsAtUtc = ReadProductionEnd() }.ParseEndsAtUtc();

        end.Should().Be(LaunchOfferEnd.FromLaunchDay(LaunchDayTirane));
        end!.Value.Kind.Should().Be(DateTimeKind.Utc);
    }

    [Fact]
    public void The_offer_is_open_through_its_last_day_in_Tirana_and_closed_from_midnight()
    {
        ILaunchOffer offer = new LaunchOffer(Options.Create(new LaunchOfferSettings { EndsAtUtc = ReadProductionEnd() }));
        TimeZoneInfo tirane = TimeZoneInfo.FindSystemTimeZoneById(LaunchOfferEnd.TiraneTimeZoneId);
        DateOnly lastDay = LaunchDayTirane.AddMonths(1).AddDays(-1);

        DateTime lastMinute = TimeZoneInfo.ConvertTimeToUtc(
            lastDay.ToDateTime(new TimeOnly(23, 59), DateTimeKind.Unspecified), tirane);
        DateTime midnightAfter = TimeZoneInfo.ConvertTimeToUtc(
            lastDay.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified), tirane);

        offer.IsOpen(lastMinute).Should().BeTrue("the page names this day as the offer's last day");
        offer.IsOpen(midnightAfter).Should().BeFalse();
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
