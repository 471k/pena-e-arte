using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using FluentAssertions;
using FluentValidation;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using Pena_e_Arte.API.Endpoints;
using Pena_e_Arte.API.Extensions;
using Pena_e_Arte.API.Middleware;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Application.Common.Behaviors;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.Infrastructure.Services.SupportAssistant;
using Pena_e_Arte.IntegrationTests.Infrastructure;

namespace Pena_e_Arte.IntegrationTests.Endpoints;

/// <summary>
/// SUPPORT-SUSPENDED-STUDIO (26 Dec 2026): Help said that a suspension locks people out of signing in. It never did, and it
/// mustn't: signing in is how they see that the studio is suspended, and how they reach support. From the password to the
/// answer, for each role: the real sign-in and tokens, the real suspension by an admin, the real access check, on MySQL.
/// </summary>
[Collection("Database")]
public class SuspendedStudioSignInEndpointTests(DatabaseFixture fixture)
{
    private const string Password = "Password1!";
    private const string OtherRoute = "/api/v1/other";

    [Theory]
    [InlineData("owner")]
    [InlineData("artist")]
    [InlineData("client")]
    public async Task SomeoneOfASuspendedStudio_SignsIn_WritesToSupport_AndReadsTheAnswer(string role)
    {
        using IHost host = await BuildHostAsync();
        using HttpClient http = host.GetTestServer().CreateClient();
        Guid studioId = await SeedStudioAsync();
        string email = await SeedUserAsync(host, role, studioId);
        string admin = (await SignInAsync(http, await SeedUserAsync(host, "admin", null))).AccessToken;

        (await SendAsync(http, HttpMethod.Patch, $"/api/v1/studios/{studioId}/suspend", admin)).StatusCode.Should().Be(HttpStatusCode.OK);

        // The password, and then what a page load does with the stored session.
        AuthResponse signedIn = await SignInAsync(http, email);
        HttpResponseMessage renewed = await http.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshTokenRequest(signedIn.RefreshToken));
        renewed.StatusCode.Should().Be(HttpStatusCode.OK, await renewed.Content.ReadAsStringAsync());
        string token = (await renewed.Content.ReadFromJsonAsync<AuthResponse>())!.AccessToken;

