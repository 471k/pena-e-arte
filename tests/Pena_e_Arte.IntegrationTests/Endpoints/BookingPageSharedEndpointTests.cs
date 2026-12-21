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
using Pena_e_Arte.Tests.Shared;
using Pena_e_Arte.IntegrationTests.Infrastructure;

namespace Pena_e_Arte.IntegrationTests.Endpoints;

/// <summary>
/// OWNER-DASHBOARD (21 Dec 2026): POST /api/v1/studios/me/booking-page-shared through the real authentication,
/// authorization, tenant middleware and MediatR pipeline against real MySQL. Only an owner may mark it, and only
/// their own studio changes (the tenant comes from the token, never from the request).
/// </summary>
[Collection("Database")]
public class BookingPageSharedEndpointTests(DatabaseFixture fixture)
{
    private const string SigningKeyValue = "booking-page-shared-endpoint-test-key-32-bytes!";
    private const string Route = "/api/v1/studios/me/booking-page-shared";

    [Fact]
    public async Task WithoutAToken_Is401()
    {
        Guid studioId = await SeedStudio();
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await client.PostAsync(Route, null);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await SharedAt(studioId)).Should().BeNull();
    }

    [Theory]
    [InlineData("artist")]
    [InlineData("client")]
    public async Task ANonOwner_Is403_AndNothingChanges(string role)
    {
        Guid studioId = await SeedStudio();
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await Send(client, BuildToken(studioId, Guid.NewGuid(), role));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await SharedAt(studioId)).Should().BeNull();
    }

    [Fact]
    public async Task AnOwner_Is204_AndOnlyTheirOwnStudioIsMarked_Once()
    {
        Guid mine = await SeedStudio();
        Guid other = await SeedStudio();
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();
        string token = BuildToken(mine, Guid.NewGuid(), "owner");

        HttpResponseMessage first = await Send(client, token);
        first.StatusCode.Should().Be(HttpStatusCode.NoContent, await first.Content.ReadAsStringAsync());
        DateTime? firstAt = await SharedAt(mine);
        firstAt.Should().NotBeNull();

        HttpResponseMessage again = await Send(client, token);
        again.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await SharedAt(mine)).Should().Be(firstAt, "sharing again keeps the first time");
        (await SharedAt(other)).Should().BeNull("another studio's owner can't mark it");
    }

    private static Task<HttpResponseMessage> Send(HttpClient client, string token)
    {
        HttpRequestMessage request = new(HttpMethod.Post, Route);
        request.Headers.Add("Authorization", $"Bearer {token}");
        return client.SendAsync(request);
    }

    private async Task<Guid> SeedStudio()
    {
        Guid id = Guid.NewGuid();
        await using AppDbContext ctx = fixture.CreateDbContext(id);
        ctx.Studios.Add(new Studio { Id = id, Name = "Test", Slug = id.ToString("N")[..8], CountryCode = "AL", Currency = "EUR" });
        await ctx.SaveChangesAsync();
        return id;
    }

    private async Task<DateTime?> SharedAt(Guid studioId)
    {
        await using AppDbContext ctx = fixture.CreateDbContext(studioId);
        return await ctx.Studios.AsNoTracking().Where(s => s.Id == studioId).Select(s => s.BookingPageSharedAt).SingleAsync();
    }

    private async Task<IHost> BuildHost()
    {
        // TenantMiddleware resolves ISubscriptionAccessService to check trial/suspension state
        // for every authenticated request — this narrow test host has no real Stripe/DB-backed
        // implementation wired, so it's stubbed the same way ClientArtistEndpointAuthorizationTests
        // stubs it.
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
                    services.AddSingleton(FakeStorage.Create());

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
                    app.UseAuthorization();
                    app.UseEndpoints(endpoints => endpoints.MapStudioEndpoints());
                });
            });

        return await builder.StartAsync();
    }

    private static string BuildToken(Guid? tenantId, Guid userId, string role)
    {
        List<Claim> claims =
        [
            new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
            new Claim(ClaimTypes.Role, role),
        ];
        if (tenantId is Guid tid) claims.Add(new Claim("tenant_id", tid.ToString()));

        return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: "iss", audience: "aud",
            claims: claims,
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKeyValue)),
                SecurityAlgorithms.HmacSha256)));
    }
}
