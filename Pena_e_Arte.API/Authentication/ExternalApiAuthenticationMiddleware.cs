using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Pena_e_Arte.API.Extensions;

namespace Pena_e_Arte.API.Authentication;

/// <summary>
/// EXT1 (9 Dec 2026): on an endpoint behind the "ExternalApiAccess" policy, makes the API key the request's only
/// identity before the rate limiter and <c>TenantMiddleware</c> run. <c>UseAuthentication</c> only runs the default
/// scheme (JWT), so before this the key's principal existed only from the authorization step on: TenantMiddleware never
/// saw its <c>tenant_id</c> (every list was empty and the suspension and subscription checks were skipped), a JWT sent
/// next to the key set the tenant instead (another studio's data under the key), and the "external-api" limiter put
/// every key in one bucket.
/// <para>On those endpoints <see cref="HttpContext.User"/> becomes the key's principal, or an anonymous one when there
/// is no valid key, so a JWT never decides the studio there. Every other endpoint is untouched: the JWT principal from
/// <c>UseAuthentication</c> is kept as it is. The authorization step authenticates the ApiKey scheme again for the
/// policy; the handler caches its result per request, so the key is looked up (and LastUsedAt written) once.</para>
/// </summary>
public sealed class ExternalApiAuthenticationMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (IsExternalApiEndpoint(context.GetEndpoint()))
        {
            AuthenticateResult result = await context.AuthenticateAsync(ApiKeyAuthenticationSchemeOptions.Scheme);
            context.User = result.Succeeded && result.Principal is not null
                ? result.Principal
                : new ClaimsPrincipal(new ClaimsIdentity());
        }

        await next(context);
    }

    // Decided by the endpoint's own authorization metadata (the same policy the authorization step will check), not by
    // its path, so it follows the endpoints wherever they are mapped. Ignores case, as AuthorizationOptions looks policy
    // names up.
    internal static bool IsExternalApiEndpoint(Endpoint? endpoint) =>
        endpoint is not null &&
        endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
            .Any(data => string.Equals(
                data.Policy, AuthorizationExtensions.ExternalApiAccessPolicy, StringComparison.OrdinalIgnoreCase));
}
