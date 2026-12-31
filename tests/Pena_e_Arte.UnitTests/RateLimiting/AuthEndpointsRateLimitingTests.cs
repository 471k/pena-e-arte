using FluentAssertions;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Pena_e_Arte.API.Endpoints;

namespace Pena_e_Arte.UnitTests.RateLimiting;

/// <summary>
/// Which limit each endpoint under /api/v1/auth has. Mapping endpoints only registers routing metadata, no handler runs, so
/// this needs no database or Redis; AuthRateLimitingTests (integration) sends the requests.
/// </summary>
public class AuthEndpointsRateLimitingTests
{
    private const string NoneOnPurpose = "none";

    /// <summary>A new endpoint belongs here with the limit it needs (see the comment in AuthEndpoints).</summary>
    private static readonly Dictionary<string, string> Expected = new()
    {
        ["POST /login"] = "auth",
        ["POST /second-step"] = "auth",
        ["POST /register"] = "auth",
        ["POST /register/solo-artist"] = "auth",
        ["POST /register/studio-owner"] = "auth",
        ["POST /forgot-password"] = "auth",
        ["POST /reset-password"] = "auth",
        ["GET /verify-email"] = "auth",
        ["GET /confirm-change-email"] = "auth",

        ["POST /oauth/login"] = "auth-provider",
        ["POST /oauth/register"] = "auth-provider",

        ["POST /refresh"] = "auth-session",

        ["POST /switch-studio"] = "auth-account",
        ["DELETE /sessions/{id:guid}"] = "auth-account",
        ["POST /sessions/revoke-others"] = "auth-account",
        ["POST /resend-verification"] = "auth-account",
        ["POST /change-email"] = "auth-account",
        ["PATCH /change-password"] = "auth-account",
        ["POST /two-step/setup"] = "auth-account",
        ["POST /two-step/confirm"] = "auth-account",
        ["POST /two-step/turn-off"] = "auth-account",
        ["POST /two-step/recovery-codes"] = "auth-account",

        // Signing out must always work. The rest are a signed-in person's own lists and answers.
        ["POST /sign-out"] = NoneOnPurpose,
        ["GET /sessions"] = NoneOnPurpose,
        ["GET /two-step"] = NoneOnPurpose,
        ["GET /my-studios"] = NoneOnPurpose,
        ["DELETE /my-studios/{studioId:guid}"] = NoneOnPurpose,
        ["GET /my-studios/{studioId:guid}/notification-preferences"] = NoneOnPurpose,
        ["PUT /my-studios/{studioId:guid}/notification-preferences"] = NoneOnPurpose,
        ["GET /join-invites"] = NoneOnPurpose,
        ["POST /join-invites/{id:guid}/accept"] = NoneOnPurpose,
        ["POST /join-invites/{id:guid}/decline"] = NoneOnPurpose,
    };

    [Fact]
    public void EveryAuthEndpoint_HasTheLimitItIsListedWith()
    {
        using WebApplication app = WebApplicationWithAuthEndpoints();

        Dictionary<string, string> mapped = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .SelectMany(endpoint => endpoint.Metadata.GetRequiredMetadata<HttpMethodMetadata>().HttpMethods.Select(method => (
                Name: $"{method} {endpoint.RoutePattern.RawText!.Replace("/api/v1/auth", "")}",
                Limit: endpoint.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName ?? NoneOnPurpose)))
            .ToDictionary(e => e.Name, e => e.Limit);

        mapped.Should().BeEquivalentTo(Expected, "an endpoint that isn't listed needs a limit, or a reason to have none");
    }

    private static WebApplication WebApplicationWithAuthEndpoints()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Services.AddSingleton(Substitute.For<ISender>());
        WebApplication app = builder.Build();
        app.MapAuthEndpoints();
        return app;
    }
}
