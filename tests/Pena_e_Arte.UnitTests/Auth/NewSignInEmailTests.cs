using System.Text.RegularExpressions;
using FluentAssertions;
using FluentValidation.Results;
using MediatR;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Application.Auth.Sessions;
using Pena_e_Arte.Infrastructure.Jobs;
using Pena_e_Arte.Infrastructure.Services.MailKit;
using Pena_e_Arte.UnitTests.Helpers;
using StackExchange.Redis;

namespace Pena_e_Arte.UnitTests.Auth;

/// <summary>SIG1: who gets the new sign-in email, what a new device is, the email's text, and the job's once-only claim.</summary>
public class NewSignInEmailTests
{
    private static readonly DateTime T0 = new(2026, 12, 8, 22, 0, 0, DateTimeKind.Utc);

    // ── Roles ──────────────────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(true, "owner")]
    [InlineData(true, "admin")]
    [InlineData(true, "owner", "artist")]
    [InlineData(true, "Owner")]
    [InlineData(false, "artist")]
    [InlineData(false, "client")]
    [InlineData(false)]
    public void OnlyOwnersAndPlatformAdmins_GetTheEmail(bool expected, params string[] roles)
    {
        NewSignInEmail.RoleGetsEmail(roles).Should().Be(expected);
    }

    // ── New device ─────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void NoEarlierSessionAtAll_IsTheFirstSignIn()
    {
        SessionSeen current = new(Guid.NewGuid(), T0, "Chrome on Windows");

        NewSignInEmail.Decide(current, [current]).Should().Be(NewSignInEmailOutcome.FirstSignIn);
    }

    [Fact]
    public void AnEarlierSessionWithTheSameLabel_IsAKnownDevice()
    {
        SessionSeen earlier = new(Guid.NewGuid(), T0.AddDays(-3), "Chrome on Windows");
        SessionSeen current = new(Guid.NewGuid(), T0, "Chrome on Windows");

        NewSignInEmail.Decide(current, [earlier, current]).Should().Be(NewSignInEmailOutcome.KnownDevice);
    }

    [Fact]
    public void OnlyOtherLabelsBefore_IsANewDevice()
    {
        SessionSeen earlier = new(Guid.NewGuid(), T0.AddDays(-3), "Chrome on Windows");
        SessionSeen current = new(Guid.NewGuid(), T0, "Safari on iOS");

        NewSignInEmail.Decide(current, [earlier, current]).Should().Be(NewSignInEmailOutcome.Sent);
    }

    [Fact]
    public void ALabelThatDiffersOnlyInCase_IsANewDevice()
    {
        SessionSeen earlier = new(Guid.NewGuid(), T0.AddDays(-1), "chrome on windows");
        SessionSeen current = new(Guid.NewGuid(), T0, "Chrome on Windows");

        NewSignInEmail.Decide(current, [earlier, current]).Should().Be(NewSignInEmailOutcome.Sent);
    }

    [Fact]
    public void ASessionThatStartedLater_DoesNotMakeThisDeviceKnown()
    {
        SessionSeen older = new(Guid.NewGuid(), T0.AddDays(-1), "Firefox on Linux");
        SessionSeen current = new(Guid.NewGuid(), T0, "Safari on iOS");
        SessionSeen later = new(Guid.NewGuid(), T0.AddSeconds(2), "Safari on iOS");

        NewSignInEmail.Decide(current, [older, current, later]).Should().Be(NewSignInEmailOutcome.Sent);
        NewSignInEmail.Decide(later, [older, current, later]).Should().Be(NewSignInEmailOutcome.KnownDevice);
    }

    [Fact]
    public void TwoSessionsStartedAtTheSameInstant_ExactlyOneIsNew()
    {
        SessionSeen older = new(Guid.NewGuid(), T0.AddDays(-1), "Firefox on Linux");
        SessionSeen a = new(Guid.NewGuid(), T0, "Safari on iOS");
        SessionSeen b = new(Guid.NewGuid(), T0, "Safari on iOS");
        SessionSeen[] all = [older, a, b];

        NewSignInEmailOutcome[] outcomes = [NewSignInEmail.Decide(a, all), NewSignInEmail.Decide(b, all)];

        outcomes.Should().BeEquivalentTo(new[] { NewSignInEmailOutcome.Sent, NewSignInEmailOutcome.KnownDevice });
    }

    // ── Time ───────────────────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("2026-12-08T22:15:00Z", "Tuesday, 8 December 2026 at 23:15 (Europe/Tirane)")]
    [InlineData("2026-07-01T09:05:00Z", "Wednesday, 1 July 2026 at 11:05 (Europe/Tirane)")]
    public void TheTime_IsTiranaTime_WithTheZoneNamed(string utc, string expected)
    {
        DateTime instant = DateTime.Parse(utc, null, System.Globalization.DateTimeStyles.AdjustToUniversal);

        NewSignInEmail.TiranaTime(instant).Should().Be(expected);
    }

