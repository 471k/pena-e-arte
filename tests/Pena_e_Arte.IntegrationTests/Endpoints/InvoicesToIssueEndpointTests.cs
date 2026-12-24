using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Data.Common;
using System.Threading.RateLimiting;
using FluentAssertions;
using FluentValidation;
using MediatR;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using NSubstitute;
using Pena_e_Arte.API.Endpoints;
using Pena_e_Arte.API.Extensions;
using Pena_e_Arte.API.Middleware;
using Pena_e_Arte.Application.Billing.Commands;
using Pena_e_Arte.Application.Common.Behaviors;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Platform.Revenue;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.Infrastructure.Services.BillingDetails;
using Pena_e_Arte.IntegrationTests.Infrastructure;

namespace Pena_e_Arte.IntegrationTests.Endpoints;

/// <summary>
/// RUN17 (D3-D5): "Invoices to issue" through the real pipeline (JWT, AdminOnly, MediatR with the validators and the
/// audit behaviour, real MySQL). Only the platform admin reads the list or records an NIVF; recording and editing are
/// audited (old and new NIVF); the list reads a fixed number of queries whatever its length (no N+1). The database is
/// shared with other tests, so every assertion picks this test's own rows (a month of its own, or its ids).
/// </summary>
[Collection("Database")]
public class InvoicesToIssueEndpointTests(DatabaseFixture fixture)
{
    private const string SigningKeyValue = "invoices-to-issue-endpoint-test-signing-key-32!";
    private const string ListPath = "/api/v1/platform/invoices-to-issue";
    private const string Nivf = "0a1b2c3d-1111-2222-3333-444455556666";

    private readonly EphemeralDataProtectionProvider _keys = new();

