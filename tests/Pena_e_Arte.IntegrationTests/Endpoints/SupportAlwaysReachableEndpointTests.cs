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
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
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
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.Infrastructure.Services.SupportAssistant;
using Pena_e_Arte.IntegrationTests.Infrastructure;
using Pena_e_Arte.Tests.Shared;

namespace Pena_e_Arte.IntegrationTests.Endpoints;

/// <summary>
/// Phi, 24 Dec 2026: everyone can always reach support, and people with a billing problem need it most. Through the real
/// pipeline: a studio the subscription check turns away can still send, list, read and answer its support requests, and
/// is still turned away everywhere else.
/// </summary>
[Collection("Database")]
public class SupportAlwaysReachableEndpointTests(DatabaseFixture fixture)
{
    private const string SigningKeyValue = "support-always-reachable-test-key-32-bytes!!";
    private const string OtherRoute = "/api/v1/other";

    public enum Problem { Suspended, Expired, PastDue, NoSubscription, ReadOnlyGrace }

    [Theory]
    [InlineData(Problem.Suspended)]
    [InlineData(Problem.Expired)]
    [InlineData(Problem.PastDue)]
    [InlineData(Problem.NoSubscription)]
    [InlineData(Problem.ReadOnlyGrace)]
    public async Task AStudioWithAProblem_CanSendListReadAndAnswer_AndIsStillRefusedElsewhere(Problem problem)
    {
        Guid studioId = Guid.NewGuid();
        await SeedStudioAsync(studioId);
        using IHost host = await BuildHostAsync(problem);
        using HttpClient client = host.GetTestServer().CreateClient();
        client.DefaultRequestHeaders.Add("Authorization", $"Bearer {BuildToken(studioId, Guid.NewGuid(), "owner")}");

        HttpResponseMessage sent = await client.PostAsJsonAsync("/api/v1/feedback",
            new SubmitFeedbackRequest("SupportRequest", "Billing", "We can't get in, please help us."));
        sent.StatusCode.Should().Be(HttpStatusCode.Created);
        Guid id = JsonDocument.Parse(await sent.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetGuid();

        (await client.GetAsync("/api/v1/feedback/mine")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.PostAsJsonAsync($"/api/v1/feedback/{id}/messages", new PostFeedbackMessageRequest("One more thing")))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        (await client.GetAsync($"/api/v1/feedback/{id}/messages")).StatusCode.Should().Be(HttpStatusCode.OK);

        HttpStatusCode elsewhere = (await client.PostAsync(OtherRoute, null)).StatusCode;
        elsewhere.Should().Be(problem == Problem.Suspended ? HttpStatusCode.Forbidden : HttpStatusCode.PaymentRequired);
    }

    // SUPPORT-ASSISTANT 17.1: the assistant is switched off in this host, and none of this needs it.
    [Fact]
    public async Task InASuspendedStudio_AClientsRequestReachesTheOwner_WhoAnswers_AndNobodyElseSeesIt()
    {
        Guid studioId = Guid.NewGuid();
        await SeedStudioAsync(studioId);
        using IHost host = await BuildHostAsync(Problem.Suspended);
        using HttpClient client = Client(host, studioId, "client");
        using HttpClient owner = Client(host, studioId, "owner");
        using HttpClient artist = Client(host, studioId, "artist");
        using HttpClient otherOwner = Client(host, Guid.NewGuid(), "owner");

        JsonElement sent = await JsonOf(await client.PostAsJsonAsync("/api/v1/support/requests",
            new SendSupportRequestRequest("Is my appointment still on?", "Studio", "StudioOwner")));
        sent.GetProperty("routedTo").GetString().Should().Be("StudioOwner");
        string messages = $"/api/v1/feedback/{sent.GetProperty("id").GetGuid()}/messages";

        (await otherOwner.GetAsync(messages)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await artist.GetAsync(messages)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await artist.PostAsJsonAsync(messages, new PostFeedbackMessageRequest("Sneaky"))).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await owner.PostAsJsonAsync(messages, new PostFeedbackMessageRequest("Yes, it is."))).StatusCode.Should().Be(HttpStatusCode.Created);

        (await NewAnswersAsync(client)).Should().Be(1);
        string read = $"/api/v1/support/requests/{sent.GetProperty("id").GetGuid()}/read";
        (await owner.PostAsync(read, null)).StatusCode.Should().Be(HttpStatusCode.NotFound, "only the sender's reading counts");
        (await client.PostAsync(read, null)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await NewAnswersAsync(client)).Should().Be(0);
    }

