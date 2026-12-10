using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Domain.Entities;

/// <summary>
/// Records a client's opt-in/opt-out preference for a specific notification
/// type and channel from a specific studio.
/// No global query filter — scoped by (UserId, StudioId) in every query, since a
/// client may hold preferences for studios that are not their active JWT tenant.
/// </summary>
public class ClientNotificationPreference
{
    public Guid Id { get; init; } = Guid.NewGuid();

    /// <summary>
    /// Whose preference this is. Despite the name, this holds one of two ids:
    /// <list type="bullet">
    /// <item>a client <b>with an account</b>: their Identity user id (<c>IdentityUser.Id</c>, created by ASP.NET Core
    /// Identity as <c>Guid.NewGuid().ToString()</c>, a random v4 Guid);</item>
    /// <item>a client <b>without an account</b> (added by the studio, so <c>Client.UserId</c> is null, OPT2): the
    /// <c>Client</c> row's id (<c>TenantEntity.Id</c>, <c>Guid.NewGuid()</c>, also a random v4 Guid).</item>
    /// </list>
    /// Both come from the same 122-bit random generator, so a user id and a client id never collide in practice, and
    /// the unique index on (UserId, StudioId, Type, Channel) keeps each owner's rows unique at each studio either way.
    /// See <c>ClientReminderEmails.PreferenceOwnerId</c>. Not renamed on purpose (OPT3): a rename would break pods
    /// still running the old code during a deploy. Also in <c>docs/claude/database.md</c>.
    /// </summary>
    public Guid UserId { get; set; }
    public Guid StudioId { get; set; }
    public NotificationType Type { get; set; }
    public NotificationChannel Channel { get; set; }
    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// OPT3 (10 Dec 2026): when this switch was last set, by the signed-in sheet or the email link. A client who has
    /// rows under both ids (set by link before they had an account, then signed in) gets the latest change; on a tie
    /// (rows from before OPT3 all carry the migration's default) the account's row wins, the rule before OPT3.
    /// </summary>
    public DateTime UpdatedAt { get; set; }
}
