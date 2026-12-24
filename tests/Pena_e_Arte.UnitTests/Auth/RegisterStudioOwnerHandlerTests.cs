using FluentAssertions;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Application.Auth.Commands;
using Pena_e_Arte.Application.Billing;
using Pena_e_Arte.Application.Studios.Commands;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Auth;

public class RegisterStudioOwnerHandlerTests
{
    private const string Email = "owner@example.com";
    private const string Password = "Password1!";
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 10, 30, 0, TimeSpan.Zero);

    private readonly IIdentityService _identity = Substitute.For<IIdentityService>();
    private readonly IOAuthTokenValidator _oauth = Substitute.For<IOAuthTokenValidator>();
    private readonly IJobScheduler _jobs = Substitute.For<IJobScheduler>();
    private readonly ISender _sender = Substitute.For<ISender>();
    private readonly IEmailRenderer _emailRenderer = Substitute.For<IEmailRenderer>();
    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private readonly IAppSettings _appSettings = Substitute.For<IAppSettings>();
    private readonly IAuthMailPace _mailPace = Substitute.For<IAuthMailPace>();
    private readonly ListLogger<RegisterStudioOwnerHandler> _logger = new();
    private readonly Guid _userId = Guid.NewGuid();
    private FakeDbContext _db = FakeDbContext.Create();

    public RegisterStudioOwnerHandlerTests()
    {
        _appSettings.BaseUrl.Returns("https://app.test");
        _emailRenderer.RenderEmailVerification(Arg.Any<string>()).Returns(call => $"body {call.Arg<string>()}");
        _identity.GetUserIdByEmailAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns((Guid?)null);
        _identity.GenerateEmailConfirmationTokenAsync(Arg.Any<Guid>()).Returns("token");
        _identity.CreateUserAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<string?>())
            .Returns((true, _userId, Array.Empty<string>()));
        _identity.CreateOAuthUserAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<string?>())
            .Returns((true, _userId, Array.Empty<string>()));
        _oauth.ValidateGoogleTokenAsync("google-token", Arg.Any<CancellationToken>())
            .Returns(new OAuthUserInfo(Email, "google-1", "Ana", EmailVerified: true));
        _oauth.ValidateAppleTokenAsync("apple-token", Arg.Any<CancellationToken>())
            .Returns(new OAuthUserInfo(Email, "apple-1", null, EmailVerified: true));
    }

    private Task<StudioResponse> Register(RegisterStudioOwnerRequest request, CancellationToken ct = default) =>
        new RegisterStudioOwnerHandler(
            _db, _identity, _oauth, _jobs, _sender, _emailRenderer, _notifications, _appSettings, _mailPace,
            new FixedTimeProvider(Now), _logger).Handle(new RegisterStudioOwnerCommand(request), ct);

    private static RegisterStudioRequest Studio() => new(
        "Ink & Soul", "ink-soul", "Tirana", 41.33, 19.82, Email, Nipt: null, "Rruga e Kavajës 10", CountryCode: "AL");

    private static RegisterStudioOwnerRequest WithPassword() => new(Studio(), Password);

    private static RegisterStudioOwnerRequest WithGoogle() =>
        new(Studio(), OAuthProvider: "google", OAuthIdToken: "google-token");

    // ── Both are created ─────────────────────────────────────────────────────

    [Fact]
    public async Task Password_CreatesOneOwnerAccountAndOneStudioWithTheSameId()
    {
        StudioResponse result = await Register(WithPassword());

        Studio studio = _db.Studios.Single();
        result.Id.Should().Be(studio.Id);
        await _identity.Received(1).CreateUserAsync(Email, Password, "owner", studio.Id, null);
        await _identity.DidNotReceive().CreateOAuthUserAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<string?>());
        await _identity.DidNotReceive().DeleteUserAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());

        studio.OwnerEmail.Should().Be(Email);
        studio.Nipt.Should().BeNull();
        studio.IsSolo.Should().BeFalse();
        Subscription subscription = _db.Subscriptions.Single();
        subscription.StudioId.Should().Be(studio.Id);
        subscription.Status.Should().Be(SubscriptionStatus.Trialing);
        subscription.TrialExpiresAt.Should().Be(Now.UtcDateTime.AddDays(TrialPolicy.Days));
        _db.StudioHours.Count(h => h.StudioId == studio.Id).Should().Be(5);
    }

    [Fact]
    public async Task Password_AfterTheSave_SchedulesTheTrialJobsAndSendsBothEmails()
    {
        StudioResponse result = await Register(WithPassword());

        DateTime trialEnd = Now.UtcDateTime.AddDays(TrialPolicy.Days);
        _jobs.Received(1).ScheduleTrialExpiryWarning(result.Id, trialEnd.AddHours(-48));
        _jobs.Received(1).ScheduleTrialExpiry(result.Id, trialEnd);
        _jobs.Received(1).ScheduleGracePeriodEnd(result.Id, trialEnd.AddDays(TrialPolicy.GraceDays));
        await _sender.Received(1).Send(new SendStudioRegisteredNotificationCommand(result.Id), Arg.Any<CancellationToken>());
        await _notifications.Received(1).SendEmailAsync(
            Email, "Confirm your TattooOS account",
            $"body https://app.test/verify-email?token=token&userId={_userId}", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task OAuth_CreatesAPasswordlessAccountAndSendsNoVerificationEmail()
    {
        StudioResponse result = await Register(WithGoogle());

        _db.Studios.Single().Id.Should().Be(result.Id);
        await _identity.Received(1).CreateOAuthUserAsync(Email, "owner", result.Id, "Ana");
        await _identity.DidNotReceive().CreateUserAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<string?>());
        await _notifications.DidNotReceive().SendEmailAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _sender.Received(1).Send(new SendStudioRegisteredNotificationCommand(result.Id), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Apple_IsCheckedWithApplesKeys()
    {
        await Register(new RegisterStudioOwnerRequest(Studio(), OAuthProvider: "apple", OAuthIdToken: "apple-token"));

        await _oauth.Received(1).ValidateAppleTokenAsync("apple-token", Arg.Any<CancellationToken>());
        await _oauth.DidNotReceive().ValidateGoogleTokenAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        _db.Studios.Should().ContainSingle();
    }

    [Fact]
    public async Task VerificationEmailFails_TheSignUpStillSucceeds()
    {
        _notifications.SendEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("mail server down"));

        await Register(WithPassword());

        _db.Studios.Should().ContainSingle();
        await _identity.DidNotReceive().DeleteUserAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ValidReferralCode_GivesTheLongerTrialAndOneRedemption()
    {
        ReferralCode code = await SeedReferralCode(expiresAt: null);

        StudioResponse result = await Register(new(Studio() with { ReferralCode = code.Code }, Password));

        result.TrialExpiresAt.Should().Be(Now.UtcDateTime.AddDays(TrialPolicy.Days + TrialPolicy.ReferralBonusDays));
        _db.ReferralRedemptions.Should().ContainSingle(r => r.NewStudioId == result.Id && r.ReferralCodeId == code.Id);
    }

    // ── Refused: nothing is written ──────────────────────────────────────────

    [Fact]
    public async Task EmailAlreadyHasAnAccount_RefusedWithIdentitysSentence_NothingWritten()
    {
        _identity.GetUserIdByEmailAsync(Email, Arg.Any<CancellationToken>()).Returns(Guid.NewGuid());

        await ShouldRefuse<BusinessRuleViolationException>(WithPassword(), $"Username '{Email}' is already taken.");
    }

    [Fact]
    public async Task IdentityRefusesTheAccount_ItsErrorsComeBack_NoStudio()
    {
        _identity.CreateUserAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<string?>())
            .Returns((false, Guid.Empty, new[] { "Passwords must have at least one digit ('0'-'9')." }));

        Func<Task> act = () => Register(WithPassword());

        await act.Should().ThrowAsync<BusinessRuleViolationException>()
            .WithMessage("Passwords must have at least one digit ('0'-'9').");
        await NothingLeftBehind(accountAsked: true);
        await _identity.DidNotReceive().DeleteUserAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task NiptOfAnotherOwner_Refused_NothingWritten()
    {
        await SeedStudio(nipt: "L01234567A");

        await ShouldRefuse<DuplicateNiptException>(new(Studio() with { Nipt = "L01234567A" }, Password), studiosBefore: 1);
    }

    [Theory]
    [InlineData("NOPE")]
    [InlineData("OLD")]
    public async Task InvalidOrExpiredReferralCode_Refused_NothingWritten(string code)
    {
        await SeedReferralCode(expiresAt: Now.UtcDateTime.AddDays(-1), code: "OLD");

        await ShouldRefuse<BusinessRuleViolationException>(
            new(Studio() with { ReferralCode = code }, Password), "Referral code *");
    }

    [Fact]
    public async Task InvalidOrExpiredOAuthToken_SaysToSignInAgain_NothingWritten()
    {
        _oauth.ValidateGoogleTokenAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("Invalid Google ID token."));

        await ShouldRefuse<BusinessRuleViolationException>(WithGoogle(), "*sign in with Google again.");
    }

    [Fact]
    public async Task OAuthEmailDiffersFromTheStudios_Refused_NothingWritten()
    {
        _oauth.ValidateGoogleTokenAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new OAuthUserInfo("someone-else@example.com", "google-2", null, EmailVerified: true));

        await ShouldRefuse<UnauthorizedAccessException>(
            WithGoogle(), "You are not authorized to register as the owner of this studio.");
    }

    [Fact]
    public async Task EmailTheProviderHasNotConfirmed_Refused_NothingWritten()
    {
        _oauth.ValidateGoogleTokenAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new OAuthUserInfo(Email, "google-1", null, EmailVerified: false));

        await ShouldRefuse<BusinessRuleViolationException>(
            WithGoogle(), "Google hasn't confirmed this email address. Go back and use a password instead.");
    }

    [Fact]
    public async Task OAuthEmailDiffersOnlyInCase_Accepted()
    {
        _oauth.ValidateGoogleTokenAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new OAuthUserInfo("Owner@Example.com", "google-1", null, EmailVerified: true));

        await Register(WithGoogle());

        _db.Studios.Should().ContainSingle();
    }

    // ── The studio can't be saved: the account goes too ──────────────────────

    [Fact]
    public async Task SaveFails_DeletesTheNewAccountAndRethrows_NoJobsNoEmails()
    {
        DbUpdateException failure = new("simulated");
        _db = FakeDbContext.CreateWith(new FailStudioInserts(failure));

        Func<Task> act = () => Register(WithPassword());

        (await act.Should().ThrowAsync<DbUpdateException>()).Which.Should().BeSameAs(failure);
        await _identity.Received(1).DeleteUserAsync(_userId, CancellationToken.None);
        await NothingLeftBehind(accountAsked: true);
    }

    [Fact]
    public async Task SaveFails_TheRefusedRowsAreForgotten_SoTheSharedContextCanSaveAgain()
    {
        _db = FakeDbContext.CreateWith(new FailStudioInserts(new DbUpdateException("simulated")));
        int waitingWhenDeleted = -1;
        _identity.DeleteUserAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(_ =>
        {
            waitingWhenDeleted = _db.ChangeTracker.Entries().Count(e => e.State == EntityState.Added);
            return Task.CompletedTask;
        });

        await FluentActions.Awaiting(() => Register(WithPassword())).Should().ThrowAsync<DbUpdateException>();

        waitingWhenDeleted.Should().Be(0);
    }

    [Fact]
    public async Task RequestCancelledDuringTheSave_TheAccountIsDeletedAnyway()
    {
        using CancellationTokenSource cts = new();
        _identity.CreateUserAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<string?>())
            .Returns(_ =>
            {
                cts.Cancel(); // the visitor closes the tab right after the account was made
                return (true, _userId, Array.Empty<string>());
            });

        Func<Task> act = () => Register(WithPassword(), cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        await _identity.Received(1).DeleteUserAsync(_userId, CancellationToken.None);
    }

    [Fact]
    public async Task SaveFailsAndTheDeleteFailsToo_TheFirstErrorComesOut_AndTheWarningHasNoEmail()
    {
        DbUpdateException failure = new("simulated");
        _db = FakeDbContext.CreateWith(new FailStudioInserts(failure));
        _identity.DeleteUserAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new TimeoutException("database gone"));

        Func<Task> act = () => Register(WithPassword());

        (await act.Should().ThrowAsync<DbUpdateException>()).Which.Should().BeSameAs(failure);
        string warning = _logger.Entries.Should().ContainSingle(l => l.Level == LogLevel.Warning).Which.Message;
        warning.Should().Contain(_userId.ToString());
        _logger.Entries.Should().NotContain(l => l.Message.Contains(Email, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task SaveReportsAFailureAfterTheStudioWasStored_TheOwnerIsKept()
    {
        _db = FakeDbContext.CreateWith(new FailAfterTheSave());

        await FluentActions.Awaiting(() => Register(WithPassword())).Should().ThrowAsync<TimeoutException>();

        _db.ChangeTracker.Clear();
        _db.Studios.Should().ContainSingle();
        await _identity.DidNotReceive().DeleteUserAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SuccessLogLine_HasNoEmailNameOrAddress()
    {
        await Register(new(Studio() with { Nipt = "L01234567A" }, Password));

        string lines = string.Join('\n', _logger.Entries.Select(l => l.Message));
        lines.Should().Contain(_userId.ToString());
        foreach (string personal in new[] { Email, "L01234567A", "Ink & Soul", "Kavajës", Password })
            lines.Should().NotContain(personal);
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private async Task ShouldRefuse<TException>(
        RegisterStudioOwnerRequest request, string message = "*", int studiosBefore = 0)
        where TException : Exception
    {
        Func<Task> act = () => Register(request);

        await act.Should().ThrowAsync<TException>().WithMessage(message);
        await NothingLeftBehind(accountAsked: false, studiosBefore);
    }

    private async Task NothingLeftBehind(bool accountAsked, int studiosBefore = 0)
    {
        _db.Studios.Count().Should().Be(studiosBefore);
        _db.Subscriptions.Should().BeEmpty();
        _db.StudioHours.Should().BeEmpty();
        if (!accountAsked)
        {
            await _identity.DidNotReceive().CreateUserAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<string?>());
            await _identity.DidNotReceive().CreateOAuthUserAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<string?>());
        }
        _jobs.ReceivedCalls().Should().BeEmpty();
        _sender.ReceivedCalls().Should().BeEmpty();
        _notifications.ReceivedCalls().Should().BeEmpty();
    }

    private async Task<ReferralCode> SeedReferralCode(DateTime? expiresAt, string code = "FRIEND")
    {
        ReferralCode referral = new() { StudioId = Guid.NewGuid(), Code = code, IsActive = true, ExpiresAt = expiresAt };
        _db.ReferralCodes.Add(referral);
        await _db.SaveChangesAsync();
        return referral;
    }

    private async Task SeedStudio(string? nipt)
    {
        _db.Studios.Add(new Studio
        {
            Name = "Other",
            Slug = "other",
            City = "Tirana",
            OwnerEmail = "other@example.com",
            Nipt = nipt,
            CountryCode = "AL",
            Currency = "ALL",
            IsActive = true,
        });
        await _db.SaveChangesAsync();
    }

    private sealed class FailStudioInserts(Exception failure) : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            eventData.Context!.ChangeTracker.Entries<Studio>().Any(e => e.State == EntityState.Added)
                ? throw failure
                : ValueTask.FromResult(result);
    }

    private sealed class FailAfterTheSave : SaveChangesInterceptor
    {
        public override ValueTask<int> SavedChangesAsync(
            SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default) =>
            throw new TimeoutException("the connection dropped before the answer");
    }
}
