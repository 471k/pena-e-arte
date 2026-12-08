using System.Security.Claims;

namespace Pena_e_Arte.Infrastructure.Hubs;

/// <summary>Which of a studio's realtime groups a connection may be put in.</summary>
public enum StudioAudience
{
    /// <summary>Not a member of the studio (or no role that may listen): joins nothing.</summary>
    None,

    /// <summary>Owner or artist of the studio, or a platform admin: receives full event payloads.</summary>
    Staff,

    /// <summary>A client of the studio: receives event names only, never a payload about anyone.</summary>
    Client,
}

/// <summary>
/// The one place that names a studio's realtime groups and decides who may join which.
/// <para>
/// Event payloads pushed to a studio (appointments, payments, designs, notification rows) carry other
/// people's names and details, so only the studio's staff may receive them. A client's app still needs
/// to know that something changed, to refetch its own data through the API (which scopes every read to
/// that client), so clients get a separate group that carries the event name and nothing else.
/// </para>
/// </summary>
public static class StudioGroups
{
    private const string AdminRole = "admin";
    private const string OwnerRole = "owner";
    private const string ArtistRole = "artist";
    private const string ClientRole = "client";

    /// <summary>Full payloads. Owner, artist and admin connections only.</summary>
    public static string Staff(Guid studioId) => $"studio:{studioId}";

    /// <summary>Event names without payloads. The studio's signed-in clients.</summary>
    public static string ClientSignals(Guid studioId) => $"studio-clients:{studioId}";

    /// <summary>
    /// Decides the audience from the connection's own claims. Hub paths are exempt from
    /// TenantMiddleware, so the claims are the only source of truth here.
    /// </summary>
    public static StudioAudience ResolveAudience(ClaimsPrincipal? user, Guid requestedStudioId)
    {
        if (user is null || requestedStudioId == Guid.Empty) return StudioAudience.None;

        HashSet<string> roles = user.FindAll(ClaimTypes.Role)
            .Select(c => c.Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // An admin has no studio of their own and may listen to any studio for platform support,
        // like the admin role's other documented cross-tenant reads.
        if (roles.Contains(AdminRole)) return StudioAudience.Staff;

        Guid callerStudioId = Guid.TryParse(user.FindFirstValue("tenant_id"), out Guid sid) ? sid : Guid.Empty;
        if (callerStudioId != requestedStudioId) return StudioAudience.None;

        if (roles.Contains(OwnerRole) || roles.Contains(ArtistRole)) return StudioAudience.Staff;
        if (roles.Contains(ClientRole)) return StudioAudience.Client;

        // A principal with the studio's tenant_id but no known role (an API key, a future role):
        // least privilege, joins nothing.
        return StudioAudience.None;
    }
}
