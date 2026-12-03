using System.Data.Common;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Claims;
using System.Text;
using FluentAssertions;
using FluentValidation;
using MediatR;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IdentityModel.Tokens;
using NSubstitute;
using Pena_e_Arte.API.Endpoints;
using Pena_e_Arte.API.Extensions;
using Pena_e_Arte.API.Middleware;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Application.Common.Behaviors;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.IntegrationTests.Infrastructure;

namespace Pena_e_Arte.IntegrationTests.Endpoints;

/// <summary>
/// W1 S2 through the real pipeline and MySQL: provisioning is admin-only, checkout stores the three POK fields without
/// touching Status, the return page and the webhook job activate a studio once even when they race, and events of
/// other types stay unprocessed. POK itself is a substitute (the live check is the local end-to-end run, §9).
/// </summary>
[Collection("Database")]
public class PokSubscriptionsIntegrationTests(DatabaseFixture fixture)
{
    private const string SigningKeyValue = "pok-subscriptions-endpoint-test-key-32-bytes!";
    private static readonly TimeSpan RendezvousTimeout = TimeSpan.FromSeconds(3);

    private readonly string _merchant = $"merchant-{Guid.NewGuid():N}"[..20];
    private readonly IPokSubscriptionClient _pok = Substitute.For<IPokSubscriptionClient>();
    private readonly ISecretsProvider _secrets = Substitute.For<ISecretsProvider>();

    [Fact]
    public async Task An_owner_cannot_provision_POK_plans()
    {
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await Send(client, HttpMethod.Post, "/api/v1/platform/pok/plans/provision",
            BuildToken(Guid.NewGuid(), "owner"));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        await _pok.DidNotReceiveWithAnyArgs().SetDunningPolicyAsync(default!, default!, default!, default!, default);
    }

    [Fact]
    public async Task An_admin_provisions_the_15_plans_and_the_run_is_audited()
    {
        _pok.GetDunningPolicyAsync(_merchant, Arg.Any<CancellationToken>())
            .Returns(new PokDunningPolicy("TattooOS default", [1, 3, 7], "unpaid", true));
        _pok.CreatePlanAsync(_merchant, Arg.Any<PokPlanSpec>(), Arg.Any<CancellationToken>())
            .Returns(_ => new PokCreatedPlan($"pokplan-{Guid.NewGuid():N}", "secret"));
        await EnsureCorePlansAsync();
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();
        string admin = BuildToken(null, "admin");

        HttpResponseMessage response = await Send(client, HttpMethod.Post, "/api/v1/platform/pok/plans/provision", admin);

        string raw = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, raw);
        PokProvisionResultResponse? result = await response.Content.ReadFromJsonAsync<PokProvisionResultResponse>();
        result!.Created.Should().Be(15);
        raw.Should().NotContain(_merchant, "the merchant id appears by prefix only");