    [Theory]
    [InlineData("owner")]
    [InlineData("artist")]
    [InlineData("client")]
    public async Task OnlyThePlatformAdmin_ReadsTheListOrRecordsAnNivf(string role)
    {
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();
        string token = BuildToken(role, Guid.NewGuid());
        string item = $"{ListPath}/Charge/{Guid.NewGuid()}";

        (await client.SendAsync(Request(HttpMethod.Get, ListPath, token))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.SendAsync(Request(HttpMethod.Get, ListPath + "/count", token))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.SendAsync(Request(HttpMethod.Post, item + "/nivf", token, new RecordFiscalInvoiceRequest(Nivf, new DateOnly(2026, 12, 17)))))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.SendAsync(Request(HttpMethod.Put, item + "/nivf", token, new RecordFiscalInvoiceRequest(Nivf, new DateOnly(2026, 12, 17)))))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.SendAsync(Request(HttpMethod.Put, item + "/needed", token, new SetFiscalInvoiceNeededRequest(false, null))))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task WithoutAToken_Returns401()
    {
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        (await client.GetAsync(ListPath)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task TheAdmin_RecordsThenEditsAnNivf_EachAudited_AndASecondRecordIsRefused()
    {
        DateTime paidAt = DateTime.UtcNow.AddHours(-2);
        (Guid studioId, Guid subscriptionId) = await SeedStudioAsync(personalNumber: true);
        Guid chargeId = await SeedChargeAsync(studioId, subscriptionId, paidAt, 2000m, "all");
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();
        string admin = BuildToken("admin", null);
        string month = MonthOf(paidAt);
        DateOnly today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(1));
        string item = $"{ListPath}/Charge/{chargeId}";

        InvoiceToIssueResponse due = (await ListAsync(client, admin, month)).Items.Single(i => i.SourceId == chargeId);
        due.Status.Should().Be("Due");
        due.Buyer.PersonalNumber.Should().Be(BillingDetailsTestData.FakePersonalNumber, "only this admin list returns it in full");

        (await client.SendAsync(Request(HttpMethod.Post, item + "/nivf", admin, new RecordFiscalInvoiceRequest(Nivf, today))))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.SendAsync(Request(HttpMethod.Post, item + "/nivf", admin, new RecordFiscalInvoiceRequest(Nivf, today))))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await client.SendAsync(Request(HttpMethod.Put, item + "/nivf", admin, new RecordFiscalInvoiceRequest("ffffffff-0000-0000-0000-000000000000", today))))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        InvoiceToIssueResponse issued = (await ListAsync(client, admin, month)).Items.Single(i => i.SourceId == chargeId);
        issued.Status.Should().Be("Issued");
        issued.Nivf.Should().Be("ffffffff-0000-0000-0000-000000000000");
        issued.Buyer.PersonalNumber.Should().BeNull();
        issued.Buyer.PersonalNumberLast3.Should().Be("99Z");

        await using AppDbContext db = fixture.CreateDbContext(studioId);
        List<AuditLogEntry> audit = await db.AuditLogEntries.IgnoreQueryFilters()
            .Where(e => e.StudioId == studioId && e.Action.StartsWith("FiscalInvoice.")).ToListAsync();
        audit.Should().HaveCount(2);
        audit.Single(e => e.Action == AuditActions.FiscalInvoiceRecorded).Metadata.Should().Contain(Nivf);
        // MySQL's JSON column re-serialises the metadata (spaces after ':'), so read it as JSON.
        using JsonDocument edited = JsonDocument.Parse(audit.Single(e => e.Action == AuditActions.FiscalInvoiceNivfEdited).Metadata!);
        edited.RootElement.GetProperty("oldNivf").GetString().Should().Be(Nivf);
        edited.RootElement.GetProperty("newNivf").GetString().Should().Be("ffffffff-0000-0000-0000-000000000000");
        string.Join("\n", audit.Select(e => e.Metadata)).Should().NotContain(BillingDetailsTestData.FakePersonalNumber).And.NotContain("Test Owner");
    }

    [Fact]
    public async Task AMalformedNivfOrStatus_Returns422()
    {
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();
        string admin = BuildToken("admin", null);

        (await client.SendAsync(Request(HttpMethod.Post, $"{ListPath}/Charge/{Guid.NewGuid()}/nivf", admin,
            new RecordFiscalInvoiceRequest("x;", new DateOnly(2026, 12, 17))))).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await client.SendAsync(Request(HttpMethod.Get, ListPath + "?status=Paid", admin))).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task TheListReadsAFixedNumberOfQueries_OneItemOrSix()
    {
        // Two months of this test's own, far ahead, so no other test's rows are in them.
        DateTime one = new(2031, 2, 10, 10, 0, 0, DateTimeKind.Utc);
        DateTime six = new(2031, 3, 10, 10, 0, 0, DateTimeKind.Utc);

        (Guid a, Guid subA) = await SeedStudioAsync(personalNumber: true);
        await SeedChargeAsync(a, subA, one, 20m, "eur");

        (Guid b, Guid subB) = await SeedStudioAsync(personalNumber: true);
        (Guid c, Guid subC) = await SeedStudioAsync(personalNumber: false);
        Guid c1 = await SeedChargeAsync(b, subB, six, 20m, "eur");
        Guid c2 = await SeedChargeAsync(c, subC, six.AddHours(1), 2000m, "all");
        await SeedChargeAsync(c, subC, six.AddHours(2), 2000m, "all");
        await SeedRefundAsync(b, subB, c1, six.AddHours(3));
        await SeedRefundAsync(c, subC, c2, six.AddHours(4));
        await SeedCashActivationAsync(b, subB, six.AddHours(5));

        CommandCounter counter = new();
        using IHost host = await BuildHost(counter);
        using HttpClient client = host.GetTestServer().CreateClient();
        string admin = BuildToken("admin", null);

        await ListAsync(client, admin, "2031-02"); // warm-up: model building, first connection
        counter.Count = 0;
        InvoicesToIssueResponse first = await ListAsync(client, admin, "2031-02");
        int forOne = counter.Count;
        counter.Count = 0;
        InvoicesToIssueResponse second = await ListAsync(client, admin, "2031-03");
        int forSix = counter.Count;

        first.Items.Should().ContainSingle();
        second.Items.Should().HaveCount(6);
        second.Items.Select(i => i.Kind).Should().BeEquivalentTo(["Charge", "Charge", "Charge", "Refund", "Refund", "ManualActivation"]);
        forSix.Should().Be(forOne, "the list must not read once per row");
    }

    // ---- CASH-PLANS: payments recorded by hand, as the admin's form sends them ----

    /// <summary>What the admin's page reads, kept as the text it came in: the form sends the period end back unchanged.</summary>
    private static async Task<string?> PeriodEndShownAsync(HttpClient client, string admin, Guid studioId)
    {
        HttpResponseMessage response = await client.SendAsync(
            Request(HttpMethod.Get, $"/api/v1/platform/subscriptions?studioId={studioId}", admin));
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.EnumerateArray().Single().GetProperty("currentPeriodEnd").GetString();
    }

    private static Task<HttpResponseMessage> RecordPaymentAsync(
        HttpClient client, string admin, Guid studioId, Guid planId, string method, string? expectedPeriodEnd) =>
        client.SendAsync(Request(HttpMethod.Post, $"/api/v1/platform/studios/{studioId}/subscription/activate", admin,
            new { planId, paymentMethod = method, expectedPeriodEnd }));

    [Fact]
    public async Task PaymentsRecordedByHand_EachHasItsInvoice_TwoAtOnceRecordOneMonth_AndNoFigureMoves()
    {
        (Guid studioId, Guid subscriptionId) = await SeedStudioAsync(personalNumber: false); // on a plan that costs nothing
        Guid planId;
        await using (AppDbContext seed = fixture.CreateDbContext(Guid.Empty))
        {
            Plan plan = new() { Name = $"Paid {Guid.NewGuid():N}"[..20] };
            plan.Prices.Add(new PlanPrice { Interval = BillingInterval.Monthly, Price = 49m });
            seed.Plans.Add(plan);
            await seed.SaveChangesAsync();
            planId = plan.Id;
        }

        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();
        string admin = BuildToken("admin", null);

        // The first month, paid in cash.
        string? shown = await PeriodEndShownAsync(client, admin, studioId);
        HttpResponseMessage first = await RecordPaymentAsync(client, admin, studioId, planId, "Cash", shown);
        first.StatusCode.Should().Be(HttpStatusCode.OK, await first.Content.ReadAsStringAsync());
        SubscriptionResponse started = (await first.Content.ReadFromJsonAsync<SubscriptionResponse>())!;
        started.Renewal.Should().BeFalse();

        // The next one by transfer, sent twice at the same moment with the same date.
        shown = await PeriodEndShownAsync(client, admin, studioId);
        HttpResponseMessage[] both = await Task.WhenAll(
            RecordPaymentAsync(client, admin, studioId, planId, "BankTransfer", shown),
            RecordPaymentAsync(client, admin, studioId, planId, "BankTransfer", shown));
        both.Select(r => r.StatusCode).Should().BeEquivalentTo([HttpStatusCode.OK, HttpStatusCode.Conflict]);
        SubscriptionResponse renewed =
            (await both.Single(r => r.IsSuccessStatusCode).Content.ReadFromJsonAsync<SubscriptionResponse>())!;
        renewed.Renewal.Should().BeTrue();
        renewed.CurrentPeriodEnd.Should().BeCloseTo(started.CurrentPeriodEnd.AddMonths(1), TimeSpan.FromMilliseconds(1));

        // And a third, straight after it: the same amounts within seconds, and still a payment of its own.
        HttpResponseMessage third = await RecordPaymentAsync(
            client, admin, studioId, planId, "BankTransfer", await PeriodEndShownAsync(client, admin, studioId));
        third.StatusCode.Should().Be(HttpStatusCode.OK, await third.Content.ReadAsStringAsync());

        List<InvoiceToIssueResponse> items = (await ListAsync(client, admin, MonthOf(DateTime.UtcNow))).Items
            .Where(i => i.StudioId == studioId).OrderBy(i => i.PeriodStart).ToList();
        items.Should().HaveCount(3);
        items.Should().OnlyContain(i => i.Kind == "ManualActivation" && i.Amount == 49m);
        items[0].DueBy.Should().Be(items[0].ReceivedAt, "cash is invoiced at once");
        items[1].DueBy.Should().Be(items[1].ReceivedAt.AddHours(72));
        items[1].PeriodStart.Should().BeCloseTo(started.CurrentPeriodEnd, TimeSpan.FromMilliseconds(1), "the invoice names the month that was paid for");
        items[2].PeriodStart.Should().BeCloseTo(renewed.CurrentPeriodEnd, TimeSpan.FromMilliseconds(1));

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        List<SubscriptionRevenueEvent> ledger = await db.SubscriptionRevenueEvents.AsNoTracking()
            .Where(e => e.SubscriptionId == subscriptionId).ToListAsync();
        MrrMovementTotals movements = RevenueLedgerRules.MovementsFor(ledger);
        movements.Net.Should().Be(49m);
        movements.New.Should().Be(49m, "only the first month is new revenue");
        movements.Expansion.Should().Be(0m);

        List<string?> audit = await db.AuditLogEntries.IgnoreQueryFilters().AsNoTracking()
            .Where(e => e.StudioId == studioId && e.Action == AuditActions.SubscriptionActivatedManually)
            .OrderBy(e => e.CreatedAt).Select(e => e.Metadata).ToListAsync();
        audit.Select(m => JsonDocument.Parse(m!).RootElement.GetProperty("renewal").GetBoolean()).Should().Equal(false, true, true);
    }

    // ---- seeding ----

    private Guid? _planId;

    private async Task<Guid> PlanAsync()
    {
        if (_planId is { } existing) return existing;
        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);
        Plan plan = new() { Name = $"Plan {Guid.NewGuid():N}"[..20] };
        ctx.Plans.Add(plan);
        await ctx.SaveChangesAsync();
        _planId = plan.Id;
        return plan.Id;
    }

    private async Task<(Guid StudioId, Guid SubscriptionId)> SeedStudioAsync(bool personalNumber)
    {
        Guid planId = await PlanAsync();
        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);
        Studio studio = new()
        {
            Name = $"Studio {Guid.NewGuid():N}"[..20],
            Slug = $"s-{Guid.NewGuid():N}"[..20],
            City = "Tirana",
            IsActive = true,
            Currency = "ALL",
            TrialExpiresAt = DateTime.UtcNow.AddDays(14),
        };
        ctx.Studios.Add(studio);
        await ctx.SaveChangesAsync();
        Subscription subscription = new()
        {
            StudioId = studio.Id,
            PlanId = planId,
            Status = SubscriptionStatus.Active,
            TrialExpiresAt = DateTime.UtcNow,
            GracePeriodEnd = DateTime.UtcNow,
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(30),
        };
        ctx.Subscriptions.Add(subscription);
        StudioBillingDetails details = BillingDetailsTestData.Complete(studio.Id);
        if (personalNumber)
        {
            details.BillingName = "Test Owner";
            details.Nipt = null;
            details.EncryptedPersonalNumber = new PersonalNumberProtector(_keys).Protect(BillingDetailsTestData.FakePersonalNumber);
            details.PersonalNumberLast3 = "99Z";
        }

        ctx.StudioBillingDetails.Add(details);
        await ctx.SaveChangesAsync();
        return (studio.Id, subscription.Id);
    }

    private async Task<Guid> SeedChargeAsync(Guid studioId, Guid subscriptionId, DateTime paidAt, decimal amount, string currency)
    {
        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);
        SubscriptionInvoicePayment charge = new()
        {
            SubscriptionId = subscriptionId,
            StudioId = studioId,
            PokChargeId = $"chg-{Guid.NewGuid():N}",
            AmountPaid = amount,
            Currency = currency,
            PaidAt = paidAt,
            PeriodStart = paidAt,
        };
        ctx.SubscriptionInvoicePayments.Add(charge);
        await ctx.SaveChangesAsync();
        return charge.Id;
    }

    private async Task SeedRefundAsync(Guid studioId, Guid subscriptionId, Guid chargeId, DateTime paidAt)
    {
        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);
        ctx.SubscriptionRefunds.Add(new SubscriptionRefund
        {
            SubscriptionId = subscriptionId,
            StudioId = studioId,
            SubscriptionInvoicePaymentId = chargeId,
            Method = RefundMethod.BankTransfer,
            Amount = 5m,
            Currency = "eur",
            Status = RefundStatus.Succeeded,
            PaidAt = paidAt,
            InitiatedByUserId = Guid.NewGuid(),
        });
        await ctx.SaveChangesAsync();
    }

    private async Task SeedCashActivationAsync(Guid studioId, Guid subscriptionId, DateTime occurredAt)
    {
        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);
        ctx.SubscriptionRevenueEvents.Add(new SubscriptionRevenueEvent
        {
            SubscriptionId = subscriptionId,
            StudioId = studioId,
            OccurredAt = occurredAt,
            Type = RevenueEventType.New,
            PlanId = await PlanAsync(),
            Interval = BillingInterval.Monthly,
            MrrAfter = 29m,
            Currency = "eur",
            Source = nameof(ActivateSubscriptionManuallyHandler),
        });
        await ctx.SaveChangesAsync();
    }

    private static string MonthOf(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(utc, TimeZoneInfo.FindSystemTimeZoneById("Europe/Tirane")).ToString("yyyy-MM");

    private static async Task<InvoicesToIssueResponse> ListAsync(HttpClient client, string token, string month)
    {
        HttpResponseMessage response = await client.SendAsync(Request(HttpMethod.Get, $"{ListPath}?month={month}", token));
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<InvoicesToIssueResponse>())!;
    }

    private sealed class CommandCounter : DbCommandInterceptor
    {
        public int Count;

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Count);
            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<object> result,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Count);
            return ValueTask.FromResult(result);
        }
    }

    private async Task<IHost> BuildHost(CommandCounter? counter = null)
    {
        ISubscriptionAccessService subscriptions = Substitute.For<ISubscriptionAccessService>();
        subscriptions.IsStudioActiveAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(true);
        subscriptions.GetSnapshotAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(new SubscriptionSnapshot(SubscriptionStatus.Active, null, DateTime.MinValue));
        IPlanLimitService planLimits = Substitute.For<IPlanLimitService>();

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
                    services.AddSingleton(TimeProvider.System);
                    services.AddSingleton<IPersonalNumberProtector>(new PersonalNumberProtector(_keys));
                    services.AddLogging();

                    services.AddDbContext<AppDbContext>(options =>
                    {
                        options.UseTestMySql(fixture.ConnectionString);
                        if (counter is not null) options.AddInterceptors(counter);
                    });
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
                    services.AddRateLimiter(o =>
                    {
                        o.AddPolicy("billing", _ => RateLimitPartition.GetNoLimiter("test"));
                        o.AddPolicy("public-read", _ => RateLimitPartition.GetNoLimiter("test"));
                    });
                });
                webBuilder.Configure(app =>
                {
                    app.UseMiddleware<ExceptionMiddleware>();
                    app.UseRouting();
                    app.UseAuthentication();
                    app.UseMiddleware<TenantMiddleware>();
                    app.UseAuthorization();
                    app.UseRateLimiter();
                    app.UseEndpoints(endpoints =>
                    {
                        endpoints.MapBillingEndpoints();
                        endpoints.MapPlatformEndpoints();
                    });
                });
            });

        return await builder.StartAsync();
    }

    private static HttpRequestMessage Request(HttpMethod method, string path, string token, object? body = null)
    {
        HttpRequestMessage request = new(method, path);
        request.Headers.Add("Authorization", $"Bearer {token}");
        if (body is not null) request.Content = JsonContent.Create(body, body.GetType());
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
