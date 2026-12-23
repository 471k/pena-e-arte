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
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.API.Endpoints;
using Pena_e_Arte.API.Extensions;
using Pena_e_Arte.API.Middleware;
using Pena_e_Arte.Application.Common.Behaviors;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.IntegrationTests.Infrastructure;

namespace Pena_e_Arte.IntegrationTests.Endpoints;

/// <summary>
/// ACCOUNT-PAGES step 2 (23 Dec 2026): a client signs up with Google, over HTTP, with the real account service, the real
/// JWT setup and MySQL. Only Google's own check of the token is a stand-in.
/// </summary>
[Collection("Database")]
public class OAuthClientSignUpEndpointTests(DatabaseFixture fixture)
{
    private const string RegisterRoute = "/api/v1/auth/oauth/register";
    private const string LoginRoute = "/api/v1/auth/oauth/login";
    private const string Token = "a-google-id-token";

    private readonly IOAuthTokenValidator _google = Substitute.For<IOAuthTokenValidator>();

    [Fact]
    public async Task WithoutAStudio_TheAccountHasNone_SignsIn_AndPicksOneLater()
    {
        string email = GoogleSays(verified: true);
        Studio studio = await SeedStudioAsync();
        using IHost host = await StartHostAsync();
        HttpClient http = host.GetTestClient();

        HttpResponseMessage response = await http.PostAsJsonAsync(RegisterRoute, new { provider = "google", idToken = Token, role = "client" });

        response.StatusCode.Should().Be(HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync());
        await using (AppDbContext db = fixture.CreateDbContext(Guid.Empty))
        {
            IdentityUser user = await db.Users.SingleAsync(u => u.Email == email);
            user.EmailConfirmed.Should().BeTrue();
            user.PasswordHash.Should().BeNull();
            (await db.UserClaims.AnyAsync(c => c.UserId == user.Id && c.ClaimType == "tenant_id")).Should().BeFalse();
            (await db.UserTokens.AnyAsync(t => t.UserId == user.Id && t.Name == "ActiveTenantId")).Should().BeFalse();
            (await db.Clients.IgnoreQueryFilters().AnyAsync(c => c.Email == email)).Should().BeFalse();
        }

        // The same token again: it lasts an hour and isn't single use.
        AuthResponse signedIn = await SignInAsync(http);
        HttpRequestMessage pick = new(HttpMethod.Post, "/api/v1/auth/switch-studio") { Content = JsonContent.Create(new SwitchStudioRequest(studio.Id)) };
        pick.Headers.Add("Authorization", $"Bearer {signedIn.AccessToken}");
        HttpResponseMessage picked = await http.SendAsync(pick);

        picked.StatusCode.Should().Be(HttpStatusCode.OK, await picked.Content.ReadAsStringAsync());
        (await picked.Content.ReadFromJsonAsync<SwitchStudioResponse>())!.IsNewMembership.Should().BeTrue();
        await using AppDbContext after = fixture.CreateDbContext(studio.Id);
        (await after.Clients.SingleAsync(c => c.Email == email)).UserId.Should().NotBeNull();
    }

    [Fact]
    public async Task WithAStudio_TheRecordTheStudioAlreadyHadIsLinked()
    {
        string email = GoogleSays(verified: true);
        Studio studio = await SeedStudioAsync(email);
        using IHost host = await StartHostAsync();
        HttpClient http = host.GetTestClient();

        HttpResponseMessage response = await http.PostAsJsonAsync(
            RegisterRoute, new { provider = "google", idToken = Token, role = "client", studioId = studio.Id });

        response.StatusCode.Should().Be(HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync());
        await using AppDbContext db = fixture.CreateDbContext(studio.Id);
        IdentityUser user = await db.Users.SingleAsync(u => u.Email == email);
        (await db.Clients.SingleAsync(c => c.Email == email)).UserId.Should().Be(Guid.Parse(user.Id));
        (await db.UserClaims.SingleAsync(c => c.UserId == user.Id && c.ClaimType == "tenant_id")).ClaimValue.Should().Be(studio.Id.ToString());
        await SignInAsync(http);
    }

    // Only another studio knows this email, so a lookup that forgot the studio would link that one.
    [Fact]
    public async Task WithAStudioThatDoesNotKnowThem_TheyGetARecordThere_AndTheOtherStudiosStaysItsOwn()
    {
        string email = GoogleSays(verified: true);
        Studio studio = await SeedStudioAsync();
        Studio other = await SeedStudioAsync(email);
        using IHost host = await StartHostAsync();

        HttpResponseMessage response = await host.GetTestClient().PostAsJsonAsync(
            RegisterRoute, new { provider = "google", idToken = Token, role = "client", studioId = studio.Id });

        response.StatusCode.Should().Be(HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync());
        await using AppDbContext elsewhere = fixture.CreateDbContext(other.Id);
        (await elsewhere.Clients.SingleAsync(c => c.Email == email)).UserId.Should().BeNull();
        await using AppDbContext db = fixture.CreateDbContext(studio.Id);
        Client created = await db.Clients.SingleAsync(c => c.Email == email);
        created.UserId.Should().NotBeNull();
        created.FirstName.Should().Be("Ana");
    }

