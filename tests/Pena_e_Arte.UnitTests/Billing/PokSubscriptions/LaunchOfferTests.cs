using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Infrastructure.Services.Pok;
using Xunit;

namespace Pena_e_Arte.UnitTests.Billing.PokSubscriptions;

// W1 S5a: the launch-offer plans in the catalogue, the offer's end date, and the LaunchOffer setting.
public class LaunchOfferTests
{
    // ── Catalogue (O1, O2, R1) ────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("Solo", "ALL", 400, 4000)]
    [InlineData("Studio", "ALL", 900, 9000)]
    [InlineData("Studio Plus", "ALL", 1800, 18000)]
    [InlineData("Solo", "EUR", 4.40, 44)]
    [InlineData("Studio", "EUR", 9.80, 98)]
    [InlineData("Studio Plus", "EUR", 19.80, 198)]
    public void Each_offer_plan_has_the_decided_price(string tier, string currency, double monthly, double yearly)
    {
        Offer(tier, BillingInterval.Monthly, currency).Amount.Should().Be((decimal)monthly);
        Offer(tier, BillingInterval.Yearly, currency).Amount.Should().Be((decimal)yearly);
    }

    [Fact]
    public void Every_offer_plan_is_exactly_20_percent_of_its_standard_twin_and_yearly_is_10_times_monthly()
    {
        List<PokPlanDefinition> offers = PokPlanCatalog.All.Where(d => d.IsLaunchOffer).ToList();
        offers.Should().HaveCount(12);
        foreach (PokPlanDefinition offer in offers)
        {
            PokPlanDefinition standard = PokPlanCatalog.All.Single(d => !d.IsLaunchOffer && d.PlanId == offer.PlanId
                && d.Interval == offer.Interval && d.Currency == offer.Currency);
            offer.Amount.Should().Be(standard.Amount * 0.2m, because: offer.Name);
            decimal.Round(offer.Amount, 2).Should().Be(offer.Amount, because: "a POK price has at most 2 decimals");
        }

        foreach (PokPlanDefinition yearly in offers.Where(d => d.Interval == BillingInterval.Yearly))
        {
            decimal monthly = offers.Single(d => d.PlanId == yearly.PlanId && d.Currency == yearly.Currency
                && d.Interval == BillingInterval.Monthly).Amount;
            yearly.Amount.Should().Be(monthly * 10);
        }
    }

    [Fact]
    public void Offer_plans_are_named_for_POKs_checkout_and_are_never_founding_or_capped()
    {
        Offer("Studio Plus", BillingInterval.Monthly, "ALL").Name.Should().Be("TattooOS Studio Plus (monthly, launch offer)");
        Offer("Solo", BillingInterval.Yearly, "EUR").Name.Should().Be("TattooOS Solo (yearly, launch offer)");
        PokPlanCatalog.All.Where(d => d.IsLaunchOffer).Should().OnlyContain(d => !d.IsFounding && d.TotalCycles == null);
        // POK minimums: 100 ALL, 1 EUR.
        PokPlanCatalog.All.Where(d => d.IsLaunchOffer)
            .Should().OnlyContain(d => d.Currency == "ALL" ? d.Amount >= 100m : d.Amount >= 1m);
    }

    [Fact]
    public void Find_tells_an_offer_plan_from_its_standard_twin()
    {
        // ProvisionPokPlansHandler.Matches is internal; its IsLaunchOffer comparison is covered through behaviour in
        // ProvisionPokPlansHandlerTests (a merchant holding the old 15 gets only the 12 offer plans; a re-run creates none).
        PokPlanCatalog.Find(PokPlanCatalog.SoloPlanId, BillingInterval.Monthly, "all", false, isLaunchOffer: true)!
            .Amount.Should().Be(400m);
        PokPlanCatalog.Find(PokPlanCatalog.SoloPlanId, BillingInterval.Monthly, "ALL", false, isLaunchOffer: false)!
            .Amount.Should().Be(2000m);
    }

    [Fact]
    public void A_retired_offer_row_gets_an_offer_name()
    {
        PokPlanCatalog.RetiredName(PokPlanCatalog.StudioPlanId, BillingInterval.Yearly, false, null, isLaunchOffer: true)
            .Should().Be("TattooOS Studio (yearly, launch offer)");
        PokPlanCatalog.RetiredName(PokPlanCatalog.StudioPlanId, BillingInterval.Yearly, false, null)
            .Should().Be("TattooOS Studio (yearly)");
    }

