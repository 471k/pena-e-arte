using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Reflection;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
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
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using NSubstitute;
using Pena_e_Arte.API.Endpoints;
using Pena_e_Arte.API.Extensions;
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

namespace Pena_e_Arte.IntegrationTests.Endpoints;

// W7 (2 Dec 2026), closing Batch 1's 23 Sep finding: GET /billing/plans told every owner how many studios
// platform-wide were on each plan (Subscription has no tenant filter) and every price's Stripe price id.
// Checked on the SERIALISED response through the real pipeline against real MySQL, as #371 did for adminNote:
// the keys must be absent from the JSON, not merely null. The admin's full view moved to GET /platform/plans.
// W9 (9 Dec 2026): Stripe billing is removed. No response carries a Stripe price id any more, the admin's
// included, and a stored id (history in an old database) never reaches the JSON.
// Same host setup as FeedbackSubmitterEndpointTests, with both endpoint groups mapped.
[Collection("Database")]
public class PlanCatalogueEndpointTests(DatabaseFixture fixture)
{
    private const string SigningKeyValue = "plan-catalogue-endpoint-test-signing-key-32b!!";

    [Fact]
    public async Task Owner_BillingPlans_JsonHasNoSubscriberCountOrStripePriceIdKeys_AndNoRetiredPlan()
    {
        Seeded seeded = await SeedCatalogueAsync();

        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();
        HttpResponseMessage response = await SendAsync(client, "/api/v1/billing/plans", BuildToken("owner", seeded.StudioId));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        string raw = await response.Content.ReadAsStringAsync();
        using JsonDocument doc = JsonDocument.Parse(raw);
        List<JsonElement> ours = Ours(doc, seeded);

        ours.Select(p => p.GetProperty("id").GetGuid()).Should().BeEquivalentTo([seeded.OnSalePlanId]);
        JsonElement plan = ours.Single();
        PropertyNames(plan).Should().Contain("name");
        PropertyNames(plan).Should().NotContain(n => n.Equals("subscriberCount", StringComparison.OrdinalIgnoreCase));
        foreach (JsonElement price in plan.GetProperty("prices").EnumerateArray())
        {
            PropertyNames(price).Should().Contain("isPurchasable");
            PropertyNames(price).Should().NotContain(n => n.Equals("stripePriceId", StringComparison.OrdinalIgnoreCase));
        }
        raw.Should().NotContain(seeded.StripePriceId);
    }

    // W9: only an active free price is activated from its own row. A paid price is bought at its POK price, so
    // a stored Stripe price id makes no row purchasable any more.
    [Fact]
    public async Task Owner_BillingPlans_IsPurchasable_OnlyForTheActiveFreePrice()
    {
        Seeded seeded = await SeedCatalogueAsync();

        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();
        HttpResponseMessage response = await SendAsync(client, "/api/v1/billing/plans", BuildToken("owner", seeded.StudioId));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        // Every price of the seeded plans the owner sees: the plan on sale and the free plan.
        Dictionary<Guid, bool> purchasable = doc.RootElement.EnumerateArray()
            .Where(p => p.GetProperty("id").GetGuid() == seeded.OnSalePlanId || p.GetProperty("id").GetGuid() == seeded.FreePlanId)
            .SelectMany(p => p.GetProperty("prices").EnumerateArray())
            .ToDictionary(p => p.GetProperty("id").GetGuid(), p => p.GetProperty("isPurchasable").GetBoolean());

        purchasable.Should().BeEquivalentTo(new Dictionary<Guid, bool>
        {
            [seeded.FreePriceId] = true,          // free
            [seeded.LinkedPriceId] = false,       // paid: bought at its POK price, whatever id is stored on the row
            [seeded.UnlinkedPaidPriceId] = false, // paid
            [seeded.InactivePriceId] = false,     // switched off
        });
    }

