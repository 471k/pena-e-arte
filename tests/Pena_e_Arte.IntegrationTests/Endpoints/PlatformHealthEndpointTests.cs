using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;
using FluentAssertions;
using FluentValidation;
using MediatR;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using NSubstitute;
using Pena_e_Arte.API.Endpoints;
using Pena_e_Arte.API.Extensions;
using Pena_e_Arte.API.Middleware;
using Pena_e_Arte.Application.Common.Behaviors;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Platform.Health;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.IntegrationTests.Infrastructure;

namespace Pena_e_Arte.IntegrationTests.Endpoints;

/// <summary>
/// PB5: <c>GET /api/v1/platform/health</c> through the real pipeline (JWT, the AdminOnly policy, MediatR and the
/// validator, real MySQL). Only an admin reads it, and the payload carries counts, never personal data: the seeded rows
/// hold an email address and a studio name in every free-text column the handler's tables have, and neither may reach
/// the response.
/// </summary>
[Collection("Database")]
public class PlatformHealthEndpointTests(DatabaseFixture fixture)
{
    private const string SigningKeyValue = "platform-health-endpoint-test-signing-key-32b!";
    private const string Path = "/api/v1/platform/health";

    [Fact]
    public async Task WithoutAToken_Returns401()
    {
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await client.GetAsync(Path);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("owner")]
    [InlineData("artist")]
    [InlineData("client")]
    public async Task NonAdmin_Returns403(string role)
    {
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await client.SendAsync(Get(BuildToken(role, Guid.NewGuid())));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Admin_GetsSixSections_AndNoPersonalDataOrStudioNames()
    {
        string studioName = $"Health Secret Studio {Guid.NewGuid():N}"[..40];
        await SeedRowsWithPersonalDataAsync(studioName);
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await client.SendAsync(Get(BuildToken("admin", tenantId: null)));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        string raw = await response.Content.ReadAsStringAsync();
        raw.Should().NotContain("@", "no email address may reach the health payload");
        raw.Should().NotContain(studioName);
        raw.Should().NotContain("Health Secret");

        PlatformHealthResponse? body = await response.Content.ReadFromJsonAsync<PlatformHealthResponse>();
        body!.Sections.Select(s => s.Key).Should().Equal("core", "jobs", "subscriptions", "deposits", "webhooks", "messages");
        body.Sections.Should().OnlyContain(s => s.State == "ok" || s.State == "warn" || s.State == "fail");
        body.Sections.Single(s => s.Key == "webhooks").Figures.Single(f => f.Label == "Failed deliveries (24 h)").Count
            .Should().BeGreaterThan(0);
        body.RecentJobFailures.Should().ContainSingle().Which.ExceptionType.Should().Be("MySqlException");
        body.RecurringJobs.Should().ContainSingle(j => j.Id == "pok-subscription-reconciliation");
    }

    private async Task SeedRowsWithPersonalDataAsync(string studioName)
    {
        Guid studioId = Guid.NewGuid();
        await using AppDbContext ctx = fixture.CreateDbContext(studioId);
        ctx.Studios.Add(new Studio
        {
            Id = studioId,
            Name = studioName,
            Slug = studioId.ToString("N")[..10],
            CountryCode = "AL",
            Currency = "EUR",
            PokMerchantId = "merchant-health-test",
        });
        Client client = new() { StudioId = studioId, FirstName = "Health", LastName = "Secret", Email = $"{Guid.NewGuid():N}@client.test" };
        Artist artist = new() { StudioId = studioId, FirstName = "Health", LastName = "Secret", Email = $"{Guid.NewGuid():N}@artist.test" };
        ctx.Clients.Add(client);
        ctx.Artists.Add(artist);
        await ctx.SaveChangesAsync();

        DateTime start = DateTime.UtcNow.AddDays(3);
        Appointment appointment = new()
        {
            StudioId = studioId,
            ArtistId = artist.Id,
            ClientId = client.Id,
            Date = start,
            EndDate = start.AddHours(1),
            DurationMinutes = 60,
            Status = AppointmentStatus.Confirmed,
            DepositStatus = DepositStatus.Paid,
            DepositAmount = 30m,
        };
        ctx.Appointments.Add(appointment);
        await ctx.SaveChangesAsync();

        ctx.Payments.Add(new Payment
        {
            StudioId = studioId,
            AppointmentId = appointment.Id,
            ClientId = client.Id,
            Amount = 30m,
            Currency = "EUR",
            Status = PaymentStatus.Paid,
            Method = ClientPaymentMethod.Card,
            PaidAt = DateTime.UtcNow,
            CashNote = "secret@payment.test",
        });
        ctx.NotificationLogs.Add(new NotificationLog
        {
            StudioId = studioId,
            Channel = NotificationChannel.Email,
            Subject = $"Hi secret@mail.test from {studioName}",
            Body = "secret@mail.test",
            IsSuccess = false,
        });
        WebhookEndpoint endpoint = new() { StudioId = studioId, Url = "https://hooks.example.test/secret@hook", EncryptedSecret = "s" };
        ctx.WebhookEndpoints.Add(endpoint);
        await ctx.SaveChangesAsync();
        ctx.WebhookDeliveries.Add(new WebhookDelivery
        {
            StudioId = studioId,
            WebhookEndpointId = endpoint.Id,
            EventType = "appointment.created",
            ResourceId = appointment.Id,
            Succeeded = false,
            ResponseStatusCode = 500,
            ErrorMessage = $"secret@webhook.test {studioName}",
            AttemptedAt = DateTime.UtcNow,
        });
        ctx.PokSubscriptionEvents.Add(new PokSubscriptionEvent
        {
            EventId = Guid.NewGuid().ToString("N"),
            EventType = "subscription.updated",
            PokSubscriptionId = "sub",
            PokPlanId = "plan",
            EventCreatedAt = DateTime.UtcNow,
            ReceivedAt = DateTime.UtcNow,
            RawBody = "{\"email\":\"secret@event.test\"}",
            ProcessingAttempts = 1,
            LastError = "failed for secret@event.test",
        });
        await ctx.SaveChangesAsync();
    }

    private async Task<IHost> BuildHost()
    {
        ISubscriptionAccessService subscriptions = Substitute.For<ISubscriptionAccessService>();
        subscriptions.IsStudioActiveAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(true);
        subscriptions.GetSnapshotAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(new SubscriptionSnapshot(SubscriptionStatus.Active, null, DateTime.MinValue));
        IPlanLimitService planLimits = Substitute.For<IPlanLimitService>();

        ICoreHealthChecks core = Substitute.For<ICoreHealthChecks>();
        core.RunAsync(Arg.Any<CancellationToken>()).Returns(new List<CoreCheckResult>
        {
            new("database", "Healthy", null), new("redis", "Healthy", null), new("vault", "Healthy", "Vault is unsealed"),
        });
        IBackgroundJobMonitor jobs = Substitute.For<IBackgroundJobMonitor>();
        jobs.GetSnapshot(Arg.Any<DateTime>(), Arg.Any<int>()).Returns(new BackgroundJobSnapshot(
            1, false, 0, 0, 2, 1,
            [new BackgroundJobFailure("SendCampaignJob.RunAsync", DateTime.UtcNow, "MySqlException")],
            [new RecurringJobInfo("pok-subscription-reconciliation", "41 * * * *", DateTime.UtcNow.AddMinutes(-10), "Succeeded",
                DateTime.UtcNow.AddMinutes(50), DateTime.UtcNow.AddDays(-5))]));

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
                    services.AddRouting();
                    services.AddHttpContextAccessor();
                    services.AddScoped<ICurrentTenant, CurrentTenantService>();
                    services.AddScoped<ICurrentUser, CurrentUserService>();
                    services.AddSingleton(subscriptions);
                    services.AddSingleton(planLimits);
                    services.AddSingleton(core);
                    services.AddSingleton(jobs);
                    services.AddSingleton(TimeProvider.System);
                    // A fresh cache per host, so one test's cached answer never serves another's.
                    services.AddSingleton<IDistributedCache>(new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions())));
                    services.AddLogging();

