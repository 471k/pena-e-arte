using FluentAssertions;
using FluentValidation.Results;
using Pena_e_Arte.Application.Studios.Validators;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Studios;

// SIGNUP-CLEANUP (21 Dec 2026): these were RegisterStudioValidatorTests. RegisterStudioValidator (POST /studios/register's
// command validator) is gone; the rules were always RegisterStudioRequestValidator's, which the owner sign-up still uses.
public class RegisterStudioRequestValidatorTests
{
    private readonly RegisterStudioRequestValidator _sut = new();

    [Fact]
    public void Validate_ValidCommand_IsValid()
    {
        _sut.ShouldBeValid(ValidCommand());
    }

    [Fact]
    public void Validate_EmptyName_FailsOnName()
    {
        _sut.ShouldFailOn(Command("", "my-studio", "Lisbon", 38.7, -9.1), "Name");
    }

    [Fact]
    public void Validate_NameExceedsMaxLength_FailsOnName()
    {
        _sut.ShouldFailOn(Command(new('x', 201), "my-studio", "Lisbon", 38.7, -9.1), "Name");
    }

    [Fact]
    public void Validate_EmptySlug_FailsOnSlug()
    {
        _sut.ShouldFailOn(Command("Studio", "", "Lisbon", 38.7, -9.1), "Slug");
    }

    [Fact]
    public void Validate_SlugExceedsMaxLength_FailsOnSlug()
    {
        _sut.ShouldFailOn(Command("Studio", new('a', 101), "Lisbon", 38.7, -9.1), "Slug");
    }

    [Theory]
    [InlineData("My Studio")]
    [InlineData("UPPERCASE")]
    [InlineData("slug_underscores")]
    [InlineData("slug@special")]
    public void Validate_SlugWithInvalidCharacters_FailsOnSlug(string slug)
    {
        _sut.ShouldFailOn(Command("Studio", slug, "Lisbon", 38.7, -9.1), "Slug");
    }

    [Theory]
    [InlineData("valid-slug")]
    [InlineData("slug123")]
    [InlineData("my-studio-2")]
    public void Validate_SlugWithValidCharacters_DoesNotFailOnSlug(string slug)
    {
        ValidationResult result = _sut.Validate(Command("Studio", slug, "Lisbon", 38.7, -9.1));
        result.Errors.Should().NotContain(e => e.PropertyName == "Slug");
    }

    [Fact]
    public void Validate_EmptyCity_FailsOnCity()
    {
        _sut.ShouldFailOn(Command("Studio", "my-studio", "", 38.7, -9.1), "City");
    }

    [Fact]
    public void Validate_CityExceedsMaxLength_FailsOnCity()
    {
        _sut.ShouldFailOn(Command("Studio", "my-studio", new('x', 101), 38.7, -9.1), "City");
    }

    [Theory]
    [InlineData(-91.0)]
    [InlineData(91.0)]
    public void Validate_LatitudeOutOfRange_FailsOnLatitude(double lat)
    {
        _sut.ShouldFailOn(Command("Studio", "my-studio", "Lisbon", lat, -9.1), "Latitude");
    }

    [Theory]
    [InlineData(-90.0)]
    [InlineData(0.0)]
    [InlineData(90.0)]
    public void Validate_LatitudeAtBoundaries_DoesNotFailOnLatitude(double lat)
    {
        ValidationResult result = _sut.Validate(Command("Studio", "my-studio", "Lisbon", lat, -9.1));
        result.Errors.Should().NotContain(e => e.PropertyName == "Latitude");
    }

    [Theory]
    [InlineData(-181.0)]
    [InlineData(181.0)]
    public void Validate_LongitudeOutOfRange_FailsOnLongitude(double lon)
    {
        _sut.ShouldFailOn(Command("Studio", "my-studio", "Lisbon", 38.7, lon), "Longitude");
    }

    [Theory]
    [InlineData(-180.0)]
    [InlineData(0.0)]
    [InlineData(180.0)]
    public void Validate_LongitudeAtBoundaries_DoesNotFailOnLongitude(double lon)
    {
        ValidationResult result = _sut.Validate(Command("Studio", "my-studio", "Lisbon", 38.7, lon));
        result.Errors.Should().NotContain(e => e.PropertyName == "Longitude");
    }

    [Fact]
    public void Validate_EmptyOwnerEmail_FailsOnOwnerEmail()
    {
        _sut.ShouldFailOn(Command("Studio", "my-studio", "Lisbon", 38.7, -9.1, ""), "OwnerEmail");
    }