    // ── Validator ──────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void TheCommand_NeedsASessionId()
    {
        SendNewSignInEmailValidator validator = new();

        ValidationResult empty = validator.Validate(new SendNewSignInEmailCommand(Guid.Empty));
        ValidationResult given = validator.Validate(new SendNewSignInEmailCommand(Guid.NewGuid()));

        empty.IsValid.Should().BeFalse();
        given.IsValid.Should().BeTrue();
    }

    // ── The email ──────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void TheEmail_EncodesTheDevice_LinksToSignedInDevices_AndUsesTheBrandPalette()
    {
        string html = new EmailRenderer().RenderNewSignIn(
            "Tuesday, 8 December 2026 at 23:15 (Europe/Tirane)",
            "<img src=x onerror=alert(1)> on Windows",
            "https://app.tattooos.co/account/devices");

        html.Should().Contain("Tuesday, 8 December 2026 at 23:15 (Europe/Tirane)");
        html.Should().Contain("&lt;img src=x onerror=alert(1)&gt; on Windows").And.NotContain("<img");
        html.Should().Contain("href=\"https://app.tattooos.co/account/devices\"");
        html.Should().Contain("sign that device out, then change your password");
        Regex.Matches(html, "<h1 style=\"color:#19161D\">").Count.Should().Be(1);
        Regex.Matches(html, "background:#863BFF;color:#F5F1E8;").Count.Should().Be(1);
        html.Should().NotContainEquivalentOf("#7c3aed");
    }

    // ── The job: at most one email per session ────────────────────────────────────────────────────────────────────

    private sealed record JobRig(NewSignInEmailJob Job, ISender Sender, IDatabase Redis, ListLogger<NewSignInEmailJob> Log);

    private static JobRig BuildJob()
    {
        ISender sender = Substitute.For<ISender>();
        IDatabase database = Substitute.For<IDatabase>();
        IConnectionMultiplexer redis = Substitute.For<IConnectionMultiplexer>();
        redis.GetDatabase(Arg.Any<int>(), Arg.Any<object?>()).Returns(database);
        ListLogger<NewSignInEmailJob> log = new();
        return new JobRig(new NewSignInEmailJob(sender, redis, log), sender, database, log);
    }

    private static void ClaimReturns(IDatabase database, bool claimed) =>
        database.StringSetAsync(
                Arg.Any<RedisKey>(), Arg.Any<RedisValue>(), Arg.Any<TimeSpan?>(), Arg.Any<When>(), Arg.Any<CommandFlags>())
            .Returns(claimed);

    [Fact]
    public async Task TheFirstRun_ClaimsTheSession_AndSendsTheCommand()
    {
        JobRig rig = BuildJob();
        ClaimReturns(rig.Redis, true);
        Guid sessionId = Guid.NewGuid();

        await rig.Job.ExecuteAsync(sessionId);

        await rig.Redis.Received(1).StringSetAsync(
            (RedisKey)NewSignInEmailJob.ClaimKey(sessionId), Arg.Any<RedisValue>(), (TimeSpan?)NewSignInEmailJob.ClaimLifetime,
            When.NotExists, CommandFlags.None);
        await rig.Sender.Received(1).Send(
            Arg.Is<SendNewSignInEmailCommand>(c => c.SessionId == sessionId), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ASecondRunForTheSameSession_SendsNothing()
    {
        JobRig rig = BuildJob();
        ClaimReturns(rig.Redis, false);

        await rig.Job.ExecuteAsync(Guid.NewGuid());

        await rig.Sender.DidNotReceive().Send(Arg.Any<SendNewSignInEmailCommand>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task WithoutRedis_TheEmailStillGoes()
    {
        JobRig rig = BuildJob();
        rig.Redis.StringSetAsync(
                Arg.Any<RedisKey>(), Arg.Any<RedisValue>(), Arg.Any<TimeSpan?>(), Arg.Any<When>(), Arg.Any<CommandFlags>())
            .ThrowsAsync(new RedisException("down"));
        Guid sessionId = Guid.NewGuid();

        await rig.Job.ExecuteAsync(sessionId);

        await rig.Sender.Received(1).Send(
            Arg.Is<SendNewSignInEmailCommand>(c => c.SessionId == sessionId), Arg.Any<CancellationToken>());
        rig.Log.Messages(LogLevel.Warning).Should().ContainSingle().Which.Should().Contain(sessionId.ToString());
    }

    [Fact]
    public async Task AFailedSend_GivesTheClaimBack_AndThrowsForARetry()
    {
        JobRig rig = BuildJob();
        ClaimReturns(rig.Redis, true);
        rig.Sender.Send(Arg.Any<SendNewSignInEmailCommand>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("smtp down"));
        Guid sessionId = Guid.NewGuid();

        Func<Task> run = () => rig.Job.ExecuteAsync(sessionId);

        await run.Should().ThrowAsync<InvalidOperationException>();
        await rig.Redis.Received(1).KeyDeleteAsync((RedisKey)NewSignInEmailJob.ClaimKey(sessionId), Arg.Any<CommandFlags>());
    }
}
