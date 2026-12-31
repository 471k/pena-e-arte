using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Application.Auth.Commands;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Auth;

public class OAuthLoginCommandTests
{
    private readonly IOAuthTokenValidator _validator = Substitute.For<IOAuthTokenValidator>();
    private readonly IIdentityService _identity = Substitute.For<IIdentityService>();

    private readonly IEmailRenderer _emailRenderer = Substitute.For<IEmailRenderer>();
    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private readonly IAppSettings _appSettings = Substitute.For<IAppSettings>();
    private readonly FakeDbContext _db = FakeDbContext.Create();

    private OAuthLoginHandler CreateSut() => new(
        _validator, _identity, ConfirmedAccounts.Linker(_db, _identity), _emailRenderer, _notifications, _appSettings,
        NullLogger<OAuthLoginHandler>.Instance);

    private static VerifiedEmailSignIn SignedIn(Guid? userId = null, bool confirmedNow = false, bool passwordRemoved = false) =>
        new(true, "access-token", "refresh-token", null, userId ?? Guid.NewGuid(), confirmedNow, passwordRemoved);

    [Fact]
    public async Task Handle_GoogleHappyPath_ReturnsAuthResponse()
    {
        _validator.ValidateGoogleTokenAsync("google-token", Arg.Any<CancellationToken>())
            .Returns(new OAuthUserInfo("user@example.com", "sub-1", "Rui", EmailVerified: true));
        _identity.LoginWithVerifiedEmailAsync("user@example.com")
            .Returns(SignedIn());

        SignInResponse response = await CreateSut().Handle(
            new OAuthLoginCommand(new OAuthLoginRequest("google", "google-token")), default);

        response.Tokens!.AccessToken.Should().Be("access-token");
        response.Tokens!.RefreshToken.Should().Be("refresh-token");
    }

    [Fact]
    public async Task Handle_AppleHappyPath_ReturnsAuthResponse()
    {
        _validator.ValidateAppleTokenAsync("apple-token", Arg.Any<CancellationToken>())
            .Returns(new OAuthUserInfo("user@example.com", "sub-1", "Rui", EmailVerified: true));
        _identity.LoginWithVerifiedEmailAsync("user@example.com")
            .Returns(SignedIn());

        SignInResponse response = await CreateSut().Handle(
            new OAuthLoginCommand(new OAuthLoginRequest("apple", "apple-token")), default);

        response.Tokens!.AccessToken.Should().Be("access-token");
    }

    [Theory]
    [InlineData("google")]
    [InlineData("apple")]
    public async Task Handle_AnAccountThatAsksForACode_GetsATicketAndNoTokens(string provider)
    {
        OAuthUserInfo info = new("owner@example.com", "sub-1", "Rui", EmailVerified: true);
        _validator.ValidateGoogleTokenAsync("token", Arg.Any<CancellationToken>()).Returns(info);
        _validator.ValidateAppleTokenAsync("token", Arg.Any<CancellationToken>()).Returns(info);
        _identity.LoginWithVerifiedEmailAsync("owner@example.com")
            .Returns(new VerifiedEmailSignIn(true, null, null, null, Guid.NewGuid(), false, false, "a-ticket"));

        SignInResponse response = await CreateSut().Handle(new OAuthLoginCommand(new OAuthLoginRequest(provider, "token")), default);

        response.Tokens.Should().BeNull();
        response.SecondStep.Should().Be(new SecondStepResponse("a-ticket", 300));
    }