    [Fact]
    public void Validate_InvalidOwnerEmail_FailsOnOwnerEmail()
    {
        _sut.ShouldFailOn(Command("Studio", "my-studio", "Lisbon", 38.7, -9.1, "not-an-email"), "OwnerEmail");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_NoNipt_IsValid(string? nipt)
    {
        _sut.ShouldBeValid(
            Command("Studio", "my-studio", "Lisbon", 38.7, -9.1, "owner@example.com", nipt));
    }

    [Theory]
    [InlineData("L0123456")]
    [InlineData("10123456789")]
    public void Validate_NiptGivenInTheWrongFormat_SaysWhichFormat(string nipt)
    {
        ValidationResult result = _sut.Validate(
            Command("Studio", "my-studio", "Lisbon", 38.7, -9.1, "owner@example.com", nipt));

        result.Errors.Should().Contain(e => e.PropertyName == "Nipt" &&
            e.ErrorMessage == "NIPT must be 10 characters: a letter, 8 digits, then a letter (e.g. L01234567A).");
    }

    [Theory]
    [InlineData("L0123456A")]    // 9 chars
    [InlineData("L012345678A")]  // 11 chars
    [InlineData("0101234567A")]  // starts with digit
    [InlineData("L01234567")]    // missing trailing letter
    public void Validate_MalformedNipt_FailsOnNipt(string nipt)
    {
        _sut.ShouldFailOn(
            Command("Studio", "my-studio", "Lisbon", 38.7, -9.1, "owner@example.com", nipt), "Nipt");
    }

    [Fact]
    public void Validate_ValidNiptLowercase_IsValid()
    {
        ValidationResult result = _sut.Validate(
            Command("Studio", "my-studio", "Lisbon", 38.7, -9.1, "owner@example.com", "l01234567a"));
        result.Errors.Should().NotContain(e => e.PropertyName == "Nipt");
    }

    [Fact]
    public void Validate_EmptyAddressLine1_FailsOnAddressLine1()
    {
        _sut.ShouldFailOn(
            Command("Studio", "my-studio", "Lisbon", 38.7, -9.1, "owner@example.com", "L01234567A", ""),
            "AddressLine1");
    }

    [Fact]
    public void Validate_AddressLine1ExceedsMaxLength_FailsOnAddressLine1()
    {
        _sut.ShouldFailOn(
            Command("Studio", "my-studio", "Lisbon", 38.7, -9.1, "owner@example.com", "L01234567A", new('x', 301)),
            "AddressLine1");
    }

    [Fact]
    public void Validate_AddressLine2ExceedsMaxLength_FailsOnAddressLine2()
    {
        RegisterStudioRequest cmd = ValidCommand() with { AddressLine2 = new('x', 151) };
        _sut.ShouldFailOn(cmd, "AddressLine2");
    }

    [Fact]
    public void Validate_PostalCodeExceedsMaxLength_FailsOnPostalCode()
    {
        RegisterStudioRequest cmd = ValidCommand() with { PostalCode = new('x', 21) };
        _sut.ShouldFailOn(cmd, "PostalCode");
    }

    [Fact]
    public void Validate_OmittedAddressLine2AndPostalCode_AreValid()
    {
        ValidationResult result = _sut.Validate(ValidCommand());
        result.Errors.Should().NotContain(e =>
            e.PropertyName == "AddressLine2" || e.PropertyName == "PostalCode");
    }

    [Theory]
    [InlineData("Europe/Lisbon")]
    [InlineData("Europe/Tirane")]
    [InlineData("America/New_York")]
    public void Validate_RealIanaTimezone_IsValid(string timezone)
    {
        RegisterStudioRequest cmd = ValidCommand() with { Timezone = timezone };

        _sut.ShouldBeValid(cmd);
    }

    [Theory]
    [InlineData("Mars/Olympus_Mons")]
    [InlineData("not a zone")]
    public void Validate_UnknownTimezone_FailsOnTimezone(string timezone)
    {
        RegisterStudioRequest cmd = ValidCommand() with { Timezone = timezone };

        _sut.ShouldFailOn(cmd, "Timezone");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_OmittedOrBlankTimezone_IsValid(string? timezone)
    {
        RegisterStudioRequest cmd = ValidCommand() with { Timezone = timezone };

        _sut.ShouldBeValid(cmd);
    }

    private static RegisterStudioRequest ValidCommand() =>
        Command("Tinta & Alma", "tinta-alma", "Porto", 41.15, -8.61, "owner@tinta-alma.com");

    private static RegisterStudioRequest Command(
        string name, string slug, string city, double lat, double lon,
        string ownerEmail = "owner@example.com", string? nipt = "L01234567A",
        string addressLine1 = "Rua Central 5") =>
        new(name, slug, city, lat, lon, ownerEmail, nipt, addressLine1, CountryCode: "AL");
}
