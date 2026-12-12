using FluentAssertions;
using Pena_e_Arte.Application.Platform.Revenue;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.UnitTests.Platform;

// B9 (8 Dec 2026): the euro total of a figure that exists in euros and in lek.
public class MrrEuroTotalTests
{
    private static ExchangeRateSnapshot Rate(decimal lekPerEuro, bool isStale = false) =>
        new(lekPerEuro, new DateOnly(2026, 12, 7), "BoA-Fix", isStale);

    [Fact]
    public void LekToEuro_DividesByLekPerEuro_AndRoundsOnceToTheCent()
    {
        MrrEuroTotal.LekToEuro(4_500m, 96.5m).Should().Be(46.63m); // 46.6321...
        MrrEuroTotal.LekToEuro(2_000m, 100m).Should().Be(20m);
        MrrEuroTotal.LekToEuro(0m, 96.5m).Should().Be(0m);
    }

    [Fact]
    public void EuroToLek_MultipliesAndRoundsOnceToTwoPlaces_AHalfAwayFromZero()
    {
        MrrEuroTotal.EuroToLek(22m, 89.40m).Should().Be(1_966.80m);
        MrrEuroTotal.EuroToLek(0.03m, 50.5m).Should().Be(1.52m); // 1.515
        MrrEuroTotal.EuroToLek(0.01m, 12.5m).Should().Be(0.13m); // 0.125: banker's rounding would give 0.12
        MrrEuroTotal.LekOf(22m, 2_000m, 89.40m).Should().Be(3_966.80m);
    }

    [Fact]
    public void LekToEuro_RoundsAHalfCentAwayFromZero_NotToTheEvenDigit()
    {
        // 1.125 euros exactly: banker's rounding would give 1.12.
        MrrEuroTotal.LekToEuro(112.5m, 100m).Should().Be(1.13m);
    }

    [Fact]
    public void Of_AddsTheEuroPartToTheConvertedLekPart()
    {
        MrrEuroTotal.Of(29m, 4_500m, 96.5m).Should().Be(75.63m);
        MrrEuroTotal.Of(29m, 0m, 96.5m).Should().Be(29m, "with no lek the total is the euro figure, whatever the rate");
    }

    [Fact]
    public void IsUsable_TrueForAStoredRateAboveZero_StaleOrNot()
    {
        MrrEuroTotal.IsUsable(Rate(96.5m)).Should().BeTrue();
        MrrEuroTotal.IsUsable(Rate(96.5m, isStale: true)).Should().BeTrue("a stale rate converts; the page names its date");
    }

    [Fact]
    public void IsUsable_FalseWhenNoRateIsStored_OrItCannotDivide()
    {
        MrrEuroTotal.IsUsable(null).Should().BeFalse();
        MrrEuroTotal.IsUsable(Rate(0m)).Should().BeFalse();
        MrrEuroTotal.IsUsable(Rate(-1m)).Should().BeFalse();
    }
}
