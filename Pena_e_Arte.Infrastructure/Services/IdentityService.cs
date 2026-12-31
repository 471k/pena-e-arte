using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using Pena_e_Arte.Application.Auth.Sessions;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Services;

namespace Pena_e_Arte.Infrastructure.Services;

public class IdentityService(
    UserManager<IdentityUser> userManager,
    IConfiguration configuration,
    IAppDbContext db,
    IRequestSessionContext requestSession,
    TimeProvider time,
    ILogger<IdentityService> logger,
    IJobScheduler jobs,
    ISessionRevocationStore revocations,
    ISignInPace signInPace,
    StandInPassword standInPassword,
    ITwoStepService twoStep,
    ITwoStepTickets tickets) : IIdentityService
{
    public async Task<(bool Success, Guid UserId, string[] Errors)> CreateUserAsync(
        string email, string password, string role, Guid? studioId, string? firstName = null)
    {
        IdentityUser user = new() { UserName = email, Email = email };
        IdentityResult result = await userManager.CreateAsync(user, password);

        if (!result.Succeeded)
            return (false, Guid.Empty, result.Errors.Select(e => e.Description).ToArray());

        await userManager.AddToRoleAsync(user, role);
        if (studioId is not null)
        {
            await userManager.AddClaimAsync(user, new Claim("tenant_id", studioId.Value.ToString()));
            await userManager.SetAuthenticationTokenAsync(user, "App", "ActiveTenantId", studioId.Value.ToString());
        }
        if (firstName is not null)
            await userManager.AddClaimAsync(user, new Claim(JwtRegisteredClaimNames.GivenName, firstName));

        return (true, Guid.Parse(user.Id), []);
    }

    /// <summary>
    /// The account with this email. The database's comparison also ignores accents, so what it finds can be another
    /// address (<see cref="EmailAddress.Same"/>). To ask whether an address is free, use FindByEmailAsync itself: one that
    /// only looks like an account's is not free either.
    /// </summary>
    private async Task<IdentityUser?> FindAccountAsync(string email)
    {
        IdentityUser? found = await userManager.FindByEmailAsync(email);
        return EmailAddress.Same(found?.Email, email) ? found : null;
    }

    public async Task<PasswordSignIn> LoginAsync(string email, string password)
    {
        SignInPaceAnswer pace = await StartPasswordTryAsync(email, default);
        IdentityUser? user = await FindAccountAsync(email);
        bool right = await IsAccountPasswordAsync(user, password);
        // The count goes on until the code was right too: otherwise a known password would start it again each time.
        if (!right || !user!.TwoFactorEnabled)
            await EndPasswordTryAsync(email, user, pace, right, default);
        if (!right) return new PasswordSignIn(false, null, null, "Invalid credentials.");

        if (user!.TwoFactorEnabled)
            return new PasswordSignIn(true, null, null, null, await AskForSecondStepAsync(user, FirstStep.Password));

        // PB3: a sign-in starts a session for this device and leaves the user's other devices signed in.
        (string accessToken, string refreshToken) = await StartSessionAndIssueTokensAsync(user, signIn: true);
        return new PasswordSignIn(true, accessToken, refreshToken, null);
    }

    // ── AUTH-SECOND-STEP ────────────────────────────────────────────────────────────────────────────────────────

    private Task<string> AskForSecondStepAsync(IdentityUser user, FirstStep firstStep) =>
        tickets.IssueAsync(new TwoStepTicket(Guid.Parse(user.Id), firstStep, requestSession.DeviceLabel, StampOf(user)), default);

    /// <summary>Changes with the password, the email and the second step itself. Identity's stamp never leaves the database.</summary>
    private static string StampOf(IdentityUser user) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"second-step:{user.SecurityStamp}")));

    public async Task<SecondStepSignIn> FinishSecondStepAsync(
        string ticket, string code, bool isRecoveryCode, CancellationToken ct)
    {
        TwoStepTicket? open = await tickets.ReadAsync(ticket, ct);
        // A ticket belongs to the device that did the first step.
        if (open is null || open.DeviceLabel != requestSession.DeviceLabel) return new SecondStepSignIn(SecondStepOutcome.Over);

        IdentityUser? user = await userManager.FindByIdAsync(open.UserId.ToString());
        if (user is not { TwoFactorEnabled: true } || StampOf(user) != open.Account || await userManager.IsLockedOutAsync(user))
        {
            await tickets.TakeAsync(ticket, ct);
            return new SecondStepSignIn(SecondStepOutcome.Over);
        }

        // Both counts come before the code is looked at, so tries sent together count as many.
        SignInPaceAnswer pace = await StartCodeTryAsync(open.UserId, ct);
        if (await tickets.CountTryAsync(ticket, ct) is not int triesLeft) return new SecondStepSignIn(SecondStepOutcome.Over);

        if (await twoStep.CheckAsync(open.UserId, code, isRecoveryCode, ct) == TwoStepCheck.Wrong)
        {
            if (pace.Wait > TimeSpan.Zero) LogWrongCodes(open.UserId, pace);
            // Counted for the account, so a new ticket after every few codes doesn't keep them out of the audit log. The
            // ticket's own count stands in while the pace can't be asked.
            if (pace.Tries > 0 ? pace.Tries % TwoStepRules.WrongCodesWorthARow == 0 : triesLeft == 0)
                await RecordWrongCodesAsync(user);
            if (triesLeft == 0)
            {
                await tickets.TakeAsync(ticket, ct);
                return new SecondStepSignIn(SecondStepOutcome.LastTryWrong, open.UserId);
            }
            if (pace.Wait > TimeSpan.Zero) throw new CodeTooSoonException(pace.Wait);
            return new SecondStepSignIn(SecondStepOutcome.WrongCode, open.UserId);
        }

        // True for one request only, also when two came with the same recovery code or the same app code.
        if (!await tickets.TakeAsync(ticket, ct)) return new SecondStepSignIn(SecondStepOutcome.Over);

        await signInPace.ClearAsync(TwoStepRules.PaceName(open.UserId), requestSession.IpPrefix, ct);
        await signInPace.ClearAsync(user.Email!, requestSession.IpPrefix, ct);
        (string accessToken, string refreshToken) = await StartSessionAndIssueTokensAsync(user, signIn: true, passedSecondStep: true);
        logger.LogInformation("User {UserId} signed in with a second step (first step: {FirstStep}, recovery code: {IsRecoveryCode})",
            open.UserId, open.FirstStep, isRecoveryCode);
        return new SecondStepSignIn(SecondStepOutcome.SignedIn, open.UserId, accessToken, refreshToken);
    }

    public async Task<bool> CheckOwnCodeAsync(Guid userId, string code, bool isRecoveryCode, CancellationToken ct)
    {
        SignInPaceAnswer pace = await StartCodeTryAsync(userId, ct);
        if (await twoStep.CheckAsync(userId, code, isRecoveryCode, ct) == TwoStepCheck.Right)
        {
            await signInPace.ClearAsync(TwoStepRules.PaceName(userId), requestSession.IpPrefix, ct);
            return true;
        }
        if (pace.Wait == TimeSpan.Zero) return false;
        LogWrongCodes(userId, pace);
        throw new CodeTooSoonException(pace.Wait);
    }

    /// <summary>Nobody is signed in here, so the account itself is the actor.</summary>
    private async Task RecordWrongCodesAsync(IdentityUser user)
    {
        Guid userId = Guid.Parse(user.Id);
        db.AuditLogEntries.Add(AuditLogEntry.Create(
            userId, (await userManager.GetRolesAsync(user)).FirstOrDefault() ?? "none",
            AuditActions.TwoStepWrongCodes, AuditTargetTypes.User, userId, studioId: null, "{}"));
        await db.SaveChangesAsync();
    }

    private async Task<SignInPaceAnswer> StartCodeTryAsync(Guid userId, CancellationToken ct)
    {
        SignInPaceAnswer pace = await signInPace.TryAsync(TwoStepRules.PaceName(userId), requestSession.IpPrefix, ct);
        return pace.Refused ? throw new CodeTooSoonException(pace.Wait) : pace;
    }

    private void LogWrongCodes(Guid userId, SignInPaceAnswer pace) =>
        logger.LogWarning("Wrong second-step code {Tries} times in a row for account {UserId} (counted per {Scope}); the next try waits {WaitSeconds} s",
            pace.Tries, userId, pace.Scope, (int)pace.Wait.TotalSeconds);

    public async Task<bool> CheckOwnPasswordAsync(Guid userId, string password, CancellationToken ct)
    {
        IdentityUser? user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null) return false;
        SignInPaceAnswer pace = await StartPasswordTryAsync(user.Email!, ct);
        bool right = await IsAccountPasswordAsync(user, password);
        await EndPasswordTryAsync(user.Email!, user, pace, right, ct);
        return right;
    }

    public async Task<bool> HasPasswordAsync(Guid userId, CancellationToken ct)
    {
        IdentityUser? user = await userManager.FindByIdAsync(userId.ToString());
        return user is not null && await userManager.HasPasswordAsync(user);
    }

    public async Task KeepOnlyThisDeviceAsync(Guid userId, CancellationToken ct)
    {
        if (requestSession.SessionId is not Guid sessionId || !await IsLiveSessionOfAsync(userId, sessionId, ct))
            throw new SessionEndedException();

        DateTime now = time.GetUtcNow().UtcDateTime;
        await db.UserSessions.Where(s => s.Id == sessionId && s.UserId == userId)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.PassedSecondStepAt, now), ct);
        int ended = await RevokeSessionsAsync(userId, exceptSessionId: sessionId);
        IdentityUser? user = await userManager.FindByIdAsync(userId.ToString());
        if (user is not null) await RemoveLegacyRefreshTokenAsync(user);
        logger.LogInformation("User {UserId} changed two-step sign-in; {SessionCount} other session(s) signed out", userId, ended);
    }

    public async Task<int> EndEverySessionAsync(Guid userId, CancellationToken ct)
    {
        int ended = await RevokeSessionsAsync(userId, exceptSessionId: null);
        IdentityUser? user = await userManager.FindByIdAsync(userId.ToString());
        if (user is not null) await RemoveLegacyRefreshTokenAsync(user);
        return ended;
    }

    /// <summary>
    /// Whether this is the account's password. The hasher runs exactly once in every case, also when there is no account,
    /// it has no password or it is closed, so the time an answer takes says nothing about which it was.
    /// </summary>
    private async Task<bool> IsAccountPasswordAsync(IdentityUser? user, string password)
    {
        string standIn = standInPassword.Hash(userManager.PasswordHasher);

        // A locked-out account (e.g. after account erasure) can never log in. CheckPasswordAsync
        // alone does NOT enforce lockout, so this check is required.
        if (user?.PasswordHash is not null && !await userManager.IsLockedOutAsync(user))
            return await userManager.CheckPasswordAsync(user, password);

        userManager.PasswordHasher.VerifyHashedPassword(user ?? new IdentityUser(), standIn, password);
        return false;
    }

    /// <summary>Counts a try at a password before it is looked at, and stops it while a wait is running.</summary>
    private async Task<SignInPaceAnswer> StartPasswordTryAsync(string email, CancellationToken ct)
    {
        SignInPaceAnswer pace = await signInPace.TryAsync(email, requestSession.IpPrefix, ct);
        return pace.Refused ? throw new SignInTooSoonException(pace.Wait) : pace;
    }

    /// <summary>A right password starts the count again. A wrong one that started a wait says how long it is.</summary>
    private async Task EndPasswordTryAsync(
        string email, IdentityUser? user, SignInPaceAnswer pace, bool right, CancellationToken ct)
    {
        if (right)
        {
            await signInPace.ClearAsync(email, requestSession.IpPrefix, ct);
            return;
        }

        if (pace.Wait == TimeSpan.Zero) return;
        if (pace.Wait >= SignInPaceRules.LoggedFrom)
            logger.LogWarning(
                "Wrong password {Tries} times in a row for account {UserId} (counted per {Scope}); the next try waits {WaitSeconds} s",
                pace.Tries, user?.Id ?? "none", pace.Scope, (int)pace.Wait.TotalSeconds);
        throw new SignInTooSoonException(pace.Wait);
    }

    /// <summary>The lockout end of a closed account: far in the future, but within MySQL's datetime range
    /// (DateTimeOffset.MaxValue can overflow it).</summary>
    private static readonly DateTimeOffset ClosedUntil = new(9999, 12, 31, 23, 59, 59, TimeSpan.Zero);

    public async Task DisableLoginAsync(Guid userId, CancellationToken ct)
    {
        IdentityUser? user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null) return;

        await userManager.SetLockoutEnabledAsync(user, true);
        await userManager.SetLockoutEndDateAsync(user, ClosedUntil);
        // End every session (and the old single token) so no device can renew past the lockout.
        await RevokeSessionsAsync(userId, exceptSessionId: null);
        await RemoveLegacyRefreshTokenAsync(user);
    }

    public async Task EnableLoginAsync(Guid userId, CancellationToken ct)
    {
        IdentityUser? user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null) return;

        // Clears the lockout end date DisableLoginAsync set. Lockout *capability* stays enabled
        // for future use — only the current lockout is lifted, not the account's ability to be
        // locked out again later.
        await userManager.SetLockoutEndDateAsync(user, null);
    }

    public async Task<IReadOnlyList<Guid>> GetOpenAccountIdsAsync(CancellationToken ct)
    {
        List<string> ids = await userManager.Users.AsNoTracking()
            .Where(u => u.Email != null && u.Email != "" && (u.LockoutEnd == null || u.LockoutEnd < ClosedUntil))
            .Select(u => u.Id)
            .ToListAsync(ct);
        return ids.ConvertAll(Guid.Parse);
    }

    public async Task DeleteUserAsync(Guid userId, CancellationToken ct)
    {
        IdentityUser? user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null) return;
        List<Guid> sessionIds = await db.UserSessions.Where(s => s.UserId == userId).Select(s => s.Id).ToListAsync(ct);
        await db.UserSessions.Where(s => s.UserId == userId).ExecuteDeleteAsync(ct);
        await db.PolicyNoticeReceipts.Where(r => r.UserId == userId).ExecuteDeleteAsync(ct);
        await db.TwoStepRecoveryCodes.Where(c => c.UserId == userId).ExecuteDeleteAsync(ct);
        await db.TwoStepSignIns.Where(t => t.UserId == userId).ExecuteDeleteAsync(ct);
        await revocations.RevokeAsync(sessionIds, ct); // SESS2: their access tokens stop at once

        // The account may have been read a while ago: a person's files go before their login. If it changed since (they
        // confirmed their email, say), the delete would be refused, and the next save in this request with it.
        if (db is DbContext context && context.Entry(user) is { State: not EntityState.Detached } account)
        {
            await account.ReloadAsync(ct);
            if (account.State == EntityState.Detached) return; // gone in the meantime
        }
        await userManager.DeleteAsync(user);
    }

    public async Task<(bool Success, string? Token, string? Error)> GeneratePasswordResetTokenAsync(string email)
    {
        IdentityUser? user = await FindAccountAsync(email);
        if (user is null)
            return (true, null, null); // don't reveal user existence

        string token = await userManager.GeneratePasswordResetTokenAsync(user);
        return (true, token, null);
    }

    public async Task<(bool Success, string[] Errors, bool TokenInvalid, Guid? UserId)> ResetPasswordAsync(
        string email, string token, string newPassword)
    {
        IdentityUser? user = await FindAccountAsync(email);
        if (user is null)
            return (false, ["Invalid reset request."], true, null);

        // The token came by email, so whoever uses it reads that address. Set before the call, so the new password and the
        // confirmation are saved by one statement; put back when the call refuses, which saves nothing.
        bool wasConfirmed = user.EmailConfirmed;
        user.EmailConfirmed = true;
        IdentityResult result = await userManager.ResetPasswordAsync(user, token, newPassword);
        if (!result.Succeeded) user.EmailConfirmed = wasConfirmed;
        if (result.Succeeded)
        {
            // PB3: a reset password means "someone else may have had my account": every device signs in again.
            Guid userId = Guid.Parse(user.Id);
            await RevokeSessionsAsync(userId, exceptSessionId: null);
            await RemoveLegacyRefreshTokenAsync(user);
            await signInPace.ClearAsync(email, requestSession.IpPrefix, default);
            return (true, [], false, userId);
        }

        bool tokenInvalid = result.Errors.Any(e => e.Code == "InvalidToken");
        return (false, result.Errors.Select(e => e.Description).ToArray(), tokenInvalid, null);
    }

    // ── PB3: one session per signed-in device ────────────────────────────────────────────────────────────────────────
    //
    // A refresh token is "{sessionId}.{random}". The server keeps a hash of the random part on the session row and
    // replaces it on every renewal. A session unused for Jwt:RefreshTokenExpiryDays (default 30) is refused; each
    // renewal starts a new period, so only that long without opening the app signs a device out.

    /// <summary>
    /// How long the token a session had before its last renewal is still recognised as "the other tab". Two tabs of
    /// one browser share a session; when both renew at once, one wins and the other presents the token that was
    /// valid a moment ago. Inside this window that is refused without ending the session (the tab then takes the
    /// winner's token from storage); after it, an old token is a sign the token was copied, and the session ends.
    /// </summary>
    public static readonly TimeSpan RotationGrace = TimeSpan.FromSeconds(60);

    private static readonly (bool, string?, string?, string?) InvalidRefreshToken = (false, null, null, "Invalid refresh token.");

    private int RefreshTokenExpiryDays => configuration.GetValue<int?>("Jwt:RefreshTokenExpiryDays") ?? 30;

    /// <param name="signIn">True only for a real sign-in (password, Google/Apple). A renewal of the old single token
    /// and a studio switch also start a session, but nobody signed in: they never send the new sign-in email (SIG1).</param>
    /// <param name="passedSecondStep">True only from <see cref="FinishSecondStepAsync"/>, and when this device's own session
    /// passed it and has to be replaced (<see cref="IssueTokensForTenantAsync"/>).</param>
    private async Task<(string AccessToken, string RefreshToken)> StartSessionAndIssueTokensAsync(
        IdentityUser user, Guid? activeStudioId = null, bool signIn = false, bool passedSecondStep = false)
    {
        DateTime now = time.GetUtcNow().UtcDateTime;
        string randomPart = RefreshTokens.NewRandomPart();
        UserSession session = new()
        {
            UserId = Guid.Parse(user.Id),
            TokenHash = RefreshTokens.Hash(randomPart),
            CreatedAt = now,
            LastUsedAt = now,
            ExpiresAt = now.AddDays(RefreshTokenExpiryDays),
            DeviceLabel = requestSession.DeviceLabel,
            IpPrefix = requestSession.IpPrefix,
            PassedSecondStepAt = passedSecondStep ? now : null,
        };
        db.UserSessions.Add(session);
        await db.SaveChangesAsync();

        IList<string> roles = await userManager.GetRolesAsync(user);
        if (signIn && NewSignInEmail.RoleGetsEmail(roles))
            QueueNewSignInEmail(session);

        return (await AccessTokenAsync(user, session, activeStudioId, roles), RefreshTokens.Format(session.Id, randomPart));
    }

    /// <summary>
    /// SIG1: queues the new sign-in email for an owner or platform admin. Queued after the session row is saved, so the
    /// job can read it; whether the device is new is the job's decision. Never fails the sign-in: a queueing failure
    /// is logged with ids only and the sign-in goes on.
    /// </summary>
    private void QueueNewSignInEmail(UserSession session)
    {
        try
        {
            jobs.EnqueueNewSignInEmail(session.Id);
        }
        catch (Exception ex)
        {
            logger.LogWarning("New sign-in email for session {SessionId} of user {UserId} could not be queued ({ErrorType})",
                session.Id, session.UserId, ex.GetType().Name);
        }
    }

    /// <summary>RFC 8176: this session was started with more than one kind of proof.</summary>
    private static Claim PassedSecondStepClaim() => new(JwtRegisteredClaimNames.Amr, TwoStepRules.PassedClaimValue);

    private async Task<string> AccessTokenAsync(
        IdentityUser user, UserSession session, Guid? activeStudioId = null, IList<string>? knownRoles = null)
    {
        IList<string> roles = knownRoles ?? await userManager.GetRolesAsync(user);
        IList<Claim> userClaims = await userManager.GetClaimsAsync(user);
        Guid? activeTenantId = activeStudioId ?? await ReadActiveTenantIdAsync(user);
        IReadOnlyList<Claim>? extraClaims = session.PassedSecondStepAt is null ? null : [PassedSecondStepClaim()];
        return GenerateJwt(user, roles, userClaims, activeTenantId, extraClaims, sessionId: session.Id);
    }

    public async Task<(bool Success, string? AccessToken, string? RefreshToken, string? Error)> RefreshTokenAsync(
        string refreshToken)
    {
        if (!RefreshTokens.TryParse(refreshToken, out Guid id, out string? randomPart))
            return InvalidRefreshToken;

        DateTime now = time.GetUtcNow().UtcDateTime;
        UserSession? session = await db.UserSessions.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id);
        if (session is null)
            return await RefreshLegacyTokenAsync(id, refreshToken);
        if (!session.IsLive(now))
            return InvalidRefreshToken;

        if (!RefreshTokens.Matches(session.TokenHash, randomPart))
        {
            bool otherTabJustRenewed = session.RotatedAt is DateTime rotatedAt
                && now - rotatedAt <= RotationGrace
                && RefreshTokens.Matches(session.PreviousTokenHash, randomPart);
            if (!otherTabJustRenewed)
            {
                // A token that is not this session's current one: it was replaced earlier, so two holders exist.
                // End the session; whoever is legitimate signs in again. Ids only, never the token or an address.
                await db.UserSessions.Where(s => s.Id == session.Id && s.RevokedAt == null)
                    .ExecuteUpdateAsync(set => set.SetProperty(s => s.RevokedAt, now));
                await revocations.RevokeAsync([session.Id], default);
                logger.LogWarning(
                    "Refresh token reuse: session {SessionId} of user {UserId} was ended", session.Id, session.UserId);
            }

            return InvalidRefreshToken;
        }

        IdentityUser? user = await userManager.FindByIdAsync(session.UserId.ToString());
        if (user is null || await userManager.IsLockedOutAsync(user))
        {
            await db.UserSessions.Where(s => s.Id == session.Id && s.RevokedAt == null)
                .ExecuteUpdateAsync(set => set.SetProperty(s => s.RevokedAt, now));
            await revocations.RevokeAsync([session.Id], default);
            return InvalidRefreshToken;
        }

        string? newRandomPart = await RotateAsync(session, now, default);
        if (newRandomPart is null)
            return InvalidRefreshToken;

        return (true, await AccessTokenAsync(user, session), RefreshTokens.Format(session.Id, newRandomPart), null);
    }

    /// <summary>
    /// Gives the session a new token, in one statement that only succeeds for the token it was read with: of two
    /// requests carrying the same valid token exactly one renews, and the other (null here) is told to use the
    /// winner's. The replaced hash is written from the value that was read, not from the column, so what is kept
    /// as "the token from a moment ago" never depends on the order a database applies assignments in.
    /// </summary>
    private async Task<string?> RotateAsync(UserSession session, DateTime now, CancellationToken ct)
    {
        string newRandomPart = RefreshTokens.NewRandomPart();
        string newHash = RefreshTokens.Hash(newRandomPart);
        string replacedHash = session.TokenHash;
        DateTime expiresAt = now.AddDays(RefreshTokenExpiryDays);
        string deviceLabel = requestSession.DeviceLabel;
        string? ipPrefix = requestSession.IpPrefix;
        int renewed = await db.UserSessions
            .Where(s => s.Id == session.Id && s.TokenHash == replacedHash && s.RevokedAt == null)
            .ExecuteUpdateAsync(set => set
                .SetProperty(s => s.PreviousTokenHash, replacedHash)
                .SetProperty(s => s.RotatedAt, now)
                .SetProperty(s => s.TokenHash, newHash)
                .SetProperty(s => s.LastUsedAt, now)
                .SetProperty(s => s.ExpiresAt, expiresAt)
                .SetProperty(s => s.DeviceLabel, deviceLabel)
                .SetProperty(s => s.IpPrefix, ipPrefix), ct);
        return renewed == 1 ? newRandomPart : null;
    }

    // ── The token from before sessions: "{userId}.{random}", one per user, stored in clear ──────────────────────────
    //
    // Accepted once, so the deploy signs nobody out: a matching old token becomes a session and is deleted.

    private const string LegacyRefreshTokenName = "RefreshToken";
    private const string LegacyRefreshTokenIssuedAtName = "RefreshTokenIssuedAt";

    private async Task<(bool Success, string? AccessToken, string? RefreshToken, string? Error)> RefreshLegacyTokenAsync(
        Guid userId, string refreshToken)
    {
        IdentityUser? user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null) return InvalidRefreshToken;

        string? stored = await userManager.GetAuthenticationTokenAsync(user, "App", LegacyRefreshTokenName);
        if (!RefreshTokens.SameToken(stored, refreshToken)) return InvalidRefreshToken;

        bool expired = await LegacyRefreshTokenExpiredAsync(user);
        // Used or expired, it is gone either way: it works once.
        await RemoveLegacyRefreshTokenAsync(user);
        if (expired || await userManager.IsLockedOutAsync(user)) return InvalidRefreshToken;
        // It says nothing about a second step, so where that is required the person signs in again.
        if (twoStep.IsRequiredFor("admin") && await userManager.IsInRoleAsync(user, "admin")) return InvalidRefreshToken;

        (string accessToken, string newRefreshToken) = await StartSessionAndIssueTokensAsync(user);
        return (true, accessToken, newRefreshToken, null);
    }

    private async Task<bool> LegacyRefreshTokenExpiredAsync(IdentityUser user)
    {
        string? issuedAtRaw = await userManager.GetAuthenticationTokenAsync(user, "App", LegacyRefreshTokenIssuedAtName);
        // The oldest tokens have no issue time recorded: accepted, as they were before.
        if (!long.TryParse(issuedAtRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out long issuedAt))
            return false;

        return DateTimeOffset.FromUnixTimeSeconds(issuedAt).AddDays(RefreshTokenExpiryDays) < time.GetUtcNow();
    }

    private async Task RemoveLegacyRefreshTokenAsync(IdentityUser user)
    {
        await userManager.RemoveAuthenticationTokenAsync(user, "App", LegacyRefreshTokenName);
        await userManager.RemoveAuthenticationTokenAsync(user, "App", LegacyRefreshTokenIssuedAtName);
    }

    private async Task<bool> IsLiveSessionOfAsync(Guid userId, Guid? sessionId, CancellationToken ct)
    {
        if (sessionId is not Guid id) return false;
        DateTime now = time.GetUtcNow().UtcDateTime;
        return await db.UserSessions.AnyAsync(
            s => s.Id == id && s.UserId == userId && s.RevokedAt == null && s.ExpiresAt > now, ct);
    }

    public async Task<SessionRevokeOutcome> RevokeSessionAsync(
        Guid userId, Guid? callerSessionId, Guid sessionId, CancellationToken ct)
    {
        if (!await IsLiveSessionOfAsync(userId, callerSessionId, ct))
            return SessionRevokeOutcome.CallerSessionEnded;

        DateTime now = time.GetUtcNow().UtcDateTime;
        int ended = await db.UserSessions
            .Where(s => s.Id == sessionId && s.UserId == userId && s.RevokedAt == null && s.ExpiresAt > now)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.RevokedAt, now), ct);
        if (ended == 0) return SessionRevokeOutcome.NotFound;
        await revocations.RevokeAsync([sessionId], ct); // SESS2: that device's access token stops at once

        logger.LogInformation("User {UserId} signed out session {SessionId}", userId, sessionId);
        return SessionRevokeOutcome.Done;
    }

    public async Task<(SessionRevokeOutcome Outcome, int Ended)> RevokeOtherSessionsAsync(
        Guid userId, Guid? callerSessionId, CancellationToken ct)
    {
        if (!await IsLiveSessionOfAsync(userId, callerSessionId, ct))
            return (SessionRevokeOutcome.CallerSessionEnded, 0);

        int ended = await RevokeSessionsAsync(userId, exceptSessionId: callerSessionId);
        // A device that signed in before sessions existed holds the old single token: it is "another device" too.
        IdentityUser? user = await userManager.FindByIdAsync(userId.ToString());
        if (user is not null) await RemoveLegacyRefreshTokenAsync(user);

        logger.LogInformation("User {UserId} signed out {SessionCount} other session(s)", userId, ended);
        return (SessionRevokeOutcome.Done, ended);
    }

    public async Task<bool> IsCallerSessionEndedAsync(Guid userId, CancellationToken ct)
    {
        // A token with no session claim (from before sessions, or an impersonation token) keeps working until it
        // expires, as it did before SESS1; only a named session that is no longer live is refused.
        if (requestSession.SessionId is not Guid sessionId) return false;
        if (await IsLiveSessionOfAsync(userId, sessionId, ct)) return false;

        // Ids only.
        logger.LogInformation(
            "New tokens refused: session {SessionId} of user {UserId} has ended", sessionId, userId);
        return true;
    }

    public async Task SignOutAsync(Guid userId, Guid sessionId, CancellationToken ct)
    {
        DateTime now = time.GetUtcNow().UtcDateTime;
        int ended = await db.UserSessions
            .Where(s => s.Id == sessionId && s.UserId == userId && s.RevokedAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.RevokedAt, now), ct);
        // SESS2: this device's access token stops working at once, not at its expiry.
        if (ended > 0)
            await revocations.RevokeAsync([sessionId], ct);
    }

    /// <summary>Ends every live session of the user (but one) and, SESS2, records them in the revocation store so their
    /// access tokens stop at once. The ids are read first: a session started in between is ended in the database too
    /// (its token, issued that moment, then works until it expires).</summary>
    private async Task<int> RevokeSessionsAsync(Guid userId, Guid? exceptSessionId)
    {
        DateTime now = time.GetUtcNow().UtcDateTime;
        List<Guid> sessionIds = await db.UserSessions
            .Where(s => s.UserId == userId && s.RevokedAt == null && (exceptSessionId == null || s.Id != exceptSessionId))
            .Select(s => s.Id)
            .ToListAsync();
        int ended = await db.UserSessions
            .Where(s => s.UserId == userId && s.RevokedAt == null && (exceptSessionId == null || s.Id != exceptSessionId))
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.RevokedAt, now));
        await revocations.RevokeAsync(sessionIds, default);
        return ended;
    }

    public async Task<(bool Success, string[] Errors)> ChangePasswordAsync(
        Guid userId, string currentPassword, string newPassword, CancellationToken ct)
    {
        IdentityUser? user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null) return (false, ["User not found."]);

        SignInPaceAnswer pace = await StartPasswordTryAsync(user.Email!, ct);
        IdentityResult result = await userManager.ChangePasswordAsync(user, currentPassword, newPassword);
        bool right = !result.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.PasswordMismatch));
        await EndPasswordTryAsync(user.Email!, user, pace, right, ct);
        if (!result.Succeeded)
            return (false, result.Errors.Select(e => e.Description).ToArray());

        // PB3: the device the password was changed on stays signed in; every other device signs in again.
        await RevokeSessionsAsync(userId, exceptSessionId: requestSession.SessionId);
        await RemoveLegacyRefreshTokenAsync(user);
        return (true, []);
    }

    public async Task<string> GenerateEmailConfirmationTokenAsync(Guid userId)
    {
        IdentityUser? user = await userManager.FindByIdAsync(userId.ToString())
            ?? throw new InvalidOperationException($"User {userId} not found.");
        return await userManager.GenerateEmailConfirmationTokenAsync(user);
    }

    public async Task<(bool Success, string[] Errors)> ConfirmEmailAsync(
        Guid userId, string token, CancellationToken ct)
    {
        IdentityUser? user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null) return (false, ["Invalid confirmation request."]);
        if (user.EmailConfirmed) return (true, []);

        IdentityResult result = await userManager.ConfirmEmailAsync(user, token);
        return result.Succeeded
            ? (true, [])
            : (false, result.Errors.Select(e => e.Description).ToArray());
    }

    public async Task<bool> IsEmailConfirmedAsync(Guid userId, CancellationToken ct)
    {
        IdentityUser? user = await userManager.FindByIdAsync(userId.ToString());
        return user?.EmailConfirmed ?? false;
    }

    public async Task<string?> GetUserEmailAsync(Guid userId, CancellationToken ct)
    {
        IdentityUser? user = await userManager.FindByIdAsync(userId.ToString());
        return user?.Email;
    }

    public async Task<Guid?> GetUserIdByEmailAsync(string email, CancellationToken ct)
    {
        IdentityUser? user = await FindAccountAsync(email);
        if (user is null) return null;
        return Guid.TryParse(user.Id, out Guid id) ? id : null;
    }

    public async Task<IReadOnlyList<string>> GetUserRolesAsync(Guid userId, CancellationToken ct)
    {
        IdentityUser? user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null) return [];
        // GetRolesAsync returns IList<string>, which does not implicitly convert to
        // IReadOnlyList<string> despite List<T> satisfying both at runtime.
        IList<string> roles = await userManager.GetRolesAsync(user);
        return roles.ToList();
    }

    public async Task<string?> GetUserDisplayNameAsync(string email, CancellationToken ct)
    {
        IdentityUser? user = await FindAccountAsync(email);
        if (user is null) return null;

        IList<Claim> claims = await userManager.GetClaimsAsync(user);
        return claims.FirstOrDefault(c => c.Type == JwtRegisteredClaimNames.GivenName)?.Value;
    }

    public async Task<IReadOnlyDictionary<Guid, string?>> GetAccountGivenNamesAsync(
        IReadOnlyCollection<Guid> userIds, CancellationToken ct)
    {
        Dictionary<Guid, string?> names = [];
        if (userIds.Count == 0) return names;

        List<string> ids = userIds.Select(id => id.ToString()).Distinct().ToList();
        List<IdentityUser> users = await userManager.Users.Where(u => ids.Contains(u.Id)).ToListAsync(ct);
        foreach (IdentityUser user in users)
        {
            IList<Claim> claims = await userManager.GetClaimsAsync(user);
            names[Guid.Parse(user.Id)] = claims.FirstOrDefault(c => c.Type == JwtRegisteredClaimNames.GivenName)?.Value;
        }
        return names;
    }

    public async Task SetUserGivenNameAsync(Guid userId, string givenName, CancellationToken ct)
    {
        IdentityUser? user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null) return;

        IList<Claim> claims = await userManager.GetClaimsAsync(user);
        Claim? existing = claims.FirstOrDefault(c => c.Type == JwtRegisteredClaimNames.GivenName);
        Claim updated = new(JwtRegisteredClaimNames.GivenName, givenName);

        if (existing is null)
            await userManager.AddClaimAsync(user, updated);
        else if (existing.Value != givenName)
            await userManager.ReplaceClaimAsync(user, existing, updated);
    }

    public async Task<VerifiedEmailSignIn> LoginWithVerifiedEmailAsync(string email)
    {
        IdentityUser? user = await FindAccountAsync(email);

        if (user is null)
            return VerifiedEmailSignIn.Refused("No account found with this email. Please register first.");

        // A locked-out account (e.g. after erasure) can't log in via OAuth either.
        if (await userManager.IsLockedOutAsync(user))
            return VerifiedEmailSignIn.Refused("No account found with this email. Please register first.");

        bool confirmedNow = !user.EmailConfirmed;
        bool passwordRemoved = confirmedNow && await ConfirmByProviderAsync(user);
        if (user.TwoFactorEnabled)
            return new VerifiedEmailSignIn(true, null, null, null, Guid.Parse(user.Id), confirmedNow, passwordRemoved,
                await AskForSecondStepAsync(user, FirstStep.Provider));
        await signInPace.ClearAsync(email, requestSession.IpPrefix, default);

        (string accessToken, string refreshToken) = await StartSessionAndIssueTokensAsync(user, signIn: true);
        return new VerifiedEmailSignIn(
            true, accessToken, refreshToken, null, Guid.Parse(user.Id), confirmedNow, passwordRemoved);
    }

    /// <summary>
    /// The first proof that this address belongs to the person signing in: what was set up before it goes. Removing the
    /// password renews the security stamp, as the explicit renewal does for an account without one, and with that older
    /// reset, confirmation and change-email links stop working. The email is confirmed last, so a sign-in that fails
    /// halfway is done again in full by the next one. Returns whether there was a password.
    /// </summary>
    private async Task<bool> ConfirmByProviderAsync(IdentityUser user)
    {
        bool hadPassword = await userManager.HasPasswordAsync(user);
        EnsureSaved(
            hadPassword ? await userManager.RemovePasswordAsync(user) : await userManager.UpdateSecurityStampAsync(user), user);
        int ended = await RevokeSessionsAsync(Guid.Parse(user.Id), exceptSessionId: null);
        await RemoveLegacyRefreshTokenAsync(user);

        user.EmailConfirmed = true;
        EnsureSaved(await userManager.UpdateAsync(user), user);
        logger.LogInformation(
            "User {UserId} confirmed the email by a provider's sign-in (sessions ended: {SessionCount})", user.Id, ended);
        return hadPassword;
    }

    /// <summary>Stops when Identity didn't save the account, for steps nothing may follow. The usual reason is another
    /// request that changed the same account at that moment, so trying again helps. Error codes only in the log.</summary>
    private void EnsureSaved(IdentityResult result, IdentityUser user)
    {
        if (result.Succeeded) return;
        logger.LogWarning("Account {UserId} could not be saved ({ErrorCodes})",
            user.Id, string.Join(", ", result.Errors.Select(e => e.Code)));
        throw new ConflictException("Your account was changed at the same moment. Try again.");
    }

    public async Task<(bool Success, Guid UserId, string[] Errors)> CreateOAuthUserAsync(
        string email, string role, Guid? studioId, string? firstName)
    {
        // Create the Identity user with no password — they will always sign in via OAuth.
        IdentityUser user = new() { UserName = email, Email = email, EmailConfirmed = true };
        IdentityResult result = await userManager.CreateAsync(user);

        if (!result.Succeeded)
            return (false, Guid.Empty, result.Errors.Select(e => e.Description).ToArray());

        await userManager.AddToRoleAsync(user, role);
        if (studioId is not null)
        {
            await userManager.AddClaimAsync(user, new Claim("tenant_id", studioId.Value.ToString()));
            await userManager.SetAuthenticationTokenAsync(user, "App", "ActiveTenantId", studioId.Value.ToString());
        }
        if (firstName is not null)
            await userManager.AddClaimAsync(user, new Claim(JwtRegisteredClaimNames.GivenName, firstName));

        return (true, Guid.Parse(user.Id), []);
    }

    public async Task<IReadOnlyList<Guid>> GetTenantIdsAsync(Guid userId, CancellationToken ct)
    {
        IdentityUser? user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null) return [];

        IList<Claim> claims = await userManager.GetClaimsAsync(user);
        return claims.Where(c => c.Type == "tenant_id")
                     .Select(c => Guid.Parse(c.Value))
                     .Distinct()
                     .ToList();
    }

    public async Task<Guid?> GetActiveTenantIdAsync(Guid userId, CancellationToken ct)
    {
        IdentityUser? user = await userManager.FindByIdAsync(userId.ToString());
        return user is null ? null : await ReadActiveTenantIdAsync(user);
    }

    public async Task EnsureTenantClaimAsync(Guid userId, Guid studioId, CancellationToken ct)
    {
        IdentityUser user = await userManager.FindByIdAsync(userId.ToString())
            ?? throw new InvalidOperationException($"User {userId} not found.");

        IList<Claim> claims = await userManager.GetClaimsAsync(user);
        bool alreadyMember = claims.Any(c => c.Type == "tenant_id" && c.Value == studioId.ToString());
        if (!alreadyMember)
            await userManager.AddClaimAsync(user, new Claim("tenant_id", studioId.ToString()));
    }

    public async Task<(bool Success, string? AccessToken, string? RefreshToken, string? Error)> IssueTokensForTenantAsync(
        Guid userId, Guid activeStudioId, CancellationToken ct)
    {
        IdentityUser? user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null) return (false, null, null, "User not found.");

        // SESS1: a device that signed out still holds a valid access token for a few minutes. It gets nothing here:
        // refused before anything is written (before, it was handed a brand-new session).
        if (await IsCallerSessionEndedAsync(userId, ct)) throw new SessionEndedException();

        await userManager.SetAuthenticationTokenAsync(user, "App", "ActiveTenantId", activeStudioId.ToString());

        // PB3: the device that switched keeps its session and gets a renewed token for it. A request whose access
        // token names no session (issued before sessions existed) starts one.
        bool passedSecondStep = false;
        if (requestSession.SessionId is Guid sessionId)
        {
            DateTime now = time.GetUtcNow().UtcDateTime;
            UserSession? session = await db.UserSessions.AsNoTracking()
                .FirstOrDefaultAsync(s => s.Id == sessionId && s.UserId == userId, ct);
            string? newRandomPart = session is not null && session.IsLive(now) ? await RotateAsync(session, now, ct) : null;
            if (newRandomPart is not null)
                return (true, await AccessTokenAsync(user, session!, activeStudioId), RefreshTokens.Format(sessionId, newRandomPart), null);

            // The renewal lost: either another tab renewed the same session at that instant (it is still live, and
            // this device gets a session of its own, as before), or the session ended in between (refused).
            if (await IsCallerSessionEndedAsync(userId, ct)) throw new SessionEndedException();
            passedSecondStep = session?.PassedSecondStepAt is not null;
        }

        (string accessToken, string newRefreshToken) = await StartSessionAndIssueTokensAsync(user, activeStudioId, passedSecondStep: passedSecondStep);
        return (true, accessToken, newRefreshToken, null);
    }

    public async Task RemoveTenantClaimAsync(Guid userId, Guid studioId, CancellationToken ct)
    {
        IdentityUser user = await userManager.FindByIdAsync(userId.ToString())
            ?? throw new InvalidOperationException($"User {userId} not found.");

        IList<Claim> claims = await userManager.GetClaimsAsync(user);
        Claim? tenantClaim = claims.FirstOrDefault(c => c.Type == "tenant_id" && c.Value == studioId.ToString());
        if (tenantClaim is not null)
            await userManager.RemoveClaimAsync(user, tenantClaim);

        Guid? activeTenantId = await ReadActiveTenantIdAsync(user);
        if (activeTenantId == studioId)
            await userManager.RemoveAuthenticationTokenAsync(user, "App", "ActiveTenantId");
    }

    public async Task<(bool Success, string? Token, string[] Errors, bool EmailTaken)> GenerateChangeEmailTokenAsync(
        Guid userId, string currentPassword, string newEmail, CancellationToken ct)
    {
        IdentityUser? user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null) return (false, null, ["User not found."], false);

        SignInPaceAnswer pace = await StartPasswordTryAsync(user.Email!, ct);
        bool passwordValid = await userManager.CheckPasswordAsync(user, currentPassword);
        await EndPasswordTryAsync(user.Email!, user, pace, passwordValid, ct);
        if (!passwordValid) return (false, null, ["Incorrect password."], false);

        if (string.Equals(user.Email, newEmail, StringComparison.OrdinalIgnoreCase))
            return (false, null, ["New email must be different from your current email."], false);

        IdentityUser? existing = await userManager.FindByEmailAsync(newEmail);
        if (existing is not null) return (false, null, ["That email is already in use."], true);

        string token = await userManager.GenerateChangeEmailTokenAsync(user, newEmail);
        return (true, token, [], false);
    }

    public async Task<(bool Success, string[] Errors, bool TokenInvalid, bool EmailTaken)> ConfirmChangeEmailAsync(
        Guid userId, string newEmail, string token, CancellationToken ct)
    {
        IdentityUser? user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null) return (false, ["Invalid confirmation request."], true, false);

        // Re-checked here (not just at request time) to close the race where someone else
        // claims the address between the request and this confirmation.
        IdentityUser? existing = await userManager.FindByEmailAsync(newEmail);
        if (existing is not null && existing.Id != user.Id)
            return (false, ["That email is already in use."], false, true);

        IdentityResult result = await userManager.ChangeEmailAsync(user, newEmail, token);
        if (!result.Succeeded)
        {
            bool tokenInvalid = result.Errors.Any(e => e.Code == "InvalidToken");
            return (false, result.Errors.Select(e => e.Description).ToArray(), tokenInvalid, false);
        }

        await userManager.SetUserNameAsync(user, newEmail);

        return (true, [], false, false);
    }

    public async Task SwapRoleAsync(Guid userId, string oldRole, string newRole, CancellationToken ct)
    {
        IdentityUser user = await userManager.FindByIdAsync(userId.ToString())
            ?? throw new InvalidOperationException($"User {userId} not found.");

        if (await userManager.IsInRoleAsync(user, oldRole))
            await userManager.RemoveFromRoleAsync(user, oldRole);

        if (!await userManager.IsInRoleAsync(user, newRole))
            await userManager.AddToRoleAsync(user, newRole);
    }

    private async Task<Guid?> ReadActiveTenantIdAsync(IdentityUser user)
    {
        string? stored = await userManager.GetAuthenticationTokenAsync(user, "App", "ActiveTenantId");
        return Guid.TryParse(stored, out Guid id) ? id : null;
    }

    public async Task<(bool Success, string? AccessToken, string? Error)> IssueImpersonationTokenAsync(
        Guid adminUserId, Guid targetStudioId, Guid sessionId, DateTime expiresAt)
    {
        IdentityUser? user = await userManager.FindByIdAsync(adminUserId.ToString());
        if (user is null) return (false, null, "Admin account not found.");

        IList<string> roles = await userManager.GetRolesAsync(user);
        IList<Claim> userClaims = await userManager.GetClaimsAsync(user);

        // Role stays "admin" — see AuthorizationExtensions.cs / IIdentityService's doc
        // comment on this method for why that's deliberate and sufficient.
        // The admin's own session passed the second step or it didn't: the support view says the same (AUTH-SECOND-STEP).
        bool passedSecondStep = requestSession.SessionId is Guid ownSession && await db.UserSessions.AsNoTracking()
            .AnyAsync(s => s.Id == ownSession && s.UserId == adminUserId && s.PassedSecondStepAt != null);
        List<Claim> extraClaims = [new Claim("imp", sessionId.ToString())];
        if (passedSecondStep) extraClaims.Add(PassedSecondStepClaim());
        string accessToken = GenerateJwt(
            user, roles, userClaims, targetStudioId,
            extraClaims: extraClaims,
            expiresAtOverride: expiresAt);

        return (true, accessToken, null);
    }

    public async Task<IReadOnlyList<string>> GetEmailsInRoleAsync(string role, CancellationToken ct)
    {
        IList<IdentityUser> users = await userManager.GetUsersInRoleAsync(role);
        return users
            .Select(u => u.Email)
            .Where(e => !string.IsNullOrWhiteSpace(e))
            .Select(e => e!)
            .ToList();
    }

    public async Task<IReadOnlyList<Guid>> GetUserIdsInRoleAsync(string role, CancellationToken ct)
    {
        IList<IdentityUser> users = await userManager.GetUsersInRoleAsync(role);
        return users.Select(u => Guid.Parse(u.Id)).ToList();
    }

    public async Task<Guid?> GetStudioOwnerUserIdAsync(Guid studioId, CancellationToken ct)
    {
        IList<IdentityUser> members = await userManager.GetUsersForClaimAsync(
            new Claim("tenant_id", studioId.ToString()));

        List<Guid> owners = [];
        foreach (IdentityUser user in members.OrderBy(u => u.Id, StringComparer.Ordinal))
        {
            if (!Guid.TryParse(user.Id, out Guid id)) continue;
            if (!await userManager.IsInRoleAsync(user, "owner")) continue;
            if (await userManager.IsLockedOutAsync(user)) continue;
            owners.Add(id);
        }

        return owners.Count > 0 ? owners[0] : null;
    }

    private string GenerateJwt(
        IdentityUser user, IList<string> roles, IList<Claim> userClaims, Guid? activeStudioId = null,
        IReadOnlyList<Claim>? extraClaims = null, DateTime? expiresAtOverride = null, Guid? sessionId = null)
    {
        string secretKey = configuration["Jwt:SecretKey"]!;
        string issuer = configuration["Jwt:Issuer"]!;
        string audience = configuration["Jwt:Audience"]!;
        int expiryMins = configuration.GetValue<int>("Jwt:AccessTokenExpiryMinutes");

        SymmetricSecurityKey key = new(Encoding.UTF8.GetBytes(secretKey));
        SigningCredentials creds = new(key, SecurityAlgorithms.HmacSha256);

        List<Claim> tokenClaims =
        [
            new(JwtRegisteredClaimNames.Sub,   user.Id),
            new(JwtRegisteredClaimNames.Email, user.Email!),
            new(JwtRegisteredClaimNames.Jti,   Guid.NewGuid().ToString()),
            new("email_verified", user.EmailConfirmed ? "true" : "false"),
        ];

        tokenClaims.AddRange(roles.Select(r => new Claim(ClaimTypes.Role, r)));
        tokenClaims.AddRange(userClaims.Where(c => c.Type != "tenant_id"));
        if (extraClaims is not null)
            tokenClaims.AddRange(extraClaims);
        // PB3: which signed-in device this token belongs to. Absent on an impersonation token (no session).
        if (sessionId is Guid sid)
            tokenClaims.Add(new Claim(RefreshTokens.SessionIdClaim, sid.ToString()));

        // A user may hold a "tenant_id" claim for every studio they belong to, but the
        // token must carry exactly one — the caller-selected active studio if given,
        // else whichever the user was first granted (preserves today's behavior for
        // every single-studio account: artist/owner/admin, and clients pre-dating
        // multi-studio support).
        string? activeTenantId = activeStudioId?.ToString()
            ?? userClaims.FirstOrDefault(c => c.Type == "tenant_id")?.Value;
        if (activeTenantId is not null)
            tokenClaims.Add(new Claim("tenant_id", activeTenantId));

        JwtSecurityToken token = new(
            issuer: issuer,
            audience: audience,
            claims: tokenClaims,
            // Impersonation caps expiry to the session's own hard limit (45 min), shorter
            // than the normal access-token lifetime — see IssueImpersonationTokenAsync.
            expires: expiresAtOverride ?? time.GetUtcNow().UtcDateTime.AddMinutes(expiryMins),
            signingCredentials: creds);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
