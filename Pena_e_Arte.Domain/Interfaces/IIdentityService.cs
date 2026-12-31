using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Domain.Interfaces;

/// <summary>
/// What <see cref="IIdentityService.LoginWithVerifiedEmailAsync"/> did. <c>ConfirmedNow</c>: the account's email was not
/// confirmed before this sign-in. <c>PasswordRemoved</c>: it had a password, which no longer works.
/// <c>SecondStepTicket</c>: there are no tokens yet, the account asks for a code first.
/// </summary>
public sealed record VerifiedEmailSignIn(
    bool Success,
    string? AccessToken,
    string? RefreshToken,
    string? Error,
    Guid UserId,
    bool ConfirmedNow,
    bool PasswordRemoved,
    string? SecondStepTicket = null)
{
    public static VerifiedEmailSignIn Refused(string error) => new(false, null, null, error, Guid.Empty, false, false);
}

/// <summary>
/// What a sign-in with a password led to: tokens, a <c>SecondStepTicket</c> when the account asks for a code first, or an
/// error. Success with a ticket means that the password was right.
/// </summary>
public sealed record PasswordSignIn(
    bool Success, string? AccessToken, string? RefreshToken, string? Error, string? SecondStepTicket = null);

public enum SecondStepOutcome
{
    SignedIn,
    WrongCode,
    /// <summary>The code was wrong and it was the last try of this ticket.</summary>
    LastTryWrong,
    /// <summary>The ticket is used up, too old, or from another device.</summary>
    Over,
}

/// <summary><c>UserId</c> is set for everything but <see cref="SecondStepOutcome.Over"/>, the tokens only after signing in.</summary>
public sealed record SecondStepSignIn(
    SecondStepOutcome Outcome, Guid? UserId = null, string? AccessToken = null, string? RefreshToken = null);

public interface IIdentityService
{
    /// <summary>
    /// Creates an Identity user. <paramref name="studioId"/> is null for a studio-less
    /// client registration — no tenant_id claim or active-tenant token is set in that
    /// case, and the caller must not create a linked Client row either.
    /// </summary>
    Task<(bool Success, Guid UserId, string[] Errors)> CreateUserAsync(string email, string password, string role, Guid? studioId, string? firstName = null);

    /// <summary>
    /// Disables login for a user (account-erasure): locks the account out indefinitely and revokes
    /// its refresh token so no existing or new session can authenticate. Idempotent; a no-op if no
    /// such user exists.
    /// </summary>
    Task DisableLoginAsync(Guid userId, CancellationToken ct);

    /// <summary>
    /// Reverses DisableLoginAsync: clears the account lockout so the user can sign in again.
    /// Does not restore a refresh token — the user must sign in fresh with their password. No-op
    /// if no such user exists or the account was never locked out.
    /// </summary>
    Task EnableLoginAsync(Guid userId, CancellationToken ct);

    /// <summary>The ids of every account that has an email address and isn't closed (<see cref="DisableLoginAsync"/>).
    /// A short lockout after wrong passwords doesn't count as closed.</summary>
    Task<IReadOnlyList<Guid>> GetOpenAccountIdsAsync(CancellationToken ct);

    /// <summary>Permanently deletes the Identity user (used by the retention hard-purge). No-op if absent.</summary>
    Task DeleteUserAsync(Guid userId, CancellationToken ct);
    /// <summary>PB3: checks the password and starts a session for this device. Other devices stay signed in. An account
    /// with two-step sign-in gets a ticket for <see cref="FinishSecondStepAsync"/> and no session.</summary>
    Task<PasswordSignIn> LoginAsync(string email, string password);

    /// <summary>AUTH-SECOND-STEP: the code that follows a right password or a provider's sign-in. The only way from a ticket
    /// to a session. Wrong codes make the next try wait, counted per account.</summary>
    Task<SecondStepSignIn> FinishSecondStepAsync(string ticket, string code, bool isRecoveryCode, CancellationToken ct);

    /// <summary>Whether this is a signed-in person's own code. Counted like the ones above, and used up like them.</summary>
    Task<bool> CheckOwnCodeAsync(Guid userId, string code, bool isRecoveryCode, CancellationToken ct);

