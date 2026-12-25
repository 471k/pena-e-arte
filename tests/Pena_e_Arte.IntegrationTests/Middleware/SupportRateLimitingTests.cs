using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pena_e_Arte.API.Extensions;

namespace Pena_e_Arte.IntegrationTests.Middleware;

/// <summary>The limits of the Help window, through the real AddApiRateLimiting(). A request sends an email and a message may
/// cost money, so the numbers are pinned. Which route has which limit: SupportEndpointsRateLimitingTests.</summary>
public class SupportRateLimitingTests
{
    [Theory]
    [InlineData("support-write", 10)]
    [InlineData("support-message", 10)]
    [InlineData("support-picture", 20)]
    public async Task APersonOverTheirLimit_IsStopped_AndNobodyElseIs(string policy, int limit)
    {
        using IHost host = await StartAsync(policy);
        using HttpClient client = host.GetTestClient();

        (await SendAsync(client, limit, "ana")).Should().OnlyContain(code => code == HttpStatusCode.OK);
        (await SendAsync(client, 1, "ana")).Should().Equal(HttpStatusCode.TooManyRequests);
        (await SendAsync(client, 1, "ben")).Should().Equal(HttpStatusCode.OK);
    }

    /// <summary>Counted by address: a new session token doesn't start a new count.</summary>
    [Theory]
    [InlineData("support-guest", 20)]
    [InlineData("support-guest-write", 10)]
    [InlineData("support-guest-picture", 20)]
    public async Task VisitorsOverTheLimitOfTheirAddress_AreStopped_WhateverTokenTheySend(string policy, int limit)
    {
        using IHost host = await StartAsync(policy);
        using HttpClient client = host.GetTestClient();

        (await SendAsync(client, limit)).Should().OnlyContain(code => code == HttpStatusCode.OK);
        client.DefaultRequestHeaders.Add("X-Support-Session", "another-token");
        (await SendAsync(client, 1)).Should().Equal(HttpStatusCode.TooManyRequests);
    }

    private static async Task<List<HttpStatusCode>> SendAsync(HttpClient client, int times, string? user = null)
    {
        List<HttpStatusCode> codes = [];
        for (int i = 0; i < times; i++)
        {
            using HttpRequestMessage request = new(HttpMethod.Post, "/probe");
            if (user is not null) request.Headers.Add("X-Test-User", user);
            codes.Add((await client.SendAsync(request)).StatusCode);
        }

        return codes;
    }

    private static Task<IHost> StartAsync(string policy) => new HostBuilder()
        .ConfigureWebHost(web => web
            .UseTestServer()
            .ConfigureServices(services =>
            {
                services.AddRouting();
                services.AddSingleton(CountingRedis.Create());
                services.AddAuthentication("test").AddScheme<AuthenticationSchemeOptions, ByHeader>("test", null);
                services.AddAuthorization();
                services.AddApiRateLimiting();
            })
            .Configure(app => app
                .UseRouting().UseAuthentication().UseRateLimiter().UseAuthorization()
                .UseEndpoints(endpoints => endpoints.MapPost("/probe", () => Results.Ok()).RequireRateLimiting(policy))))
        .StartAsync();

    private sealed class ByHeader(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync() =>
            Task.FromResult(Request.Headers["X-Test-User"].FirstOrDefault() is not string user
                ? AuthenticateResult.NoResult()
                : AuthenticateResult.Success(new AuthenticationTicket(
                    new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, user)], Scheme.Name)), Scheme.Name)));
    }
}
