using System.IdentityModel.Tokens.Jwt;
using System.Net;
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
using Microsoft.AspNetCore.RateLimiting;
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
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.IntegrationTests.Infrastructure;

namespace Pena_e_Arte.IntegrationTests.Endpoints;

// DELETE /api/v1/payments/pok/connection ("Disconnect POK") through the real authorization pipeline (OwnerOnly),
// MediatR + validators + the audit behaviour and a real MySQL DbContext with the tenant query filters.
[Collection("Database")]
public class DisconnectPokEndpointTests(DatabaseFixture fixture)
{
    private const string SigningKeyValue = "disconnect-pok-endpoint-test-key-32b!!!";
    private readonly IPaymentProvider _provider = Provider();
    private readonly ISecretsProvider _secrets = Substitute.For<ISecretsProvider>();
    private readonly IPokTokenCache _tokenCache = Substitute.For<IPokTokenCache>();

    [Theory]
    [InlineData("artist")]
    [InlineData("client")]
    public async Task Only_the_owner_can_disconnect(string role)
    {
        Guid studio = await SeedConnectedStudioAsync();
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await Send(client, HttpMethod.Delete, BuildToken(studio, role, Guid.NewGuid()), "/api/v1/payments/pok/connection");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        await AssertConnectedAsync(studio, true);
    }

    [Fact]
    public async Task The_owner_disconnects_then_the_studio_reads_as_not_connected_and_cash_only()
    {
        Guid studio = await SeedConnectedStudioAsync();
        Guid other = await SeedConnectedStudioAsync();
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();
        string owner = BuildToken(studio, "owner", Guid.NewGuid());

        (await GetJson(client, owner, "/api/v1/payments/capabilities")).Should().Contain("\"cardPaymentsAvailable\":true");

        HttpResponseMessage response = await Send(client, HttpMethod.Delete, owner, "/api/v1/payments/pok/connection");

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await GetJson(client, owner, "/api/v1/payments/pok/connection")).Should().Contain("\"connected\":false");
        string capabilities = await GetJson(client, owner, "/api/v1/payments/capabilities");
        capabilities.Should().Contain("\"cardPaymentsAvailable\":false").And.Contain("provider_not_connected");
        await _secrets.Received(1).DeleteSecretAsync($"studios/{studio}/pok", Arg.Any<CancellationToken>());
        await AssertConnectedAsync(other, true);

        await using AppDbContext db = fixture.CreateDbContext(studio);
        AuditLogEntry audit = await db.AuditLogEntries.IgnoreQueryFilters()
            .SingleAsync(a => a.StudioId == studio && a.Action == AuditActions.PokAccountDisconnected);
        audit.ActorRole.Should().Be("owner");
        audit.Metadata.Should().NotContain("merchant");

        // A repeat is a no-op: 204 again, and no second audit entry.
        (await Send(client, HttpMethod.Delete, owner, "/api/v1/payments/pok/connection")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        await using AppDbContext db2 = fixture.CreateDbContext(studio);
        (await db2.AuditLogEntries.IgnoreQueryFilters().CountAsync(a => a.StudioId == studio && a.Action == AuditActions.PokAccountDisconnected))
            .Should().Be(1);
    }

    [Fact]
    public async Task A_held_deposit_refuses_with_409_and_another_studios_payments_dont_count()
    {
        Guid studio = await SeedConnectedStudioAsync();
        Guid other = await SeedConnectedStudioAsync();
        await AddPaymentAsync(other, PaymentStatus.Captured, paidAt: null);
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        // The other studio's held deposit doesn't block this one (tenant filter).
        (await GetJson(client, BuildToken(studio, "owner", Guid.NewGuid()), "/api/v1/payments/pok/connection"))
            .Should().Contain("\"paymentsInProgress\":0");

        string otherOwner = BuildToken(other, "owner", Guid.NewGuid());
        HttpResponseMessage response = await Send(client, HttpMethod.Delete, otherOwner, "/api/v1/payments/pok/connection");

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        string json = await response.Content.ReadAsStringAsync();
        json.Should().Contain("POK_PAYMENTS_IN_PROGRESS").And.Contain("\"inProgressCount\":1")
            .And.Contain("You have 1 card payment still in progress.");
        await AssertConnectedAsync(other, true);
    }

