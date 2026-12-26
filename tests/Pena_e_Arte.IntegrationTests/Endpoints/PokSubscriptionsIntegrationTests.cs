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
using Pena_e_Arte.Domain.Constants;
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
    private bool _savedCardPlanChangeEnabled; // S4-auto: off (the deployed default) unless a test switches it on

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
        // DUP1: provisioning lists POK's plans first; this POK has none yet.
        _pok.ListActivePlansAsync(_merchant, Arg.Any<CancellationToken>()).Returns((IReadOnlyList<PokPlanInfo>)Array.Empty<PokPlanInfo>());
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
        Guid eventId = await StoreEventAsync("poksub-race-1", plan.PokPlanId, ProcessPokSubscriptionEventHandler.ChargedEvent);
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
        Guid eventId = await StoreEventAsync("poksub-end-1", plan.PokPlanId, ProcessPokSubscriptionEventHandler.TerminatedEvent, "canceled");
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

    // D16 (rulings §2): what TenantMiddleware reads. Billed on the stored POK plan row keeps access while past due. A
    // row billed at a different price (a cash plan) that only opened a POK checkout keeps the 402. (W9-COL: the Stripe
    // subscription id these cases also carried is out of the model.)
    [Theory]
    [InlineData(0, true)]
    [InlineData(3, false)]
    public async Task The_access_snapshot_keeps_access_when_past_due_and_billed_on_the_POK_plan(
        int billedAmountDelta, bool keepsAccess)
    {
        await EnsureCorePlansAsync();
        (Guid studioId, _) = await SeedActiveStudioAsync($"poksub-snap-{Guid.NewGuid():N}"[..20], pastDue: true);
        await using (AppDbContext seed = fixture.CreateDbContext(Guid.Empty))
        {
            Subscription sub = await seed.Subscriptions.SingleAsync(s => s.StudioId == studioId);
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
        (Guid studioId, PokSubscriptionPlan plan) = await SeedActiveStudioAsync("poksub-retry-1", pastDue: true);
        Guid eventId = await StoreEventAsync("poksub-retry-1", plan.PokPlanId, ProcessPokSubscriptionEventHandler.ChargedEvent);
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
        db, _pok, new PokCancellation(db, _pok, Sync(db, null), Substitute.For<INotificationService>(), Settings(), NullLogger<PokCancellation>.Instance),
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

    // ---- S4-auto: an upgrade on the saved card (dormant) ----------------------------------------------------------------

    private const string PokChangeUrl = "/api/v1/billing/subscription/pok-change";

    private static string PokChangeQuoteUrl =>
        $"/api/v1/billing/subscription/pok-change/quote?planId={PokPlanCatalog.StudioPlanId}&billingInterval=Monthly";

    private static async Task<(PokPlanChangeQuoteResponse Quote, ChangePokPlanRequest Confirm)> QuoteUpgradeAsync(HttpClient client, string owner)
    {
        HttpResponseMessage quoted = await Send(client, HttpMethod.Get, PokChangeQuoteUrl, owner);
        quoted.StatusCode.Should().Be(HttpStatusCode.OK);
        PokPlanChangeQuoteResponse quote = (await quoted.Content.ReadFromJsonAsync<PokPlanChangeQuoteResponse>())!;
        return (quote, new ChangePokPlanRequest(quote.PlanId, quote.BillingInterval, quote.Kind, quote.NewPrice, quote.RefundAmount,
            quote.RefundChargeId, quote.EffectiveAt, SavedCardCharge: true));
    }

    [Fact]
    public async Task Saved_card_switch_off_the_quote_does_not_offer_it_and_a_request_asking_for_it_gets_POKs_page()
    {
        Guid studioId = await SeedUpgradableStudioAsync("poksub-sc-off-old");
        _pok.CreateSubscriptionAsync(_merchant, Arg.Any<string>(), studioId.ToString(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(PokSub("poksub-sc-off-new", "pending", "https://pok.example.test/confirm/sc-off", cycles: 0));
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();
        string owner = BuildToken(studioId, "owner");

        (PokPlanChangeQuoteResponse quote, ChangePokPlanRequest confirm) = await QuoteUpgradeAsync(client, owner);
        quote.SavedCardCharge.Should().BeFalse();
        HttpResponseMessage changed = await Send(client, HttpMethod.Post, PokChangeUrl, owner, confirm);

        changed.StatusCode.Should().Be(HttpStatusCode.OK);
        PokPlanChangeResponse response = (await changed.Content.ReadFromJsonAsync<PokPlanChangeResponse>())!;
        response.ConfirmUrl.Should().Be("https://pok.example.test/confirm/sc-off");
        response.SavedCard.Should().BeNull();
        await _pok.DidNotReceiveWithAnyArgs().ConfirmWithSavedCardAsync(default!, default!, default!, default!, default);
        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);
        (await ctx.Subscriptions.SingleAsync(s => s.StudioId == studioId)).PokSubscriptionId.Should().Be("poksub-sc-off-old");
        (await ctx.SubscriptionRefunds.AnyAsync(r => r.StudioId == studioId)).Should().BeFalse();
    }

    [Fact]
    public async Task Saved_card_switch_on_two_confirms_at_once_charge_the_card_once_and_owe_one_refund()
    {
        _savedCardPlanChangeEnabled = true;
        Guid studioId = await SeedUpgradableStudioAsync("poksub-sc-two-old");
        const string newId = "poksub-sc-two-new";
        int charged = 0;
        _pok.CreateSubscriptionAsync(_merchant, Arg.Any<string>(), studioId.ToString(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(PokSub(newId, "pending", "https://pok.example.test/confirm/sc-two", cycles: 0));
        // POK's own state: pending until the card is charged, active after.
        _pok.GetSubscriptionAsync(_merchant, newId, Arg.Any<CancellationToken>())
            .Returns(_ => Volatile.Read(ref charged) > 0
                ? PokSub(newId, "active", null, cycles: 1)
                : PokSub(newId, "pending", "https://pok.example.test/confirm/sc-two", cycles: 0));
        _pok.ConfirmWithSavedCardAsync(_merchant, newId, "poksub-sc-two-old", studioId.ToString(), Arg.Any<CancellationToken>())
            .Returns(async _ =>
            {
                await Task.Delay(300); // POK takes a moment; the other request arrives meanwhile
                Interlocked.Increment(ref charged);
                return new PokSavedCardResult(PokSavedCardOutcome.Charged, PokSub(newId, "active", null, cycles: 1));
            });
        _pok.CancelSubscriptionAsync(_merchant, "poksub-sc-two-old", false, Arg.Any<CancellationToken>())
            .Returns(PokSub("poksub-sc-two-old", "canceled", null, cycles: 1));
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();
        string owner = BuildToken(studioId, "owner");
        (PokPlanChangeQuoteResponse quote, ChangePokPlanRequest confirm) = await QuoteUpgradeAsync(client, owner);
        quote.SavedCardCharge.Should().BeTrue();

        HttpResponseMessage[] both = await Task.WhenAll(
            Send(client, HttpMethod.Post, PokChangeUrl, owner, confirm),
            Send(client, HttpMethod.Post, PokChangeUrl, owner, confirm));

        string[] bodies = [await both[0].Content.ReadAsStringAsync(), await both[1].Content.ReadAsStringAsync()];
        string all = string.Join(" || ", bodies);
        bodies.Count(b => b.Contains("\"savedCard\":\"charged\"")).Should().Be(1, all);
        both.Should().NotContain(r => r.StatusCode == HttpStatusCode.InternalServerError, all);
        await _pok.ReceivedWithAnyArgs(1).ConfirmWithSavedCardAsync(default!, default!, default!, default!, default);
        await _pok.ReceivedWithAnyArgs(1).CreateSubscriptionAsync(default!, default!, default!, default, default);
        await _pok.Received(1).CancelSubscriptionAsync(_merchant, "poksub-sc-two-old", false, Arg.Any<CancellationToken>());
        await _pok.DidNotReceive().CancelSubscriptionAsync(Arg.Any<string>(), newId, Arg.Any<bool>(), Arg.Any<CancellationToken>());
        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);
        Subscription sub = await ctx.Subscriptions.SingleAsync(s => s.StudioId == studioId);
        sub.PokSubscriptionId.Should().Be(newId);
        sub.PlanId.Should().Be(PokPlanCatalog.StudioPlanId);
        sub.BilledUnitAmount.Should().Be(49m);
        List<SubscriptionRefund> refunds = await ctx.SubscriptionRefunds.Where(r => r.StudioId == studioId).ToListAsync();
        refunds.Should().ContainSingle();
        refunds[0].Rule.Should().Be(RefundRule.UpgradeUnusedDays);
        refunds[0].Amount.Should().Be(quote.RefundAmount);
        PokUpgrade upgrade = await ctx.PokUpgrades.SingleAsync(u => u.StudioId == studioId);
        upgrade.Status.Should().Be(PokUpgradeStatus.Completed);
        (await ctx.SubscriptionRevenueEvents.CountAsync(e => e.SubscriptionId == sub.Id && e.Type == RevenueEventType.Expansion)).Should().Be(1);
    }

    [Fact]
    public async Task Saved_card_switch_on_the_webhook_job_racing_the_answer_completes_the_upgrade_once()
    {
        _savedCardPlanChangeEnabled = true;
        Guid studioId = await SeedUpgradableStudioAsync("poksub-sc-race-old");
        const string newId = "poksub-sc-race-new";
        await using AppDbContext planDb = fixture.CreateDbContext(Guid.Empty);
        string targetPlan = await planDb.PokSubscriptionPlans.Where(p => p.PokMerchantId == _merchant && p.PlanId == PokPlanCatalog.StudioPlanId)
            .Select(p => p.PokPlanId).SingleAsync();
        Guid eventId = await StoreEventAsync(newId, targetPlan, ProcessPokSubscriptionEventHandler.ChargedEvent);
        _pok.CreateSubscriptionAsync(_merchant, Arg.Any<string>(), studioId.ToString(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(PokSub(newId, "pending", "https://pok.example.test/confirm/sc-race", cycles: 0));
        _pok.GetSubscriptionAsync(_merchant, newId, Arg.Any<CancellationToken>()).Returns(PokSub(newId, "active", null, cycles: 1));
        _pok.CancelSubscriptionAsync(_merchant, "poksub-sc-race-old", false, Arg.Any<CancellationToken>())
            .Returns(PokSub("poksub-sc-race-old", "canceled", null, cycles: 1));
        await using AppDbContext jobDb = Context(new CurrentTenantService(), new NoInterception());
        ProcessPokSubscriptionEventHandler job = EventHandler(jobDb);
        Task? webhook = null;
        _pok.ConfirmWithSavedCardAsync(_merchant, newId, "poksub-sc-race-old", studioId.ToString(), Arg.Any<CancellationToken>())
            .Returns(async _ =>
            {
                // POK's event is being processed while its HTTP answer is on the way: the job waits at the studio's row
                // lock (held by the request during the charge), then both try to complete the same upgrade.
                webhook = Task.Run(() => job.Handle(new ProcessPokSubscriptionEventCommand(eventId), default));
                await Task.Delay(300);
                return new PokSavedCardResult(PokSavedCardOutcome.Charged, PokSub(newId, "active", null, cycles: 1));
            });
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();
        string owner = BuildToken(studioId, "owner");
        (PokPlanChangeQuoteResponse quote, ChangePokPlanRequest confirm) = await QuoteUpgradeAsync(client, owner);

        HttpResponseMessage changed = await Send(client, HttpMethod.Post, PokChangeUrl, owner, confirm);
        webhook.Should().NotBeNull();
        await webhook!;

        string body = await changed.Content.ReadAsStringAsync();
        changed.StatusCode.Should().Be(HttpStatusCode.OK, body);
        body.Should().Contain("\"savedCard\":\"charged\"").And.Contain("\"confirmUrl\":null");
        await _pok.ReceivedWithAnyArgs(1).ConfirmWithSavedCardAsync(default!, default!, default!, default!, default);
        await _pok.Received(1).CancelSubscriptionAsync(_merchant, "poksub-sc-race-old", false, Arg.Any<CancellationToken>());
        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);
        Subscription sub = await ctx.Subscriptions.SingleAsync(s => s.StudioId == studioId);
        sub.PokSubscriptionId.Should().Be(newId);
        (await ctx.SubscriptionRefunds.CountAsync(r => r.StudioId == studioId)).Should().Be(1);
        (await ctx.SubscriptionRevenueEvents.CountAsync(e => e.SubscriptionId == sub.Id && e.Type == RevenueEventType.Expansion)).Should().Be(1);
        (await ctx.PokUpgrades.SingleAsync(u => u.StudioId == studioId)).Status.Should().Be(PokUpgradeStatus.Completed);
        (await ctx.PokSubscriptionEvents.SingleAsync(e => e.Id == eventId)).ProcessedAt.Should().NotBeNull();
        quote.SavedCardCharge.Should().BeTrue();
    }

    [Fact]
    public async Task Saved_card_switch_on_the_card_source_is_always_the_callers_own_subscription_and_an_artist_cannot_start_it()
    {
        _savedCardPlanChangeEnabled = true;
        Guid studioA = await SeedUpgradableStudioAsync("poksub-sc-iso-a");
        Guid studioB = await SeedUpgradableStudioAsync("poksub-sc-iso-b");
        _pok.CreateSubscriptionAsync(_merchant, Arg.Any<string>(), studioB.ToString(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(PokSub("poksub-sc-iso-new", "pending", "https://pok.example.test/confirm/sc-iso", cycles: 0));
        _pok.ConfirmWithSavedCardAsync(default!, default!, default!, default!, default)
            .ReturnsForAnyArgs(new PokSavedCardResult(PokSavedCardOutcome.Declined, null, 400, 99553422));
        _pok.GetSubscriptionAsync(_merchant, "poksub-sc-iso-new", Arg.Any<CancellationToken>())
            .Returns(PokSub("poksub-sc-iso-new", "pending", "https://pok.example.test/confirm/sc-iso", cycles: 0));
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();
        (_, ChangePokPlanRequest confirmB) = await QuoteUpgradeAsync(client, BuildToken(studioB, "owner"));

        (await Send(client, HttpMethod.Post, PokChangeUrl, BuildToken(studioB, "artist"), confirmB))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        HttpResponseMessage changed = await Send(client, HttpMethod.Post, PokChangeUrl, BuildToken(studioB, "owner"), confirmB);

        string body = await changed.Content.ReadAsStringAsync();
        changed.StatusCode.Should().Be(HttpStatusCode.OK, body);
        body.Should().Contain("\"savedCard\":\"failed\"").And.Contain("https://pok.example.test/confirm/sc-iso");
        // Studio B's request reads studio B's row: A's subscription and A's id never reach the charge call.
        await _pok.Received(1).ConfirmWithSavedCardAsync(_merchant, "poksub-sc-iso-new", "poksub-sc-iso-b", studioB.ToString(), Arg.Any<CancellationToken>());
        await _pok.DidNotReceive().ConfirmWithSavedCardAsync(
            Arg.Any<string>(), Arg.Any<string>(), "poksub-sc-iso-a", Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _pok.DidNotReceive().ConfirmWithSavedCardAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), studioA.ToString(), Arg.Any<CancellationToken>());
        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);
        (await ctx.PokUpgrades.AnyAsync(u => u.StudioId == studioA)).Should().BeFalse();
        (await ctx.Subscriptions.SingleAsync(s => s.StudioId == studioA)).PokSubscriptionId.Should().Be("poksub-sc-iso-a");
        (await ctx.Subscriptions.SingleAsync(s => s.StudioId == studioB)).PokSubscriptionId.Should().Be("poksub-sc-iso-b", "a declined card changes nothing");
    }

    private const string StopAutomaticChargeUrl = "/api/v1/billing/subscription/pok-change/automatic-charge/stop";

    /// <summary>S4-auto: a saved-card charge scheduled for the studio's period end (as a confirmed downgrade stores it).</summary>
    private async Task<Guid> SeedScheduledChargeAsync(Guid studioId, string sourcePokSubscriptionId)
    {
        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);
        Subscription sub = await ctx.Subscriptions.SingleAsync(s => s.StudioId == studioId);
        PokSubscriptionPlan row = await ctx.PokSubscriptionPlans.FirstAsync(p => p.PokMerchantId == _merchant);
        PokPeriodEndCharge charge = new()
        {
            SubscriptionId = sub.Id,
            StudioId = studioId,
            Kind = PokPeriodEndChargeKind.Downgrade,
            PokMerchantId = _merchant,
            SourcePokSubscriptionId = sourcePokSubscriptionId,
            PokSubscriptionPlanId = row.Id,
            Amount = row.Amount,
            Currency = row.Currency,
            DueAt = sub.CurrentPeriodEnd,
            CreatedAt = DateTime.UtcNow,
        };
        ctx.PokPeriodEndCharges.Add(charge);
        await ctx.SaveChangesAsync();
        return charge.Id;
    }

    [Fact]
    public async Task Automatic_charge_stop_is_owner_only_reads_only_the_callers_studio_and_is_audited()
    {
        _savedCardPlanChangeEnabled = true;
        Guid studioA = await SeedUpgradableStudioAsync("poksub-stop-a");
        Guid studioB = await SeedUpgradableStudioAsync("poksub-stop-b");
        Guid chargeA = await SeedScheduledChargeAsync(studioA, "poksub-stop-a");
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        HttpResponseMessage shown = await Send(client, HttpMethod.Get, "/api/v1/billing/subscription", BuildToken(studioA, "owner"));
        string shownBody = await shown.Content.ReadAsStringAsync();
        shown.StatusCode.Should().Be(HttpStatusCode.OK, shownBody);
        shownBody.Should().Contain("\"pokScheduledChargeKind\":\"downgrade\"").And.Contain("\"pokScheduledChargeStoppable\":true");

        (await Send(client, HttpMethod.Post, StopAutomaticChargeUrl, BuildToken(studioA, "artist")))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        // Studio B's owner has nothing to stop, and never reaches A's charge.
        (await Send(client, HttpMethod.Post, StopAutomaticChargeUrl, BuildToken(studioB, "owner")))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        await using (AppDbContext check = fixture.CreateDbContext(Guid.Empty))
            (await check.PokPeriodEndCharges.SingleAsync(c => c.Id == chargeA)).Status.Should().Be(PokPeriodEndChargeStatus.Scheduled);

        HttpResponseMessage stopped = await Send(client, HttpMethod.Post, StopAutomaticChargeUrl, BuildToken(studioA, "owner"));
        stopped.StatusCode.Should().Be(HttpStatusCode.NoContent, await stopped.Content.ReadAsStringAsync());
        (await Send(client, HttpMethod.Post, StopAutomaticChargeUrl, BuildToken(studioA, "owner")))
            .StatusCode.Should().Be(HttpStatusCode.Conflict, "nothing is left to stop");

        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);
        PokPeriodEndCharge charge = await ctx.PokPeriodEndCharges.SingleAsync(c => c.Id == chargeA);
        charge.Status.Should().Be(PokPeriodEndChargeStatus.Stopped);
        charge.StoppedByUserId.Should().NotBeNull();
        (await ctx.AuditLogEntries.CountAsync(a => a.StudioId == studioA && a.Action == AuditActions.SubscriptionPokAutomaticChargeStopped))
            .Should().Be(1);
        await _pok.DidNotReceiveWithAnyArgs().ConfirmWithSavedCardAsync(default!, default!, default!, default!, default);
    }

    // ---- #596 (a)/(b): the plan is kept, then days 1, 3 and 7 ----------------------------------------------------------

    /// <summary>A studio on Studio monthly EUR 49 through POK whose period ended a minute before <paramref name="now"/>,
    /// set to change to Solo monthly EUR 22 with the saved card at that period end (as a confirmed downgrade stores it).</summary>
    private async Task<(Guid StudioId, Guid ChargeId, PokSubscriptionPlan Solo)> SeedDowngradeDueAsync(string source, DateTime now)
    {
        await EnsureCorePlansAsync();
        await FreePlanSeed.EnsureAsync(fixture);
        (Guid studioId, PokSubscriptionPlan solo) = await SeedActiveStudioAsync(source);
        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);
        PokSubscriptionPlan studioRow = new()
        {
            PlanId = PokPlanCatalog.StudioPlanId,
            BillingInterval = BillingInterval.Monthly,
            Currency = "EUR",
            Amount = 49m,
            PokMerchantId = _merchant,
            PokPlanId = $"pokplan-{Guid.NewGuid():N}",
            WebhookSecretPath = "platform/pok-merchants/x/plans/s",
            IsActive = true,
            CreatedAt = now,
        };
        ctx.PokSubscriptionPlans.Add(studioRow);
        await ctx.SaveChangesAsync();
        Subscription sub = await ctx.Subscriptions.SingleAsync(s => s.StudioId == studioId);
        sub.PlanId = PokPlanCatalog.StudioPlanId;
        sub.PokSubscriptionPlanId = studioRow.Id;
        sub.BilledUnitAmount = 49m;
        sub.CurrentPeriodEnd = now.AddMinutes(-1);
        sub.CancelAtPeriodEnd = true;
        sub.PendingPlanId = PokPlanCatalog.SoloPlanId;
        sub.PendingBillingInterval = BillingInterval.Monthly;
        PokPeriodEndCharge charge = new()
        {
            SubscriptionId = sub.Id,
            StudioId = studioId,
            Kind = PokPeriodEndChargeKind.Downgrade,
            PokMerchantId = _merchant,
            SourcePokSubscriptionId = source,
            PokSubscriptionPlanId = solo.Id,
            Amount = solo.Amount,
            Currency = solo.Currency,
            DueAt = sub.CurrentPeriodEnd,
            CreatedAt = now.AddDays(-5),
        };
        ctx.PokPeriodEndCharges.Add(charge);
        await ctx.SaveChangesAsync();
        return (studioId, charge.Id, solo);
    }

    private PokPeriodEndCharger Charger(AppDbContext db, TimeProvider clock) => new(
        db, _pok,
        new PokSubscriptionSync(db, Substitute.For<ISubscriptionAccessService>(), Substitute.For<INotificationService>(), clock,
            NullLogger<PokSubscriptionSync>.Instance,
            new SavedCardPlanChange(Options.Create(new PokSubscriptionOptions { SavedCardPlanChangeEnabled = true }))),
        new LaunchOffer(Options.Create(new LaunchOfferSettings { EndsAtUtc = null })),
        Substitute.For<INotificationService>(), clock, NullLogger<PokPeriodEndCharger>.Instance);

    private async Task<PokPeriodEndRun> RunChargesAsync(TimeProvider clock)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        return await Charger(db, clock).RunDueAsync(default);
    }

    [Fact]
    public async Task A_declined_period_end_charge_keeps_the_plan_and_success_on_day_3_activates_the_new_plan()
    {
        DateTime start = DateTime.UtcNow;
        TestClock clock = new(new DateTimeOffset(start, TimeSpan.Zero));
        string source = $"poksub-pe-{Guid.NewGuid():N}"[..24];
        string next = $"poksub-pn-{Guid.NewGuid():N}"[..24];
        (Guid studioId, Guid chargeId, PokSubscriptionPlan solo) = await SeedDowngradeDueAsync(source, start);
        _pok.GetSubscriptionAsync(_merchant, source, Arg.Any<CancellationToken>()).Returns(new PokSubscriptionInfo(
            source, "pokplan-x", "canceled", null, start.AddDays(-30), start.AddMinutes(-1), null, null, 1, false, null, null, null));
        _pok.CreateSubscriptionAsync(_merchant, solo.PokPlanId, studioId.ToString(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(PokSub(next, "pending", "https://pok.example.test/confirm/pe"));
        _pok.GetSubscriptionAsync(_merchant, next, Arg.Any<CancellationToken>()).Returns(PokSub(next, "pending", null));
        _pok.ConfirmWithSavedCardAsync(_merchant, next, source, studioId.ToString(), Arg.Any<CancellationToken>())
            .Returns(new PokSavedCardResult(PokSavedCardOutcome.Declined, null));

        // The period end: the old subscription ended, the card is declined. The plan is kept (no Free window).
        (await RunChargesAsync(clock)).Retrying.Should().Be(1);
        DateTime failedAt;
        await using (AppDbContext ctx = fixture.CreateDbContext(Guid.Empty))
        {
            Subscription held = await ctx.Subscriptions.AsNoTracking().SingleAsync(s => s.StudioId == studioId);
            held.Status.Should().Be(SubscriptionStatus.Active);
            held.PlanId.Should().Be(PokPlanCatalog.StudioPlanId);
            held.BilledUnitAmount.Should().Be(49m);
            held.PendingPlanId.Should().Be(PokPlanCatalog.SoloPlanId);
            held.CancelAtPeriodEnd.Should().BeFalse("the lifecycle sweep must not end a kept plan");
            PokPeriodEndCharge charge = await ctx.PokPeriodEndCharges.AsNoTracking().SingleAsync(c => c.Id == chargeId);
            charge.Status.Should().Be(PokPeriodEndChargeStatus.Retrying);
            charge.PlanKeptAt.Should().NotBeNull();
            failedAt = charge.FailedAt!.Value;
            charge.NextRetryAt.Should().BeCloseTo(failedAt.AddDays(1), TimeSpan.FromSeconds(1));
        }

        // Day 1: declined again; a second run the same day does nothing.
        clock.UtcNow = new DateTimeOffset(failedAt.AddDays(1).AddMinutes(1), TimeSpan.Zero);
        (await RunChargesAsync(clock)).Retrying.Should().Be(1);
        clock.UtcNow = clock.UtcNow.AddHours(2);
        (await RunChargesAsync(clock)).Due.Should().Be(0);

        // Day 3: the card pays.
        _pok.ConfirmWithSavedCardAsync(_merchant, next, source, studioId.ToString(), Arg.Any<CancellationToken>())
            .Returns(new PokSavedCardResult(PokSavedCardOutcome.Charged, new PokSubscriptionInfo(
                next, solo.PokPlanId, "active", null, failedAt.AddDays(3), failedAt.AddDays(33), failedAt.AddDays(33), null, 1, false,
                null, null, null)));
        clock.UtcNow = new DateTimeOffset(failedAt.AddDays(3).AddMinutes(1), TimeSpan.Zero);
        (await RunChargesAsync(clock)).Charged.Should().Be(1);

        clock.UtcNow = new DateTimeOffset(failedAt.AddDays(7).AddMinutes(1), TimeSpan.Zero);
        (await RunChargesAsync(clock)).Due.Should().Be(0, "nothing is left to try after the success");

        await using AppDbContext after = fixture.CreateDbContext(Guid.Empty);
        Subscription paid = await after.Subscriptions.AsNoTracking().SingleAsync(s => s.StudioId == studioId);
        paid.PlanId.Should().Be(PokPlanCatalog.SoloPlanId);
        paid.BilledUnitAmount.Should().Be(22m);
        paid.PokSubscriptionId.Should().Be(next);
        paid.PendingPlanId.Should().BeNull();
        PokPeriodEndCharge done = await after.PokPeriodEndCharges.AsNoTracking().SingleAsync(c => c.Id == chargeId);
        done.Status.Should().Be(PokPeriodEndChargeStatus.Completed);
        done.RetryCount.Should().Be(2);
        await _pok.Received(3).ConfirmWithSavedCardAsync(_merchant, next, source, studioId.ToString(), Arg.Any<CancellationToken>());
    }

    // ---- #596 (d): the admin's step-up list ------------------------------------------------------------------------

    [Fact]
    public async Task Only_an_admin_reads_the_launch_offer_step_up_list_and_its_paging_is_validated()
    {
        await EnsureCorePlansAsync();
        string pokId = $"poksub-su-{Guid.NewGuid():N}"[..24];
        (Guid studioId, PokSubscriptionPlan plan) = await SeedActiveStudioAsync(pokId);
        await using (AppDbContext ctx = fixture.CreateDbContext(Guid.Empty))
        {
            Subscription sub = await ctx.Subscriptions.SingleAsync(s => s.StudioId == studioId);
            ctx.LaunchOfferStepUps.Add(new LaunchOfferStepUp
            {
                SubscriptionId = sub.Id,
                StudioId = studioId,
                State = LaunchOfferStepUpState.Notified,
                PokSubscriptionId = sub.PokSubscriptionId!,
                OfferPokSubscriptionPlanId = plan.Id,
                StandardPokSubscriptionPlanId = plan.Id,
                StandardAmount = 22m,
                Currency = "EUR",
                NoticeSentAt = DateTime.UtcNow.AddDays(-2),
                NotBefore = DateTime.UtcNow.AddDays(28),
                CreatedAt = DateTime.UtcNow.AddDays(-2),
            });
            await ctx.SaveChangesAsync();
        }

        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();
        const string url = "/api/v1/platform/launch-offer/step-ups?state=Notified&pageSize=100";

        (await Send(client, HttpMethod.Get, url, BuildToken(studioId, "owner"))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await Send(client, HttpMethod.Get, url, BuildToken(studioId, "artist"))).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        HttpResponseMessage asAdmin = await Send(client, HttpMethod.Get, url, BuildToken(null, "admin"));
        string body = await asAdmin.Content.ReadAsStringAsync();
        asAdmin.StatusCode.Should().Be(HttpStatusCode.OK, body);
        LaunchOfferStepUpsResponse list = (await asAdmin.Content.ReadFromJsonAsync<LaunchOfferStepUpsResponse>())!;
        LaunchOfferStepUpListItemResponse item = list.Items.Should().ContainSingle(i => i.StudioId == studioId).Subject;
        item.PlanName.Should().Be("Solo");
        item.Interval.Should().Be("Monthly");
        item.State.Should().Be("Notified");
        item.EarliestMove.Should().NotBeNull();
        body.Should().NotContain(pokId, "no POK id on the list");

        (await Send(client, HttpMethod.Get, "/api/v1/platform/launch-offer/step-ups?pageSize=0", BuildToken(null, "admin")))
            .StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await Send(client, HttpMethod.Get, "/api/v1/platform/launch-offer/step-ups?state=Bogus", BuildToken(null, "admin")))
            .StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    private sealed class NoInterception : DbCommandInterceptor;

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
        // RUN17: a studio that may pay has its business details for the tax invoice.
        ctx.StudioBillingDetails.Add(BillingDetailsTestData.Complete(studio.Id));
        await ctx.SaveChangesAsync();
        return (studio.Id, plan);
    }

    private async Task<Guid> StoreEventAsync(string pokSubscriptionId, string pokPlanId, string type, string status = "active")
    {
        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);
        PokSubscriptionEvent stored = new()
        {
            EventId = $"evt-{Guid.NewGuid():N}",
            EventType = type,
            PokSubscriptionId = pokSubscriptionId,
            PokPlanId = pokPlanId,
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
            .UseTestMySql(fixture.ConnectionString)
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
                    services.AddSingleton<ISavedCardPlanChange>(new SavedCardPlanChange(
                        Options.Create(new PokSubscriptionOptions { SavedCardPlanChangeEnabled = _savedCardPlanChangeEnabled })));
                    services.AddScoped<PokSavedCardUpgrade>();

                    services.AddDbContext<AppDbContext>(options =>
                        options.UseTestMySql(fixture.ConnectionString));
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
