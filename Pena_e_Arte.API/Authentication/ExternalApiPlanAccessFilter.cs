using Pena_e_Arte.Domain.Exceptions;

namespace Pena_e_Arte.API.Authentication;

/// <summary>
/// E9 gap 6 (9 Dec 2026): on the external API group, refuses a call whose API key belongs to a studio whose plan has
/// no API access (Free, or no plan) with 402 <c>PLAN_NO_API_ACCESS</c> (<see cref="PlanNoApiAccessException"/>,
/// mapped by ExceptionMiddleware). Runs after authorization, so the principal is the API key's
/// (<see cref="ApiKeyAuthenticationHandler"/> sets <see cref="ApiKeyAuthenticationSchemeOptions.PlanApiAccessClaimType"/>
/// from the plan on every request). Nothing is revoked or deleted: the same key works again once the plan includes API
/// access.
/// </summary>
public sealed class ExternalApiPlanAccessFilter : IEndpointFilter
{
    public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        if (!context.HttpContext.User.HasClaim(ApiKeyAuthenticationSchemeOptions.PlanApiAccessClaimType, "true"))
            throw new PlanNoApiAccessException();
        return next(context);
    }
}