    [Fact]
    public async Task TheSameEmailTwice_IsOneAccount_ThatStillSignsIn()
    {
        string email = GoogleSays(verified: true);
        using IHost host = await StartHostAsync();
        HttpClient http = host.GetTestClient();
        object body = new { provider = "google", idToken = Token, role = "client" };
        (await http.PostAsJsonAsync(RegisterRoute, body)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        HttpResponseMessage second = await http.PostAsJsonAsync(RegisterRoute, body);

        second.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        // The page reads these words: after them it signs in instead (useClientOAuth.ts, isEmailTaken).
        (await second.Content.ReadAsStringAsync()).Should().Contain("is already taken");
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        (await db.Users.CountAsync(u => u.Email == email)).Should().Be(1);
        await SignInAsync(http);
    }

    [Fact]
    public async Task AnEmailGoogleHasNotConfirmed_GetsNoAccount()
    {
        string email = GoogleSays(verified: false);
        using IHost host = await StartHostAsync();

        HttpResponseMessage response = await host.GetTestClient().PostAsJsonAsync(
            RegisterRoute, new { provider = "google", idToken = Token, role = "client" });

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        MessageOf(await response.Content.ReadAsStringAsync()).Should()
            .Be("Google hasn't confirmed this email address. Create your account with a password instead.");
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        (await db.Users.AnyAsync(u => u.Email == email)).Should().BeFalse();
    }

    [Fact]
    public async Task AnExpiredToken_IsASentence_NotAServerFault()
    {
        _google.ValidateGoogleTokenAsync(Token, Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("Invalid Google ID token."));
        using IHost host = await StartHostAsync();

        HttpResponseMessage response = await host.GetTestClient().PostAsJsonAsync(
            RegisterRoute, new { provider = "google", idToken = Token, role = "client" });

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        MessageOf(await response.Content.ReadAsStringAsync()).Should()
            .Be("Your Google sign-in has expired or isn't valid. Use the Google button again.");
    }

    [Theory]
    [InlineData("""{"provider":"google","idToken":"a-google-id-token","role":"owner"}""")]
    [InlineData("""{"provider":"google","idToken":"a-google-id-token","role":"admin"}""")]
    [InlineData("""{"provider":"google","idToken":"a-google-id-token","role":"client","studioId":"00000000-0000-0000-0000-000000000000"}""")]
    [InlineData("{}")]
    public async Task AnyOtherRole_AnEmptyStudio_OrNothingAtAll_IsAValidationError(string json)
    {
        string email = GoogleSays(verified: true);
        using IHost host = await StartHostAsync();

        HttpResponseMessage response = await host.GetTestClient().PostAsync(
            RegisterRoute, new StringContent(json, System.Text.Encoding.UTF8, "application/json"));

        response.StatusCode.Should().BeOneOf(HttpStatusCode.UnprocessableEntity, HttpStatusCode.BadRequest);
        await _google.DidNotReceiveWithAnyArgs().ValidateGoogleTokenAsync(default!, default);
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        (await db.Users.AnyAsync(u => u.Email == email)).Should().BeFalse();
    }

    /// <summary>Google vouches for the token and names a new email.</summary>
    private string GoogleSays(bool verified)
    {
        string email = $"google-{Guid.NewGuid():N}@example.com";
        _google.ValidateGoogleTokenAsync(Token, Arg.Any<CancellationToken>())
            .Returns(new OAuthUserInfo(email, "google-sub", "Ana", verified));
        return email;
    }

    private static string? MessageOf(string json) =>
        System.Text.Json.JsonDocument.Parse(json).RootElement.GetProperty("message").GetString();

    private static async Task<AuthResponse> SignInAsync(HttpClient http)
    {
        HttpResponseMessage response = await http.PostAsJsonAsync(LoginRoute, new { provider = "google", idToken = Token });
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<AuthResponse>())!;
    }

    /// <summary>A studio, with a client record of its own for <paramref name="clientEmail"/> when one is given.</summary>
    private async Task<Studio> SeedStudioAsync(string? clientEmail = null)
    {
        Studio studio = new()
        {
            Name = "Google Studio",
            Slug = ("g-" + Guid.NewGuid().ToString("N"))[..20],
            City = "Tirana",
            OwnerEmail = $"owner-{Guid.NewGuid():N}@example.com",
            CountryCode = "AL",
            Currency = "ALL",
            IsActive = true,
        };
        await using AppDbContext db = fixture.CreateDbContext(studio.Id);
        db.Studios.Add(studio);
        if (clientEmail is not null)
            db.Clients.Add(new Client { StudioId = studio.Id, FirstName = "Walk", LastName = "In", Email = clientEmail });
        await db.SaveChangesAsync();
        return studio;
    }

    private async Task<IHost> StartHostAsync()
    {
        IHost host = await new HostBuilder()
            .UseDefaultServiceProvider(options =>
            {
                // MediatR registers every handler; only the ones these tests send get their services below.
                options.ValidateOnBuild = false;
                options.ValidateScopes = false;
            })
            .ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:SecretKey"] = "oauth-client-endpoint-test-signing-key-32b!",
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
                    services.AddSingleton(TimeProvider.System);
                    services.AddSingleton(_google);
                    services.AddSingleton(Substitute.For<IUserAgentParser>());
                    services.AddSingleton(Substitute.For<ISubscriptionAccessService>());
                    services.AddSingleton(Substitute.For<IJobScheduler>());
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

                    // The real "auth" policy needs Redis; AuthEndpointsRateLimitingTests checks the route carries it.
                    services.AddRateLimiter(o => o.AddPolicy("auth", _ => RateLimitPartition.GetNoLimiter("test")));
                    // The app's own JWT bearer setup: a client without a studio has no tenant claim, and must still get in.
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
                    app.UseRateLimiter();
                    app.UseAuthorization();
                    app.UseEndpoints(endpoints => endpoints.MapAuthEndpoints());
                });
            })
            .StartAsync();

        using IServiceScope scope = host.Services.CreateScope();
        RoleManager<IdentityRole> roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        // Another test class may create the same role at the same moment: a lost race is fine.
        if (!await roles.RoleExistsAsync("client"))
        {
            try { await roles.CreateAsync(new IdentityRole("client")); }
            catch (DbUpdateException) { }
        }
        return host;
    }
}
