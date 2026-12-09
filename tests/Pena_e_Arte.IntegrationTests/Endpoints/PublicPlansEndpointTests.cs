using System.Net;
using System.Reflection;
using System.Text.Json;
using FluentAssertions;
using FluentValidation;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pena_e_Arte.API.Endpoints;
using Pena_e_Arte.API.Middleware;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Application.Common.Behaviors;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.Infrastructure.Services.Pok;
using Pena_e_Arte.IntegrationTests.Infrastructure;
using StackExchange.Redis;

namespace Pena_e_Arte.IntegrationTests.Endpoints;

// D29 step 1: GET /api/v1/public/plans carries the pricing page's "cancel and export" switch as the JSON key
// showCancelExportLine on every plan, read from Pricing:ShowCancelExportLine through the real registration. Checked on
// the serialised response (the key the pricing page reads), anonymous, against real MySQL. Same host setup as
// ExchangeRateEndpointTests.
[Collection("Database")]
public class PublicPlansEndpointTests(DatabaseFixture fixture)
{
    [Fact]
    public async Task PublicPlans_NoPricingSetting_EveryPlanSaysShowCancelExportLineFalse()
    {
        string planName = await SeedPlanAsync();
        using IHost host = await BuildHost(configured: null);
        using HttpClient client = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await client.GetAsync("/api/v1/public/plans");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        List<JsonElement> plans = doc.RootElement.EnumerateArray().ToList();
        plans.Select(p => p.GetProperty("name").GetString()).Should().Contain(planName);
        plans.Should().OnlyContain(p => p.GetProperty("showCancelExportLine").ValueKind == JsonValueKind.False);
    }

    [Fact]
    public async Task PublicPlans_PricingSettingOn_EveryPlanSaysShowCancelExportLineTrue()
    {
        string planName = await SeedPlanAsync();
        using IHost host = await BuildHost(configured: "true");
        using HttpClient client = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await client.GetAsync("/api/v1/public/plans");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        List<JsonElement> plans = doc.RootElement.EnumerateArray().ToList();
        plans.Select(p => p.GetProperty("name").GetString()).Should().Contain(planName);
        plans.Should().OnlyContain(p => p.GetProperty("showCancelExportLine").ValueKind == JsonValueKind.True);
    }

    // One plan on sale, so the catalogue is never empty whatever else the shared database holds. A tier priced 0 shows
    // in every billing mode; with Billing:Provider = None a paid tier shows only if the code catalogue (PokPlanCatalog)
    // has list prices for its plan id, which a random test plan never has (W9, 9 Dec 2026).
    private async Task<string> SeedPlanAsync()
    {
        string name = $"D29-{Guid.NewGuid():N}"[..16];
        Plan plan = new() { Name = name };
        plan.Prices.Add(new PlanPrice { Interval = BillingInterval.Monthly, Price = 0m });

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        db.Plans.Add(plan);
        await db.SaveChangesAsync();
        return name;
    }

    private async Task<IHost> BuildHost(string? configured)
    {
        Dictionary<string, string?> values = [];
        if (configured is not null)
            values["Pricing:ShowCancelExportLine"] = configured;
        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();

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
                    services.AddLogging();
                    services.AddHttpContextAccessor();
                    services.AddScoped<ICurrentTenant, CurrentTenantService>();
                    // Other public endpoints inject these; only their presence matters here.
                    services.AddSingleton(Substitute.For<IConnectionMultiplexer>());
                    services.AddSingleton(Substitute.For<IGeoIpService>());
                    services.AddSingleton(Substitute.For<IUserAgentParser>());

                    services.AddDbContext<AppDbContext>(options =>
                        options.UseTestMySql(fixture.ConnectionString));
                    services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());
                    services.AddSingleton(TimeProvider.System);
                    // Billing:Provider = None, no launch offer: the plan read's other inputs, at their defaults
                    // (W9, 9 Dec 2026: Stripe mode is gone).
                    services.AddSingleton(BillingModes.None());
                    services.AddSingleton<ILaunchOffer>(new LaunchOffer(Options.Create(new LaunchOfferSettings())));
                    // The real registration: the setting under test reaches the handler the way it does in the API.
                    services.AddPricingPage(configuration);

                    Assembly applicationAssembly = typeof(ValidationBehavior<,>).Assembly;
                    services.AddMediatR(cfg => cfg.RegisterServicesFromAssembly(applicationAssembly));
                    services.AddValidatorsFromAssembly(applicationAssembly);
                    services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));

                    services.AddAuthentication();
                    services.AddAuthorization();
                });
                webBuilder.Configure(app =>
                {
                    app.UseMiddleware<ExceptionMiddleware>();
                    app.UseRouting();
                    app.UseAuthentication();
                    app.UseAuthorization();
                    app.UseEndpoints(endpoints => endpoints.MapPublicEndpoints());
                });
            });

        return await builder.StartAsync();
    }
}
