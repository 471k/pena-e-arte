using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Threading.RateLimiting;
using FluentAssertions;
using FluentValidation;
using MediatR;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using Pena_e_Arte.API.Authentication;
using Pena_e_Arte.API.Endpoints;
using Pena_e_Arte.API.Extensions;
using Pena_e_Arte.API.Middleware;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Common.Behaviors;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.IntegrationTests.Infrastructure;

namespace Pena_e_Arte.IntegrationTests.Endpoints;

// E9 gap 6 (9 Dec 2026): an API key call through the real ApiKey scheme, "ExternalApiAccess" policy and the external
// group's plan filter, against MySQL. On a plan without API access (Free, or no plan) the answer is 402
// PLAN_NO_API_ACCESS; the key is never revoked, so the same key works again after an upgrade.
[Collection("Database")]
public class ExternalApiPlanAccessEndpointTests(DatabaseFixture fixture)
{
    private const string Url = "/api/v1/external/appointments";

    [Fact]
    public async Task PlanWithoutApiAccess_Is402_WithThePlanNoApiAccessCode()
    {
        (Guid studioId, string rawKey) = await SeedAsync(allowApiAccess: false);
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await Get(client, rawKey);

        response.StatusCode.Should().Be(HttpStatusCode.PaymentRequired);
        using JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        body.RootElement.GetProperty("code").GetString().Should().Be(PlanNoApiAccessException.Code);
        body.RootElement.GetProperty("status").GetInt32().Should().Be(402);
        body.RootElement.GetProperty("message").GetString().Should().Be(PlanNoApiAccessException.DefaultMessage);

        // Kept, not revoked or deleted.
        await using AppDbContext db = fixture.CreateDbContext(studioId);
        StudioApiKey key = await db.StudioApiKeys.SingleAsync();
        key.RevokedAt.Should().BeNull();
        key.DeletedAt.Should().BeNull();
    }

    [Fact]
    public async Task NoPlanAtAll_Is402()
    {
        (Guid studioId, string rawKey) = await SeedAsync(allowApiAccess: true);
        await SetPlanAsync(studioId, allowApiAccess: null);
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        (await Get(client, rawKey)).StatusCode.Should().Be(HttpStatusCode.PaymentRequired);
    }

    [Fact]
    public async Task PlanWithApiAccess_Is200()
    {
        (_, string rawKey) = await SeedAsync(allowApiAccess: true);
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        (await Get(client, rawKey)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task DowngradeThenUpgrade_TheSameKeyWorksAgain()
    {
        (Guid studioId, string rawKey) = await SeedAsync(allowApiAccess: true);
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        (await Get(client, rawKey)).StatusCode.Should().Be(HttpStatusCode.OK);

        await SetPlanAsync(studioId, allowApiAccess: false);
        (await Get(client, rawKey)).StatusCode.Should().Be(HttpStatusCode.PaymentRequired);

        await SetPlanAsync(studioId, allowApiAccess: true);
        (await Get(client, rawKey)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task AnUnknownKey_IsStill401_NotThePlan402()
    {
        await SeedAsync(allowApiAccess: false);
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        (await Get(client, "not-a-real-key")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    private static async Task<HttpResponseMessage> Get(HttpClient client, string rawKey)
    {
        HttpRequestMessage request = new(HttpMethod.Get, Url);
        request.Headers.Add(ApiKeyAuthenticationSchemeOptions.HeaderName, rawKey);
        return await client.SendAsync(request);
    }

    private async Task<(Guid StudioId, string RawKey)> SeedAsync(bool allowApiAccess)
    {
        Guid studioId = Guid.NewGuid();
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        Plan plan = new() { Name = $"Plan-{Guid.NewGuid():N}", AllowApiAccess = allowApiAccess };
        db.Plans.Add(plan);
        db.Studios.Add(new Studio { Id = studioId, Name = "Api Studio", Slug = $"api-{Guid.NewGuid():N}", City = "Tirana" });
        db.Subscriptions.Add(new Subscription { StudioId = studioId, PlanId = plan.Id, Status = SubscriptionStatus.Active });
        (string rawKey, string keyPrefix, string keyHash) = ApiKeyHasher.GenerateNew();
        db.StudioApiKeys.Add(new StudioApiKey { StudioId = studioId, KeyHash = keyHash, KeyPrefix = keyPrefix });
        await db.SaveChangesAsync();
        return (studioId, rawKey);
    }

    // Moves the studio to a new plan (null = no plan, as in a trial).
    private async Task SetPlanAsync(Guid studioId, bool? allowApiAccess)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        Subscription subscription = await db.Subscriptions.SingleAsync(s => s.StudioId == studioId);
        if (allowApiAccess is bool allow)
        {
            Plan plan = new() { Name = $"Plan-{Guid.NewGuid():N}", AllowApiAccess = allow };
            db.Plans.Add(plan);
            subscription.PlanId = plan.Id;
        }
        else
        {
            subscription.PlanId = null;
        }
        await db.SaveChangesAsync();
    }

    private async Task<IHost> BuildHost()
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
                    services.AddSingleton(Substitute.For<IPlanLimitService>());
                    services.AddSingleton(TimeProvider.System);

                    services.AddScoped<AppDbContext>(sp =>
                        fixture.CreateDbContext((CurrentTenantService)sp.GetRequiredService<ICurrentTenant>()));
                    services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());

                    Assembly applicationAssembly = typeof(ValidationBehavior<,>).Assembly;
                    services.AddMediatR(cfg => cfg.RegisterServicesFromAssembly(applicationAssembly));
                    services.AddValidatorsFromAssembly(applicationAssembly);
                    services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));

                    // The real schemes: JWT as the default, the API key scheme only where a policy asks for it.
                    services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
                        .AddJwtBearer()
                        .AddScheme<ApiKeyAuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(
                            ApiKeyAuthenticationSchemeOptions.Scheme, _ => { });
                    services.AddApiAuthorization();
                    // The group's "external-api" limiter is not under test here.
                    services.AddRateLimiter(o => o.AddPolicy("external-api",
                        _ => RateLimitPartition.GetNoLimiter("test")));
                });
                webBuilder.Configure(app =>
                {
                    app.UseMiddleware<ExceptionMiddleware>();
                    app.UseRouting();
                    // The production order (#611): the key, not a login token, decides the studio on these routes.
                    app.UseApiAuthentication();
                    app.UseRateLimiter();
                    app.UseMiddleware<TenantMiddleware>();
                    app.UseAuthorization();
                    app.UseEndpoints(endpoints => endpoints.MapExternalApiEndpoints());
                });
            });

        return await builder.StartAsync();
    }
}
