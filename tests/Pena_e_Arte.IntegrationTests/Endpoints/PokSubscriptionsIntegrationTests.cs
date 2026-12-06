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
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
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
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.Infrastructure.Services.Pok;
using Pena_e_Arte.IntegrationTests.Infrastructure;

namespace Pena_e_Arte.IntegrationTests.Endpoints;

/// <summary>
/// W1 S2 through the real pipeline and MySQL: provisioning is admin-only, checkout stores the three POK fields without
/// touching Status, the return page and the webhook job activate a studio once even when they race. W1 S3: a terminated
/// subscription drops the studio to Free (churn, cache evicted, next request passes), the event job and the owner's
/// retry racing record Recovered once, and the admin re-sync is admin-only. POK itself is a substitute (the live check
/// is the local end-to-end run, §9).
/// </summary>
[Collection("Database")]
public class PokSubscriptionsIntegrationTests(DatabaseFixture fixture)
{
    private const string SigningKeyValue = "pok-subscriptions-endpoint-test-key-32-bytes!";
    private static readonly TimeSpan RendezvousTimeout = TimeSpan.FromSeconds(3);

    private readonly string _merchant = $"merchant-{Guid.NewGuid():N}"[..20];
    private readonly IPokSubscriptionClient _pok = Substitute.For<IPokSubscriptionClient>();
    private readonly ISecretsProvider _secrets = Substitute.For<ISecretsProvider>();
    // W1 S5a: LaunchOffer:EndsAtUtc as the host sees it; null (the deployed default) means no offer.
    private string? _launchOfferEndsAtUtc;
    private bool _firstMonthRefundEnabled; // W1 S4d: off unless a test switches it on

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
    public async Task An_admin_provisions_the_24_plans_and_the_run_is_audited()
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
        result!.Created.Should().Be(24); // W2: founding plans dropped; W1 S5a: + 12 launch offer
        raw.Should().NotContain(_merchant, "the merchant id appears by prefix only");

