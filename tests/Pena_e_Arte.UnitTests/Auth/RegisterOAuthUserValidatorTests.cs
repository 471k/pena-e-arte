using FluentAssertions;
using FluentValidation.Results;
using Pena_e_Arte.Application.Auth.Commands;
using Pena_e_Arte.Application.Auth.Validators;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Auth;

public class RegisterOAuthUserValidatorTests
{
    private readonly RegisterOAuthUserValidator _sut = new();

    [Fact]
    public void Validate_ClientRole_IsValid()
    {
        ValidationResult result = _sut.Validate(Command("google", "token", "client", Guid.NewGuid()));
        result.Errors.Should().NotContain(e => e.PropertyName == "Request.Role");
    }

    // Same regression guard as RegisterUserValidatorTests: this is a public
    // [AllowAnonymous] endpoint. "artist" and "admin" must never be self-registerable
    // here via OAuth either.
    [Theory]
    [InlineData("artist")]
    [InlineData("admin")]
    public void Validate_PrivilegedRole_FailsOnRole(string role)
    {
        _sut.ShouldFailOn(Command("google", "token", role, Guid.NewGuid()), "Request.Role");
    }

    [Fact]
    public void Validate_EmptyStudioId_FailsOnStudioId()
    {
        _sut.ShouldFailOn(Command("google", "token", "client", Guid.Empty), "Request.StudioId");
    }

    // Client sign-up has no studio: the first one is picked later, as with an email and a password.
    [Fact]
    public void Validate_NoStudio_IsValid()
    {
        _sut.ShouldBeValid(Command("google", "token", "client", null));
    }

    [Fact]
    public void Validate_ValidCommand_IsValid()
    {
        _sut.ShouldBeValid(Command("google", "token", "client", Guid.NewGuid()));
    }

    // SIGNUP-CLEANUP (21 Dec 2026): owners sign up only at /auth/register/studio-owner (a Google/Apple token included).
    [Theory]
    [InlineData("owner")]
    [InlineData("Owner")]
    public void Validate_OwnerRole_IsRefused_OwnersSignUpAtRegister(string role)
    {
        ValidationResult result = _sut.Validate(Command("google", "token", role, Guid.NewGuid()));

        result.Errors.Should().ContainSingle(e => e.PropertyName == "Request.Role")
            .Which.ErrorMessage.Should().Be("Role must be 'client'. Studio owners sign up at /register.");
    }

    private static RegisterOAuthUserCommand Command(string provider, string idToken, string role, Guid? studioId) =>
        new(new RegisterOAuthUserRequest(provider, idToken, role, studioId));
}