    // ── End date (O3) ─────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(2027, 1, 16, "2027-02-15T23:00:00Z")] // CET: midnight 16 Feb in Tirana is 23:00 UTC the day before
    [InlineData(2027, 1, 31, "2027-02-28T23:00:00Z")] // no 31 Feb -> 1 Mar 00:00 Tirana
    [InlineData(2027, 3, 30, "2027-04-29T22:00:00Z")] // CEST: 30 Apr 00:00 Tirana
    [InlineData(2026, 12, 31, "2027-01-30T23:00:00Z")] // 31 Jan exists -> 31 Jan 00:00 Tirana
    [InlineData(2028, 1, 30, "2028-02-29T23:00:00Z")] // leap year: no 30 Feb -> 1 Mar
    [InlineData(2027, 2, 28, "2027-03-27T23:00:00Z")] // 28 Mar, the day DST starts at 02:00: midnight is still CET
    public void The_offer_ends_at_midnight_Tirana_one_month_after_launch(int year, int month, int day, string expectedUtc)
    {
        DateTime end = LaunchOfferEnd.FromLaunchDay(new DateOnly(year, month, day));

        end.Kind.Should().Be(DateTimeKind.Utc);
        end.ToString("yyyy-MM-ddTHH:mm:ssZ").Should().Be(expectedUtc);
    }

    // ── The setting ───────────────────────────────────────────────────────────────────────────────────────────

    private static readonly DateTime End = new(2027, 2, 15, 23, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Absent_setting_means_no_offer_at_any_time()
    {
        ILaunchOffer offer = LaunchOfferTestData.Off;

        offer.EndsAtUtc.Should().BeNull();
        offer.IsOpen(DateTime.MinValue.ToUniversalTime()).Should().BeFalse();
        offer.IsOpen(End.AddYears(-5)).Should().BeFalse();
    }

    [Fact]
    public void The_offer_is_open_before_the_instant_and_closed_at_and_after_it()
    {
        ILaunchOffer offer = LaunchOfferTestData.EndingAt(End);

        offer.EndsAtUtc.Should().Be(End);
        offer.EndsAtUtc!.Value.Kind.Should().Be(DateTimeKind.Utc);
        offer.IsOpen(End.AddTicks(-1)).Should().BeTrue();
        offer.IsOpen(End).Should().BeFalse();
        offer.IsOpen(End.AddSeconds(1)).Should().BeFalse();
        offer.PercentOff.Should().Be(80);
    }

    [Theory]
    [InlineData("2027-02-15T23:00:00")]        // no zone: would be read as machine-local time
    [InlineData("2027-02-15T23:00:00+01:00")]  // an offset, not UTC
    [InlineData("15/02/2027 23:00")]
    [InlineData("not a date")]
    public void A_set_end_that_is_not_a_Z_suffixed_UTC_instant_refuses_to_start(string value)
    {
        Action act = () => LaunchOfferStartupCheck.Ensure(Provider(new LaunchOfferSettings { EndsAtUtc = value }));

        act.Should().Throw<InvalidOperationException>().WithMessage("*LaunchOffer:EndsAtUtc*");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("2027-02-15T23:00:00Z")]
    public void Absent_or_well_formed_settings_start(string? value)
    {
        Action act = () => LaunchOfferStartupCheck.Ensure(Provider(new LaunchOfferSettings { EndsAtUtc = value }));

        act.Should().NotThrow();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    public void A_percent_off_outside_1_to_99_refuses_to_start(int percentOff)
    {
        Action act = () => LaunchOfferStartupCheck.Ensure(Provider(new LaunchOfferSettings { PercentOff = percentOff }));

        act.Should().Throw<InvalidOperationException>().WithMessage("*LaunchOffer:PercentOff*");
    }

    private static PokPlanDefinition Offer(string tier, BillingInterval interval, string currency) =>
        PokPlanCatalog.All.Single(d => d.IsLaunchOffer && d.Tier == tier && d.Interval == interval && d.Currency == currency);

    private static ServiceProvider Provider(LaunchOfferSettings settings)
    {
        ServiceCollection services = new();
        services.AddSingleton(Options.Create(settings));
        return services.BuildServiceProvider();
    }
}