                    services.AddDbContext<AppDbContext>(options => options.UseTestMySql(fixture.ConnectionString));
                    services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());

                    Assembly applicationAssembly = typeof(ValidationBehavior<,>).Assembly;
                    services.AddMediatR(cfg => cfg.RegisterServicesFromAssembly(applicationAssembly));
                    services.AddValidatorsFromAssembly(applicationAssembly);
                    services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));

                    services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
                        .AddJwtBearer(o =>
                        {
                            o.TokenValidationParameters = new TokenValidationParameters
                            {
                                ValidIssuer = "iss",
                                ValidAudience = "aud",
                                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKeyValue)),
                                ClockSkew = TimeSpan.Zero,
                            };
                        });
                    services.AddApiAuthorization();
                    // The endpoint names the "public-read" limiter; the Redis-backed one is tested on its own.
                    services.AddRateLimiter(o => o.AddPolicy("public-read", _ => RateLimitPartition.GetNoLimiter("test")));
                });
                webBuilder.Configure(app =>
                {
                    app.UseMiddleware<ExceptionMiddleware>();
                    app.UseRouting();
                    app.UseAuthentication();
                    app.UseMiddleware<TenantMiddleware>();
                    app.UseAuthorization();
                    app.UseRateLimiter();
                    app.UseEndpoints(endpoints => endpoints.MapPlatformEndpoints());
                });
            });

        return await builder.StartAsync();
    }

    private static HttpRequestMessage Get(string token)
    {
        HttpRequestMessage request = new(HttpMethod.Get, Path);
        request.Headers.Add("Authorization", $"Bearer {token}");
        return request;
    }

    // A platform admin's token has no tenant_id claim; a studio role's has one.
    private static string BuildToken(string role, Guid? tenantId)
    {
        List<Claim> claims = [new(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()), new(ClaimTypes.Role, role)];
        if (tenantId is not null) claims.Add(new Claim("tenant_id", tenantId.Value.ToString()));
        return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: "iss", audience: "aud", claims: claims, expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKeyValue)), SecurityAlgorithms.HmacSha256)));
    }
}
