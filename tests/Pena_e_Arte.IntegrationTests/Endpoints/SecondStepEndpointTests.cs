using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using FluentAssertions;
using FluentValidation;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using Pena_e_Arte.API.Endpoints;
using Pena_e_Arte.API.Extensions;
using Pena_e_Arte.API.Middleware;
using Pena_e_Arte.Application.Common.Behaviors;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Services;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.Infrastructure.Services.MailKit;
using Pena_e_Arte.Infrastructure.Services.TwoStep;
using Pena_e_Arte.IntegrationTests.Infrastructure;
using StackExchange.Redis;

namespace Pena_e_Arte.IntegrationTests.Endpoints;

/// <summary>
/// AUTH-SECOND-STEP over HTTP: the real endpoints, tokens, database and Redis; only the emails and the QR image are
/// stand-ins. What is on the wire matters here, because a page from before reads the same answers.
/// </summary>
[Collection("Database")]
[Trait("Clock", "RealOnly")] // needs Redis's answers, see SignInPaceIntegrationTests
public class SecondStepEndpointTests(DatabaseFixture fixture, RedisFixture redis) : IClassFixture<RedisFixture>
{
    private const string Auth = "/api/v1/auth";
    private const string Password = "Password1!";
    private static readonly IdentityProof Proof = new(Password);

    private readonly TestClock _clock = new(DateTimeOffset.UtcNow);
    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private readonly IOAuthTokenValidator _providers = Substitute.For<IOAuthTokenValidator>();

    [Fact]
    public async Task AnOwner_SwitchesItOn_SignsInWithIt_AndSwitchesItOff()
    {
        using IHost host = await BuildHostAsync();
        using HttpClient http = host.GetTestServer().CreateClient();
        (string email, Guid userId) = await SeedUserAsync(host, "owner");
        string token = (await SignInAsync(http, email)).AccessToken;
        string otherDevice = (await SignInAsync(http, email)).RefreshToken;

        // On.
        JsonElement state = await JsonOf(await SendAsync(http, HttpMethod.Get, "two-step", token));
        state.GetProperty("isOffered").GetBoolean().Should().BeTrue();
        state.GetProperty("on").GetBoolean().Should().BeFalse();
        HttpResponseMessage setup = await SendAsync(http, HttpMethod.Post, "two-step/setup", token, new BeginTwoStepRequest(Proof));
        setup.Headers.CacheControl!.NoStore.Should().BeTrue();
        JsonElement shown = await JsonOf(setup);
        shown.GetProperty("qrCode").GetString().Should().StartWith("data:image/png;base64,");
        string key = shown.GetProperty("key").GetString()!;
        HttpResponseMessage confirmed = await SendAsync(http, HttpMethod.Post, "two-step/confirm", token, new ConfirmTwoStepRequest(AppCode(key)));
        confirmed.Headers.CacheControl!.NoStore.Should().BeTrue();
        List<string> codes = [.. (await JsonOf(confirmed)).GetProperty("codes").EnumerateArray().Select(c => c.GetString()!)];
        codes.Should().HaveCount(10);

        // The other device is out, this one goes on, and its next token says that it passed.
        (await http.PostAsJsonAsync($"{Auth}/refresh", new RefreshTokenRequest(otherDevice))).IsSuccessStatusCode.Should().BeFalse();
        state = await JsonOf(await SendAsync(http, HttpMethod.Get, "two-step", token));
        state.GetProperty("on").GetBoolean().Should().BeTrue();
        state.GetProperty("canTurnOff").GetBoolean().Should().BeTrue();
        state.GetProperty("recoveryCodesLeft").GetInt32().Should().Be(10);

        // In, with the app and with a recovery code.
        _clock.UtcNow += TimeSpan.FromSeconds(30);
        AuthResponse withTheApp = await FinishAsync(http, await TicketAsync(http, email), AppCode(key));
        (await SendAsync(http, HttpMethod.Get, "sessions", withTheApp.AccessToken)).StatusCode.Should().Be(HttpStatusCode.OK);
        await FinishAsync(http, await TicketAsync(http, email), codes[0], isRecoveryCode: true);

        // New codes, and off again.
        ChangeTwoStepRequest change = new(Proof, codes[1], IsRecoveryCode: true);
        HttpResponseMessage renewed = await SendAsync(http, HttpMethod.Post, "two-step/recovery-codes", withTheApp.AccessToken, change);
        renewed.Headers.CacheControl!.NoStore.Should().BeTrue();
        (await JsonOf(renewed)).GetProperty("codes").EnumerateArray().Select(c => c.GetString()).Should().HaveCount(10).And.NotIntersectWith(codes);
        _clock.UtcNow += TimeSpan.FromSeconds(30);
        (await SendAsync(http, HttpMethod.Post, "two-step/turn-off", withTheApp.AccessToken, new ChangeTwoStepRequest(Proof, AppCode(key))))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await SignInAsync(http, email)).AccessToken.Should().NotBeEmpty();