    [Theory]
    [InlineData("owner")]
    [InlineData("artist")]
    [InlineData("client")]
    public async Task NonAdmin_PlatformPlans_Returns403(string role)
    {
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await SendAsync(client, "/api/v1/platform/plans", BuildToken(role, Guid.NewGuid()));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Admin_PlatformPlans_ReturnsCounts_RetiredPlansIncluded_AndNoStripePriceIdKey()
    {
        Seeded seeded = await SeedCatalogueAsync();

        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();
        HttpResponseMessage response = await SendAsync(client, "/api/v1/platform/plans", BuildToken("admin", tenantId: null));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        string raw = await response.Content.ReadAsStringAsync();
        using JsonDocument doc = JsonDocument.Parse(raw);
        List<JsonElement> ours = Ours(doc, seeded);

        ours.Select(p => p.GetProperty("id").GetGuid()).Should().BeEquivalentTo([seeded.OnSalePlanId, seeded.RetiredPlanId]);
        JsonElement onSale = ours.Single(p => p.GetProperty("id").GetGuid() == seeded.OnSalePlanId);
        onSale.GetProperty("subscriberCount").GetInt32().Should().Be(1);
        JsonElement linked = onSale.GetProperty("prices").EnumerateArray()
            .Single(p => p.GetProperty("id").GetGuid() == seeded.LinkedPriceId);
        PropertyNames(linked).Should().NotContain(n => n.Equals("stripePriceId", StringComparison.OrdinalIgnoreCase));
        raw.Should().NotContain(seeded.StripePriceId);
        ours.Single(p => p.GetProperty("id").GetGuid() == seeded.RetiredPlanId)
            .GetProperty("subscriberCount").GetInt32().Should().Be(0);
    }

    // ── Seeding ──────────────────────────────────────────────────────────────────

    private sealed record Seeded(
        Guid StudioId, Guid OnSalePlanId, Guid RetiredPlanId, Guid FreePlanId,
        Guid LinkedPriceId, Guid UnlinkedPaidPriceId, Guid FreePriceId, Guid InactivePriceId, string StripePriceId);

    /// <summary>
    /// One plan on sale (Monthly and Yearly, both paid), one retired plan (no active price), one free plan (Monthly
    /// free, Yearly switched off), and one studio subscribed to the plan on sale. Two rows still carry a Stripe price
    /// id, as a database older than W9 can: the column is kept and nothing reads it for an answer. Names and the
    /// id are unique per call, because the catalogue is platform-wide and shared with other tests.
    /// </summary>
    private async Task<Seeded> SeedCatalogueAsync()
    {
        string tag = Guid.NewGuid().ToString("N")[..10];
        string stripePriceId = $"price_test_{tag}";
        Guid studioId = Guid.NewGuid();

        PlanPrice linked = new() { Interval = BillingInterval.Monthly, Price = 49m, StripePriceId = stripePriceId };
        PlanPrice unlinkedPaid = new() { Interval = BillingInterval.Yearly, Price = 490m };
        Plan onSale = new() { Name = $"OnSale-{tag}" };
        onSale.Prices.Add(linked);
        onSale.Prices.Add(unlinkedPaid);

        Plan retired = new() { Name = $"Retired-{tag}" };
        retired.Prices.Add(new PlanPrice { Interval = BillingInterval.Monthly, Price = 99m, IsActive = false });

        // One row per plan and interval (ux_plan_prices_plan_id_interval), so the switched-off price is the free
        // plan's Yearly row: linked, but not on sale.
        PlanPrice freeMonthly = new() { Interval = BillingInterval.Monthly, Price = 0m };
        PlanPrice inactive = new() { Interval = BillingInterval.Yearly, Price = 590m, StripePriceId = $"{stripePriceId}_old", IsActive = false };
        Plan free = new() { Name = $"Free-{tag}" };
        free.Prices.Add(freeMonthly);
        free.Prices.Add(inactive);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        db.Studios.Add(new Studio { Id = studioId, Name = $"Plans {tag}", Slug = $"plans-{tag}", City = string.Empty });
        db.Plans.AddRange(onSale, retired, free);
        db.Subscriptions.Add(new Subscription
        {
            StudioId = studioId,
            PlanId = onSale.Id,
            Status = SubscriptionStatus.Active,
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(30),
            GracePeriodEnd = DateTime.UtcNow.AddDays(37),
        });
        await db.SaveChangesAsync();

        return new Seeded(studioId, onSale.Id, retired.Id, free.Id, linked.Id, unlinkedPaid.Id, freeMonthly.Id, inactive.Id, stripePriceId);
    }

    // ── W9: Billing:Provider = None shows the catalogue's list prices and never an offer ──

    [Fact]
    public async Task Owner_BillingPlans_InNoneMode_CarryTheListPrices_AndNeverAnOffer()
    {
        Seeded seeded = await SeedCatalogueAsync();
        await using (AppDbContext db = fixture.CreateDbContext(Guid.Empty))
        {
            Studio studio = await db.Studios.SingleAsync(s => s.Id == seeded.StudioId);
            studio.Currency = "ALL";
            await db.SaveChangesAsync();
        }
        IBillingProviderSettings none = Substitute.For<IBillingProviderSettings>();
        none.Provider.Returns(BillingProvider.None);
        none.ActiveMerchantId.Returns((string?)null);
        string openOffer = DateTime.UtcNow.AddDays(5).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

        using IHost host = await BuildHost(none, openOffer);
        using HttpClient client = host.GetTestServer().CreateClient();
        HttpResponseMessage response = await SendAsync(client, "/api/v1/billing/plans", BuildToken("owner", seeded.StudioId));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        List<JsonElement> all = doc.RootElement.EnumerateArray().ToList();
        all.Should().OnlyContain(p => p.GetProperty("pokOffer").ValueKind == JsonValueKind.Null);
        // The seeded plan is not a catalogue tier, so it has no list price; a catalogue tier present in this database has.
        Ours(doc, seeded).Single().GetProperty("pokPrices").GetArrayLength().Should().Be(0);
        HashSet<Guid> catalogueTiers = PokPlansOnSale.ListPrices("ALL").Select(p => p.PlanId).ToHashSet();
        foreach (JsonElement tier in all.Where(p => catalogueTiers.Contains(p.GetProperty("id").GetGuid())))
        {
            Guid tierId = tier.GetProperty("id").GetGuid();
            tier.GetProperty("pokPrices").EnumerateArray().Select(p => p.GetProperty("amount").GetDecimal())
                .Should().BeEquivalentTo(PokPlansOnSale.ListPrices("ALL").Where(p => p.PlanId == tierId).Select(p => p.Amount));
        }
    }

    // ── W1 S5a: the launch offer on the owner's plan read, POK mode, end in the future / past / absent ──

    [Theory]
    [InlineData("future", true)]
    [InlineData("past", false)]
    [InlineData(null, false)]
    public async Task Owner_BillingPlans_InPokMode_CarryTheOfferOnlyWhileItRuns(string? end, bool expectOffer)
    {
        string merchant = $"merchant-{Guid.NewGuid():N}"[..20];
        Seeded seeded = await SeedCatalogueAsync();
        await using (AppDbContext db = fixture.CreateDbContext(Guid.Empty))
        {
            Studio studio = await db.Studios.SingleAsync(s => s.Id == seeded.StudioId);
            studio.Currency = "ALL";
            foreach ((decimal amount, bool offer) in new[] { (2000m, false), (400m, true) })
            {
                db.PokSubscriptionPlans.Add(new PokSubscriptionPlan
                {
                    PlanId = seeded.OnSalePlanId,
                    BillingInterval = BillingInterval.Monthly,
                    Currency = "ALL",
                    Amount = amount,
                    IsLaunchOffer = offer,
                    PokMerchantId = merchant,
                    PokPlanId = $"pokplan-{Guid.NewGuid():N}",
                    WebhookSecretPath = "platform/pok-merchants/x/plans/y",
                    IsActive = true,
                    CreatedAt = DateTime.UtcNow,
                });
            }
            await db.SaveChangesAsync();
        }
        IBillingProviderSettings pok = Substitute.For<IBillingProviderSettings>();
        pok.Provider.Returns(BillingProvider.Pok);
        pok.ActiveMerchantId.Returns(merchant);
        DateTime endsAt = end == "future" ? DateTime.UtcNow.AddDays(5) : DateTime.UtcNow.AddMinutes(-5);
        string? configured = end is null ? null : endsAt.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

        using IHost host = await BuildHost(pok, configured);
        using HttpClient client = host.GetTestServer().CreateClient();
        HttpResponseMessage response = await SendAsync(client, "/api/v1/billing/plans", BuildToken("owner", seeded.StudioId));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        JsonElement plan = Ours(doc, seeded).Single();
        plan.GetProperty("pokPrices").EnumerateArray().Select(p => p.GetProperty("amount").GetDecimal()).Should().Equal(2000m);
        JsonElement offerJson = plan.GetProperty("pokOffer");
        if (!expectOffer)
        {
            offerJson.ValueKind.Should().Be(JsonValueKind.Null);
            return;
        }
        offerJson.GetProperty("percentOff").GetInt32().Should().Be(80);
        offerJson.GetProperty("endsAtUtc").GetDateTime().Should().BeCloseTo(endsAt, TimeSpan.FromSeconds(1));
        offerJson.GetProperty("prices").EnumerateArray().Select(p => p.GetProperty("amount").GetDecimal()).Should().Equal(400m);
    }

    private static List<JsonElement> Ours(JsonDocument doc, Seeded seeded)
    {
        HashSet<Guid> ids = [seeded.OnSalePlanId, seeded.RetiredPlanId];
        return doc.RootElement.EnumerateArray().Where(p => ids.Contains(p.GetProperty("id").GetGuid())).ToList();
    }

    private static List<string> PropertyNames(JsonElement element) =>
        element.EnumerateObject().Select(p => p.Name).ToList();

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, string url, string token)
    {
        HttpRequestMessage request = new(HttpMethod.Get, url);
        request.Headers.Add("Authorization", $"Bearer {token}");
        return await client.SendAsync(request);
    }

