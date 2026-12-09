using System.Security.Claims;

namespace Pena_e_Arte.Infrastructure.Hubs;

/// <summary>Which of a studio's realtime groups a connection may be put in.</summary>
public enum StudioAudience
{
    /// <summary>Not a member of the studio (or no role that may listen): joins nothing.</summary>
    None,

    /// <summary>Owner of the studio, or a platform admin: receives every event with its full payload.</summary>
    Owner,

    /// <summary>
    /// An artist of the studio: receives the payload of the events the artist screens use, and for a
    /// notification only its id and time (the row may be addressed to someone else).
    /// </summary>
    Artist,

    /// <summary>A client of the studio: receives event names only, never a payload about anyone.</summary>
    Client,
}

/// <summary>
/// The one place that names a studio's realtime groups and decides who may join which.
/// <para>
/// Event payloads pushed to a studio (appointments, payments, designs, notification rows) carry other
/// people's names and details, so who receives them depends on the role. The owner sees the whole
/// studio through the API, so the owner's group gets every payload. An artist's bell shows only the
/// rows addressed to that artist (GET /notifications), so the artists' group never gets a notification
/// row, only the signal to refetch. A client's app still needs to know that something changed, to
/// refetch its own data through the API (which scopes every read to that client), so clients get a
/// group that carries the event name and nothing else.
/// </para>
/// </summary>
public static class StudioGroups
{
    private const string AdminRole = "admin";
    private const string OwnerRole = "owner";
    private const string ArtistRole = "artist";
    private const string ClientRole = "client";

    /// <summary>Full payloads of every event. Owner and admin connections only.</summary>
    public static string Owners(Guid studioId) => $"studio:{studioId}";

    /// <summary>
    /// The studio's artists. Which events carry a payload here is decided in RealtimeNotifier;
    /// a notification never does.
    /// </summary>
    public static string Artists(Guid studioId) => $"studio-artists:{studioId}";

    /// <summary>Event names without payloads. The studio's signed-in clients.</summary>
    public static string ClientSignals(Guid studioId) => $"studio-clients:{studioId}";

    /// <summary>
    /// Decides the audience from the connection's own claims. Hub paths are exempt from
    /// TenantMiddleware, so the claims are the only source of truth here. Nothing the caller sends
    /// besides the studio id is read: a connection cannot ask for a role.
    /// </summary>
    public static StudioAudience ResolveAudience(ClaimsPrincipal? user, Guid requestedStudioId)
    {
        if (user is null || requestedStudioId == Guid.Empty) return StudioAudience.None;

        HashSet<string> roles = user.FindAll(ClaimTypes.Role)
            .Select(c => c.Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // An admin has no studio of their own and may listen to any studio for platform support,
        // like the admin role's other documented cross-tenant reads.
        if (roles.Contains(AdminRole)) return StudioAudience.Owner;

        Guid callerStudioId = Guid.TryParse(user.FindFirstValue("tenant_id"), out Guid sid) ? sid : Guid.Empty;
        if (callerStudioId != requestedStudioId) return StudioAudience.None;

        // The role claim decides, and the widest role wins. An owner who also has an artist profile
        // (Artist.UserId may be the owner's account) signs in with the owner role and stays an owner here.
        if (roles.Contains(OwnerRole)) return StudioAudience.Owner;
        if (roles.Contains(ArtistRole)) return StudioAudience.Artist;
        if (roles.Contains(ClientRole)) return StudioAudience.Client;

        // A principal with the studio's tenant_id but no known role (an API key, a future role):
        // least privilege, joins nothing.
        return StudioAudience.None;
    }
}