    // SUPPORT-ASSISTANT 17.3: a billing screen says more as a picture.
    [Fact]
    public async Task InASuspendedStudio_ARequestCanCarryAPicture()
    {
        Guid studioId = Guid.NewGuid();
        await SeedStudioAsync(studioId);
        Dictionary<string, byte[]> files = [];
        using IHost host = await BuildHostAsync(Problem.Suspended, files);
        using HttpClient owner = Client(host, studioId, "owner");

        JsonElement upload = await JsonOf(await owner.PostAsJsonAsync(
            "/api/v1/support/screenshots/presign", new PresignSupportScreenshotRequest("image/png", 1000)));
        files[upload.GetProperty("uploadUrl").GetString()!["https://upload.test/".Length..]] = TestPictures.Png(1200, 800);
        HttpResponseMessage sent = await owner.PostAsJsonAsync("/api/v1/support/requests", new SendSupportRequestRequest(
            "We can't get in, please help us.", "Account", "PlatformAdmin", ScreenshotIds: [upload.GetProperty("id").GetGuid()]));

        sent.StatusCode.Should().Be(HttpStatusCode.Created, await sent.Content.ReadAsStringAsync());
        files.Keys.Should().ContainSingle(key => key.StartsWith("feedback/", StringComparison.Ordinal));
        (await owner.PostAsync(OtherRoute, null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // SUPPORT-ASSISTANT 17.2: the page the owner reads them on.
    [Fact]
    public async Task TheOwnersPage_WorksInASuspendedStudio_AndOnlyForThatOwner()
    {
        Guid studioId = Guid.NewGuid();
        await SeedStudioAsync(studioId);
        using IHost host = await BuildHostAsync(Problem.Suspended);
        using HttpClient client = Client(host, studioId, "client");
        using HttpClient owner = Client(host, studioId, "owner");
        Guid id = (await JsonOf(await client.PostAsJsonAsync("/api/v1/support/requests",
            new SendSupportRequestRequest("Is my appointment still on?", "Studio", "StudioOwner")))).GetProperty("id").GetGuid();
        const string list = "/api/v1/support/studio-requests";
        string status = $"{list}/{id}/status";
        UpdateStudioSupportRequestStatusRequest resolved = new("Resolved");

        (await JsonOf(await owner.GetAsync($"{list}?status=Open"))).GetProperty("items").EnumerateArray().Should().ContainSingle()
            .Which.GetProperty("id").GetGuid().Should().Be(id);
        (await owner.PatchAsJsonAsync(status, new UpdateStudioSupportRequestStatusRequest("Dismissed"))).StatusCode
            .Should().Be(HttpStatusCode.UnprocessableEntity);
        (await owner.PatchAsJsonAsync(status, resolved)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await JsonOf(await owner.GetAsync($"{list}?status=Open"))).GetProperty("totalCount").GetInt32().Should().Be(0);

        using HttpClient otherOwner = Client(host, Guid.NewGuid(), "owner");
        (await otherOwner.PatchAsJsonAsync(status, resolved)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        using HttpClient admin = Client(host, null, "admin");
        (await admin.GetAsync(list)).StatusCode.Should().Be(HttpStatusCode.NotFound, "an admin has no studio here");
        foreach (string role in new[] { "client", "artist" })
        {
            using HttpClient someone = Client(host, studioId, role);
            (await someone.GetAsync(list)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await someone.PatchAsJsonAsync(status, resolved)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
    }

    [Fact]
    public async Task TheAdminsTools_AreForTheAdminOnly()
    {
        Guid studioId = Guid.NewGuid();
        using IHost host = await BuildHostAsync(Problem.Suspended);
        string report = $"/api/v1/platform/feedback/{Guid.NewGuid()}";
        async Task<HttpStatusCode[]> Ask(HttpClient client) =>
        [
            (await client.GetAsync("/api/v1/platform/feedback/assignees")).StatusCode,
            (await client.GetAsync("/api/v1/platform/support-figures?days=30")).StatusCode,
            (await client.GetAsync($"{report}/chat")).StatusCode,
            (await client.PostAsJsonAsync($"{report}/chat/read", new ReadSupportChatRequest("They asked me to look."))).StatusCode,
            (await client.PatchAsJsonAsync($"{report}/assignee", new AssignFeedbackRequest(null))).StatusCode,
        ];

        foreach (string role in new[] { "client", "artist", "owner" })
        {
            using HttpClient someone = Client(host, studioId, role);
            (await Ask(someone)).Should().OnlyContain(s => s == HttpStatusCode.Forbidden);
        }
        using HttpClient nobody = host.GetTestServer().CreateClient();
        (await Ask(nobody)).Should().OnlyContain(s => s == HttpStatusCode.Unauthorized);
        using HttpClient admin = Client(host, null, "admin");
        (await Ask(admin)).Should().Equal(HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.NotFound, HttpStatusCode.NotFound, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task AReportAboutHarassment_NeverReachesTheStudiosOwner()
    {
        Guid studioId = Guid.NewGuid();
        await SeedStudioAsync(studioId);
        using IHost host = await BuildHostAsync(Problem.Suspended);
        using HttpClient client = Client(host, studioId, "client");
        using HttpClient owner = Client(host, studioId, "owner");

        JsonElement sent = await JsonOf(await client.PostAsJsonAsync("/api/v1/support/requests",
            new SendSupportRequestRequest("Someone here harassed me last week.", "Studio", "StudioOwner")));

        sent.GetProperty("routedTo").GetString().Should().Be("PlatformAdmin");
        (await owner.GetAsync($"/api/v1/feedback/{sent.GetProperty("id").GetGuid()}/messages")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await JsonOf(await owner.GetAsync("/api/v1/feedback/mine"))).GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task AClientWithoutAStudio_SendsOpensAndAnswers()
    {
        using IHost host = await BuildHostAsync(Problem.NoSubscription);
        using HttpClient client = Client(host, null, "client");
        using HttpClient somebody = Client(host, null, "client");

        JsonElement sent = await JsonOf(await client.PostAsJsonAsync("/api/v1/support/requests",
            new SendSupportRequestRequest("I can't find the studio I was at.", "Account", "PlatformAdmin")));
        string messages = $"/api/v1/feedback/{sent.GetProperty("id").GetGuid()}/messages";

        JsonElement mine = await JsonOf(await client.GetAsync("/api/v1/feedback/mine?type=SupportRequest"));
        mine.EnumerateArray().Should().ContainSingle().Which.GetProperty("studioName").GetString().Should().Be("TattooOS");
        (await client.PostAsJsonAsync(messages, new PostFeedbackMessageRequest("It's in Porto."))).StatusCode.Should().Be(HttpStatusCode.Created);
        (await JsonOf(await client.GetAsync(messages))).GetArrayLength().Should().Be(1);
        (await somebody.GetAsync(messages)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("/api/v1/feedback-export")]
    [InlineData("/api/v1/supporters")]
    public async Task ARouteThatOnlyStartsWithTheSameLetters_IsStillRefused(string path)
    {
        Guid studioId = Guid.NewGuid();
        using IHost host = await BuildHostAsync(Problem.Expired);
        using HttpClient client = host.GetTestServer().CreateClient();
        client.DefaultRequestHeaders.Add("Authorization", $"Bearer {BuildToken(studioId, Guid.NewGuid(), "owner")}");

        (await client.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.PaymentRequired);
    }

    [Fact]
    public async Task SomeoneElsesRequest_StaysClosed_InASuspendedStudioToo()
    {
        Guid studioId = Guid.NewGuid();
        await SeedStudioAsync(studioId);
        FeedbackReport report = FeedbackReport.Create(
            studioId, Guid.NewGuid(), "owner", "Studio", FeedbackType.SupportRequest, "Theirs", "Not yours to read.");
        await using (AppDbContext db = fixture.CreateDbContext(studioId))
        {
            db.FeedbackReports.Add(report);
            await db.SaveChangesAsync();
        }
        using IHost host = await BuildHostAsync(Problem.Suspended);
        using HttpClient client = host.GetTestServer().CreateClient();
        client.DefaultRequestHeaders.Add("Authorization", $"Bearer {BuildToken(studioId, Guid.NewGuid(), "artist")}");

        HttpResponseMessage response = await client.GetAsync($"/api/v1/feedback/{report.Id}/messages");

        // Not found, like a request that never was (17.1).
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await response.Content.ReadAsStringAsync()).Should().NotContain("Not yours");
    }

    private async Task SeedStudioAsync(Guid studioId)
    {
        await using AppDbContext db = fixture.CreateDbContext(studioId);
        db.Studios.Add(new Studio
        {
            Id = studioId,
            Name = "Support",
            Slug = studioId.ToString("N")[..8],
            CountryCode = "PT",
            Currency = "EUR",
            OwnerEmail = "owner@example.test",
        });
        await db.SaveChangesAsync();
    }

    private static HttpClient Client(IHost host, Guid? studioId, string role)
    {
        HttpClient client = host.GetTestServer().CreateClient();
        client.DefaultRequestHeaders.Add("Authorization", $"Bearer {BuildToken(studioId, Guid.NewGuid(), role)}");
        return client;
    }

    private static async Task<JsonElement> JsonOf(HttpResponseMessage response)
    {
        string body = await response.Content.ReadAsStringAsync();
        response.IsSuccessStatusCode.Should().BeTrue(body);
        return JsonDocument.Parse(body).RootElement;
    }

    private static async Task<int> NewAnswersAsync(HttpClient client) =>
        (await JsonOf(await client.GetAsync("/api/v1/support/requests/new-answers"))).GetProperty("count").GetInt32();

    private static ISubscriptionAccessService SubscriptionWith(Problem problem)
    {
        ISubscriptionAccessService subscriptions = Substitute.For<ISubscriptionAccessService>();
        subscriptions.IsStudioActiveAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(problem != Problem.Suspended);
        SubscriptionSnapshot? snapshot = problem switch
        {
            Problem.Expired => new SubscriptionSnapshot(SubscriptionStatus.Cancelled, null, DateTime.MinValue),
            Problem.PastDue => new SubscriptionSnapshot(SubscriptionStatus.PastDue, null, DateTime.MinValue),
            Problem.ReadOnlyGrace => new SubscriptionSnapshot(SubscriptionStatus.GracePeriod, null, DateTime.MaxValue),
            _ => null,
        };
        subscriptions.GetSnapshotAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(snapshot);
        return subscriptions;
    }

    /// <param name="files">What the storage holds, for the tests that send a picture.</param>
    private async Task<IHost> BuildHostAsync(Problem problem, Dictionary<string, byte[]>? files = null)
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["VirtualSupport:ScreenshotsEnabled"] = "true" }).Build();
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
                    services.AddSingleton(TimeProvider.System);
                    services.AddScoped<ICurrentTenant, CurrentTenantService>();
                    services.AddScoped<ICurrentUser, CurrentUserService>();
                    services.AddSingleton(Substitute.For<IIdentityService>());
                    services.AddSingleton(Substitute.For<IRealtimeNotifier>());
                    services.AddSingleton(Substitute.For<IJobScheduler>());
                    services.AddSingleton(Substitute.For<INotificationService>());
                    services.AddSingleton(Substitute.For<IAppSettings>());
                    services.AddSingleton(files is null ? Substitute.For<IR2Service>() : FakeStorage.CreateHolding(files));
                    services.AddSingleton(SubscriptionWith(problem));
                    services.AddSupportAssistant(configuration);

                    services.AddDbContext<AppDbContext>(options => options.UseTestMySql(fixture.ConnectionString));
                    services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());

                    Assembly applicationAssembly = typeof(ValidationBehavior<,>).Assembly;
                    services.AddMediatR(cfg => cfg.RegisterServicesFromAssembly(applicationAssembly));
                    services.AddValidatorsFromAssembly(applicationAssembly);
                    services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));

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
                        endpoints.MapFeedbackEndpoints();
                        endpoints.MapSupportAssistantEndpoints();
                        endpoints.MapPost(OtherRoute, () => Results.Ok()).RequireAuthorization("ClientAndAbove");
                    });
                });
            });

        return await builder.StartAsync();
    }

    private static string BuildToken(Guid? tenantId, Guid userId, string role) =>
        new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: "iss", audience: "aud",
            claims:
            [
                new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
                new Claim(ClaimTypes.Role, role),
                .. tenantId is null ? Array.Empty<Claim>() : [new Claim("tenant_id", tenantId.Value.ToString())],
            ],
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKeyValue)),
                SecurityAlgorithms.HmacSha256)));
}