    /// <summary>Whether this is a signed-in person's own password. Counted like a try to sign in.</summary>
    Task<bool> CheckOwnPasswordAsync(Guid userId, string password, CancellationToken ct);

    Task<bool> HasPasswordAsync(Guid userId, CancellationToken ct);

    /// <summary>This device has just shown a right code: its session counts as having passed the second step, and every
    /// other device is signed out. Throws <see cref="Exceptions.SessionEndedException"/> when this one is signed out itself.</summary>
    Task KeepOnlyThisDeviceAsync(Guid userId, CancellationToken ct);
    Task<(bool Success, string? Token, string? Error)> GeneratePasswordResetTokenAsync(string email);
    /// <summary>
    /// <paramref name="TokenInvalid"/> is true when the failure is due to the reset
    /// token itself (missing user, malformed, or expired) rather than the new
    /// password failing policy — ASP.NET Core Identity's token provider does not
    /// distinguish "expired" from "malformed", so both surface the same flag.
    /// The token reached the person by email, so a successful reset also confirms the email. <paramref name="UserId"/> is
    /// the account then, and null after a failure.
    /// </summary>
    Task<(bool Success, string[] Errors, bool TokenInvalid, Guid? UserId)> ResetPasswordAsync(string email, string token, string newPassword);
    /// <summary>
    /// PB3: renews one device's session and returns a new token for it (the old one stops working). A token that
    /// was already replaced ends the session, except in the moments after a renewal (a second tab).
    /// </summary>
    Task<(bool Success, string? AccessToken, string? RefreshToken, string? Error)> RefreshTokenAsync(string refreshToken);
    Task<(bool Success, string[] Errors)> ChangePasswordAsync(Guid userId, string currentPassword, string newPassword, CancellationToken ct);

    /// <summary>
    /// PB3: ends one of the user's own sessions. <paramref name="callerSessionId"/> is the session of the device
    /// asking; it must be live. Ending one's own session (signing out) is allowed.
    /// </summary>
    Task<SessionRevokeOutcome> RevokeSessionAsync(Guid userId, Guid? callerSessionId, Guid sessionId, CancellationToken ct);

    /// <summary>PB3: ends every session of the user except the caller's, which must be live. Returns how many ended.</summary>
    Task<(SessionRevokeOutcome Outcome, int Ended)> RevokeOtherSessionsAsync(Guid userId, Guid? callerSessionId, CancellationToken ct);

    /// <summary>AUTH-SECOND-STEP: signs the account out on every device. Returns how many sessions ended.</summary>
    Task<int> EndEverySessionAsync(Guid userId, CancellationToken ct);

    /// <summary>PB3: signing out. Ends the given session of the user if it is live; a no-op otherwise.</summary>
    Task SignOutAsync(Guid userId, Guid sessionId, CancellationToken ct);

    /// <summary>
    /// SESS1: true when this request's access token names a session (its <c>sid</c> claim) that is not a live session
    /// of <paramref name="userId"/>: signed out, ended from another device, past its period, or not this user's.
    /// False when it names a live one, and when it names none (a token issued before sessions existed, or an
    /// impersonation token): those keep working until they expire, as before. Every path that hands new tokens to a
    /// caller who is already signed in asks this first, before it changes anything.
    /// </summary>
    Task<bool> IsCallerSessionEndedAsync(Guid userId, CancellationToken ct);
    Task<string> GenerateEmailConfirmationTokenAsync(Guid userId);
    /// <summary>Confirms the email with the emailed token. An email that is confirmed already answers success, whatever the
    /// token: nothing changes, and an older link (a guest's welcome email has two) must not end in an error.</summary>
    Task<(bool Success, string[] Errors)> ConfirmEmailAsync(Guid userId, string token, CancellationToken ct);
    Task<bool> IsEmailConfirmedAsync(Guid userId, CancellationToken ct);
    Task<string?> GetUserEmailAsync(Guid userId, CancellationToken ct);
    Task<Guid?> GetUserIdByEmailAsync(string email, CancellationToken ct);

