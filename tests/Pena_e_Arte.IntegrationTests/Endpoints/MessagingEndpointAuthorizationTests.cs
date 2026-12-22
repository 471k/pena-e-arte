using System.Collections.Concurrent;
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
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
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
using Pena_e_Arte.Tests.Shared;

namespace Pena_e_Arte.IntegrationTests.Endpoints;

// Exercises GET /api/v1/conversations through the REAL ASP.NET Core authorization pipeline
// (AddApiAuthorization()'s "ClientAndAbove" policy + app.UseAuthorization()) end-to-end —
// mirrors AppointmentArtistEndpointAuthorizationTests' precedent: a metadata-only or
// handler-only test cannot see a future regression where the policy is silently weakened.
[Collection("Database")]
public class MessagingEndpointAuthorizationTests(DatabaseFixture fixture)
{
    private const string SigningKeyValue = "messaging-endpoint-authz-test-key-32-bytes!";

    [Fact]
    public async Task GetConversations_NoToken_Returns401()
    {
        using IHost host = await BuildHost();
        using TestServer server = host.GetTestServer();
        using HttpClient client = server.CreateClient();

        HttpResponseMessage response = await client.GetAsync("/api/v1/conversations");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task GetConversations_ClientToken_Returns200()
    {
        Guid tenantId = Guid.NewGuid();
        using IHost host = await BuildHost();
        using TestServer server = host.GetTestServer();
        using HttpClient client = server.CreateClient();
        string token = BuildToken(tenantId, "client");

        HttpRequestMessage request = new(HttpMethod.Get, "/api/v1/conversations");
        request.Headers.Add("Authorization", $"Bearer {token}");
        HttpResponseMessage response = await client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // MESSAGES-REST step 2. A random id: 404 means that the request passed the policy and found no such conversation.
    [Theory]
    [InlineData("search", null, HttpStatusCode.Unauthorized)]
    [InlineData("search", "client", HttpStatusCode.OK)]
    [InlineData("search", "artist", HttpStatusCode.OK)]
    [InlineData("search", "owner", HttpStatusCode.OK)]
    [InlineData("search", "admin", HttpStatusCode.OK)]
    [InlineData("{id}/unread", null, HttpStatusCode.Unauthorized)]
    [InlineData("{id}/unread", "client", HttpStatusCode.NotFound)]
    [InlineData("{id}/unread", "artist", HttpStatusCode.NotFound)]
    [InlineData("{id}/unread", "owner", HttpStatusCode.NotFound)]
    [InlineData("{id}/unread", "admin", HttpStatusCode.NotFound)]
    [InlineData("{id}/close", null, HttpStatusCode.Unauthorized)]
    [InlineData("{id}/close", "client", HttpStatusCode.Forbidden)]
    [InlineData("{id}/close", "artist", HttpStatusCode.NotFound)]
    [InlineData("{id}/close", "owner", HttpStatusCode.NotFound)]
    [InlineData("{id}/close", "admin", HttpStatusCode.NotFound)]
    [InlineData("{id}/reopen", null, HttpStatusCode.Unauthorized)]
    [InlineData("{id}/reopen", "client", HttpStatusCode.Forbidden)]
    [InlineData("{id}/reopen", "artist", HttpStatusCode.NotFound)]
    public async Task FindingAndSorting_IsForTheRolesItIsMeantFor(string path, string? role, HttpStatusCode expected)
    {
        using IHost host = await BuildHost();
        using TestServer server = host.GetTestServer();
        using HttpClient client = server.CreateClient();
        HttpRequestMessage request = new(HttpMethod.Post, $"/api/v1/conversations/{path.Replace("{id}", Guid.NewGuid().ToString())}")
        {
            Content = new StringContent("""{ "q": "rose" }""", Encoding.UTF8, "application/json"),
        };
        if (role is not null) request.Headers.Add("Authorization", $"Bearer {BuildToken(Guid.NewGuid(), role)}");

        HttpResponseMessage response = await client.SendAsync(request);

        response.StatusCode.Should().Be(expected);
    }

    // MESSAGES-REST step 3: the client panel and the saved replies are for the studio's team.
    [Theory]
    [InlineData("GET", "conversations/{id}/client", null, HttpStatusCode.Unauthorized)]
    [InlineData("GET", "conversations/{id}/client", "client", HttpStatusCode.Forbidden)]
    [InlineData("GET", "conversations/{id}/client", "artist", HttpStatusCode.NotFound)]
    [InlineData("GET", "conversations/{id}/client", "owner", HttpStatusCode.NotFound)]
    [InlineData("GET", "conversations/{id}/client", "admin", HttpStatusCode.NotFound)]
    [InlineData("GET", "saved-replies", null, HttpStatusCode.Unauthorized)]
    [InlineData("GET", "saved-replies", "client", HttpStatusCode.Forbidden)]
    [InlineData("GET", "saved-replies", "artist", HttpStatusCode.OK)]
    [InlineData("GET", "saved-replies", "admin", HttpStatusCode.OK)]
    [InlineData("POST", "saved-replies", null, HttpStatusCode.Unauthorized)]
    [InlineData("POST", "saved-replies", "client", HttpStatusCode.Forbidden)]
    [InlineData("POST", "saved-replies", "artist", HttpStatusCode.Created)]
    [InlineData("POST", "saved-replies", "owner", HttpStatusCode.Created)]
    [InlineData("PUT", "saved-replies/{id}", "client", HttpStatusCode.Forbidden)]
    [InlineData("PUT", "saved-replies/{id}", "artist", HttpStatusCode.NotFound)]
    [InlineData("DELETE", "saved-replies/{id}", null, HttpStatusCode.Unauthorized)]
    [InlineData("DELETE", "saved-replies/{id}", "client", HttpStatusCode.Forbidden)]
    [InlineData("DELETE", "saved-replies/{id}", "artist", HttpStatusCode.NotFound)]
    public async Task ThePanelAndTheSavedReplies_AreForTheTeam(string method, string path, string? role, HttpStatusCode expected)
    {
        using IHost host = await BuildHost();
        using TestServer server = host.GetTestServer();
        using HttpClient client = server.CreateClient();
        HttpRequestMessage request = new(new HttpMethod(method), $"/api/v1/{path.Replace("{id}", Guid.NewGuid().ToString())}");
        if (method is "POST" or "PUT")
            request.Content = new StringContent("""{ "title": "Prices", "body": "From 5,000 lek." }""", Encoding.UTF8, "application/json");
        if (role is not null) request.Headers.Add("Authorization", $"Bearer {BuildToken(Guid.NewGuid(), role)}");

        HttpResponseMessage response = await client.SendAsync(request);

        response.StatusCode.Should().Be(expected);
    }

    // MESSAGES-REST step 4: team notes. 404 for staff: no such client, or for an artist not theirs (ClientNotesTests).
    [Theory]
    [InlineData("GET", "", null, HttpStatusCode.Unauthorized)]
    [InlineData("GET", "", "client", HttpStatusCode.Forbidden)]
    [InlineData("GET", "", "artist", HttpStatusCode.NotFound)]
    [InlineData("GET", "", "owner", HttpStatusCode.NotFound)]
    [InlineData("GET", "", "admin", HttpStatusCode.NotFound)]
    [InlineData("POST", "", null, HttpStatusCode.Unauthorized)]
    [InlineData("POST", "", "client", HttpStatusCode.Forbidden)]
    [InlineData("POST", "", "artist", HttpStatusCode.NotFound)]
    [InlineData("POST", "", "owner", HttpStatusCode.NotFound)]
    [InlineData("PUT", "/{id}", "client", HttpStatusCode.Forbidden)]
    [InlineData("PUT", "/{id}", "artist", HttpStatusCode.NotFound)]
    [InlineData("DELETE", "/{id}", null, HttpStatusCode.Unauthorized)]
    [InlineData("DELETE", "/{id}", "client", HttpStatusCode.Forbidden)]
    [InlineData("DELETE", "/{id}", "owner", HttpStatusCode.NotFound)]
    public async Task TeamNotes_AreForTheTeam(string method, string path, string? role, HttpStatusCode expected)
    {
        using IHost host = await BuildHost();
        using TestServer server = host.GetTestServer();
        using HttpClient client = server.CreateClient();
        HttpRequestMessage request = new(new HttpMethod(method),
            $"/api/v1/clients/{Guid.NewGuid()}/notes{path.Replace("{id}", Guid.NewGuid().ToString())}");
        if (method is "POST" or "PUT")
            request.Content = new StringContent("""{ "body": "Pays in cash." }""", Encoding.UTF8, "application/json");
        if (role is not null) request.Headers.Add("Authorization", $"Bearer {BuildToken(Guid.NewGuid(), role)}");

        HttpResponseMessage response = await client.SendAsync(request);

        response.StatusCode.Should().Be(expected);
    }

    // MESSAGES-REST step 5: photos.
    [Theory]
    [InlineData("GET", "settings", null, HttpStatusCode.Unauthorized)]
    [InlineData("GET", "settings", "client", HttpStatusCode.OK)]
    [InlineData("GET", "settings", "artist", HttpStatusCode.OK)]
    [InlineData("GET", "settings", "owner", HttpStatusCode.OK)]
    [InlineData("GET", "settings", "admin", HttpStatusCode.OK)]
    [InlineData("POST", "{id}/photos/upload-url", null, HttpStatusCode.Unauthorized)]
    [InlineData("POST", "{id}/photos/upload-url", "client", HttpStatusCode.NotFound)]
    [InlineData("POST", "{id}/photos/upload-url", "artist", HttpStatusCode.NotFound)]
    [InlineData("POST", "{id}/photos/upload-url", "owner", HttpStatusCode.NotFound)]
    [InlineData("POST", "{id}/photos/upload-url", "admin", HttpStatusCode.NotFound)]
    public async Task Photos_AreForTheTwoWhoWriteToEachOther(string method, string path, string? role, HttpStatusCode expected)
    {
        using IHost host = await BuildHost();
        using TestServer server = host.GetTestServer();
        using HttpClient client = server.CreateClient();
        HttpRequestMessage request = new(new HttpMethod(method), $"/api/v1/conversations/{path.Replace("{id}", Guid.NewGuid().ToString())}");
        if (method is "POST")
            request.Content = new StringContent("""{ "contentType": "image/jpeg", "sizeBytes": 1000 }""", Encoding.UTF8, "application/json");
        if (role is not null) request.Headers.Add("Authorization", $"Bearer {BuildToken(Guid.NewGuid(), role)}");

        HttpResponseMessage response = await client.SendAsync(request);

        response.StatusCode.Should().Be(expected);
        if (expected == HttpStatusCode.OK) (await response.Content.ReadAsStringAsync()).Should().Be("""{"photosEnabled":true}""");
    }

    [Fact]
    public async Task ATooShortSearch_Answers422_AndNothingElse()
    {
        using IHost host = await BuildHost();
        using TestServer server = host.GetTestServer();
        using HttpClient client = server.CreateClient();
        HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/conversations/search")
        {
            Content = new StringContent("""{ "q": "a" }""", Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Authorization", $"Bearer {BuildToken(Guid.NewGuid(), "client")}");

        HttpResponseMessage response = await client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await response.Content.ReadAsStringAsync()).Should().Contain("2 to 100 characters");
    }

    /// <summary>What a person wrote or searched for is never logged: not by us, not by the framework, not at the lowest level
    /// and not when the request is refused. The collector takes everything, so it must have seen the INSERT.</summary>
    [Fact]
    public async Task NoLogLine_HoldsAMessage_ASearch_AReply_OrANote()
    {
        const string marker = "zzmarker";
        Guid owner = Guid.NewGuid();
        Studio studio = new() { Name = "Demo", Slug = $"demo-{Guid.NewGuid():N}", Currency = "ALL" };
        Client written = new() { StudioId = studio.Id, UserId = Guid.NewGuid(), FirstName = "Ana", LastName = "Demo", Email = $"{Guid.NewGuid():N}@example.test" };
        Conversation conversation = Conversation.Create(studio.Id, owner, "owner", written.UserId.Value, "client");
        await using (AppDbContext db = fixture.CreateDbContext(studio.Id))
        {
            db.AddRange(studio, written, conversation);
            await db.SaveChangesAsync();
        }
        LineCollector log = new();
        using IHost host = await BuildHost(log);
        using TestServer server = host.GetTestServer();
        using HttpClient client = server.CreateClient();
        client.DefaultRequestHeaders.Add("Authorization", $"Bearer {BuildToken(studio.Id, "owner", owner)}");
        async Task Post(string path, object body, HttpStatusCode expected) =>
            (await client.PostAsync($"/api/v1/{path}", body is string raw
                ? new StringContent(raw, Encoding.UTF8, "application/json")
                : JsonContent.Create(body))).StatusCode.Should().Be(expected, path);
        string tooLong = marker + new string('x', 2_000);

        await Post($"conversations/{conversation.Id}/messages", new { body = $"{marker} one", clientMessageId = Guid.NewGuid() }, HttpStatusCode.Created);
        await Post($"conversations/{conversation.Id}/messages", new { body = tooLong }, HttpStatusCode.UnprocessableEntity);
        await Post("conversations/search", new { q = marker }, HttpStatusCode.OK);
        await Post("conversations/search", new { q = tooLong }, HttpStatusCode.UnprocessableEntity);
        await Post("conversations/search", $$"""{ "q": "{{marker}} """, HttpStatusCode.BadRequest);
        await Post("saved-replies", new { title = $"{marker} title", body = $"{marker} reply" }, HttpStatusCode.Created);
        await Post("saved-replies", new { title = tooLong, body = tooLong }, HttpStatusCode.UnprocessableEntity);
        await Post($"clients/{written.Id}/notes", new { body = $"{marker} note" }, HttpStatusCode.Created);
        await Post($"clients/{written.Id}/notes", new { body = tooLong }, HttpStatusCode.UnprocessableEntity);

        log.Lines.Should().Contain(l => l.Contains("INSERT INTO `chat_messages`"));
        log.Lines.Should().NotContain(l => l.Contains(marker));
    }

    /// <summary>Every line of every category, with its values and its exception: what a log store could keep.</summary>
    private sealed class LineCollector : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<string> Lines { get; } = new();

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Enqueue(string.Join(" | ", (state as IEnumerable<KeyValuePair<string, object?>> ?? []).Select(v => $"{v.Key}={v.Value}")
                .Prepend(formatter(state, exception)).Append(exception?.ToString())));

        public void Dispose()
        {
        }
    }

    private async Task<IHost> BuildHost(ILoggerProvider? log = null)
    {
        IIdentityService identity = Substitute.For<IIdentityService>();
        IRealtimeNotifier realtime = Substitute.For<IRealtimeNotifier>();
        IJobScheduler jobs = Substitute.For<IJobScheduler>();
        // Required by TenantMiddleware's method-injected parameter — DI resolves every
        // Invoke/InvokeAsync parameter unconditionally before the method body runs, even
        // on the unauthenticated/no-tenant-claim path that never actually calls it.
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
            .ConfigureLogging(logging =>
            {
                if (log is not null) logging.SetMinimumLevel(LogLevel.Trace).AddProvider(log);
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
                    services.AddSingleton(identity);
                    services.AddSingleton(realtime);
                    services.AddSingleton(jobs);
                    services.AddSingleton(subscriptions);
                    services.AddSingleton(TimeProvider.System);
                    services.AddSingleton(FakeStorage.Create());
                    services.AddSingleton(Substitute.For<IPlanLimitService>());
                    services.AddMessagingSettings(new ConfigurationBuilder()
                        .AddInMemoryCollection([new("Messaging:PhotosEnabled", "true")]).Build());

                    services.AddDbContext<AppDbContext>(options =>
                        options.UseTestMySql(fixture.ConnectionString));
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
                    app.UseEndpoints(endpoints =>
                    {
                        endpoints.MapMessagingEndpoints();
                        endpoints.MapSavedReplyEndpoints();
                        endpoints.MapClientNoteEndpoints();
                    });
                });
            });

        return await builder.StartAsync();
    }

    private static string BuildToken(Guid tenantId, string role, Guid? userId = null) =>
        new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: "iss", audience: "aud",
            claims:
            [
                new Claim(ClaimTypes.NameIdentifier, (userId ?? Guid.NewGuid()).ToString()),
                new Claim(ClaimTypes.Role, role),
                new Claim("tenant_id", tenantId.ToString()),
            ],
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKeyValue)),
                SecurityAlgorithms.HmacSha256)));
}
