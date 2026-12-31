using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Services;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using StackExchange.Redis;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

/// <summary>Wrong passwords slow the next try down and never lock an account: the real scripts on a real Redis, under the
/// real identity service.
/// <para>The nightly clock sweep skips the tests that need Redis's answers (Clock=RealOnly, see clock-sweep.yml): with a
/// faked clock in the test host the Redis client gives up on commands that were answered, and signing in then goes on
/// without the pace, as it should. The others hold with or without Redis and stay in the sweep.</para></summary>
[Collection("Database")]
public class SignInPaceIntegrationTests(DatabaseFixture fixture, RedisFixture redis) : IClassFixture<RedisFixture>
{
    private const string Right = "Password1!";
    private const string Wrong = "Password2!";
    private const string Home = "203.0";
    private const string Elsewhere = "198.51";

    private static readonly IConfiguration Config = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:SecretKey"] = "test-secret-key-must-be-at-least-32-chars!",
            ["Jwt:Issuer"] = "test-issuer",
            ["Jwt:Audience"] = "test-audience",
        })
        .Build();

    private readonly CountingHasher _hasher = new();
    private readonly ListLogger<IdentityService> _log = new();

    private RedisSignInPace Pace() => new(redis.Connection, TimeProvider.System, NullLogger<RedisSignInPace>.Instance);

    private RedisAuthMailPace MailPace() => new(redis.Connection, TimeProvider.System, NullLogger<RedisAuthMailPace>.Instance);

    private async Task<(IdentityService Sut, UserManager<IdentityUser> Users)> IdentityAsync(string network = Home, ISignInPace? pace = null)
    {
        ServiceCollection services = new();
        services.AddDbContext<AppDbContext>(opts => opts.UseTestMySql(fixture.ConnectionString));
        services.AddScoped<IHttpContextAccessor, HttpContextAccessor>();
        services.AddScoped<ICurrentTenant, CurrentTenantService>();
        services.AddDataProtection();
        services.AddSingleton<IPasswordHasher<IdentityUser>>(_hasher);
        services.AddIdentityCore<IdentityUser>(options => options.Password.RequireNonAlphanumeric = false)
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<AppDbContext>()
            .AddDefaultTokenProviders();
        ServiceProvider provider = services.BuildServiceProvider();
        RoleManager<IdentityRole> roles = provider.GetRequiredService<RoleManager<IdentityRole>>();
        if (!await roles.RoleExistsAsync("client")) await roles.CreateAsync(new IdentityRole("client"));

        UserManager<IdentityUser> users = provider.GetRequiredService<UserManager<IdentityUser>>();
        return (TestIdentity.Create(
            users, Config, fixture, new FakeRequestSession { IpPrefix = network }, logger: _log, signInPace: pace ?? Pace()), users);
    }

    private static string NewEmail() => $"user-{Guid.NewGuid():N}@test.com";

    private static async Task<Guid> AccountAsync(IdentityService sut, string email)
    {
        (bool created, Guid userId, _) = await sut.CreateUserAsync(email, Right, "client", null);
        created.Should().BeTrue();
        return userId;
    }

    /// <summary>What one try is answered: "in", "wrong", or the wait in seconds.</summary>
    private static async Task<string> TryAsync(IdentityService sut, string email, string password)
    {
        try
        {
            (bool success, _, _, string? error, _) = await sut.LoginAsync(email, password);
            if (!success) error.Should().Be("Invalid credentials.");
            return success ? "in" : "wrong";
        }
        catch (SignInTooSoonException tooSoon)
        {
            return tooSoon.RetryAfterSeconds.ToString();
        }
    }

    // ── the count ───────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    [Trait("Clock", "RealOnly")] // see the class
    public async Task EveryTryFromTheFifthOn_IsFollowedByTheWaitTheRulesSay()
    {
        RedisSignInPace pace = Pace();
        string email = NewEmail();

        for (int tries = 1; tries <= 12; tries++)
        {
            SignInPaceAnswer answer = await pace.TryAsync(email, Home, default);

            answer.Refused.Should().BeFalse();
            answer.Wait.Should().Be(SignInPaceRules.WaitAfter(tries, SignInPaceRules.PairStartsAt), "after try {0}", tries);
            if (answer.Wait > TimeSpan.Zero) answer.Should().BeEquivalentTo(new { Scope = SignInPaceScope.Pair, Tries = tries });
            await EndTheWaitAsync(email, Home);
        }
    }

    [Fact]
    [Trait("Clock", "RealOnly")] // see the class
    public async Task ATryDuringTheWait_IsRefused_NotCounted_AndDoesNotLengthenIt()
    {
        RedisSignInPace pace = Pace();
        string email = NewEmail();
        for (int i = 0; i < SignInPaceRules.PairStartsAt; i++) await pace.TryAsync(email, Home, default);

        TimeSpan first = (await pace.TryAsync(email, Home, default)).Wait;
        for (int i = 0; i < 20; i++)
        {
            SignInPaceAnswer refused = await pace.TryAsync(email.ToUpperInvariant(), Home, default);
            refused.Refused.Should().BeTrue();
            refused.Wait.Should().BePositive().And.BeLessThanOrEqualTo(first);
        }

        await EndTheWaitAsync(email, Home);
        (await pace.TryAsync(email, Home, default)).Tries.Should().Be(SignInPaceRules.PairStartsAt + 1, "the refused ones didn't count");
    }

    [Fact]
    [Trait("Clock", "RealOnly")] // see the class
    public async Task AnotherNetwork_IsNotHeldUp_UntilTheThirtiethTryFromEverywhere()
    {
        RedisSignInPace pace = Pace();
        string email = NewEmail();
        for (int i = 0; i < SignInPaceRules.PairStartsAt; i++) await pace.TryAsync(email, Home, default);
        (await pace.TryAsync(email, Home, default)).Refused.Should().BeTrue();

        for (int tries = SignInPaceRules.PairStartsAt + 1; tries < SignInPaceRules.AccountStartsAt; tries++)
            (await pace.TryAsync(email, $"10.{tries}", default)).Should().Be(default(SignInPaceAnswer));

        (await pace.TryAsync(email, "10.200", default)).Should().Be(
            new SignInPaceAnswer(false, TimeSpan.FromSeconds(30), SignInPaceScope.Account, SignInPaceRules.AccountStartsAt));
        (await pace.TryAsync(email, "10.201", default)).Refused.Should().BeTrue("it holds from everywhere now");
        (await pace.TryAsync(NewEmail(), "10.201", default)).Refused.Should().BeFalse("for this email only");
    }

    [Fact]
    [Trait("Clock", "RealOnly")] // see the class
    public async Task TheCounts_AreKeptForADay_AndClearedTogether()
    {
        RedisSignInPace pace = Pace();
        string email = NewEmail();
        for (int i = 0; i < SignInPaceRules.PairStartsAt; i++) await pace.TryAsync(email, Home, default);

        IDatabase db = redis.Connection.GetDatabase();
        RedisKey[] keys = RedisSignInPace.Keys(email, Home);
        keys.Should().OnlyContain(key => !key.ToString().Contains("user-"));
        foreach (RedisKey count in new[] { keys[1], keys[3] })
            (await db.KeyTimeToLiveAsync(count)).Should().BeCloseTo(SignInPaceRules.CountKeptFor, TimeSpan.FromMinutes(1));

        await pace.ClearAsync(email, Home, default);

        (await db.KeyExistsAsync(keys)).Should().Be(0);
        (await pace.TryAsync(email, Home, default)).Should().Be(default(SignInPaceAnswer));
    }

    private async Task EndTheWaitAsync(string email, string network)
    {
        RedisKey[] keys = RedisSignInPace.Keys(email, network);
        await redis.Connection.GetDatabase().KeyDeleteAsync([keys[0], keys[2]]);
    }

    // ── signing in ──────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    [Trait("Clock", "RealOnly")] // see the class
    public async Task AnAccountAndAnEmailNobodyHas_GetTheSameAnswers()
    {
        (IdentityService sut, _) = await IdentityAsync();
        string known = NewEmail();
        await AccountAsync(sut, known);

        foreach (string email in new[] { known, NewEmail() })
        {
            List<string> answers = [];
            for (int i = 0; i < 6; i++) answers.Add(await TryAsync(sut, email, Wrong));

            answers.Take(5).Should().Equal("wrong", "wrong", "wrong", "wrong", "30");
            int.Parse(answers[5]).Should().BeInRange(1, 30);
        }
    }

    [Fact]
    [Trait("Clock", "RealOnly")] // see the class
    public async Task WhileAWaitRuns_NotEvenTheRightPasswordIsLookedAt_AndAfterItTheCountStartsAgain()
    {
        (IdentityService sut, _) = await IdentityAsync();
        string email = NewEmail();
        await AccountAsync(sut, email);
        for (int i = 0; i < 5; i++) await TryAsync(sut, email, Wrong);
        int checks = _hasher.Checks;

        (await TryAsync(sut, email, Right)).Should().NotBe("in");
        _hasher.Checks.Should().Be(checks);

        await EndTheWaitAsync(email, Home);
        (await TryAsync(sut, email, Right)).Should().Be("in", "wrong passwords never lock an account");
        (await TryAsync(sut, email, Wrong)).Should().Be("wrong", "a correct one started the count again");
    }

    [Fact]
    public async Task TheRightPasswordOnTheFifthTry_SignsIn()
    {
        (IdentityService sut, _) = await IdentityAsync();
        string email = NewEmail();
        await AccountAsync(sut, email);
        for (int i = 0; i < 4; i++) await TryAsync(sut, email, Wrong);

        (await TryAsync(sut, email, Right)).Should().Be("in");
        (await TryAsync(sut, email, Right)).Should().Be("in");
    }

    [Fact]
    [Trait("Clock", "RealOnly")] // see the class
    public async Task TwentyWrongTriesAtOnce_ReachTheHasherFiveTimesAtMost()
    {
        string email = NewEmail();
        await AccountAsync((await IdentityAsync()).Sut, email);
        List<IdentityService> devices = [];
        for (int i = 0; i < 20; i++) devices.Add((await IdentityAsync()).Sut);
        int before = _hasher.Checks;

        string[] answers = await Task.WhenAll(devices.Select(device => Task.Run(() => TryAsync(device, email, Wrong))));

        (_hasher.Checks - before).Should().Be(5);
        answers.Count(answer => answer == "wrong").Should().Be(4);
    }

    [Fact]
    public async Task APasswordReset_AndAProvidersSignIn_StartTheCountAgain()
    {
        (IdentityService sut, UserManager<IdentityUser> users) = await IdentityAsync();
        string email = NewEmail();
        Guid userId = await AccountAsync(sut, email);

        for (int i = 0; i < 5; i++) await TryAsync(sut, email, Wrong);
        (_, string? token, _) = await sut.GeneratePasswordResetTokenAsync(email);
        (await sut.ResetPasswordAsync(email, token!, "Another3!")).Success.Should().BeTrue();
        (await TryAsync(sut, email, "Another3!")).Should().Be("in");

        for (int i = 0; i < 5; i++) await TryAsync(sut, email, Wrong);
        (await sut.LoginWithVerifiedEmailAsync(email)).Success.Should().BeTrue();
        (await TryAsync(sut, email, "Another3!")).Should().Be("in");
        (await users.FindByIdAsync(userId.ToString()))!.AccessFailedCount.Should().Be(0);
    }

    [Fact]
    [Trait("Clock", "RealOnly")] // see the class
    public async Task ChangingThePasswordOrTheEmail_AsksForThePasswordAtTheSamePace()
    {
        (IdentityService sut, _) = await IdentityAsync();
        string email = NewEmail();
        Guid userId = await AccountAsync(sut, email);

        for (int i = 0; i < 2; i++)
        {
            (await sut.ChangePasswordAsync(userId, Wrong, "Another3!", default)).Success.Should().BeFalse();
            (await sut.GenerateChangeEmailTokenAsync(userId, Wrong, NewEmail(), default)).Success.Should().BeFalse();
        }
        await sut.Invoking(s => s.ChangePasswordAsync(userId, Wrong, "Another3!", default)).Should().ThrowAsync<SignInTooSoonException>();
        await sut.Invoking(s => s.GenerateChangeEmailTokenAsync(userId, Right, NewEmail(), default)).Should().ThrowAsync<SignInTooSoonException>();
        (await TryAsync(sut, email, Right)).Should().NotBe("in", "sign-in counts with them");

        await EndTheWaitAsync(email, Home);
        (await sut.ChangePasswordAsync(userId, Right, "short", default)).Success.Should().BeFalse("the new one is too weak");
        (await sut.ChangePasswordAsync(userId, Right, "Another3!", default)).Success.Should().BeTrue();
        (await TryAsync(sut, email, "Another3!")).Should().Be("in");
    }

    // ── the same work for every answer ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task EveryRefusedSignIn_RunsTheHasherOnce()
    {
        (IdentityService sut, UserManager<IdentityUser> users) = await IdentityAsync();
        string wrong = NewEmail(), closed = NewEmail(), noPassword = NewEmail();
        await AccountAsync(sut, wrong);
        await sut.DisableLoginAsync(await AccountAsync(sut, closed), default);
        await sut.CreateOAuthUserAsync(noPassword, "client", null, null);

        foreach (string email in new[] { NewEmail(), noPassword, closed, wrong })
        {
            int before = _hasher.Checks;
            (await TryAsync(sut, email, email == closed ? Right : Wrong)).Should().Be("wrong");
            (_hasher.Checks - before).Should().Be(1);
        }
        (await users.FindByEmailAsync(wrong))!.LockoutEnd.Should().BeNull();
    }

    [Fact]
    [Trait("Clock", "RealOnly")] // see the class
    public async Task ALongWait_IsLoggedWithTheAccountsId_AndNeverTheEmail()
    {
        (IdentityService sut, _) = await IdentityAsync();
        string email = NewEmail();
        Guid userId = await AccountAsync(sut, email);

        for (int i = 0; i < 8; i++)
        {
            await TryAsync(sut, email, Wrong);
            await EndTheWaitAsync(email, Home);
        }

        string line = _log.Entries.Where(e => e.Level == LogLevel.Warning).Should().ContainSingle("only the eighth waits 4 minutes").Which.Message;
        line.Should().Contain(userId.ToString()).And.Contain("8 times").And.Contain("240").And.NotContain(email);
    }

    [Fact]
    public async Task WithoutRedis_SignInWorks_AndOneWarningIsWritten()
    {
        using IConnectionMultiplexer nowhere = await ConnectionMultiplexer.ConnectAsync("127.0.0.1:1,abortConnect=false,connectTimeout=100,connectRetry=0");
        ListLogger<RedisSignInPace> warnings = new();
        (IdentityService sut, _) = await IdentityAsync(pace: new RedisSignInPace(nowhere, TimeProvider.System, warnings));
        string email = NewEmail();
        await AccountAsync(sut, email);

        for (int i = 0; i < 7; i++) (await TryAsync(sut, email, Wrong)).Should().Be("wrong");
        (await TryAsync(sut, email, Right)).Should().Be("in");

        warnings.Entries.Should().ContainSingle(e => e.Level == LogLevel.Warning);
    }

    // ── account emails ──────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    [Trait("Clock", "RealOnly")] // see the class
    public async Task OneKindOfEmail_GoesToOneAddressOnceAMinute_AndFiveTimesAnHour()
    {
        RedisAuthMailPace pace = MailPace();
        string email = NewEmail();
        RedisKey[] keys = RedisAuthMailPace.Keys(AuthMailKinds.PasswordReset, email);
        IDatabase db = redis.Connection.GetDatabase();

        for (int i = 0; i < RedisAuthMailPace.PerHour; i++)
        {
            (await pace.TryTakeAsync(AuthMailKinds.PasswordReset, email, default)).Should().Be(TimeSpan.Zero);
            (await pace.TryTakeAsync(AuthMailKinds.PasswordReset, email.ToUpperInvariant(), default))
                .Should().BePositive().And.BeLessThanOrEqualTo(RedisAuthMailPace.Between);
            await db.KeyDeleteAsync(keys[0]); // a minute later
        }

        (await pace.TryTakeAsync(AuthMailKinds.PasswordReset, email, default)).Should().BeCloseTo(TimeSpan.FromHours(1), TimeSpan.FromMinutes(1));
        (await pace.TryTakeAsync(AuthMailKinds.ConfirmEmail, email, default)).Should().Be(TimeSpan.Zero, "each kind has its own count");
        (await pace.TryTakeAsync(AuthMailKinds.PasswordReset, NewEmail(), default)).Should().Be(TimeSpan.Zero);
    }

    [Fact]
    public async Task AnEmailThatCouldNotBeSent_IsNotCounted()
    {
        RedisAuthMailPace pace = MailPace();
        string email = NewEmail();

        for (int i = 0; i < 2 * RedisAuthMailPace.PerHour; i++)
        {
            (await pace.TryTakeAsync(AuthMailKinds.ChangeEmail, email, default)).Should().Be(TimeSpan.Zero);
            await pace.GiveBackAsync(AuthMailKinds.ChangeEmail, email, default);
        }
    }

    private sealed class CountingHasher : PasswordHasher<IdentityUser>
    {
        private int _checks;
        public int Checks => Volatile.Read(ref _checks);

        public override PasswordVerificationResult VerifyHashedPassword(IdentityUser user, string hashedPassword, string providedPassword)
        {
            Interlocked.Increment(ref _checks);
            return base.VerifyHashedPassword(user, hashedPassword, providedPassword);
        }
    }
}
