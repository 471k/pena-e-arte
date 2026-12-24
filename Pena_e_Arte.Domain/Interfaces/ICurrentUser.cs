namespace Pena_e_Arte.Domain.Interfaces;

public interface ICurrentUser
{
    Guid UserId { get; }
    string Role { get; }

    /// <summary>Every role the token carries. <see cref="Role"/> is only the first of them; a token has one role almost
    /// always, and nothing but the assistant asks for all (SUPPORT-ASSISTANT D4).</summary>
    IReadOnlyList<string> Roles => Role.Length == 0 ? [] : [Role];
    string? Email { get; }
    bool IsAuthenticated { get; }

    /// <summary>Whether the account's email was confirmed when this request's token was issued (the
    /// <c>email_verified</c> claim). It becomes true with the next renewed token after the confirmation.</summary>
    bool EmailConfirmed { get; }

    /// <summary>True when the current request's JWT carries an "imp" claim — i.e. this
    /// is a platform admin acting under an active Support Impersonation session, not a
    /// normal admin request. See AuditLogBehavior, which uses this to record
    /// "admin-impersonating" instead of the raw "admin" role on every audited action.</summary>
    bool IsImpersonating { get; }
}
