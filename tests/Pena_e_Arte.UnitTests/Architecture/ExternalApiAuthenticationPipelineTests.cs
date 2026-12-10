using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Pena_e_Arte.API.Authentication;
using Pena_e_Arte.API.Extensions;
using Xunit;

namespace Pena_e_Arte.UnitTests.Architecture;

/// <summary>
/// EXT1 (9 Dec 2026): the API key has to be the identity before the rate limiter and TenantMiddleware read
/// HttpContext.User. The integration tests (ExternalApiTenantEndpointTests) build their pipeline with the same
/// <see cref="AuthenticationExtensions.UseApiAuthentication"/>; this pins that Program.cs uses it too, in that place.
/// </summary>
public class ExternalApiAuthenticationPipelineTests
{
    [Fact]
    public void Program_uses_UseApiAuthentication_before_the_rate_limiter_the_tenant_middleware_and_authorization()
    {
        string program = File.ReadAllText(Path.Combine(FindRepoRoot(), "Pena_e_Arte.API", "Program.cs"));

        program.Should().NotContain("app.UseAuthentication();",
            "UseAuthentication alone never runs the ApiKey scheme; UseApiAuthentication includes it");
        int authentication = IndexOfOnce(program, "app.UseApiAuthentication();");
        int rateLimiter = IndexOfOnce(program, "app.UseRateLimiter();");
        int tenant = IndexOfOnce(program, "app.UseMiddleware<TenantMiddleware>();");
        int authorization = IndexOfOnce(program, "app.UseAuthorization();");

        authentication.Should().BeLessThan(rateLimiter);
        rateLimiter.Should().BeLessThan(tenant);
        tenant.Should().BeLessThan(authorization);
    }

    // Any case: AuthorizationOptions looks policy names up ignoring case, so "externalapiaccess" is the same policy.
    [Theory]
    [InlineData(AuthorizationExtensions.ExternalApiAccessPolicy)]
    [InlineData("externalapiaccess")]
    public void An_endpoint_behind_the_ExternalApiAccess_policy_is_an_external_API_endpoint(string policy)
    {
        Endpoint endpoint = EndpointWith(new AuthorizeAttribute("OwnerOnly"), new AuthorizeAttribute(policy));

        ExternalApiAuthenticationMiddleware.IsExternalApiEndpoint(endpoint).Should().BeTrue();
    }

    [Theory]
    [InlineData("OwnerOnly")]
    [InlineData("ClientAndAbove")]
    [InlineData("AdminOnly")]
    public void An_endpoint_behind_any_other_policy_is_not(string policy)
    {
        Endpoint endpoint = EndpointWith(new AuthorizeAttribute(policy));

        ExternalApiAuthenticationMiddleware.IsExternalApiEndpoint(endpoint).Should().BeFalse();
    }

    [Fact]
    public void No_endpoint_or_an_endpoint_without_authorization_is_not()
    {
        ExternalApiAuthenticationMiddleware.IsExternalApiEndpoint(null).Should().BeFalse();
        ExternalApiAuthenticationMiddleware.IsExternalApiEndpoint(EndpointWith()).Should().BeFalse();
        ExternalApiAuthenticationMiddleware.IsExternalApiEndpoint(EndpointWith(new AuthorizeAttribute())).Should().BeFalse();
    }

    private static Endpoint EndpointWith(params object[] metadata) =>
        new(_ => Task.CompletedTask, new EndpointMetadataCollection(metadata), "test");

    private static int IndexOfOnce(string text, string value)
    {
        int first = text.IndexOf(value, StringComparison.Ordinal);
        first.Should().BeGreaterThanOrEqualTo(0, $"Program.cs should contain {value}");
        text.IndexOf(value, first + value.Length, StringComparison.Ordinal).Should().Be(-1, $"{value} should appear once");
        return first;
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "Pena_e_Arte.Application")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repo root not found.");
    }
}
