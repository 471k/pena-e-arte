using FluentAssertions;
using FluentValidation.Results;
using Pena_e_Arte.Application.Public.Queries;
using Pena_e_Arte.Application.Public.Validators;

namespace Pena_e_Arte.UnitTests.Public;

public class GetPortfolioFeedQueryValidatorTests
{
    private static ValidationResult Validate(string? sort, double? lat = null, double? lng = null) =>
        new GetPortfolioFeedQueryValidator().Validate(new GetPortfolioFeedQuery(lat, lng, 50, 1, Sort: sort));

    [Fact]
    public void No_sort_newest_and_nearest_with_a_location_are_valid()
    {
        Validate(null).IsValid.Should().BeTrue();
        Validate("newest").IsValid.Should().BeTrue();
        Validate("nearest", 41.33, 19.82).IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData("sideways")]
    [InlineData("NEWEST")]
    [InlineData("")]
    public void Any_other_sort_is_refused_without_repeating_it(string sort)
    {
        ValidationResult result = Validate(sort, 41.33, 19.82);

        result.Errors.Should().ContainSingle().Which.ErrorMessage.Should().Be("Sort must be \"newest\" or \"nearest\".");
    }

    [Theory]
    [InlineData(null, null, 2)]
    [InlineData(41.33, null, 1)]
    [InlineData(null, 19.82, 1)]
    public void Nearest_needs_both_coordinates(double? lat, double? lng, int errors) =>
        Validate("nearest", lat, lng).Errors.Should().HaveCount(errors);
}
