using FluentAssertions;
using Pena_e_Arte.Application.Search;

namespace Pena_e_Arte.UnitTests.Common;

// PB4: q is 2 to 64 characters, counted without the spaces around it.
public class QuickSearchValidatorTests
{
    private readonly QuickSearchValidator _sut = new();

    [Theory]
    [InlineData("an")]
    [InlineData("  an  ")]
    [InlineData("ana kola")]
    public void Accepts(string q) =>
        _sut.Validate(new QuickSearchQuery(q)).IsValid.Should().BeTrue();

    [Theory]
    [InlineData("")]
    [InlineData("a")]
    [InlineData(" a ")]
    [InlineData("    ")]
    public void RefusesFewerThanTwoCharacters(string q) =>
        _sut.Validate(new QuickSearchQuery(q)).Errors.Should().ContainSingle()
            .Which.ErrorMessage.Should().Be("Type at least 2 characters to search.");

    [Fact]
    public void AcceptsSixtyFour_RefusesSixtyFive()
    {
        _sut.Validate(new QuickSearchQuery(new string('a', 64))).IsValid.Should().BeTrue();
        _sut.Validate(new QuickSearchQuery(new string('a', 65))).Errors.Should().ContainSingle()
            .Which.ErrorMessage.Should().Be("Search for at most 64 characters.");
    }

    [Fact]
    public void RefusesNull() =>
        _sut.Validate(new QuickSearchQuery(null!)).IsValid.Should().BeFalse();
}
