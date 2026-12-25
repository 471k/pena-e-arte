using FluentAssertions;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Pena_e_Arte.API.Endpoints;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.UnitTests.RateLimiting;

/// <summary>Which limit each route of the Help window has. That the limits work: SupportRateLimitingTests.</summary>
public class SupportEndpointsRateLimitingTests
{
    [Fact]
    public void EveryRouteThatSendsOrStoresSomething_HasItsLimit()
    {
        List<RouteEndpoint> routes = Routes();

        routes.Where(r => !Methods(r).Contains("GET")).ToDictionary(Name, r => r.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName)
            .Should().BeEquivalentTo(new Dictionary<string, string?>
            {
                ["/api/v1/support/conversations"] = "support-message",
                ["/api/v1/support/conversations/{id:guid}/messages"] = "support-message",
                ["/api/v1/support/messages/{id:guid}/feedback"] = "support-message",
                ["/api/v1/support/screenshots/presign"] = "support-picture",
                ["/api/v1/support/requests"] = "support-write",
                ["/api/v1/support/guest/conversations"] = "support-guest",
                ["/api/v1/support/guest/conversations/{id:guid}/messages"] = "support-guest",
                ["/api/v1/support/guest/messages/{id:guid}/feedback"] = "support-guest",
                ["/api/v1/support/guest/screenshots/presign"] = "support-guest-picture",
                ["/api/v1/support/guest/requests"] = "support-guest-write",
                // A mark on a row that is there already: no email, no file, no cost.
                ["/api/v1/support/requests/{id:guid}/read"] = null,
                ["/api/v1/support/studio-requests/{id:guid}/status"] = null,
            });
        routes.Single(r => Name(r) == "/api/v1/support/guest/config").Metadata.GetMetadata<EnableRateLimitingAttribute>()!.PolicyName.Should().Be("public-read");
    }

    [Fact]
    public void OnlyTheVisitorsRoutes_AreOpenToEveryone() =>
        Routes().Where(r => r.Metadata.GetMetadata<IAllowAnonymous>() is not null).Should().OnlyContain(r => Name(r).StartsWith("/api/v1/support/guest/"))
            .And.HaveCount(Routes().Count(r => r.Metadata.GetMetadata<IAuthorizeData>() is null));

    private static string Name(RouteEndpoint route) => route.RoutePattern.RawText!.TrimEnd('/');

    private static IReadOnlyList<string> Methods(RouteEndpoint route) => route.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods;

    private static List<RouteEndpoint> Routes()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Services.AddSingleton(Substitute.For<ISender>());
        builder.Services.AddSingleton(Substitute.For<ICurrentTenant>());
        using WebApplication app = builder.Build();
        app.MapSupportAssistantEndpoints();
        return [.. ((IEndpointRouteBuilder)app).DataSources.SelectMany(d => d.Endpoints).OfType<RouteEndpoint>()];
    }
}