    /// <summary>
    /// Returns the Identity roles held by the given user (e.g. "owner", "artist", "client",
    /// "admin"). Empty if no such user exists. This app's own flows only ever assign a user
    /// one role, but Identity itself does not prevent more than one, so callers should not
    /// assume a single-element result.
    /// </summary>
    Task<IReadOnlyList<string>> GetUserRolesAsync(Guid userId, CancellationToken ct);

    /// <summary>
    /// Returns the user's given-name Identity claim (set at registration when provided),
    /// or null if no account exists for the email or no such claim was ever set.
    /// </summary>
    Task<string?> GetUserDisplayNameAsync(string email, CancellationToken ct);

    /// <summary>
    /// The given-name claim of each account that still exists, keyed by user id. An id with no account
    /// (deleted) has no key; an account with no given name maps to null. One read for the accounts, then
    /// one claims read per account found, so callers pass a page's distinct ids, not a table.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, string?>> GetAccountGivenNamesAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct);

    /// <summary>
    /// Replaces (or adds) the user's given-name Identity claim — the name the header shows,
    /// baked into the JWT at login/refresh. No-op if the account does not exist. Callers decide
    /// WHEN it is appropriate: it renames the login identity shared by every role the person holds.
    /// </summary>
    Task SetUserGivenNameAsync(Guid userId, string givenName, CancellationToken ct);

    /// <summary>
    /// Issues a JWT for a user identified only by their verified email address.
    /// The caller is responsible for having already validated the OAuth ID token, and that the provider confirmed the email.
    /// Returns an error if no account exists with that email.
    /// The first such sign-in to an account whose email was not confirmed confirms it, removes the password (set by
    /// someone who had not shown that the address is theirs), makes older emailed links stop working and ends every other
    /// session, before the new session starts.
    /// </summary>
    Task<VerifiedEmailSignIn> LoginWithVerifiedEmailAsync(string email);

    /// <summary>
    /// Creates an Identity user without a password (OAuth-only account).
    /// The caller must have already verified the user's email via an OAuth ID token.
    /// Without a <paramref name="studioId"/> the account belongs to no studio yet, as with <see cref="CreateUserAsync"/>.
    /// </summary>
    Task<(bool Success, Guid UserId, string[] Errors)> CreateOAuthUserAsync(
        string email, string role, Guid? studioId, string? firstName);

    /// <summary>
    /// Returns every studio a client has a "tenant_id" claim for (i.e. every studio
    /// they've joined). Non-client roles will only ever have one.
    /// </summary>
    Task<IReadOnlyList<Guid>> GetTenantIdsAsync(Guid userId, CancellationToken ct);

    /// <summary>
    /// Returns the studio currently marked as active for this user (the one that will
    /// be embedded as the single "tenant_id" claim on their next issued token).
    /// </summary>
    Task<Guid?> GetActiveTenantIdAsync(Guid userId, CancellationToken ct);

    /// <summary>
    /// Ensures the user holds a "tenant_id" claim for the given studio. Idempotent —
    /// safe to call even if the user already belongs to that studio.
    /// </summary>
    Task EnsureTenantClaimAsync(Guid userId, Guid studioId, CancellationToken ct);

    /// <summary>
    /// Marks the given studio as active and reissues access + refresh tokens scoped to
    /// it. The caller must have already ensured the user holds a "tenant_id" claim for
    /// this studio (see <see cref="EnsureTenantClaimAsync"/>). The caller's own session is renewed. SESS1: when the
    /// request names a session that has ended (see <see cref="IsCallerSessionEndedAsync"/>) it throws
    /// <see cref="Exceptions.SessionEndedException"/> (401) and writes nothing: no new session, no active-studio change.
    /// </summary>
    Task<(bool Success, string? AccessToken, string? RefreshToken, string? Error)> IssueTokensForTenantAsync(
        Guid userId, Guid activeStudioId, CancellationToken ct);

    /// <summary>
    /// Removes the user's "tenant_id" claim for the given studio.
    /// Also clears the active-tenant token if it matches the removed studio.
    /// Idempotent — safe to call even if the user no longer holds that claim.
    /// </summary>
    Task RemoveTenantClaimAsync(Guid userId, Guid studioId, CancellationToken ct);