    [Fact]
    public async Task Handle_UnknownProvider_ThrowsBusinessRuleViolationException()
    {
        Func<Task> act = () => CreateSut().Handle(
            new OAuthLoginCommand(new OAuthLoginRequest("facebook", "token")), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>();
    }

    [Fact]
    public async Task Handle_NoAccountFound_ThrowsOAuthAccountNotFoundException_WithTheSameMessage()
    {
        _validator.ValidateGoogleTokenAsync("google-token", Arg.Any<CancellationToken>())
            .Returns(new OAuthUserInfo("nobody@example.com", "sub-1", null, EmailVerified: true));
        _identity.LoginWithVerifiedEmailAsync("nobody@example.com")
            .Returns(VerifiedEmailSignIn.Refused("No account found with this email. Please register first."));

        Func<Task> act = () => CreateSut().Handle(
            new OAuthLoginCommand(new OAuthLoginRequest("google", "google-token")), default);

        (await act.Should().ThrowExactlyAsync<OAuthAccountNotFoundException>())
            .Which.Message.Should().Be("No account found with this email. Please register first.");
    }

    [Fact]
    public async Task Handle_AppleNoAccountFound_ThrowsOAuthAccountNotFoundException()
    {
        _validator.ValidateAppleTokenAsync("apple-token", Arg.Any<CancellationToken>())
            .Returns(new OAuthUserInfo("nobody@example.com", "sub-1", null, EmailVerified: true));
        _identity.LoginWithVerifiedEmailAsync("nobody@example.com")
            .Returns(VerifiedEmailSignIn.Refused("No account found with this email. Please register first."));

        Func<Task> act = () => CreateSut().Handle(
            new OAuthLoginCommand(new OAuthLoginRequest("apple", "apple-token")), default);

        await act.Should().ThrowExactlyAsync<OAuthAccountNotFoundException>();
    }

    [Fact]
    public async Task Handle_UnknownProvider_IsNotTheNoAccountCase()
    {
        Func<Task> act = () => CreateSut().Handle(
            new OAuthLoginCommand(new OAuthLoginRequest("facebook", "token")), default);

        await act.Should().ThrowExactlyAsync<BusinessRuleViolationException>();
    }

    [Fact]
    public async Task Handle_NoAccountFound_ThrowsBusinessRuleViolationException()
    {
        _validator.ValidateGoogleTokenAsync("google-token", Arg.Any<CancellationToken>())
            .Returns(new OAuthUserInfo("nobody@example.com", "sub-1", null, EmailVerified: true));
        _identity.LoginWithVerifiedEmailAsync("nobody@example.com")
            .Returns(VerifiedEmailSignIn.Refused("No account found with this email. Please register first."));

        Func<Task> act = () => CreateSut().Handle(
            new OAuthLoginCommand(new OAuthLoginRequest("google", "google-token")), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>()
            .WithMessage("*No account found*");
    }

    [Fact]
    public async Task Handle_InvalidIdToken_PropagatesException()
    {
        _validator.ValidateGoogleTokenAsync("bad-token", Arg.Any<CancellationToken>())
            .Returns<Task<OAuthUserInfo>>(_ => throw new InvalidOperationException("Invalid Google ID token."));

        Func<Task> act = () => CreateSut().Handle(
            new OAuthLoginCommand(new OAuthLoginRequest("google", "bad-token")), default);

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Theory]
    [InlineData("google", "Google hasn't confirmed this email address. Sign in with your password instead.")]
    [InlineData("apple", "Apple hasn't confirmed this email address. Sign in with your password instead.")]
    public async Task Handle_EmailTheProviderHasNotConfirmed_IsRefused_BeforeTheAccountIsLookedAt(string provider, string message)
    {
        OAuthUserInfo unconfirmed = new("user@example.com", "sub-1", "Rui", EmailVerified: false);
        _validator.ValidateGoogleTokenAsync("token", Arg.Any<CancellationToken>()).Returns(unconfirmed);
        _validator.ValidateAppleTokenAsync("token", Arg.Any<CancellationToken>()).Returns(unconfirmed);

        Func<Task> act = () => CreateSut().Handle(new OAuthLoginCommand(new OAuthLoginRequest(provider, "token")), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>().WithMessage(message);
        await _identity.DidNotReceiveWithAnyArgs().LoginWithVerifiedEmailAsync(default!);
    }

    [Fact]
    public async Task Handle_FirstConfirmation_LinksTheStudiosRecord_AndTellsThemThePasswordIsGone()
    {
        Guid userId = Guid.NewGuid();
        Client record = await FirstSignInAsync(userId, passwordRemoved: true);
        _appSettings.BaseUrl.Returns("https://app.example");
        _emailRenderer.RenderPasswordRemoved("Google", "https://app.example/forgot-password").Returns("body");

        await CreateSut().Handle(new OAuthLoginCommand(new OAuthLoginRequest("google", "token")), default);

        record.UserId.Should().Be(userId);
        await _notifications.Received(1).SendEmailAsync(
            "user@example.com", "You signed in with Google for the first time", "body", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_FirstConfirmationWithoutAPassword_SendsNoEmail()
    {
        await FirstSignInAsync(Guid.NewGuid(), passwordRemoved: false);

        await CreateSut().Handle(new OAuthLoginCommand(new OAuthLoginRequest("google", "token")), default);

        await _notifications.DidNotReceiveWithAnyArgs().SendEmailAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task Handle_TheEmailCannotBeSent_TheSignInStands()
    {
        await FirstSignInAsync(Guid.NewGuid(), passwordRemoved: true);
        _notifications.SendEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("mail is down"));

        SignInResponse response = await CreateSut().Handle(
            new OAuthLoginCommand(new OAuthLoginRequest("google", "token")), default);

        response.Tokens!.AccessToken.Should().Be("access-token");
    }

    [Fact]
    public async Task Handle_AlreadyConfirmed_LinksNothingAndSendsNothing()
    {
        Guid userId = Guid.NewGuid();
        Client record = await FirstSignInAsync(userId, passwordRemoved: false);
        _identity.LoginWithVerifiedEmailAsync("user@example.com").Returns(SignedIn(userId));

        await CreateSut().Handle(new OAuthLoginCommand(new OAuthLoginRequest("google", "token")), default);

        record.UserId.Should().BeNull();
        await _notifications.DidNotReceiveWithAnyArgs().SendEmailAsync(default!, default!, default!, default);
    }

    private async Task<Client> FirstSignInAsync(Guid userId, bool passwordRemoved)
    {
        Client record = new() { StudioId = Guid.NewGuid(), FirstName = "Rui", LastName = "Costa", Email = "user@example.com" };
        _db.Clients.Add(record);
        await _db.SaveChangesAsync();
        _identity.HasClientAccount(userId, "user@example.com", confirmed: true, record.StudioId);
        _validator.ValidateGoogleTokenAsync("token", Arg.Any<CancellationToken>())
            .Returns(new OAuthUserInfo("user@example.com", "sub-1", "Rui", EmailVerified: true));
        _identity.LoginWithVerifiedEmailAsync("user@example.com")
            .Returns(SignedIn(userId, confirmedNow: true, passwordRemoved: passwordRemoved));
        return record;
    }
}
