using Microsoft.AspNetCore.Authorization;
using Pena_e_Arte.API.Authentication;

namespace Pena_e_Arte.API.Extensions;

public static class AuthorizationExtensions
{
    /// <summary>The API key policy. ExternalApiAuthenticationMiddleware finds the endpoints that use it.</summary>
    public const string ExternalApiAccessPolicy = "ExternalApiAccess";

    public static IServiceCollection AddApiAuthorization(this IServiceCollection services)
    {
        // AUTH-SECOND-STEP: part of every policy an admin passes, the default one ([Authorize], RequireAuthorization()) too.
        AdminSecondStepRequirement secondStep = new();
        services.AddSingleton<IAuthorizationHandler, AdminSecondStepHandler>();
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, AdminSecondStepResultHandler>();

        services.AddAuthorizationBuilder()
            .SetDefaultPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().AddRequirements(secondStep).Build())
            .AddPolicy("ClientOnly", p => p.RequireRole("client"))
            .AddPolicy("ClientAndAbove", p => p.RequireRole("client", "artist", "owner", "admin").AddRequirements(secondStep))
            .AddPolicy("ArtistAndAbove", p => p.RequireRole("artist", "owner", "admin").AddRequirements(secondStep))
            .AddPolicy("OwnerOnly", p => p.RequireRole("owner", "admin").AddRequirements(secondStep))
            .AddPolicy("AdminOnly", p => p.RequireRole("admin").AddRequirements(secondStep))
            // Accepts ONLY the ApiKey scheme — a normal JWT-authenticated owner/admin never
            // satisfies this, and an API key never satisfies any role-based policy above,
            // since ApiKeyAuthenticationHandler issues no role claim at all.
            .AddPolicy(ExternalApiAccessPolicy, p => p
                .AddAuthenticationSchemes(ApiKeyAuthenticationSchemeOptions.Scheme)
                .RequireClaim(ApiKeyAuthenticationSchemeOptions.ScopeClaimType, ApiKeyAuthenticationSchemeOptions.ExternalApiScope));

        return services;
    }
}
