using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Threading.RateLimiting;
using FluentAssertions;
using FluentValidation;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Pena_e_Arte.API.Endpoints;
using Pena_e_Arte.API.Extensions;
using Pena_e_Arte.API.Middleware;
using Pena_e_Arte.Application.Common.Behaviors;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Services;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.IntegrationTests.Infrastructure;
using StackExchange.Redis;

namespace Pena_e_Arte.IntegrationTests.Endpoints;

/// <summary>
/// SESS1 (9 Dec 2026): a device that signed out keeps a valid access token for a few minutes (a JWT can't be taken
/// back). Those minutes must not be enough to get new tokens. Three endpoints hand them to a caller who is already
/// signed in: the studio switch, the join-invite accept and starting a support view (impersonation). All three run
/// here end to end: the real sign-in,
/// the real sign-out, the real JWT bearer setup (<see cref="AuthenticationExtensions.AddApiAuthentication"/>), the real
/// Identity stack and <see cref="IdentityService"/> on MySQL, and the session id read from the token's <c>sid</c> claim
/// by the real <see cref="RequestSessionContext"/>.
/// </summary>
[Collection("Database")]
public class SignedOutDeviceTokenEndpointTests(DatabaseFixture fixture)
{
    private const string Password = "Password1!";

    // ── Studio switch ─────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task ASignedOutDevice_CannotSwitchStudio_WithItsStillValidAccessToken()
    {
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();
        ClientFixture c = await SeedClientOfTwoStudiosAsync(host);
        AuthResponse signedIn = await SignInAsync(http, c.Email);
        await SignOutAsync(http, signedIn.AccessToken);

        HttpResponseMessage response = await SendAsync(http, HttpMethod.Post, "/api/v1/auth/switch-studio",
            signedIn.AccessToken, new SwitchStudioRequest(c.SecondStudioId));

        string body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized, $"the device signed out; body: {body}");
        body.Should().Contain("Your session expired. Please sign in again.").And.NotContain("accessToken").And.NotContain("refreshToken");
        List<UserSession> sessions = await SessionsAsync(c.UserId);
        sessions.Should().ContainSingle("no new session is written for a signed-out device")
            .Which.RevokedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task ALiveDevice_CanStillSwitchStudio_AndKeepsItsSession()
    {
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();
        ClientFixture c = await SeedClientOfTwoStudiosAsync(host);
        AuthResponse signedIn = await SignInAsync(http, c.Email);
        RefreshTokens.TryParse(signedIn.RefreshToken, out Guid sessionId, out _).Should().BeTrue();

        HttpResponseMessage response = await SendAsync(http, HttpMethod.Post, "/api/v1/auth/switch-studio",
            signedIn.AccessToken, new SwitchStudioRequest(c.SecondStudioId));

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        SwitchStudioResponse? switched = await response.Content.ReadFromJsonAsync<SwitchStudioResponse>();
        RefreshTokens.TryParse(switched!.RefreshToken, out Guid renewedSession, out _).Should().BeTrue();
        renewedSession.Should().Be(sessionId, "the switch renews this device's session");
        (await SessionsAsync(c.UserId)).Should().ContainSingle();
    }

    // ── Join-invite accept ────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task ASignedOutDevice_CannotAcceptAJoinInvite_AndNothingChanges()
    {
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();
        SoloOwnerFixture o = await SeedSoloOwnerWithInviteAsync(host);
        AuthResponse signedIn = await SignInAsync(http, o.Email);
        await SignOutAsync(http, signedIn.AccessToken);

        HttpResponseMessage response = await SendAsync(http, HttpMethod.Post,
            $"/api/v1/auth/join-invites/{o.InviteId}/accept", signedIn.AccessToken);

        string body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized, $"the device signed out; body: {body}");
        body.Should().Contain("Your session expired. Please sign in again.").And.NotContain("accessToken").And.NotContain("refreshToken");
        List<UserSession> sessions = await SessionsAsync(o.UserId);
        sessions.Should().ContainSingle("no new session is written for a signed-out device")
            .Which.RevokedAt.Should().NotBeNull();

