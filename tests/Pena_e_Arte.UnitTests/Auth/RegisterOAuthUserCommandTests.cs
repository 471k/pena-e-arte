using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Application.Auth.Commands;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Auth;

public class RegisterOAuthUserCommandTests
{
    private readonly IOAuthTokenValidator _validator = Substitute.For<IOAuthTokenValidator>();
    private readonly IIdentityService _identity = Substitute.For<IIdentityService>();
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly Guid _userId = Guid.NewGuid();

    private RegisterOAuthUserHandler CreateSut() => new(
        _validator, _identity, _db, ConfirmedAccounts.Linker(_db, _identity), NullLogger<RegisterOAuthUserHandler>.Instance);

    private static RegisterOAuthUserCommand Command(Guid? studioId = null, string provider = "google") =>
        new(new RegisterOAuthUserRequest(provider, "google-token", "client", studioId));

    private void ValidatorReturns(string email, string? firstName = "Rui", bool emailVerified = true) =>
        _validator.ValidateGoogleTokenAsync("google-token", Arg.Any<CancellationToken>())
            .Returns(new OAuthUserInfo(email, "sub-1", firstName, emailVerified));

    private void IdentitySucceeds() =>
        _identity.CreateOAuthUserAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<string?>())
                 .Returns((true, _userId, Array.Empty<string>()));

    [Fact]
    public async Task Handle_ClientRole_DoesNotThrow()
    {
        Guid studioId = Guid.NewGuid();
        ValidatorReturns("client@example.com");
        IdentitySucceeds();

        Func<Task> act = () => CreateSut().Handle(
            new RegisterOAuthUserCommand(new RegisterOAuthUserRequest("google", "google-token", "client", studioId)),
            default);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task Handle_IdentityFailure_ThrowsBusinessRuleViolationException()
    {
        ValidatorReturns("client@example.com");
        _identity.CreateOAuthUserAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<string?>())
                 .Returns((false, Guid.Empty, new[] { "Email already taken." }));

        Func<Task> act = () => CreateSut().Handle(
            new RegisterOAuthUserCommand(new RegisterOAuthUserRequest("google", "google-token", "client", Guid.NewGuid())),
            default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>()
            .WithMessage("*Email already taken*");
    }

    [Fact]
    public async Task Handle_UnknownProvider_ThrowsBusinessRuleViolationException()
    {
        Func<Task> act = () => CreateSut().Handle(
            new RegisterOAuthUserCommand(new RegisterOAuthUserRequest("facebook", "token", "client", Guid.NewGuid())),
            default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>();
    }

    [Fact]
    public async Task Handle_ClientRoleWithExistingClientRecord_LinksUserId()
    {
        Guid studioId = Guid.NewGuid();
        Client preCreated = new()
        {
            StudioId = studioId,
            FirstName = "Pre",
            LastName = "Created",
            Email = "client@example.com",
        };
        _db.Clients.Add(preCreated);
        await _db.SaveChangesAsync();
        ValidatorReturns("client@example.com");
        IdentitySucceeds();
        _identity.HasClientAccount(_userId, "client@example.com", confirmed: true, studioId);

        await CreateSut().Handle(
            new RegisterOAuthUserCommand(new RegisterOAuthUserRequest("google", "google-token", "client", studioId)),
            default);

        _db.Clients.Should().ContainSingle().Which.UserId.Should().Be(_userId);
    }

    [Fact]
    public async Task Handle_ClientRoleWithoutClientRecord_CreatesLinkedClient()
    {
        Guid studioId = Guid.NewGuid();
        ValidatorReturns("new.client@example.com");
        IdentitySucceeds();

        await CreateSut().Handle(
            new RegisterOAuthUserCommand(new RegisterOAuthUserRequest("google", "google-token", "client", studioId)),
            default);

        Client created = _db.Clients.Single(c => c.Email == "new.client@example.com");
        created.UserId.Should().Be(_userId);
        created.StudioId.Should().Be(studioId);
        await _identity.Received(1).CreateOAuthUserAsync("new.client@example.com", "client", studioId, "Rui");
    }

    [Fact]
    public async Task Handle_NoStudio_CreatesTheAccountWithoutOne_AndNoClientRecord()
    {
        ValidatorReturns("new.client@example.com");
        IdentitySucceeds();

        await CreateSut().Handle(Command(), default);

        await _identity.Received(1).CreateOAuthUserAsync("new.client@example.com", "client", null, "Rui");
        _db.Clients.Should().BeEmpty();
    }

    // A record somebody's studio wrote for this address stays unlinked: no studio was named, so none may be picked here.
    [Fact]
    public async Task Handle_NoStudio_LeavesAStudiosOwnRecordForThatEmailAlone()
    {
        Client theirs = new() { StudioId = Guid.NewGuid(), FirstName = "Pre", LastName = "Created", Email = "client@example.com" };
        _db.Clients.Add(theirs);
        await _db.SaveChangesAsync();
        ValidatorReturns("client@example.com");
        IdentitySucceeds();

        await CreateSut().Handle(Command(), default);

        _db.Clients.Should().ContainSingle().Which.UserId.Should().BeNull();
    }

    [Theory]
    [InlineData("google", "Google hasn't confirmed this email address. Create your account with a password instead.")]
    [InlineData("apple", "Apple hasn't confirmed this email address. Create your account with a password instead.")]
    public async Task Handle_EmailTheProviderHasNotConfirmed_IsRefused_AndNothingIsWritten(string provider, string message)
    {
        ValidatorReturns("somebody@example.com", emailVerified: false);
        _validator.ValidateAppleTokenAsync("google-token", Arg.Any<CancellationToken>())
            .Returns(new OAuthUserInfo("somebody@example.com", "sub-1", null, EmailVerified: false));
        IdentitySucceeds();

        Func<Task> act = () => CreateSut().Handle(Command(Guid.NewGuid(), provider), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>().WithMessage(message);
        await _identity.DidNotReceiveWithAnyArgs().CreateOAuthUserAsync(default!, default!, default, default);
        _db.Clients.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_ExpiredToken_SaysWhatToDo_AndNothingIsWritten()
    {
        _validator.ValidateGoogleTokenAsync("google-token", Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("Invalid Google ID token."));

        Func<Task> act = () => CreateSut().Handle(Command(), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>()
            .WithMessage("Your Google sign-in has expired or isn't valid. Use the Google button again.");
        await _identity.DidNotReceiveWithAnyArgs().CreateOAuthUserAsync(default!, default!, default, default);
    }

    // Only the token's own failure becomes that sentence: anything else is a fault and must look like one.
    [Fact]
    public async Task Handle_AFaultAfterTheToken_IsNotCalledAnExpiredSignIn()
    {
        ValidatorReturns("client@example.com");
        _identity.CreateOAuthUserAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<string?>())
            .ThrowsAsync(new InvalidOperationException("A second operation was started on this context."));

        Func<Task> act = () => CreateSut().Handle(Command(), default);

        await act.Should().ThrowAsync<InvalidOperationException>();
    }
}
