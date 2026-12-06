using FluentAssertions;
using FluentValidation.TestHelper;
using NSubstitute;
using Pena_e_Arte.Application.Auth.Sessions;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Auth;

/// <summary>PB3: the "Signed-in devices" list and the sign-out commands. The session rules themselves are tested on
/// MySQL (UserSessionsIntegrationTests); here: whose sessions are shown, and what each outcome becomes.</summary>
public class UserSessionHandlersTests
{
    private static readonly DateTime Now = new(2026, 12, 6, 12, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Me = Guid.NewGuid();

    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly IIdentityService _identity = Substitute.For<IIdentityService>();
    private readonly ICurrentUser _currentUser = Substitute.For<ICurrentUser>();
    private readonly IRequestSessionContext _device = Substitute.For<IRequestSessionContext>();

    public UserSessionHandlersTests()
    {
        _currentUser.UserId.Returns(Me);
        _currentUser.IsImpersonating.Returns(false);
    }

    private UserSession Add(Guid userId, string label, DateTime lastUsed, DateTime? expiresAt = null, DateTime? revokedAt = null)
    {
        UserSession session = new()
        {
            UserId = userId,
            TokenHash = Guid.NewGuid().ToString("N"),
            DeviceLabel = label,
            IpPrefix = "203.0",
            CreatedAt = lastUsed.AddDays(-3),
            LastUsedAt = lastUsed,
            ExpiresAt = expiresAt ?? Now.AddDays(20),
            RevokedAt = revokedAt,
        };
        _db.UserSessions.Add(session);
        _db.SaveChanges();
        return session;
    }

    private Task<IReadOnlyList<UserSessionResponse>> ListAsync() =>
        new GetMySessionsHandler(_db, _currentUser, _device, new FixedTimeProvider(new DateTimeOffset(Now)))
            .Handle(new GetMySessionsQuery(), default);

    // ── The list ───────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task TheList_ShowsMyLiveDevices_ThisOneFirst_ThenMostRecentlyActive()
    {
        UserSession phone = Add(Me, "Safari on iOS", Now.AddHours(-1));
        UserSession laptop = Add(Me, "Chrome on Windows", Now.AddDays(-2));
        UserSession tablet = Add(Me, "Chrome on Android", Now.AddMinutes(-5));
        _device.SessionId.Returns(laptop.Id);

        IReadOnlyList<UserSessionResponse> list = await ListAsync();

        list.Select(s => s.Id).Should().Equal(laptop.Id, tablet.Id, phone.Id);
        list.Select(s => s.Current).Should().Equal(true, false, false);
        list[0].Device.Should().Be("Chrome on Windows");
        list[0].LastActiveAt.Should().Be(Now.AddDays(-2));
        list[0].SignedInAt.Should().Be(Now.AddDays(-5));
        list[0].LastActiveAt.Kind.Should().Be(DateTimeKind.Utc, "the browser needs to know these are UTC");
    }

    [Fact]
    public async Task TheList_LeavesOutSignedOutAndExpiredDevices_AndEveryoneElses()
    {
        UserSession mine = Add(Me, "Chrome on Windows", Now.AddHours(-1));
        Add(Me, "signed out", Now.AddHours(-2), revokedAt: Now.AddHours(-1));
        Add(Me, "expired", Now.AddDays(-40), expiresAt: Now.AddSeconds(-1));
        Add(Guid.NewGuid(), "someone else's", Now.AddMinutes(-1));
        _device.SessionId.Returns(mine.Id);

        IReadOnlyList<UserSessionResponse> list = await ListAsync();

        list.Should().ContainSingle().Which.Id.Should().Be(mine.Id);
    }

    [Fact]
    public async Task TheList_CarriesNoAddressAndNothingOfTheToken()
    {
        UserSession mine = Add(Me, "Chrome on Windows", Now.AddHours(-1));

        IReadOnlyList<UserSessionResponse> list = await ListAsync();

        string json = System.Text.Json.JsonSerializer.Serialize(list);
        json.Should().NotContain("203.0").And.NotContain(mine.TokenHash);
        typeof(UserSessionResponse).GetProperties().Select(p => p.Name)
            .Should().BeEquivalentTo("Id", "Device", "SignedInAt", "LastActiveAt", "Current");
    }

    [Fact]
    public async Task ATokenFromBeforeSessions_MarksNoDeviceAsThisOne()
    {
        Add(Me, "Chrome on Windows", Now.AddHours(-1));
        _device.SessionId.Returns((Guid?)null);

        (await ListAsync()).Should().ContainSingle().Which.Current.Should().BeFalse();
    }

    [Fact]
    public async Task WhileActingAsAStudio_TheListIsEmpty()
    {
        Add(Me, "the admin's own laptop", Now.AddHours(-1));
        _currentUser.IsImpersonating.Returns(true);

        (await ListAsync()).Should().BeEmpty();
    }

    // ── Signing one device out ─────────────────────────────────────────────────────────────────────────────────────

    private Task RevokeAsync(Guid sessionId) =>
        new RevokeMySessionHandler(_identity, _currentUser, _device).Handle(new RevokeMySessionCommand(sessionId), default);

    [Fact]
    public async Task SigningADeviceOut_AsksForMyOwnSession_FromThisDevice()
    {
        Guid thisDevice = Guid.NewGuid();
        Guid other = Guid.NewGuid();
        _device.SessionId.Returns(thisDevice);
        _identity.RevokeSessionAsync(Me, thisDevice, other, Arg.Any<CancellationToken>()).Returns(SessionRevokeOutcome.Done);

        await RevokeAsync(other);

        await _identity.Received(1).RevokeSessionAsync(Me, thisDevice, other, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ASessionThatIsNotMineOrNotThere_Is404()
    {
        _identity.RevokeSessionAsync(default, default, default, default).ReturnsForAnyArgs(SessionRevokeOutcome.NotFound);

        await FluentActions.Awaiting(() => RevokeAsync(Guid.NewGuid())).Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task ADeviceThatIsItselfSignedOut_Is403()
    {
        _identity.RevokeSessionAsync(default, default, default, default).ReturnsForAnyArgs(SessionRevokeOutcome.CallerSessionEnded);

        (await FluentActions.Awaiting(() => RevokeAsync(Guid.NewGuid())).Should().ThrowAsync<ForbiddenException>())
            .WithMessage("*no longer signed in*");
    }

    [Fact]
    public void TheSessionId_IsRequired()
    {
        RevokeMySessionValidator validator = new();

        validator.TestValidate(new RevokeMySessionCommand(Guid.Empty)).ShouldHaveValidationErrorFor(x => x.SessionId);
        validator.TestValidate(new RevokeMySessionCommand(Guid.NewGuid())).ShouldNotHaveAnyValidationErrors();
    }

    // ── Signing the others out ─────────────────────────────────────────────────────────────────────────────────────

    private Task<RevokeOtherSessionsResponse> RevokeOthersAsync() =>
        new RevokeOtherSessionsHandler(_identity, _currentUser, _device).Handle(new RevokeOtherSessionsCommand(), default);

    [Fact]
    public async Task SigningTheOthersOut_KeepsThisDevice_AndSaysHowMany()
    {
        Guid thisDevice = Guid.NewGuid();
        _device.SessionId.Returns(thisDevice);
        _identity.RevokeOtherSessionsAsync(Me, thisDevice, Arg.Any<CancellationToken>())
            .Returns((SessionRevokeOutcome.Done, 3));

        (await RevokeOthersAsync()).SignedOut.Should().Be(3);
    }

    [Fact]
    public async Task SigningTheOthersOut_FromASignedOutDevice_Is403()
    {
        _identity.RevokeOtherSessionsAsync(default, default, default)
            .ReturnsForAnyArgs((SessionRevokeOutcome.CallerSessionEnded, 0));

        await FluentActions.Awaiting(RevokeOthersAsync).Should().ThrowAsync<ForbiddenException>();
    }

    [Fact]
    public async Task WhileActingAsAStudio_NoDeviceCanBeSignedOut()
    {
        _currentUser.IsImpersonating.Returns(true);

        await FluentActions.Awaiting(() => RevokeAsync(Guid.NewGuid())).Should().ThrowAsync<ForbiddenException>();
        await FluentActions.Awaiting(RevokeOthersAsync).Should().ThrowAsync<ForbiddenException>();
        await _identity.DidNotReceiveWithAnyArgs().RevokeSessionAsync(default, default, default, default);
        await _identity.DidNotReceiveWithAnyArgs().RevokeOtherSessionsAsync(default, default, default);
    }

    // ── Signing out ────────────────────────────────────────────────────────────────────────────────────────────────

    private Task SignOutAsync() =>
        new SignOutHandler(_identity, _currentUser, _device).Handle(new SignOutCommand(), default);

    [Fact]
    public async Task SigningOut_EndsThisDevicesSession()
    {
        Guid thisDevice = Guid.NewGuid();
        _device.SessionId.Returns(thisDevice);

        await SignOutAsync();

        await _identity.Received(1).SignOutAsync(Me, thisDevice, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SigningOut_WithATokenFromBeforeSessions_OrWhileActingAsAStudio_DoesNothing()
    {
        _device.SessionId.Returns((Guid?)null);
        await SignOutAsync();

        _device.SessionId.Returns(Guid.NewGuid());
        _currentUser.IsImpersonating.Returns(true);
        await SignOutAsync();

        await _identity.DidNotReceiveWithAnyArgs().SignOutAsync(default, default, default);
    }
}
