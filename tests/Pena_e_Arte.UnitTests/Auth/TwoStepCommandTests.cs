using System.Text.Json;
using FluentAssertions;
using MediatR;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Application.Auth.TwoStep;
using Pena_e_Arte.Application.Common.Behaviors;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Auth;

/// <summary>AUTH-SECOND-STEP: who may change it, what has to be shown first, and who is told.</summary>
public class TwoStepCommandTests
{
    private const string Email = "owner@example.com";
    private const string AppCode = "123456";
    private const string RecoveryCode = "4F7K-9QXM-2B6T-HW30";
    private static readonly IdentityProof Password = new("Password1!");
    private static readonly IReadOnlyList<string> Codes = ["AAAA-AAAA-AAAA-AAAA", "BBBB-BBBB-BBBB-BBBB"];

    private readonly Guid _userId = Guid.NewGuid();
    private readonly IIdentityService _identity = Substitute.For<IIdentityService>();
    private readonly ITwoStepService _twoStep = Substitute.For<ITwoStepService>();
    private readonly IOAuthTokenValidator _providers = Substitute.For<IOAuthTokenValidator>();
    private readonly ICurrentUser _user = Substitute.For<ICurrentUser>();
    private readonly IEmailRenderer _renderer = Substitute.For<IEmailRenderer>();
    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private readonly IAppSettings _settings = Substitute.For<IAppSettings>();
    private readonly IQrCodeService _qr = Substitute.For<IQrCodeService>();
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ListLogger<TwoStepNews> _log = new();
    private readonly List<string> _subjects = [];

