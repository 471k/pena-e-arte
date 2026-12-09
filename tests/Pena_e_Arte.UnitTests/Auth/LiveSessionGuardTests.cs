using FluentAssertions;
using NSubstitute;
using Pena_e_Arte.Application.Auth.Sessions;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.UnitTests.Auth;

/// <summary>SESS1: the guard in front of every handler that hands new tokens to a caller who is already signed in.</summary>
public class LiveSessionGuardTests
{
    private readonly IIdentityService _identity = Substitute.For<IIdentityService>();
    private readonly Guid _userId = Guid.NewGuid();

    [Fact]
    public async Task AnEndedSession_IsRefusedWith401_AndTheExpiredSessionSentence()
    {
        _identity.IsCallerSessionEndedAsync(_userId, Arg.Any<CancellationToken>()).Returns(true);

        Func<Task> act = () => _identity.EnsureCallerSessionLiveAsync(_userId, default);

        // UnauthorizedAccessException is what ExceptionMiddleware turns into a 401.
        (await act.Should().ThrowAsync<SessionEndedException>())
            .Which.Should().BeAssignableTo<UnauthorizedAccessException>()
            .Which.Message.Should().Be("Your session expired. Please sign in again.");
    }

    [Fact]
    public async Task ALiveSession_OrNoSessionClaim_PassesThrough()
    {
        // IsCallerSessionEndedAsync answers false for both: a live session, and a token that names none.
        _identity.IsCallerSessionEndedAsync(_userId, Arg.Any<CancellationToken>()).Returns(false);

        Func<Task> act = () => _identity.EnsureCallerSessionLiveAsync(_userId, default);

        await act.Should().NotThrowAsync();
        await _identity.Received(1).IsCallerSessionEndedAsync(_userId, Arg.Any<CancellationToken>());
    }
}
