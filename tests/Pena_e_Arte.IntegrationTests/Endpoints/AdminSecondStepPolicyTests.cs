using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Pena_e_Arte.API.Authentication;
using Pena_e_Arte.API.Extensions;
using Pena_e_Arte.Infrastructure.Services.TwoStep;

namespace Pena_e_Arte.IntegrationTests.Endpoints;

/// <summary>AUTH-SECOND-STEP: what an admin's token reaches while the second step is required, over HTTP and with real
/// tokens, because the claim is renamed on the way in. No database.</summary>
public class AdminSecondStepPolicyTests
{
    private const string Key = "admin-second-step-test-signing-key-32-bytes!";
    private static readonly string[] AdminPasses = ["AdminOnly", "OwnerOnly", "ArtistAndAbove", "ClientAndAbove", ""];

    [Fact]
    public async Task WhileItIsRequired_AnAdminWithoutIt_ReachesOnlyTheirOwnAccount()
    {
        using IHost host = await HostAsync("true");
        using HttpClient http = host.GetTestServer().CreateClient();

        foreach (string policy in AdminPasses)
        {
            HttpResponseMessage refused = await GetAsync(http, $"/api/v1/work/{policy}", "admin", passed: false);
            refused.StatusCode.Should().Be(HttpStatusCode.Forbidden, policy);
            JsonElement body = JsonDocument.Parse(await refused.Content.ReadAsStringAsync()).RootElement;
            (body.GetProperty("status").GetInt32(), body.GetProperty("code").GetString(), body.GetProperty("message").GetString())
                .Should().Be((403, "SECOND_STEP_REQUIRED", "Admins need two-step sign-in. It takes about two minutes."));

            (await GetAsync(http, $"/api/v1/work/{policy}", "admin", passed: true)).StatusCode.Should().Be(HttpStatusCode.OK, policy);
        }

        (await GetAsync(http, "/api/v1/auth/two-step", "admin", passed: false)).StatusCode.Should().Be(HttpStatusCode.OK);
        // A name that only begins the same way isn't the account.
        (await GetAsync(http, "/api/v1/authors", "admin", passed: false)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("false")]
    public async Task WhileItIsNotRequired_NothingChangesForAnybody(string? required)
    {
        using IHost host = await HostAsync(required);
        using HttpClient http = host.GetTestServer().CreateClient();

        foreach (string policy in AdminPasses)
            (await GetAsync(http, $"/api/v1/work/{policy}", "admin", passed: false)).StatusCode.Should().Be(HttpStatusCode.OK, policy);
        (await GetAsync(http, "/api/v1/work/AdminOnly", "owner", passed: false)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await http.GetAsync("/api/v1/work/AdminOnly")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task WhileItIsRequired_OtherRolesAreAskedForNothing_AndOrdinaryRefusalsStayOrdinary()
    {
        using IHost host = await HostAsync("true");
        using HttpClient http = host.GetTestServer().CreateClient();

        (await GetAsync(http, "/api/v1/work/OwnerOnly", "owner", passed: false)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await GetAsync(http, "/api/v1/work/ArtistAndAbove", "artist", passed: false)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await GetAsync(http, "/api/v1/work/ClientAndAbove", "client", passed: false)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await http.GetAsync("/api/v1/work/AdminOnly")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        foreach ((string role, string policy) in new[] { ("owner", "AdminOnly"), ("admin", "ClientOnly") })
        {
            HttpResponseMessage refused = await GetAsync(http, $"/api/v1/work/{policy}", role, passed: false);
            refused.StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await refused.Content.ReadAsStringAsync()).Should().BeEmpty();
        }
    }

    /// <summary>A new policy that lets admins in has to carry the requirement too.</summary>
    [Fact]
    public async Task EveryPolicyThatLetsAnAdminIn_AsksForIt()
    {
        string source = await File.ReadAllTextAsync(Path.Combine(RepoRoot(), "Pena_e_Arte.API", "Extensions", "AuthorizationExtensions.cs"));
        List<string> names = [.. System.Text.RegularExpressions.Regex.Matches(source, "AddPolicy\\(\"(\\w+)\"").Select(m => m.Groups[1].Value)];
        ServiceCollection services = new();
        services.AddApiAuthorization();
        AuthorizationOptions options = services.BuildServiceProvider().GetRequiredService<IOptions<AuthorizationOptions>>().Value;

        List<AuthorizationPolicy> open = [.. names.Select(name => options.GetPolicy(name)!)
            .Where(p => p.Requirements.OfType<RolesAuthorizationRequirement>().Any(r => r.AllowedRoles.Contains("admin")))];

        open.Should().HaveCount(4);
        open.Append(options.DefaultPolicy).Should().OnlyContain(p => p.Requirements.OfType<AdminSecondStepRequirement>().Any());
    }

    private static Task<HttpResponseMessage> GetAsync(HttpClient http, string address, string role, bool passed)
    {
        Dictionary<string, object> claims = new() { ["sub"] = Guid.NewGuid().ToString(), ["role"] = role };
        if (passed) claims["amr"] = "mfa";
        string token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "test-issuer",
            Audience = "test-audience",
            Expires = DateTime.UtcNow.AddMinutes(5),
            Claims = claims,
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Key)), SecurityAlgorithms.HmacSha256),
        });
        HttpRequestMessage request = new(HttpMethod.Get, address);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return http.SendAsync(request);
    }

    private static Task<IHost> HostAsync(string? required) => new HostBuilder()
        // The API key's handler wants a database, and nothing here signs in with a key.
        .UseDefaultServiceProvider(options => options.ValidateOnBuild = false)
        .ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:SecretKey"] = Key,
            ["Jwt:Issuer"] = "test-issuer",
            ["Jwt:Audience"] = "test-audience",
            ["SecondStep:RequiredForAdmins"] = required,
        }))
        .ConfigureWebHost(web => web.UseTestServer()
            .ConfigureServices((context, services) =>
            {
                services.AddRouting();
                services.Configure<SecondStepOptions>(context.Configuration.GetSection(SecondStepOptions.Section));
                services.AddApiAuthentication(context.Configuration);
                services.AddApiAuthorization();
            })
            .Configure(app =>
            {
                app.UseRouting();
                app.UseAuthentication();
                app.UseAuthorization();
                app.UseEndpoints(endpoints =>
                {
                    foreach (string policy in AdminPasses.Append("ClientOnly"))
                    {
                        RouteHandlerBuilder endpoint = endpoints.MapGet($"/api/v1/work/{policy}", () => Results.Ok());
                        _ = policy.Length == 0 ? endpoint.RequireAuthorization() : endpoint.RequireAuthorization(policy);
                    }
                    endpoints.MapGet("/api/v1/auth/two-step", () => Results.Ok()).RequireAuthorization();
                    endpoints.MapGet("/api/v1/authors", () => Results.Ok()).RequireAuthorization();
                });
            }))
        .StartAsync();

    private static string RepoRoot()
    {
        DirectoryInfo? folder = new(AppContext.BaseDirectory);
        while (folder is not null && !Directory.Exists(Path.Combine(folder.FullName, "Pena_e_Arte.API"))) folder = folder.Parent;
        return folder?.FullName ?? throw new InvalidOperationException("The repo wasn't found above the test's folder.");
    }
}
