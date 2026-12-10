using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using NSubstitute.Core;
using Pena_e_Arte.API.Authentication;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Services;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.UnitTests.Helpers;
using StackExchange.Redis;

namespace Pena_e_Arte.UnitTests.Auth;

/// <summary>
/// SESS2: the per-request session check. The Redis store (one key per ended session, a lifetime of the access token's
/// plus a minute, fail open with a throttled warning) and the two JWT bearer events (refuse an ended session with the
/// app's usual 401 body; leave a token without a session id alone).
/// </summary>
public class SessionRevocationTests
{
    private readonly IConnectionMultiplexer _redis = Substitute.For<IConnectionMultiplexer>();
    private readonly IDatabase _db = Substitute.For<IDatabase>();
    private readonly ListLogger<RedisSessionRevocationStore> _logs = new();
    private readonly SteppingClock _clock = new();

    public SessionRevocationTests()
    {
        _redis.IsConnected.Returns(true);
        _redis.GetDatabase(Arg.Any<int>(), Arg.Any<object?>()).Returns(_db);
    }

    private RedisSessionRevocationStore Store(int accessTokenMinutes = 15) => new(
        _redis,
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:AccessTokenExpiryMinutes"] = accessTokenMinutes.ToString(),
        }).Build(),
        _clock,
        _logs);

    private IEnumerable<ICall> SetCalls() =>
        _db.ReceivedCalls().Where(c => c.GetMethodInfo().Name == nameof(IDatabase.StringSetAsync));

    // ── the store ───────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Revoking_writes_one_key_per_session_that_lives_as_long_as_an_access_token_plus_a_minute()
    {
        Guid first = Guid.NewGuid(), second = Guid.NewGuid();

        await Store(accessTokenMinutes: 15).RevokeAsync([first, second], default);

        List<object?[]> writes = SetCalls().Select(c => c.GetArguments()).ToList();
        writes.Should().HaveCount(2);
        writes.Select(a => (string)(RedisKey)a[0]!).Should().BeEquivalentTo(
            RedisSessionRevocationStore.Key(first), RedisSessionRevocationStore.Key(second));
        writes.Should().OnlyContain(a => a.OfType<TimeSpan>().Single() == TimeSpan.FromMinutes(16));
        RedisSessionRevocationStore.Key(first).Should().Be("session-revoked:" + first.ToString("N"));
    }

    [Fact]
    public async Task Revoking_nothing_calls_Redis_not_at_all()
    {
        await Store().RevokeAsync([], default);

        _redis.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task A_failed_write_never_fails_the_sign_out_and_logs_ids_only()
    {
        _redis.GetDatabase(Arg.Any<int>(), Arg.Any<object?>())
            .Throws(new RedisConnectionException(ConnectionFailureType.SocketFailure, "down"));
        Guid session = Guid.NewGuid();

        Func<Task> act = () => Store().RevokeAsync([session], default);

        await act.Should().NotThrowAsync();
        _logs.Entries.Should().ContainSingle(e => e.Level == LogLevel.Warning)
            .Which.Message.Should().Contain(session.ToString());
    }

    [Fact]
    public async Task An_ended_session_is_revoked_with_one_Redis_read()
    {
        Guid session = Guid.NewGuid();
        _db.KeyExistsAsync(RedisSessionRevocationStore.Key(session), Arg.Any<CommandFlags>()).Returns(true);

        bool revoked = await Store().IsRevokedAsync(session, default);

        revoked.Should().BeTrue();
        _db.ReceivedCalls().Should().ContainSingle();
    }

    [Fact]
    public async Task A_live_session_is_not_revoked()
    {
        _db.KeyExistsAsync(Arg.Any<RedisKey>(), Arg.Any<CommandFlags>()).Returns(false);

        (await Store().IsRevokedAsync(Guid.NewGuid(), default)).Should().BeFalse();
        _logs.Entries.Should().BeEmpty();
    }

    [Fact]
    public async Task Redis_disconnected_allows_the_request_at_once_and_warns()
    {
        _redis.IsConnected.Returns(false);

        bool revoked = await Store().IsRevokedAsync(Guid.NewGuid(), default);

        revoked.Should().BeFalse("fail open: the tokens are short-lived");
        _db.ReceivedCalls().Should().BeEmpty("no read waits for a reconnect");
        _logs.Entries.Should().ContainSingle(e => e.Level == LogLevel.Warning)
            .Which.Message.Should().Contain("Session check skipped").And.Contain("not connected");
    }

    [Fact]
    public async Task A_failing_or_slow_read_allows_the_request_and_warns()
    {
        _db.KeyExistsAsync(Arg.Any<RedisKey>(), Arg.Any<CommandFlags>())
            .ThrowsAsync(new RedisTimeoutException("slow", CommandStatus.Sent));

        (await Store().IsRevokedAsync(Guid.NewGuid(), default)).Should().BeFalse();
        _logs.Entries.Should().ContainSingle(e => e.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task The_warning_is_written_at_most_once_a_minute_with_the_number_of_checks_skipped()
    {
        _redis.IsConnected.Returns(false);
        RedisSessionRevocationStore store = Store();

        for (int i = 0; i < 5; i++)
            await store.IsRevokedAsync(Guid.NewGuid(), default);
        _logs.Entries.Should().ContainSingle();

        _clock.Now = _clock.Now.AddMinutes(1);
        await store.IsRevokedAsync(Guid.NewGuid(), default);

        _logs.Entries.Should().HaveCount(2);
        _logs.Entries[1].Message.Should().Contain("5 request(s)", "four skipped after the first warning, plus this one");
    }

    // ── the JWT bearer events ───────────────────────────────────────────────────────────────────────────────────

    private static readonly AuthenticationScheme Scheme =
        new(JwtBearerDefaults.AuthenticationScheme, null, typeof(JwtBearerHandler));

    private static TokenValidatedContext Validated(ISessionRevocationStore store, params Claim[] claims)
    {
        ServiceCollection services = new();
        services.AddSingleton(store);
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        DefaultHttpContext http = new() { RequestServices = services.BuildServiceProvider() };
        return new TokenValidatedContext(http, Scheme, new JwtBearerOptions())
        {
            Principal = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")),
        };
    }

    [Fact]
    public async Task A_token_whose_session_ended_fails_authentication()
    {
        Guid session = Guid.NewGuid();
        ISessionRevocationStore store = Substitute.For<ISessionRevocationStore>();
        store.IsRevokedAsync(session, Arg.Any<CancellationToken>()).Returns(true);
        TokenValidatedContext context = Validated(store, new Claim(RefreshTokens.SessionIdClaim, session.ToString()));

        await SessionRevocationCheck.OnTokenValidatedAsync(context);

        context.Result.Should().NotBeNull();
        context.Result!.Failure.Should().BeOfType<SessionEndedException>();
    }

    [Fact]
    public async Task A_token_of_a_live_session_is_left_alone()
    {
        ISessionRevocationStore store = Substitute.For<ISessionRevocationStore>();
        TokenValidatedContext context = Validated(store, new Claim(RefreshTokens.SessionIdClaim, Guid.NewGuid().ToString()));

        await SessionRevocationCheck.OnTokenValidatedAsync(context);

        context.Result.Should().BeNull();
    }

    [Fact]
    public async Task A_token_without_a_session_id_is_not_checked()
    {
        ISessionRevocationStore store = Substitute.For<ISessionRevocationStore>();
        TokenValidatedContext context = Validated(store, new Claim("sub", Guid.NewGuid().ToString()));

        await SessionRevocationCheck.OnTokenValidatedAsync(context);

        context.Result.Should().BeNull();
        store.ReceivedCalls().Should().BeEmpty("an impersonation token, or one from before sessions, works until it expires");
    }

    [Fact]
    public async Task The_challenge_for_an_ended_session_is_the_apps_usual_401_body()
    {
        DefaultHttpContext http = new();
        http.Response.Body = new MemoryStream();
        JwtBearerChallengeContext context = new(http, Scheme, new JwtBearerOptions(), new AuthenticationProperties())
        {
            AuthenticateFailure = new SessionEndedException(),
        };

        await SessionRevocationCheck.OnChallengeAsync(context);

        context.Handled.Should().BeTrue();
        http.Response.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
        http.Response.Headers.WWWAuthenticate.ToString().Should().Contain("invalid_token");
        http.Response.Body.Position = 0;
        string body = await new StreamReader(http.Response.Body).ReadToEndAsync();
        body.Should().Be("{\"status\":401,\"message\":\"Your session expired. Please sign in again.\"}");
    }

    [Fact]
    public async Task Any_other_challenge_is_left_to_the_default()
    {
        DefaultHttpContext http = new();
        JwtBearerChallengeContext context = new(http, Scheme, new JwtBearerOptions(), new AuthenticationProperties())
        {
            AuthenticateFailure = new SecurityTokenExpiredStandIn(),
        };

        await SessionRevocationCheck.OnChallengeAsync(context);

        context.Handled.Should().BeFalse();
    }

    private sealed class SecurityTokenExpiredStandIn : Exception;

    private sealed class SteppingClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 10, 6, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
