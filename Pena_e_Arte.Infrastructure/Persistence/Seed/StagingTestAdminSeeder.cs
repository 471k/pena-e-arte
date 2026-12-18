using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Infrastructure.Persistence.Seed;

/// <summary>What one boot of <see cref="StagingTestAdminSeeder"/> did.</summary>
public enum StagingTestAdminOutcome
{
    /// <summary>No email configured, or switched off and the account doesn't exist.</summary>
    NothingToDo,
    /// <summary>Switched on, but the secret is empty and the account doesn't exist yet.</summary>
    WaitingForSecret,
    Seeded,
    Rotated,
    Unlocked,
    Locked,
    /// <summary>The account was already in the configured state.</summary>
    Unchanged,
    /// <summary>Identity refused the configured password (policy). Logged; staging still starts.</summary>
    Refused,
}

/// <summary>
/// STAGING-TEST-ADMIN (18 Dec 2026): a platform admin that only CI signs in as, on staging only, so admin flows can be
/// checked in the real staging UI without anyone reading, typing or seeing an admin credential. The password is the
/// GitHub Actions secret STAGING_TEST_ADMIN_PASSWORD, which cd.yml passes to staging's tattooos-api-secrets only.
///
/// Staging-only three ways (docs/claude/architecture.md, Decisions Log, STAGING-TEST-ADMIN D4): the switch and email
/// live only in the staging overlay, cd.yml passes the secret only in the staging block, and this seeder throws at
/// startup when it is switched on while App:BaseUrl or Jwt:Issuer isn't staging's. Both clusters' pods run as
/// "Production", so the environment name can't be the guard. StagingTestAdminProductionSettingTests keeps the
/// production overlay and cd.yml's production block free of it.
///
/// Every boot re-applies the configured state (D6): created if missing, admin role ensured, password re-applied when
/// the secret changed (rotation ends every session), unlocked while on; locked with every session ended when the
/// switch is off or the secret is empty. Each change writes an audit entry; an unchanged boot writes nothing.
/// Runs after <see cref="AdminBootstrapper"/> (D7), which skips once any admin exists: on a fresh database the real
/// first admin must be created before this one. Logs the user id only, never the email or the password.
/// </summary>
public static class StagingTestAdminSeeder
{
    public const string StagingBaseUrl = "https://staging.tattooos.co";
    public const string StagingIssuer = "tattoos-staging";
    public const string DisplayName = "Staging test admin";