    [Fact]
    public async Task Refundable_payments_need_the_confirmed_count()
    {
        Guid studio = await SeedConnectedStudioAsync();
        await AddPaymentAsync(studio, PaymentStatus.Paid, paidAt: DateTime.UtcNow.AddDays(-3));
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();
        string owner = BuildToken(studio, "owner", Guid.NewGuid());

        (await GetJson(client, owner, "/api/v1/payments/pok/connection")).Should().Contain("\"refundableCardPayments\":1");

        HttpResponseMessage first = await Send(client, HttpMethod.Delete, owner, "/api/v1/payments/pok/connection");
        first.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await first.Content.ReadAsStringAsync()).Should().Contain("POK_DISCONNECT_CONFIRMATION_REQUIRED")
            .And.Contain("\"refundableCount\":1").And.Contain("\"savedCardCount\":0");
        await AssertConnectedAsync(studio, true);

        HttpResponseMessage confirmed = await Send(client, HttpMethod.Delete, owner, "/api/v1/payments/pok/connection?confirmRefundableCount=1");
        confirmed.StatusCode.Should().Be(HttpStatusCode.NoContent);
        await AssertConnectedAsync(studio, false);
    }

    [Fact]
    public async Task A_negative_count_is_a_validation_error()
    {
        Guid studio = await SeedConnectedStudioAsync();
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await Send(client, HttpMethod.Delete, BuildToken(studio, "owner", Guid.NewGuid()), "/api/v1/payments/pok/connection?confirmRefundableCount=-1");

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        await AssertConnectedAsync(studio, true);
    }

    private static IPaymentProvider Provider()
    {
        IPaymentProvider provider = Substitute.For<IPaymentProvider>();
        provider.Capabilities.Returns(new PaymentProviderCapabilities(
            SupportsAuthCapture: true, SupportsHoldExpiry: true, SupportedCurrencies: ["ALL", "EUR"], Environment: "staging"));
        return provider;
    }

    private async Task<Guid> SeedConnectedStudioAsync()
    {
        Guid tenantId = Guid.NewGuid();
        await using AppDbContext ctx = fixture.CreateDbContext(tenantId);
        ctx.Studios.Add(new Studio
        {
            Id = tenantId,
            Name = "Mine",
            Slug = tenantId.ToString("N")[..8],
            CountryCode = "PT",
            Currency = "EUR",
            PokMerchantId = "merchant-test",
        });
        ctx.StudioCredentialRefs.Add(new StudioCredentialRef
        {
            StudioId = tenantId,
            Provider = CredentialProvider.Pok,
            SecretPath = $"studios/{tenantId}/pok",
        });
        await ctx.SaveChangesAsync();
        return tenantId;
    }

    private async Task AddPaymentAsync(Guid tenantId, PaymentStatus status, DateTime? paidAt)
    {
        await using AppDbContext ctx = fixture.CreateDbContext(tenantId);
        Artist artist = new() { StudioId = tenantId, FirstName = "A", LastName = "B", Email = $"{Guid.NewGuid():N}@a.test" };
        Client client = new() { StudioId = tenantId, FirstName = "C", LastName = "D", Email = $"{Guid.NewGuid():N}@c.test" };
        ctx.Artists.Add(artist);
        ctx.Clients.Add(client);
        await ctx.SaveChangesAsync();
        DateTime start = DateTime.UtcNow.AddDays(7);
        Appointment appointment = new()
        {
            StudioId = tenantId,
            ArtistId = artist.Id,
            ClientId = client.Id,
            Date = start,
            EndDate = start.AddHours(1),
            DurationMinutes = 60,
            Status = AppointmentStatus.Confirmed,
            DepositStatus = DepositStatus.Paid,
            DepositAmount = 50m,
        };
        ctx.Appointments.Add(appointment);
        await ctx.SaveChangesAsync();
        ctx.Payments.Add(new Payment
        {
            StudioId = tenantId,
            AppointmentId = appointment.Id,
            ClientId = client.Id,
            Amount = 50m,
            Currency = "EUR",
            Status = status,
            Method = ClientPaymentMethod.Card,
            Provider = "pok",
            ProviderReferenceId = $"order-{Guid.NewGuid():N}",
            PaidAt = paidAt,
        });
        await ctx.SaveChangesAsync();
    }

    private async Task AssertConnectedAsync(Guid tenantId, bool connected)
    {
        await using AppDbContext db = fixture.CreateDbContext(tenantId);
        Studio studio = await db.Studios.IgnoreQueryFilters().SingleAsync(s => s.Id == tenantId);
        (studio.PokMerchantId is not null).Should().Be(connected);
        (await db.StudioCredentialRefs.IgnoreQueryFilters().AnyAsync(c => c.StudioId == tenantId)).Should().Be(connected);
    }

    private static async Task<HttpResponseMessage> Send(HttpClient client, HttpMethod method, string token, string url)
    {
        HttpRequestMessage request = new(method, url);
        request.Headers.Add("Authorization", $"Bearer {token}");
        return await client.SendAsync(request);
    }

    private static async Task<string> GetJson(HttpClient client, string token, string url)
    {
        HttpResponseMessage response = await Send(client, HttpMethod.Get, token, url);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return await response.Content.ReadAsStringAsync();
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
                    services.AddSingleton(Substitute.For<IJobScheduler>());
                    services.AddSingleton(_provider);
                    services.AddSingleton(_secrets);
                    services.AddSingleton(_tokenCache);
                    services.AddSingleton(TimeProvider.System);

                    services.AddDbContext<AppDbContext>(options =>
                        options.UseMySql(fixture.ConnectionString, DatabaseServerVersion.MySql));
                    services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());

                    Assembly applicationAssembly = typeof(ValidationBehavior<,>).Assembly;
                    services.AddMediatR(cfg => cfg.RegisterServicesFromAssembly(applicationAssembly));
                    services.AddValidatorsFromAssembly(applicationAssembly);
                    services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));
                    services.AddTransient(typeof(IPipelineBehavior<,>), typeof(PlanLimitBehavior<,>));
                    services.AddTransient(typeof(IPipelineBehavior<,>), typeof(AuditLogBehavior<,>));

                    // The real "billing" policy needs Redis (BillingRateLimitingTests covers it); this
                    // test is about authorization and the response shape, so the policy is a no-op here.
                    services.AddRateLimiter(o => o.AddPolicy("billing",
                        _ => RateLimitPartition.GetNoLimiter("test")));

                    services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
                        .AddJwtBearer(o =>
                        {
                            o.TokenValidationParameters = new TokenValidationParameters
                            {
                                ValidIssuer = "iss",
                                ValidAudience = "aud",
                                IssuerSigningKey = new SymmetricSecurityKey(
                                    Encoding.UTF8.GetBytes(SigningKeyValue)),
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
                    app.UseRateLimiter();
                    app.UseAuthorization();
                    app.UseEndpoints(endpoints => endpoints.MapPaymentEndpoints());
                });
            });

        return await builder.StartAsync();
    }

    private static string BuildToken(Guid tenantId, string role, Guid userId) =>
        new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: "iss", audience: "aud",
            claims:
            [
                new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
                new Claim(ClaimTypes.Role, role),
                new Claim("tenant_id", tenantId.ToString()),
            ],
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKeyValue)),
                SecurityAlgorithms.HmacSha256)));
}
