using System.Data.Common;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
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
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using NSubstitute;
using Pena_e_Arte.API.Endpoints;
using Pena_e_Arte.API.Extensions;
using Pena_e_Arte.API.Middleware;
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
/// D08 (29 Nov 2026): the platform studio endpoints that replace GET /api/v1/studios, through the REAL
/// pipeline: real MediatR container and validators, real JWT authentication and the AdminOnly policy,
/// real MySQL. The shared database holds other tests' studios, so each test seeds studios under its own
/// unique name prefix and reads only those.
/// </summary>
[Collection("Database")]
public class PlatformStudioEndpointTests(DatabaseFixture fixture)
{
    private const string SigningKeyValue = "platform-studio-endpoint-test-signing-key-32b!";

    [Theory]
    [InlineData("GET", "/api/v1/platform/studios/options")]
    [InlineData("POST", "/api/v1/platform/studios/search")]
    public async Task WithoutAToken_Returns401(string method, string path)
    {
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await client.SendAsync(Request(method, path, token: null));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("GET", "/api/v1/platform/studios/options", "owner")]
    [InlineData("GET", "/api/v1/platform/studios/options", "artist")]
    [InlineData("GET", "/api/v1/platform/studios/options", "client")]
    [InlineData("POST", "/api/v1/platform/studios/search", "owner")]
    [InlineData("POST", "/api/v1/platform/studios/search", "artist")]
    [InlineData("POST", "/api/v1/platform/studios/search", "client")]
    public async Task WithANonAdminToken_Returns403(string method, string path, string role)
    {
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await client.SendAsync(Request(method, path, BuildToken(role)));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Options_AsAdmin_ReturnIdNameActiveOnly_OrderedByName_SuspendedIncluded()
    {
        string prefix = $"Opt{Guid.NewGuid():N}"[..11];
        Guid charlie = await SeedStudio($"{prefix} Charlie", isActive: true);
        Guid alpha = await SeedStudio($"{prefix} Alpha", isActive: false);
        Guid bravo = await SeedStudio($"{prefix} Bravo", isActive: true);

        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();
        HttpResponseMessage response = await client.SendAsync(
            WithToken("/api/v1/platform/studios/options", BuildToken("admin")));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        List<JsonElement> ours = body.RootElement.EnumerateArray()
            .Where(e => e.GetProperty("name").GetString()!.StartsWith(prefix, StringComparison.Ordinal))
            .ToList();

        ours.Select(e => e.GetProperty("id").GetGuid()).Should().Equal(alpha, bravo, charlie);
        ours.Select(e => e.GetProperty("isActive").GetBoolean()).Should().Equal(false, true, true);
        // The slim contract: exactly id, name and isActive on the wire, never the wide studio row.
        foreach (JsonElement option in ours)
        {
            option.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo("id", "name", "isActive");
        }
    }

    // ── The paged admin list (D08 part 2) ───────────────────────────────────────

    [Fact]
    public async Task List_StatusSort_ReproducesThePagesOrder_WithNameAsTheTiebreaker()
    {
        // One studio per effective status, named so that name order alone would give a different sequence.
        string p = Prefix();
        Guid cancelled = await SeedStudio($"{p} a cancelled", true, SubscriptionStatus.Cancelled);
        Guid noSub = await SeedStudio($"{p} b nosub", true);
        Guid activeZ = await SeedStudio($"{p} z active", true, SubscriptionStatus.Active);
        Guid activeC = await SeedStudio($"{p} c active", true, SubscriptionStatus.Active);
        Guid trialing = await SeedStudio($"{p} d trialing", true, SubscriptionStatus.Trialing);
        Guid grace = await SeedStudio($"{p} e grace", true, SubscriptionStatus.GracePeriod);
        Guid pastDue = await SeedStudio($"{p} f pastdue", true, SubscriptionStatus.PastDue);
        // Suspended outranks any subscription status, here an Active one.
        Guid suspended = await SeedStudio($"{p} g suspended", false, SubscriptionStatus.Active);

        AdminStudioListResponse body = await GetList($"search={p}&pageSize=100");

        body.Items.Select(i => i.Id).Should().Equal(
            suspended, pastDue, grace, trialing, activeC, activeZ, noSub, cancelled);
        body.Items.Select(i => i.SubscriptionStatus).Should().Equal(
            "Active", "PastDue", "GracePeriod", "Trialing", "Active", "Active", "NoSubscription", "Cancelled");
        body.Items[0].IsActive.Should().BeFalse("suspension is IsActive; the page shows Suspended from it");
    }

    [Fact]
    public async Task List_NameSort_IgnoresStatus()
    {
        string p = Prefix();
        Guid b = await SeedStudio($"{p} b", false, SubscriptionStatus.Active);
        Guid a = await SeedStudio($"{p} a", true, SubscriptionStatus.Cancelled);

        AdminStudioListResponse body = await GetList($"search={p}&sort=name");

        body.Items.Select(i => i.Id).Should().Equal(a, b);
    }

    [Fact]
    public async Task List_PageBoundaries_LastPartialPage_AndAPageBeyondTheEndIsClamped()
    {
        string p = Prefix();
        List<Guid> ids = await SeedNumbered(p, 25);

        AdminStudioListResponse first = await GetList($"search={p}&pageSize=10&page=1");
        first.Items.Select(i => i.Id).Should().Equal(ids.Take(10));
        first.TotalCount.Should().Be(25);
        first.Page.Should().Be(1);
        first.PageSize.Should().Be(10);
        first.UnfilteredCount.Should().BeGreaterThanOrEqualTo(25, "it counts every studio, not the matches");

        AdminStudioListResponse second = await GetList($"search={p}&pageSize=10&page=2");
        second.Items.Select(i => i.Id).Should().Equal(ids.Skip(10).Take(10));

        AdminStudioListResponse last = await GetList($"search={p}&pageSize=10&page=3");
        last.Items.Select(i => i.Id).Should().Equal(ids.Skip(20), "the last page is partial");

        AdminStudioListResponse beyond = await GetList($"search={p}&pageSize=10&page=9");
        beyond.Page.Should().Be(3, "a page past the end is clamped to the last, as the page clamped it");
        beyond.Items.Select(i => i.Id).Should().Equal(ids.Skip(20));
    }

    [Fact]
    public async Task List_EmptyResult_AndAFilterMatchingNothing()
    {
        string p = Prefix();
        await SeedNumbered(p, 3);

        AdminStudioListResponse none = await GetList($"search={Prefix()}");
        none.Items.Should().BeEmpty();
        none.TotalCount.Should().Be(0);
        none.Page.Should().Be(1);
        none.UnfilteredCount.Should().BeGreaterThanOrEqualTo(3);

        AdminStudioListResponse noMatch = await GetList($"search={p}&status=PastDue");
        noMatch.Items.Should().BeEmpty();
        noMatch.TotalCount.Should().Be(0);
    }

    [Fact]
    public async Task List_SearchMatchesNameOrSlug_CaseInsensitively()
    {
        string p = Prefix();
        Guid byName = await SeedStudio($"{p} Needle Works", true);
        Guid other = await SeedStudio($"{p} Other", true);

        (await GetList($"search={p.ToUpperInvariant()}%20needle")).Items.Select(i => i.Id).Should().Equal(byName);
        // The seeded slug is "s-<id>": searching by a slug fragment finds the studio too.
        string slugFragment = $"s-{other:N}"[..14];
        (await GetList($"search={slugFragment}")).Items.Select(i => i.Id).Should().Equal(other);
    }

    [Fact]
    public async Task List_StatusAndPlanFilters_UseTheEffectiveStatusAndThePlanName()
    {
        string p = Prefix();
        string planName = $"Plan{p}";
        Guid active = await SeedStudio($"{p} 1", true, SubscriptionStatus.Active, planName);
        Guid suspendedActive = await SeedStudio($"{p} 2", false, SubscriptionStatus.Active, planName);
        Guid noSub = await SeedStudio($"{p} 3", true);
        Guid noPlan = await SeedStudio($"{p} 4", true, SubscriptionStatus.Trialing);

        (await GetList($"search={p}&status=Active")).Items.Select(i => i.Id).Should().Equal(active);
        (await GetList($"search={p}&status=Suspended")).Items.Select(i => i.Id).Should().Equal(suspendedActive);
        (await GetList($"search={p}&status=NoSubscription")).Items.Select(i => i.Id).Should().Equal(noSub);
        (await GetList($"search={p}&plan={planName}")).Items.Select(i => i.Id)
            .Should().BeEquivalentTo([active, suspendedActive]);
        (await GetList($"search={p}&plan=none")).Items.Select(i => i.Id).Should().BeEquivalentTo([noSub, noPlan]);

        AdminStudioListItemResponse row = (await GetList($"search={p}&status=Active")).Items.Single();
        row.PlanName.Should().Be(planName);
        row.PlanId.Should().NotBeNull();
        row.CurrentPeriodEnd.Should().NotBeNull();
        AdminStudioListItemResponse noSubRow = (await GetList($"search={p}&status=NoSubscription")).Items.Single();
        noSubRow.SubscriptionStatus.Should().Be("NoSubscription");
        noSubRow.PlanName.Should().BeNull();
        noSubRow.CurrentPeriodEnd.Should().BeNull();
        noSubRow.PlanId.Should().BeNull();
        noSubRow.BilledBy.Should().BeNull();
    }

    [Fact]
    public async Task List_Focus_WithoutAPage_ServesThePageHoldingTheStudio_AtEachSideOfABoundary()
    {
        string p = Prefix();
        List<Guid> ids = await SeedNumbered(p, 25);

        foreach ((int index, int expectedPage) in new[] { (0, 1), (9, 1), (10, 2), (14, 2), (19, 2), (20, 3), (24, 3) })
        {
            AdminStudioListResponse body = await GetList($"search={p}&pageSize=10&focus={ids[index]}");
            body.Page.Should().Be(expectedPage, $"studio #{index} sits on page {expectedPage}");
            body.Items.Select(i => i.Id).Should().Contain(ids[index]);
        }
    }

    [Fact]
    public async Task List_Focus_UnderAStatusSort_CountsEarlierRanksAndSameNamedStudios()
    {
        // Ranks before the focus, same rank with names before it, and two studios sharing its name (ordered by id).
        string p = Prefix();
        for (int i = 0; i < 4; i++) await SeedStudio($"{p} {i:00} pastdue", true, SubscriptionStatus.PastDue);
        for (int i = 0; i < 3; i++) await SeedStudio($"{p} {i:00} trial", true, SubscriptionStatus.Trialing);
        Guid twinA = await SeedStudio($"{p} twin", true, SubscriptionStatus.Trialing);
        Guid twinB = await SeedStudio($"{p} twin", true, SubscriptionStatus.Trialing);
        for (int i = 0; i < 5; i++) await SeedStudio($"{p} {i:00} active", true, SubscriptionStatus.Active);

        AdminStudioListResponse all = await GetList($"search={p}&pageSize=100");
        all.Items.Should().HaveCount(14);
        foreach (Guid twin in new[] { twinA, twinB })
        {
            int index = all.Items.FindIndex(i => i.Id == twin);
            index.Should().BeInRange(7, 8, "4 past due and 3 trials named before it come first");
            AdminStudioListResponse body = await GetList($"search={p}&pageSize=4&focus={twin}");
            body.Page.Should().Be(index / 4 + 1);
            body.Items.Select(i => i.Id).Should().Contain(twin);
        }
    }

    [Fact]
    public async Task List_Focus_LeftOutByTheFilters_ServesPageOne_AndAnExplicitPageWins()
    {
        string p = Prefix();
        List<Guid> ids = await SeedNumbered(p, 15);
        Guid elsewhere = await SeedStudio($"{Prefix()} elsewhere", true);

        (await GetList($"search={p}&pageSize=10&focus={elsewhere}")).Page.Should().Be(1);
        (await GetList($"search={p}&pageSize=10&page=1&focus={ids[12]}")).Page.Should().Be(1, "an explicit page wins");
    }

    [Theory]
    [InlineData("pageSize=0")]
    [InlineData("pageSize=101")]
    [InlineData("page=0")]
    [InlineData("status=Unknown")]
    [InlineData("sort=createdAt")]
    [InlineData("focus=00000000-0000-0000-0000-000000000000")]
    public async Task List_RejectsAnInvalidParameter_With422(string queryString)
    {
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await client.SendAsync(SearchRequest(queryString, BuildToken("admin")));

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    // CASH-PLANS: which button a row offers depends on who bills the plan. The POK plan row is read in the page's own query.
    [Fact]
    public async Task List_SaysWhoBillsEachStudio()
    {
        string p = Prefix();
        Guid cash = await SeedStudio($"{p} cash", true, SubscriptionStatus.Active, $"Plan{p}");
        Guid card = await SeedStudio($"{p} card", true, SubscriptionStatus.Active, $"Plan{p}");
        await SeedStudio($"{p} trial", true, SubscriptionStatus.Trialing);
        await using (AppDbContext db = fixture.CreateDbContext(Guid.Empty))
        {
            foreach (Subscription s in await db.Subscriptions.Where(s => s.StudioId == cash || s.StudioId == card).ToListAsync())
            {
                s.BilledUnitAmount = 20m;
                s.BilledCurrency = "eur";
                if (s.StudioId == cash) continue;
                PokSubscriptionPlan pokPlan = new()
                {
                    PlanId = s.PlanId!.Value,
                    PokMerchantId = $"m-{p}",
                    PokPlanId = $"pok-{p}",
                    Currency = "EUR",
                    Amount = 20m,
                };
                db.PokSubscriptionPlans.Add(pokPlan);
                s.PokSubscriptionId = $"sub-{p}";
                s.PokMerchantId = $"m-{p}";
                s.PokSubscriptionPlanId = pokPlan.Id;
            }
            await db.SaveChangesAsync();
        }

        (await GetList($"search={p}&sort=name")).Items.Select(i => (i.Name, i.BilledBy)).Should().Equal(
            ($"{p} card", "Pok"), ($"{p} cash", "Cash"), ($"{p} trial", null));
    }

    [Fact]
    public async Task List_IsOneQueryPlusCounts_HoweverManyStudiosThereAre()
    {
        string p = Prefix();
        await SeedNumbered(p, 30);
        CommandCounter counter = new();

        using IHost host = await BuildHost(counter);
        using HttpClient client = host.GetTestServer().CreateClient();
        HttpResponseMessage unfiltered = await client.SendAsync(SearchRequest("pageSize=10", BuildToken("admin")));
        unfiltered.StatusCode.Should().Be(HttpStatusCode.OK);
        counter.Count.Should().Be(2, "no filter: the count, then the page");

        counter.Count = 0;
        HttpResponseMessage searched = await client.SendAsync(SearchRequest($"search={p}&pageSize=10", BuildToken("admin")));
        searched.StatusCode.Should().Be(HttpStatusCode.OK);
        counter.Count.Should().Be(3, "with a filter: the matching count, the every-studio count, then the page");
    }

    // ── Helpers ────────────────────────────────────────────────────────────────

    private static string Prefix() => $"L{Guid.NewGuid():N}"[..11];

    private async Task<Guid> SeedStudio(string name, bool isActive, SubscriptionStatus? status = null, string? planName = null)
    {
        Guid id = Guid.NewGuid();
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        db.Studios.Add(new Studio
        {
            Id = id,
            Name = name,
            Slug = $"s-{id:N}"[..28],
            City = "Tirana",
            CountryCode = "AL",
            Currency = "EUR",
            IsActive = isActive,
            TrialExpiresAt = DateTime.UtcNow.AddDays(14),
        });
        if (status is SubscriptionStatus subscriptionStatus)
        {
            Plan? plan = planName is null ? null : await db.Plans.SingleOrDefaultAsync(x => x.Name == planName);
            if (planName is not null && plan is null)
            {
                plan = new Plan { Name = planName };
                db.Plans.Add(plan);
            }
            db.Subscriptions.Add(new Subscription
            {
                StudioId = id,
                PlanId = plan?.Id,
                Status = subscriptionStatus,
                TrialExpiresAt = subscriptionStatus == SubscriptionStatus.Trialing ? DateTime.UtcNow.AddDays(7) : null,
                CurrentPeriodEnd = DateTime.UtcNow.AddDays(20),
                GracePeriodEnd = DateTime.UtcNow.AddDays(30),
            });
        }
        await db.SaveChangesAsync();
        return id;
    }

    // n studios with no subscription, named "<prefix> 00".."<prefix> nn": status order and name order agree.
    private async Task<List<Guid>> SeedNumbered(string prefix, int n)
    {
        List<Guid> ids = [];
        for (int i = 0; i < n; i++) ids.Add(await SeedStudio($"{prefix} {i:00}", true));
        return ids;
    }

    private async Task<AdminStudioListResponse> GetList(string queryString)
    {
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();
        HttpResponseMessage response = await client.SendAsync(SearchRequest(queryString, BuildToken("admin")));
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<AdminStudioListResponse>())!;
    }

    private static HttpRequestMessage WithToken(string path, string token) => Request("GET", path, token);

    private static HttpRequestMessage Request(string method, string path, string? token)
    {
        HttpRequestMessage request = new(new HttpMethod(method), path);
        if (method == "POST") request.Content = JsonContent.Create(new AdminStudioListRequest());
        if (token is not null) request.Headers.Add("Authorization", $"Bearer {token}");
        return request;
    }

    /// <summary>
    /// POST /api/v1/platform/studios/search with the parameters as a JSON body. The tests write the parameters as a
    /// query string ("search=x&amp;pageSize=10") because it reads compactly; this turns them into the body. Values are
    /// sent with the JSON type the API binds (numbers as numbers), so a bad number reaches the validator.
    /// </summary>
    private static HttpRequestMessage SearchRequest(string parameters, string token)
    {
        Dictionary<string, object?> body = [];
        foreach (string pair in parameters.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] kv = pair.Split('=', 2);
            string value = Uri.UnescapeDataString(kv[1]);
            body[kv[0]] = kv[0] is "page" or "pageSize" ? int.Parse(value) : value;
        }
        HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/platform/studios/search")
        {
            Content = JsonContent.Create(body),
        };
        request.Headers.Add("Authorization", $"Bearer {token}");
        return request;
    }

