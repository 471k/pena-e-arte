using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Services;

namespace Pena_e_Arte.Application.Common;

/// <summary>
/// The one place that links a studio's own client record to an account, and only once the account's email is confirmed.
/// The email and whether it is confirmed are read from the account itself, never from a request or a token.
/// </summary>
public sealed class ClientRecordLinker(
    IAppDbContext db,
    IIdentityService identity,
    TimeProvider clock,
    ILogger<ClientRecordLinker> logger)
{
    /// <summary>
    /// Links the studios' own records to an account whose email is confirmed: at every studio the account belongs to
    /// (its tenant_id claims), the live record with that email and no account, unless the account already has a live
    /// record there. Returns how many were linked. Calling it again changes nothing.
    /// Client accounts only: a record's account is what erasure and retention act on, and an owner or artist who is also
    /// a client on their own list must not get their staff account into that place.
    /// </summary>
    public async Task<int> LinkAsync(Guid userId, CancellationToken ct)
    {
        if (!await identity.IsEmailConfirmedAsync(userId, ct)) return 0;
        if (!(await identity.GetUserRolesAsync(userId, ct)).Contains("client")) return 0;

        string? email = await identity.GetUserEmailAsync(userId, ct);
        if (string.IsNullOrEmpty(email)) return 0;

        List<Guid> studioIds = [.. await identity.GetTenantIdsAsync(userId, ct)];
        if (studioIds.Count == 0) return 0;

        // IgnoreQueryFilters: a confirmation carries no tenant, and an account can belong to several studios. The scope is
        // explicit instead: the account's own studios, its own email, live records only (database.md, exception 5).
        // Plain ==: MySQL's collation already ignores case, and ToLower() would keep the index from being used. It ignores
        // accents too, which make a different address, so the rows it finds are compared once more.
        List<Client> found = await db.Clients.IgnoreQueryFilters()
            .Where(c => studioIds.Contains(c.StudioId) && c.Email == email && c.UserId == null && c.DeletedAt == null)
            .ToListAsync(ct);
        List<Client> unlinked = found.Where(c => EmailAddress.Same(c.Email, email)).ToList();
        if (unlinked.Count == 0) return 0;

        List<Guid> alreadyAt = await db.Clients.IgnoreQueryFilters()
            .Where(c => c.UserId == userId && studioIds.Contains(c.StudioId) && c.DeletedAt == null)
            .Select(c => c.StudioId)
            .ToListAsync(ct);

        DateTime now = clock.GetUtcNow().UtcDateTime;
        int linked = 0;
        foreach (Client record in unlinked.Where(c => !alreadyAt.Contains(c.StudioId)))
        {
            record.UserId = userId;
            record.UpdatedAt = now;
            linked++;
        }
        if (linked == 0) return 0;

        await db.SaveChangesAsync(ct);
        logger.LogInformation("Linked {ClientRecordCount} client record(s) to user {@UserId}", linked, userId);
        return linked;
    }

    /// <summary>
    /// <see cref="LinkAsync"/> as the last step of a confirmation that has already succeeded: a failure is logged and the
    /// confirmation stands. The client's next request with a renewed token links the record at that studio
    /// (<see cref="ClientAccountExtensions.FindClientForUserAsync"/>).
    /// </summary>
    public async Task TryLinkAsync(Guid userId, CancellationToken ct)
    {
        try
        {
            await LinkAsync(userId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The type only: a database error's text can carry the address.
            logger.LogWarning("Could not link the client records of user {@UserId} after the email was confirmed ({ErrorType})",
                userId, ex.GetType().Name);
        }
    }
}
