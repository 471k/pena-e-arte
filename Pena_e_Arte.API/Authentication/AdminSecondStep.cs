using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.Extensions.Options;
using Pena_e_Arte.Domain.Services;
using Pena_e_Arte.Infrastructure.Services.TwoStep;

namespace Pena_e_Arte.API.Authentication;

/// <summary>
/// AUTH-SECOND-STEP: while <see cref="SecondStepOptions.RequiredForAdmins"/> is on, a platform admin whose session hasn't
/// passed the second step reaches only their own account, where it is set up. It is part of every policy that lets an admin
/// in, the default one included (AuthorizationExtensions), so no endpoint or hub has to know about it.
/// </summary>
public sealed class AdminSecondStepRequirement : IAuthorizationRequirement;

public sealed class AdminSecondStepHandler(IOptions<SecondStepOptions> options) : AuthorizationHandler<AdminSecondStepRequirement>
{
    private static readonly PathString OwnAccount = "/api/v1/auth";

    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, AdminSecondStepRequirement requirement)
    {
        if (!options.Value.RequiredForAdmins
            || !context.User.IsInRole("admin")
            || HasPassed(context.User)
            || (context.Resource is HttpContext http && http.Request.Path.StartsWithSegments(OwnAccount)))
            context.Succeed(requirement);
        return Task.CompletedTask;
    }

    /// <summary>The token's <c>amr</c> claim, which the JWT handler renames on the way in.</summary>
    private static bool HasPassed(ClaimsPrincipal user) => user.HasClaim(claim =>
        claim.Type is "amr" or "http://schemas.microsoft.com/claims/authnmethodsreferences"
        && claim.Value == TwoStepRules.PassedClaimValue);
}

/// <summary>Says which 403 this is, so the app can lead to the page where it is set up. Every other answer is ASP.NET's own.</summary>
public sealed class AdminSecondStepResultHandler : IAuthorizationMiddlewareResultHandler
{
    public const string Code = "SECOND_STEP_REQUIRED";

    // TODO(marketing)
    public const string Message = "Admins need two-step sign-in. It takes about two minutes.";

    private readonly AuthorizationMiddlewareResultHandler _otherwise = new();

    public Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult result)
    {
        bool isMissing = result.Forbidden
            && result.AuthorizationFailure?.FailedRequirements.Any(r => r is AdminSecondStepRequirement) == true;
        if (!isMissing) return _otherwise.HandleAsync(next, context, policy, result);

        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        context.Response.ContentType = "application/json";
        return context.Response.WriteAsync(JsonSerializer.Serialize(
            new { status = StatusCodes.Status403Forbidden, message = Message, code = Code }));
    }
}