    public TwoStepCommandTests()
    {
        SignedInAs("owner");
        _identity.HasPasswordAsync(_userId, Arg.Any<CancellationToken>()).Returns(true);
        _identity.CheckOwnPasswordAsync(_userId, "Password1!", Arg.Any<CancellationToken>()).Returns(true);
        _identity.CheckOwnCodeAsync(_userId, AppCode, false, Arg.Any<CancellationToken>()).Returns(true);
        _identity.CheckOwnCodeAsync(_userId, RecoveryCode, true, Arg.Any<CancellationToken>()).Returns(true);
        _identity.GetUserEmailAsync(_userId, Arg.Any<CancellationToken>()).Returns(Email);
        _identity.IsEmailConfirmedAsync(_userId, Arg.Any<CancellationToken>()).Returns(true);
        _identity.GetUserRolesAsync(_userId, Arg.Any<CancellationToken>()).Returns(["owner"]);
        _twoStep.OfferKeyAsync(_userId, Arg.Any<CancellationToken>()).Returns(new TwoStepSetup("THEKEY", "otpauth://totp/x"));
        _twoStep.ConfirmAsync(_userId, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns((IReadOnlyList<string>?)null);
        _twoStep.ConfirmAsync(_userId, AppCode, Arg.Any<CancellationToken>()).Returns(Codes);
        _twoStep.RenewRecoveryCodesAsync(_userId, Arg.Any<CancellationToken>()).Returns(Codes);
        _twoStep.TurnOffAsync(_userId, Arg.Any<CancellationToken>()).Returns(_userId);
        _qr.GeneratePng("otpauth://totp/x", Arg.Any<int>()).Returns([1, 2, 3]);
        _settings.BaseUrl.Returns("https://app.example.test");
        _renderer.RenderTwoStepNews(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>())
            .Returns(call => string.Join('|', call.Args()));
        _notifications.When(n => n.SendEmailAsync(Email, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()))
            .Do(call => _subjects.Add(call.ArgAt<string>(1)));
        IsOn(false);
    }

    private void SignedInAs(params string[] roles)
    {
        _user.UserId.Returns(_userId);
        _user.Role.Returns(roles[0]);
        _user.Roles.Returns(roles);
    }

    private void IsOn(bool on) => _twoStep.GetStatusAsync(_userId, Arg.Any<CancellationToken>())
        .Returns(on ? new TwoStepStatus(true, new DateTime(2026, 12, 26, 9, 0, 0, DateTimeKind.Utc), 7) : new TwoStepStatus(false, null, 0));

    private TwoStepGuard Guard() => new(_identity, _providers, _user, News());

    private TwoStepNews News() => new(_db, _identity, _twoStep, _renderer, _notifications, _settings, _log);

    private Task<TwoStepSetupResponse> BeginAsync(IdentityProof? proof = null, string? code = null, bool isRecoveryCode = false) =>
        new BeginTwoStepHandler(Guard(), _identity, _twoStep, _user, _qr).Handle(
            new BeginTwoStepCommand(new BeginTwoStepRequest(proof ?? Password, code, isRecoveryCode)), default);

    private Task<RecoveryCodesResponse> ConfirmAsync(string code) =>
        Audited(new ConfirmTwoStepCommand(new ConfirmTwoStepRequest(code)),
            c => new ConfirmTwoStepHandler(Guard(), _identity, _twoStep, News()).Handle(c, default));

    private Task<Unit> TurnOffAsync(IdentityProof? proof = null, string code = AppCode, bool isRecoveryCode = false) =>
        Audited(new TurnOffTwoStepCommand(new ChangeTwoStepRequest(proof ?? Password, code, isRecoveryCode)), async c =>
        {
            await new TurnOffTwoStepHandler(Guard(), _twoStep, _user, News()).Handle(c, default);
            return Unit.Value;
        });

    private Task<RecoveryCodesResponse> RenewAsync(IdentityProof? proof = null, string code = AppCode) =>
        Audited(new RenewRecoveryCodesCommand(new ChangeTwoStepRequest(proof ?? Password, code)),
            c => new RenewRecoveryCodesHandler(Guard(), _twoStep, News()).Handle(c, default));

    /// <summary>Through the audit behaviour, as every command goes.</summary>
    private Task<TResponse> Audited<TCommand, TResponse>(TCommand command, Func<TCommand, Task<TResponse>> handle) where TCommand : notnull =>
        new AuditLogBehavior<TCommand, TResponse>(_db, _user, Substitute.For<ICurrentTenant>())
            .Handle(command, _ => handle(command), default);

    private List<AuditLogEntry> Audit() => [.. _db.AuditLogEntries];

    // ── who, and what they show first ───────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AnAdminActingAsAStudio_ChangesNothing()
    {
        _user.IsImpersonating.Returns(true);
        IsOn(true);

        await FluentActions.Awaiting(() => BeginAsync()).Should().ThrowAsync<ForbiddenException>();
        await FluentActions.Awaiting(() => ConfirmAsync(AppCode)).Should().ThrowAsync<ForbiddenException>();
        await FluentActions.Awaiting(() => TurnOffAsync()).Should().ThrowAsync<ForbiddenException>();
        await FluentActions.Awaiting(() => RenewAsync()).Should().ThrowAsync<ForbiddenException>();
        await NothingChangedAsync();
    }

    [Fact]
    public async Task ADeviceThatWasSignedOut_ChangesNothing()
    {
        _identity.IsCallerSessionEndedAsync(_userId, Arg.Any<CancellationToken>()).Returns(true);
        IsOn(true);

        await FluentActions.Awaiting(() => BeginAsync()).Should().ThrowAsync<SessionEndedException>();
        await FluentActions.Awaiting(() => ConfirmAsync(AppCode)).Should().ThrowAsync<SessionEndedException>();
        await FluentActions.Awaiting(() => TurnOffAsync()).Should().ThrowAsync<SessionEndedException>();
        await FluentActions.Awaiting(() => RenewAsync()).Should().ThrowAsync<SessionEndedException>();
        await NothingChangedAsync();
    }

    [Theory]
    [InlineData("wrong", null)]
    [InlineData(null, "a-google-token")] // an account with a password shows the password, whatever else it could show
    public async Task WithoutTheRightPassword_NothingChanges(string? password, string? idToken)
    {
        IdentityProof proof = new(password, idToken is null ? null : "google", idToken);
        IsOn(true);

        await FluentActions.Awaiting(() => BeginAsync(proof, AppCode)).Should().ThrowAsync<BusinessRuleViolationException>().WithMessage("Incorrect password.");
        await FluentActions.Awaiting(() => TurnOffAsync(proof)).Should().ThrowAsync<BusinessRuleViolationException>().WithMessage("Incorrect password.");
        await FluentActions.Awaiting(() => RenewAsync(proof)).Should().ThrowAsync<BusinessRuleViolationException>().WithMessage("Incorrect password.");
        await NothingChangedAsync();
    }

    [Theory]
    [InlineData("google")]
    [InlineData("apple")]
    public async Task AnAccountWithoutAPassword_ShowsANewSignInWithItsProvider(string provider)
    {
        _identity.HasPasswordAsync(_userId, Arg.Any<CancellationToken>()).Returns(false);
        OAuthUserInfo info = new("OWNER@example.com", "sub", null, EmailVerified: true);
        _providers.ValidateGoogleTokenAsync("token-google", Arg.Any<CancellationToken>()).Returns(info);
        _providers.ValidateAppleTokenAsync("token-apple", Arg.Any<CancellationToken>()).Returns(info);

        TwoStepSetupResponse setup = await BeginAsync(new IdentityProof(null, provider, $"token-{provider}"));

        setup.Key.Should().Be("THEKEY");
        await _identity.DidNotReceive().CheckOwnPasswordAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("someone.else@example.com", true)]
    [InlineData(Email, false)]
    public async Task ASignInOfAnotherAddress_OrAnUnconfirmedOne_ProvesNothing(string address, bool verified)
    {
        _identity.HasPasswordAsync(_userId, Arg.Any<CancellationToken>()).Returns(false);
        _providers.ValidateGoogleTokenAsync("token", Arg.Any<CancellationToken>()).Returns(new OAuthUserInfo(address, "sub", null, verified));

        await FluentActions.Awaiting(() => BeginAsync(new IdentityProof(null, "google", "token")))
            .Should().ThrowAsync<BusinessRuleViolationException>().WithMessage("That's another account*");
        await NothingChangedAsync();
    }

    [Fact]
    public async Task AProviderTokenThatIsNoGood_IsRefusedInWords()
    {
        _identity.HasPasswordAsync(_userId, Arg.Any<CancellationToken>()).Returns(false);
        _providers.ValidateGoogleTokenAsync("token", Arg.Any<CancellationToken>()).Throws(new InvalidOperationException("Invalid Google ID token."));

        await FluentActions.Awaiting(() => BeginAsync(new IdentityProof(null, "google", "token")))
            .Should().ThrowAsync<BusinessRuleViolationException>().WithMessage("That didn't work. Try again.");
    }

    // ── switching on, and moving to another phone ───────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("client")]
    [InlineData("artist")]
    public async Task ARoleThatIsntOfferedIt_CantStart_ButKeepsWhatIsOn(string role)
    {
        SignedInAs(role);
        await FluentActions.Awaiting(() => BeginAsync()).Should().ThrowAsync<ForbiddenException>();
        await NothingChangedAsync();

        IsOn(true); // switched on as an owner, now an artist
        (await BeginAsync(code: AppCode)).Key.Should().Be("THEKEY");
        await TurnOffAsync();
        await _twoStep.Received(1).TurnOffAsync(_userId, Arg.Any<CancellationToken>());
    }

    /// <summary>Whoever registered somebody else's address must not be able to shut them out of it.</summary>
    [Fact]
    public async Task WithoutAConfirmedEmail_NothingStarts_ButWhatIsOnCanMove()
    {
        _identity.IsEmailConfirmedAsync(_userId, Arg.Any<CancellationToken>()).Returns(false);

        await FluentActions.Awaiting(() => BeginAsync()).Should().ThrowAsync<EmailNotConfirmedException>();
        await NothingChangedAsync();

        IsOn(true);
        (await BeginAsync(code: AppCode)).Key.Should().Be("THEKEY");
    }

    [Fact]
    public async Task Starting_AnswersWithAnImageAndTheKeyAsText()
    {
        TwoStepSetupResponse setup = await BeginAsync();

        setup.Should().Be(new TwoStepSetupResponse("data:image/png;base64,AQID", "THEKEY"));
        Audit().Should().BeEmpty("nothing is on yet");
        _subjects.Should().BeEmpty();
    }

    [Theory]
    [InlineData(null, false, false)]
    [InlineData("000000", false, false)]
    [InlineData(AppCode, false, true)]
    [InlineData(RecoveryCode, true, true)]
    public async Task WhenItIsOn_AnotherPhoneNeedsACodeToo(string? code, bool isRecoveryCode, bool works)
    {
        IsOn(true);

        if (works)
        {
            (await BeginAsync(code: code, isRecoveryCode: isRecoveryCode)).Key.Should().Be("THEKEY");
            _subjects.Should().Equal(isRecoveryCode ? ["A recovery code was used"] : []);
            Audit().Select(a => (a.Action, a.Metadata)).Should().Equal(
                isRecoveryCode ? [(AuditActions.TwoStepRecoveryCodeUsed, "{\"left\":7}")] : []);
        }
        else
        {
            await FluentActions.Awaiting(() => BeginAsync(code: code)).Should().ThrowAsync<WrongTwoStepCodeException>();
            await NothingChangedAsync();
        }
    }

    [Fact]
    public async Task TheFirstRightCode_SwitchesItOn_SignsTheOthersOut_AndSaysSo()
    {
        RecoveryCodesResponse response = await ConfirmAsync(AppCode);

        response.Codes.Should().Equal(Codes);
        await _identity.Received(1).KeepOnlyThisDeviceAsync(_userId, Arg.Any<CancellationToken>());
        _subjects.Should().Equal("Two-step sign-in is on");
        Audit().Should().ContainSingle().Which.Should().BeEquivalentTo(new
        {
            Action = AuditActions.TwoStepTurnedOn,
            ActorUserId = _userId,
            TargetId = _userId,
            TargetType = AuditTargetTypes.User,
            Metadata = "{}",
        });
    }

    /// <summary>The browser goes away the moment it is on: the others are signed out, the row is there, the email goes.</summary>
    [Fact]
    public async Task OnceItIsOn_TheRestHappensAlsoWithoutTheBrowser()
    {
        using CancellationTokenSource browser = new();
        ConfirmTwoStepCommand command = new(new ConfirmTwoStepRequest(AppCode));
        _twoStep.ConfirmAsync(_userId, AppCode, Arg.Any<CancellationToken>()).Returns(_ => { browser.Cancel(); return Codes; });
        _identity.KeepOnlyThisDeviceAsync(_userId, Arg.Any<CancellationToken>()).Returns(call =>
        {
            call.Arg<CancellationToken>().ThrowIfCancellationRequested();
            return Task.CompletedTask;
        });

        await new AuditLogBehavior<ConfirmTwoStepCommand, RecoveryCodesResponse>(_db, _user, Substitute.For<ICurrentTenant>()).Handle(
            command, ct => new ConfirmTwoStepHandler(Guard(), _identity, _twoStep, News()).Handle(command, browser.Token), browser.Token);

        await _identity.Received(1).KeepOnlyThisDeviceAsync(_userId, CancellationToken.None);
        await _notifications.Received(1).SendEmailAsync(Email, "Two-step sign-in is on", Arg.Any<string>(), CancellationToken.None);
        Audit().Should().ContainSingle();
    }

    [Fact]
    public async Task AWrongFirstCode_LeavesItOff()
    {
        await FluentActions.Awaiting(() => ConfirmAsync("000000")).Should().ThrowAsync<WrongTwoStepCodeException>();

        await _identity.DidNotReceive().KeepOnlyThisDeviceAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        Audit().Should().BeEmpty();
        _subjects.Should().BeEmpty();
    }

    [Fact]
    public async Task WhenItWasOnBefore_TheNewsIsThatItMoved()
    {
        IsOn(true);

        await ConfirmAsync(AppCode);

        _subjects.Should().Equal("Two-step sign-in moved to another app");
        Audit().Should().ContainSingle().Which.Action.Should().Be(AuditActions.TwoStepMoved);
    }

    // ── switching off, and new codes ────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(AppCode, false)]
    [InlineData(RecoveryCode, true)]
    public async Task SwitchingOff_TakesTheProofAndACode(string code, bool isRecoveryCode)
    {
        IsOn(true);

        await TurnOffAsync(code: code, isRecoveryCode: isRecoveryCode);

        await _twoStep.Received(1).TurnOffAsync(_userId, Arg.Any<CancellationToken>());
        _subjects.Should().Equal("Two-step sign-in is off");
        Audit().Select(a => a.Action).Should().Equal(isRecoveryCode
            ? [AuditActions.TwoStepRecoveryCodeUsed, AuditActions.TwoStepTurnedOff]
            : [AuditActions.TwoStepTurnedOff]);
    }

    [Fact]
    public async Task ARightPasswordWithAWrongCode_ChangesNothing()
    {
        IsOn(true);

        await FluentActions.Awaiting(() => TurnOffAsync(code: "000000")).Should().ThrowAsync<WrongTwoStepCodeException>();
        await FluentActions.Awaiting(() => RenewAsync(code: "000000")).Should().ThrowAsync<WrongTwoStepCodeException>();
        await NothingChangedAsync();
    }

    [Theory]
    [InlineData("admin")]
    [InlineData("owner", "admin")] // a token's first role isn't the whole story
    public async Task AnAdmin_CantSwitchItOff(params string[] roles)
    {
        SignedInAs(roles);
        IsOn(true);

        await FluentActions.Awaiting(() => TurnOffAsync()).Should().ThrowAsync<ForbiddenException>();
        await NothingChangedAsync();
    }

    [Fact]
    public async Task TwoRequestsToSwitchOff_TellTheOwnerOnce()
    {
        IsOn(true);
        _twoStep.TurnOffAsync(_userId, Arg.Any<CancellationToken>()).Returns(_userId, (Guid?)null);

        await TurnOffAsync();
        await TurnOffAsync();

        _subjects.Should().ContainSingle();
        Audit().Should().ContainSingle();
    }

    [Fact]
    public async Task NewRecoveryCodes_AreShownOnce_AndTheEmailHoldsNone()
    {
        IsOn(true);

        (await RenewAsync()).Codes.Should().Equal(Codes);

        _subjects.Should().Equal("You have new recovery codes");
        string body = (string)_notifications.ReceivedCalls().Single().GetArguments()[2]!;
        body.Should().NotContainAny(Codes);
        Audit().Should().ContainSingle().Which.Metadata.Should().Be("{}");
    }

    // ── the second step itself ──────────────────────────────────────────────────────────────────────────────────

    private Task<AuthResponse> FinishAsync(SecondStepSignIn answer, bool isRecoveryCode = false)
    {
        string code = isRecoveryCode ? RecoveryCode : AppCode;
        _identity.FinishSecondStepAsync("a-ticket", code, isRecoveryCode, Arg.Any<CancellationToken>()).Returns(answer);
        return new FinishSecondStepHandler(_identity, News()).Handle(
            new FinishSecondStepCommand(new SecondStepRequest("a-ticket", code, isRecoveryCode)), default);
    }

    [Fact]
    public async Task ARightCode_AnswersWithTheTokens_AndTellsNobody()
    {
        AuthResponse response = await FinishAsync(new SecondStepSignIn(SecondStepOutcome.SignedIn, _userId, "access", "refresh"));

        response.Should().Be(new AuthResponse("access", "refresh"));
        _subjects.Should().BeEmpty();
        Audit().Should().BeEmpty();
    }

    [Theory]
    [InlineData(7, "You have 7 left.")]
    [InlineData(1, "You have 1 left.")]
    [InlineData(0, "That was the last one.")]
    public async Task ARecoveryCode_IsRecorded_AndTheOwnerReadsHowManyAreLeft(int left, string sentence)
    {
        _twoStep.GetStatusAsync(_userId, Arg.Any<CancellationToken>()).Returns(new TwoStepStatus(true, null, left));

        await FinishAsync(new SecondStepSignIn(SecondStepOutcome.SignedIn, _userId, "access", "refresh"), isRecoveryCode: true);

        _subjects.Should().Equal("A recovery code was used");
        ((string)_notifications.ReceivedCalls().Single().GetArguments()[2]!).Should().Contain(sentence).And.NotContain(RecoveryCode);
        AuditLogEntry entry = Audit().Should().ContainSingle().Subject;
        entry.Should().BeEquivalentTo(new { Action = AuditActions.TwoStepRecoveryCodeUsed, ActorUserId = _userId, ActorRole = "owner", TargetId = _userId, StudioId = (Guid?)null });
        JsonSerializer.Deserialize<Dictionary<string, int>>(entry.Metadata).Should().Equal(new Dictionary<string, int> { ["left"] = left });
    }

    /// <summary>The code is used up and the session has started: whoever had to use one may have no other way in.</summary>
    [Fact]
    public async Task ARecoveryCodeThatCantBeRecorded_StillSignsIn()
    {
        _identity.GetUserRolesAsync(_userId, Arg.Any<CancellationToken>()).ThrowsAsync(new TimeoutException());

        (await FinishAsync(new SecondStepSignIn(SecondStepOutcome.SignedIn, _userId, "access", "refresh"), isRecoveryCode: true))
            .Should().Be(new AuthResponse("access", "refresh"));

        _log.Entries.Should().ContainSingle(e => e.Level == LogLevel.Error && e.Message.Contains(_userId.ToString()));
        _subjects.Should().Equal("A recovery code was used");
    }

    [Fact]
    public async Task AWrongCode_AsksAgain_AndTheLastOneEndsIt()
    {
        await FluentActions.Awaiting(() => FinishAsync(new SecondStepSignIn(SecondStepOutcome.WrongCode, _userId)))
            .Should().ThrowAsync<WrongTwoStepCodeException>().WithMessage("*Check the time on your phone*");
        await FluentActions.Awaiting(() => FinishAsync(new SecondStepSignIn(SecondStepOutcome.WrongCode, _userId), isRecoveryCode: true))
            .Should().ThrowAsync<WrongTwoStepCodeException>().WithMessage("*used before*");
        await FluentActions.Awaiting(() => FinishAsync(new SecondStepSignIn(SecondStepOutcome.LastTryWrong, _userId)))
            .Should().ThrowAsync<SecondStepOverException>();
        _subjects.Should().BeEmpty();
    }

    [Fact]
    public async Task ATicketThatIsOver_SendsThePersonBackToSigningIn_AndRecordsNothing()
    {
        await FluentActions.Awaiting(() => FinishAsync(new SecondStepSignIn(SecondStepOutcome.Over)))
            .Should().ThrowAsync<SecondStepOverException>().WithMessage("This took too long. Sign in again.");
        Audit().Should().BeEmpty();
    }

    // ── the email, and the state ────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnEmailThatFails_DoesntUndoAnything_AndTheLogHasNoAddress(bool isATimeout)
    {
        _notifications.SendEmailAsync(Email, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Throws(isATimeout ? new OperationCanceledException() : new InvalidOperationException($"could not reach {Email}"));

        (await ConfirmAsync(AppCode)).Codes.Should().Equal(Codes);

        (LogLevel level, string message) = _log.Entries.Should().ContainSingle().Subject;
        level.Should().Be(LogLevel.Warning);
        message.Should().Contain(_userId.ToString()).And.NotContain(Email);
    }

    [Theory]
    [InlineData("owner", false, true, false)]
    [InlineData("admin", false, true, false)]
    [InlineData("artist", false, false, false)]
    [InlineData("client", false, false, false)]
    [InlineData("owner", true, true, true)]
    [InlineData("admin", true, true, false)]
    [InlineData("artist", true, false, true)]
    public async Task TheState_SaysWhatThePageNeeds(string role, bool on, bool isOffered, bool canTurnOff)
    {
        SignedInAs(role);
        IsOn(on);

        TwoStepStatusResponse state = await new GetTwoStepStatusHandler(_identity, _twoStep, _user).Handle(new GetTwoStepStatusQuery(), default);

        state.Should().BeEquivalentTo(new { IsOffered = isOffered, On = on, CanTurnOff = canTurnOff, HasPassword = true, RecoveryCodesLeft = on ? 7 : 0 });
    }

    [Fact]
    public async Task TheState_WhileActingAsAStudio_ShowsNothingOfThatAccount()
    {
        _user.IsImpersonating.Returns(true);
        IsOn(true);

        (await new GetTwoStepStatusHandler(_identity, _twoStep, _user).Handle(new GetTwoStepStatusQuery(), default))
            .Should().Be(new TwoStepStatusResponse(false, false, null, 0, false, false));
    }

    [Fact]
    public void WhatIsMissing_IsNamedBeforeTheHandlerRuns()
    {
        IdentityProof nothing = new();
        new BeginTwoStepValidator().Validate(new BeginTwoStepCommand(new BeginTwoStepRequest(nothing))).IsValid.Should().BeFalse();
        new BeginTwoStepValidator().Validate(new BeginTwoStepCommand(new BeginTwoStepRequest(null!))).IsValid.Should().BeFalse();
        new BeginTwoStepValidator().Validate(new BeginTwoStepCommand(new BeginTwoStepRequest(Password))).IsValid.Should().BeTrue();
        new ConfirmTwoStepValidator().Validate(new ConfirmTwoStepCommand(new ConfirmTwoStepRequest(""))).IsValid.Should().BeFalse();
        new ConfirmTwoStepValidator().Validate(new ConfirmTwoStepCommand(new ConfirmTwoStepRequest(new string('1', 33)))).IsValid.Should().BeFalse();
        new TurnOffTwoStepValidator().Validate(new TurnOffTwoStepCommand(new ChangeTwoStepRequest(Password, ""))).IsValid.Should().BeFalse();
        new RenewRecoveryCodesValidator().Validate(new RenewRecoveryCodesCommand(new ChangeTwoStepRequest(nothing, AppCode))).IsValid.Should().BeFalse();
        new FinishSecondStepValidator().Validate(new FinishSecondStepCommand(new SecondStepRequest("", AppCode))).IsValid.Should().BeFalse();
        new FinishSecondStepValidator().Validate(new FinishSecondStepCommand(new SecondStepRequest("a-ticket", RecoveryCode, true))).IsValid.Should().BeTrue();
    }

    private async Task NothingChangedAsync()
    {
        await _twoStep.DidNotReceive().OfferKeyAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        await _twoStep.DidNotReceive().ConfirmAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _twoStep.DidNotReceive().TurnOffAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        await _twoStep.DidNotReceive().RenewRecoveryCodesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        _subjects.Should().BeEmpty();
        Audit().Should().BeEmpty();
    }
}
