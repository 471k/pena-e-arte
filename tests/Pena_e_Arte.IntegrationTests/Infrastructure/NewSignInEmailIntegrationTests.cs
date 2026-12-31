using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Application.Auth.Sessions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Services;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.Infrastructure.Services.MailKit;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

/// <summary>
/// SIG1 (8 Dec 2026): "New sign-in to your TattooOS account", on the real Identity stack, the real session rows in
/// MySQL and the real email renderer. The sign-in queues the job (owners and admins only); the job's command decides
/// whether the device (the Signed-in devices label) is new. Pinned: a new device sends one email, the same device
/// none, artists and clients none, a renewal none, the first sign-in after registration none; a queueing failure
/// never fails the sign-in; the body has the Tirana time, the encoded device label and the devices link.
/// </summary>
[Collection("Database")]
public class NewSignInEmailIntegrationTests(DatabaseFixture fixture)
{
    private const string Password = "Password1!";
    private const string BaseUrl = "https://app.example.test";

    // 22:15 UTC on 8 December 2026 is 23:15 in Tirana (UTC+1 in winter).
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 22, 15, 0, TimeSpan.Zero);

    private static readonly IConfiguration Config = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:SecretKey"] = "test-secret-key-must-be-at-least-32-chars!",
            ["Jwt:Issuer"] = "test-issuer",
            ["Jwt:Audience"] = "test-audience",
            ["Jwt:AccessTokenExpiryMinutes"] = "15",
        })
        .Build();

    private sealed record SentEmail(string To, string Subject, string Body);

    private sealed class Rig
    {
        public required IdentityService Identity { get; init; }
        public required UserManager<IdentityUser> Users { get; init; }
        public required FakeRequestSession Device { get; init; }
        public required TestClock Clock { get; init; }
        public required IJobScheduler Jobs { get; init; }
        public required INotificationService Notifications { get; init; }
        public required ListLogger<IdentityService> IdentityLog { get; init; }
        public required ListLogger<SendNewSignInEmailHandler> HandlerLog { get; init; }
        public List<Guid> Queued { get; } = [];
        public List<SentEmail> Sent { get; } = [];
    }

    private async Task<Rig> BuildAsync()
    {
        ServiceCollection services = new();
        services.AddDbContext<AppDbContext>(opts => opts.UseTestMySql(fixture.ConnectionString));
        services.AddScoped<Microsoft.AspNetCore.Http.IHttpContextAccessor, Microsoft.AspNetCore.Http.HttpContextAccessor>();
        services.AddScoped<ICurrentTenant, CurrentTenantService>();
        services.AddDataProtection();
        services.AddIdentityCore<IdentityUser>(options => options.Password.RequireNonAlphanumeric = false)
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<AppDbContext>()
            .AddDefaultTokenProviders();

        ServiceProvider sp = services.BuildServiceProvider();
        RoleManager<IdentityRole> roles = sp.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (string role in new[] { "client", "artist", "owner", "admin" })
        {
            if (!await roles.RoleExistsAsync(role))
                await roles.CreateAsync(new IdentityRole(role));
        }

        UserManager<IdentityUser> users = sp.GetRequiredService<UserManager<IdentityUser>>();
        FakeRequestSession device = new();
        TestClock clock = new(Now);
        IJobScheduler jobs = Substitute.For<IJobScheduler>();
        INotificationService notifications = Substitute.For<INotificationService>();
        ListLogger<IdentityService> identityLog = new();
        Rig rig = new()
        {
            Identity = TestIdentity.Create(users, Config, fixture, device, clock, identityLog, jobs),
            Users = users,
            Device = device,
            Clock = clock,
            Jobs = jobs,
            Notifications = notifications,
            IdentityLog = identityLog,
            HandlerLog = new ListLogger<SendNewSignInEmailHandler>(),
        };
        jobs.When(j => j.EnqueueNewSignInEmail(Arg.Any<Guid>())).Do(call => rig.Queued.Add(call.Arg<Guid>()));
        notifications.SendEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask)
            .AndDoes(call => rig.Sent.Add(new SentEmail(call.ArgAt<string>(0), call.ArgAt<string>(1), call.ArgAt<string>(2))));
        return rig;
    }

    private static async Task<(string Email, Guid UserId)> NewUserAsync(Rig r, string role)
    {
        string email = $"signin-{Guid.NewGuid():N}@example.com";
        (bool created, Guid userId, string[] errors) = await r.Identity.CreateUserAsync(email, Password, role, null);
        created.Should().BeTrue(string.Join("; ", errors));
        return (email, userId);
    }

    /// <summary>Signs in as a named device a moment after the previous one; returns the refresh token and session id.</summary>
    private static async Task<(string Refresh, Guid SessionId)> SignInAsync(Rig r, string email, string device)
    {
        r.Clock.UtcNow = r.Clock.UtcNow.AddSeconds(1);
        r.Device.DeviceLabel = device;
        (bool ok, _, string? refresh, string? error, _) = await r.Identity.LoginAsync(email, Password);
        ok.Should().BeTrue(error);
        RefreshTokens.TryParse(refresh, out Guid sessionId, out _).Should().BeTrue();
        return (refresh!, sessionId);
    }

    /// <summary>Runs the job's command for one session, as NewSignInEmailJob does.</summary>
    private async Task<NewSignInEmailOutcome> RunJobAsync(Rig r, Guid sessionId)
    {
        IAppSettings settings = Substitute.For<IAppSettings>();
        settings.BaseUrl.Returns(BaseUrl);
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        SendNewSignInEmailHandler handler = new(db, r.Identity, new EmailRenderer(), r.Notifications, settings, r.HandlerLog);
        return await handler.Handle(new SendNewSignInEmailCommand(sessionId), default);
    }

    /// <summary>Runs every queued job once, in order, and forgets them.</summary>
    private async Task<List<NewSignInEmailOutcome>> RunQueuedAsync(Rig r)
    {
        List<NewSignInEmailOutcome> outcomes = [];
        foreach (Guid sessionId in r.Queued.ToList())
            outcomes.Add(await RunJobAsync(r, sessionId));
        r.Queued.Clear();
        return outcomes;
    }

    // ── New device, same device ───────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AnOwnerSigningInOnANewDevice_GetsExactlyOneEmail_ToTheirOwnAddress()
    {
        Rig r = await BuildAsync();
        (string email, _) = await NewUserAsync(r, "owner");

        await SignInAsync(r, email, "Chrome on Windows");
        (await RunQueuedAsync(r)).Should().Equal(NewSignInEmailOutcome.FirstSignIn);

        await SignInAsync(r, email, "Safari on iOS");
        (await RunQueuedAsync(r)).Should().Equal(NewSignInEmailOutcome.Sent);

        SentEmail sent = r.Sent.Should().ContainSingle().Subject;
        sent.To.Should().Be(email);
        sent.Subject.Should().Be("New sign-in to your TattooOS account");
    }

    [Fact]
    public async Task AnAdminSigningInOnANewDevice_GetsOneEmail()
    {
        Rig r = await BuildAsync();
        (string email, _) = await NewUserAsync(r, "admin");

        await SignInAsync(r, email, "Firefox on Linux");
        await SignInAsync(r, email, "Edge on Windows");

        (await RunQueuedAsync(r)).Should().Equal(NewSignInEmailOutcome.FirstSignIn, NewSignInEmailOutcome.Sent);
        r.Sent.Should().ContainSingle().Which.To.Should().Be(email);
    }

    [Fact]
    public async Task TheSameDeviceAgain_SendsNothing_AlsoAfterThatDeviceSignedOut()
    {
        Rig r = await BuildAsync();
        (string email, Guid userId) = await NewUserAsync(r, "owner");

        (_, Guid first) = await SignInAsync(r, email, "Chrome on Windows");
        await r.Identity.SignOutAsync(userId, first, default);
        await SignInAsync(r, email, "Chrome on Windows");
        await SignInAsync(r, email, "Chrome on Windows");

        (await RunQueuedAsync(r)).Should().Equal(
            NewSignInEmailOutcome.FirstSignIn, NewSignInEmailOutcome.KnownDevice, NewSignInEmailOutcome.KnownDevice);
        r.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task TwoQuickSignInsOnTheSameNewDevice_SendOneEmail()
    {
        Rig r = await BuildAsync();
        (string email, _) = await NewUserAsync(r, "owner");
        await SignInAsync(r, email, "Chrome on Windows");
        await RunQueuedAsync(r);

        // Same instant: the session ids decide which one came first, so exactly one of the two is the new device.
        r.Clock.UtcNow = r.Clock.UtcNow.AddSeconds(5);
        r.Device.DeviceLabel = "Safari on macOS";
        (bool okA, _, _, _, _) = await r.Identity.LoginAsync(email, Password);
        (bool okB, _, _, _, _) = await r.Identity.LoginAsync(email, Password);
        okA.Should().BeTrue();
        okB.Should().BeTrue();

        List<NewSignInEmailOutcome> outcomes = await RunQueuedAsync(r);
        outcomes.Should().BeEquivalentTo(new[] { NewSignInEmailOutcome.Sent, NewSignInEmailOutcome.KnownDevice });
        r.Sent.Should().ContainSingle();
    }

    [Fact]
    public async Task TheFirstSignInAfterRegistration_SendsNothing()
    {
        Rig r = await BuildAsync();
        (string email, _) = await NewUserAsync(r, "owner");

        (_, Guid sessionId) = await SignInAsync(r, email, "Chrome on Windows");

        r.Queued.Should().Equal(sessionId);
        (await RunQueuedAsync(r)).Should().Equal(NewSignInEmailOutcome.FirstSignIn);
        r.Sent.Should().BeEmpty();
    }

    // ── Who gets it ────────────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("artist")]
    [InlineData("client")]
    public async Task ArtistsAndClients_GetNoEmail_AndNothingIsQueued(string role)
    {
        Rig r = await BuildAsync();
        (string email, _) = await NewUserAsync(r, role);

        await SignInAsync(r, email, "Chrome on Windows");
        (_, Guid second) = await SignInAsync(r, email, "Safari on iOS");

        r.Queued.Should().BeEmpty();
        // Even if a job ran for such a session, the command re-checks the role.
        (await RunJobAsync(r, second)).Should().Be(NewSignInEmailOutcome.RoleNotAlerted);
        r.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task AGoogleOrAppleSignIn_IsASignInToo()
    {
        Rig r = await BuildAsync();
        (string email, Guid userId) = await NewUserAsync(r, "owner");
        // Confirmed, as an owner's email is by then: the first provider sign-in to one that isn't also ends its sessions.
        await r.Identity.ConfirmEmailAsync(userId, await r.Identity.GenerateEmailConfirmationTokenAsync(userId), default);
        await SignInAsync(r, email, "Chrome on Windows");
        await RunQueuedAsync(r);

        // A moment later, like SignInAsync: on the same fake instant the two sessions would be ordered by their random
        // ids, and half the runs would call the Google sign-in the account's first.
        r.Clock.UtcNow = r.Clock.UtcNow.AddSeconds(1);
        r.Device.DeviceLabel = "Chrome Mobile on Android";
        VerifiedEmailSignIn signIn = await r.Identity.LoginWithVerifiedEmailAsync(email);

        signIn.Success.Should().BeTrue();
        (await RunQueuedAsync(r)).Should().Equal(NewSignInEmailOutcome.Sent);
        r.Sent.Should().ContainSingle();
    }

    // ── Not a sign-in ──────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task ATokenRenewal_QueuesNothing()
    {
        Rig r = await BuildAsync();
        (string email, _) = await NewUserAsync(r, "owner");
        (string refresh, _) = await SignInAsync(r, email, "Chrome on Windows");
        r.Queued.Clear();

        r.Device.DeviceLabel = "Safari on iOS";
        (bool ok, _, _, _) = await r.Identity.RefreshTokenAsync(refresh);

        ok.Should().BeTrue();
        r.Queued.Should().BeEmpty();
    }

    [Fact]
    public async Task TheOldSingleTokenTurningIntoASession_QueuesNothing()
    {
        Rig r = await BuildAsync();
        (_, Guid userId) = await NewUserAsync(r, "owner");
        IdentityUser user = (await r.Users.FindByIdAsync(userId.ToString()))!;
        string legacy = $"{user.Id}.{RefreshTokens.NewRandomPart()}";
        await r.Users.SetAuthenticationTokenAsync(user, "App", "RefreshToken", legacy);

        (bool ok, _, _, _) = await r.Identity.RefreshTokenAsync(legacy);

        ok.Should().BeTrue();
        r.Queued.Should().BeEmpty("a renewal of a device that was already signed in is not a sign-in");
    }

    [Fact]
    public async Task SwitchingStudio_FromADeviceWithNoSession_QueuesNothing()
    {
        Rig r = await BuildAsync();
        (_, Guid userId) = await NewUserAsync(r, "owner");
        Guid studio = Guid.NewGuid();
        await r.Identity.EnsureTenantClaimAsync(userId, studio, default);

        r.Device.SessionId = null;
        (bool ok, _, _, _) = await r.Identity.IssueTokensForTenantAsync(userId, studio, default);

        ok.Should().BeTrue();
        r.Queued.Should().BeEmpty();
    }

    // ── Failures never touch the sign-in ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AQueueingFailure_DoesNotFailTheSignIn_AndLogsIdsOnly()
    {
        Rig r = await BuildAsync();
        (string email, Guid userId) = await NewUserAsync(r, "owner");
        r.Jobs.When(j => j.EnqueueNewSignInEmail(Arg.Any<Guid>())).Do(_ => throw new InvalidOperationException("storage down"));

        (_, Guid sessionId) = await SignInAsync(r, email, "Chrome on Windows");

        string warning = r.IdentityLog.Messages(LogLevel.Warning).Should().ContainSingle().Subject;
        warning.Should().Contain(sessionId.ToString()).And.Contain(userId.ToString())
            .And.NotContain(email).And.NotContain("Chrome");
    }

    [Fact]
    public async Task ASendFailure_IsThrownForARetry_AndLogsIdsOnly()
    {
        Rig r = await BuildAsync();
        (string email, Guid userId) = await NewUserAsync(r, "owner");
        await SignInAsync(r, email, "Chrome on Windows");
        (_, Guid second) = await SignInAsync(r, email, "Safari on iOS");
        r.Notifications.SendEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("smtp down"));

        Func<Task> run = () => RunJobAsync(r, second);

        await run.Should().ThrowAsync<InvalidOperationException>();
        string warning = r.HandlerLog.Messages(LogLevel.Warning).Should().ContainSingle().Subject;
        warning.Should().Contain(second.ToString()).And.Contain(userId.ToString())
            .And.NotContain(email).And.NotContain("Safari");
    }

    // ── What the email says ───────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task TheEmail_HasTheTiranaTime_TheEncodedDevice_TheDevicesLink_AndNoLocation()
    {
        Rig r = await BuildAsync();
        (string email, _) = await NewUserAsync(r, "owner");
        r.Clock.UtcNow = Now.AddMinutes(-5);
        await SignInAsync(r, email, "Chrome on Windows");

        r.Device.IpPrefix = "203.0";
        r.Clock.UtcNow = Now;
        r.Device.DeviceLabel = "<script>alert(1)</script> on Windows";
        (bool ok, _, _, _, _) = await r.Identity.LoginAsync(email, Password);
        ok.Should().BeTrue();
        await RunQueuedAsync(r);

        SentEmail sent = r.Sent.Should().ContainSingle().Subject;
        sent.Subject.Should().Be(NewSignInEmail.Subject, "nothing from the User-Agent reaches the subject line");
        sent.Body.Should().Contain("Tuesday, 8 December 2026 at 23:15 (Europe/Tirane)");
        sent.Body.Should().Contain("&lt;script&gt;alert(1)&lt;/script&gt; on Windows").And.NotContain("<script>");
        sent.Body.Should().Contain($"href=\"{BaseUrl}/account/devices\"");
        sent.Body.Should().NotContain("203.0", "the address prefix is never shown, in the app or here");
        sent.Body.Should().NotContainEquivalentOf("location");
    }
}