    private const string AdminRole = "admin";
    private static readonly DateTime LockedForGoodFrom = new(9000, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>The configuration section's values. <see cref="Password"/> is a secret: never log or print it.</summary>
    public sealed record Settings(bool Enabled, string? Email, string? Password)
    {
        public bool HasPassword => !string.IsNullOrWhiteSpace(Password);
        public override string ToString() => $"StagingTestAdmin {{ Enabled = {Enabled} }}";
    }

    public static Settings Read(IConfiguration configuration) => new(
        configuration.GetValue<bool>("StagingTestAdmin:Enabled"),
        configuration["StagingTestAdmin:Email"],
        configuration["StagingTestAdmin:Password"]);

    /// <summary>
    /// D4: throws when the test admin is switched on outside staging, or when its email is the bootstrapped admin's.
    /// A no-op when switched off.
    /// </summary>
    public static void EnsureStagingOnly(Settings settings, IConfiguration configuration)
    {
        if (!settings.Enabled)
            return;

        string? baseUrl = configuration["App:BaseUrl"]?.TrimEnd('/');
        string? issuer = configuration["Jwt:Issuer"];
        if (!string.Equals(baseUrl, StagingBaseUrl, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(issuer, StagingIssuer, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "StagingTestAdmin:Enabled is true outside staging (App:BaseUrl or Jwt:Issuer is not staging's). " +
                "The staging test admin must never exist anywhere else: remove the StagingTestAdmin settings.");

        if (string.IsNullOrWhiteSpace(settings.Email))
            throw new InvalidOperationException("StagingTestAdmin:Enabled is true but StagingTestAdmin:Email is empty.");

        string? bootstrapEmail = configuration["Bootstrap:AdminEmail"];
        if (!string.IsNullOrWhiteSpace(bootstrapEmail) &&
            string.Equals(bootstrapEmail.Trim(), settings.Email.Trim(), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                "StagingTestAdmin:Email is the bootstrapped admin's email. Use the staging test admin's own address.");
    }

    /// <summary>Startup entry point (Program.cs, right after AdminBootstrapper).</summary>
    public static async Task<StagingTestAdminOutcome> RunAsync(
        IServiceProvider services, IConfiguration configuration, ILogger logger)
    {
        Settings settings = Read(configuration);
        EnsureStagingOnly(settings, configuration);
        if (string.IsNullOrWhiteSpace(settings.Email))
            return StagingTestAdminOutcome.NothingToDo;

        using IServiceScope scope = services.CreateScope();
        return await ApplyAsync(
            scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>(),
            scope.ServiceProvider.GetRequiredService<IIdentityService>(),
            scope.ServiceProvider.GetRequiredService<IAppDbContext>(),
            settings, logger, CancellationToken.None);
    }

    /// <summary>Brings the account to the configured state. Call <see cref="EnsureStagingOnly"/> first.</summary>
    public static async Task<StagingTestAdminOutcome> ApplyAsync(
        UserManager<IdentityUser> users, IIdentityService identity, IAppDbContext db, Settings settings,
        ILogger logger, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(settings.Email))
            return StagingTestAdminOutcome.NothingToDo;

        IdentityUser? user = await users.FindByEmailAsync(settings.Email);

        if (!settings.Enabled || !settings.HasPassword)
        {
            if (settings.Enabled)
                logger.LogWarning(
                    "Staging test admin is switched on but STAGING_TEST_ADMIN_PASSWORD is empty; the account stays locked");

            if (user is null)
                return settings.Enabled ? StagingTestAdminOutcome.WaitingForSecret : StagingTestAdminOutcome.NothingToDo;

            return await LockAsync(users, identity, db, user, logger, ct);
        }

        if (user is null)
            return await CreateAsync(users, db, settings, logger, ct);

        Guid userId = Guid.Parse(user.Id);
        bool changed = false;

        if (!await users.IsInRoleAsync(user, AdminRole))
        {
            await users.AddToRoleAsync(user, AdminRole);
            changed = true;
        }

        if (!user.EmailConfirmed)
        {
            user.EmailConfirmed = true;
            await users.UpdateAsync(user);
            changed = true;
        }

        StagingTestAdminOutcome outcome = StagingTestAdminOutcome.Unchanged;

        if (!await users.CheckPasswordAsync(user, settings.Password!))
        {
            string resetToken = await users.GeneratePasswordResetTokenAsync(user);
            IdentityResult reset = await users.ResetPasswordAsync(user, resetToken, settings.Password!);
            if (!reset.Succeeded)
            {
                LogRefused(logger, userId, reset);
                await LockAsync(users, identity, db, user, logger, ct);
                return StagingTestAdminOutcome.Refused;
            }

            // A new secret ends every session the old one started (D6): revoke, then the unlock below opens it again.
            await identity.DisableLoginAsync(userId, ct);
            Audit(db, userId, AuditActions.StagingTestAdminRotated);
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Staging test admin password rotated for user {UserId}; its sessions were ended", userId);
            outcome = StagingTestAdminOutcome.Rotated;
        }

        user = await users.FindByIdAsync(user.Id) ?? user;
        if (await users.IsLockedOutAsync(user))
        {
            await identity.EnableLoginAsync(userId, ct);
            if (outcome != StagingTestAdminOutcome.Rotated)
            {
                Audit(db, userId, AuditActions.StagingTestAdminUnlocked);
                await db.SaveChangesAsync(ct);
                logger.LogInformation("Staging test admin unlocked for user {UserId}", userId);
                outcome = StagingTestAdminOutcome.Unlocked;
            }
        }

        if (outcome == StagingTestAdminOutcome.Unchanged && changed)
            logger.LogInformation("Staging test admin role or confirmation restored for user {UserId}", userId);
        else if (outcome == StagingTestAdminOutcome.Unchanged)
            logger.LogInformation("Staging test admin unchanged for user {UserId}", userId);

        return outcome;
    }

    private static async Task<StagingTestAdminOutcome> CreateAsync(
        UserManager<IdentityUser> users, IAppDbContext db, Settings settings, ILogger logger, CancellationToken ct)
    {
        IdentityUser user = new() { UserName = settings.Email, Email = settings.Email, EmailConfirmed = true };
        IdentityResult created = await users.CreateAsync(user, settings.Password!);
        if (!created.Succeeded)
        {
            logger.LogError("Staging test admin could not be created ({ErrorCodes}); staging starts without it",
                string.Join(",", created.Errors.Select(e => e.Code)));
            return StagingTestAdminOutcome.Refused;
        }

        await users.AddToRoleAsync(user, AdminRole);
        await users.AddClaimAsync(user, new Claim(JwtRegisteredClaimNames.GivenName, DisplayName));

        Guid userId = Guid.Parse(user.Id);
        Audit(db, userId, AuditActions.StagingTestAdminSeeded);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Staging test admin seeded as user {UserId}", userId);
        return StagingTestAdminOutcome.Seeded;
    }

    private static async Task<StagingTestAdminOutcome> LockAsync(
        UserManager<IdentityUser> users, IIdentityService identity, IAppDbContext db, IdentityUser user,
        ILogger logger, CancellationToken ct)
    {
        Guid userId = Guid.Parse(user.Id);
        // DisableLoginAsync locks until 9999-12-31; no clock read needed to recognise it.
        bool lockedForGood = user.LockoutEnabled && user.LockoutEnd is { } end && end.UtcDateTime >= LockedForGoodFrom;
        bool hasLiveSession = await db.UserSessions.AnyAsync(s => s.UserId == userId && s.RevokedAt == null, ct);
        if (lockedForGood && !hasLiveSession)
        {
            logger.LogInformation("Staging test admin stays locked for user {UserId}", userId);
            return StagingTestAdminOutcome.Unchanged;
        }

        // The account-erasure lock: lockout end far in the future, every session ended and revoked at once.
        await identity.DisableLoginAsync(userId, ct);
        Audit(db, userId, AuditActions.StagingTestAdminLocked);
        await db.SaveChangesAsync(ct);
        logger.LogWarning("Staging test admin locked for user {UserId}; its sessions were ended", userId);
        return StagingTestAdminOutcome.Locked;
    }

    private static void LogRefused(ILogger logger, Guid userId, IdentityResult result) =>
        logger.LogError(
            "Staging test admin password refused for user {UserId} ({ErrorCodes}); the account is locked until a valid secret is set",
            userId, string.Join(",", result.Errors.Select(e => e.Code)));

    private static void Audit(IAppDbContext db, Guid userId, string action) =>
        db.AuditLogEntries.Add(AuditLogEntry.Create(
            actorUserId: userId,
            actorRole: "system",
            action: action,
            targetType: AuditTargetTypes.User,
            targetId: userId,
            studioId: null,
            metadata: "{}"));
}
