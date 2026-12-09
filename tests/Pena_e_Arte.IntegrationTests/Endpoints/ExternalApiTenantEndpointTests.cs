using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Threading.RateLimiting;
using FluentAssertions;
using FluentValidation;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using Pena_e_Arte.API.Authentication;
using Pena_e_Arte.API.Endpoints;
using Pena_e_Arte.API.Extensions;
using Pena_e_Arte.API.Middleware;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Common.Behaviors;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses.ExternalApi;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.IntegrationTests.Infrastructure;

namespace Pena_e_Arte.IntegrationTests.Endpoints;

// EXT1 (9 Dec 2026): an API key call through the real authentication registration (AddApiAuthentication: JWT as the
// default scheme, the ApiKey scheme beside it), the real TenantMiddleware with the real SubscriptionAccessService, the
// real "ExternalApiAccess" policy and real MySQL with the real tenant query filters. Before the fix, the API key
// principal only existed from the authorization step on, so TenantMiddleware never saw a tenant_id for it: every list
// was empty, the suspension and subscription checks never ran, and a JWT sent next to the key set the tenant instead.
[Collection("Database")]
public class ExternalApiTenantEndpointTests(DatabaseFixture fixture)
{
    private const string SigningKey = "external-api-tenant-endpoint-test-signing-key-32b!";
    private const string Issuer = "ext1-iss";
    private const string Audience = "ext1-aud";
    private const string AppointmentsUrl = "/api/v1/external/appointments";
    private const string ClientsUrl = "/api/v1/external/clients";

    // A JWT-only probe endpoint in the same host, so a suspended studio's key and the same studio's owner can be
    // compared on one pipeline.
    private const string JwtProbeUrl = "/api/v1/ext1-probe";

    [Fact]
    public async Task KeyOfALiveStudio_ListsItsOwnAppointments_AndNeverAnotherStudios()
    {
        Seeded a = await SeedStudioAsync();
        Seeded b = await SeedStudioAsync();
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await client.SendAsync(WithKey(AppointmentsUrl, a.RawKey));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        List<ExternalAppointmentResponse>? body =
            await response.Content.ReadFromJsonAsync<List<ExternalAppointmentResponse>>();
        body.Should().NotBeNull();
        body!.Select(x => x.Id).Should().Equal(a.AppointmentId);
        body.Select(x => x.Id).Should().NotContain(b.AppointmentId);
    }

    [Fact]
    public async Task KeyOfALiveStudio_ListsItsOwnClients_AndNeverAnotherStudios()
    {
        Seeded a = await SeedStudioAsync();
        Seeded b = await SeedStudioAsync();
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await client.SendAsync(WithKey(ClientsUrl, b.RawKey));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        List<ExternalClientResponse>? body = await response.Content.ReadFromJsonAsync<List<ExternalClientResponse>>();
        body.Should().NotBeNull();
        body!.Select(x => x.Id).Should().Equal(b.ClientId);
        body.Select(x => x.Id).Should().NotContain(a.ClientId);
    }

    // A JWT carrying studio A's tenant_id sent next to studio B's key: the key decides the studio, never the JWT.
    [Fact]
    public async Task KeyOfStudioB_WithAJwtOfStudioA_ListsOnlyStudioBsData()
    {
        Seeded a = await SeedStudioAsync();
        Seeded b = await SeedStudioAsync();
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        foreach (string role in new[] { "client", "owner" })
        {
            HttpRequestMessage appointments = WithKey(AppointmentsUrl, b.RawKey);
            appointments.Headers.Add("Authorization", $"Bearer {BuildToken(role, a.StudioId)}");
            HttpResponseMessage appointmentsResponse = await client.SendAsync(appointments);

            appointmentsResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            List<ExternalAppointmentResponse>? appointmentList =
                await appointmentsResponse.Content.ReadFromJsonAsync<List<ExternalAppointmentResponse>>();
            appointmentList!.Select(x => x.Id).Should().Equal(b.AppointmentId);

            HttpRequestMessage clients = WithKey(ClientsUrl, b.RawKey);
            clients.Headers.Add("Authorization", $"Bearer {BuildToken(role, a.StudioId)}");
            HttpResponseMessage clientsResponse = await client.SendAsync(clients);

            clientsResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            List<ExternalClientResponse>? clientList =
                await clientsResponse.Content.ReadFromJsonAsync<List<ExternalClientResponse>>();
            clientList!.Select(x => x.Id).Should().Equal(b.ClientId);
        }
    }