        // Who was told, and what is on record.
        _notifications.ReceivedCalls().Where(c => (string)c.GetArguments()[0]! == email).Select(c => (string)c.GetArguments()[1]!).Should().Equal(
            "Two-step sign-in is on", "A recovery code was used", "You have new recovery codes", "Two-step sign-in is off");
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        List<AuditLogEntry> audit = await db.AuditLogEntries.IgnoreQueryFilters().Where(a => a.TargetId == userId).OrderBy(a => a.CreatedAt).ToListAsync();
        audit.Select(a => a.Action).Should().BeEquivalentTo(
            AuditActions.TwoStepTurnedOn, AuditActions.TwoStepRecoveryCodeUsed, // to sign in
            AuditActions.TwoStepRecoveryCodeUsed, AuditActions.TwoStepNewRecoveryCodes, AuditActions.TwoStepTurnedOff);
        audit.Should().OnlyContain(a => a.ActorUserId == userId && a.TargetType == AuditTargetTypes.User);
        string.Join('|', audit.Select(a => a.Metadata)).Should().NotContain(email).And.NotContainAny(codes).And.NotContain(key);
    }

    [Theory]
    [InlineData("client")]
    [InlineData("artist")]
    [InlineData("owner")]
    [InlineData("admin")]
    public async Task WhoeverHasItOn_GetsATicketAndNothingElse_WithThePasswordAndWithGoogle(string role)
    {
        using IHost host = await BuildHostAsync();
        using HttpClient http = host.GetTestServer().CreateClient();
        (string email, Guid userId) = await SeedUserAsync(host, role);
        string key = await SwitchOnAsync(host, userId);
        _providers.ValidateGoogleTokenAsync("google-token", Arg.Any<CancellationToken>()).Returns(new OAuthUserInfo(email, "sub", null, EmailVerified: true));

        HttpResponseMessage[] answers =
        [
            await http.PostAsJsonAsync($"{Auth}/login", new LoginRequest(email, Password)),
            await http.PostAsJsonAsync($"{Auth}/oauth/login", new OAuthLoginRequest("google", "google-token")),
        ];

        foreach (HttpResponseMessage answer in answers)
        {
            JsonElement body = await JsonOf(answer);
            body.EnumerateObject().Select(p => p.Name).Should().Equal(["secondStep"], "a page from before finds no token it could store");
            JsonElement step = body.GetProperty("secondStep");
            step.EnumerateObject().Select(p => p.Name).Should().Equal("ticket", "expiresInSeconds");
            step.GetProperty("expiresInSeconds").GetInt32().Should().Be(300);
        }
        await using (AppDbContext db = fixture.CreateDbContext(Guid.Empty))
            (await db.UserSessions.CountAsync(s => s.UserId == userId)).Should().Be(0);

        AuthResponse signedIn = await FinishAsync(http, (await JsonOf(answers[1])).GetProperty("secondStep").GetProperty("ticket").GetString()!, AppCode(key));
        (await SendAsync(http, HttpMethod.Get, "two-step", signedIn.AccessToken)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task WithoutIt_TheAnswerIsExactlyWhatItWas()
    {
        using IHost host = await BuildHostAsync();
        using HttpClient http = host.GetTestServer().CreateClient();
        (string email, _) = await SeedUserAsync(host, "owner");

        JsonElement body = await JsonOf(await http.PostAsJsonAsync($"{Auth}/login", new LoginRequest(email, Password)));

        body.EnumerateObject().Select(p => p.Name).Should().Equal("accessToken", "refreshToken", "tokenType");
    }

    [Fact]
    public async Task AWrongPassword_IsAnsweredTheSame_WithItAndWithoutIt()
    {
        using IHost host = await BuildHostAsync();
        using HttpClient http = host.GetTestServer().CreateClient();
        (string with, Guid userId) = await SeedUserAsync(host, "owner");
        await SwitchOnAsync(host, userId);
        (string without, _) = await SeedUserAsync(host, "owner");

        List<string> answers = [];
        foreach (string email in new[] { with, without, $"nobody-{Guid.NewGuid():N}@example.com" })
        {
            HttpResponseMessage answer = await http.PostAsJsonAsync($"{Auth}/login", new LoginRequest(email, "Password2!"));
            answers.Add($"{(int)answer.StatusCode} {(await JsonDocument.ParseAsync(await answer.Content.ReadAsStreamAsync())).RootElement.GetProperty("message").GetString()}");
        }

        answers.Distinct().Should().ContainSingle();
    }

    [Fact]
    public async Task TheSecondStep_SaysWhatIsWrong_InACodeThePageKnows()
    {
        using IHost host = await BuildHostAsync();
        using HttpClient http = host.GetTestServer().CreateClient();
        (string email, Guid userId) = await SeedUserAsync(host, "owner");
        await SwitchOnAsync(host, userId);
        string ticket = await TicketAsync(http, email);

        (await CodeOfAsync(http, ticket, "000000")).Should().Be("TWO_STEP_WRONG_CODE");
        (await CodeOfAsync(http, "no-such-ticket", "000000")).Should().Be("SECOND_STEP_OVER");
        (await http.PostAsJsonAsync($"{Auth}/second-step", new SecondStepRequest("", ""))).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        for (int i = 0; i < 3; i++) await CodeOfAsync(http, ticket, "000000");
        (await CodeOfAsync(http, ticket, "000000")).Should().Be("SECOND_STEP_OVER", "that was the fifth");

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        (await db.AuditLogEntries.IgnoreQueryFilters().SingleAsync(a => a.TargetId == userId)).Action.Should().Be(AuditActions.TwoStepWrongCodes);
    }

    [Fact]
    public async Task ChangingIt_NeedsAnAccount()
    {
        using IHost host = await BuildHostAsync();
        using HttpClient http = host.GetTestServer().CreateClient();

        (await http.GetAsync($"{Auth}/two-step")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        foreach (string address in new[] { "setup", "confirm", "turn-off", "recovery-codes" })
            (await http.PostAsJsonAsync($"{Auth}/two-step/{address}", new { })).StatusCode.Should().Be(HttpStatusCode.Unauthorized, address);
    }

    [Theory]
    [InlineData("client", HttpStatusCode.Forbidden)]
    [InlineData("artist", HttpStatusCode.Forbidden)]
    [InlineData("owner", HttpStatusCode.OK)]
    [InlineData("admin", HttpStatusCode.OK)]
    public async Task OwnersAndAdmins_AreOfferedIt(string role, HttpStatusCode expected)
    {
        using IHost host = await BuildHostAsync();
        using HttpClient http = host.GetTestServer().CreateClient();
        (string email, _) = await SeedUserAsync(host, role);
        string token = (await SignInAsync(http, email)).AccessToken;

        (await JsonOf(await SendAsync(http, HttpMethod.Get, "two-step", token))).GetProperty("isOffered").GetBoolean().Should().Be(expected == HttpStatusCode.OK);
        (await SendAsync(http, HttpMethod.Post, "two-step/setup", token, new BeginTwoStepRequest(Proof))).StatusCode.Should().Be(expected);
        // Nobody has it on yet, so there is no right code for the other two.
        ChangeTwoStepRequest change = new(Proof, "000000");
        (await SendAsync(http, HttpMethod.Post, "two-step/turn-off", token, change)).StatusCode
            .Should().Be(role == "admin" ? HttpStatusCode.Forbidden : HttpStatusCode.UnprocessableEntity);
        (await SendAsync(http, HttpMethod.Post, "two-step/recovery-codes", token, change)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task WithoutAConfirmedEmail_ItCantBeSwitchedOn_AndTheAnswerHasItsOwnCode()
    {
        using IHost host = await BuildHostAsync();
        using HttpClient http = host.GetTestServer().CreateClient();
        (string email, _) = await SeedUserAsync(host, "owner", confirmed: false);

        HttpResponseMessage answer = await SendAsync(http, HttpMethod.Post, "two-step/setup", (await SignInAsync(http, email)).AccessToken, new BeginTwoStepRequest(Proof));

        answer.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await answer.Content.ReadAsStringAsync()).Should().Contain("EMAIL_NOT_CONFIRMED");
    }

    [Fact]
    public async Task ANewPassword_DoesntSwitchItOff()
    {
        using IHost host = await BuildHostAsync();
        using HttpClient http = host.GetTestServer().CreateClient();
        (string email, Guid userId) = await SeedUserAsync(host, "owner");
        await SwitchOnAsync(host, userId);
        string resetToken;
        using (IServiceScope scope = host.Services.CreateScope())
        {
            UserManager<IdentityUser> users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
            resetToken = await users.GeneratePasswordResetTokenAsync((await users.FindByEmailAsync(email))!);
        }

        HttpResponseMessage reset = await http.PostAsJsonAsync($"{Auth}/reset-password", new ResetPasswordRequest(email, resetToken, "Password3!"));
        reset.IsSuccessStatusCode.Should().BeTrue(await reset.Content.ReadAsStringAsync());

        // Whoever can read the mailbox still needs the phone.
        JsonElement answer = await JsonOf(await http.PostAsJsonAsync($"{Auth}/login", new LoginRequest(email, "Password3!")));
        answer.EnumerateObject().Select(p => p.Name).Should().Equal("secondStep");
    }

    // ── helpers ─────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task WhereItIsRequired_AnAdminSetsItUpFirst_AndThenWorksOnTheSameDevice()
    {
        using IHost host = await BuildHostAsync(requiredForAdmins: true);
        using HttpClient http = host.GetTestServer().CreateClient();
        (string email, _) = await SeedUserAsync(host, "admin");
        AuthResponse signedIn = await SignInAsync(http, email);

        async Task<HttpStatusCode> WorkAsync(string token) =>
            (await http.SendAsync(new HttpRequestMessage(HttpMethod.Get, "/api/v1/admin-work") { Headers = { { "Authorization", $"Bearer {token}" } } })).StatusCode;
        (await WorkAsync(signedIn.AccessToken)).Should().Be(HttpStatusCode.Forbidden);
        JsonElement state = await JsonOf(await SendAsync(http, HttpMethod.Get, "two-step", signedIn.AccessToken));
        state.GetProperty("isRequired").GetBoolean().Should().BeTrue();

        string key = (await JsonOf(await SendAsync(http, HttpMethod.Post, "two-step/setup", signedIn.AccessToken, new BeginTwoStepRequest(Proof))))
            .GetProperty("key").GetString()!;
        await JsonOf(await SendAsync(http, HttpMethod.Post, "two-step/confirm", signedIn.AccessToken, new ConfirmTwoStepRequest(AppCode(key))));
        AuthResponse renewed = (await (await http.PostAsJsonAsync($"{Auth}/refresh", new RefreshTokenRequest(signedIn.RefreshToken)))
            .Content.ReadFromJsonAsync<AuthResponse>())!;

        (await WorkAsync(renewed.AccessToken)).Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ATokenFromBeforeSessions_IsRefusedForAnAdmin_OnlyWhereItIsRequired()
    {
        foreach ((bool required, string role, bool works) in new[] { (true, "admin", false), (true, "owner", true), (false, "admin", true) })
        {
            using IHost host = await BuildHostAsync(required);
            using HttpClient http = host.GetTestServer().CreateClient();
            (_, Guid userId) = await SeedUserAsync(host, role);
            string old = $"{userId}.{RefreshTokens.NewRandomPart()}";
            using (IServiceScope scope = host.Services.CreateScope())
            {
                UserManager<IdentityUser> users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
                await users.SetAuthenticationTokenAsync((await users.FindByIdAsync(userId.ToString()))!, "App", "RefreshToken", old);
            }

            (await http.PostAsJsonAsync($"{Auth}/refresh", new RefreshTokenRequest(old))).IsSuccessStatusCode.Should().Be(works, $"{role}, required: {required}");
        }
    }

    [Fact]
    public async Task TheCommandOnTheServer_SwitchesAnAdminsStepOff_AndNobodyElses()
    {
        using IHost host = await BuildHostAsync();
        using HttpClient http = host.GetTestServer().CreateClient();
        (string email, Guid adminId) = await SeedUserAsync(host, "admin");
        (_, Guid ownerId) = await SeedUserAsync(host, "owner");
        Task<int> Command(Guid userId) => TurnOffTwoStepCommandLine.RunAsync(host.Services, [TurnOffTwoStepCommandLine.Verb, userId.ToString()]);

        // Nothing is on: nothing changes, also not the session.
        AuthResponse signedIn = await SignInAsync(http, email);
        (await Command(adminId)).Should().Be(0);
        (await SendAsync(http, HttpMethod.Get, "sessions", signedIn.AccessToken)).StatusCode.Should().Be(HttpStatusCode.OK);

        string ownersKey = await SwitchOnAsync(host, ownerId);
        string key = await SwitchOnAsync(host, adminId);
        string token = (await FinishAsync(http, await TicketAsync(http, email), AppCode(key))).RefreshToken;
        (await Command(ownerId)).Should().Be(1);
        (await Command(Guid.NewGuid())).Should().Be(1);
        (await Command(adminId)).Should().Be(0);

        (await http.PostAsJsonAsync($"{Auth}/refresh", new RefreshTokenRequest(token))).IsSuccessStatusCode.Should().BeFalse();
        (await http.PostAsJsonAsync($"{Auth}/refresh", new RefreshTokenRequest(signedIn.RefreshToken))).IsSuccessStatusCode.Should().BeFalse();
        (await SignInAsync(http, email)).AccessToken.Should().NotBeEmpty();
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        (await db.TwoStepSignIns.Where(t => t.UserId == adminId || t.UserId == ownerId).Select(t => t.UserId).ToListAsync()).Should().Equal(ownerId);
        (await db.TwoStepRecoveryCodes.AnyAsync(c => c.UserId == adminId)).Should().BeFalse();
        AuditLogEntry entry = await db.AuditLogEntries.IgnoreQueryFilters()
            .SingleAsync(a => a.Action == AuditActions.TwoStepDisabledOnServer && (a.TargetId == adminId || a.TargetId == ownerId));
        (entry.TargetId, entry.ActorUserId, entry.Metadata).Should().Be((adminId, Guid.Empty, "{}"));
        _notifications.ReceivedCalls().Count(c => (string)c.GetArguments()[1]! == "Two-step sign-in was switched off").Should().Be(1);
        ownersKey.Should().NotBeEmpty();

        await FluentActions.Awaiting(() => TurnOffTwoStepCommandLine.RunAsync(host.Services, [TurnOffTwoStepCommandLine.Verb]))
            .Should().ThrowAsync<ArgumentException>();
    }

    private string AppCode(string key) => Totp.CodeAt(Base32.Read(key), Totp.StepAt(_clock.UtcNow));

    private async Task<string> SwitchOnAsync(IHost host, Guid userId)
    {
        using IServiceScope scope = host.Services.CreateScope();
        ITwoStepService twoStep = scope.ServiceProvider.GetRequiredService<ITwoStepService>();
        string key = (await twoStep.OfferKeyAsync(userId, default)).Key;
        (await twoStep.ConfirmAsync(userId, AppCode(key), default)).Should().NotBeNull();
        _clock.UtcNow += TimeSpan.FromSeconds(30);
        return key;
    }

    private static async Task<AuthResponse> SignInAsync(HttpClient http, string email)
    {
        HttpResponseMessage response = await http.PostAsJsonAsync($"{Auth}/login", new LoginRequest(email, Password));
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<AuthResponse>())!;
    }

    private static async Task<string> TicketAsync(HttpClient http, string email) =>
        (await JsonOf(await http.PostAsJsonAsync($"{Auth}/login", new LoginRequest(email, Password)))).GetProperty("secondStep").GetProperty("ticket").GetString()!;

    private static async Task<AuthResponse> FinishAsync(HttpClient http, string ticket, string code, bool isRecoveryCode = false)
    {
        HttpResponseMessage response = await http.PostAsJsonAsync($"{Auth}/second-step", new SecondStepRequest(ticket, code, isRecoveryCode));
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<AuthResponse>())!;
    }

    private static async Task<string?> CodeOfAsync(HttpClient http, string ticket, string code)
    {
        HttpResponseMessage response = await http.PostAsJsonAsync($"{Auth}/second-step", new SecondStepRequest(ticket, code));
        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        return (await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync())).RootElement.GetProperty("code").GetString();
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient http, HttpMethod method, string address, string token, object? body = null)
    {
        HttpRequestMessage request = new(method, $"{Auth}/{address}");
        request.Headers.Add("Authorization", $"Bearer {token}");
        if (body is not null) request.Content = JsonContent.Create(body, body.GetType());
        return await http.SendAsync(request);
    }

    private static async Task<JsonElement> JsonOf(HttpResponseMessage response)
    {
        string body = await response.Content.ReadAsStringAsync();
        response.IsSuccessStatusCode.Should().BeTrue(body);
        return JsonDocument.Parse(body).RootElement;
    }

    private static async Task<(string Email, Guid UserId)> SeedUserAsync(IHost host, string role, bool confirmed = true)
    {
        string email = $"second-step-{Guid.NewGuid():N}@example.com";
        using IServiceScope scope = host.Services.CreateScope();
        (bool created, Guid userId, string[] errors) = await scope.ServiceProvider.GetRequiredService<IIdentityService>()
            .CreateUserAsync(email, Password, role, null);
        created.Should().BeTrue(string.Join("; ", errors));
        if (confirmed)
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.Where(u => u.Id == userId.ToString())
                .ExecuteUpdateAsync(set => set.SetProperty(u => u.EmailConfirmed, true));
        return (email, userId);
    }

    private async Task<IHost> BuildHostAsync(bool requiredForAdmins = false)
    {
        IHost host = await new HostBuilder()
            .UseDefaultServiceProvider(options =>
            {
                options.ValidateOnBuild = false;
                options.ValidateScopes = false;
            })
            .ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:SecretKey"] = "second-step-test-signing-key-at-least-32-bytes!",
                ["Jwt:Issuer"] = "test-issuer",
                ["Jwt:Audience"] = "test-audience",
                ["Jwt:AccessTokenExpiryMinutes"] = "15",
                ["SecondStep:RequiredForAdmins"] = requiredForAdmins ? "true" : "false",
            }))
            .ConfigureWebHost(webBuilder =>
            {
                webBuilder.UseTestServer();
                webBuilder.ConfigureServices((context, services) =>
                {
                    services.AddRouting();
                    services.AddHttpContextAccessor();
                    services.AddSingleton<TimeProvider>(_clock);
                    services.AddScoped<ICurrentTenant, CurrentTenantService>();
                    services.AddScoped<ICurrentUser, CurrentUserService>();
                    services.AddSingleton<IUserAgentParser, UserAgentParserService>();
                    services.AddScoped<IRequestSessionContext, RequestSessionContext>();
                    services.AddScoped<IIdentityService, IdentityService>();
                    services.AddSingleton<IConnectionMultiplexer>(redis.Connection);
                    services.AddSingleton<ITwoStepTickets, RedisTwoStepTickets>();
                    services.AddSingleton<IAppKeyProtector, AppKeyProtector>();
                    services.Configure<SecondStepOptions>(context.Configuration.GetSection(SecondStepOptions.Section));
                    services.AddScoped<ITwoStepService, TwoStepService>();
                    services.AddSingleton<ISessionRevocationStore, InMemorySessionRevocationStore>();
                    services.AddSingleton<IEmailRenderer, EmailRenderer>();
                    services.AddSingleton(_notifications);
                    services.AddSingleton(_providers);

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
                    services.AddTransient(typeof(IPipelineBehavior<,>), typeof(AuditLogBehavior<,>));

                    services.AddApiAuthentication(context.Configuration);
                    services.AddApiAuthorization();
                    services.AddStandInsForTheRest();
                });
                webBuilder.Configure(app =>
                {
                    app.UseMiddleware<ExceptionMiddleware>();
                    app.UseRouting();
                    app.UseAuthentication();
                    app.UseMiddleware<TenantMiddleware>();
                    app.UseAuthorization();
                    app.UseEndpoints(endpoints =>
                    {
                        endpoints.MapAuthEndpoints();
                        endpoints.MapGet("/api/v1/admin-work", () => Results.Ok()).RequireAuthorization("AdminOnly");
                    });
                });
            })
            .StartAsync();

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