    /// <summary>
    /// Verifies <paramref name="currentPassword"/> and that <paramref name="newEmail"/> is
    /// not already in use, then issues a change-email token. The token must only ever be
    /// delivered to the NEW address — it is the proof that the account owner controls it,
    /// not just that they were logged in when the request was made.
    /// </summary>
    Task<(bool Success, string? Token, string[] Errors, bool EmailTaken)> GenerateChangeEmailTokenAsync(
        Guid userId, string currentPassword, string newEmail, CancellationToken ct);

    /// <summary>
    /// <paramref name="TokenInvalid"/> mirrors <see cref="ResetPasswordAsync"/> — true when
    /// the failure is the token itself (missing user, malformed, expired) rather than the
    /// new email having been claimed by someone else since the request was made
    /// (<paramref name="EmailTaken"/>). On success, also updates the username to match the
    /// new email — this app treats username and email as always identical (see
    /// <see cref="CreateUserAsync"/>) — so sign-in and every email lookup stays consistent.
    /// </summary>
    Task<(bool Success, string[] Errors, bool TokenInvalid, bool EmailTaken)> ConfirmChangeEmailAsync(
        Guid userId, string newEmail, string token, CancellationToken ct);

    /// <summary>
    /// Removes <paramref name="oldRole"/> and adds <paramref name="newRole"/> for the given user —
    /// for the one flow in this codebase where a user's role itself changes, not just their active
    /// tenant (a solo artist's owner account becoming an artist account when they accept a
    /// StudioJoinInvite; see AcceptStudioJoinInviteCommand). Idempotent with respect to each half:
    /// a no-op if the user does not currently hold <paramref name="oldRole"/>/already holds
    /// <paramref name="newRole"/>. Does not touch tenant_id claims or issued tokens — the caller
    /// must still call EnsureTenantClaimAsync/RemoveTenantClaimAsync/IssueTokensForTenantAsync
    /// separately, same as every other tenant-claim change in this codebase.
    /// </summary>
    Task SwapRoleAsync(Guid userId, string oldRole, string newRole, CancellationToken ct);

    /// <summary>
    /// Issues a short-lived JWT for Support Impersonation: role stays "admin" (every RBAC
    /// policy in this codebase already grants admin every role-based permission — see
    /// AuthorizationExtensions.cs), tenant_id is set to <paramref name="targetStudioId"/>,
    /// and a custom "imp" claim carries <paramref name="sessionId"/> so TenantMiddleware's
    /// gate can look the session up on every request without a second lookup key. The
    /// Sub/NameIdentifier claim remains the real admin's own user id — never a synthetic
    /// identity — so every audited action during the session is still correctly attributed.
    /// No refresh token is issued: the session is meant to hard-expire, not be renewable.
    /// </summary>
    Task<(bool Success, string? AccessToken, string? Error)> IssueImpersonationTokenAsync(
        Guid adminUserId, Guid targetStudioId, Guid sessionId, DateTime expiresAt);

    /// <summary>
    /// Returns the email address of every Identity user currently in the given role.
    /// Used for platform-level notices that must reach every admin account, not one
    /// hardcoded address. Empty list if the role has no members or doesn't exist.
    /// </summary>
    Task<IReadOnlyList<string>> GetEmailsInRoleAsync(string role, CancellationToken ct);

    /// <summary>The user ids of every account in the given role. Empty when there is none.</summary>
    Task<IReadOnlyList<Guid>> GetUserIdsInRoleAsync(string role, CancellationToken ct);

    /// <summary>
    /// The user id of an owner of the given studio: a user in the "owner" role who holds a
    /// "tenant_id" claim for it and is not locked out (an erased account can't read a message).
    /// When more than one qualifies, the lowest user id (ordinal) wins, so the answer is stable
    /// between calls. Null when none qualifies. Callers that know the studio's declared owner
    /// (Studio.OwnerEmail) should prefer that account and use this only as the fallback; see
    /// Application.Messaging.StudioOwnerResolver.
    /// </summary>
    Task<Guid?> GetStudioOwnerUserIdAsync(Guid studioId, CancellationToken ct);
}
