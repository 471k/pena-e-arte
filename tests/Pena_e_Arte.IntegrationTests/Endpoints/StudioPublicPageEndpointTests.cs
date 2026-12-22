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
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using NSubstitute;
using Pena_e_Arte.API.Endpoints;
using Pena_e_Arte.API.Extensions;
using Pena_e_Arte.API.Middleware;
using Pena_e_Arte.Application.Common.Behaviors;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Public.Queries;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Contracts.Responses.Public;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.IntegrationTests.Infrastructure;
using Pena_e_Arte.Tests.Shared;

namespace Pena_e_Arte.IntegrationTests.Endpoints;

/// <summary>
/// STUDIO-PAGE (22 Dec 2026): GET and PUT /api/v1/studios/me/public-page through the real authentication, authorization,
/// tenant middleware and MediatR pipeline (validation and audit) against real MySQL, then the public answer.
/// </summary>
[Collection("Database")]
public class StudioPublicPageEndpointTests(DatabaseFixture fixture)
{
    private const string SigningKeyValue = "studio-public-page-endpoint-test-key-32-bytes!";
    private const string Route = "/api/v1/studios/me/public-page";

    [Fact]
    public async Task WithoutAToken_BothAre401()
    {
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        (await http.GetAsync(Route)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await http.PutAsJsonAsync(Route, new { description = "x" })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("artist")]
    [InlineData("client")]
    public async Task ANonOwner_Is403_AndNothingChanges(string role)
    {
        Guid studioId = await SeedStudio("Before");
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();
        string token = BuildToken(studioId, role, Guid.NewGuid());

        (await Send(http, HttpMethod.Get, token)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await Send(http, HttpMethod.Put, token, new { description = "After" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        (await Read(studioId)).Description.Should().Be("Before");
    }

    [Fact]
    public async Task AnOwner_SavesAndReadsBack_OnlyTheirOwnStudio_WithOneAuditEntry()
    {
        Guid mine = await SeedStudio("Before");
        Guid theirs = await SeedStudio("Theirs");
        Guid ownerId = Guid.NewGuid();
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();
        string token = BuildToken(mine, "owner", ownerId);
        string cover = FakeStorage.PublicRef($"{mine}/portfolio/{Guid.NewGuid()}.webp");
        string logo = FakeStorage.PublicRef($"{mine}/portfolio/{Guid.NewGuid()}.png");
        // A studio id in the body is not read: the studio is the caller's.
        object body = new { studioId = theirs, description = " Fine line. ", coverImageUrl = cover, logoUrl = logo };

        HttpResponseMessage put = await Send(http, HttpMethod.Put, token, body);
        put.StatusCode.Should().Be(HttpStatusCode.OK, await put.Content.ReadAsStringAsync());
        (await Send(http, HttpMethod.Put, token, body)).StatusCode.Should().Be(HttpStatusCode.OK);

        JsonElement read = await (await Send(http, HttpMethod.Get, token)).Content.ReadFromJsonAsync<JsonElement>();
        read.GetProperty("description").GetString().Should().Be("Fine line.");
        read.GetProperty("coverImageUrl").GetString().Should().Be(cover);
        read.GetProperty("logoUrl").GetString().Should().Be(logo);
        read.GetProperty("slug").GetString().Should().Be(mine.ToString("N")[..12]);
        (await Read(theirs)).Description.Should().Be("Theirs");

        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);
        List<AuditLogEntry> entries = await ctx.AuditLogEntries.IgnoreQueryFilters().AsNoTracking()
            .Where(e => e.TargetId == mine && e.Action == AuditActions.StudioPublicPageChanged).ToListAsync();
        AuditLogEntry entry = entries.Should().ContainSingle("the second save changed nothing").Subject;
        entry.ActorUserId.Should().Be(ownerId);
        entry.StudioId.Should().Be(mine);
        (entry.Metadata ?? "").Should().NotContain("Fine line").And.NotContain("portfolio");
    }

    [Fact]
    public async Task AnotherStudiosPicture_Is422_AndNothingIsSaved()
    {
        Guid mine = await SeedStudio("Before");
        Guid theirs = await SeedStudio("Theirs");
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await Send(http, HttpMethod.Put, BuildToken(mine, "owner", Guid.NewGuid()),
            new { description = "After", logoUrl = FakeStorage.PublicRef($"{theirs}/portfolio/{Guid.NewGuid()}.png") });

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString().Should().Be("Upload the picture again.");
        (await Read(mine)).Description.Should().Be("Before");
    }

    [Fact]
    public async Task ThePublicAnswer_HasTheClosureDates_AsPlainDates_AndNeverItsReason()
    {
        Guid studioId = await SeedStudio("Fine line.");
        const string reason = "Ana is having surgery";
        DateTime today = DateTime.UtcNow.Date;
        await using (AppDbContext ctx = fixture.CreateDbContext(studioId))
        {
            Studio studio = await ctx.Studios.SingleAsync(s => s.Id == studioId);
            studio.LogoUrl = FakeStorage.PublicRef($"{studioId}/portfolio/logo.png");
            ctx.StudioClosures.Add(new StudioClosure { StudioId = studioId, StartDate = today.AddDays(2), EndDate = today.AddDays(4), Reason = reason });
            await ctx.SaveChangesAsync();
        }

        // No tenant, as an anonymous visitor's request has none.
        await using AppDbContext anonymous = fixture.CreateDbContext(Guid.Empty);
        PublicStudioResponse? answer = await new GetPublicStudioHandler(anonymous, TimeProvider.System)
            .Handle(new GetPublicStudioQuery(studioId.ToString("N")[..12]), default);
        string json = JsonSerializer.Serialize(answer, JsonSerializerOptions.Web);

        json.Should().Contain($"\"upcomingClosures\":[{{\"startDate\":\"{today.AddDays(2):yyyy-MM-dd}\",\"endDate\":\"{today.AddDays(4):yyyy-MM-dd}\"}}]");
        json.Should().Contain("\"logoUrl\":\"").And.NotContain("surgery").And.NotContain("reason");
    }

    // ── Helpers ───────────────────────────────────────────────────────────────────────────────────────────

    private async Task<Guid> SeedStudio(string description)
    {
        Guid id = Guid.NewGuid();
        await using AppDbContext ctx = fixture.CreateDbContext(id);
        ctx.Studios.Add(new Studio { Id = id, Name = "Test", Slug = id.ToString("N")[..12], CountryCode = "AL", Currency = "EUR", Description = description });
        await ctx.SaveChangesAsync();
        return id;
    }

    private async Task<Studio> Read(Guid studioId)
    {
        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);
        return await ctx.Studios.AsNoTracking().SingleAsync(s => s.Id == studioId);
    }

    private static Task<HttpResponseMessage> Send(HttpClient http, HttpMethod method, string token, object? body = null)
    {
        HttpRequestMessage request = new(method, Route);
        if (body is not null) request.Content = JsonContent.Create(body);
        request.Headers.Add("Authorization", $"Bearer {token}");
        return http.SendAsync(request);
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
                    services.AddSingleton(TimeProvider.System);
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

    private static string BuildToken(Guid? tenantId, string role, Guid userId)
    {
        List<Claim> claims =
        [
            new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
            new Claim(ClaimTypes.Role, role),
        ];
        if (tenantId is Guid id) claims.Add(new Claim("tenant_id", id.ToString()));

        return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: "iss", audience: "aud",
            claims: claims,
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKeyValue)),
                SecurityAlgorithms.HmacSha256)));
    }
}
