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
using Pena_e_Arte.Tests.Shared;

namespace Pena_e_Arte.IntegrationTests.Endpoints;

/// <summary>RUN10: the private-storage move through the real pipeline and real MySQL, where the query filters and the
/// JSON list columns are real. Storage is two buckets in memory.</summary>
[Collection("Database")]
public class MoveFilesToPrivateStorageEndpointTests(DatabaseFixture fixture)
{
    private const string SigningKeyValue = "private-storage-move-endpoint-test-signing-key!";

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("client", HttpStatusCode.Forbidden)]
    [InlineData("artist", HttpStatusCode.Forbidden)]
    [InlineData("owner", HttpStatusCode.Forbidden)]
    public async Task OnlyAnAdminMayRunIt(string? role, HttpStatusCode expected)
    {
        using IHost host = await BuildHost(new MemoryBuckets());
        using HttpClient client = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await client.SendAsync(Post(1, "DryRun", role is null ? null : BuildToken(role)));

        response.StatusCode.Should().Be(expected);
    }

    [Theory]
    [InlineData(3, "DryRun")]
    [InlineData(1, "Delete")]
    public async Task AnUnknownStepOrMode_Is422(int step, string mode)
    {
        using IHost host = await BuildHost(new MemoryBuckets());
        using HttpClient client = host.GetTestServer().CreateClient();

        (await client.SendAsync(Post(step, mode, BuildToken("admin")))).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task Move_FollowsEveryStudiosRows_DeletedOnesToo_AndIsAuditedOnce()
    {
        Guid studioA = Guid.NewGuid();
        Guid studioB = Guid.NewGuid();
        string photoA = $"{studioA}/clients/{Guid.NewGuid()}/photos/{Guid.NewGuid()}.jpg";
        string photoB = $"{studioB}/clients/{Guid.NewGuid()}/photos/{Guid.NewGuid()}.jpg";
        Guid recordA = await SeedRecordAsync(studioA, photoA, deletedAt: null);
        Guid recordB = await SeedRecordAsync(studioB, photoB, deletedAt: DateTime.UtcNow);
        MemoryBuckets buckets = new();
        buckets.Put(StorageBucket.Public, photoA, "a");
        buckets.Put(StorageBucket.Public, photoB, "b");
        using IHost host = await BuildHost(buckets);
        using HttpClient client = host.GetTestServer().CreateClient();
        string admin = BuildToken("admin");
        int auditsBefore = await CountAuditsAsync();

        StorageMoveResponse dry = await ReadAsync(await client.SendAsync(Post(1, "DryRun", admin)));
        (await PhotosOfAsync(recordA)).Should().Equal(FakeStorage.PublicRef(photoA));
        (await CountAuditsAsync()).Should().Be(auditsBefore, "a dry run changes nothing");

        StorageMoveResponse moved = await ReadAsync(await client.SendAsync(Post(1, "Move", admin)));

        // Rows other tests left in this database name files that are in neither bucket: counted, never touched.
        moved.Should().BeEquivalentTo(new { Copied = 2, RowsUpdated = 2, PublicCopiesDeleted = 2, dry.Missing, StoppedBecause = (string?)null });
        dry.Should().BeEquivalentTo(new { moved.Files, moved.Rows, moved.Copied, moved.RowsUpdated, moved.PublicCopiesDeleted });
        (await PhotosOfAsync(recordA)).Should().Equal(FakeStorage.PrivateRef(photoA));
        (await PhotosOfAsync(recordB)).Should().Equal(FakeStorage.PrivateRef(photoB));
        buckets.Has(StorageBucket.Public, photoA).Should().BeFalse();
        buckets.Has(StorageBucket.Private, photoB).Should().BeTrue();
        (await CountAuditsAsync()).Should().Be(auditsBefore + 1);
    }

    private static async Task<StorageMoveResponse> ReadAsync(HttpResponseMessage response)
    {
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<StorageMoveResponse>())!;
    }

    private async Task<int> CountAuditsAsync()
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        return await db.AuditLogEntries.CountAsync(a => a.Action == "Platform.FilesMovedToPrivateStorage");
    }

    private async Task<List<string>> PhotosOfAsync(Guid recordId)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        return await db.TattooRecords.IgnoreQueryFilters().Where(t => t.Id == recordId).Select(t => t.PhotoUrls).SingleAsync();
    }

    private async Task<Guid> SeedRecordAsync(Guid studioId, string photoKey, DateTime? deletedAt)
    {
        await using AppDbContext db = fixture.CreateDbContext(studioId);
        db.Studios.Add(new Studio { Id = studioId, Name = "Move", Slug = $"move-{studioId:N}", IsActive = true });
        Artist artist = new() { StudioId = studioId, UserId = Guid.NewGuid(), FirstName = "A", LastName = "B" };
        Client clientRow = new() { StudioId = studioId, UserId = Guid.NewGuid(), FirstName = "C", LastName = "D", Email = $"{studioId:N}@test.com" };
        db.Artists.Add(artist);
        db.Clients.Add(clientRow);
        await db.SaveChangesAsync();
        TattooRecord record = new()
        {
            StudioId = studioId,
            ClientId = clientRow.Id,
            ArtistId = artist.Id,
            Description = "d",
            BodyLocation = "Arm",
            CompletedAt = DateTime.UtcNow,
            PhotoUrls = [FakeStorage.PublicRef(photoKey)],
            DeletedAt = deletedAt,
        };
        db.TattooRecords.Add(record);
        await db.SaveChangesAsync();
        return record.Id;
    }

    private static HttpRequestMessage Post(int step, string mode, string? token)
    {
        HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/platform/storage/move-to-private");
        if (token is not null) request.Headers.Add("Authorization", $"Bearer {token}");
        request.Content = JsonContent.Create(new MoveFilesToPrivateStorageRequest(step, mode));
        return request;
    }

    private async Task<IHost> BuildHost(MemoryBuckets buckets)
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
                    services.AddSingleton(buckets.R2);

                    services.AddDbContext<AppDbContext>(options =>
                        options.UseTestMySql(fixture.ConnectionString));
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