    private async Task<IHost> BuildHost(CommandCounter? counter = null)
    {
        ISubscriptionAccessService subscriptions = Substitute.For<ISubscriptionAccessService>();
        subscriptions.IsStudioActiveAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(true);
        subscriptions.GetSnapshotAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(new SubscriptionSnapshot(SubscriptionStatus.Active, null, DateTime.MinValue));
        IPlanLimitService planLimits = Substitute.For<IPlanLimitService>();
        IIdentityService identity = Substitute.For<IIdentityService>();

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
                    services.AddSingleton(identity);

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
                    services.AddTransient(typeof(IPipelineBehavior<,>), typeof(PlanLimitBehavior<,>));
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
                    app.UseEndpoints(endpoints => endpoints.MapPlatformEndpoints());
                });
            });

        return await builder.StartAsync();
    }

    // Admin/owner token with no tenant_id claim, matching a real platform admin account.
    private static string BuildToken(string role) =>
        new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: "iss", audience: "aud",
            claims:
            [
                new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
                new Claim(ClaimTypes.Role, role),
            ],
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKeyValue)),
                SecurityAlgorithms.HmacSha256)));

    private sealed class CommandCounter : DbCommandInterceptor
    {
        public int Count;

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            Interlocked.Increment(ref Count);
            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Count);
            return ValueTask.FromResult(result);
        }
    }
}
