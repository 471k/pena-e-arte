using FluentAssertions;
using FluentValidation.Results;
using Pena_e_Arte.Application.Auth.Commands;
using Pena_e_Arte.Application.Auth.Validators;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Auth;

public class RegisterUserValidatorTests
{
    private readonly RegisterUserValidator _sut = new();

    [Fact]
    public void Validate_ClientRole_IsValid()
    {
        ValidationResult result = _sut.Validate(Command("user@example.com", "Password1!", "client", Guid.NewGuid()));
        result.Errors.Should().NotContain(e => e.PropertyName == "Request.Role");
    }

    // Regression guard: this is a public [AllowAnonymous] endpoint. "artist" and "admin"
    // must never be self-registerable here, or any caller could mint a platform-admin
    // (admin) or attach a rogue artist account to an arbitrary studio.
    [Theory]
    [InlineData("artist")]
    [InlineData("admin")]
    public void Validate_PrivilegedRole_FailsOnRole(string role)
    {
        _sut.ShouldFailOn(Command("u@example.com", "Password1!", role, Guid.NewGuid()), "Request.Role");
    }

    [Fact]
    public void Validate_ValidCommand_IsValid()
    {
        _sut.ShouldBeValid(ValidCommand());
    }

    [Fact]
    public void Validate_EmptyEmail_FailsOnEmail()
    {
        _sut.ShouldFailOn(Command("", "Password1!", "client", Guid.NewGuid()), "Request.Email");
    }

    [Theory]
    [InlineData("notanemail")]
    [InlineData("bad@")]
    public void Validate_InvalidEmailFormat_FailsOnEmail(string email)
    {
        _sut.ShouldFailOn(Command(email, "Password1!", "client", Guid.NewGuid()), "Request.Email");
    }

    [Fact]
    public void Validate_EmptyPassword_FailsOnPassword()
    {
        _sut.ShouldFailOn(Command("u@example.com", "", "client", Guid.NewGuid()), "Request.Password");
    }

    [Fact]
    public void Validate_PasswordTooShort_FailsOnPassword()
    {
        _sut.ShouldFailOn(Command("u@example.com", "Pass1!", "client", Guid.NewGuid()), "Request.Password");
    }

    [Fact]
    public void Validate_PasswordExactlyEightChars_DoesNotFailOnPassword()
    {
        ValidationResult result = _sut.Validate(Command("u@example.com", "Pass1234", "client", Guid.NewGuid()));
        result.Errors.Should().NotContain(e => e.PropertyName == "Request.Password");
    }

    [Theory]
    [InlineData("admin")]
    [InlineData("superuser")]
    [InlineData("")]
    public void Validate_InvalidRole_FailsOnRole(string role)
    {
        _sut.ShouldFailOn(Command("u@example.com", "Password1!", role, Guid.NewGuid()), "Request.Role");
    }

    [Theory]
    [InlineData("CLIENT")]
    [InlineData("Client")]
    public void Validate_RoleCaseInsensitive_IsValid(string role)
    {
        ValidationResult result = _sut.Validate(Command("u@example.com", "Password1!", role, Guid.NewGuid()));
        result.Errors.Should().NotContain(e => e.PropertyName == "Request.Role");
    }

    // SIGNUP-CLEANUP (21 Dec 2026): owners sign up only at /auth/register/studio-owner, which creates the studio and
    // its account together. This route took the account half of the old two-call sign-up.
    [Theory]
    [InlineData("owner")]
    [InlineData("OWNER")]
    public void Validate_OwnerRole_IsRefused_OwnersSignUpAtRegister(string role)
    {
        ValidationResult result = _sut.Validate(Command("u@example.com", "Password1!", role, Guid.NewGuid()));

        result.Errors.Should().ContainSingle(e => e.PropertyName == "Request.Role")
            .Which.ErrorMessage.Should().Be("Role must be 'client'. Studio owners sign up at /register.");
    }

    // Client registration is studio-less: a client's first Client row is created on
    // demand later via the switch-studio flow, so StudioId is never required here.
    [Fact]
    public void Validate_ClientWithNullStudioId_IsValid()
    {
        _sut.ShouldBeValid(Command("u@example.com", "Password1!", "client", null));
    }

    [Fact]
    public void Validate_ClientWithStudioId_IsValid()
    {
        _sut.ShouldBeValid(Command("u@example.com", "Password1!", "client", Guid.NewGuid()));
    }

    private static RegisterUserCommand ValidCommand() =>
        Command("user@example.com", "Password1!", "client", Guid.NewGuid());

    private static RegisterUserCommand Command(string email, string password, string role, Guid? studioId) =>
        new(new RegisterUserRequest(email, password, role, studioId));
}
