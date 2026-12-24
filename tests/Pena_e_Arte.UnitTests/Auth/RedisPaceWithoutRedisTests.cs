using FluentAssertions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.UnitTests.Helpers;
using StackExchange.Redis;

namespace Pena_e_Arte.UnitTests.Auth;

/// <summary>Sign-in and account emails go on without Redis, with one warning a minute that names nobody. What the scripts
/// do is tested against a real Redis (SignInPaceIntegrationTests).</summary>
public class RedisPaceWithoutRedisTests
{
    private const string Email = "ana@example.com";

    private readonly IConnectionMultiplexer _redis = Substitute.For<IConnectionMultiplexer>();
    private readonly IDatabase _db = Substitute.For<IDatabase>();
    private readonly ListLogger<RedisSignInPace> _signInLog = new();
    private readonly ListLogger<RedisAuthMailPace> _mailLog = new();
    private readonly SteppingClock _clock = new();

    public RedisPaceWithoutRedisTests()
    {
        _redis.IsConnected.Returns(true);
        _redis.GetDatabase(Arg.Any<int>(), Arg.Any<object?>()).Returns(_db);
    }

    private RedisSignInPace SignIn() => new(_redis, _clock, _signInLog);
    private RedisAuthMailPace Mail() => new(_redis, _clock, _mailLog);

    private void ScriptAnswers(Func<Task<RedisResult>> answer) =>
        _db.ScriptEvaluateAsync(Arg.Any<string>(), Arg.Any<RedisKey[]>(), Arg.Any<RedisValue[]>(), Arg.Any<CommandFlags>())
            .Returns(_ => answer());

    [Fact]
    public async Task Disconnected_EverythingGoesAhead_AndNoCallWaitsForAReconnect()
    {
        _redis.IsConnected.Returns(false);

        (await SignIn().TryAsync(Email, "203.0", default)).Should().Be(default(SignInPaceAnswer));
        await SignIn().ClearAsync(Email, "203.0", default);
        (await Mail().TryTakeAsync(AuthMailKinds.PasswordReset, Email, default)).Should().Be(TimeSpan.Zero);
        await Mail().GiveBackAsync(AuthMailKinds.PasswordReset, Email, default);

        _db.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task AFailingRedis_LetsTheTryGoAhead_AndNamesNobody()
    {
        ScriptAnswers(() => throw new RedisTimeoutException($"slow key for {Email}", CommandStatus.Sent));
        _db.KeyDeleteAsync(Arg.Any<RedisKey[]>(), Arg.Any<CommandFlags>()).ThrowsAsync(new RedisException(Email));

        (await SignIn().TryAsync(Email, null, default)).Should().Be(default(SignInPaceAnswer));
        await SignIn().ClearAsync(Email, null, default);
        (await Mail().TryTakeAsync(AuthMailKinds.ConfirmEmail, Email, default)).Should().Be(TimeSpan.Zero);

        string[] logged = [.. _signInLog.Entries.Select(e => e.Message), .. _mailLog.Entries.Select(e => e.Message)];
        logged.Should().HaveCount(3).And.NotContain(line => line.Contains("ana", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task AnAnswerThatNeverComes_IsNotWaitedFor()
    {
        ScriptAnswers(() => new TaskCompletionSource<RedisResult>().Task);

        (await SignIn().TryAsync(Email, "203.0", default).WaitAsync(TimeSpan.FromSeconds(10)))
            .Should().Be(default(SignInPaceAnswer));
        _signInLog.Entries.Should().ContainSingle(e => e.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task TheWarning_ComesOnceAMinute_WithHowManyItStandsFor()
    {
        _redis.IsConnected.Returns(false);
        RedisSignInPace pace = SignIn();

        for (int i = 0; i < 5; i++) await pace.TryAsync(Email, "203.0", default);
        _signInLog.Entries.Should().ContainSingle();
        _clock.Now = _clock.Now.AddMinutes(1);
        await pace.TryAsync(Email, "203.0", default);

        _signInLog.Entries.Should().HaveCount(2);
        _signInLog.Entries[1].Message.Should().Contain("5 time(s)");
    }

    private sealed class SteppingClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 23, 20, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