        // What the banner needs: the studio says it itself, and every other page answers with this code.
        (await JsonOf(await SendAsync(http, HttpMethod.Get, "/api/v1/studios/me", token))).GetProperty("isActive").GetBoolean().Should().BeFalse();
        HttpResponseMessage elsewhere = await SendAsync(http, HttpMethod.Get, OtherRoute, token);
        elsewhere.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await elsewhere.Content.ReadAsStringAsync()).Should().Contain("STUDIO_SUSPENDED");

        // The help window: what it loads on opening, the request, and the answer.
        foreach (string url in new[] { "/api/v1/support/config", "/api/v1/feedback/mine?type=SupportRequest", "/api/v1/support/requests/new-answers" })
            (await SendAsync(http, HttpMethod.Get, url, token)).StatusCode.Should().Be(HttpStatusCode.OK, url);
        Guid request = (await JsonOf(await SendAsync(http, HttpMethod.Post, "/api/v1/support/requests", token,
            new SendSupportRequestRequest("Our studio is suspended. What can we do?", "Account", "PlatformAdmin")))).GetProperty("id").GetGuid();
        string messages = $"/api/v1/feedback/{request}/messages";
        (await SendAsync(http, HttpMethod.Post, messages, admin, new PostFeedbackMessageRequest("We'll sort it out today.")))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        (await JsonOf(await SendAsync(http, HttpMethod.Get, "/api/v1/support/requests/new-answers", token))).GetProperty("count").GetInt32().Should().Be(1);
        (await JsonOf(await SendAsync(http, HttpMethod.Get, messages, token))).EnumerateArray().Should().ContainSingle()
            .Which.GetProperty("body").GetString().Should().Be("We'll sort it out today.");
    }

    private async Task<Guid> SeedStudioAsync()
    {
        Studio studio = new()
        {
            Name = "Suspended",
            Slug = $"s{Guid.NewGuid():N}"[..12],
            CountryCode = "AL",
            Currency = "EUR",
            OwnerEmail = "owner@example.test",
        };
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        db.Studios.Add(studio);
        await db.SaveChangesAsync();
        return studio.Id;
    }

    private static async Task<string> SeedUserAsync(IHost host, string role, Guid? studioId)
    {
        string email = $"suspended-{Guid.NewGuid():N}@example.com";
        using IServiceScope scope = host.Services.CreateScope();
        IIdentityService identity = scope.ServiceProvider.GetRequiredService<IIdentityService>();
        (bool created, _, string[] errors) = await identity.CreateUserAsync(email, Password, role, studioId);
        created.Should().BeTrue(string.Join("; ", errors));
        return email;
    }

    private static async Task<AuthResponse> SignInAsync(HttpClient http, string email)
    {
        HttpResponseMessage response = await http.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, Password));
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<AuthResponse>())!;
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient http, HttpMethod method, string url, string token, object? body = null)
    {
        HttpRequestMessage request = new(method, url);
        request.Headers.Add("Authorization", $"Bearer {token}");
        if (body is not null) request.Content = JsonContent.Create(body, body.GetType());
        return await http.SendAsync(request);
    }

    private static async Task<JsonElement> JsonOf(HttpResponseMessage response)
    {
        string body = await response.Content.ReadAsStringAsync();
        response.IsSuccessStatusCode.Should().BeTrue(body);
        return JsonDocument.Parse(body).RootElement;
    }

    private async Task<IHost> BuildHostAsync()
    {
        IHostBuilder builder = new HostBuilder()
            .UseDefaultServiceProvider(options =>
            {
                options.ValidateOnBuild = false;
                options.ValidateScopes = false;
            })
            .ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:SecretKey"] = "suspended-studio-test-signing-key-at-least-32b!",
                ["Jwt:Issuer"] = "test-issuer",
                ["Jwt:Audience"] = "test-audience",
                ["Jwt:AccessTokenExpiryMinutes"] = "15",
            }))
            .ConfigureWebHost(webBuilder =>
            {
                webBuilder.UseTestServer();
                webBuilder.ConfigureServices((context, services) =>
                {
                    services.AddRouting();
                    services.AddHttpContextAccessor();
                    services.AddSingleton(TimeProvider.System);
                    services.AddScoped<ICurrentTenant, CurrentTenantService>();
                    services.AddScoped<ICurrentUser, CurrentUserService>();
                    services.AddScoped<IRequestSessionContext, RequestSessionContext>();
                    services.AddScoped<IIdentityService, IdentityService>();
                    services.AddFreePace();
                    services.AddSingleton<ISessionRevocationStore, InMemorySessionRevocationStore>();
                    // The real one: whether the studio is suspended is read from the database.
                    services.AddDistributedMemoryCache();
                    services.AddScoped<ISubscriptionAccessService, SubscriptionAccessService>();
                    services.AddSupportAssistant(context.Configuration);
                    services.AddScoped<PokSubscriptionSync>();
                    services.AddScoped<PokCancellation>();
                    services.AddSingleton(Substitute.For<IPokSubscriptionClient>());
                    services.AddSingleton(Substitute.For<IBillingProviderSettings>());
                    services.AddSingleton(Substitute.For<IUserAgentParser>());
                    services.AddSingleton(Substitute.For<IRealtimeNotifier>());
                    services.AddSingleton(Substitute.For<IJobScheduler>());
                    services.AddSingleton(Substitute.For<INotificationService>());
                    services.AddSingleton(Substitute.For<IAppSettings>());
                    services.AddSingleton(Substitute.For<IR2Service>());

                    services.AddDbContext<AppDbContext>(options => options.UseTestMySql(fixture.ConnectionString));
                    services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());
                    services.AddDataProtection();
                    services.AddIdentityCore<IdentityUser>(options => options.Password.RequireNonAlphanumeric = false)
                        .AddRoles<IdentityRole>()
                        .AddEntityFrameworkStores<AppDbContext>()
                        .AddDefaultTokenProviders();

                    Assembly applicationAssembly = typeof(ValidationBehavior<,>).Assembly;
                    services.AddMediatR(cfg => cfg.RegisterServicesFromAssembly(applicationAssembly));
                    services.AddValidatorsFromAssembly(applicationAssembly);
                    services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));
                    services.AddTransient(typeof(IPipelineBehavior<,>), typeof(AuditLogBehavior<,>));

                    services.AddApiAuthentication(context.Configuration);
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
                        endpoints.MapAuthEndpoints();
                        endpoints.MapStudioEndpoints();
                        endpoints.MapFeedbackEndpoints();
                        endpoints.MapSupportAssistantEndpoints();
                        endpoints.MapGet(OtherRoute, () => Results.Ok()).RequireAuthorization("ClientAndAbove");
                    });
                });
            });

        IHost host = await builder.StartAsync();

        using IServiceScope scope = host.Services.CreateScope();
        RoleManager<IdentityRole> roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (string role in new[] { "client", "artist", "owner", "admin" })
        {
            // Another test class may create the same role at the same moment: a lost race is fine.
            if (!await roles.RoleExistsAsync(role))
            {
                try { await roles.CreateAsync(new IdentityRole(role)); }
                catch (DbUpdateException) { }
            }
        }

        return host;
    }
}