        HttpResponseMessage overview = await Send(client, HttpMethod.Get, "/api/v1/platform/pok/plans", admin);
        PokPlansOverviewResponse? panel = await overview.Content.ReadFromJsonAsync<PokPlansOverviewResponse>();
        panel!.Plans.Should().HaveCount(24).And.OnlyContain(p => p.State == "Provisioned");
        panel.Plans.Count(p => p.IsLaunchOffer).Should().Be(12);

        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);
        (await ctx.PokSubscriptionPlans.CountAsync(p => p.PokMerchantId == _merchant)).Should().Be(24);
        (await ctx.PokSubscriptionPlans.CountAsync(p => p.PokMerchantId == _merchant && p.IsLaunchOffer)).Should().Be(12);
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

    // W1 S5a, on real MySQL (the new column and lookup index): while the offer is open, checkout sells the offer row
    // and stores it on the subscription; the standard row stays for after the offer.
    [Fact]
    public async Task While_the_launch_offer_is_open_checkout_sells_the_offer_plan()
    {
        await EnsureCorePlansAsync();
        (Guid studioId, PokSubscriptionPlan standard) = await SeedStudioAsync("ALL");
        PokSubscriptionPlan offer;
        await using (AppDbContext seed = fixture.CreateDbContext(Guid.Empty))
        {
            offer = new PokSubscriptionPlan
            {
                PlanId = PokPlanCatalog.SoloPlanId,
                BillingInterval = BillingInterval.Monthly,
                Currency = "ALL",
                Amount = 400m,
                IsLaunchOffer = true,
                PokMerchantId = _merchant,
                PokPlanId = $"pokplan-{Guid.NewGuid():N}",
                WebhookSecretPath = "platform/pok-merchants/x/plans/z",
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
            };
            seed.PokSubscriptionPlans.Add(offer);
            await seed.SaveChangesAsync();
        }
        _launchOfferEndsAtUtc = DateTime.UtcNow.AddDays(5).ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture);
        _pok.CreateSubscriptionAsync(_merchant, offer.PokPlanId, studioId.ToString(), 30, Arg.Any<CancellationToken>())
            .Returns(PokSub("poksub-int-offer", "pending", "https://checkout.example.test/c/offer"));
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await Send(client, HttpMethod.Post, "/api/v1/billing/subscription/pok-checkout",
            BuildToken(studioId, "owner"), new CreatePokCheckoutRequest(PokPlanCatalog.SoloPlanId, "Monthly"));

        string raw = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, raw);
        await _pok.DidNotReceive().CreateSubscriptionAsync(_merchant, standard.PokPlanId, Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
        await using AppDbContext ctx = fixture.CreateDbContext(studioId);
        (await ctx.Subscriptions.SingleAsync(s => s.StudioId == studioId)).PokSubscriptionPlanId.Should().Be(offer.Id);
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
            Upgrades(finalizeDb), NullLogger<FinalizePokCheckoutHandler>.Instance);
        ProcessPokSubscriptionEventHandler job = EventHandler(jobDb);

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

    // ---- W1 S3 -------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Terminated_on_an_active_studio_moves_it_to_Free_records_churn_evicts_the_cache_and_the_next_request_passes()
    {
        await EnsureCorePlansAsync();
        Guid freePlanId = await FreePlanSeed.EnsureAsync(fixture);
        (Guid studioId, PokSubscriptionPlan plan) = await SeedActiveStudioAsync("poksub-end-1");
        Guid eventId = await StoreEventAsync("poksub-end-1", ProcessPokSubscriptionEventHandler.TerminatedEvent, "canceled");
        _pok.GetSubscriptionAsync(_merchant, "poksub-end-1", Arg.Any<CancellationToken>())
            .Returns(PokSub("poksub-end-1", "canceled", null, cycles: 1));

        MemoryDistributedCache cache = new(Options.Create(new MemoryDistributedCacheOptions()));
        await using AppDbContext accessDb = fixture.CreateDbContext(Guid.Empty);
        SubscriptionAccessService access = new(accessDb, cache, NullLogger<SubscriptionAccessService>.Instance);
        (await access.GetSnapshotAsync(studioId)).Should().NotBeNull(); // primes the cache with the paid snapshot
        string cacheKey = SubscriptionAccessService.CacheKeyPrefix + studioId;
        (await cache.GetAsync(cacheKey)).Should().NotBeNull();

        await using (AppDbContext jobDb = fixture.CreateDbContext(Guid.Empty))
        {
            await EventHandler(jobDb, access).Handle(new ProcessPokSubscriptionEventCommand(eventId), default);
        }

        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);
        Subscription sub = await ctx.Subscriptions.SingleAsync(s => s.StudioId == studioId);
        sub.PlanId.Should().Be(freePlanId);
        sub.Status.Should().Be(SubscriptionStatus.Active);
        sub.PokSubscriptionId.Should().BeNull();
        SubscriptionRevenueEvent churn = await ctx.SubscriptionRevenueEvents.SingleAsync(e => e.SubscriptionId == sub.Id);
        churn.Type.Should().Be(RevenueEventType.Churn);
        churn.PlanId.Should().Be(plan.PlanId);
        (await ctx.PokSubscriptionEvents.SingleAsync(e => e.Id == eventId)).ProcessedAt.Should().NotBeNull();
        (await cache.GetAsync(cacheKey)).Should().BeNull("the drop must evict the cached paid snapshot");

        accessDb.ChangeTracker.Clear();
        DefaultHttpContext request = new();
        request.Request.Path = "/api/v1/appointments";
        request.Request.Method = "POST";
        request.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("tenant_id", studioId.ToString())], "test"));
        CurrentTenantService tenant = new();
        bool passed = false;
        await new TenantMiddleware(_ => { passed = true; return Task.CompletedTask; })
            .InvokeAsync(request, tenant, access, accessDb);
        passed.Should().BeTrue("a studio on Free is not blocked");
    }

    // D16 (rulings §2): what TenantMiddleware reads. Billed on the stored POK plan row keeps access while past due, even
    // with a Stripe id left over from an ended Stripe subscription (nothing clears it). A row Stripe still bills (a
    // different price) that only opened a POK checkout keeps Stripe's 402.
    [Theory]
    [InlineData(null, 0, true)]
    [InlineData("sub_stripe_ended_long_ago", 0, true)]
    [InlineData("sub_stripe_still_billing", 3, false)]
    public async Task The_access_snapshot_keeps_access_when_past_due_and_billed_on_the_POK_plan(
        string? stripeSubscriptionId, int billedAmountDelta, bool keepsAccess)
    {
        await EnsureCorePlansAsync();
        (Guid studioId, _) = await SeedActiveStudioAsync($"poksub-snap-{Guid.NewGuid():N}"[..20], pastDue: true);
        await using (AppDbContext seed = fixture.CreateDbContext(Guid.Empty))
        {
            Subscription sub = await seed.Subscriptions.SingleAsync(s => s.StudioId == studioId);
            sub.StripeSubscriptionId = stripeSubscriptionId;
            sub.BilledUnitAmount += billedAmountDelta;
            await seed.SaveChangesAsync();
        }

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        SubscriptionAccessService access = new(
            db, new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions())), NullLogger<SubscriptionAccessService>.Instance);
        SubscriptionSnapshot? snapshot = await access.GetSnapshotAsync(studioId);

        snapshot!.Status.Should().Be(SubscriptionStatus.PastDue);
        snapshot.KeepsAccessWhenPastDue.Should().Be(keepsAccess);

        DefaultHttpContext request = new();
        request.Request.Path = "/api/v1/appointments";
        request.Request.Method = "POST";
        request.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("tenant_id", studioId.ToString())], "test"));
        bool passed = false;
        Func<Task> write = () => new TenantMiddleware(_ => { passed = true; return Task.CompletedTask; })
            .InvokeAsync(request, new CurrentTenantService(), access, db);
        if (keepsAccess)
        {
            await write.Should().NotThrowAsync();
            passed.Should().BeTrue();
        }
        else
        {
            await write.Should().ThrowAsync<SubscriptionRequiredException>(); // the exception handler answers it with 402
            passed.Should().BeFalse();
        }
    }

    [Fact]
    public async Task The_event_job_and_the_owners_retry_racing_record_Recovered_once()
    {
        await EnsureCorePlansAsync();
        (Guid studioId, _) = await SeedActiveStudioAsync("poksub-retry-1", pastDue: true);
        Guid eventId = await StoreEventAsync("poksub-retry-1", ProcessPokSubscriptionEventHandler.ChargedEvent);
        PokSubscriptionInfo active = PokSub("poksub-retry-1", "active", null, cycles: 2);
        _pok.GetSubscriptionAsync(_merchant, "poksub-retry-1", Arg.Any<CancellationToken>()).Returns(active);
        _pok.RetryChargeAsync(_merchant, "poksub-retry-1", Arg.Any<CancellationToken>())
            .Returns(new PokRetryChargeResult(active, Charged: true, FailureReason: null));

        WriteRendezvous rendezvous = new("INSERT INTO `subscription_revenue_events`", RendezvousTimeout);
        CurrentTenantService ownerTenant = new();
        ownerTenant.SetTenant(studioId);
        await using AppDbContext retryDb = Context(ownerTenant, rendezvous);
        await using AppDbContext jobDb = Context(new CurrentTenantService(), rendezvous);
        RetryPokPaymentHandler retry = new(retryDb, ownerTenant, _pok, Settings(), Sync(retryDb), NullLogger<RetryPokPaymentHandler>.Instance);

        Task<PokRetryPaymentResponse> owner = Task.Run(() => retry.Handle(new RetryPokPaymentCommand(), default));
        Task webhook = Task.Run(() => EventHandler(jobDb).Handle(new ProcessPokSubscriptionEventCommand(eventId), default));
        await Task.WhenAll(owner, webhook);

        (await owner).Status.Should().Be("Active");
        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);
        Subscription sub = await ctx.Subscriptions.SingleAsync(s => s.StudioId == studioId);
        sub.Status.Should().Be(SubscriptionStatus.Active);
        sub.PastDueSince.Should().BeNull();
        (await ctx.SubscriptionRevenueEvents.CountAsync(e => e.SubscriptionId == sub.Id && e.Type == RevenueEventType.Recovered))
            .Should().Be(1);
    }

    [Fact]
    public async Task An_owner_cannot_resync_a_POK_subscription_and_an_admin_can()
    {
        await EnsureCorePlansAsync();
        (Guid studioId, _) = await SeedActiveStudioAsync("poksub-sync-1");
        _pok.GetSubscriptionAsync(_merchant, "poksub-sync-1", Arg.Any<CancellationToken>())
            .Returns(PokSub("poksub-sync-1", "active", null, cycles: 1));
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();
        string url = $"/api/v1/platform/subscriptions/{studioId}/pok-sync";

        HttpResponseMessage asOwner = await Send(client, HttpMethod.Post, url, BuildToken(studioId, "owner"));
        HttpResponseMessage asAdmin = await Send(client, HttpMethod.Post, url, BuildToken(null, "admin"));

        asOwner.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        asAdmin.StatusCode.Should().Be(HttpStatusCode.OK, await asAdmin.Content.ReadAsStringAsync());
        PokResyncResponse? body = await asAdmin.Content.ReadFromJsonAsync<PokResyncResponse>();
        body!.PokStatus.Should().Be("active");
        body.PokSubscriptionPrefix.Should().Be(PokIds.Prefix("poksub-sync-1"));
        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);
        (await ctx.AuditLogEntries.CountAsync(a => a.Action == Domain.Constants.AuditActions.SubscriptionPokResynced && a.StudioId == studioId))
            .Should().Be(1);
    }

    // ---- W1 S4a: cancel through the real pipeline (auth policies, tenant scope, AuditLogBehavior) -----------------------

    [Fact]
    public async Task An_owner_cancels_their_POK_plan_at_the_period_end_and_an_artist_cannot()
    {
        await EnsureCorePlansAsync();
        (Guid studioId, PokSubscriptionPlan plan) = await SeedActiveStudioAsync("poksub-cxl-own");
        DateTime periodEnd = await PeriodEndAsync(studioId);
        _pok.CancelSubscriptionAsync(_merchant, "poksub-cxl-own", true, Arg.Any<CancellationToken>())
            .Returns(new PokSubscriptionInfo("poksub-cxl-own", plan.PokPlanId, "active", null, periodEnd.AddMonths(-1),
                periodEnd, null, null, 1, true, DateTime.UtcNow, null, null));
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();
        string owner = BuildToken(studioId, "owner");

        HttpResponseMessage asArtist = await Send(client, HttpMethod.Post, "/api/v1/billing/subscription/cancel",
            BuildToken(studioId, "artist"), new CancelMySubscriptionRequest("Monthly", 0m, null, null, null));
        asArtist.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        HttpResponseMessage quoteResponse = await Send(client, HttpMethod.Get, "/api/v1/billing/subscription/cancel/quote", owner);
        quoteResponse.StatusCode.Should().Be(HttpStatusCode.OK, await quoteResponse.Content.ReadAsStringAsync());
        CancellationQuoteResponse quote = (await quoteResponse.Content.ReadFromJsonAsync<CancellationQuoteResponse>())!;
        quote.RefundAmount.Should().Be(0m);
        quote.AccessEndDate.Should().BeCloseTo(periodEnd, TimeSpan.FromSeconds(1));

        HttpResponseMessage cancel = await Send(client, HttpMethod.Post, "/api/v1/billing/subscription/cancel", owner,
            new CancelMySubscriptionRequest(quote.BillingInterval, quote.RefundAmount, quote.MonthsUsed, quote.AmountPaid, quote.InvoiceId));

        cancel.StatusCode.Should().Be(HttpStatusCode.OK, await cancel.Content.ReadAsStringAsync());
        await _pok.Received(1).CancelSubscriptionAsync(_merchant, "poksub-cxl-own", true, Arg.Any<CancellationToken>());
        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);
        Subscription sub = await ctx.Subscriptions.SingleAsync(s => s.StudioId == studioId);
        sub.CancelAtPeriodEnd.Should().BeTrue();
        sub.PokSubscriptionId.Should().Be("poksub-cxl-own", "the plan runs to its period end");
        (await ctx.AuditLogEntries.CountAsync(a => a.StudioId == studioId
            && a.Action == Domain.Constants.AuditActions.SubscriptionCancellationScheduledOnPok)).Should().Be(1);
    }

    [Fact]
    public async Task Another_studios_owner_cancelling_never_reaches_this_studios_POK_plan()
    {
        await EnsureCorePlansAsync();
        (Guid studioA, _) = await SeedActiveStudioAsync("poksub-cxl-iso");
        (Guid studioB, _) = await SeedStudioAsync("EUR");
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        await Send(client, HttpMethod.Post, "/api/v1/billing/subscription/cancel", BuildToken(studioB, "owner"),
            new CancelMySubscriptionRequest("Monthly", 0m, null, null, null));

        await _pok.DidNotReceiveWithAnyArgs().CancelSubscriptionAsync(default!, default!, default, default);
        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);
        Subscription subA = await ctx.Subscriptions.SingleAsync(s => s.StudioId == studioA);
        subA.CancelAtPeriodEnd.Should().BeFalse();
        subA.PokSubscriptionId.Should().Be("poksub-cxl-iso");
    }

    [Fact]
    public async Task Only_an_admin_cancels_a_POK_plan_now_and_the_studio_moves_to_Free()
    {
        await EnsureCorePlansAsync();
        Guid freePlanId = await FreePlanSeed.EnsureAsync(fixture);
        (Guid studioId, PokSubscriptionPlan plan) = await SeedActiveStudioAsync("poksub-cxl-adm");
        PokSubscriptionInfo ended = new("poksub-cxl-adm", plan.PokPlanId, "canceled", null, DateTime.UtcNow.AddDays(-20),
            DateTime.UtcNow.AddDays(10), null, null, 1, false, DateTime.UtcNow, DateTime.UtcNow, null);
        _pok.CancelSubscriptionAsync(_merchant, "poksub-cxl-adm", false, Arg.Any<CancellationToken>()).Returns(ended);
        _pok.GetSubscriptionAsync(_merchant, "poksub-cxl-adm", Arg.Any<CancellationToken>()).Returns(ended);
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();
        string quoteUrl = $"/api/v1/platform/studios/{studioId}/subscription/cancel-quote";
        string cancelUrl = $"/api/v1/platform/subscriptions/{studioId}/cancel";
        string owner = BuildToken(studioId, "owner");
        string admin = BuildToken(null, "admin");

        (await Send(client, HttpMethod.Get, quoteUrl, owner)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        HttpResponseMessage quoteResponse = await Send(client, HttpMethod.Get, quoteUrl, admin);
        quoteResponse.StatusCode.Should().Be(HttpStatusCode.OK, await quoteResponse.Content.ReadAsStringAsync());
        AdminCancellationQuoteResponse quote = (await quoteResponse.Content.ReadFromJsonAsync<AdminCancellationQuoteResponse>())!;
        quote.Provider.Should().Be("Pok");
        CancelSubscriptionRequest body = new(null, null, quote.Status, quote.InvoiceId, quote.FormulaRefund);

        (await Send(client, HttpMethod.Patch, cancelUrl, owner, body)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        HttpResponseMessage cancel = await Send(client, HttpMethod.Patch, cancelUrl, admin, body);

        cancel.StatusCode.Should().Be(HttpStatusCode.NoContent, await cancel.Content.ReadAsStringAsync());
        await _pok.Received(1).CancelSubscriptionAsync(_merchant, "poksub-cxl-adm", false, Arg.Any<CancellationToken>());
        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);
        Subscription sub = await ctx.Subscriptions.SingleAsync(s => s.StudioId == studioId);
        sub.PlanId.Should().Be(freePlanId);
        sub.PokSubscriptionId.Should().BeNull();
        (await ctx.SubscriptionRevenueEvents.CountAsync(e => e.SubscriptionId == sub.Id && e.Type == RevenueEventType.Churn))
            .Should().Be(1);
    }

    // ---- W1 S4b: refunds owed by bank transfer ----------------------------------------------------------------------

    [Fact]
    public async Task Only_an_admin_lists_and_marks_a_refund_paid_never_with_an_account_number_and_it_is_audited()
    {
        await EnsureCorePlansAsync();
        (Guid studioId, _) = await SeedActiveStudioAsync("poksub-refund-1");
        Guid refundId;
        await using (AppDbContext seed = fixture.CreateDbContext(Guid.Empty))
        {
            Subscription sub = await seed.Subscriptions.SingleAsync(s => s.StudioId == studioId);
            SubscriptionRefund refund = new()
            {
                SubscriptionId = sub.Id,
                StudioId = studioId,
                SubscriptionInvoicePaymentId = Guid.NewGuid(),
                StripeInvoiceId = string.Empty,
                Method = RefundMethod.BankTransfer,
                Amount = 154m,
                Currency = "eur",
                MonthsUsed = 3,
                AmountPaid = 220m,
                MonthlyReferencePrice = 22m,
                Rule = RefundRule.YearlyFormula,
                InitiatedByUserId = Guid.NewGuid(),
                Status = RefundStatus.Pending,
            };
            seed.SubscriptionRefunds.Add(refund);
            await seed.SaveChangesAsync();
            refundId = refund.Id;
        }
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();
        string url = $"/api/v1/platform/refunds/{refundId}/mark-paid";
        string admin = BuildToken(null, "admin");

        (await Send(client, HttpMethod.Get, "/api/v1/platform/refunds?tab=ToPay", BuildToken(studioId, "owner")))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        HttpResponseMessage list = await Send(client, HttpMethod.Get, "/api/v1/platform/refunds?tab=ToPay", admin);
        list.StatusCode.Should().Be(HttpStatusCode.OK);
        (await list.Content.ReadFromJsonAsync<SubscriptionRefundsResponse>())!.Items.Should().Contain(i => i.Id == refundId);

        (await Send(client, HttpMethod.Post, url, BuildToken(studioId, "owner"), new MarkRefundPaidRequest("TRF-1")))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        HttpResponseMessage iban = await Send(client, HttpMethod.Post, url, admin, new MarkRefundPaidRequest("AL47 2121 1009 0000 0002 3569 8741"));
        iban.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await iban.Content.ReadAsStringAsync()).Should().Contain("not an account number");
        HttpResponseMessage paid = await Send(client, HttpMethod.Post, url, admin, new MarkRefundPaidRequest("TRF-2026-0042"));
        paid.StatusCode.Should().Be(HttpStatusCode.NoContent, await paid.Content.ReadAsStringAsync());
        (await Send(client, HttpMethod.Post, url, admin, new MarkRefundPaidRequest("TRF-again")))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);

        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);
        SubscriptionRefund row = await ctx.SubscriptionRefunds.AsNoTracking().SingleAsync(r => r.Id == refundId);
        row.Status.Should().Be(RefundStatus.Succeeded);
        row.TransferReference.Should().Be("TRF-2026-0042");
        AuditLogEntry audit = await ctx.AuditLogEntries.AsNoTracking()
            .SingleAsync(a => a.StudioId == studioId && a.Action == Domain.Constants.AuditActions.SubscriptionRefundMarkedPaid);
        audit.Metadata.Should().Contain("154").And.NotContain("TRF-2026-0042");
    }

    private async Task<DateTime> PeriodEndAsync(Guid studioId)
    {
        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);
        return (await ctx.Subscriptions.AsNoTracking().SingleAsync(s => s.StudioId == studioId)).CurrentPeriodEnd;
    }

    private ProcessPokSubscriptionEventHandler EventHandler(AppDbContext db, ISubscriptionAccessService? access = null) => new(
        db, _pok, Sync(db, access),
        Substitute.For<INotificationService>(), TimeProvider.System, Upgrades(db), NullLogger<ProcessPokSubscriptionEventHandler>.Instance);

    // W1 S4c: the upgrade completion over the same context and POK substitute.
    private PokUpgradeCompletion Upgrades(AppDbContext db) => new(
        db, _pok, new PokCancellation(db, _pok, Sync(db, null), Substitute.For<INotificationService>(), NullLogger<PokCancellation>.Instance),
        Substitute.For<ISubscriptionAccessService>(), Substitute.For<IJobScheduler>(), TimeProvider.System,
        NullLogger<PokUpgradeCompletion>.Instance);

    private static PokSubscriptionSync Sync(AppDbContext db, ISubscriptionAccessService? access = null) => new(
        db, access ?? Substitute.For<ISubscriptionAccessService>(), Substitute.For<INotificationService>(),
        TimeProvider.System, NullLogger<PokSubscriptionSync>.Instance);

    /// <summary>A studio paying Solo monthly EUR 22 by card through POK (activated: S2 ran), optionally past due.</summary>
    private async Task<(Guid StudioId, PokSubscriptionPlan Plan)> SeedActiveStudioAsync(string pokSubscriptionId, bool pastDue = false)
    {
        (Guid studioId, PokSubscriptionPlan plan) = await SeedStudioAsync("EUR", pokSubscriptionId);
        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);
        Subscription sub = await ctx.Subscriptions.SingleAsync(s => s.StudioId == studioId);
        sub.Status = pastDue ? SubscriptionStatus.PastDue : SubscriptionStatus.Active;
        sub.PastDueSince = pastDue ? DateTime.UtcNow.AddDays(-1) : null;
        sub.PlanId = plan.PlanId;
        sub.BillingInterval = BillingInterval.Monthly;
        sub.BilledUnitAmount = plan.Amount;
        sub.BilledQuantity = 1;
        sub.BilledCurrency = "eur";
        sub.TrialExpiresAt = null;
        sub.CurrentPeriodEnd = DateTime.UtcNow.AddDays(10);
        await ctx.SaveChangesAsync();
        return (studioId, plan);
    }

    // ---- W1 S4d: first-month refund (dormant) ------------------------------------------------------------------------

    /// <summary>An active Solo monthly POK studio with its one and only charge (22 EUR); POK cancels it at once.</summary>
    private async Task<Guid> SeedFirstMonthStudioAsync(string pokSubscriptionId)
    {
        await EnsureCorePlansAsync();
        await FreePlanSeed.EnsureAsync(fixture); // the plan ends now: the sync moves the studio to Free
        (Guid studioId, PokSubscriptionPlan plan) = await SeedActiveStudioAsync(pokSubscriptionId);
        await using (AppDbContext ctx = fixture.CreateDbContext(Guid.Empty))
        {
            Subscription sub = await ctx.Subscriptions.SingleAsync(s => s.StudioId == studioId);
            ctx.SubscriptionInvoicePayments.Add(new SubscriptionInvoicePayment
            {
                SubscriptionId = sub.Id,
                StudioId = studioId,
                PokChargeId = $"chg-{Guid.NewGuid():N}"[..20],
                AmountPaid = 22m,
                Currency = "eur",
                PaidAt = DateTime.UtcNow.AddDays(-3),
                PeriodStart = DateTime.UtcNow.AddDays(-3),
            });
            await ctx.SaveChangesAsync();
        }

        PokSubscriptionInfo ended = new(pokSubscriptionId, plan.PokPlanId, "canceled", null, DateTime.UtcNow.AddDays(-3),
            DateTime.UtcNow.AddDays(27), null, null, 1, false, DateTime.UtcNow, DateTime.UtcNow, null);
        _pok.CancelSubscriptionAsync(_merchant, pokSubscriptionId, false, Arg.Any<CancellationToken>()).Returns(ended);
        _pok.GetSubscriptionAsync(_merchant, pokSubscriptionId, Arg.Any<CancellationToken>()).Returns(ended);
        return studioId;
    }

    [Fact]
    public async Task First_month_refund_off_leaves_the_monthly_quote_as_it_was()
    {
        Guid studioId = await SeedFirstMonthStudioAsync("poksub-fm-off");
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await Send(client, HttpMethod.Get, "/api/v1/billing/subscription/cancel/quote", BuildToken(studioId, "owner"));

        CancellationQuoteResponse quote = (await response.Content.ReadFromJsonAsync<CancellationQuoteResponse>())!;
        quote.Rule.Should().BeNull();
        quote.RefundAmount.Should().Be(0m);
    }

    [Fact]
    public async Task First_month_refund_on_ends_the_plan_now_and_owes_the_first_charge_once_even_when_two_cancels_race()
    {
        _firstMonthRefundEnabled = true;
        Guid studioId = await SeedFirstMonthStudioAsync("poksub-fm-on");
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();
        string owner = BuildToken(studioId, "owner");

        CancellationQuoteResponse quote = (await (await Send(client, HttpMethod.Get, "/api/v1/billing/subscription/cancel/quote", owner))
            .Content.ReadFromJsonAsync<CancellationQuoteResponse>())!;
        quote.Rule.Should().Be("FirstMonth");
        quote.RefundAmount.Should().Be(22m);

        CancelMySubscriptionRequest confirm = new(quote.BillingInterval, quote.RefundAmount, quote.MonthsUsed, quote.AmountPaid, quote.InvoiceId);
        HttpResponseMessage[] both = await Task.WhenAll(
            Send(client, HttpMethod.Post, "/api/v1/billing/subscription/cancel", owner, confirm),
            Send(client, HttpMethod.Post, "/api/v1/billing/subscription/cancel", owner, confirm));

        string bodies = (await both[0].Content.ReadAsStringAsync()) + " || " + (await both[1].Content.ReadAsStringAsync());
        both.Should().Contain(r => r.StatusCode == HttpStatusCode.OK, bodies);
        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);
        List<SubscriptionRefund> refunds = await ctx.SubscriptionRefunds.Where(r => r.StudioId == studioId).ToListAsync();
        refunds.Should().ContainSingle();
        refunds[0].Rule.Should().Be(RefundRule.FirstMonth);
        refunds[0].Amount.Should().Be(22m);
        refunds[0].Method.Should().Be(RefundMethod.BankTransfer);
        (await ctx.Subscriptions.SingleAsync(s => s.StudioId == studioId)).PokSubscriptionId.Should().BeNull("the plan ends now");
    }

    // ---- W1 S4c: plan change ----------------------------------------------------------------------------------------

    /// <summary>An active Solo monthly POK studio with a 22 EUR charge 20 days into its period, and a Studio monthly row.</summary>
    private async Task<Guid> SeedUpgradableStudioAsync(string pokSubscriptionId)
    {
        await EnsureCorePlansAsync();
        (Guid studioId, _) = await SeedActiveStudioAsync(pokSubscriptionId);
        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);
        Subscription sub = await ctx.Subscriptions.SingleAsync(s => s.StudioId == studioId);
        ctx.PokSubscriptionPlans.Add(new PokSubscriptionPlan
        {
            PlanId = PokPlanCatalog.StudioPlanId,
            BillingInterval = BillingInterval.Monthly,
            Currency = "EUR",
            Amount = 49m,
            PokMerchantId = _merchant,
            PokPlanId = $"pokplan-{Guid.NewGuid():N}",
            WebhookSecretPath = "platform/pok-merchants/x/plans/z",
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
        });
        ctx.SubscriptionInvoicePayments.Add(new SubscriptionInvoicePayment
        {
            SubscriptionId = sub.Id,
            StudioId = studioId,
            PokChargeId = $"chg-{Guid.NewGuid():N}"[..20],
            AmountPaid = 22m,
            Currency = "eur",
            PaidAt = DateTime.UtcNow.AddDays(-20),
            PeriodStart = DateTime.UtcNow.AddDays(-20),
        });
        await ctx.SaveChangesAsync();
        return studioId;
    }

    [Fact]
    public async Task Only_the_owner_quotes_and_starts_an_upgrade_and_it_opens_a_POK_checkout_for_their_own_studio()
    {
        Guid studioId = await SeedUpgradableStudioAsync("poksub-up-own");
        _pok.CreateSubscriptionAsync(_merchant, Arg.Any<string>(), studioId.ToString(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(PokSub("poksub-up-new", "pending", "https://pok.example.test/confirm/x", cycles: 0));
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();
        string quoteUrl = $"/api/v1/billing/subscription/pok-change/quote?planId={PokPlanCatalog.StudioPlanId}&billingInterval=Monthly";

        (await Send(client, HttpMethod.Get, quoteUrl, BuildToken(studioId, "artist"))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        HttpResponseMessage quoted = await Send(client, HttpMethod.Get, quoteUrl, BuildToken(studioId, "owner"));
        quoted.StatusCode.Should().Be(HttpStatusCode.OK);
        PokPlanChangeQuoteResponse quote = (await quoted.Content.ReadFromJsonAsync<PokPlanChangeQuoteResponse>())!;
        quote.Kind.Should().Be("Upgrade");
        quote.NewPrice.Should().Be(49m);
        quote.RefundAmount.Should().BeGreaterThan(0m);

        ChangePokPlanRequest body = new(quote.PlanId, quote.BillingInterval, quote.Kind, quote.NewPrice, quote.RefundAmount,
            quote.RefundChargeId, quote.EffectiveAt);
        (await Send(client, HttpMethod.Post, "/api/v1/billing/subscription/pok-change", BuildToken(studioId, "artist"), body))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        HttpResponseMessage changed = await Send(client, HttpMethod.Post, "/api/v1/billing/subscription/pok-change",
            BuildToken(studioId, "owner"), body);

        changed.StatusCode.Should().Be(HttpStatusCode.OK);
        (await changed.Content.ReadFromJsonAsync<PokPlanChangeResponse>())!.ConfirmUrl.Should().Be("https://pok.example.test/confirm/x");
        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);
        PokUpgrade upgrade = await ctx.PokUpgrades.SingleAsync(u => u.StudioId == studioId);
        upgrade.Status.Should().Be(PokUpgradeStatus.Open);
        upgrade.PokSubscriptionId.Should().Be("poksub-up-new");
        (await ctx.Subscriptions.SingleAsync(s => s.StudioId == studioId)).PokSubscriptionId.Should().Be("poksub-up-own");
    }

    [Fact]
    public async Task Another_studios_owner_never_reaches_this_studios_POK_plan_change()
    {
        Guid studioA = await SeedUpgradableStudioAsync("poksub-up-iso");
        (Guid studioB, _) = await SeedStudioAsync("EUR");
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await Send(client, HttpMethod.Post, "/api/v1/billing/subscription/pok-change",
            BuildToken(studioB, "owner"),
            new ChangePokPlanRequest(PokPlanCatalog.StudioPlanId, "Monthly", "Upgrade", 49m, 7.33m, null, DateTime.UtcNow));

        response.StatusCode.Should().NotBe(HttpStatusCode.OK);
        await _pok.DidNotReceiveWithAnyArgs().CreateSubscriptionAsync(default!, default!, default!, default, default);
        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);
        (await ctx.PokUpgrades.AnyAsync(u => u.StudioId == studioA)).Should().BeFalse();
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
                    services.AddSingleton<ILaunchOffer>(new LaunchOffer(Options.Create(new LaunchOfferSettings { EndsAtUtc = _launchOfferEndsAtUtc })));
                    services.AddSingleton<IFirstMonthRefund>(new FirstMonthRefund(Options.Create(new FirstMonthRefundSettings { Enabled = _firstMonthRefundEnabled })));
                    services.AddSingleton(Substitute.For<IJobScheduler>());
                    services.AddSingleton(Substitute.For<INotificationService>());
                    services.AddScoped<PokSubscriptionSync>();
                    services.AddScoped<PokCancellation>();
                    services.AddScoped<PokUpgradeCompletion>();
                    services.AddSingleton(Substitute.For<IStripeBillingService>());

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