        // Refused before anything happens: the account, the invite and the solo studio are as they were.
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        StudioJoinInvite invite = await db.StudioJoinInvites.AsNoTracking().SingleAsync(i => i.Id == o.InviteId);
        invite.Status.Should().Be(StudioJoinInviteStatus.Pending);
        Studio solo = await db.Studios.AsNoTracking().SingleAsync(s => s.Id == o.SoloStudioId);
        solo.IsActive.Should().BeTrue();
        using IServiceScope scope = host.Services.CreateScope();
        IIdentityService identity = scope.ServiceProvider.GetRequiredService<IIdentityService>();
        (await identity.GetUserRolesAsync(o.UserId, default)).Should().BeEquivalentTo("owner");
        (await identity.GetTenantIdsAsync(o.UserId, default)).Should().BeEquivalentTo([o.SoloStudioId]);
    }

    [Fact]
    public async Task ALiveDevice_CanStillAcceptAJoinInvite_AndKeepsItsSession()
    {
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();
        SoloOwnerFixture o = await SeedSoloOwnerWithInviteAsync(host);
        AuthResponse signedIn = await SignInAsync(http, o.Email);
        RefreshTokens.TryParse(signedIn.RefreshToken, out Guid sessionId, out _).Should().BeTrue();

        HttpResponseMessage response = await SendAsync(http, HttpMethod.Post,
            $"/api/v1/auth/join-invites/{o.InviteId}/accept", signedIn.AccessToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        AuthResponse? accepted = await response.Content.ReadFromJsonAsync<AuthResponse>();
        RefreshTokens.TryParse(accepted!.RefreshToken, out Guid renewedSession, out _).Should().BeTrue();
        renewedSession.Should().Be(sessionId);
        (await SessionsAsync(o.UserId)).Should().ContainSingle();
    }

    // ── Starting a support view (impersonation) ───────────────────────────────────────────────────────────────────

    [Fact]
    public async Task ASignedOutAdminDevice_CannotStartASupportView_AndNothingIsWritten()
    {
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();
        AdminFixture a = await SeedAdminAndStudioAsync(host);
        AuthResponse signedIn = await SignInAsync(http, a.Email);
        await SignOutAsync(http, signedIn.AccessToken);

        HttpResponseMessage response = await SendAsync(http, HttpMethod.Post,
            $"/api/v1/platform/studios/{a.StudioId}/impersonate", signedIn.AccessToken,
            new StartImpersonationRequest("Investigating a support ticket"));

        string body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized, $"the device signed out; body: {body}");
        body.Should().Contain("Your session expired. Please sign in again.").And.NotContain("accessToken");
        await using AppDbContext db = fixture.CreateDbContext(a.StudioId);
        (await db.ImpersonationSessions.AsNoTracking().AnyAsync(s => s.ActorUserId == a.UserId))
            .Should().BeFalse("no support view is started");
        (await db.AuditLogEntries.AsNoTracking().AnyAsync(e => e.ActorUserId == a.UserId))
            .Should().BeFalse("nothing happened, so nothing is audited");
        (await SessionsAsync(a.UserId)).Should().ContainSingle().Which.RevokedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task ALiveAdminDevice_CanStillStartASupportView_AndItIsAudited()
    {
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();
        AdminFixture a = await SeedAdminAndStudioAsync(host);
        AuthResponse signedIn = await SignInAsync(http, a.Email);

        HttpResponseMessage response = await SendAsync(http, HttpMethod.Post,
            $"/api/v1/platform/studios/{a.StudioId}/impersonate", signedIn.AccessToken,
            new StartImpersonationRequest("Investigating a support ticket"));

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        ImpersonationTokenResponse? started = await response.Content.ReadFromJsonAsync<ImpersonationTokenResponse>();
        started!.StudioId.Should().Be(a.StudioId);
        started.AccessToken.Should().NotBeNullOrWhiteSpace();
        await using AppDbContext db = fixture.CreateDbContext(a.StudioId);
        (await db.ImpersonationSessions.AsNoTracking().SingleAsync(s => s.Id == started.SessionId))
            .ActorUserId.Should().Be(a.UserId);
        (await db.AuditLogEntries.AsNoTracking().CountAsync(e => e.ActorUserId == a.UserId)).Should().Be(1);
    }

    // ── SESS2: every request checks the session ───────────────────────────────────────────────────────────────────

    [Fact]
    public async Task ASignedOutDevice_GetsA401OnItsNextCall_WithTheSameAccessToken()
    {
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();
        ClientFixture c = await SeedClientOfTwoStudiosAsync(host);
        AuthResponse signedIn = await SignInAsync(http, c.Email);
        (await SendAsync(http, HttpMethod.Get, "/api/v1/auth/sessions", signedIn.AccessToken))
            .StatusCode.Should().Be(HttpStatusCode.OK, "the token works while the device is signed in");
        await SignOutAsync(http, signedIn.AccessToken);

        HttpResponseMessage response = await SendAsync(http, HttpMethod.Get, "/api/v1/auth/sessions", signedIn.AccessToken);

        string body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized, $"the token is unexpired but its session ended; body: {body}");
        body.Should().Contain("\"status\":401").And.Contain("Your session expired. Please sign in again.");
        response.Headers.WwwAuthenticate.ToString().Should().Contain("invalid_token");
    }

    [Fact]
    public async Task SigningOutOneDevice_LeavesAnotherDevicesSessionWorking()
    {
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();
        ClientFixture c = await SeedClientOfTwoStudiosAsync(host);
        AuthResponse phone = await SignInAsync(http, c.Email);
        AuthResponse laptop = await SignInAsync(http, c.Email);

        await SignOutAsync(http, phone.AccessToken);

        (await SendAsync(http, HttpMethod.Get, "/api/v1/auth/sessions", phone.AccessToken))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await SendAsync(http, HttpMethod.Get, "/api/v1/auth/sessions", laptop.AccessToken))
            .StatusCode.Should().Be(HttpStatusCode.OK, "only the device that signed out loses access");
    }

    [Fact]
    public async Task EndingADeviceFromTheDevicesPage_StopsItsAccessToken_AtOnce()
    {
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();
        ClientFixture c = await SeedClientOfTwoStudiosAsync(host);
        AuthResponse phone = await SignInAsync(http, c.Email);
        AuthResponse laptop = await SignInAsync(http, c.Email);
        RefreshTokens.TryParse(phone.RefreshToken, out Guid phoneSession, out _).Should().BeTrue();

        (await SendAsync(http, HttpMethod.Delete, $"/api/v1/auth/sessions/{phoneSession}", laptop.AccessToken))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await SendAsync(http, HttpMethod.Get, "/api/v1/auth/sessions", phone.AccessToken))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await SendAsync(http, HttpMethod.Get, "/api/v1/auth/sessions", laptop.AccessToken))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task APasswordChange_StopsEveryOtherDevicesAccessToken_AndKeepsThisOne()
    {
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();
        ClientFixture c = await SeedClientOfTwoStudiosAsync(host);
        AuthResponse phone = await SignInAsync(http, c.Email);
        AuthResponse laptop = await SignInAsync(http, c.Email);

        (await SendAsync(http, HttpMethod.Patch, "/api/v1/auth/change-password", laptop.AccessToken,
            new ChangePasswordRequest(Password, "Password2!"))).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await SendAsync(http, HttpMethod.Get, "/api/v1/auth/sessions", phone.AccessToken))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await SendAsync(http, HttpMethod.Get, "/api/v1/auth/sessions", laptop.AccessToken))
            .StatusCode.Should().Be(HttpStatusCode.OK, "the device the password was changed on stays signed in");
    }

    [Fact]
    public async Task WithRedisDown_TheRequestIsAllowed_AndAWarningIsLogged()
    {
        // The real Redis store over a connection that is down: fail open (Decisions Log, SESS2).
        IConnectionMultiplexer down = Substitute.For<IConnectionMultiplexer>();
        down.IsConnected.Returns(false);
        ListLogger<RedisSessionRevocationStore> warnings = new();
        using IHost host = await BuildHost(services => services.AddSingleton<ISessionRevocationStore>(sp =>
            new RedisSessionRevocationStore(down, sp.GetRequiredService<IConfiguration>(), TimeProvider.System, warnings)));
        using HttpClient http = host.GetTestServer().CreateClient();
        ClientFixture c = await SeedClientOfTwoStudiosAsync(host);
        AuthResponse signedIn = await SignInAsync(http, c.Email);
        await SignOutAsync(http, signedIn.AccessToken);

        HttpResponseMessage response = await SendAsync(http, HttpMethod.Get, "/api/v1/auth/sessions", signedIn.AccessToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK, "Redis can't be read, so the short-lived token is allowed");
        warnings.Entries.Should().Contain(e => e.Level == LogLevel.Warning && e.Message.Contains("Session check skipped"));
        warnings.Entries.Should().NotContain(e => e.Message.Contains(c.Email), "ids only");
    }

    // ── Refresh (already refused before SESS1; pinned here end to end)────────────────────────────────────────────

    [Fact]
    public async Task ASignedOutDevice_CannotRenewWithItsRefreshToken()
    {
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();
        ClientFixture c = await SeedClientOfTwoStudiosAsync(host);
        AuthResponse signedIn = await SignInAsync(http, c.Email);
        await SignOutAsync(http, signedIn.AccessToken);

        HttpResponseMessage response = await http.PostAsJsonAsync("/api/v1/auth/refresh",
            new RefreshTokenRequest(signedIn.RefreshToken));

        response.IsSuccessStatusCode.Should().BeFalse();
        (await response.Content.ReadAsStringAsync()).Should().NotContain("accessToken");
        (await SessionsAsync(c.UserId)).Should().ContainSingle();
    }

    // ── Helpers ───────────────────────────────────────────────────────────────────────────────────────────────────

    private sealed record ClientFixture(string Email, Guid UserId, Guid SecondStudioId);

    private sealed record SoloOwnerFixture(string Email, Guid UserId, Guid SoloStudioId, Guid InviteId);

    private sealed record AdminFixture(string Email, Guid UserId, Guid StudioId);

    /// <summary>A platform admin (no studio of their own, as a real admin account) and a studio to support.</summary>
    private async Task<AdminFixture> SeedAdminAndStudioAsync(IHost host)
    {
        string email = UniqueEmail();
        Studio studio = NewStudio("Supported");
        await using (AppDbContext db = fixture.CreateDbContext(Guid.Empty))
        {
            db.Studios.Add(studio);
            await db.SaveChangesAsync();
        }

        using IServiceScope scope = host.Services.CreateScope();
        IIdentityService identity = scope.ServiceProvider.GetRequiredService<IIdentityService>();
        (bool created, Guid userId, string[] errors) = await identity.CreateUserAsync(email, Password, "admin", null);
        created.Should().BeTrue(string.Join("; ", errors));

        return new AdminFixture(email, userId, studio.Id);
    }

    private static string UniqueEmail() => $"sess1-{Guid.NewGuid():N}@example.com";

    private static Studio NewStudio(string name) =>
        new() { Name = name, Slug = $"s{Guid.NewGuid():N}"[..12], CountryCode = "AL", Currency = "EUR" };

    /// <summary>A client of two studios: a Client row and a tenant claim at each, the first one active.</summary>
    private async Task<ClientFixture> SeedClientOfTwoStudiosAsync(IHost host)
    {
        string email = UniqueEmail();
        Studio first = NewStudio("First");
        Studio second = NewStudio("Second");
        await using (AppDbContext db = fixture.CreateDbContext(Guid.Empty))
        {
            db.Studios.AddRange(first, second);
            await db.SaveChangesAsync();
        }

        using IServiceScope scope = host.Services.CreateScope();
        IIdentityService identity = scope.ServiceProvider.GetRequiredService<IIdentityService>();
        (bool created, Guid userId, string[] errors) = await identity.CreateUserAsync(email, Password, "client", first.Id);
        created.Should().BeTrue(string.Join("; ", errors));
        await identity.EnsureTenantClaimAsync(userId, second.Id, default);

        foreach (Guid studioId in new[] { first.Id, second.Id })
        {
            await using AppDbContext db = fixture.CreateDbContext(studioId);
            db.Clients.Add(new Client { StudioId = studioId, UserId = userId, FirstName = "Sess", LastName = "One", Email = email });
            await db.SaveChangesAsync();
        }

        return new ClientFixture(email, userId, second.Id);
    }

    /// <summary>The owner of an active solo studio with a pending invite to join another, active studio.</summary>
    private async Task<SoloOwnerFixture> SeedSoloOwnerWithInviteAsync(IHost host)
    {
        string email = UniqueEmail();
        Studio solo = NewStudio("Solo");
        solo.IsSolo = true;
        solo.OwnerEmail = email;
        Studio joining = NewStudio("Joining");
        StudioJoinInvite invite = new()
        {
            StudioId = joining.Id,
            InvitedEmail = email,
            FirstName = "Sess",
            LastName = "One",
            ExpiresAt = DateTime.UtcNow.AddDays(7),
        };
        await using (AppDbContext db = fixture.CreateDbContext(Guid.Empty))
        {
            db.Studios.AddRange(solo, joining);
            db.StudioJoinInvites.Add(invite);
            await db.SaveChangesAsync();
        }

        using IServiceScope scope = host.Services.CreateScope();
        IIdentityService identity = scope.ServiceProvider.GetRequiredService<IIdentityService>();
        (bool created, Guid userId, string[] errors) = await identity.CreateUserAsync(email, Password, "owner", solo.Id);
        created.Should().BeTrue(string.Join("; ", errors));
        // An invitation is accepted by its own address, so by an account that confirmed it.
        string token = await identity.GenerateEmailConfirmationTokenAsync(userId);
        (await identity.ConfirmEmailAsync(userId, token, CancellationToken.None)).Success.Should().BeTrue();

        return new SoloOwnerFixture(email, userId, solo.Id, invite.Id);
    }

    private static async Task<AuthResponse> SignInAsync(HttpClient http, string email)
    {
        HttpResponseMessage response = await http.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, Password));
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        AuthResponse? auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        auth.Should().NotBeNull();
        return auth!;
    }

    private static async Task SignOutAsync(HttpClient http, string accessToken)
    {
        HttpResponseMessage response = await SendAsync(http, HttpMethod.Post, "/api/v1/auth/sign-out", accessToken);
        response.StatusCode.Should().Be(HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync());
    }

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient http, HttpMethod method, string url, string accessToken, object? body = null)
    {
        HttpRequestMessage request = new(method, url);
        request.Headers.Add("Authorization", $"Bearer {accessToken}");
        if (body is not null) request.Content = JsonContent.Create(body, body.GetType());
        return await http.SendAsync(request);
    }

    private async Task<List<UserSession>> SessionsAsync(Guid userId)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        return await db.UserSessions.AsNoTracking().Where(s => s.UserId == userId).ToListAsync();
    }

    private async Task<IHost> BuildHost(Action<IServiceCollection>? configure = null)
    {
        ISubscriptionAccessService subscriptions = Substitute.For<ISubscriptionAccessService>();
        subscriptions.IsStudioActiveAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(true);
        subscriptions.GetSnapshotAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(new SubscriptionSnapshot(SubscriptionStatus.Active, null, DateTime.MinValue));

        IHostBuilder builder = new HostBuilder()
            .UseDefaultServiceProvider(options =>
            {
                options.ValidateOnBuild = false;
                options.ValidateScopes = false;
            })
            .ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:SecretKey"] = "sess1-endpoint-test-signing-key-at-least-32b!",
                ["Jwt:Issuer"] = "test-issuer",
                ["Jwt:Audience"] = "test-audience",
                ["Jwt:AccessTokenExpiryMinutes"] = "15",
            }))
            .ConfigureWebHost(webBuilder =>
            {
                webBuilder.UseTestServer();
                webBuilder.ConfigureServices((context, services) =>
                {
                    services.AddRouting();
                    services.AddHttpContextAccessor();
                    services.AddScoped<ICurrentTenant, CurrentTenantService>();
                    services.AddScoped<ICurrentUser, CurrentUserService>();
                    services.AddScoped<IRequestSessionContext, RequestSessionContext>();
                    services.AddScoped<IIdentityService, IdentityService>();
                    services.AddFreePace();
                    services.AddSingleton(TimeProvider.System);
                    services.AddSingleton(Substitute.For<IUserAgentParser>());
                    services.AddSingleton(subscriptions);
                    services.AddSingleton(Substitute.For<IPlanLimitService>());
                    services.AddSingleton(Substitute.For<IJobScheduler>());
                    // SESS2: the revocation store (Redis in production; CI has no Redis). A test can swap it.
                    services.AddSingleton<ISessionRevocationStore, InMemorySessionRevocationStore>();

                    services.AddDbContext<AppDbContext>(options => options.UseTestMySql(fixture.ConnectionString));
                    services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());
                    services.AddDataProtection();
                    services.AddIdentityCore<IdentityUser>(options => options.Password.RequireNonAlphanumeric = false)
                        .AddRoles<IdentityRole>()
                        .AddEntityFrameworkStores<AppDbContext>()
                        .AddDefaultTokenProviders();

                    Assembly applicationAssembly = typeof(ValidationBehavior<,>).Assembly;
                    services.AddMediatR(cfg => cfg.RegisterServicesFromAssembly(applicationAssembly));
                    services.AddValidatorsFromAssembly(applicationAssembly);
                    services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));
                    services.AddTransient(typeof(IPipelineBehavior<,>), typeof(PlanLimitBehavior<,>));
                    services.AddTransient(typeof(IPipelineBehavior<,>), typeof(AuditLogBehavior<,>));

                    // The real "auth" policy needs Redis; this test is about sessions, so it is a no-op here.
                    services.AddRateLimiter(o =>
                    {
                        o.AddPolicy("auth", _ => RateLimitPartition.GetNoLimiter("test"));
                        o.AddPolicy("billing", _ => RateLimitPartition.GetNoLimiter("test"));
                    });

                    // The app's own JWT bearer setup, so the claims (and their names) are the ones production sees.
                    services.AddApiAuthentication(context.Configuration);
                    services.AddApiAuthorization();
                    services.AddScoped<Pena_e_Arte.Application.Common.ClientRecordLinker>();
                    configure?.Invoke(services);
                });
                webBuilder.Configure(app =>
                {
                    app.UseMiddleware<ExceptionMiddleware>();
                    app.UseRouting();
                    app.UseAuthentication();
                    app.UseMiddleware<TenantMiddleware>();
                    app.UseRateLimiter();
                    app.UseAuthorization();
                    app.UseEndpoints(endpoints =>
                    {
                        endpoints.MapAuthEndpoints();
                        endpoints.MapPlatformEndpoints();
                    });
                });
            });

        IHost host = await builder.StartAsync();

        using IServiceScope scope = host.Services.CreateScope();
        RoleManager<IdentityRole> roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (string role in new[] { "client", "artist", "owner", "admin" })
        {
            // Another test class may create the same role at the same moment: a lost race is fine.
            if (!await roles.RoleExistsAsync(role))
            {
                try { await roles.CreateAsync(new IdentityRole(role)); }
                catch (DbUpdateException) { }
            }
        }

        return host;
    }
}

/// <summary>SESS2: the revocation store for tests without Redis: the same contract, kept in this process.</summary>
internal sealed class InMemorySessionRevocationStore : ISessionRevocationStore
{
    private readonly ConcurrentDictionary<Guid, bool> _revoked = new();

    public Task RevokeAsync(IReadOnlyCollection<Guid> sessionIds, CancellationToken ct)
    {
        foreach (Guid id in sessionIds) _revoked[id] = true;
        return Task.CompletedTask;
    }

    public Task<bool> IsRevokedAsync(Guid sessionId, CancellationToken ct) => Task.FromResult(_revoked.ContainsKey(sessionId));
}
