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
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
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
/// RUN17 (D1, D2): the business details for the tax invoice, through the real pipeline (JWT, OwnerOnly/AdminOnly, the
/// tenant filter, MediatR with the validator and the audit behaviour, real MySQL). The owner reads and writes only their
/// own studio's; the admin reads any studio's for the activation form; nobody gets the full personal number back, and
/// the database column holds only its encrypted form.
/// </summary>
[Collection("Database")]
public class BillingDetailsEndpointTests(DatabaseFixture fixture)
{
    private const string SigningKeyValue = "billing-details-endpoint-test-signing-key-32!";
    private const string OwnerPath = "/api/v1/billing/details";
    private static string AdminPath(Guid studioId) => $"/api/v1/platform/studios/{studioId}/billing-details";

    // One key ring for the host and the assertions, so the test can read back what the API stored.
    private readonly EphemeralDataProtectionProvider _keys = new();

    [Fact]
    public async Task WithoutAToken_Returns401()
    {
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        (await client.GetAsync(OwnerPath)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.GetAsync(AdminPath(Guid.NewGuid()))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("artist")]
    [InlineData("client")]
    public async Task OnlyTheOwner_ReadsOrWritesTheirOwnDetails(string role)
    {
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();
        string token = BuildToken(role, Guid.NewGuid());

        (await client.SendAsync(Request(HttpMethod.Get, OwnerPath, token))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.SendAsync(Request(HttpMethod.Put, OwnerPath, token, BillingDetailsTestData.NiptRequest())))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // OwnerOnly also admits the platform admin (support). Without a studio of their own there is nothing to read, and a
    // save must not create a row for no studio.
    [Fact]
    public async Task TheAdminWithoutAStudio_GetsNotFound_AndNothingIsWritten()
    {
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();
        string token = BuildToken("admin", null);

        (await client.SendAsync(Request(HttpMethod.Get, OwnerPath, token))).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.SendAsync(Request(HttpMethod.Put, OwnerPath, token, BillingDetailsTestData.NiptRequest())))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);

        await using AppDbContext db = fixture.CreateDbContext(Guid.NewGuid());
        (await db.StudioBillingDetails.IgnoreQueryFilters().AnyAsync(d => d.StudioId == Guid.Empty)).Should().BeFalse();
    }

    [Theory]
    [InlineData("owner")]
    [InlineData("artist")]
    [InlineData("client")]
    public async Task OnlyTheAdmin_ReadsAnotherStudiosDetails(string role)
    {
        Guid studioId = await SeedStudioAsync();
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await client.SendAsync(Request(HttpMethod.Get, AdminPath(studioId), BuildToken(role, studioId)));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task TheOwnerSavesAPersonalNumber_TheColumnHoldsOnlyCiphertext_AndOnlyTheLastThreeComeBack()
    {
        Guid studioId = await SeedStudioAsync();
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();
        string owner = BuildToken("owner", studioId);

        HttpResponseMessage put = await client.SendAsync(Request(HttpMethod.Put, OwnerPath, owner, BillingDetailsTestData.PersonalNumberRequest()));
        HttpResponseMessage get = await client.SendAsync(Request(HttpMethod.Get, OwnerPath, owner));
        HttpResponseMessage admin = await client.SendAsync(Request(HttpMethod.Get, AdminPath(studioId), BuildToken("admin", null)));

        foreach (HttpResponseMessage response in new[] { put, get, admin })
        {
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            string raw = await response.Content.ReadAsStringAsync();
            raw.Should().NotContain(BillingDetailsTestData.FakePersonalNumber);
            BillingDetailsResponse? body = await response.Content.ReadFromJsonAsync<BillingDetailsResponse>();
            body!.IdKind.Should().Be("PersonalNumber");
            body.PersonalNumberLast3.Should().Be("99Z");
            body.IsComplete.Should().BeTrue();
        }

        await using AppDbContext db = fixture.CreateDbContext(studioId);
        StudioBillingDetails stored = await db.StudioBillingDetails.SingleAsync();
        stored.EncryptedPersonalNumber.Should().NotContain(BillingDetailsTestData.FakePersonalNumber);
        new PersonalNumberProtector(_keys).Unprotect(stored.EncryptedPersonalNumber!).Should().Be(BillingDetailsTestData.FakePersonalNumber);

        AuditLogEntry audit = await db.AuditLogEntries.SingleAsync(e => e.StudioId == studioId && e.Action == AuditActions.StudioBillingDetailsUpdated);
        audit.Metadata.Should().Contain("PersonalNumber").And.NotContain(BillingDetailsTestData.FakePersonalNumber).And.NotContain("Test Owner");
    }

    [Fact]
    public async Task AnotherStudiosOwner_SeesNothingOfIt()
    {
        Guid studioId = await SeedStudioAsync();
        Guid otherStudioId = await SeedStudioAsync();
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();
        await client.SendAsync(Request(HttpMethod.Put, OwnerPath, BuildToken("owner", studioId), BillingDetailsTestData.NiptRequest()));

        BillingDetailsResponse? theirs = await (await client.SendAsync(Request(HttpMethod.Get, OwnerPath, BuildToken("owner", otherStudioId))))
            .Content.ReadFromJsonAsync<BillingDetailsResponse>();

        theirs!.IdKind.Should().Be("None");
        theirs.Nipt.Should().BeNull();
        theirs.BillingName.Should().BeNull();
    }

    [Fact]
    public async Task AMalformedNipt_Returns422_WithoutEchoingIt()
    {
        Guid studioId = await SeedStudioAsync();
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await client.SendAsync(Request(HttpMethod.Put, OwnerPath, BuildToken("owner", studioId),
            BillingDetailsTestData.NiptRequest() with { Nipt = "Q1234567" }));

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await response.Content.ReadAsStringAsync()).Should().NotContain("Q1234567");
    }

    private async Task<Guid> SeedStudioAsync()
    {
        Guid studioId = Guid.NewGuid();
        await using AppDbContext ctx = fixture.CreateDbContext(studioId);
        ctx.Studios.Add(new Studio
        {
            Id = studioId,
            Name = "Billing Details Test",
            Slug = studioId.ToString("N")[..12],
            CountryCode = "AL",
            Currency = "ALL",
        });
        await ctx.SaveChangesAsync();
        return studioId;
    }

    private async Task<IHost> BuildHost()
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

                    services.AddDbContext<AppDbContext>(options => options.UseTestMySql(fixture.ConnectionString));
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

    private static HttpRequestMessage Request(HttpMethod method, string path, string token, UpdateBillingDetailsRequest? body = null)
    {
        HttpRequestMessage request = new(method, path);
        request.Headers.Add("Authorization", $"Bearer {token}");
        if (body is not null) request.Content = JsonContent.Create(body);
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