        HttpResponseMessage overview = await Send(client, HttpMethod.Get, "/api/v1/platform/pok/plans", admin);
        PokPlansOverviewResponse? panel = await overview.Content.ReadFromJsonAsync<PokPlansOverviewResponse>();
        panel!.Plans.Should().HaveCount(15).And.OnlyContain(p => p.State == "Provisioned");

        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);
        (await ctx.PokSubscriptionPlans.CountAsync(p => p.PokMerchantId == _merchant)).Should().Be(15);
        (await ctx.AuditLogEntries.AnyAsync(a => a.Action == "Platform.PokPlansProvisioned")).Should().BeTrue();
    }

    [Fact]
    public async Task Checkout_stores_the_three_POK_fields_and_leaves_Status_alone()
    {
        await EnsureCorePlansAsync();
        (Guid studioId, PokSubscriptionPlan plan) = await SeedStudioAsync("ALL");
        _pok.CreateSubscriptionAsync(_merchant, plan.PokPlanId, studioId.ToString(), 30, Arg.Any<CancellationToken>())
            .Returns(PokSub("poksub-int-1", "pending", "https://checkout.example.test/c/1"));
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await Send(client, HttpMethod.Post, "/api/v1/billing/subscription/pok-checkout",
            BuildToken(studioId, "owner"), new CreatePokCheckoutRequest(PokPlanCatalog.SoloPlanId, "Monthly"));

        string raw = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, raw);
        (await response.Content.ReadFromJsonAsync<PokCheckoutResponse>())!.ConfirmUrl.Should().Be("https://checkout.example.test/c/1");

        await using AppDbContext ctx = fixture.CreateDbContext(studioId);
        Subscription sub = await ctx.Subscriptions.SingleAsync(s => s.StudioId == studioId);
        sub.PokSubscriptionId.Should().Be("poksub-int-1");
        sub.PokMerchantId.Should().Be(_merchant);
        sub.PokSubscriptionPlanId.Should().Be(plan.Id);
        sub.Status.Should().Be(SubscriptionStatus.Trialing);
    }

    [Fact]
    public async Task Return_page_and_webhook_job_racing_activate_once()
    {
        await EnsureCorePlansAsync();
        (Guid studioId, PokSubscriptionPlan plan) = await SeedStudioAsync("EUR", pokSubscriptionId: "poksub-race-1");
        Guid eventId = await StoreEventAsync("poksub-race-1", ProcessPokSubscriptionEventHandler.ChargedEvent);
        _pok.GetSubscriptionAsync(_merchant, "poksub-race-1", Arg.Any<CancellationToken>())
            .Returns(PokSub("poksub-race-1", "active", null, cycles: 1));

        // Both paths are held at their ledger INSERT until the other gets there too (or 3 s pass). Without the row
        // lock both re-read a trialing row and both write: two revenue events. With it, the second waits at FOR UPDATE.
        WriteRendezvous rendezvous = new("INSERT INTO `subscription_revenue_events`", RendezvousTimeout);
        CurrentTenantService ownerTenant = new();
        ownerTenant.SetTenant(studioId);
        await using AppDbContext finalizeDb = Context(ownerTenant, rendezvous);
        await using AppDbContext jobDb = Context(new CurrentTenantService(), rendezvous);

        FinalizePokCheckoutHandler finalize = new(finalizeDb, ownerTenant, _pok, Settings(), TimeProvider.System,
            NullLogger<FinalizePokCheckoutHandler>.Instance);
        ProcessPokSubscriptionEventHandler job = new(jobDb, _pok, TimeProvider.System, NullLogger<ProcessPokSubscriptionEventHandler>.Instance);

        Task<PokCheckoutStatusResponse> returnPage = Task.Run(() => finalize.Handle(new FinalizePokCheckoutCommand("poksub-race-1"), default));
        Task webhook = Task.Run(() => job.Handle(new ProcessPokSubscriptionEventCommand(eventId), default));
        await Task.WhenAll(returnPage, webhook);

        (await returnPage).Status.Should().Be("active");
        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);
        Subscription sub = await ctx.Subscriptions.SingleAsync(s => s.StudioId == studioId);
        sub.Status.Should().Be(SubscriptionStatus.Active);
        sub.BilledCurrency.Should().Be("eur");
        sub.PlanId.Should().Be(plan.PlanId);
        (await ctx.SubscriptionRevenueEvents.CountAsync(e => e.SubscriptionId == sub.Id)).Should().Be(1);
        (await ctx.PokSubscriptionEvents.SingleAsync(e => e.Id == eventId)).ProcessedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task Stored_events_of_other_types_keep_ProcessedAt_null()
    {
        await EnsureCorePlansAsync();
        await SeedStudioAsync("ALL", pokSubscriptionId: "poksub-other-1");
        Guid failed = await StoreEventAsync("poksub-other-1", "subscription.payment_failed", "past_due");
        Guid terminated = await StoreEventAsync("poksub-other-1", "subscription.terminated", "canceled");

        foreach (Guid id in new[] { failed, terminated })
        {
            await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
            await new ProcessPokSubscriptionEventHandler(db, _pok, TimeProvider.System, NullLogger<ProcessPokSubscriptionEventHandler>.Instance)
                .Handle(new ProcessPokSubscriptionEventCommand(id), default);
        }

        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);
        (await ctx.PokSubscriptionEvents.Where(e => e.Id == failed || e.Id == terminated).AllAsync(e => e.ProcessedAt == null)).Should().BeTrue();
        await _pok.DidNotReceiveWithAnyArgs().GetSubscriptionAsync(default!, default!, default);
    }

    // ---- seed --------------------------------------------------------------------------------------------------------

    /// <summary>The three core plan rows the POK catalogue points at (FK target), once per database.</summary>
    private async Task EnsureCorePlansAsync()
    {
        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);
        foreach ((Guid id, string name) in new[] { (PokPlanCatalog.SoloPlanId, "Solo"), (PokPlanCatalog.StudioPlanId, "Studio"), (PokPlanCatalog.StudioPlusPlanId, "Studio Plus") })
        {
            if (await ctx.Plans.AnyAsync(p => p.Id == id)) continue;
            Plan plan = new() { Id = id, Name = name };
            plan.Prices.Add(new PlanPrice { Interval = BillingInterval.Monthly, Price = 20m });
            ctx.Plans.Add(plan);
        }

        try { await ctx.SaveChangesAsync(); }
        catch (DbUpdateException) { /* another test in the collection inserted them first */ }
    }

    /// <summary>A trialing studio in <paramref name="currency"/>, with the Solo monthly plan row for that currency.</summary>
    private async Task<(Guid StudioId, PokSubscriptionPlan Plan)> SeedStudioAsync(string currency, string? pokSubscriptionId = null)
    {
        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);
        Studio studio = new()
        {
            Name = $"Studio {Guid.NewGuid():N}"[..20],
            Slug = $"s-{Guid.NewGuid():N}"[..20],
            City = "Tirana",
            IsActive = true,
            Currency = currency,
            TrialExpiresAt = DateTime.UtcNow.AddDays(14),
        };
        PokSubscriptionPlan plan = new()
        {
            PlanId = PokPlanCatalog.SoloPlanId,
            BillingInterval = BillingInterval.Monthly,
            Currency = currency,
            Amount = currency == "EUR" ? 22m : 2000m,
            PokMerchantId = _merchant,
            PokPlanId = $"pokplan-{Guid.NewGuid():N}",
            WebhookSecretPath = "platform/pok-merchants/x/plans/y",
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
        };
        ctx.Studios.Add(studio);
        ctx.PokSubscriptionPlans.Add(plan);
        await ctx.SaveChangesAsync();

        ctx.Subscriptions.Add(new Subscription
        {
            StudioId = studio.Id,
            Status = SubscriptionStatus.Trialing,
            TrialExpiresAt = DateTime.UtcNow.AddDays(14),
            GracePeriodEnd = DateTime.UtcNow.AddDays(21),
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(14),
            PokSubscriptionId = pokSubscriptionId,
            PokMerchantId = pokSubscriptionId is null ? null : _merchant,
            PokSubscriptionPlanId = pokSubscriptionId is null ? null : plan.Id,
        });
        await ctx.SaveChangesAsync();
        return (studio.Id, plan);
    }

    private async Task<Guid> StoreEventAsync(string pokSubscriptionId, string type, string status = "active")
    {
        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);
        PokSubscriptionEvent stored = new()
        {
            EventId = $"evt-{Guid.NewGuid():N}",
            EventType = type,
            PokSubscriptionId = pokSubscriptionId,
            PokPlanId = "pokplan-x",
            SubscriptionStatus = status,
            EventCreatedAt = DateTime.UtcNow,
            ReceivedAt = DateTime.UtcNow,
            RawBody = "{}",
        };
        ctx.PokSubscriptionEvents.Add(stored);
        await ctx.SaveChangesAsync();
        return stored.Id;
    }

    private static PokSubscriptionInfo PokSub(string id, string status, string? confirmUrl, int cycles = 0) => new(
        id, "pokplan-x", status, null,
        status == "active" ? DateTime.UtcNow : null,
        status == "active" ? DateTime.UtcNow.AddMonths(1) : null,
        status == "active" ? DateTime.UtcNow.AddMonths(1) : null,
        null, cycles, false, null, null, confirmUrl);

    // ---- host ----------------------------------------------------------------------------------------------------------

    private IBillingProviderSettings Settings()
    {
        IBillingProviderSettings settings = Substitute.For<IBillingProviderSettings>();
        settings.Provider.Returns(BillingProvider.Pok);
        settings.ActiveMerchantId.Returns(_merchant);
        settings.SecretsPathPrefix.Returns("platform/pok-merchants");
        settings.WebhookUrl.Returns("https://app.example.test/api/v1/webhooks/pok/subscriptions");
        settings.RedirectUrl.Returns("https://app.example.test/billing/pok-return");
        settings.FailRedirectUrl.Returns("https://app.example.test/billing/pok-return?failed=1");
        return settings;
    }

    private AppDbContext Context(CurrentTenantService tenant, IInterceptor interceptor) => new(
        new DbContextOptionsBuilder<AppDbContext>()
            .UseMySql(fixture.ConnectionString, DatabaseServerVersion.MySql)
            .AddInterceptors(interceptor)
            .Options,
        tenant);

    private async Task<IHost> BuildHost()
    {
        // TenantMiddleware checks trial/suspension on every authenticated request; stubbed as in the other endpoint tests.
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
                    services.AddSingleton(_pok);
                    services.AddSingleton(_secrets);
                    services.AddSingleton(Settings());
                    services.AddSingleton(TimeProvider.System);
                    services.AddSingleton(Substitute.For<IJobScheduler>());

                    services.AddDbContext<AppDbContext>(options =>
                        options.UseMySql(fixture.ConnectionString, DatabaseServerVersion.MySql));
                    services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());

                    Assembly applicationAssembly = typeof(ValidationBehavior<,>).Assembly;
                    services.AddMediatR(cfg => cfg.RegisterServicesFromAssembly(applicationAssembly));
                    services.AddValidatorsFromAssembly(applicationAssembly);
                    services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));
                    services.AddTransient(typeof(IPipelineBehavior<,>), typeof(AuditLogBehavior<,>));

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
                        endpoints.MapPlatformEndpoints();
                        endpoints.MapBillingEndpoints();
                    });
                });
            });

        return await builder.StartAsync();
    }

    private static async Task<HttpResponseMessage> Send(HttpClient client, HttpMethod method, string url, string token, object? body = null)
    {
        HttpRequestMessage request = new(method, url);
        request.Headers.Add("Authorization", $"Bearer {token}");
        if (body is not null) request.Content = JsonContent.Create(body);
        return await client.SendAsync(request);
    }

    private static string BuildToken(Guid? tenantId, string role)
    {
        List<Claim> claims =
        [
            new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
            new Claim(ClaimTypes.Role, role),
        ];
        if (tenantId is Guid tid) claims.Add(new Claim("tenant_id", tid.ToString()));

        return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: "iss", audience: "aud",
            claims: claims,
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKeyValue)), SecurityAlgorithms.HmacSha256)));
    }

    /// <summary>Holds each command that contains <paramref name="commandText"/> until a second one arrives (or the timeout).</summary>
    private sealed class WriteRendezvous(string commandText, TimeSpan timeout) : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _bothArrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _arrived;

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            await MaybeWaitAsync(command);
            return result;
        }

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            await MaybeWaitAsync(command);
            return result;
        }

        private async Task MaybeWaitAsync(DbCommand command)
        {
            if (!command.CommandText.Contains(commandText, StringComparison.OrdinalIgnoreCase)) return;
            if (Interlocked.Increment(ref _arrived) >= 2) _bothArrived.TrySetResult();
            await Task.WhenAny(_bothArrived.Task, Task.Delay(timeout));
        }
    }
}
