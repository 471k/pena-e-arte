using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using System.Threading.RateLimiting;
using FluentAssertions;
using FluentValidation;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using Pena_e_Arte.API.Endpoints;
using Pena_e_Arte.API.Middleware;
using Pena_e_Arte.Application.Common.Behaviors;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.IntegrationTests.Infrastructure;

namespace Pena_e_Arte.IntegrationTests.Endpoints;

/// <summary>
/// POST /auth/register/studio-owner over HTTP, with the real account service and MySQL. One request's account and studio
/// go through one database context, as in the app, which is what makes the failed-save cases worth testing here.
/// </summary>
[Collection("Database")]
public class RegisterStudioOwnerEndpointTests(DatabaseFixture fixture)
{
    private const string Route = "/api/v1/auth/register/studio-owner";
    private const string Password = "Password1";

    [Fact]
    public async Task WithoutANipt_CreatesTheStudioAndItsOwner_WhoCanSignIn()
    {
        using IHost host = await StartHostAsync();
        HttpClient http = host.GetTestClient();
        string email = UniqueEmail();

        HttpResponseMessage response = await http.PostAsJsonAsync(Route, Body(email, UniqueSlug()));

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        Guid studioId = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        response.Headers.Location!.ToString().Should().Be($"/api/v1/studios/{studioId}");

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        Studio studio = await db.Studios.SingleAsync(s => s.Id == studioId);
        studio.OwnerEmail.Should().Be(email);
        studio.Nipt.Should().BeNull();
        (await db.Subscriptions.IgnoreQueryFilters().SingleAsync(s => s.StudioId == studioId))
            .Status.Should().Be(SubscriptionStatus.Trialing);
        IdentityUser owner = await db.Users.SingleAsync(u => u.Email == email);
        (await db.UserClaims.SingleAsync(c => c.UserId == owner.Id && c.ClaimType == "tenant_id"))
            .ClaimValue.Should().Be(studioId.ToString());

        (await http.PostAsJsonAsync("/api/v1/auth/login", new { email, password = Password }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task EmailWithAnAccount_IsRefusedLikeAuthRegisterRefusesIt_AndNoStudioIsMade()
    {
        using IHost host = await StartHostAsync();
        HttpClient http = host.GetTestClient();
        string email = UniqueEmail();
        string slug = UniqueSlug();
        object account = new { email, password = Password, role = "client" };
        (await http.PostAsJsonAsync("/api/v1/auth/register", account)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        HttpResponseMessage today = await http.PostAsJsonAsync("/api/v1/auth/register", account);
        HttpResponseMessage response = await http.PostAsJsonAsync(Route, Body(email, slug));

        // The whole answer, so this endpoint says nothing about an email that /auth/register doesn't already say.
        response.StatusCode.Should().Be(today.StatusCode);
        (await response.Content.ReadAsStringAsync()).Should().Be(await today.Content.ReadAsStringAsync());
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        (await db.Studios.AnyAsync(s => s.Slug == slug)).Should().BeFalse();
    }

    [Fact]
    public async Task StudioCannotBeSaved_TheNewAccountIsGone_AndTheSameFormWorksOnASecondTry()
    {
        string slug = UniqueSlug();
        string email = UniqueEmail();
        TakeSlugDuringTheSave race = new(fixture, slug);
        using IHost host = await StartHostAsync(race);
        HttpClient http = host.GetTestClient();

        HttpResponseMessage refused = await http.PostAsJsonAsync(Route, Body(email, slug));

        refused.StatusCode.Should().Be(HttpStatusCode.Conflict); // MySQL refused the row: ix_studios_slug
        race.Happened.Should().BeTrue();
        await using (AppDbContext db = fixture.CreateDbContext(Guid.Empty))
        {
            (await db.Users.AnyAsync(u => u.Email == email)).Should().BeFalse();
            (await db.Studios.AnyAsync(s => s.OwnerEmail == email)).Should().BeFalse();
        }

        HttpResponseMessage second = await http.PostAsJsonAsync(Route, Body(email, slug));

        second.StatusCode.Should().Be(HttpStatusCode.Created);
        (await second.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("slug").GetString().Should().Be($"{slug}-2");
    }

    [Fact]
    public async Task TwoSignUpsWithOneEmailAtOnce_MakeOneStudio()
    {
        using IHost host = await StartHostAsync();
        HttpClient http = host.GetTestClient();
        string email = UniqueEmail();

        HttpResponseMessage[] answers = await Task.WhenAll(
            http.PostAsJsonAsync(Route, Body(email, UniqueSlug())),
            http.PostAsJsonAsync(Route, Body(email, UniqueSlug())));

        answers.Count(a => a.StatusCode == HttpStatusCode.Created).Should().Be(1);
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        (await db.Studios.CountAsync(s => s.OwnerEmail == email)).Should().Be(1);
        (await db.Users.CountAsync(u => u.Email == email)).Should().Be(1);
    }

    // SIGNUP-CLEANUP (21 Dec 2026): the account half of the old two-call sign-up is gone; clients still sign up here.
    [Fact]
    public async Task OwnerRoleOnTheClientRoutes_Is422_AndNoAccountIsMade_ClientsStillSignUp()
    {
        using IHost host = await StartHostAsync();
        HttpClient http = host.GetTestClient();
        string email = UniqueEmail();

        HttpResponseMessage owner = await http.PostAsJsonAsync(
            "/api/v1/auth/register", new { email, password = Password, role = "owner", studioId = Guid.NewGuid() });
        HttpResponseMessage oauthOwner = await http.PostAsJsonAsync(
            "/api/v1/auth/oauth/register", new { provider = "google", idToken = "token", role = "owner", studioId = Guid.NewGuid() });

        owner.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await owner.Content.ReadAsStringAsync()).Should().Contain("Studio owners sign up at /register.");
        oauthOwner.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        await using (AppDbContext db = fixture.CreateDbContext(Guid.Empty))
            (await db.Users.AnyAsync(u => u.Email == email)).Should().BeFalse();

        (await http.PostAsJsonAsync("/api/v1/auth/register", new { email, password = Password, role = "client" }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task NoStudioInTheBody_IsAValidationError()
    {
        using IHost host = await StartHostAsync();

        HttpResponseMessage response = await host.GetTestClient().PostAsJsonAsync(Route, new { password = Password });

        response.StatusCode.Should().BeOneOf(HttpStatusCode.UnprocessableEntity, HttpStatusCode.BadRequest);
    }

    // No "nipt" at all, as the sign-up page sends it when the field is left empty.
    private static object Body(string email, string slug) => new
    {
        studio = new
        {
            name = "Endpoint Studio",
            slug,
            city = "Tirana",
            latitude = 41.33,
            longitude = 19.82,
            ownerEmail = email,
            addressLine1 = "Test Street 1",
            countryCode = "AL",
            currency = "ALL",
        },
        password = Password,
    };

    private static string UniqueEmail() => $"owner-{Guid.NewGuid():N}@example.com";

    private static string UniqueSlug() => ("s-" + Guid.NewGuid().ToString("N"))[..20];

    /// <summary>
    /// The race the unique index is for: another studio takes the slug after this sign-up found it free and before its
    /// save reaches the database. Once.
    /// </summary>
    private sealed class TakeSlugDuringTheSave(DatabaseFixture fixture, string slug) : SaveChangesInterceptor
    {
        public bool Happened { get; private set; }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            bool savingTheStudio = eventData.Context!.ChangeTracker.Entries<Studio>()
                .Any(e => e.State == EntityState.Added && e.Entity.Slug == slug);
            if (savingTheStudio && !Happened)
            {
                Happened = true;
                await using AppDbContext other = fixture.CreateDbContext(Guid.Empty);
                other.Studios.Add(new Studio
                {
                    Name = "Faster Studio",
                    Slug = slug,
                    City = "Tirana",
                    OwnerEmail = UniqueEmail(),
                    CountryCode = "AL",
                    Currency = "ALL",
                    IsActive = true,
                });
                await other.SaveChangesAsync(cancellationToken);
            }
            return result;
        }
    }

    private async Task<IHost> StartHostAsync(params IInterceptor[] interceptors)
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
                ["Jwt:SecretKey"] = "studio-owner-endpoint-test-signing-key-32b!",
                ["Jwt:Issuer"] = "test-issuer",
                ["Jwt:Audience"] = "test-audience",
                ["Jwt:AccessTokenExpiryMinutes"] = "15",
            }))
            .ConfigureWebHost(webBuilder =>
            {
                webBuilder.UseTestServer();
                webBuilder.ConfigureServices(services =>
                {
                    services.AddRouting();
                    services.AddHttpContextAccessor();
                    services.AddScoped<ICurrentTenant, CurrentTenantService>();
                    services.AddScoped<ICurrentUser, CurrentUserService>();
                    services.AddSingleton<IRequestSessionContext>(new FakeRequestSession());
                    services.AddScoped<IIdentityService, IdentityService>();
                    services.AddFreePace();
                    services.AddSingleton(TimeProvider.System);
                    services.AddSingleton(Substitute.For<IJobScheduler>());
                    services.AddSingleton(Substitute.For<ISessionRevocationStore>());
                    services.AddSingleton(Substitute.For<IOAuthTokenValidator>());
                    services.AddSingleton(Substitute.For<IEmailRenderer>());
                    services.AddSingleton(Substitute.For<INotificationService>());
                    services.AddSingleton(Substitute.For<IRealtimeNotifier>());
                    services.AddSingleton(Substitute.For<IAppSettings>());
                    services.AddScoped<Pena_e_Arte.Application.Common.ClientRecordLinker>();

                    services.AddDbContext<AppDbContext>(options =>
                        options.UseTestMySql(fixture.ConnectionString).AddInterceptors(interceptors));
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
                });
                webBuilder.Configure(app =>
                {
                    app.UseMiddleware<ExceptionMiddleware>();
                    app.UseRouting();
                    app.UseRateLimiter();
                    app.UseEndpoints(endpoints => endpoints.MapAuthEndpoints());
                });
            })
            .StartAsync();

        using IServiceScope scope = host.Services.CreateScope();
        RoleManager<IdentityRole> roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (string role in new[] { "client", "owner", "admin" })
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
