using FluentAssertions;
using FluentValidation.Results;
using Pena_e_Arte.Application.Auth.Commands;
using Pena_e_Arte.Application.Auth.Validators;
using Pena_e_Arte.Application.Studios.Commands;
using Pena_e_Arte.Application.Studios.Validators;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Auth;

public class RegisterStudioOwnerValidatorTests
{
    private const string OneWay = "Choose one way to sign in: a password, or Google or Apple.";

    private readonly RegisterStudioOwnerValidator _sut = new();

    private static RegisterStudioRequest Studio() => new(
        "Ink & Soul", "ink-soul", "Tirana", 41.33, 19.82, "owner@example.com", Nipt: null, "Rruga 1", CountryCode: "AL");

    private static RegisterStudioOwnerCommand Command(
        string? password = null, string? provider = null, string? idToken = null, RegisterStudioRequest? studio = null) =>
        new(new RegisterStudioOwnerRequest(studio ?? Studio(), password, provider, idToken));

    [Fact]
    public void PasswordOnly_IsValid() => _sut.ShouldBeValid(Command(password: "Password1"));

    [Theory]
    [InlineData("google")]
    [InlineData("apple")]
    public void ProviderWithItsToken_IsValid(string provider) =>
        _sut.ShouldBeValid(Command(provider: provider, idToken: "token"));

    [Theory]
    [InlineData(null, null, null)]
    [InlineData("Password1", "google", "token")]
    [InlineData("Password1", null, "token")]
    public void NoWayOrTwoWaysToSignIn_GetsOneClearMessage(string? password, string? provider, string? idToken)
    {
        ValidationResult result = _sut.Validate(Command(password, provider, idToken));

        result.Errors.Should().ContainSingle().Which.ErrorMessage.Should().Be(OneWay);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Short1")]
    public void EmptyOrShortPassword_IsRefused(string password) =>
        _sut.ShouldFailOn(Command(password), "Request.Password");

    [Fact]
    public void UnknownProvider_IsRefused() =>
        _sut.ShouldFailOn(Command(provider: "facebook", idToken: "token"), "Request.OAuthProvider");

    [Fact]
    public void ProviderWithoutItsToken_IsRefused() =>
        _sut.ShouldFailOn(Command(provider: "google"), "Request.OAuthIdToken");

    [Fact]
    public void TokenWithoutAProvider_IsRefused() =>
        _sut.ShouldFailOn(Command(idToken: "token"), "Request.OAuthProvider");

    [Fact]
    public void StudioRules_GiveTheSameMessagesAsStudiosRegister()
    {
        RegisterStudioRequest wrong = Studio() with
        {
            Name = "",
            Slug = "Not A Slug",
            City = "",
            OwnerEmail = "nope",
            Nipt = "123",
            AddressLine1 = "",
            Latitude = 91,
            CountryCode = "ZZ",
            Currency = "USD",
            Timezone = "Mars/Base",
        };

        ValidationResult here = _sut.Validate(Command("Password1", studio: wrong));
        ValidationResult there = new RegisterStudioValidator().Validate(new RegisterStudioCommand(wrong));

        there.Errors.Should().HaveCountGreaterThan(9);
        here.Errors.Select(e => (Field: e.PropertyName.Replace("Request.Studio.", "Request."), e.ErrorMessage))
            .Should().BeEquivalentTo(there.Errors.Select(e => (Field: e.PropertyName, e.ErrorMessage)));
    }

    [Fact]
    public void NoStudio_IsRefusedWithoutAnException()
    {
        ValidationResult result = _sut.Validate(new RegisterStudioOwnerCommand(new RegisterStudioOwnerRequest(null!, "Password1")));

        result.Errors.Should().ContainSingle().Which.PropertyName.Should().Be("Request.Studio");
    }
}
