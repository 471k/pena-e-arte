using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Services;

namespace Pena_e_Arte.Infrastructure.Services.TwoStep;

/// <summary>
/// <see cref="ITwoStepService"/> over the database. Identity's <c>TwoFactorEnabled</c> says whether the step is asked for;
/// it is written last when switching on and first when switching off, so a failure in between never leaves somebody with a
/// question nobody can answer.
/// </summary>
public sealed class TwoStepService(
    UserManager<IdentityUser> users,
    IAppDbContext db,
    IAppKeyProtector keys,
    IRequestSessionContext requestSession,
    TimeProvider time,
    IOptions<SecondStepOptions> options,
    ILogger<TwoStepService> logger) : ITwoStepService
{
    public async Task<TwoStepStatus> GetStatusAsync(Guid userId, CancellationToken ct)
    {
        IdentityUser? user = await users.FindByIdAsync(userId.ToString());
        if (user is not { TwoFactorEnabled: true }) return new TwoStepStatus(false, null, 0);

        DateTime? since = await db.TwoStepSignIns.Where(t => t.UserId == userId).Select(t => t.EnabledAt).FirstOrDefaultAsync(ct);
        int left = await db.TwoStepRecoveryCodes.CountAsync(c => c.UserId == userId, ct);
        return new TwoStepStatus(true, since is DateTime at ? DateTime.SpecifyKind(at, DateTimeKind.Utc) : null, left);
    }

    public bool IsRequiredFor(string role) => role == "admin" && options.Value.RequiredForAdmins;

    public async Task<TwoStepSetup> OfferKeyAsync(Guid userId, CancellationToken ct)
    {
        IdentityUser user = await FindAsync(userId);
        byte[] key = Totp.NewKey();
        DateTime now = time.GetUtcNow().UtcDateTime;

        TwoStepSignIn? row = await db.TwoStepSignIns.FirstOrDefaultAsync(t => t.UserId == userId, ct);
        if (row is null)
        {
            row = TwoStepSignIn.Create(userId, now);
            db.TwoStepSignIns.Add(row);
        }
        row.Offer(keys.Protect(key), requestSession.SessionId, now);
        await db.SaveChangesAsync(ct);
        return new TwoStepSetup(Totp.Base32(key), Totp.AppAddress(TwoStepRules.Issuer, user.Email!, key));
    }

    public async Task<IReadOnlyList<string>?> ConfirmAsync(Guid userId, string code, CancellationToken ct)
    {
        IdentityUser user = await FindAsync(userId);
        TwoStepSignIn? row = await db.TwoStepSignIns.FirstOrDefaultAsync(t => t.UserId == userId, ct);
        DateTimeOffset now = time.GetUtcNow();
        if (row is null || !row.CanConfirm(requestSession.SessionId, now.UtcDateTime)) throw SetupIsOver();
        if (Totp.MatchingStep(keys.Unprotect(row.EncryptedPendingKey!), Totp.Tidy(code), now) is not long step) return null;

        row.Confirm(step, now.UtcDateTime);
        IReadOnlyList<string> codes = await ReplaceRecoveryCodesAsync(userId, ct);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw SetupIsOver();
        }
        if (!user.TwoFactorEnabled) await SetEnabledAsync(user, true);
        return codes;
    }

    // TODO(marketing)
    private static BusinessRuleViolationException SetupIsOver() => new("That code to scan is no longer good. Cancel and start again.");

    public async Task<TwoStepCheck> CheckAsync(Guid userId, string code, bool isRecoveryCode, CancellationToken ct) =>
        (isRecoveryCode ? await UseRecoveryCodeAsync(userId, code, ct) : await UseAppCodeAsync(userId, code, ct))
            ? TwoStepCheck.Right
            : TwoStepCheck.Wrong;

    public async Task<IReadOnlyList<string>> RenewRecoveryCodesAsync(Guid userId, CancellationToken ct)
    {
        IReadOnlyList<string> codes = await ReplaceRecoveryCodesAsync(userId, ct);
        await db.SaveChangesAsync(ct);
        return codes;
    }

    public async Task<Guid?> TurnOffAsync(Guid userId, CancellationToken ct)
    {
        IdentityUser user = await FindAsync(userId);
        bool wasOn = user.TwoFactorEnabled;
        if (wasOn) await SetEnabledAsync(user, false);

        // It is off. What belongs to it goes too, also when the browser has gone meanwhile.
        ct = CancellationToken.None;
        await db.TwoStepRecoveryCodes.Where(c => c.UserId == userId).ExecuteDeleteAsync(ct);
        await db.TwoStepSignIns.Where(t => t.UserId == userId).ExecuteDeleteAsync(ct);
        await db.UserSessions.Where(s => s.UserId == userId && s.PassedSecondStepAt != null)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.PassedSecondStepAt, (DateTime?)null), ct);
        return wasOn ? Guid.Parse(user.Id) : null;
    }

    private async Task<bool> UseAppCodeAsync(Guid userId, string code, CancellationToken ct)
    {
        string? encrypted = await db.TwoStepSignIns.Where(t => t.UserId == userId).Select(t => t.EncryptedKey).FirstOrDefaultAsync(ct);
        if (encrypted is null) return false;

        byte[] key;
        try
        {
            key = keys.Unprotect(encrypted);
        }
        catch (CryptographicException)
        {
            // Not the person's mistake. A recovery code still works, because those are hashes.
            logger.LogError("The authenticator key of user {UserId} can't be read", userId);
            return false;
        }

        if (Totp.MatchingStep(key, Totp.Tidy(code), time.GetUtcNow()) is not long step) return false;

        // The one statement that decides: a code of this step or an older one was used before, or by the other request.
        return await db.TwoStepSignIns
            .Where(t => t.UserId == userId && (t.LastAcceptedStep == null || t.LastAcceptedStep < step))
            .ExecuteUpdateAsync(set => set.SetProperty(t => t.LastAcceptedStep, step), ct) == 1;
    }

    private async Task<bool> UseRecoveryCodeAsync(Guid userId, string code, CancellationToken ct)
    {
        string hash = RecoveryCodes.Hash(userId, code);
        return await db.TwoStepRecoveryCodes.Where(c => c.UserId == userId && c.CodeHash == hash).ExecuteDeleteAsync(ct) == 1;
    }

    /// <summary>Not saved here, so the new ones and the end of the old ones are one save.</summary>
    private async Task<IReadOnlyList<string>> ReplaceRecoveryCodesAsync(Guid userId, CancellationToken ct)
    {
        db.TwoStepRecoveryCodes.RemoveRange(await db.TwoStepRecoveryCodes.Where(c => c.UserId == userId).ToListAsync(ct));
        IReadOnlyList<string> codes = RecoveryCodes.New(TwoStepRules.RecoveryCodeCount);
        db.TwoStepRecoveryCodes.AddRange(codes.Select(code => TwoStepRecoveryCode.Create(userId, RecoveryCodes.Hash(userId, code))));
        return codes;
    }

    private async Task<IdentityUser> FindAsync(Guid userId) =>
        await users.FindByIdAsync(userId.ToString()) ?? throw new NotFoundException("User", userId);

    private async Task SetEnabledAsync(IdentityUser user, bool enabled)
    {
        IdentityResult saved = await users.SetTwoFactorEnabledAsync(user, enabled);
        if (saved.Succeeded) return;
        logger.LogWarning("Two-step sign-in of user {UserId} could not be switched ({ErrorCodes})",
            user.Id, string.Join(", ", saved.Errors.Select(e => e.Code)));
        throw new ConflictException("Your account was changed at the same moment. Try again.");
    }
}
