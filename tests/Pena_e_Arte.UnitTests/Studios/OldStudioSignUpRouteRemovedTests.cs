using FluentAssertions;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Pena_e_Arte.API.Endpoints;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.UnitTests.Studios;

/// <summary>
/// SIGNUP-CLEANUP (21 Dec 2026): POST /api/v1/studios ("/studios/register", RegisterStudioCommand) created a studio
/// with no account behind it, the first half of the old two-call sign-up. Owners sign up at
/// POST /api/v1/auth/register/studio-owner, which creates both or neither. Mapping only reads routing metadata.
/// </summary>
public class OldStudioSignUpRouteRemovedTests
{
    [Fact]
    public void NothingAcceptsAPostToTheStudiosRoot()
    {
        using WebApplication app = BuildApp();

        RouteEndpoint[] endpoints = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(ds => ds.Endpoints)
            .OfType<RouteEndpoint>()
            .ToArray();

        endpoints.Should().Contain(e => e.RoutePattern.RawText == "/api/v1/auth/register/studio-owner");
        endpoints.Where(e =>
                (e.RoutePattern.RawText == "/api/v1/studios/" || e.RoutePattern.RawText == "/api/v1/studios") &&
                (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Contains("POST") ?? false))
            .Should().BeEmpty();
    }

    private static WebApplication BuildApp()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Services.AddSingleton(Substitute.For<ISender>());
        // Some studio endpoints take these straight from DI; mapping needs them registered.
        builder.Services.AddSingleton(Substitute.For<ICurrentTenant>());
        builder.Services.AddSingleton(Substitute.For<ICurrentUser>());
        builder.Services.AddAuthorization();
        WebApplication app = builder.Build();
        app.MapStudioEndpoints();
        app.MapReferralEndpoints();
        app.MapAuthEndpoints();
        return app;
    }
}
