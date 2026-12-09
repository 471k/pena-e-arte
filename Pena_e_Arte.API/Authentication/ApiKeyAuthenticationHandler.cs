using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;

namespace Pena_e_Arte.API.Authentication;

public class ApiKeyAuthenticationSchemeOptions : AuthenticationSchemeOptions
{
    public const string Scheme = "ApiKey";
    public const string HeaderName = "X-Api-Key";

    /// <summary>The claim every endpoint behind the "ExternalApiAccess" policy checks for —
    /// deliberately not a role, so this principal is never accidentally accepted by an
    /// existing role-based policy (OwnerOnly, ArtistAndAbove, etc.), and a normal JWT
    /// principal never accidentally satisfies this one.</summary>
    public const string ScopeClaimType = "scope";
    public const string ExternalApiScope = "external-api";

    /// <summary>E9 gap 6: "true" when the key's studio is on a plan with API access (Plan.AllowApiAccess), else
    /// "false". <see cref="ExternalApiPlanAccessFilter"/> answers 402 PLAN_NO_API_ACCESS unless it is "true". The key
    /// itself stays valid, so it works again as soon as the studio is on such a plan.</summary>
    public const string PlanApiAccessClaimType = "plan_api_access";
}

/// <summary>
/// Authenticates a request via the X-Api-Key header against StudioApiKey.KeyHash. On
/// success, produces a ClaimsPrincipal carrying a tenant_id claim. ExternalApiAuthenticationMiddleware
/// (UseApiAuthentication) sets it as HttpContext.User before TenantMiddleware runs, so TenantMiddleware
/// picks it up the same way it does for a normal JWT (tenant query filters, suspension and
/// subscription checks). Not the default scheme: UseAuthentication alone never runs it (EXT1).
/// </summary>
public class ApiKeyAuthenticationHandler(
    IOptionsMonitor<ApiKeyAuthenticationSchemeOptions> options,
    ILoggerFactory loggerFactory,
    UrlEncoder encoder,
    IAppDbContext db)
    : AuthenticationHandler<ApiKeyAuthenticationSchemeOptions>(options, loggerFactory, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(ApiKeyAuthenticationSchemeOptions.HeaderName, out var headerValues))
            return AuthenticateResult.NoResult();

        string? rawKey = headerValues.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(rawKey))
            return AuthenticateResult.Fail("Missing API key.");

        string keyHash = ApiKeyHasher.Hash(rawKey);

        // Approved cross-tenant lookup: the caller's studio isn't known yet — same shape as
        // resolving a refresh token or a StudioJoinInvite by opaque value before any tenant
        // context exists.
        StudioApiKey? key = await db.StudioApiKeys
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(k => k.KeyHash == keyHash && k.RevokedAt == null, Context.RequestAborted);

        if (key is null)
            return AuthenticateResult.Fail("Invalid or revoked API key.");

        key.LastUsedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(Context.RequestAborted);

        // E9 gap 6: same rule as creating a key (GenerateStudioApiKeyHandler): the plan must include API access; no
        // plan (a trial) does not. Subscriptions carry no tenant filter; read by the key's own studio id.
        bool planAllowsApiAccess = await db.Subscriptions
            .AsNoTracking()
            .Where(s => s.StudioId == key.StudioId)
            .Select(s => s.Plan != null && s.Plan.AllowApiAccess)
            .FirstOrDefaultAsync(Context.RequestAborted);

        List<Claim> claims =
        [
            new(ClaimTypes.NameIdentifier, key.Id.ToString()),
            new("tenant_id", key.StudioId.ToString()),
            new(ApiKeyAuthenticationSchemeOptions.ScopeClaimType, ApiKeyAuthenticationSchemeOptions.ExternalApiScope),
            new(ApiKeyAuthenticationSchemeOptions.PlanApiAccessClaimType, planAllowsApiAccess ? "true" : "false"),
        ];

        ClaimsIdentity identity = new(claims, ApiKeyAuthenticationSchemeOptions.Scheme);
        ClaimsPrincipal principal = new(identity);
        AuthenticationTicket ticket = new(principal, ApiKeyAuthenticationSchemeOptions.Scheme);

        return AuthenticateResult.Success(ticket);
    }
}
