using System.IdentityModel.Tokens.Jwt;
using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Services;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.Infrastructure.Services.TwoStep;
using StackExchange.Redis;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

/// <summary>AUTH-SECOND-STEP on real MySQL and real Redis: what a right first step leads to, that a code and a ticket work
/// once, and that nothing readable is stored. The authenticator app is <see cref="Totp"/> itself, on the test's clock.</summary>
[Collection("Database")]
[Trait("Clock", "RealOnly")] // needs Redis's answers, see SignInPaceIntegrationTests
public class SecondStepIntegrationTests(DatabaseFixture fixture, RedisFixture redis) : IClassFixture<RedisFixture>
{
    private const string Password = "Password1!";

    private static readonly IConfiguration Config = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:SecretKey"] = "test-secret-key-must-be-at-least-32-chars!",
            ["Jwt:Issuer"] = "test-issuer",
            ["Jwt:Audience"] = "test-audience",
            ["Jwt:AccessTokenExpiryMinutes"] = "15",
        })
        .Build();

    /// <summary>One person's browser. Each has its own services, as two requests at the same time have.</summary>
    private sealed record Rig(
        IdentityService Identity, TwoStepService TwoStep, UserManager<IdentityUser> Users, FakeRequestSession Device, ListLogger<IdentityService> Log);

    private readonly TestClock _clock = new(DateTimeOffset.UtcNow);
    private readonly IDataProtectionProvider _keyRing = new EphemeralDataProtectionProvider();

    private async Task<Rig> RigAsync(
        bool withPace = false, IConnectionMultiplexer? ticketStore = null, string device = "Chrome on Windows", IDataProtectionProvider? keyRing = null)
    {
        ServiceCollection services = new();
        services.AddDbContext<AppDbContext>(opts => opts.UseTestMySql(fixture.ConnectionString));
        services.AddScoped<IHttpContextAccessor, HttpContextAccessor>();
        services.AddScoped<ICurrentTenant, CurrentTenantService>();
        services.AddDataProtection();
        services.AddIdentityCore<IdentityUser>(options => options.Password.RequireNonAlphanumeric = false)
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<AppDbContext>()
            .AddDefaultTokenProviders();
        ServiceProvider provider = services.BuildServiceProvider();
        RoleManager<IdentityRole> roles = provider.GetRequiredService<RoleManager<IdentityRole>>();
        if (!await roles.RoleExistsAsync("owner")) await roles.CreateAsync(new IdentityRole("owner"));

        UserManager<IdentityUser> users = provider.GetRequiredService<UserManager<IdentityUser>>();
        FakeRequestSession request = new() { DeviceLabel = device, IpPrefix = "203.0" };
        TwoStepService twoStep = new(users, fixture.CreateDbContext(Guid.Empty), new AppKeyProtector(keyRing ?? _keyRing), request, _clock,
            Options.Create(new SecondStepOptions()), NullLogger<TwoStepService>.Instance);
        ListLogger<IdentityService> log = new();
        IdentityService identity = TestIdentity.Create(users, Config, fixture, request, _clock, log,
            signInPace: withPace ? new RedisSignInPace(redis.Connection, TimeProvider.System, NullLogger<RedisSignInPace>.Instance) : null,
            twoStep: twoStep,
            tickets: new RedisTwoStepTickets(ticketStore ?? redis.Connection, NullLogger<RedisTwoStepTickets>.Instance));
        return new Rig(identity, twoStep, users, request, log);
    }

    private static async Task<(string Email, Guid UserId)> AccountAsync(Rig r)
    {
        string email = $"second-step-{Guid.NewGuid():N}@example.com";
        (bool created, Guid userId, string[] errors) = await r.Identity.CreateUserAsync(email, Password, "owner", null);
        created.Should().BeTrue(string.Join("; ", errors));
        return (email, userId);
    }

    /// <summary>The code the app shows now. A code works once, so the next one needs a later moment.</summary>
    private string AppCode(string key) => Totp.CodeAt(Base32.Read(key), Totp.StepAt(_clock.UtcNow));

    private void HalfAMinuteLater() => _clock.UtcNow += TimeSpan.FromSeconds(Totp.StepSeconds);

    private async Task<(string Email, Guid UserId, string Key, IReadOnlyList<string> Codes)> AccountWithSecondStepAsync(Rig r)
    {
        (string email, Guid userId) = await AccountAsync(r);
        TwoStepSetup setup = await r.TwoStep.OfferKeyAsync(userId, default);
        IReadOnlyList<string>? codes = await r.TwoStep.ConfirmAsync(userId, AppCode(setup.Key), default);
        codes.Should().HaveCount(TwoStepRules.RecoveryCodeCount);
        HalfAMinuteLater();
        return (email, userId, setup.Key, codes!);
    }

    private static async Task<string> TicketAsync(Rig r, string email)
    {
        PasswordSignIn first = await r.Identity.LoginAsync(email, Password);
        first.Success.Should().BeTrue(first.Error);
        first.AccessToken.Should().BeNull();
        first.RefreshToken.Should().BeNull();
        return first.SecondStepTicket!;
    }

    private static Task<SecondStepSignIn> FinishAsync(Rig r, string ticket, string code, bool isRecoveryCode = false) =>
        r.Identity.FinishSecondStepAsync(ticket, code, isRecoveryCode, default);

    private async Task<List<UserSession>> SessionsAsync(Guid userId)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        return await db.UserSessions.AsNoTracking().Where(s => s.UserId == userId).ToListAsync();
    }

    private static List<string> Amr(string accessToken) =>
        [.. new JwtSecurityTokenHandler().ReadJwtToken(accessToken).Claims.Where(c => c.Type == "amr").Select(c => c.Value)];

    // ── the way in ──────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task ARightPassword_AloneStartsNothing_AndTheCodeDoes()
    {
        Rig r = await RigAsync();
        (string email, Guid userId, string key, _) = await AccountWithSecondStepAsync(r);

        string ticket = await TicketAsync(r, email);
        (await SessionsAsync(userId)).Should().BeEmpty("the password alone signs nobody in");

        SecondStepSignIn signedIn = await FinishAsync(r, ticket, AppCode(key));
        signedIn.Outcome.Should().Be(SecondStepOutcome.SignedIn);
        (await SessionsAsync(userId)).Should().ContainSingle().Which.PassedSecondStepAt.Should().NotBeNull();

        // Every token of this session says so, also the ones after a page load.
        Amr(signedIn.AccessToken!).Should().Equal("mfa");
        (bool renewed, string? next, _, string? error) = await r.Identity.RefreshTokenAsync(signedIn.RefreshToken!);
        renewed.Should().BeTrue(error);
        Amr(next!).Should().Equal("mfa");
    }

    [Fact]
    public async Task WithoutASecondStep_SigningInIsAsItWas_AndNoTokenClaimsOne()
    {
        Rig r = await RigAsync();
        (string email, Guid userId) = await AccountAsync(r);

        PasswordSignIn signedIn = await r.Identity.LoginAsync(email, Password);

        signedIn.SecondStepTicket.Should().BeNull();
        Amr(signedIn.AccessToken!).Should().BeEmpty();
        (await SessionsAsync(userId)).Should().ContainSingle().Which.PassedSecondStepAt.Should().BeNull();
        (await FinishAsync(r, "no-such-ticket", "123456")).Should().Be(new SecondStepSignIn(SecondStepOutcome.Over));
    }

    [Fact]
    public async Task ASignInWithAProvider_AsksForTheCodeToo()
    {
        Rig r = await RigAsync();
        (string email, Guid userId, string key, _) = await AccountWithSecondStepAsync(r);

        VerifiedEmailSignIn first = await r.Identity.LoginWithVerifiedEmailAsync(email);

        first.Success.Should().BeTrue();
        first.AccessToken.Should().BeNull();
        first.RefreshToken.Should().BeNull();
        (await SessionsAsync(userId)).Should().BeEmpty();
        (await FinishAsync(r, first.SecondStepTicket!, AppCode(key))).Outcome.Should().Be(SecondStepOutcome.SignedIn);
    }

    // ── once only ───────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task ACodeOfTheApp_WorksOnce_AndNoOlderOneAfterIt()
    {
        Rig r = await RigAsync();
        (string email, _, string key, _) = await AccountWithSecondStepAsync(r);
        string older = AppCode(key);
        HalfAMinuteLater();
        string code = AppCode(key);
        (await FinishAsync(r, await TicketAsync(r, email), code)).Outcome.Should().Be(SecondStepOutcome.SignedIn);

        string ticket = await TicketAsync(r, email);
        (await FinishAsync(r, ticket, code)).Outcome.Should().Be(SecondStepOutcome.WrongCode, "somebody may have looked over the shoulder");
        (await FinishAsync(r, ticket, older)).Outcome.Should().Be(SecondStepOutcome.WrongCode);
        HalfAMinuteLater();
        (await FinishAsync(r, ticket, AppCode(key))).Outcome.Should().Be(SecondStepOutcome.SignedIn);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OneCodeInTwoRequestsAtTheSameMoment_SignsInOnce(bool isRecoveryCode)
    {
        Rig a = await RigAsync();
        Rig b = await RigAsync();
        (string email, Guid userId, string key, IReadOnlyList<string> codes) = await AccountWithSecondStepAsync(a);
        string code = isRecoveryCode ? codes[0] : AppCode(key);
        string ticketA = await TicketAsync(a, email);
        string ticketB = await TicketAsync(b, email);

        SecondStepSignIn[] both = await Task.WhenAll(
            Task.Run(() => FinishAsync(a, ticketA, code, isRecoveryCode)), Task.Run(() => FinishAsync(b, ticketB, code, isRecoveryCode)));

        both.Select(x => x.Outcome).Should().BeEquivalentTo([SecondStepOutcome.SignedIn, SecondStepOutcome.WrongCode]);
        (await SessionsAsync(userId)).Should().ContainSingle();
    }

    [Fact]
    public async Task ATicket_WorksOnce()
    {
        Rig r = await RigAsync();
        (string email, Guid userId, string key, _) = await AccountWithSecondStepAsync(r);
        string ticket = await TicketAsync(r, email);
        (await FinishAsync(r, ticket, AppCode(key))).Outcome.Should().Be(SecondStepOutcome.SignedIn);
        HalfAMinuteLater();

        (await FinishAsync(r, ticket, AppCode(key))).Outcome.Should().Be(SecondStepOutcome.Over);
        (await SessionsAsync(userId)).Should().ContainSingle();
    }

    [Fact]
    public async Task ARecoveryCode_WorksOnce_AndTheOthersStay()
    {
        Rig r = await RigAsync();
        (string email, Guid userId, _, IReadOnlyList<string> codes) = await AccountWithSecondStepAsync(r);

        (await FinishAsync(r, await TicketAsync(r, email), codes[3].ToLowerInvariant(), true)).Outcome.Should().Be(SecondStepOutcome.SignedIn);
        (await r.TwoStep.GetStatusAsync(userId, default)).RecoveryCodesLeft.Should().Be(9);
        (await FinishAsync(r, await TicketAsync(r, email), codes[3], true)).Outcome.Should().Be(SecondStepOutcome.WrongCode);
        (await FinishAsync(r, await TicketAsync(r, email), codes[4], true)).Outcome.Should().Be(SecondStepOutcome.SignedIn);
    }

    [Fact]
    public async Task ACode_IsNoRecoveryCode_AndTheOtherWayRound()
    {
        Rig r = await RigAsync();
        (string email, _, string key, IReadOnlyList<string> codes) = await AccountWithSecondStepAsync(r);
        string ticket = await TicketAsync(r, email);

        (await FinishAsync(r, ticket, AppCode(key), isRecoveryCode: true)).Outcome.Should().Be(SecondStepOutcome.WrongCode);
        (await FinishAsync(r, ticket, codes[0])).Outcome.Should().Be(SecondStepOutcome.WrongCode);
    }

    // ── the end of a ticket ─────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task FiveWrongCodes_EndTheTicket_AndARightOneComesTooLate()
    {
        Rig r = await RigAsync();
        (string email, Guid userId, string key, _) = await AccountWithSecondStepAsync(r);
        string ticket = await TicketAsync(r, email);

        for (int i = 1; i < TwoStepRules.MaxTriesPerTicket; i++)
            (await FinishAsync(r, ticket, "000000")).Should().Be(new SecondStepSignIn(SecondStepOutcome.WrongCode, userId));
        (await FinishAsync(r, ticket, "000000")).Should().Be(new SecondStepSignIn(SecondStepOutcome.LastTryWrong, userId));

        (await FinishAsync(r, ticket, AppCode(key))).Outcome.Should().Be(SecondStepOutcome.Over);
        (await SessionsAsync(userId)).Should().BeEmpty();
    }

    [Fact]
    public async Task ATicket_IsOnlyGoodOnTheDeviceOfTheFirstStep()
    {
        Rig r = await RigAsync();
        (string email, Guid userId, string key, _) = await AccountWithSecondStepAsync(r);
        string ticket = await TicketAsync(r, email);

        r.Device.DeviceLabel = "Firefox on Linux";
        (await FinishAsync(r, ticket, AppCode(key))).Outcome.Should().Be(SecondStepOutcome.Over);
        (await SessionsAsync(userId)).Should().BeEmpty();
    }

    [Fact]
    public async Task ATicketFromBeforeANewPassword_IsOver()
    {
        Rig r = await RigAsync();
        (string email, Guid userId, string key, _) = await AccountWithSecondStepAsync(r);
        string ticket = await TicketAsync(r, email);
        IdentityUser user = (await r.Users.FindByIdAsync(userId.ToString()))!;
        (await r.Users.ResetPasswordAsync(user, await r.Users.GeneratePasswordResetTokenAsync(user), "Password3!")).Succeeded.Should().BeTrue();

        (await FinishAsync(r, ticket, AppCode(key))).Outcome.Should().Be(SecondStepOutcome.Over);

        (await SessionsAsync(userId)).Should().BeEmpty("the password it was given for is no longer the account's");
    }

    [Fact]
    public async Task AnAccountThatWasClosedOrSwitchedItOffMeanwhile_SignsInAgainFromTheStart()
    {
        Rig r = await RigAsync();
        (string email, Guid userId, string key, _) = await AccountWithSecondStepAsync(r);
        string ticket = await TicketAsync(r, email);
        await r.Identity.DisableLoginAsync(userId, default);
        (await FinishAsync(r, ticket, AppCode(key))).Outcome.Should().Be(SecondStepOutcome.Over);

        await r.Identity.EnableLoginAsync(userId, default);
        ticket = await TicketAsync(r, email);
        await r.TwoStep.TurnOffAsync(userId, default);
        (await FinishAsync(r, ticket, AppCode(key))).Outcome.Should().Be(SecondStepOutcome.Over);
        (await SessionsAsync(userId)).Should().BeEmpty();
        (await r.Identity.LoginAsync(email, Password)).AccessToken.Should().NotBeNull();
    }

    [Fact]
    public async Task ATicket_EndsAfterFiveMinutes_AndRedisHoldsNeitherItNorTheAddress()
    {
        Rig r = await RigAsync();
        (string email, _, _, _) = await AccountWithSecondStepAsync(r);
        string ticket = await TicketAsync(r, email);
        IDatabase db = redis.Connection.GetDatabase();

        RedisKey key = RedisTwoStepTickets.Key(ticket);
        TimeSpan? left = await db.KeyTimeToLiveAsync(key);
        left.Should().BePositive().And.BeLessThanOrEqualTo(TwoStepRules.TicketLifetime);
        key.ToString().Should().NotContain(ticket);
        string.Join('|', (await db.HashGetAllAsync(key)).Select(e => e.ToString())).Should().NotContain(ticket).And.NotContain(email);

        await db.KeyDeleteAsync(key); // five minutes later
        (await FinishAsync(r, ticket, "123456")).Outcome.Should().Be(SecondStepOutcome.Over);
    }

    [Fact]
    public async Task WithoutRedis_TheSecondStepIsNotSkipped()
    {
        using IConnectionMultiplexer nowhere = await ConnectionMultiplexer.ConnectAsync("127.0.0.1:1,abortConnect=false,connectTimeout=100,connectRetry=0");
        Rig r = await RigAsync(ticketStore: nowhere);
        (string email, Guid userId, _, _) = await AccountWithSecondStepAsync(r);
        (string without, _) = await AccountAsync(r);

        await FluentActions.Awaiting(() => r.Identity.LoginAsync(email, Password)).Should().ThrowAsync<ServiceUnavailableException>();
        (await SessionsAsync(userId)).Should().BeEmpty();
        (await r.Identity.LoginAsync(without, Password)).AccessToken.Should().NotBeNull("the others don't notice");
    }

    // ── the pace ────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task WrongCodes_AreCountedForTheAccount_AcrossTicketsAndRightPasswords()
    {
        Rig r = await RigAsync(withPace: true);
        (string email, Guid userId, string key, _) = await AccountWithSecondStepAsync(r);

        for (int i = 1; i < SignInPaceRules.PairStartsAt; i++)
            (await FinishAsync(r, await TicketAsync(r, email), "000000")).Outcome.Should().Be(SecondStepOutcome.WrongCode);
        string ticket = await TicketAsync(r, email);
        await FluentActions.Awaiting(() => FinishAsync(r, ticket, "000000")).Should().ThrowAsync<CodeTooSoonException>();

        // Even the right one waits, and it isn't used up by that.
        (await FluentActions.Awaiting(() => FinishAsync(r, ticket, AppCode(key))).Should().ThrowAsync<CodeTooSoonException>())
            .Which.RetryAfterSeconds.Should().BePositive();
        r.Log.Messages(LogLevel.Warning).Should().Contain(m => m.Contains(userId.ToString()) && !m.Contains(email));

        RedisKey[] pace = RedisSignInPace.Keys(TwoStepRules.PaceName(userId), "203.0");
        await redis.Connection.GetDatabase().KeyDeleteAsync([pace[0], pace[2]]); // the wait is over
        (await FinishAsync(r, ticket, AppCode(key))).Outcome.Should().Be(SecondStepOutcome.SignedIn);
        (await redis.Connection.GetDatabase().KeyExistsAsync(RedisSignInPace.Keys(TwoStepRules.PaceName(userId), "203.0")))
            .Should().Be(0, "a right code starts the count again");
    }

    /// <summary>Otherwise somebody who knows the password could go on guessing for as long as they like: a few wrong ones,
    /// then the right one, and the count starts again.</summary>
    [Fact]
    public async Task WrongPasswords_AreCountedOn_UntilTheCodeWasRightToo()
    {
        Rig r = await RigAsync(withPace: true);
        (string email, _, string key, _) = await AccountWithSecondStepAsync(r);
        IDatabase db = redis.Connection.GetDatabase();
        RedisKey[] pace = RedisSignInPace.Keys(email, "203.0");
        for (int i = 0; i < 2; i++) (await r.Identity.LoginAsync(email, "Password2!")).Success.Should().BeFalse();

        string ticket = await TicketAsync(r, email);
        ((int)await db.StringGetAsync(pace[1])).Should().Be(3, "the right password alone clears nothing");

        (await FinishAsync(r, ticket, AppCode(key))).Outcome.Should().Be(SecondStepOutcome.SignedIn);
        (await db.KeyExistsAsync(pace)).Should().Be(0);
    }

    /// <summary>A new ticket after every few codes must not keep somebody who guesses out of the audit log.</summary>
    [Fact]
    public async Task FiveWrongCodesInARow_AreOnRecord_WhateverTheirTickets()
    {
        Rig r = await RigAsync(withPace: true);
        (string email, Guid userId, _, _) = await AccountWithSecondStepAsync(r);
        async Task<List<AuditLogEntry>> OnRecord()
        {
            await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
            return await db.AuditLogEntries.IgnoreQueryFilters().Where(a => a.TargetId == userId).ToListAsync();
        }

        for (int i = 1; i < TwoStepRules.WrongCodesWorthARow; i++) await FinishAsync(r, await TicketAsync(r, email), "000000");
        (await OnRecord()).Should().BeEmpty();
        string last = await TicketAsync(r, email);
        await FluentActions.Awaiting(() => FinishAsync(r, last, "000000")).Should().ThrowAsync<CodeTooSoonException>();

        (await OnRecord()).Should().ContainSingle().Which.Should().BeEquivalentTo(new
        {
            Action = AuditActions.TwoStepWrongCodes,
            ActorUserId = userId,
            ActorRole = "owner",
            StudioId = (Guid?)null,
            Metadata = "{}",
        });
    }

    [Fact]
    public async Task ASignedInPersonsOwnCode_IsUsedUp_AndCountedTheSameWay()
    {
        Rig r = await RigAsync(withPace: true);
        (_, Guid userId, string key, IReadOnlyList<string> codes) = await AccountWithSecondStepAsync(r);

        (await r.Identity.CheckOwnCodeAsync(userId, AppCode(key), false, default)).Should().BeTrue();
        (await r.Identity.CheckOwnCodeAsync(userId, AppCode(key), false, default)).Should().BeFalse("it was used");
        (await r.Identity.CheckOwnCodeAsync(userId, codes[0], true, default)).Should().BeTrue();
        for (int i = 1; i < SignInPaceRules.PairStartsAt; i++)
            (await r.Identity.CheckOwnCodeAsync(userId, "000000", false, default)).Should().BeFalse();
        await FluentActions.Awaiting(() => r.Identity.CheckOwnCodeAsync(userId, "000000", false, default)).Should().ThrowAsync<CodeTooSoonException>();
    }

    [Fact]
    public async Task ASignedInPersonsOwnPassword_IsCheckedAndCounted()
    {
        Rig r = await RigAsync(withPace: true);
        (_, Guid userId) = await AccountAsync(r);

        (await r.Identity.HasPasswordAsync(userId, default)).Should().BeTrue();
        (await r.Identity.CheckOwnPasswordAsync(userId, Password, default)).Should().BeTrue();
        for (int i = 1; i < SignInPaceRules.PairStartsAt; i++)
            (await r.Identity.CheckOwnPasswordAsync(userId, "Password2!", default)).Should().BeFalse();
        await FluentActions.Awaiting(() => r.Identity.CheckOwnPasswordAsync(userId, "Password2!", default)).Should().ThrowAsync<SignInTooSoonException>();
        (await r.Identity.CheckOwnPasswordAsync(Guid.NewGuid(), Password, default)).Should().BeFalse();
    }

    // ── switching on, moving, switching off ─────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AKeyThatWasOnlyShown_ChangesNothing()
    {
        Rig r = await RigAsync();
        (string email, Guid userId) = await AccountAsync(r);

        TwoStepSetup setup = await r.TwoStep.OfferKeyAsync(userId, default);
        (await r.TwoStep.ConfirmAsync(userId, "000000", default)).Should().BeNull();

        setup.AppAddress.Should().StartWith("otpauth://totp/TattooOS:").And.Contain(setup.Key);
        (await r.TwoStep.GetStatusAsync(userId, default)).Should().Be(new TwoStepStatus(false, null, 0));
        (await r.Identity.LoginAsync(email, Password)).SecondStepTicket.Should().BeNull();
    }

    [Fact]
    public async Task ANewPhone_TakesOverOnlyWhenItsFirstCodeWasRight()
    {
        Rig r = await RigAsync();
        (string email, Guid userId, string oldKey, IReadOnlyList<string> oldCodes) = await AccountWithSecondStepAsync(r);
        DateTime? since = (await r.TwoStep.GetStatusAsync(userId, default)).Since;

        TwoStepSetup setup = await r.TwoStep.OfferKeyAsync(userId, default);
        (await FinishAsync(r, await TicketAsync(r, email), AppCode(setup.Key))).Outcome.Should().Be(SecondStepOutcome.WrongCode);
        (await FinishAsync(r, await TicketAsync(r, email), AppCode(oldKey))).Outcome.Should().Be(SecondStepOutcome.SignedIn, "the old phone works until then");

        IReadOnlyList<string> newCodes = (await r.TwoStep.ConfirmAsync(userId, AppCode(setup.Key), default))!;
        HalfAMinuteLater();
        string ticket = await TicketAsync(r, email);
        (await FinishAsync(r, ticket, AppCode(oldKey))).Outcome.Should().Be(SecondStepOutcome.WrongCode);
        (await FinishAsync(r, ticket, oldCodes[0], true)).Outcome.Should().Be(SecondStepOutcome.WrongCode);
        (await FinishAsync(r, ticket, AppCode(setup.Key))).Outcome.Should().Be(SecondStepOutcome.SignedIn);
        newCodes.Should().NotIntersectWith(oldCodes);
        (await r.TwoStep.GetStatusAsync(userId, default)).Since.Should().Be(since);
    }

    [Fact]
    public async Task ConfirmingWithoutAKey_IsRefusedInWords()
    {
        Rig r = await RigAsync();
        (_, Guid userId, string key, _) = await AccountWithSecondStepAsync(r);

        await FluentActions.Awaiting(() => r.TwoStep.ConfirmAsync(userId, AppCode(key), default))
            .Should().ThrowAsync<BusinessRuleViolationException>().WithMessage("*start again*");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AShownKey_IsForTenMinutes_AndForTheSessionThatAskedForIt(bool tooLate)
    {
        Rig r = await RigAsync();
        (_, Guid userId) = await AccountAsync(r);
        r.Device.SessionId = Guid.NewGuid();
        string key = (await r.TwoStep.OfferKeyAsync(userId, default)).Key;

        if (tooLate) _clock.UtcNow += TwoStepRules.SetupLifetime;
        else r.Device.SessionId = Guid.NewGuid();
        await FluentActions.Awaiting(() => r.TwoStep.ConfirmAsync(userId, AppCode(key), default))
            .Should().ThrowAsync<BusinessRuleViolationException>().WithMessage("*start again*");

        (await r.TwoStep.GetStatusAsync(userId, default)).On.Should().BeFalse();
        (await r.TwoStep.OfferKeyAsync(userId, default)).Key.Should().NotBe(key, "starting again works");
    }

    [Fact]
    public async Task TwoConfirmationsAtTheSameMoment_MakeOneSetOfRecoveryCodes()
    {
        Rig a = await RigAsync();
        Rig b = await RigAsync();
        (_, Guid userId) = await AccountAsync(a);
        string key = (await a.TwoStep.OfferKeyAsync(userId, default)).Key;
        async Task<IReadOnlyList<string>?> ConfirmAsync(Rig r)
        {
            try { return await r.TwoStep.ConfirmAsync(userId, AppCode(key), default); }
            catch (Exception ex) when (ex is BusinessRuleViolationException or ConflictException) { return null; }
        }

        IReadOnlyList<string>?[] both = await Task.WhenAll(Task.Run(() => ConfirmAsync(a)), Task.Run(() => ConfirmAsync(b)));

        both.Should().ContainSingle(codes => codes != null);
        Rig after = await RigAsync(); // the one that lost still has the old rows in its context
        (await after.TwoStep.GetStatusAsync(userId, default)).Should().BeEquivalentTo(new { On = true, RecoveryCodesLeft = TwoStepRules.RecoveryCodeCount });
    }

    [Fact]
    public async Task SwitchingItOn_SignsTheOtherDevicesOut_AndThisOneCountsAsChecked()
    {
        Rig r = await RigAsync();
        (string email, Guid userId) = await AccountAsync(r);
        await r.Identity.LoginAsync(email, Password);
        PasswordSignIn here = await r.Identity.LoginAsync(email, Password);
        RefreshTokens.TryParse(here.RefreshToken, out Guid hereId, out _).Should().BeTrue();
        r.Device.SessionId = hereId;

        await r.Identity.KeepOnlyThisDeviceAsync(userId, default);

        List<UserSession> sessions = await SessionsAsync(userId);
        sessions.Should().HaveCount(2);
        sessions.Should().ContainSingle(s => s.RevokedAt == null).Which.Should().BeEquivalentTo(new { Id = hereId, PassedSecondStepAt = _clock.UtcNow.UtcDateTime },
            o => o.Using<DateTime>(c => c.Subject.Should().BeCloseTo(c.Expectation, TimeSpan.FromSeconds(1))).WhenTypeIs<DateTime>());

        r.Device.SessionId = Guid.NewGuid();
        await FluentActions.Awaiting(() => r.Identity.KeepOnlyThisDeviceAsync(userId, default)).Should().ThrowAsync<SessionEndedException>();
    }

    [Fact]
    public async Task SwitchingItOff_LeavesNothingBehind_AndASecondTimeSaysSo()
    {
        Rig r = await RigAsync();
        (string email, Guid userId, string key, _) = await AccountWithSecondStepAsync(r);
        await SignInWithCodeAsync(r, email, key);

        (await r.TwoStep.TurnOffAsync(userId, default)).Should().Be(userId);
        (await r.TwoStep.TurnOffAsync(userId, default)).Should().BeNull();

        await NothingStoredAsync(userId);
        (await SessionsAsync(userId)).Should().ContainSingle().Which.Should().BeEquivalentTo(
            new { PassedSecondStepAt = (DateTime?)null, RevokedAt = (DateTime?)null }, "the device stays, and says nothing of a step that is gone");
        (await r.Identity.LoginAsync(email, Password)).AccessToken.Should().NotBeNull();
    }

    [Fact]
    public async Task ADeletedAccount_TakesItsKeyAndCodesWithIt()
    {
        Rig r = await RigAsync();
        (_, Guid userId, _, _) = await AccountWithSecondStepAsync(r);
        (_, Guid other, _, _) = await AccountWithSecondStepAsync(r);

        await r.Identity.DeleteUserAsync(userId, default);

        await NothingStoredAsync(userId);
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        (await db.TwoStepSignIns.CountAsync(t => t.UserId == other)).Should().Be(1);
        (await db.TwoStepRecoveryCodes.CountAsync(c => c.UserId == other)).Should().Be(10);
    }

    // ── what doesn't ask again ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>Signs in with password and code, and makes the rig's device the one that did.</summary>
    private async Task SignInWithCodeAsync(Rig r, string email, string key)
    {
        SecondStepSignIn signedIn = await FinishAsync(r, await TicketAsync(r, email), AppCode(key));
        RefreshTokens.TryParse(signedIn.RefreshToken, out Guid session, out _).Should().BeTrue();
        r.Device.SessionId = session;
    }

    [Fact]
    public async Task SwitchingStudio_AsksForNoCode_AndTheTokenStillSaysThatOneWasGiven()
    {
        Rig r = await RigAsync();
        (string email, Guid userId, string key, _) = await AccountWithSecondStepAsync(r);
        await SignInWithCodeAsync(r, email, key);
        Guid studio = Guid.NewGuid();
        await r.Identity.EnsureTenantClaimAsync(userId, studio, default);
        (await r.Identity.IssueTokensForTenantAsync(userId, studio, default)).Success.Should().BeTrue();

        // Two tabs at the same moment: one renews the session, the other may have to get one of its own.
        Rig otherTab = await RigAsync();
        otherTab.Device.SessionId = r.Device.SessionId;
        (bool Success, string? AccessToken, string? RefreshToken, string? Error)[] both = await Task.WhenAll(
            r.Identity.IssueTokensForTenantAsync(userId, studio, default),
            otherTab.Identity.IssueTokensForTenantAsync(userId, studio, default));

        both.Should().AllSatisfy(tab => Amr(tab.AccessToken!).Should().Equal("mfa"));
        (await SessionsAsync(userId)).Should().OnlyContain(s => s.PassedSecondStepAt != null);
    }

    [Fact]
    public async Task ATokenFromBeforeSessions_StillBecomesASession_ThatDoesntClaimACode()
    {
        Rig r = await RigAsync();
        (_, Guid userId, _, _) = await AccountWithSecondStepAsync(r);
        IdentityUser user = (await r.Users.FindByIdAsync(userId.ToString()))!;
        string old = $"{user.Id}.{RefreshTokens.NewRandomPart()}";
        await r.Users.SetAuthenticationTokenAsync(user, "App", "RefreshToken", old);
        await r.Users.SetAuthenticationTokenAsync(user, "App", "RefreshTokenIssuedAt", DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString());

        (bool renewed, string? token, _, string? error) = await r.Identity.RefreshTokenAsync(old);

        renewed.Should().BeTrue(error);
        Amr(token!).Should().BeEmpty();
    }

    [Fact]
    public async Task ANewEmailAddress_KeepsTheSecondStep()
    {
        Rig r = await RigAsync();
        (_, Guid userId, string key, _) = await AccountWithSecondStepAsync(r);
        string newEmail = $"second-step-new-{Guid.NewGuid():N}@example.com";

        (bool asked, string? token, string[] errors, _) = await r.Identity.GenerateChangeEmailTokenAsync(userId, Password, newEmail, default);
        asked.Should().BeTrue(string.Join("; ", errors));
        (await r.Identity.ConfirmChangeEmailAsync(userId, newEmail, token!, default)).Success.Should().BeTrue();

        (await SessionsAsync(userId)).Should().BeEmpty("a new address signs nobody in");
        (await FinishAsync(r, await TicketAsync(r, newEmail), AppCode(key))).Outcome.Should().Be(SecondStepOutcome.SignedIn);
    }

    [Fact]
    public async Task TheSupportView_AsksForNoCode_AndSaysWhatTheAdminsOwnSessionSays()
    {
        Rig r = await RigAsync();
        (string email, Guid userId, string key, _) = await AccountWithSecondStepAsync(r);
        DateTime until = DateTime.UtcNow.AddHours(1);

        (_, string? without, _) = await r.Identity.IssueImpersonationTokenAsync(userId, Guid.NewGuid(), Guid.NewGuid(), until);
        await SignInWithCodeAsync(r, email, key);
        (_, string? with, _) = await r.Identity.IssueImpersonationTokenAsync(userId, Guid.NewGuid(), Guid.NewGuid(), until);

        Amr(without!).Should().BeEmpty("this request came from no session that gave a code");
        Amr(with!).Should().Equal("mfa");
    }

    // ── what is stored ──────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task TheDatabase_HoldsNeitherTheKeyNorACode()
    {
        Rig r = await RigAsync();
        (_, Guid userId, string key, IReadOnlyList<string> codes) = await AccountWithSecondStepAsync(r);
        string shown = (await r.TwoStep.OfferKeyAsync(userId, default)).Key;

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        TwoStepSignIn row = await db.TwoStepSignIns.AsNoTracking().SingleAsync(t => t.UserId == userId);
        List<string> hashes = await db.TwoStepRecoveryCodes.Where(c => c.UserId == userId).Select(c => c.CodeHash).ToListAsync();

        foreach (string stored in new[] { row.EncryptedKey!, row.EncryptedPendingKey! })
        {
            stored.Should().NotContainAny(key, shown, Convert.ToBase64String(Base32.Read(key)), Convert.ToBase64String(Base32.Read(shown)));
            stored.Length.Should().BeLessThan(512, "the column has to hold it");
        }
        hashes.Should().HaveCount(10).And.NotContain(h => codes.Any(c => h.Contains(c) || h.Contains(RecoveryCodes.Tidy(c))));
        r.Log.Entries.Select(e => e.Message).Should().NotContain(m => m.Contains(key) || codes.Any(m.Contains));
    }

    [Fact]
    public async Task AKeyThatCantBeRead_StillLeavesTheRecoveryCodes()
    {
        Rig r = await RigAsync();
        (string email, _, string key, IReadOnlyList<string> codes) = await AccountWithSecondStepAsync(r);
        Rig otherRing = await RigAsync(keyRing: new EphemeralDataProtectionProvider());
        string ticket = await TicketAsync(otherRing, email);

        (await FinishAsync(otherRing, ticket, AppCode(key))).Outcome.Should().Be(SecondStepOutcome.WrongCode);
        (await FinishAsync(otherRing, ticket, codes[0], true)).Outcome.Should().Be(SecondStepOutcome.SignedIn);
    }

    private async Task NothingStoredAsync(Guid userId)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        (await db.TwoStepSignIns.CountAsync(t => t.UserId == userId)).Should().Be(0);
        (await db.TwoStepRecoveryCodes.CountAsync(c => c.UserId == userId)).Should().Be(0);
    }
}