    // ── Host ─────────────────────────────────────────────────────────────────────

    private async Task<IHost> BuildHost(IBillingProviderSettings? billing = null, string? launchOfferEndsAtUtc = null)
    {
        // TenantMiddleware's method-injected parameter is resolved on every request.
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
                    services.AddSingleton(Substitute.For<IIdentityService>());
                    services.AddSingleton(Substitute.For<IPlanLimitService>());
                    // W1 S2: the owner plan read asks which billing provider runs (default here: None).
                    services.AddSingleton(billing ?? Substitute.For<IBillingProviderSettings>());
                    // W1 S5a: the owner plan read asks whether the launch offer is open (no end configured: never).
                    services.AddSingleton<ILaunchOffer>(new LaunchOffer(Options.Create(new LaunchOfferSettings { EndsAtUtc = launchOfferEndsAtUtc })));
                    services.AddSingleton(TimeProvider.System);

                    services.AddDbContext<AppDbContext>(options =>
                        options.UseTestMySql(fixture.ConnectionString));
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
                        endpoints.MapBillingEndpoints();
                        endpoints.MapPlatformEndpoints();
                    });
                });
            });

        return await builder.StartAsync();
    }

    // A platform admin has no tenant_id claim, matching a real admin account.
    private static string BuildToken(string role, Guid? tenantId)
    {
        List<Claim> claims =
        [
            new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
            new Claim(ClaimTypes.Role, role),
        ];
        if (tenantId is Guid tenant)
            claims.Add(new Claim("tenant_id", tenant.ToString()));

        return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: "iss", audience: "aud",
            claims: claims,
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKeyValue)),
                SecurityAlgorithms.HmacSha256)));
    }
}
