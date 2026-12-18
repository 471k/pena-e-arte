using FluentAssertions;
using FluentValidation.Results;
using Pena_e_Arte.Application.Public.Queries;
using Pena_e_Arte.Application.Public.Validators;
using Xunit;

namespace Pena_e_Arte.UnitTests.Public;

// REDESIGN-INK P2: the anonymous suggestions endpoint reads 2 to 60 characters, trimmed, and its messages never
// repeat what was typed (the search text stays out of responses and logs).
public class GetSearchSuggestionsValidatorTests
{
    private static readonly GetSearchSuggestionsValidator Validator = new();

    [Theory]
    [InlineData("ta")]
    [InlineData("tirana")]
    [InlineData("  ana  ")]
    [InlineData("Japonez në Durrës")]
    public void Accepts_two_to_sixty_characters(string q) =>
        Validator.Validate(new GetSearchSuggestionsQuery(q)).IsValid.Should().BeTrue();

    [Fact]
    public void Accepts_exactly_sixty_characters() =>
        Validator.Validate(new GetSearchSuggestionsQuery(new string('a', 60))).IsValid.Should().BeTrue();

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("t")]
    [InlineData("  t  ")]
    public void Rejects_fewer_than_two_characters_once_trimmed(string q) =>
        Validator.Validate(new GetSearchSuggestionsQuery(q)).IsValid.Should().BeFalse();

    [Fact]
    public void Rejects_sixty_one_characters() =>
        Validator.Validate(new GetSearchSuggestionsQuery(new string('a', 61))).IsValid.Should().BeFalse();

    [Fact]
    public void An_empty_search_gets_one_message_and_no_message_repeats_the_text()
    {
        Validator.Validate(new GetSearchSuggestionsQuery("")).Errors.Should().ContainSingle();
        ValidationResult result = Validator.Validate(new GetSearchSuggestionsQuery("q" + new string('z', 70)));
        result.Errors.Should().ContainSingle().Which.ErrorMessage.Should().NotContain("zzz");
    }

    [Theory]
    [InlineData("Çela", "cela")]
    [InlineData("  ANA   Ëndrra ", "ana endrra")]
    [InlineData("Durrës", "durres")]
    public void Fold_lowers_drops_accents_and_collapses_spaces(string text, string folded) =>
        GetSearchSuggestionsHandler.Fold(text).Should().Be(folded);
}
