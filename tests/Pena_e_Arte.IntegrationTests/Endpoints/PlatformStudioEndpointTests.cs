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
using Microsoft.IdentityModel.Tokens;
using NSubstitute;
using Pena_e_Arte.API.Endpoints;
using Pena_e_Arte.API.Extensions;
using Pena_e_Arte.API.Middleware;
using Pena_e_Arte.Application.Common.Behaviors;
using Pena_e_Arte.Application.Persistence;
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
    [InlineData("/api/v1/platform/studios/options")]
    public async Task WithoutAToken_Returns401(string path)
    {
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await client.GetAsync(path);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("/api/v1/platform/studios/options", "owner")]
    [InlineData("/api/v1/platform/studios/options", "artist")]
    [InlineData("/api/v1/platform/studios/options", "client")]
    public async Task WithANonAdminToken_Returns403(string path, string role)
    {
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await client.SendAsync(WithToken(path, BuildToken(role)));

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

    // ── Helpers ────────────────────────────────────────────────────────────────

    private async Task<Guid> SeedStudio(string name, bool isActive)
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
        await db.SaveChangesAsync();
        return id;
    }

    private static HttpRequestMessage WithToken(string path, string token)
    {
        HttpRequestMessage request = new(HttpMethod.Get, path);
        request.Headers.Add("Authorization", $"Bearer {token}");
        return request;
    }

    private async Task<IHost> BuildHost()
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
                        options.UseMySql(fixture.ConnectionString, DatabaseServerVersion.MySql));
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
}
