using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using FluentValidation;
using MediatR;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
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
using Pena_e_Arte.Application.SupportAssistant;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.Infrastructure.Services.SupportAssistant;
using Pena_e_Arte.IntegrationTests.Infrastructure;
using Pena_e_Arte.Tests.Shared;
using StackExchange.Redis;

namespace Pena_e_Arte.IntegrationTests.Endpoints;

/// <summary>SUPPORT-ASSISTANT 15.5 through the real pipeline, with the real articles and registrations. Only the provider is
/// a stand-in: no test ever calls it.</summary>
[Collection("Database")]
public class SupportAssistantEndpointTests(DatabaseFixture fixture, RedisFixture redis) : IClassFixture<RedisFixture>
{
    private const string SigningKeyValue = "support-assistant-endpoint-test-key-32-bytes!!";
    private const string Session = SupportAssistantEndpoints.SessionHeader;
    private readonly ISupportModelClient _model = Substitute.For<ISupportModelClient>();
    private readonly Dictionary<string, byte[]> _files = [];

    private static readonly (HttpMethod Method, string Path)[] Routes =
    [
        (HttpMethod.Post, "conversations"),
        (HttpMethod.Post, $"conversations/{Guid.NewGuid()}/messages"),
        (HttpMethod.Post, $"messages/{Guid.NewGuid()}/feedback"),
    ];

    [Theory]
    [InlineData("false", "true", "key")]
    [InlineData("true", "true", "")]
    public async Task SwitchedOff_OrWithoutAKey_OnlyConfigAnswers_ForEveryone(string enabled, string guests, string key)
    {
        using IHost host = await BuildHostAsync(enabled, guests, key);
        using HttpClient person = Client(host, "owner");
        using HttpClient visitor = Client(host);

        (await ConfigAsync(person, "/api/v1/support/config")).Should().BeFalse();
        (await ConfigAsync(visitor, "/api/v1/support/guest/config")).Should().BeFalse();
        foreach ((HttpMethod method, string path) in Routes)
        {
            (await SendAsync(person, method, "/api/v1/support/" + path)).Should().Be(HttpStatusCode.NotFound);
            (await SendAsync(visitor, method, "/api/v1/support/guest/" + path)).Should().Be(HttpStatusCode.NotFound);
        }

        await _model.DidNotReceiveWithAnyArgs().AskAsync(default!, default!);
    }