    [Fact]
    public async Task KeyOfASuspendedStudio_IsRefused_ExactlyAsTheStudiosOwnerIs()
    {
        Seeded suspended = await SeedStudioAsync(studioIsActive: false);
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        HttpResponseMessage keyResponse = await client.SendAsync(WithKey(AppointmentsUrl, suspended.RawKey));
        HttpResponseMessage ownerResponse =
            await client.SendAsync(WithBearer(JwtProbeUrl, BuildToken("owner", suspended.StudioId)));

        ownerResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        keyResponse.StatusCode.Should().Be(ownerResponse.StatusCode);
        (await CodeOf(keyResponse)).Should().Be("STUDIO_SUSPENDED");
        (await CodeOf(keyResponse)).Should().Be(await CodeOf(ownerResponse));
    }

    [Fact]
    public async Task KeyOfAStudioWithAnEndedSubscription_Is402_ExactlyAsTheStudiosOwnerIs()
    {
        Seeded ended = await SeedStudioAsync(status: SubscriptionStatus.Cancelled);
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        HttpResponseMessage keyResponse = await client.SendAsync(WithKey(AppointmentsUrl, ended.RawKey));
        HttpResponseMessage ownerResponse =
            await client.SendAsync(WithBearer(JwtProbeUrl, BuildToken("owner", ended.StudioId)));

        ownerResponse.StatusCode.Should().Be(HttpStatusCode.PaymentRequired);
        keyResponse.StatusCode.Should().Be(HttpStatusCode.PaymentRequired);
        (await keyResponse.Content.ReadAsStringAsync()).Should().Be(await ownerResponse.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task NoKey_Is401()
    {
        await SeedStudioAsync();
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        (await client.GetAsync(AppointmentsUrl)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("not-a-real-key")]
    [InlineData(" ")]
    public async Task AnUnknownOrBlankKey_Is401(string rawKey)
    {
        await SeedStudioAsync();
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        (await client.SendAsync(WithKey(AppointmentsUrl, rawKey))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ARevokedKey_Is401()
    {
        Seeded a = await SeedStudioAsync();
        await using (AppDbContext db = fixture.CreateDbContext(a.StudioId))
        {
            StudioApiKey key = await db.StudioApiKeys.SingleAsync();
            key.RevokedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        (await client.SendAsync(WithKey(AppointmentsUrl, a.RawKey))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // Unchanged: a JWT alone (any role, even the studio's owner) never opens the external API.
    [Fact]
    public async Task AJwtWithoutAKey_IsStill401()
    {
        Seeded a = await SeedStudioAsync();
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        HttpResponseMessage response =
            await client.SendAsync(WithBearer(AppointmentsUrl, BuildToken("owner", a.StudioId)));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // Unchanged: the JWT path of every other endpoint, including when an X-Api-Key header is sent along.
    [Fact]
    public async Task JwtEndpoints_StillUseTheJwt_AndIgnoreAnApiKeyHeader()
    {
        Seeded a = await SeedStudioAsync();
        Seeded b = await SeedStudioAsync();
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        HttpResponseMessage withJwt = await client.SendAsync(WithBearer(JwtProbeUrl, BuildToken("owner", a.StudioId)));
        withJwt.StatusCode.Should().Be(HttpStatusCode.OK);
        (await withJwt.Content.ReadAsStringAsync()).Should().Contain(a.StudioId.ToString());

        HttpRequestMessage both = WithBearer(JwtProbeUrl, BuildToken("owner", a.StudioId));
        both.Headers.Add(ApiKeyAuthenticationSchemeOptions.HeaderName, b.RawKey);
        HttpResponseMessage bothResponse = await client.SendAsync(both);
        bothResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        (await bothResponse.Content.ReadAsStringAsync()).Should().Contain(a.StudioId.ToString());

        HttpResponseMessage keyOnly = await client.SendAsync(WithKey(JwtProbeUrl, b.RawKey));
        keyOnly.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // The "external-api" limiter partitions by the caller's NameIdentifier, which for a key is the key's id. It runs
    // before authorization, so it only sees the key once the key is authenticated ahead of it: before the fix every
    // key shared one "unknown" bucket.
    [Fact]
    public async Task TheRateLimiter_GivesEachKeyItsOwnBucket()
    {
        Seeded a = await SeedStudioAsync();
        Seeded b = await SeedStudioAsync();
        using IHost host = await BuildHost(externalApiPermitLimit: 1);
        using HttpClient client = host.GetTestServer().CreateClient();

        (await client.SendAsync(WithKey(AppointmentsUrl, a.RawKey))).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.SendAsync(WithKey(AppointmentsUrl, b.RawKey))).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.SendAsync(WithKey(AppointmentsUrl, a.RawKey))).StatusCode
            .Should().Be(HttpStatusCode.TooManyRequests);
    }

    private sealed record Seeded(Guid StudioId, string RawKey, Guid AppointmentId, Guid ClientId);

    private async Task<Seeded> SeedStudioAsync(
        bool studioIsActive = true, SubscriptionStatus status = SubscriptionStatus.Active)
    {
        Guid studioId = Guid.NewGuid();
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        Plan plan = new() { Name = $"Plan-{Guid.NewGuid():N}", AllowApiAccess = true };
        db.Plans.Add(plan);
        db.Studios.Add(new Studio
        {
            Id = studioId,
            Name = "Ext1 Studio",
            Slug = $"ext1-{Guid.NewGuid():N}",
            City = "Tirana",
            IsActive = studioIsActive,
        });
        db.Subscriptions.Add(new Subscription
        {
            StudioId = studioId,
            PlanId = plan.Id,
            Status = status,
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(30),
        });
        (string rawKey, string keyPrefix, string keyHash) = ApiKeyHasher.GenerateNew();
        db.StudioApiKeys.Add(new StudioApiKey { StudioId = studioId, KeyHash = keyHash, KeyPrefix = keyPrefix });

        Client client = new()
        {
            StudioId = studioId,
            FirstName = "Ext",
            LastName = "Client",
            Email = $"{Guid.NewGuid():N}@test.com",
        };
        Artist artist = new()
        {
            StudioId = studioId,
            FirstName = "Ext",
            LastName = "Artist",
            Email = $"{Guid.NewGuid():N}@test.com",
        };
        db.Clients.Add(client);
        db.Artists.Add(artist);
        await db.SaveChangesAsync();

        Appointment appointment = new()
        {
            StudioId = studioId,
            ArtistId = artist.Id,
            ClientId = client.Id,
            Date = DateTime.UtcNow.AddDays(3),
            EndDate = DateTime.UtcNow.AddDays(3).AddHours(1),
            DurationMinutes = 60,
            Status = AppointmentStatus.Confirmed,
            DepositStatus = DepositStatus.Pending,
        };
        db.Appointments.Add(appointment);
        await db.SaveChangesAsync();

        return new Seeded(studioId, rawKey, appointment.Id, client.Id);
    }

    private static HttpRequestMessage WithKey(string url, string rawKey)
    {
        HttpRequestMessage request = new(HttpMethod.Get, url);
        request.Headers.Add(ApiKeyAuthenticationSchemeOptions.HeaderName, rawKey);
        return request;
    }

    private static HttpRequestMessage WithBearer(string url, string token)
    {
        HttpRequestMessage request = new(HttpMethod.Get, url);
        request.Headers.Add("Authorization", $"Bearer {token}");
        return request;
    }

    private static async Task<string?> CodeOf(HttpResponseMessage response)
    {
        using JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.TryGetProperty("code", out JsonElement code) ? code.GetString() : null;
    }

    private static string BuildToken(string role, Guid studioId) =>
        new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: Issuer,
            audience: Audience,
            claims:
            [
                new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
                new Claim(ClaimTypes.Role, role),
                new Claim("tenant_id", studioId.ToString()),
            ],
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey)), SecurityAlgorithms.HmacSha256)));

    private async Task<IHost> BuildHost(int? externalApiPermitLimit = null)
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:SecretKey"] = SigningKey,
                ["Jwt:Issuer"] = Issuer,
                ["Jwt:Audience"] = Audience,
            })
            .Build();

        IHostBuilder builder = new HostBuilder()
            .UseDefaultServiceProvider(options =>
            {
                options.ValidateOnBuild = false;
                options.ValidateScopes = false;
            })
            .ConfigureWebHost(webBuilder =>
            {
                webBuilder.UseTestServer();
                webBuilder.ConfigureServices(services =>
                {
                    services.AddLogging();
                    services.AddRouting();
                    services.AddHttpContextAccessor();
                    services.AddDistributedMemoryCache();
                    services.AddScoped<ICurrentTenant, CurrentTenantService>();
                    services.AddScoped<ICurrentUser, CurrentUserService>();
                    services.AddSingleton(TimeProvider.System);

                    services.AddScoped<AppDbContext>(sp =>
                        fixture.CreateDbContext((CurrentTenantService)sp.GetRequiredService<ICurrentTenant>()));
                    services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());
                    services.AddScoped<ISubscriptionAccessService, SubscriptionAccessService>();

                    Assembly applicationAssembly = typeof(ValidationBehavior<,>).Assembly;
                    services.AddMediatR(cfg => cfg.RegisterServicesFromAssembly(applicationAssembly));
                    services.AddValidatorsFromAssembly(applicationAssembly);
                    services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));

                    // The real registration Program.cs uses: JWT default, ApiKey scheme beside it.
                    services.AddApiAuthentication(configuration);
                    services.AddApiAuthorization();

                    // Same partition rule as RateLimitingExtensions.AuthenticatedPartitionKey, kept in memory here.
                    services.AddRateLimiter(o =>
                    {
                        o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
                        o.AddPolicy("external-api", ctx =>
                        {
                            string partition = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "unknown";
                            return externalApiPermitLimit is int limit
                                ? RateLimitPartition.GetFixedWindowLimiter(partition, _ => new FixedWindowRateLimiterOptions
                                {
                                    PermitLimit = limit,
                                    Window = TimeSpan.FromMinutes(5),
                                    QueueLimit = 0,
                                })
                                : RateLimitPartition.GetNoLimiter(partition);
                        });
                    });
                });
                webBuilder.Configure(app =>
                {
                    // Program.cs order: exceptions, routing, authentication, rate limiter, tenant, authorization.
                    app.UseMiddleware<ExceptionMiddleware>();
                    app.UseRouting();
                    app.UseApiAuthentication();
                    app.UseRateLimiter();
                    app.UseMiddleware<TenantMiddleware>();
                    app.UseAuthorization();
                    app.UseEndpoints(endpoints =>
                    {
                        endpoints.MapExternalApiEndpoints();
                        endpoints.MapGet(JwtProbeUrl, (ICurrentTenant tenant) => Results.Ok(new { studioId = tenant.StudioId }))
                            .RequireAuthorization("OwnerOnly");
                    });
                });
            });

        return await builder.StartAsync();
    }
}
