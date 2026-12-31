using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using FluentAssertions;
using MediatR;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using NSubstitute;
using Pena_e_Arte.API.Endpoints;
using Pena_e_Arte.API.Extensions;
using Pena_e_Arte.Application.Auth.Commands;
using Pena_e_Arte.Contracts.Responses;

namespace Pena_e_Arte.IntegrationTests.Middleware;

/// <summary>
/// The real auth endpoints behind the real limits (AddApiRateLimiting), all from one address: what one kind of request uses
/// up is not missing for another.
/// </summary>
public class AuthRateLimitingTests
{
    private const string SigningKeyValue = "auth-rate-limit-test-key-32-bytes-min!!!!";

    private static readonly object SignIn = new { email = "ana@example.com", password = "Password1!" };
    private static readonly object Renewal = new { refreshToken = "a-token" };
    private static readonly object ProviderToken = new { provider = "google", idToken = "a-token" };

    [Fact]
    public async Task ThirtyRenewalsInAMinute_LeaveSignInFree()
    {
        using IHost host = await StartAsync();
        using HttpClient client = host.GetTestClient();

        for (int i = 0; i < 30; i++)
            (await PostAsync(client, "refresh", Renewal)).Should().Be(HttpStatusCode.OK);

        (await PostAsync(client, "login", SignIn)).Should().Be(HttpStatusCode.OK);
        (await PostAsync(client, "oauth/login", ProviderToken)).Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("login", 10)]
    [InlineData("oauth/login", 30)]
    [InlineData("refresh", 120)]
    public async Task EachKind_HasItsOwnLimit(string path, int limit)
    {
        using IHost host = await StartAsync();
        using HttpClient client = host.GetTestClient();
        object body = path switch { "login" => SignIn, "refresh" => Renewal, _ => ProviderToken };

        for (int i = 0; i < limit; i++)
            (await PostAsync(client, path, body)).Should().Be(HttpStatusCode.OK, "request {0} of {1} a minute", i + 1, limit);

        (await PostAsync(client, path, body)).Should().Be(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task ChangesToOnesOwnAccount_AreCountedPerPerson()
    {
        using IHost host = await StartAsync();
        using HttpClient client = host.GetTestClient();
        string ana = TokenFor(Guid.NewGuid()), ben = TokenFor(Guid.NewGuid());

        for (int i = 0; i < 20; i++)
            (await PostAsync(client, "resend-verification", null, ana)).Should().Be(HttpStatusCode.NoContent);

        (await PostAsync(client, "resend-verification", null, ana)).Should().Be(HttpStatusCode.TooManyRequests);
        (await PostAsync(client, "resend-verification", null, ben)).Should().Be(HttpStatusCode.NoContent);
        (await PostAsync(client, "sign-out", null, ana)).Should().Be(HttpStatusCode.NoContent, "signing out always works");
    }

    private static async Task<HttpStatusCode> PostAsync(HttpClient client, string path, object? body, string? token = null)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, $"/api/v1/auth/{path}")
        {
            Content = body is null ? null : JsonContent.Create(body),
        };
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using HttpResponseMessage response = await client.SendAsync(request);
        return response.StatusCode;
    }

    private static string TokenFor(Guid userId) =>
        new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: "iss", audience: "aud",
            claims: [new Claim(ClaimTypes.NameIdentifier, userId.ToString())],
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKeyValue)), SecurityAlgorithms.HmacSha256)));

    private static ISender SignsEverybodyIn()
    {
        SignInResponse signedIn = new(new AuthResponse("access", "refresh"), null);
        ISender sender = Substitute.For<ISender>();
        sender.Send(Arg.Any<LoginCommand>(), Arg.Any<CancellationToken>()).Returns(signedIn);
        sender.Send(Arg.Any<OAuthLoginCommand>(), Arg.Any<CancellationToken>()).Returns(signedIn);
        return sender;
    }

    private static Task<IHost> StartAsync() => new HostBuilder()
        .ConfigureWebHost(web =>
        {
            web.UseTestServer();
            web.ConfigureServices(services =>
            {
                services.AddRouting();
                services.AddSingleton(CountingRedis.Create());
                services.AddSingleton(SignsEverybodyIn());
                services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
                    o.TokenValidationParameters = new TokenValidationParameters
                    {
                        ValidIssuer = "iss",
                        ValidAudience = "aud",
                        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKeyValue)),
                    });
                services.AddAuthorizationBuilder()
                    .AddPolicy("ClientAndAbove", policy => policy.RequireAuthenticatedUser())
                    .AddPolicy("ClientOnly", policy => policy.RequireAuthenticatedUser());
                services.AddApiRateLimiting();
            });
            web.Configure(app =>
            {
                // The order of Program.cs: who is asking is known before the limits count.
                app.UseRouting();
                app.UseAuthentication();
                app.UseRateLimiter();
                app.UseAuthorization();
                app.UseEndpoints(endpoints => endpoints.MapAuthEndpoints());
            });
        })
        .StartAsync();
}