    // SUPPORT-ASSISTANT 17.1: a person answers a request, so neither the assistant's switch nor its key matters.
    [Theory]
    [InlineData("false", "true", "", HttpStatusCode.Created)]
    [InlineData("true", "true", "key", HttpStatusCode.Created)]
    [InlineData("true", "false", "key", HttpStatusCode.NotFound)]
    [InlineData("false", "false", "", HttpStatusCode.NotFound)]
    public async Task ARequestToAPerson_WorksWithoutTheAssistant_AndForVisitorsWhereTheyAreOn(
        string enabled, string guests, string key, HttpStatusCode visitorGets)
    {
        using IHost host = await BuildHostAsync(enabled, guests, key);
        using HttpClient person = Client(host, "client");
        using HttpClient visitor = Client(host);

        (await person.PostAsJsonAsync("/api/v1/support/requests",
            new SendSupportRequestRequest("Can a person help me?", "Other", "PlatformAdmin"))).StatusCode.Should().Be(HttpStatusCode.Created);
        (await visitor.PostAsJsonAsync("/api/v1/support/guest/requests",
            new SendGuestSupportRequestRequest("Can a person help me?", "visitor@example.test", true))).StatusCode.Should().Be(visitorGets);
        (await visitor.PostAsJsonAsync("/api/v1/support/requests",
            new SendSupportRequestRequest("Can a person help me?", "Other", "PlatformAdmin"))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        JsonElement config = await JsonOf(await visitor.GetAsync("/api/v1/support/guest/config"));
        config.GetProperty("guestRequestsEnabled").GetBoolean().Should().Be(visitorGets == HttpStatusCode.Created);
    }

    [Fact]
    public async Task AVisitor_NeedsTheConsent_AndCantNameSomeoneElsesChat()
    {
        using IHost host = await BuildHostAsync();
        using HttpClient visitor = Client(host);
        using HttpClient other = Client(host);
        const string path = "/api/v1/support/guest/requests";
        const string text = "Can a person help me?";

        (await visitor.PostAsJsonAsync(path, new SendGuestSupportRequestRequest(text, "visitor@example.test", false)))
            .StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        JsonElement chat = await JsonOf(await other.PostAsync("/api/v1/support/guest/conversations", null));
        Guid chatId = chat.GetProperty("id").GetGuid();
        (await visitor.PostAsJsonAsync(path, new SendGuestSupportRequestRequest(text, "visitor@example.test", true, chatId)))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);

        other.DefaultRequestHeaders.Add(Session, chat.GetProperty("sessionToken").GetString());
        (await other.PostAsJsonAsync(path, new SendGuestSupportRequestRequest(text, "visitor@example.test", true, chatId)))
            .StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task SwitchedOffForVisitorsOnly_PeopleStillHaveIt()
    {
        using IHost host = await BuildHostAsync(guests: "false");
        using HttpClient person = Client(host, "client");
        using HttpClient visitor = Client(host);

        (await ConfigAsync(person, "/api/v1/support/config")).Should().BeTrue();
        (await person.PostAsync("/api/v1/support/conversations", null)).StatusCode.Should().Be(HttpStatusCode.Created);
        (await ConfigAsync(visitor, "/api/v1/support/guest/config")).Should().BeFalse();
        (await visitor.PostAsync("/api/v1/support/guest/conversations", null)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // SUPPORT-ASSISTANT 17.3: pictures don't wait for the assistant either.
    [Theory]
    [InlineData("true", "true", HttpStatusCode.OK, HttpStatusCode.OK)]
    [InlineData("true", "false", HttpStatusCode.OK, HttpStatusCode.NotFound)]
    [InlineData("false", "true", HttpStatusCode.NotFound, HttpStatusCode.NotFound)]
    public async Task APicture_CanBeAddedWhilePicturesAreOn_AndByVisitorsWhereTheyAreOn(
        string pictures, string guests, HttpStatusCode personGets, HttpStatusCode visitorGets)
    {
        using IHost host = await BuildHostAsync("false", guests, "", pictures);
        using HttpClient person = Client(host, "client");
        using HttpClient visitor = Client(host);
        PresignSupportScreenshotRequest picture = new("image/webp", 1000);

        (await person.PostAsJsonAsync("/api/v1/support/screenshots/presign", picture)).StatusCode.Should().Be(personGets);
        (await visitor.PostAsJsonAsync("/api/v1/support/guest/screenshots/presign", picture)).StatusCode.Should().Be(visitorGets);
        (await visitor.PostAsJsonAsync("/api/v1/support/screenshots/presign", picture)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        if (personGets == HttpStatusCode.OK)
        {
            (await person.PostAsJsonAsync("/api/v1/support/screenshots/presign", picture with { ContentType = "image/svg+xml" }))
                .StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        }
    }

    [Fact]
    public async Task AVisitorsPicture_GoesWithTheirMessageAndTheirRequest_AndOnlyTheirs()
    {
        using IHost host = await BuildHostAsync();
        using HttpClient visitor = Client(host);
        using HttpClient other = Client(host);
        JsonElement upload = await JsonOf(await visitor.PostAsJsonAsync(
            "/api/v1/support/guest/screenshots/presign", new PresignSupportScreenshotRequest("image/webp", 1000)));
        Guid picture = upload.GetProperty("id").GetGuid();
        _files[upload.GetProperty("uploadUrl").GetString()!["https://upload.test/".Length..]] = TestPictures.WebP(1200, 800);
        string token = upload.GetProperty("sessionToken").GetString()!;
        visitor.DefaultRequestHeaders.Add(Session, token);

        JsonElement started = await JsonOf(await visitor.PostAsync("/api/v1/support/guest/conversations", null));
        started.GetProperty("sessionToken").GetString().Should().Be(token, "the picture's session is the chat's too");
        string path = $"/api/v1/support/guest/conversations/{started.GetProperty("id").GetGuid()}/messages";
        SendGuestSupportRequestRequest request = new("Can a person help me?", "visitor@example.test", true, ScreenshotIds: [picture]);

        (await other.PostAsJsonAsync("/api/v1/support/guest/requests", request)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await visitor.PostAsJsonAsync(path, new SendSupportMessageRequest("are you a real person?", null, picture))).StatusCode.Should().Be(HttpStatusCode.OK);
        (await visitor.PostAsJsonAsync(path, new SendSupportMessageRequest("are you a real person?", null, picture))).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await visitor.PostAsJsonAsync("/api/v1/support/guest/requests", request)).StatusCode.Should().Be(HttpStatusCode.Created);
        _files.Keys.Should().ContainSingle(k => k.StartsWith("feedback/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ThePersonalRoutes_NeedASignIn()
    {
        using IHost host = await BuildHostAsync();
        using HttpClient visitor = Client(host);
        (await visitor.GetAsync("/api/v1/support/config")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        foreach ((HttpMethod method, string path) in Routes)
            (await SendAsync(visitor, method, "/api/v1/support/" + path)).Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task AnArtistsQuestion_IsAnswered_FromArticlesForArtistsOnly_AndCanBeRated()
    {
        string asked = string.Empty;
        _model.AskAsync(Arg.Any<string>(), Arg.Do<string>(user => asked = user)).Returns(new SupportModelReply(true, """
            {"citedSectionIds":["S1"],"outcome":"answered","suggestedRoute":null,"suggestedTarget":null,
             "blocks":[{"kind":"paragraph","items":[[{"text":"Open Schedule and click ","bold":false,"link":null},{"text":"Availability","bold":true,"link":null}]]}]}
            """, new SupportTokens(100, 20, 0, 0)));
        using IHost host = await BuildHostAsync();
        using HttpClient artist = Client(host, "artist");
        Guid chat = await StartAsync(artist, "/api/v1/support/conversations");

        HttpResponseMessage response = await artist.PostAsJsonAsync($"/api/v1/support/conversations/{chat}/messages",
            new SendSupportMessageRequest("how do i book time off for my holiday", "/schedule"));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonElement answer = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        answer.GetProperty("outcome").GetString().Should().Be("answered");
        answer.GetProperty("blocks")[0].GetProperty("items")[0][1].GetProperty("bold").GetBoolean().Should().BeTrue();
        string source = answer.GetProperty("sources")[0].GetProperty("articleId").GetString()!;
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        (await db.SupportArticles.AnyAsync(a => a.Slug == source && a.Audiences.Any(x => x.Audience == "artist"))).Should().BeTrue();
        asked.Should().Contain("<asked-by>artist</asked-by>").And.Contain("Set your working hours and time off");

        Guid message = answer.GetProperty("id").GetGuid();
        (await artist.PostAsJsonAsync($"/api/v1/support/messages/{message}/feedback", new RateSupportMessageRequest(true)))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        using HttpClient someoneElse = Client(host, "artist");
        (await someoneElse.PostAsJsonAsync($"/api/v1/support/messages/{message}/feedback", new RateSupportMessageRequest(true)))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await someoneElse.PostAsJsonAsync($"/api/v1/support/conversations/{chat}/messages", new SendSupportMessageRequest("hi", null)))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task AVisitor_ReachesOnlyTheChatOfTheirToken()
    {
        using IHost host = await BuildHostAsync();
        using HttpClient visitor = Client(host);
        JsonElement started = await JsonOf(await visitor.PostAsync("/api/v1/support/guest/conversations", null));
        Guid chat = started.GetProperty("id").GetGuid();
        string token = started.GetProperty("sessionToken").GetString()!;
        started.GetProperty("greeting").GetString().Should().NotBeNullOrEmpty();
        string path = $"/api/v1/support/guest/conversations/{chat}/messages";

        (await visitor.PostAsJsonAsync(path, new SendSupportMessageRequest("hi", null))).StatusCode.Should().Be(HttpStatusCode.NotFound, "no token");
        visitor.DefaultRequestHeaders.Add(Session, new string('a', 64));
        (await visitor.PostAsJsonAsync(path, new SendSupportMessageRequest("hi", null))).StatusCode.Should().Be(HttpStatusCode.NotFound, "another token");
        visitor.DefaultRequestHeaders.Remove(Session);
        visitor.DefaultRequestHeaders.Add(Session, token);

        JsonElement answer = await JsonOf(await visitor.PostAsJsonAsync(path, new SendSupportMessageRequest("are you a real person?", "/pricing")));

        answer.GetProperty("reply").GetString().Should().Be("identity");
        // A signed-in person can't reach a visitor's chat either, whatever header they send.
        using HttpClient owner = Client(host, "owner");
        owner.DefaultRequestHeaders.Add(Session, token);
        (await owner.PostAsJsonAsync($"/api/v1/support/conversations/{chat}/messages", new SendSupportMessageRequest("hi", null)))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        await _model.DidNotReceiveWithAnyArgs().AskAsync(default!, default!);
    }

    [Theory]
    [InlineData("", null)]
    [InlineData("hi", "no-slash")]
    public async Task ABadMessage_IsRefused(string text, string? route)
    {
        using IHost host = await BuildHostAsync();
        using HttpClient client = Client(host, "client");
        Guid chat = await StartAsync(client, "/api/v1/support/conversations");
        (await client.PostAsJsonAsync($"/api/v1/support/conversations/{chat}/messages", new SendSupportMessageRequest(text, route)))
            .StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    private static async Task<bool> ConfigAsync(HttpClient client, string path)
    {
        HttpResponseMessage response = await client.GetAsync(path);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await JsonOf(response)).GetProperty("assistantEnabled").GetBoolean();
    }

    private static async Task<Guid> StartAsync(HttpClient client, string path) =>
        (await JsonOf(await client.PostAsync(path, null))).GetProperty("id").GetGuid();

    private static async Task<JsonElement> JsonOf(HttpResponseMessage response)
    {
        string body = await response.Content.ReadAsStringAsync();
        response.IsSuccessStatusCode.Should().BeTrue(body);
        return JsonDocument.Parse(body).RootElement;
    }

    private static async Task<HttpStatusCode> SendAsync(HttpClient client, HttpMethod method, string path)
    {
        using HttpRequestMessage request = new(method, path) { Content = JsonContent.Create(new { text = "hi", helpful = true }) };
        return (await client.SendAsync(request)).StatusCode;
    }

    private static HttpClient Client(IHost host, string? role = null)
    {
        HttpClient client = host.GetTestServer().CreateClient();
        if (role is not null) client.DefaultRequestHeaders.Add("Authorization", $"Bearer {BuildToken(Guid.NewGuid(), Guid.NewGuid(), role)}");
        return client;
    }

    private async Task<IHost> BuildHostAsync(string enabled = "true", string guests = "true", string key = "test-key", string pictures = "true")
    {
        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["VirtualSupport:Enabled"] = enabled,
            ["VirtualSupport:GuestEnabled"] = guests,
            ["VirtualSupport:ApiKey"] = key,
            ["VirtualSupport:ScreenshotsEnabled"] = pictures,
        }).Build();
        IHostBuilder builder = new HostBuilder()
            .UseDefaultServiceProvider(options =>
            {
                options.ValidateOnBuild = false;
                options.ValidateScopes = true;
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
                    services.AddSingleton(redis.Connection);
                    ISubscriptionAccessService subscriptions = Substitute.For<ISubscriptionAccessService>();
                    subscriptions.IsStudioActiveAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(true);
                    services.AddSingleton(subscriptions);

                    services.AddDbContext<AppDbContext>(options => options.UseTestMySql(fixture.ConnectionString));
                    services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());
                    services.AddSupportAssistant(configuration);
                    services.AddSingleton(_model);
                    services.AddSingleton(FakeStorage.CreateHolding(_files));
                    services.AddSingleton(Substitute.For<INotificationService>());
                    services.AddSingleton(Substitute.For<IAppSettings>());

                    services.AddMediatR(cfg => cfg.RegisterServicesFromAssembly(typeof(ValidationBehavior<,>).Assembly));
                    services.AddValidatorsFromAssembly(typeof(ValidationBehavior<,>).Assembly);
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
                    app.UseEndpoints(endpoints => endpoints.MapSupportAssistantEndpoints());
                });
            });

        IHost host = await builder.StartAsync();
        await host.Services.StartSupportAssistantAsync();
        return host;
    }

    private static string BuildToken(Guid tenantId, Guid userId, string role) =>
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
